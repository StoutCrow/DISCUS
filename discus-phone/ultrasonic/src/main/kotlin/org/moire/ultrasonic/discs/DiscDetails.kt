/*
 * DiscDetails.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import java.io.File
import java.io.IOException
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.json.JSONObject
import org.moire.ultrasonic.service.HistoryFolder
import timber.log.Timber

/** What is known of a record, CD or tape beyond its own line. Written in Disctop. */
data class DiscDetail(
    val format: String,
    val artist: String,
    val album: String,
    val label: String? = null,
    val catalog: String? = null,
    /** As they are shown, such as "A1. Speak to Me (1:07)". */
    val tracks: List<String> = emptyList(),
    val details: Map<TitleDetail, String> = emptyMap(),
    val count: Int = 1,
    val photo: String? = null,
    val mastering: String? = null,
    val artwork: String? = null,
    val producer: String? = null,
    val mixing: String? = null,
    val photographer: String? = null,
    val studio: String? = null,
    val pressingPlant: String? = null,
    val matrixRunout: String? = null,
    override val changedAt: Long = 0,
    override val removed: Boolean = false,
    override val line: String? = null
) : SharedLine {
    override val key get() = "$format|${Disc.keyOf(artist, album)}"

    /** All non-blank human, studio, and pressing credit values on this disc. */
    fun creditValues(): List<String> = listOfNotNull(
        producer,
        mastering,
        mixing,
        artwork,
        photographer,
        studio,
        pressingPlant,
        matrixRunout
    ).filter { it.isNotBlank() }

    /** True if any credit field matches [query] (exact normalized or separated by delimiters). */
    fun matchesCredit(query: String): Boolean {
        val target = normed(query)
        if (target.isEmpty()) return false
        return creditValues().any { raw ->
            normed(raw) == target ||
                raw.split(',', '/', '&', ';').any { normed(it) == target }
        }
    }

    companion object {
        val FILE = LineFile("disc-details", ::of, ::written)

        fun keyOf(disc: Disc) = "${disc.format.word}|${disc.albumKey}"

        private fun of(line: String): DiscDetail? {
            val json = parsed(line) ?: return null
            val tracks = json.optJSONArray("tracks")
            return DiscDetail(
                json.words("format") ?: return null,
                json.words("artist").orEmpty(),
                json.words("album") ?: return null,
                json.words("label"),
                json.words("catalog"),
                (0 until (tracks?.length() ?: 0)).mapNotNull { tracks?.optString(it) },
                TitleDetail.allIn(json),
                json.number("count") ?: 1,
                json.words("photo"),
                json.words("mastering"),
                json.words("artwork"),
                json.words("producer"),
                json.words("mixing"),
                json.words("photographer"),
                json.words("studio"),
                json.words("pressingPlant") ?: json.words("pressing_plant"),
                json.words("matrixRunout") ?: json.words("matrix_runout"),
                json.optLong("changedAt"),
                json.optBoolean("removed"),
                line
            )
        }

        /** This phone only gives a disc its new names; all else stays as it was written. */
        private fun written(detail: DiscDetail) = (detail.line?.let(::parsed) ?: JSONObject())
            .put("format", detail.format)
            .put("artist", detail.artist)
            .put("album", detail.album)
            .put("changedAt", detail.changedAt)
            .orWithout("removed", true.takeIf { detail.removed })
            .toString()
    }
}

/** What is known of the discs, and the user's own [photos] of anything on a shelf. */
data class ShelfExtras(
    val details: Map<String, DiscDetail> = emptyMap(),
    /** Where each is, by its name. */
    val photos: Map<String, Any> = emptyMap()
) {
    fun of(disc: Disc) = details[DiscDetail.keyOf(disc)]
    fun photo(name: String?) = name?.let(photos::get)
}

/** The details and photos of every device (docs/owned-discs.md of Disctop). Blocks. */
class DiscDetails(
    folder: File,
    device: DiscDevice,
    private val shared: () -> HistoryFolder?,
    private val photos: () -> Map<String, Any>?,
    private val now: () -> Long = System::currentTimeMillis
) {
    private val lines = SharedLines(DiscDetail.FILE, File(folder, "disc-details.jsonl"), device)
    private val mutableState = MutableStateFlow(ShelfExtras())
    val state: StateFlow<ShelfExtras> = mutableState

    /** [named] are the photos that other things on the shelves have. */
    @Synchronized
    fun refresh(named: Collection<String> = emptyList()) {
        attempt {
            val folder = shared()
            if (folder == null) lines.forgetOthers() else lines.exchange(folder, folder.files())
        }
        val details = lines.winners().filterValues { !it.removed }
        val wanted = (named + details.values.mapNotNull { it.photo }).filter(PHOTO::matches)
        mutableState.value = ShelfExtras(details, found(wanted))
    }

    /** A photo never changes under its name, so the folder is only read for new ones. */
    private fun found(wanted: List<String>): Map<String, Any> {
        var all = state.value.photos
        if (!all.keys.containsAll(wanted)) {
            attempt { all = photos().orEmpty().filterKeys(PHOTO::matches) }
        }
        return all
    }

    private fun attempt(block: () -> Unit) {
        try {
            block()
        } catch (e: IOException) {
            // Not there yet, or away: what is known stays.
            Timber.i(e, "The shared details could not be used")
        } catch (e: SecurityException) {
            Timber.w(e, "The shared folder may not be used any more")
        }
    }

    /** A disc that gets other names takes its details along, unless there are some already. */
    @Synchronized
    @Throws(IOException::class)
    fun move(old: Disc, new: Disc) {
        val all = lines.winners()
        val there = all[DiscDetail.keyOf(new)]
        val detail = all[DiscDetail.keyOf(old)]?.takeIf { !it.removed && it.key != there?.key }
        if (detail == null || detail.key == DiscDetail.keyOf(new)) return
        val moved = detail.copy(
            format = new.format.word,
            artist = new.artist,
            album = new.album,
            changedAt = after(there)
        ).takeIf { there?.removed != false }
        val gone = detail.copy(removed = true, changedAt = after(detail))
        lines.save(listOfNotNull(gone, moved)) { one, line -> one.copy(line = line) }
        refresh()
    }

    private fun after(last: DiscDetail?) = maxOf(now(), (last?.changedAt ?: 0) + 1)

    private companion object {
        /** No other name is used: one from a shared file must not lead anywhere else. */
        val PHOTO = Regex("[0-9a-f]{32}\\.jpg")
    }
}
