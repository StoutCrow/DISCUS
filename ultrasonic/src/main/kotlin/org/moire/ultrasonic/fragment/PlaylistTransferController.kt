/*
 * PlaylistTransferController.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.net.Uri
import android.provider.OpenableColumns
import androidx.appcompat.app.AlertDialog
import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.OverlayPlaylists
import org.moire.ultrasonic.data.isOverlayPlaylistId
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlayPlaylistLocalId
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.playlist.ImportPreview
import org.moire.ultrasonic.playlist.PlaylistExporter
import org.moire.ultrasonic.playlist.PlaylistImporter
import org.moire.ultrasonic.playlist.PlaylistLinker
import org.moire.ultrasonic.playlist.PlaylistSync
import org.moire.ultrasonic.playlist.linkSummary
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.sync.PlaylistFinder
import org.moire.ultrasonic.util.UiUtil.toast
import timber.log.Timber

/**
 * The dialogs and file hand-offs of the playlist import, export and link actions. The logic is in
 * [PlaylistImporter], [PlaylistExporter] and [PlaylistLinker]; this only asks and shows. Nothing
 * here runs unless the user picks one of the overflow actions.
 */
class PlaylistTransferController(
    private val fragment: Fragment,
    private val onChanged: () -> Unit
) {
    private val importer: PlaylistImporter by fragment.inject()
    private val linker: PlaylistLinker by fragment.inject()
    private val sync: PlaylistSync by fragment.inject()
    private val overlay: OverlayDao by fragment.inject()
    private val overlayPlaylists: OverlayPlaylists by fragment.inject()
    private val factory: MusicServiceFactory by fragment.inject()
    private val servers: ActiveServerProvider by fragment.inject()

    private val context get() = fragment.requireContext()
    private val scope get() = fragment.viewLifecycleOwner.lifecycleScope

    /** The playlist waiting for the user to pick where to save it. */
    var exportTarget: Playlist? = null

    fun import(uri: Uri) {
        scope.launch {
            val preview = withContext(Dispatchers.IO) { readAndPreview(uri, emptyList()) }
            if (preview ==
                null
            ) {
                say(context.getString(R.string.playlist_import_failed))
            } else {
                showImport(uri, preview)
            }
        }
    }

    private fun readAndPreview(
        uri: Uri,
        rules: List<org.moire.ultrasonic.playlist.PathRule>
    ): ImportPreview? = try {
        val bytes = context.contentResolver.openInputStream(uri)?.use { it.readBytes() }
        bytes?.let { importer.preview(displayName(uri), it, rules) }
    } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
        Timber.w(e, "Could not read the playlist file")
        null
    }

    private fun displayName(uri: Uri): String =
        context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)
            ?.use { if (it.moveToFirst()) it.getString(0) else null }
            ?: uri.lastPathSegment.orEmpty().substringAfterLast('/')

    private fun showImport(uri: Uri, preview: ImportPreview) {
        val lines = ArrayList<String>()
        lines +=
            context.getString(R.string.playlist_import_result, preview.found, preview.matches.size)
        if (preview.missing >
            0
        ) {
            lines += context.getString(R.string.playlist_import_missing, preview.missing)
        }
        if (preview.needReview >
            0
        ) {
            lines += context.getString(R.string.playlist_import_review, preview.needReview)
        }
        if (preview.streamsIgnored > 0) {
            lines += context.getString(R.string.playlist_import_streams, preview.streamsIgnored)
        }
        // The folder-match step only appears when songs are missing and a mapping could help.
        preview.suggestedRules.takeIf { preview.offersRules }?.firstOrNull()?.let {
            lines += context.getString(R.string.playlist_import_rules_line, it.from, it.to)
        }
        val builder = AlertDialog.Builder(context)
            .setTitle(preview.name)
            .setMessage(lines.joinToString("\n"))
            .setPositiveButton(R.string.playlist_import_save) { _, _ -> save(preview) }
            .setNegativeButton(android.R.string.cancel, null)
        if (preview.offersRules) {
            builder.setNeutralButton(R.string.playlist_import_rules) { _, _ ->
                scope.launch {
                    val again =
                        withContext(Dispatchers.IO) { readAndPreview(uri, preview.suggestedRules) }
                    if (again != null) showImport(uri, again)
                }
            }
        }
        builder.show()
    }

    private fun save(preview: ImportPreview) {
        scope.launch {
            withContext(Dispatchers.IO) { importer.save(preview) }
            say(context.getString(R.string.playlist_imported, preview.name))
            onChanged()
        }
    }

    /** Writes the playlist chosen in [exportTarget] to [uri] as UTF-8 M3U8. */
    fun export(uri: Uri) {
        val playlist = exportTarget ?: return
        exportTarget = null
        scope.launch {
            val ok = withContext(Dispatchers.IO) {
                try {
                    val text = textOf(playlist) ?: return@withContext false
                    context.contentResolver.openOutputStream(uri, "wt")?.use {
                        it.write(text.toByteArray(Charsets.UTF_8))
                    } != null
                } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
                    Timber.w(e, "Could not save the playlist file")
                    false
                }
            }
            say(
                context.getString(
                    if (ok) R.string.playlist_exported else R.string.playlist_export_failed,
                    playlist.name
                )
            )
        }
    }

    private fun say(text: String) = toast(text, context)

    fun exportFileName(playlist: Playlist) = PlaylistExporter.fileName(playlist.name)

    private fun textOf(playlist: Playlist): String? {
        val localId = overlayPlaylistLocalId(playlist.id)
        if (localId != null) return PlaylistExporter.fromLocal(overlay, localId)?.second
        val tracks = factory.getMusicService().getPlaylist(playlist.id, playlist.name).getTracks()
        return PlaylistExporter.fromTracks(playlist.name, tracks)
    }

    /** Dry run first; nothing is linked or sent until the user confirms. */
    fun link(playlist: Playlist) {
        val localId = overlayPlaylistLocalId(playlist.id) ?: return
        val serverId = servers.getSelectedServerId()
        scope.launch {
            val found = withContext(Dispatchers.IO) { dryRun(localId, serverId, playlist.name) }
            when (found) {
                is Found.Failed -> say(context.getString(R.string.playlist_link_failed))
                is Found.NoMatch -> confirmCreate(localId, serverId, playlist.name)
                is Found.Match -> confirmLink(playlist.name, found)
            }
        }
    }

    private sealed interface Found {
        data object Failed : Found
        data object NoMatch : Found
        class Match(
            val plan: org.moire.ultrasonic.playlist.PlaylistPlan,
            val snapshot: org.moire.ultrasonic.playlist.ServerPlaylist
        ) : Found
    }

    private fun dryRun(localId: Long, serverId: Int, name: String): Found = try {
        val service = runBlocking { factory.forServer(serverId).musicService }
        val remote = PlaylistFinder.newestNamed(service.getPlaylists(true), name)
        if (remote == null) {
            Found.NoMatch
        } else {
            val snapshot = linker.snapshot(service, remote.id, remote.name)
            linker.dryRun(localId, serverId, snapshot)?.let { Found.Match(it, snapshot) }
                ?: Found.Failed
        }
    } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
        Timber.w(e, "Playlist link dry run failed")
        Found.Failed
    }

    private fun confirmLink(name: String, found: Found.Match) {
        val s = linkSummary(found.plan)
        val message = if (s.nothingToChange) {
            context.getString(R.string.playlist_link_nothing)
        } else {
            context.getString(R.string.playlist_link_message, s.added, s.removed, s.deviceOnly)
        }
        AlertDialog.Builder(context)
            .setTitle(context.getString(R.string.playlist_link_title, name))
            .setMessage(message)
            .setPositiveButton(R.string.playlist_link_confirm) { _, _ ->
                scope.launch {
                    withContext(Dispatchers.IO) { linker.confirm(found.plan, found.snapshot) }
                    say(context.getString(R.string.playlist_link_queued))
                }
            }
            .setNegativeButton(android.R.string.cancel, null)
            .show()
    }

    private fun confirmCreate(localId: Long, serverId: Int, name: String) {
        AlertDialog.Builder(context)
            .setTitle(context.getString(R.string.playlist_link_title, name))
            .setMessage(context.getString(R.string.playlist_link_none_found, name))
            .setPositiveButton(R.string.playlist_link_create) { _, _ ->
                scope.launch {
                    val plan = withContext(Dispatchers.IO) { sync.planCreate(localId, serverId) }
                    val sent =
                        plan != null && withContext(Dispatchers.IO) { sync.confirmCreate(plan) }
                    val message = if (sent) {
                        R.string.playlist_link_queued
                    } else {
                        R.string.playlist_link_nothing_to_send
                    }
                    say(context.getString(message))
                }
            }
            .setNegativeButton(android.R.string.cancel, null)
            .show()
    }

    fun undoLastPush(playlist: Playlist) {
        val localId = overlayPlaylistLocalId(playlist.id) ?: return
        scope.launch {
            val done = withContext(Dispatchers.IO) {
                sync.let { s ->
                    overlay.playlistLinks(localId).any { link ->
                        linker.undoLastPush(localId, link.serverId, link.remoteId)
                    }
                }
            }
            say(
                context.getString(
                    if (done) R.string.playlist_undo_done else R.string.playlist_undo_none
                )
            )
        }
    }

    /** Removes a playlist that lives on this device. */
    fun deleteLocal(playlist: Playlist) {
        if (!isOverlayPlaylistId(playlist.id)) return
        scope.launch {
            withContext(Dispatchers.IO) { overlayPlaylists.delete(playlist.id) }
            onChanged()
        }
    }
}
