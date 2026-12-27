/*
 * RestorePlan.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.backup

import androidx.annotation.StringRes
import org.json.JSONObject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.overlay.PlayRow
import org.moire.ultrasonic.data.sortKey
import org.moire.ultrasonic.diary.DiaryLine
import org.moire.ultrasonic.discs.Belonging
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscFile
import org.moire.ultrasonic.discs.Title
import org.moire.ultrasonic.discs.TitleFile
import org.moire.ultrasonic.discs.TitleNote
import org.moire.ultrasonic.domain.SearchCriteria
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.HistoryFile
import org.moire.ultrasonic.service.Mark
import org.moire.ultrasonic.service.TasteBook
import timber.log.Timber

/** What a backup holds, as the user picks from it. */
enum class RestoreKind(@param:StringRes val title: Int) {
    LIKES(R.string.backup_likes),
    RATINGS(R.string.backup_ratings),
    PLAYLISTS(R.string.backup_playlists),
    DISCS(R.string.backup_discs),
    PLAYS(R.string.backup_plays),
    SETTINGS(R.string.backup_settings)
}

/** One thing a restore would do. */
sealed interface Change {
    val kind: RestoreKind

    /** Something else is here in its place. */
    val differs: Boolean get() = false

    data class Heart(val track: Track) : Change {
        override val kind = RestoreKind.LIKES
    }

    data class HeartAlbum(val id: String) : Change {
        override val kind = RestoreKind.LIKES
    }

    data class HeartArtist(val id: String) : Change {
        override val kind = RestoreKind.LIKES
    }

    data class SetMark(val track: Track, val mark: Mark, val before: Mark?) : Change {
        override val kind = RestoreKind.LIKES
        override val differs = before != null
    }

    data class Rate(val track: Track, val rating: Int, val before: Int?) : Change {
        override val kind = RestoreKind.RATINGS
        override val differs = before != null
    }

    data class NewList(val name: String, val songs: List<Track>) : Change {
        override val kind = RestoreKind.PLAYLISTS
    }

    /** The missing [songs] of a list that had [size] of them. */
    data class LongerList(val id: String, val name: String, val size: Int, val songs: List<Track>) :
        Change {
        override val kind = RestoreKind.PLAYLISTS
        override val differs = true
    }

    data class AddDisc(val disc: Disc, val isWish: Boolean) : Change {
        override val kind = RestoreKind.DISCS
    }

    data class AddTitle(val title: Title) : Change {
        override val kind = RestoreKind.DISCS
    }

    data class AddNote(val note: TitleNote) : Change {
        override val kind = RestoreKind.DISCS
    }

    data class AddBelonging(val note: Belonging) : Change {
        override val kind = RestoreKind.DISCS
    }

    class AddDiary(val line: DiaryLine) : Change {
        override val kind = RestoreKind.DISCS
    }

    data class AddPlay(val play: PlayRow) : Change {
        override val kind = RestoreKind.PLAYS
    }

    /** [isMissing]: the backup has more of this [widget] than the home screen. */
    data class SetWidgets(val widget: String, val choices: List<String>, val isMissing: Boolean) :
        Change {
        override val kind = RestoreKind.SETTINGS
    }

    data class ChangeSetting(val key: String, val value: Any) : Change {
        override val kind = RestoreKind.SETTINGS
    }
}

/** [missing] counts the songs that are not here; [noServer]: what is for the server had to wait. */
class RestorePlan(
    val changes: List<Change>,
    val missing: Map<RestoreKind, Int>,
    val noServer: Boolean,
    val isFromDesktop: Boolean
)

/** Works out what a backup would change here. Changes nothing itself. Blocks. */
class RestorePlanner(
    private val phone: PhoneData,
    private val server: BackupServer,
    private val settings: PhoneSettings,
    /** The plays that came from other devices. */
    private val theirs: () -> List<PlayRow>
) {
    private val changes = ArrayList<Change>()
    private val missing = HashMap<RestoreKind, Int>()

    fun plan(backup: BackupFile): RestorePlan {
        changes.clear()
        missing.clear()
        val likes = backup.json(BackupFile.LIKES)
        likes?.optJSONObject("device")?.let(::onPhone)
        val serverLikes = likes?.optJSONObject("server")
        val lists = backup.json(BackupFile.PLAYLISTS)
        val noServer = (serverLikes != null || lists != null) && !onServer(serverLikes, lists)
        discs(backup)
        plays(backup)
        val own = backup.json(BackupFile.PHONE)
        own?.optJSONObject("settings")?.let { saved ->
            changes += settings.changes(saved).map { Change.ChangeSetting(it.key, it.value) }
        }
        own?.optJSONObject("widgets")?.let { changes += settings.widgetChanges(it) }
        return RestorePlan(changes.toList(), missing.toMap(), noServer, backup.isFromDesktop)
    }

    private fun miss(kind: RestoreKind) = missing.merge(kind, 1, Int::plus)

    private fun onPhone(likes: JSONObject) {
        val songs = phone.songs()
        val book = TasteBook(phone.overlay.allTaste())
        likes(likes, book) { it.onPhone(songs) }
        likes.objects("ratings").forEach { entry ->
            val rating = entry.optInt("rating").takeIf { it in 1..MOST_STARS } ?: return@forEach
            val saved = entry.optJSONObject("song")?.let(SavedSong::of) ?: return@forEach
            val track = saved.onPhone(songs)
            when {
                track == null -> miss(RestoreKind.RATINGS)

                track.userRating != rating -> changes += Change.Rate(
                    track,
                    rating,
                    track.userRating?.takeIf { it > 0 }
                )
            }
        }
    }

    /** A heart stands above the marks, and a song on a server keeps the mark it has there. */
    private fun likes(likes: JSONObject, book: TasteBook, find: (SavedSong) -> Track?) {
        val hearted = HashSet<String>()
        fun each(key: String, act: (Track) -> Unit) = likes.songs(key).forEach { saved ->
            find(saved)?.let(act) ?: miss(RestoreKind.LIKES)
        }
        each("hearted") { track ->
            hearted += track.id
            if (!track.starred) changes += Change.Heart(track)
        }
        listOf("disliked" to Mark.DISLIKE, "liked" to Mark.LIKE).forEach { (key, mark) ->
            each(key) { track ->
                val now = book.of(track)
                val isFixed = now != null && !isOnPhone(track)
                val isKept = track.starred || now == mark || isFixed
                if (!isKept && hearted.add(track.id)) {
                    changes += Change.SetMark(track, mark, now)
                }
            }
        }
    }

    private fun isOnPhone(track: Track) = TasteBook.placeOf(track).first == TasteBook.PHONE

    /** False when there is no server to compare with. */
    @Suppress("TooGenericExceptionCaught")
    private fun onServer(likes: JSONObject?, lists: JSONObject?): Boolean {
        if (server.id() == null) return false
        val before = changes.size
        val missed = HashMap(missing)
        return try {
            val starred = server.service().getStarred2()
            val hearted = starred.songs.mapTo(HashSet()) { it.id }
            val songs = server.songs()
            songs.forEach { it.starred = it.id in hearted }
            if (likes != null) {
                likes(likes, phone.taste.fresh()) { it.onServer(songs) }
                albums(likes, starred.albums.mapTo(HashSet()) { it.id })
                artists(likes, starred.artists.mapTo(HashSet()) { it.id })
            }
            lists?.let { playlists(it, songs) }
            true
        } catch (e: Exception) {
            // Class name only: messages of network errors can carry the server's host name.
            Timber.i("Nothing for the server is restored: %s", e.javaClass.simpleName)
            changes.subList(before, changes.size).clear()
            missing.clear()
            missing.putAll(missed)
            false
        }
    }

    private fun albums(likes: JSONObject, hearted: Set<String>) {
        likes.objects("albums").forEach { saved ->
            val name = saved.words("album") ?: return@forEach
            val artist = sortKey(saved.words("artist"))
            val found = server.service().search(SearchCriteria(name, 0, HITS, 0))?.albums.orEmpty()
                .filter { sortKey(it.title) == sortKey(name) && sortKey(it.artist) == artist }
            val album = found.singleOrNull()
            when {
                found.any { it.id in hearted } -> Unit
                album == null -> miss(RestoreKind.LIKES)
                else -> changes += Change.HeartAlbum(album.id)
            }
        }
    }

    private fun artists(likes: JSONObject, hearted: Set<String>) {
        likes.strings("artists").forEach { name ->
            val found = server.service().search(SearchCriteria(name, HITS, 0, 0))?.artists.orEmpty()
                .filter { sortKey(it.name) == sortKey(name) }
            val artist = found.singleOrNull()
            when {
                found.any { it.id in hearted } -> Unit
                artist == null -> miss(RestoreKind.LIKES)
                else -> changes += Change.HeartArtist(artist.id)
            }
        }
    }

    private fun playlists(saved: JSONObject, songs: List<Track>) {
        val here = server.lists().groupBy { sortKey(it.name) }
        saved.objects("playlists").forEach { list ->
            val name = list.words("name") ?: return@forEach
            val found = list.songs("songs").mapNotNull { song ->
                song.onServer(songs).also { if (it == null) miss(RestoreKind.PLAYLISTS) }
            }
            val same = here[sortKey(name)].orEmpty()
            when {
                Mark.entries.any { it.listName == name } || found.isEmpty() -> Unit

                same.isEmpty() -> changes += Change.NewList(name, found)

                // Which of two lists with one name is meant can't be told.
                same.size == 1 -> {
                    val now = server.songsOf(same[0])
                    val ids = now.mapTo(HashSet()) { it.id }
                    val new = found.filter { it.id !in ids }
                    if (new.isNotEmpty()) {
                        changes += Change.LongerList(same[0].id, same[0].name, now.size, new)
                    }
                }
            }
        }
    }

    private fun discs(backup: BackupFile) {
        val (owned, wanted) = phone.discs()
        val had = owned.mapTo(HashSet()) { it.key }
        val wished = wanted.mapTo(HashSet()) { it.key }
        backup.text(BackupFile.DISCS)?.let(DiscFile.OWNED::discs).orEmpty()
            .filter { !it.removed && had.add(it.key) }
            .forEach { changes += Change.AddDisc(it, isWish = false) }
        // What is owned by now is no wish any more.
        backup.text(BackupFile.WISHES)?.let(DiscFile.WISHES::discs).orEmpty()
            .filter { !it.removed && it.key !in had && wished.add(it.key) }
            .forEach { changes += Change.AddDisc(it, isWish = true) }
        val here = phone.titles()
        val titles = here.titles.mapTo(HashSet()) { it.key }
        backup.text(BackupFile.TITLES)?.let(TitleFile.TITLES::content)?.known.orEmpty()
            .filter { !it.removed && titles.add(it.key) }
            .forEach { changes += Change.AddTitle(it) }
        val said = here.notes.filter { !it.removed }.mapTo(HashSet()) { it.key }
        backup.text(BackupFile.NOTES)?.let(TitleFile.NOTES::content)?.known.orEmpty()
            .filter { !it.removed && said.add(it.key) }
            .forEach { changes += Change.AddNote(it) }
        val known = phone.belongings().all.keys.toHashSet()
        backup.text(BackupFile.BELONGINGS)?.let(Belonging.FILE::content)?.known.orEmpty()
            .filter { !it.removed && known.add(it.key) }
            .forEach { changes += Change.AddBelonging(it) }
        val written = phone.diary().mapTo(HashSet()) { it.key }
        backup.text(BackupFile.DIARY)?.let(DiaryLine.FILE::content)?.known.orEmpty()
            .filter { !it.removed && written.add(it.key) }
            .forEach { changes += Change.AddDiary(it) }
    }

    private fun plays(backup: BackupFile) {
        val saved = backup.text(BackupFile.HISTORY)?.let(HistoryFile::parse) ?: return
        val mine = phone.overlay.allPlays().mapTo(HashSet()) { it.startedAt }
        val others = theirs().mapTo(HashSet()) { it.startedAt to it.title }
        saved.plays.filter { it.startedAt !in mine && it.startedAt to it.title !in others }
            .forEach {
                changes += Change.AddPlay(it.copy(serverId = HistoryFile.RESTORED))
            }
    }

    private companion object {
        const val MOST_STARS = 5
        const val HITS = 20
    }
}
