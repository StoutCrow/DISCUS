/*
 * SyncListFragments.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.os.Bundle
import android.text.format.DateUtils
import android.view.View
import androidx.appcompat.app.AlertDialog
import androidx.lifecycle.lifecycleScope
import androidx.preference.Preference
import androidx.preference.PreferenceFragmentCompat
import androidx.preference.PreferenceScreen
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.ServerSettingDao
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.fragment.FragmentTitle.setTitle
import org.moire.ultrasonic.playlist.PlaylistSyncAction
import org.moire.ultrasonic.sync.LibrarySync
import org.moire.ultrasonic.sync.MergeAction
import org.moire.ultrasonic.sync.OpKind
import org.moire.ultrasonic.sync.PendingModel
import org.moire.ultrasonic.sync.PendingRow
import org.moire.ultrasonic.sync.PlaylistPreview
import org.moire.ultrasonic.sync.PreviewModel
import org.moire.ultrasonic.sync.PreviewRow
import org.moire.ultrasonic.sync.RatingSyncEngine
import org.moire.ultrasonic.sync.RemoteSnapshotSource
import org.moire.ultrasonic.sync.RunsModel
import org.moire.ultrasonic.sync.ServerPreview
import org.moire.ultrasonic.sync.SyncField
import org.moire.ultrasonic.sync.SyncMode
import org.moire.ultrasonic.sync.SyncPlan
import org.moire.ultrasonic.sync.SyncScheduler
import org.moire.ultrasonic.util.UiUtil.toast
import timber.log.Timber

/** Shared plumbing: a plain preference list that is rebuilt from data, no custom views. */
abstract class SyncListFragment : PreferenceFragmentCompat() {
    protected abstract val titleRes: Int

    override fun onCreatePreferences(savedInstanceState: Bundle?, rootKey: String?) {
        preferenceScreen = preferenceManager.createPreferenceScreen(requireContext())
    }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        setTitle(this, titleRes)
    }

    protected fun PreferenceScreen.row(
        title: CharSequence,
        summary: CharSequence? = null,
        onClick: (() -> Unit)? = null
    ): Preference = Preference(requireContext()).also {
        it.isPersistent = false
        it.isIconSpaceReserved = false
        it.title = title
        it.summary = summary
        it.isSelectable = onClick != null
        if (onClick != null) {
            it.setOnPreferenceClickListener {
                onClick()
                true
            }
        }
        addPreference(it)
    }
}

/** The dry run as a list: counts per server, then the songs that would change. Apply writes. */
class SyncPreviewFragment : SyncListFragment() {
    override val titleRes = R.string.sync_preview
    private val serverDao: ServerSettingDao by inject()
    private val overlay: OverlayDao by inject()
    private val engine: RatingSyncEngine by inject()
    private val snapshots: RemoteSnapshotSource by inject()
    private val librarySync: LibrarySync by inject()
    private val servers: ActiveServerProvider by inject()
    private var plans: List<SyncPlan> = emptyList()

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        preferenceScreen.row(getString(R.string.sync_preview_loading))
        lifecycleScope.launch { load() }
    }

    private suspend fun load() {
        val model = PreviewModel(overlay)
        val previews = ArrayList<ServerPreview>()
        val found = ArrayList<SyncPlan>()
        withContext(Dispatchers.IO) {
            for (server in serverDao.loadAllServerSettings().value.orEmpty().sortedBy {
                it.index
            }) {
                if (SyncMode.parse(server.syncMode) == SyncMode.OFF) continue
                try {
                    // The same copy "Sync now" plans on, or the preview shows too little.
                    if (server.id == servers.getSelectedServerId()) {
                        librarySync.mirror(server.id) { !isActive }
                    }
                    val plan = engine.plan(server.id, snapshots.fetch(server.id))
                    found += plan
                    val playlists = librarySync.previewPlaylists(server.id)
                    previews += model.preview(server.name, plan, playlists)
                } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
                    Timber.w(e, "Preview failed")
                    previews += model.failed(server.id, server.name, e.message)
                }
            }
        }
        plans = found
        if (isAdded) show(previews)
    }

    private fun show(previews: List<ServerPreview>) {
        val screen = preferenceScreen
        screen.removeAll()
        if (previews.isEmpty() || previews.all { it.isEmpty && it.error == null }) {
            screen.row(getString(R.string.sync_nothing_to_do))
        }
        if (plans.any { !it.isEmpty }) {
            screen.row(getString(R.string.sync_preview_apply)) { apply() }
        }
        for (p in previews) {
            screen.row(
                p.serverName,
                p.error?.let { getString(R.string.sync_preview_failed, p.serverName, it) }
                    ?: getString(
                        R.string.sync_preview_line,
                        p.serverName,
                        p.pulls,
                        p.pushes,
                        p.conflicts
                    )
            )
            p.playlists.forEach { screen.row(it.name, playlistSummary(it)) }
            p.rows.forEach { screen.row(rowTitle(it), rowSummary(it)) }
            if (p.moreRows > 0) screen.row(getString(R.string.sync_more_rows, p.moreRows))
        }
    }

    /** Playlists have no part in "Apply": "Sync now" changes them. */
    private fun playlistSummary(playlist: PlaylistPreview): String {
        val where = when (playlist.action) {
            PlaylistSyncAction.PUSH -> R.string.sync_playlist_push
            PlaylistSyncAction.PULL -> R.string.sync_playlist_pull
            PlaylistSyncAction.MERGE -> R.string.sync_playlist_merge
            PlaylistSyncAction.NONE -> null
        }
        val songs = where?.let {
            val changes = playlist.changes
            getString(it, changes.added, changes.removed, changes.moved)
        }
        val name = playlist.newName?.let { getString(R.string.sync_playlist_name, it) }
        return listOfNotNull(songs, name).joinToString(" ")
    }

    private fun rowTitle(row: PreviewRow) = row.song.ifEmpty { getString(R.string.sync_value_none) }

    private fun rowSummary(row: PreviewRow): String {
        val none = getString(R.string.sync_value_none)
        val field = getString(
            if (row.field ==
                SyncField.RATING
            ) {
                R.string.sync_field_rating
            } else {
                R.string.sync_field_star
            }
        )
        val action = getString(
            if (row.action ==
                MergeAction.PULL
            ) {
                R.string.sync_action_pull
            } else {
                R.string.sync_action_push
            }
        )
        val suffix = if (row.conflict) " " + getString(R.string.sync_conflict_suffix) else ""
        return getString(
            R.string.sync_row_summary,
            field,
            row.device ?: none,
            row.server ?: none,
            action
        ) +
            suffix
    }

    private fun apply() {
        val toApply = plans
        lifecycleScope.launch {
            val results = withContext(Dispatchers.IO) { toApply.map { engine.apply(it) } }
            toast(
                getString(
                    R.string.sync_applied,
                    results.sumOf {
                        it.pulled
                    },
                    results.sumOf { it.queued }
                )
            )
            plans = emptyList()
            load()
        }
    }
}

/** The waiting changes, one row each. Tap a row to retry or clear it; the top rows act on all. */
class SyncPendingFragment : SyncListFragment() {
    override val titleRes = R.string.sync_pending_title
    private val overlay: OverlayDao by inject()
    private val model by lazy { PendingModel(overlay) }

    override fun onResume() {
        super.onResume()
        reload()
    }

    private fun reload() {
        lifecycleScope.launch {
            val rows = withContext(Dispatchers.IO) { model.rows() }
            if (isAdded) show(rows)
        }
    }

    private fun show(rows: List<PendingRow>) {
        val screen = preferenceScreen
        screen.removeAll()
        if (rows.isEmpty()) {
            screen.row(getString(R.string.sync_pending_empty))
            return
        }
        screen.row(getString(R.string.sync_pending_retry_all)) { retry(rows.map { it.id }) }
        screen.row(getString(R.string.sync_pending_clear_all)) { confirmClear(rows.map { it.id }) }
        for (row in rows) {
            screen.row(title(row), summary(row)) { chooseAction(row) }
        }
    }

    private fun title(row: PendingRow): String {
        val kind = getString(
            when (row.kind) {
                OpKind.RATE -> R.string.sync_kind_rate
                OpKind.STAR -> R.string.sync_kind_star
                OpKind.SCROBBLE -> R.string.sync_kind_play
                OpKind.TASTE -> R.string.sync_kind_taste
                else -> R.string.sync_kind_playlist
            }
        )
        return if (row.subject.isEmpty()) kind else "$kind: ${row.subject}"
    }

    private fun summary(row: PendingRow): String {
        val tail = row.lastError?.takeIf { it.isNotEmpty() }
        val head = if (row.paused) {
            getString(R.string.sync_pending_row_paused, row.value.orEmpty())
        } else {
            getString(R.string.sync_pending_row_summary, row.value.orEmpty(), row.attempts)
        }
        return if (tail != null) "$head $tail" else head
    }

    private fun chooseAction(row: PendingRow) {
        AlertDialog.Builder(requireContext())
            .setTitle(title(row))
            .setPositiveButton(R.string.sync_pending_retry) { _, _ -> retry(listOf(row.id)) }
            .setNegativeButton(R.string.sync_pending_clear) { _, _ -> confirmClear(listOf(row.id)) }
            .setNeutralButton(android.R.string.cancel, null)
            .show()
    }

    private fun retry(ids: List<Long>) {
        lifecycleScope.launch {
            withContext(Dispatchers.IO) { model.retry(ids) }
            SyncScheduler.schedulePendingOps(requireContext())
            reload()
        }
    }

    private fun confirmClear(ids: List<Long>) {
        AlertDialog.Builder(requireContext())
            .setMessage(getString(R.string.sync_pending_confirm, ids.size))
            .setPositiveButton(R.string.sync_pending_clear) { _, _ ->
                lifecycleScope.launch {
                    withContext(Dispatchers.IO) { model.clear(ids) }
                    toast(getString(R.string.sync_pending_cleared, ids.size))
                    reload()
                }
            }
            .setNegativeButton(android.R.string.cancel, null)
            .show()
    }
}

/** The sync log, one row per run (newest first). Tap a run to put its changes back. */
class SyncUndoFragment : SyncListFragment() {
    override val titleRes = R.string.sync_undo_title
    private val overlay: OverlayDao by inject()
    private val engine: RatingSyncEngine by inject()
    private val model by lazy { RunsModel(overlay, engine) }

    override fun onResume() {
        super.onResume()
        reload()
    }

    private fun reload() {
        lifecycleScope.launch {
            val runs = withContext(Dispatchers.IO) { model.runs() }
            if (!isAdded) return@launch
            val screen = preferenceScreen
            screen.removeAll()
            if (runs.isEmpty()) screen.row(getString(R.string.sync_nothing_to_undo))
            for (run in runs) {
                screen.row(
                    DateUtils.formatDateTime(
                        requireContext(),
                        run.time,
                        DateUtils.FORMAT_SHOW_DATE or DateUtils.FORMAT_SHOW_TIME or
                            DateUtils.FORMAT_ABBREV_ALL
                    ),
                    getString(R.string.sync_undo_run_summary, run.changes)
                ) { confirm(run.runId, run.changes) }
            }
        }
    }

    private fun confirm(runId: Long, changes: Int) {
        AlertDialog.Builder(requireContext())
            .setMessage(getString(R.string.sync_undo_confirm, changes))
            .setPositiveButton(R.string.sync_undo_button) { _, _ ->
                lifecycleScope.launch {
                    val count = withContext(Dispatchers.IO) { model.undo(runId) }
                    toast(getString(R.string.sync_undone, count))
                    reload()
                }
            }
            .setNegativeButton(android.R.string.cancel, null)
            .show()
    }
}
