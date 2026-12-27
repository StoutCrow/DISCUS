/*
 * Restore.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.backup

import androidx.media3.common.HeartRating
import androidx.media3.common.StarRating
import java.io.File
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.data.RatingUpdate
import org.moire.ultrasonic.data.overlay.PlayRow
import org.moire.ultrasonic.diary.DiaryLine
import org.moire.ultrasonic.discs.Belonging
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.TitleFile
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.HistoryFile
import org.moire.ultrasonic.service.Mark
import org.moire.ultrasonic.service.TasteBook
import timber.log.Timber

/**
 * Carries out a [RestorePlan] and takes it back. Every change is noted in [notes] before it is
 * made, so that it can be undone even if the app stops halfway. Blocks.
 */
class Restore(
    private val phone: PhoneData,
    private val server: BackupServer,
    private val settings: PhoneSettings,
    /** Sets a heart or a rating, wherever the song is. */
    private val rate: (RatingUpdate) -> Boolean,
    private val notes: File
) {
    val canUndo get() = notes.exists()

    /** Gives back how many of [changes] did not work. */
    fun apply(changes: List<Change>): Int {
        if (changes.isEmpty()) return 0
        notes.delete()
        // One write for all of these: they can be thousands.
        val plays = changes.filterIsInstance<Change.AddPlay>().map { it.play }
        if (plays.isNotEmpty()) {
            note(JSONObject().put(DO, "plays").put("at", JSONArray(plays.map { it.startedAt })))
            phone.overlay.putPlays(plays)
        }
        val discs = changes.filterIsInstance<Change.AddDisc>()
        discs.forEach { note(noteOf(it)) }
        val titles = changes.filter {
            it is Change.AddTitle || it is Change.AddNote || it is Change.AddBelonging ||
                it is Change.AddDiary
        }
        titles.forEach { note(noteOf(it)) }
        val failed = (if (attempt { bring(discs) }) 0 else discs.size) +
            if (attempt { bringTitles(titles) }) 0 else titles.size
        return failed + changes.filterNot(::isTogether)
            .count { change ->
                note(noteOf(change))
                !attempt { make(change) }
            }
    }

    private fun note(line: JSONObject) = notes.appendText("$line\n")

    @Suppress("TooGenericExceptionCaught") // the others can still work
    private fun attempt(block: () -> Boolean): Boolean = try {
        block()
    } catch (e: Exception) {
        // Class name only: messages of network errors can carry the server's host name.
        Timber.w("One change did not work: %s", e.javaClass.simpleName)
        false
    }

    private fun bring(discs: List<Change.AddDisc>): Boolean {
        val (wishes, owned) = discs.partition { it.isWish }
        if (owned.isNotEmpty()) phone.shelf.bring(owned.map { it.disc }, wish = false)
        if (wishes.isNotEmpty()) phone.shelf.bring(wishes.map { it.disc }, wish = true)
        return true
    }

    private fun bringTitles(changes: List<Change>): Boolean {
        val titles = changes.filterIsInstance<Change.AddTitle>().map { it.title }
        val notes = changes.filterIsInstance<Change.AddNote>().map { it.note }
        if (titles.isNotEmpty() || notes.isNotEmpty()) phone.titles.bring(titles, notes)
        val belongings = changes.filterIsInstance<Change.AddBelonging>().map { it.note }
        if (belongings.isNotEmpty()) phone.belongings.note(belongings)
        val diary = changes.filterIsInstance<Change.AddDiary>().map { it.line }
        if (diary.isNotEmpty()) phone.diary.bring(diary)
        return true
    }

    private fun isTogether(change: Change) = when (change) {
        is Change.AddPlay, is Change.AddDisc, is Change.AddTitle, is Change.AddNote,
        is Change.AddBelonging, is Change.AddDiary -> true

        else -> false
    }

    private fun make(change: Change): Boolean {
        when (change) {
            is Change.Heart -> return heart(change.track, true)

            is Change.HeartAlbum -> server.service().star(null, albumId = change.id)

            is Change.HeartArtist -> server.service().star(null, artistId = change.id)

            is Change.SetMark -> phone.taste.set(change.track, change.mark)

            is Change.Rate -> return stars(change.track, change.rating)

            is Change.NewList -> server.service().createPlaylist(null, change.name, change.songs)

            is Change.LongerList -> return lengthen(change)

            is Change.ChangeSetting -> settings.set(change.key, change.value)

            is Change.SetWidgets -> settings.widgets.set(change.widget, change.choices)

            is Change.AddDisc, is Change.AddTitle, is Change.AddNote, is Change.AddPlay,
            is Change.AddBelonging, is Change.AddDiary -> Unit
        }
        return true
    }

    private fun heart(track: Track, on: Boolean) =
        rate(RatingUpdate(track.id, HeartRating(on), track = track))

    private fun stars(track: Track, rating: Int) =
        rate(RatingUpdate(track.id, StarRating(MOST_STARS, rating.toFloat()), track = track))

    /** Not one that somebody else changed meanwhile. */
    private fun lengthen(change: Change.LongerList): Boolean {
        val list = server.lists().find { it.id == change.id } ?: return false
        if (server.songsOf(list).size != change.size) return false
        change.songs.forEach { server.service().addSongToPlaylist(list.id, it.id) }
        return true
    }

    private fun noteOf(change: Change): JSONObject {
        val note = JSONObject().put("server", server.id() ?: 0)
        return when (change) {
            is Change.AddPlay -> note

            is Change.Heart -> note.put(DO, "heart").put("track", json(change.track))

            is Change.HeartAlbum -> note.put(DO, "album").put("id", change.id)

            is Change.HeartArtist -> note.put(DO, "artist").put("id", change.id)

            is Change.SetMark -> note.put(DO, "mark").put("track", json(change.track))
                .put("mark", change.mark.name).putOpt("before", change.before?.name)

            is Change.Rate -> note.put(DO, "rate").put("track", json(change.track))
                .put("before", change.before ?: 0)

            is Change.NewList -> note.put(DO, "list").put("name", change.name)
                .put("songs", ids(change.songs))

            is Change.LongerList -> note.put(DO, "songs").put("id", change.id)
                .put("songs", ids(change.songs))

            is Change.AddDisc, is Change.AddTitle, is Change.AddNote,
            is Change.AddBelonging, is Change.AddDiary -> shelfNote(note, change)

            is Change.ChangeSetting -> note.put(DO, "setting").put("key", change.key)
                .putOpt("before", settings.now(change.key))

            is Change.SetWidgets -> note.put(DO, "widgets").put("kind", change.widget)
                .put("before", JSONArray(settings.widgets.now()[change.widget].orEmpty()))
                .put("waited", JSONArray(settings.widgets.waiting(change.widget)))
        }
    }

    private fun shelfNote(note: JSONObject, change: Change): JSONObject {
        if (change is Change.AddDisc) {
            note.put(DO, "disc").put("wish", change.isWish)
                .put("format", change.disc.format.word).put("artist", change.disc.artist)
                .put("album", change.disc.album)
        } else if (change is Change.AddTitle) {
            note.put(DO, "title").put("line", TitleFile.TITLES.written(change.title))
        } else if (change is Change.AddNote) {
            note.put(DO, "said").put("line", TitleFile.NOTES.written(change.note))
        } else if (change is Change.AddBelonging) {
            note.put(DO, "belonging").put("line", Belonging.FILE.written(change.note))
        } else if (change is Change.AddDiary) {
            note.put(DO, "diary").put("line", change.line.line)
        }
        return note
    }

    private fun ids(songs: List<Track>) = JSONArray(songs.map { it.id })

    private fun json(track: Track) = JSONObject().put("id", track.id)
        .put("serverId", track.serverId).putOpt("path", track.path)
        .putOpt("title", track.title).putOpt("artist", track.artist)
        .putOpt("album", track.album).putOpt("duration", track.duration)

    private fun track(json: JSONObject) = Track(
        id = json.getString("id"),
        serverId = json.optInt("serverId"),
        path = json.words("path"),
        title = json.words("title"),
        artist = json.words("artist"),
        album = json.words("album"),
        duration = json.optInt("duration").takeIf { it > 0 }
    )

    /**
     * Takes the last restore back. What can't be taken back now, such as a change on a server
     * that is away, stays noted; the number of those is given back.
     */
    fun undo(): Int {
        val lines = notes.takeIf { it.exists() }?.readLines().orEmpty()
        val left = lines.asReversed().filter { line ->
            // A line that was cut off belongs to a change that was never made.
            val note = try {
                JSONObject(line)
            } catch (@Suppress("SwallowedException") e: JSONException) {
                return@filter false
            }
            !attempt { takeBack(note) }
        }.asReversed()
        if (left.isEmpty()) {
            notes.delete()
        } else {
            notes.writeText(
                left.joinToString("\n", postfix = "\n")
            )
        }
        return left.size
    }

    private fun takeBack(note: JSONObject): Boolean {
        val what = note.getString(DO)
        if (what in ON_SERVER && note.optInt("server") != (server.id() ?: 0)) return false
        when (what) {
            "plays" -> removePlays(note.getJSONArray("at"))

            "disc" -> removeDisc(note)

            "title", "said", "belonging", "diary" -> removeTitle(what, note.getString("line"))

            "setting" -> settings.set(note.getString("key"), note.opt("before"))

            "widgets" -> settings.widgets.set(
                note.getString("kind"),
                note.strings("before"),
                note.strings("waited")
            )

            "album" -> server.service().unstar(null, albumId = note.getString("id"))

            "artist" -> server.service().unstar(null, artistId = note.getString("id"))

            "list" -> removeList(note)

            "songs" -> removeSongs(note)

            else -> return takeBackOf(track(note.getJSONObject("track")), what, note)
        }
        return true
    }

    private fun takeBackOf(track: Track, what: String, note: JSONObject): Boolean {
        val serverId = TasteBook.placeOf(track).first
        if (serverId != TasteBook.PHONE && serverId != server.id()) return false
        return when (what) {
            "heart" -> heart(track, false)

            "rate" -> stars(track, note.optInt("before"))

            else -> {
                val now = TasteBook(phone.overlay.allTaste()).of(track)
                // Changed since: then it is the user's own choice.
                if (now?.name == note.getString("mark")) {
                    phone.taste.set(track, Mark.named(note.words("before")))
                }
                true
            }
        }
    }

    private fun removePlays(starts: JSONArray) = List(starts.length(), starts::getLong)
        .chunked(SQL_CHUNK).forEach { phone.overlay.deletePlays(it, HistoryFile.RESTORED) }

    private fun removeTitle(what: String, line: String) {
        if (what == "title") {
            TitleFile.TITLES.one(line)?.let(phone.titles::disown)
        } else if (what == "belonging") {
            Belonging.FILE.one(line)?.let(phone.belongings::takeAway)
        } else if (what == "diary") {
            DiaryLine.FILE.one(line)?.let(phone.diary::takeAway)
        } else {
            TitleFile.NOTES.one(line)?.let(phone.titles::forget)
        }
    }

    private fun removeDisc(note: JSONObject) {
        val disc = Disc(
            DiscFormat.of(note.getString("format")) ?: return,
            note.optString("artist"),
            note.getString("album")
        )
        if (note.getBoolean("wish")) phone.shelf.wish(disc, false) else phone.shelf.disown(disc)
    }

    /** Only if it is still exactly what was made. */
    private fun removeList(note: JSONObject) {
        val songs = note.strings("songs")
        server.lists().filter { it.name == note.getString("name") }
            .firstOrNull { list -> server.songsOf(list).map { it.id } == songs }
            ?.let { server.service().deletePlaylist(it.id) }
    }

    private fun removeSongs(note: JSONObject) {
        val list = server.lists().find { it.id == note.getString("id") } ?: return
        val now = server.songsOf(list).map { it.id }
        // The last ones of these, and from the end, so that the places before them stay right.
        note.strings("songs").map(now::lastIndexOf).filter { it >= 0 }.sortedDescending()
            .forEach { server.service().removeSongFromPlaylist(list.id, it) }
    }

    private companion object {
        const val DO = "do"
        const val MOST_STARS = 5
        const val SQL_CHUNK = 500
        val ON_SERVER = setOf("album", "artist", "list", "songs")
    }
}
