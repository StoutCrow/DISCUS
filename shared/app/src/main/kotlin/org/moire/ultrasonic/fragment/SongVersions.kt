/*
 * SongVersions.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.widget.TextView
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.data.SdCardTrackEntry
import org.moire.ultrasonic.data.VersionChoice
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.domain.Track

/**
 * The format line on the player. A song that is on the server and on the phone is one song with
 * two versions: the line says which one plays, and a tap picks the other.
 */
class SongVersions(
    private val label: TextView,
    private val scope: CoroutineScope,
    private val copies: PhoneCopies,
    private val onPicked: () -> Unit
) {
    private var job: Job? = null

    fun show(track: Track) {
        job?.cancel()
        val server = facts(track.bitRate, track.suffix)
        if (isSdTrackId(track.id)) {
            plain(named(true, facts(kbps(track.size, track.duration), track.suffix)))
            return
        }
        plain(server)
        val key = PhoneCopies.keyOf(track)
        job = scope.launch {
            val copy = withContext(Dispatchers.IO) { copies.copy(key) } ?: return@launch
            offer(track, copy, key)
        }
    }

    private fun plain(text: String) {
        label.text = text
        label.setCompoundDrawablesRelativeWithIntrinsicBounds(0, 0, 0, 0)
        label.setOnClickListener(null)
        label.isClickable = false
    }

    private fun offer(track: Track, copy: SdCardTrackEntry, key: String) {
        val suffix = copy.path.substringAfterLast('.', "")
        val names = arrayOf(
            named(true, facts(kbps(copy.size, copy.duration), suffix)),
            named(false, facts(track.bitRate, track.suffix))
        )
        if (!copies.canPick) {
            plain(names[0])
            return
        }
        val playing = if (copies.usesPhone(key)) 0 else 1
        label.text = names[playing]
        label.setCompoundDrawablesRelativeWithIntrinsicBounds(0, 0, R.drawable.ic_expand_small, 0)
        label.setOnClickListener {
            MaterialAlertDialogBuilder(label.context)
                .setTitle(R.string.player_versions_title)
                .setSingleChoiceItems(names, playing) { dialog, picked ->
                    dialog.dismiss()
                    if (picked == playing) return@setSingleChoiceItems
                    VersionChoice.choose(key, phone = picked == 0)
                    offer(track, copy, key)
                    onPicked()
                }
                .setNegativeButton(R.string.common_cancel, null)
                .show()
        }
    }

    private fun named(phone: Boolean, facts: String): String = label.context.getString(
        if (phone) R.string.player_version_phone else R.string.player_version_server,
        facts
    )

    private fun facts(kbps: Int?, suffix: String?): String = listOfNotNull(
        kbps?.takeIf { it > 0 }?.let { label.context.getString(R.string.song_details_kbps, it) },
        suffix?.uppercase()
    ).joinToString(" ")

    private fun kbps(bytes: Long?, seconds: Int?): Int? =
        if (bytes == null || seconds == null || seconds <= 0) {
            null
        } else {
            (bytes * BITS / seconds / BITS_PER_KBIT).toInt()
        }

    private companion object {
        const val BITS = 8
        const val BITS_PER_KBIT = 1000
    }
}
