/*
 * MusicService.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import java.io.InputStream
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Artist
import org.moire.ultrasonic.domain.Bookmark
import org.moire.ultrasonic.domain.ChatMessage
import org.moire.ultrasonic.domain.Genre
import org.moire.ultrasonic.domain.Index
import org.moire.ultrasonic.domain.JukeboxStatus
import org.moire.ultrasonic.domain.Lyrics
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.MusicFolder
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.PodcastsChannel
import org.moire.ultrasonic.domain.SearchCriteria
import org.moire.ultrasonic.domain.SearchResult
import org.moire.ultrasonic.domain.Share
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.domain.UserInfo
import org.moire.ultrasonic.lyrics.LyricsDoc

@Suppress("TooManyFunctions")
interface MusicService {
    @Throws(Exception::class)
    fun ping()

    @Throws(Exception::class)
    fun isLicenseValid(): Boolean

    @Throws(Exception::class)
    fun getGenres(refresh: Boolean): List<Genre>

    @Throws(Exception::class)
    fun star(id: String?, albumId: String? = null, artistId: String? = null)

    @Throws(Exception::class)
    fun unstar(id: String?, albumId: String? = null, artistId: String? = null)

    @Throws(Exception::class)
    fun setRating(id: String, rating: Int)

    @Throws(Exception::class)
    fun getMusicFolders(refresh: Boolean): List<MusicFolder>

    @Throws(Exception::class)
    fun getIndexes(musicFolderId: String?, refresh: Boolean): List<Index>

    @Throws(Exception::class)
    fun getArtists(refresh: Boolean): List<Artist>

    @Throws(Exception::class)
    fun getMusicDirectory(id: String, name: String?, refresh: Boolean): MusicDirectory

    @Throws(Exception::class)
    fun getAlbumsOfArtist(id: String, name: String?, refresh: Boolean): List<Album>

    @Throws(Exception::class)
    fun getAlbumAsDir(id: String, name: String?, refresh: Boolean): MusicDirectory

    @Throws(Exception::class)
    fun getAlbum(id: String, name: String?, refresh: Boolean): Album?

    @Throws(Exception::class)
    fun search(criteria: SearchCriteria): SearchResult?

    @Throws(Exception::class)
    fun getPlaylist(id: String, name: String): MusicDirectory

    @Throws(Exception::class)
    fun getPodcastsChannels(refresh: Boolean): List<PodcastsChannel>

    @Throws(Exception::class)
    fun getPlaylists(refresh: Boolean): List<Playlist>

    @Throws(Exception::class)
    fun createPlaylist(id: String?, name: String?, tracks: List<Track>)

    /**
     * Like [createPlaylist], but returns the id of the playlist when the server's answer names
     * it (newer servers do), or null when it does not.
     */
    @Throws(Exception::class)
    fun createPlaylistReturningId(id: String?, name: String?, tracks: List<Track>): String? {
        createPlaylist(id, name, tracks)
        return null
    }

    /**
     * What an OpenSubsonic server says about itself. Throws when the server has no such method
     * (see [org.moire.ultrasonic.sync.CapabilityProbe] for how errors are read).
     */
    @Throws(Exception::class)
    fun getOpenSubsonicExtensions(): OpenSubsonicInfo =
        throw UnsupportedOperationException("getOpenSubsonicExtensions")

    @Throws(Exception::class)
    fun deletePlaylist(id: String)

    @Throws(Exception::class)
    fun updatePlaylist(id: String, name: String?, comment: String?, pub: Boolean)

    @Throws(Exception::class)
    fun addSongToPlaylist(playlistId: String, songId: String)

    /** The lists that hold the user's likes and dislikes; [getPlaylists] leaves them out. */
    @Throws(Exception::class)
    fun getTasteLists(): List<Playlist> = emptyList()

    @Throws(Exception::class)
    fun getTasteSongs(listId: String): List<Track> = emptyList()

    /** Removes the song at [index] (0 based, in the playlist's order). */
    @Throws(Exception::class)
    fun removeSongFromPlaylist(playlistId: String, index: Int)

    @Throws(Exception::class)
    fun getLyrics(artist: String, title: String): Lyrics?

    /** OpenSubsonic getLyricsBySongId; null when the server has no lyrics (or no support). */
    @Throws(Exception::class)
    fun getStructuredLyrics(songId: String): LyricsDoc?

    /** [timeMs] is when the song was played, for submissions that are sent late. */
    @Throws(Exception::class)
    fun scrobble(id: String, submission: Boolean, timeMs: Long? = null)

    /** The queue the server keeps for this user, or null when there is none. */
    @Throws(Exception::class)
    fun getPlayQueue(): ServerQueue? = throw UnsupportedOperationException("getPlayQueue")

    /** [ids] in the order they play; must not be empty, which would clear the queue. */
    @Throws(Exception::class)
    fun savePlayQueue(ids: List<String>, index: Int, positionMs: Long): Unit =
        throw UnsupportedOperationException("savePlayQueue")

    /** getSimilarSongs2 for a song, album or artist id. */
    @Throws(Exception::class)
    fun getSimilarSongs(id: String, count: Int): List<Track>

    @Throws(Exception::class)
    fun getTopSongs(artist: String, count: Int): List<Track>

    @Throws(Exception::class)
    fun getAlbumList(
        type: AlbumListType,
        size: Int,
        offset: Int,
        musicFolderId: String?
    ): List<Album>

    @Throws(Exception::class)
    fun getAlbumList2(
        type: AlbumListType,
        size: Int,
        offset: Int,
        genre: String? = null,
        musicFolderId: String?
    ): List<Album>

    @Throws(Exception::class)
    fun getRandomSongs(size: Int): MusicDirectory

    @Throws(Exception::class)
    fun getSongsByGenre(genre: String, count: Int, offset: Int): MusicDirectory

    /** One page of every song in the library. */
    @Throws(Exception::class)
    fun getSongs(count: Int, offset: Int): MusicDirectory

    @Throws(Exception::class)
    fun getStarred(): SearchResult

    @Throws(Exception::class)
    fun getStarred2(): SearchResult

    /**
     * Return response [InputStream] and a [Boolean] that indicates if this response is
     * partial.
     */
    @Throws(Exception::class)
    fun getDownloadInputStream(
        song: Track,
        offset: Long,
        maxBitrate: Int,
        save: Boolean
    ): Pair<InputStream, Boolean>

    @Throws(Exception::class)
    fun getStreamUrl(id: String, maxBitRate: Int?, format: String?): String?

    fun isJukeboxAvailable(): Boolean

    @Throws(Exception::class)
    fun updateJukeboxPlaylist(ids: List<String>): JukeboxStatus

    @Throws(Exception::class)
    fun skipJukebox(index: Int, offsetSeconds: Int): JukeboxStatus

    @Throws(Exception::class)
    fun stopJukebox(): JukeboxStatus

    @Throws(Exception::class)
    fun clearJukebox(): JukeboxStatus

    @Throws(Exception::class)
    fun startJukebox(): JukeboxStatus

    @Throws(Exception::class)
    fun getJukeboxStatus(): JukeboxStatus

    @Throws(Exception::class)
    fun setJukeboxGain(gain: Float): JukeboxStatus

    @Throws(Exception::class)
    fun getShares(refresh: Boolean): List<Share>

    @Throws(Exception::class)
    fun getChatMessages(since: Long?): List<ChatMessage?>?

    @Throws(Exception::class)
    fun addChatMessage(message: String)

    @Throws(Exception::class)
    fun getBookmarks(): List<Bookmark>

    @Throws(Exception::class)
    fun deleteBookmark(id: String)

    @Throws(Exception::class)
    fun createBookmark(id: String, position: Int)

    @Throws(Exception::class)
    fun getVideos(refresh: Boolean): MusicDirectory?

    @Throws(Exception::class)
    fun getUser(username: String): UserInfo

    @Throws(Exception::class)
    fun createShare(ids: List<String>, description: String?, expires: Long?): List<Share>

    @Throws(Exception::class)
    fun deleteShare(id: String)

    @Throws(Exception::class)
    fun updateShare(id: String, description: String?, expires: Long?)

    @Throws(Exception::class)
    fun getPodcastEpisodes(podcastChannelId: String?): MusicDirectory?
}
