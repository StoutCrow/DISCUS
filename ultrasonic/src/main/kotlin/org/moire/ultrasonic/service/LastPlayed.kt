/*
 * LastPlayed.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.isLocalPlaylistId
import org.moire.ultrasonic.data.isOverlayPlaylistId
import org.moire.ultrasonic.data.isSdCardId
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.fragment.TrackCollectionFragmentArgs
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.StringSetting
import timber.log.Timber

/** An album or a playlist, with something whose cover stands for it. */
data class PlayedPage(
    val id: String,
    val name: String,
    val isPlaylist: Boolean,
    val serverId: Int,
    val cover: MusicDirectory.Child?
) {
    /** Whether it can be opened while [server] is the active one. */
    fun isAt(server: Int) =
        serverId == server || isSdCardId(id) || isLocalPlaylistId(id) || isOverlayPlaylistId(id)

    fun toJson(): JSONObject = JSONObject().put("id", id).put("name", name)
        .put("playlist", isPlaylist).put("server", serverId).putOpt("track", cover?.id)
        .putOpt("art", cover?.coverArt).putOpt("path", cover?.path)
        .putOpt("title", cover?.title).putOpt("artist", cover?.artist)
        .putOpt("album", cover?.album)

    companion object {
        fun from(json: JSONObject): PlayedPage {
            val cover = json.text("track")?.let { id ->
                Track(
                    id = id,
                    title = json.text("title"),
                    album = json.text("album"),
                    artist = json.text("artist"),
                    coverArt = json.text("art"),
                    path = json.text("path")
                )
            }
            return PlayedPage(
                json.getString("id"),
                json.getString("name"),
                json.optBoolean("playlist"),
                json.optInt("server"),
                cover
            )
        }

        private fun JSONObject.text(key: String) = optString(key).takeIf { it.isNotEmpty() }
    }
}

/** The albums and playlists that were played from their page, the last one first. */
class LastPlayed(
    private val history: PlayHistory,
    private val albums: LibraryAlbums,
    private val server: () -> Int
) {
    /** The same for the [page] that shows them; other kinds of lists are not remembered. */
    fun add(page: TrackCollectionFragmentArgs, songs: List<Track>) {
        val playlist = page.playlistId
        val id = playlist ?: page.id?.takeIf { page.isAlbum }
        val name = page.playlistName ?: SongText.album(page.name)
        if (id != null && name != null) add(id, name, isPlaylist = playlist != null, songs)
    }

    /** Remembers that [songs], a whole album or playlist, are played from now on. */
    fun add(id: String, name: String, isPlaylist: Boolean, songs: List<Track>) {
        val cover = songs.firstOrNull { !it.coverArt.isNullOrEmpty() } ?: songs.firstOrNull()
        val page = PlayedPage(id, name, isPlaylist, server(), cover)
        write(listOf(page) + read().filterNot { it.id == id && it.serverId == page.serverId })
    }

    fun remove(playlistId: String) = write(read().filterNot { it.id == playlistId })

    /** Filled up with the albums of the songs played last, then with new ones. */
    suspend fun load(size: Int): List<PlayedPage> = withContext(Dispatchers.IO) {
        val here = server()
        var pages = read().filter { it.isAt(here) }
        if (pages.size < size) pages = join(pages, heard().filter { it.isAt(here) })
        if (pages.size < size) pages = join(pages, newest(size))
        pages.take(size)
    }

    private fun join(first: List<PlayedPage>, more: List<PlayedPage>) =
        (first + more).distinctBy { it.id }

    private suspend fun heard(): List<PlayedPage> {
        val since = System.currentTimeMillis() - TimeUnit.DAYS.toMillis(HEARD_DAYS)
        return history.since(since).first().sortedByDescending { it.startedAt }.mapNotNull { play ->
            val album = SongText.album(play.album) ?: return@mapNotNull null
            val id = play.albumId ?: return@mapNotNull null
            PlayedPage(id, album, false, play.serverId, play.toTrack())
        }
    }

    private suspend fun newest(size: Int) = albums.load(AlbumListType.NEWEST, size)
        .mapNotNull { album ->
            SongText.album(album.title)?.let { PlayedPage(album.id, it, false, server(), album) }
        }

    private fun read(): List<PlayedPage> = try {
        val saved = JSONArray(pages.ifEmpty { "[]" })
        List(saved.length()) { PlayedPage.from(saved.getJSONObject(it)) }
    } catch (e: JSONException) {
        Timber.w(e, "What was played last can't be read")
        emptyList()
    }

    private fun write(list: List<PlayedPage>) {
        pages = JSONArray(list.take(KEPT).map { it.toJson() }).toString()
    }

    private companion object {
        const val KEPT = 12
        const val HEARD_DAYS = 60L
        var pages by StringSetting("last_played_pages", "")
    }
}
