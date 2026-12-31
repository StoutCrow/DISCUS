/*
 * SongEditSection.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import android.content.Context
import android.content.Intent
import android.widget.Button
import android.widget.CheckBox
import android.widget.LinearLayout
import android.widget.TextView
import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import java.io.File
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track

/** The alternate cover the user tapped in the dialog; null while none is chosen. */
internal class CoverChoice {
    var url: String? = null
}

/**
 * Tick-boxes for what to accept and a "Save on phone" button. Saving only writes the
 * private overlay and an edit pack file in the app's own folder; no music file and no server
 * is touched, and nothing is sent anywhere unless the user taps Share.
 */
internal object SongEditSection {
    private const val OVERLAY_FILE = "song_edits_overlay.json"
    private const val PACK_DIR = "DiscusEdits"

    fun add(
        fragment: Fragment,
        body: LinearLayout,
        track: Track,
        rec: RecordingInfo,
        choice: CoverChoice
    ) {
        val context = body.context
        val dateBox = rec.bestDate?.let {
            box(body, context.getString(R.string.song_info_accept_date, it))
        }
        val firstBox = rec.firstReleaseDate?.let {
            box(body, context.getString(R.string.song_info_accept_first, it))
        }
        val creditsBox = rec.contributors.takeIf { it.isNotEmpty() }?.let {
            box(body, context.getString(R.string.song_info_accept_credits, it.size))
        }
        val status = TextView(context)
        val save = Button(context).apply { text = context.getString(R.string.song_info_save) }
        body.addView(save)
        body.addView(status)

        save.setOnClickListener {
            val values = EditValues(
                releaseDate = rec.bestDate?.toString()?.takeIf { dateBox?.isChecked == true },
                firstReleaseDate = rec.firstReleaseDate?.toString()
                    ?.takeIf { firstBox?.isChecked == true },
                credits = if (creditsBox?.isChecked == true) credits(rec) else emptyList(),
                coverUrl = choice.url
            )
            val edit = SongEdit(
                EditMatch(rec.musicBrainzId.ifEmpty { track.musicBrainzId }, track.path),
                values,
                EditSource(rec.releases.firstOrNull()?.id, rec.musicBrainzId.ifEmpty { null })
            )
            if (values.isEmpty) {
                status.text = context.getString(R.string.song_info_nothing_ticked)
                return@setOnClickListener
            }
            fragment.lifecycleScope.launch {
                val result = withContext(Dispatchers.IO) {
                    runCatching { saveAndExport(context, edit) }
                }
                result
                    .onSuccess { showSaved(status, body, it) }
                    .onFailure {
                        status.text = context.getString(R.string.song_info_failed, it.message)
                    }
            }
        }
    }

    private fun credits(rec: RecordingInfo) = rec.contributors.map {
        EditCredit(it.name, (listOf(it.role) + it.details).joinToString(", "), it.musicBrainzId)
    }

    private fun saveAndExport(context: Context, edit: SongEdit): File {
        val overlay = EditOverlay(File(context.filesDir, OVERLAY_FILE))
        overlay.put(edit)
        val dir = File(context.getExternalFilesDir(null) ?: context.filesDir, PACK_DIR)
        return overlay.exportPack(dir)
    }

    private fun showSaved(status: TextView, body: LinearLayout, pack: File) {
        val context = body.context
        status.text = context.getString(R.string.song_info_saved, pack.name)
        body.addView(
            Button(context).apply {
                text = context.getString(R.string.song_info_share)
                setOnClickListener {
                    val send = Intent(Intent.ACTION_SEND)
                        .setType("application/json")
                        .putExtra(Intent.EXTRA_TEXT, pack.readText())
                    context.startActivity(Intent.createChooser(send, null))
                }
            }
        )
    }

    private fun box(body: LinearLayout, label: String): CheckBox =
        CheckBox(body.context).apply { text = label }.also { body.addView(it) }
}
