/*
 * SongInfoDialog.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import android.app.Dialog
import android.content.Context
import android.util.TypedValue
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import androidx.appcompat.app.AlertDialog
import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.BuildConfig
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.fragment.LookupContactDialog

/**
 * The "Info" dialog of a song. It asks MusicBrainz only after the user taps Look up, shows
 * the answer and saves nothing. Lookups are cached in memory by [client].
 */
object SongInfoDialog {
    private var client = MusicBrainzClient(BuildConfig.VERSION_NAME)
    private var contact = ""

    fun show(fragment: Fragment, track: Track) =
        LookupContactDialog.need(fragment.requireContext()) { open(fragment, track) }

    private fun open(fragment: Fragment, track: Track) {
        if (contact != LookupContact.address) {
            contact = LookupContact.address
            client = MusicBrainzClient(BuildConfig.VERSION_NAME, contact)
        }
        val context = fragment.requireContext()
        val body = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            val pad = dp(context, PADDING_DP)
            setPadding(pad, pad / 2, pad, 0)
        }
        val dialog = MaterialAlertDialogBuilder(context)
            .setTitle(track.title)
            .setView(ScrollView(context).apply { addView(body) })
            .setNegativeButton(R.string.song_info_close, null)
            .setPositiveButton(R.string.song_info_lookup, null)
            .create()
        dialog.show()
        val lookupButton = dialog.getButton(AlertDialog.BUTTON_POSITIVE)

        setMessage(body, context.getString(R.string.song_info_intro))
        lookupButton.setOnClickListener {
            lookupButton.isEnabled = false
            setMessage(body, context.getString(R.string.song_info_working))
            val query = SongQuery(track.artist, track.title, track.album, track.musicBrainzId)
            fragment.lifecycleScope.launch {
                val result = withContext(Dispatchers.IO) { client.find(query) }
                if (!dialog.isShowing) return@launch
                result
                    .onSuccess { showCandidates(fragment, dialog, body, track, it) }
                    .onFailure {
                        lookupButton.isEnabled = true
                        setMessage(body, context.getString(R.string.song_info_failed, it.message))
                    }
            }
        }
    }

    private fun showCandidates(
        fragment: Fragment,
        dialog: Dialog,
        body: LinearLayout,
        track: Track,
        found: List<RecordingInfo>
    ) {
        val context = body.context
        when {
            found.isEmpty() -> setMessage(body, context.getString(R.string.song_info_none))

            found.size == 1 -> showDetail(fragment, body, track, found[0])

            else -> {
                setMessage(body, context.getString(R.string.song_info_pick))
                found.forEach { rec ->
                    addText(body, candidateLabel(context, rec)).apply {
                        setPadding(0, dp(context, ROW_PAD_DP), 0, dp(context, ROW_PAD_DP))
                        setOnClickListener { pick(fragment, dialog, body, track, rec) }
                    }
                }
            }
        }
    }

    /** Search hits carry no contributors, so a pick fetches the full record by its id. */
    private fun pick(
        fragment: Fragment,
        dialog: Dialog,
        body: LinearLayout,
        track: Track,
        rec: RecordingInfo
    ) {
        setMessage(body, body.context.getString(R.string.song_info_working))
        fragment.lifecycleScope.launch {
            val result = withContext(Dispatchers.IO) {
                runCatching { client.lookup(rec.musicBrainzId) }
            }
            if (!dialog.isShowing) return@launch
            result
                .onSuccess { showDetail(fragment, body, track, it) }
                .onFailure {
                    setMessage(body, body.context.getString(R.string.song_info_failed, it.message))
                }
        }
    }

    private fun showDetail(
        fragment: Fragment,
        body: LinearLayout,
        track: Track,
        rec: RecordingInfo
    ) {
        val context = body.context
        body.removeAllViews()
        addText(body, listOfNotNull(rec.title, rec.artistCredit).joinToString(" - "))
        val best = rec.bestDate
        val first = rec.firstReleaseDate
        if (best == null && first == null) {
            addText(body, context.getString(R.string.song_info_no_dates))
        }
        best?.let { addText(body, context.getString(R.string.song_info_release_date, it)) }
        first?.let { addText(body, context.getString(R.string.song_info_first_release, it)) }
        addText(body, context.getString(R.string.song_info_contributors)).apply {
            setTypeface(typeface, android.graphics.Typeface.BOLD)
            setPadding(0, dp(context, PADDING_DP) / 2, 0, 0)
        }
        if (rec.contributors.isEmpty()) {
            addText(body, context.getString(R.string.song_info_no_contributors))
        }
        rec.contributors.forEach { addText(body, contributorLabel(context, it)) }
        val choice = CoverChoice()
        rec.releases.firstOrNull()?.let {
            AlternateCovers.addEntry(fragment, client, body, it, choice)
        }
        SongEditSection.add(fragment, body, track, rec, choice)
    }

    private fun contributorLabel(context: Context, c: Contributor): String {
        val role = (listOf(c.role) + c.details).joinToString(", ")
        val label = c.viaWork
            ?.let { context.getString(R.string.song_info_via_work, role, it) } ?: role
        return "${c.name}: $label"
    }

    private fun candidateLabel(context: Context, rec: RecordingInfo): String = context.getString(
        R.string.song_info_candidate,
        rec.title.orEmpty(),
        rec.artistCredit.orEmpty(),
        rec.bestDate?.toString().orEmpty()
    )

    private fun setMessage(body: LinearLayout, text: String) {
        body.removeAllViews()
        addText(body, text)
    }

    private fun addText(body: LinearLayout, text: String): TextView {
        val view = TextView(body.context).apply {
            this.text = text
            setTextSize(TypedValue.COMPLEX_UNIT_SP, TEXT_SP)
            setPadding(0, dp(context, 2), 0, dp(context, 2))
        }
        body.addView(view)
        return view
    }

    private fun dp(context: Context, value: Int): Int =
        (value * context.resources.displayMetrics.density).toInt()

    private const val PADDING_DP = 24
    private const val ROW_PAD_DP = 10
    private const val TEXT_SP = 15f
}
