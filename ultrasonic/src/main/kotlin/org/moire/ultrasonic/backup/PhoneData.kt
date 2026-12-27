/*
 * PhoneData.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.backup

import org.json.JSONArray
import org.json.JSONObject
import org.moire.ultrasonic.data.LocalStars
import org.moire.ultrasonic.data.SdCardLibraryDao
import org.moire.ultrasonic.data.SdOverlayStates
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.toTrack
import org.moire.ultrasonic.diary.Diary
import org.moire.ultrasonic.diary.DiaryLine
import org.moire.ultrasonic.discs.Belonging
import org.moire.ultrasonic.discs.Belongings
import org.moire.ultrasonic.discs.DiscDevice
import org.moire.ultrasonic.discs.DiscFile
import org.moire.ultrasonic.discs.DiscShelf
import org.moire.ultrasonic.discs.TitleFile
import org.moire.ultrasonic.discs.TitleShelf
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.HistoryFile
import org.moire.ultrasonic.service.Mark
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.Taste
import org.moire.ultrasonic.service.TasteBook
import timber.log.Timber

/** The server in use. */
class BackupServer(
    /** Null without one, or when the app is offline. */
    val id: () -> Int?,
    val user: () -> String,
    val service: () -> MusicService,
    val songs: () -> List<Track>
) {
    fun lists(): List<Playlist> = service().getPlaylists(true)
        .filter { it.owner.isEmpty() || it.owner.equals(user(), ignoreCase = true) }

    fun songsOf(list: Playlist): List<Track> = service().getPlaylist(list.id, list.name).getTracks()
}

/** What the app keeps on the phone. */
@Suppress("LongParameterList") // Koin puts them in
class PhoneData(
    val overlay: OverlayDao,
    private val sd: SdCardLibraryDao,
    val shelf: DiscShelf,
    val titles: TitleShelf,
    val taste: Taste,
    private val stars: LocalStars,
    val belongings: Belongings,
    val diary: Diary
) {
    fun diary(): List<DiaryLine> {
        diary.refresh()
        return diary.state.value.lines
    }

    fun belongings(): Belongings.State {
        belongings.refresh()
        return belongings.state.value
    }

    fun discs(): DiscShelf.State {
        shelf.refresh() // until then it shows nothing
        return shelf.state.value
    }

    fun titles(): TitleShelf.State {
        titles.refresh()
        return titles.state.value
    }

    /** The songs on the phone, with their hearts and ratings. */
    fun songs(): List<Track> {
        val entries = sd.all()
        val states = SdOverlayStates(overlay).byPath(entries.map { it.path })
        val old = stars.ids()
        return entries.map { entry ->
            val state = states[entry.path]
            entry.toTrack().apply {
                starred = state?.starred == true || id in old
                userRating = state?.rating
            }
        }
    }
}

/** Puts a backup together. Blocks. */
class BackupMaker(
    private val phone: PhoneData,
    private val server: BackupServer,
    private val settings: PhoneSettings,
    private val device: DiscDevice
) {
    /** [noServer] is said in the backup when what is on the server could not be read. */
    fun make(time: Long, noServer: String): BackupFile {
        val texts = LinkedHashMap<String, String>()
        val likes = JSONObject()
        val songs = phone.songs()
        // Without permission for the files there are none, which doesn't mean no hearts.
        if (songs.isNotEmpty()) likes.put("device", ofPhone(songs))
        val fromServer = fromServer()
        if (fromServer != null) {
            likes.put("server", fromServer.first)
            texts[BackupFile.PLAYLISTS] = fromServer.second.toString()
        }
        if (likes.length() > 0) texts[BackupFile.LIKES] = likes.toString()

        val (owned, wanted) = phone.discs()
        texts[BackupFile.DISCS] = DiscFile.OWNED.text(device.id(), device.name, owned)
        texts[BackupFile.WISHES] = DiscFile.WISHES.text(device.id(), device.name, wanted)
        val (titles, _, notes) = phone.titles()
        texts[BackupFile.TITLES] = TitleFile.TITLES.text(device, titles)
        texts[BackupFile.NOTES] = TitleFile.NOTES.text(device, notes.filter { !it.removed })
        texts[BackupFile.BELONGINGS] = Belonging.FILE.text(device, phone.belongings().all.values)
        texts[BackupFile.DIARY] = DiaryLine.FILE.text(device, phone.diary())
        texts[BackupFile.HISTORY] = HistoryFile.header(device.id(), device.name) +
            phone.overlay.allPlays().joinToString("", transform = HistoryFile::line)
        texts[BackupFile.PHONE] = JSONObject()
            .put("settings", settings.save()).put("widgets", settings.saveWidgets()).toString()

        val notSaved = listOfNotNull(noServer.takeIf { fromServer == null })
        return BackupFile(BackupFile.about(device.id(), device.name, time, notSaved), texts)
    }

    private fun ofPhone(songs: List<Track>): JSONObject {
        val book = TasteBook(phone.overlay.allTaste().filter { it.serverId == TasteBook.PHONE })
        val rated = songs.filter { (it.userRating ?: 0) > 0 }.map {
            JSONObject().put("song", SavedSong.json(it)).put("rating", it.userRating)
        }
        return JSONObject()
            .put("hearted", SavedSong.list(songs.filter { it.starred }))
            .put("liked", SavedSong.list(songs.filter { book.of(it) == Mark.LIKE }))
            .put("disliked", SavedSong.list(songs.filter { book.of(it) == Mark.DISLIKE }))
            .put("ratings", JSONArray(rated))
    }

    /** The likes and the playlists; null unless all of it could be read. */
    @Suppress("TooGenericExceptionCaught")
    private fun fromServer(): Pair<JSONObject, JSONObject>? {
        if (server.id() == null) return null
        return try {
            likes() to playlists()
        } catch (e: Exception) {
            // Class name only: messages of network errors can carry the server's host name.
            Timber.i("The server is not in the backup: %s", e.javaClass.simpleName)
            null
        }
    }

    private fun likes(): JSONObject {
        val service = server.service()
        val starred = service.getStarred2()
        val lists = service.getTasteLists()
        fun marked(mark: Mark) = lists.filter { it.name == mark.listName }
            .flatMap { service.getTasteSongs(it.id) }
        val albums = starred.albums.map {
            JSONObject().put("artist", it.artist.orEmpty()).put("album", it.title.orEmpty())
        }
        return JSONObject()
            .put("hearted", SavedSong.list(starred.songs))
            .put("liked", SavedSong.list(marked(Mark.LIKE)))
            .put("disliked", SavedSong.list(marked(Mark.DISLIKE)))
            .put("albums", JSONArray(albums))
            .put("artists", JSONArray(starred.artists.mapNotNull { it.name }))
    }

    private fun playlists(): JSONObject {
        val lists = server.lists().map {
            JSONObject().put("name", it.name).put("songs", SavedSong.list(server.songsOf(it)))
        }
        return JSONObject().put("playlists", JSONArray(lists))
    }
}
