/*
 * TvLibrary.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import java.io.IOException
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.ArtistOrIndex
import org.moire.ultrasonic.domain.Genre
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.PodcastsChannel
import org.moire.ultrasonic.domain.SearchCriteria
import org.moire.ultrasonic.domain.SearchResult
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.MusicServiceFactory
import timber.log.Timber

/** The server's lists, whether it is browsed by tags or by folders. All calls may throw. */
class TvLibrary(
    private val services: MusicServiceFactory,
    private val activeServer: ActiveServerProvider
) {
    val byTags get() = activeServer.shouldUseId3Tags()

    private suspend fun <T> ask(call: () -> T): T = withContext(Dispatchers.IO) { call() }

    suspend fun artists(): List<ArtistOrIndex> = ask {
        val service = services.getMusicService()
        if (byTags) service.getArtists(false) else service.getIndexes(null, false)
    }

    suspend fun albumsOf(artist: ArtistOrIndex): List<MusicDirectory.Child> = ask {
        val service = services.getMusicService()
        if (byTags) {
            service.getAlbumsOfArtist(artist.id, artist.name, false)
        } else {
            service.getMusicDirectory(artist.id, artist.name, false).getChildren()
        }
    }

    /** The artist's other albums; folders have no way to ask. */
    suspend fun moreBy(artistId: String, name: String?): List<Album> = ask {
        if (byTags) {
            services.getMusicService().getAlbumsOfArtist(artistId, name, false)
        } else {
            emptyList()
        }
    }

    /** What is in an album or folder: songs, or with folders also more folders. */
    suspend fun contentsOf(entry: MusicDirectory.Child): List<MusicDirectory.Child> = ask {
        val service = services.getMusicService()
        val name = entry.title ?: entry.album
        if (byTags) {
            service.getAlbumAsDir(entry.id, name, false).getChildren()
        } else {
            service.getMusicDirectory(entry.id, name, false).getChildren()
        }
    }

    suspend fun allAlbums(): List<Album> = ask {
        val service = services.getMusicService()
        val all = ArrayList<Album>()
        do {
            val type = AlbumListType.SORTED_BY_NAME
            val page = if (byTags) {
                service.getAlbumList2(type, PAGE, all.size, null, null)
            } else {
                service.getAlbumList(type, PAGE, all.size, null)
            }
            all += page
        } while (page.size == PAGE && all.size < MOST)
        all
    }

    suspend fun genres(): List<Genre> = ask { services.getMusicService().getGenres(false) }

    suspend fun songsOfGenre(genre: String): List<Track> = ask {
        services.getMusicService().getSongsByGenre(genre, PAGE, 0).getTracks()
    }

    suspend fun favorites(): List<Track> = ask {
        val service = services.getMusicService()
        (if (byTags) service.getStarred2() else service.getStarred()).songs
    }

    suspend fun randomSongs(): List<Track> = ask {
        services.getMusicService().getRandomSongs(FOUND_SONGS).getTracks()
    }

    suspend fun playlists(): List<Playlist> = ask { services.getMusicService().getPlaylists(true) }

    suspend fun songsOf(playlist: Playlist): List<Track> = ask {
        services.getMusicService().getPlaylist(playlist.id, playlist.name).getTracks()
    }

    /** The songs of a list in a new order, or without some. */
    suspend fun rewrite(playlist: Playlist, songs: List<Track>) = ask {
        services.getMusicService().createPlaylist(playlist.id, playlist.name, songs)
    }

    suspend fun create(name: String, songs: List<Track>) = ask {
        services.getMusicService().createPlaylist(null, name, songs)
    }

    suspend fun add(playlist: Playlist, songs: List<Track>) = ask {
        songs.forEach { services.getMusicService().addSongToPlaylist(playlist.id, it.id) }
    }

    suspend fun rename(playlist: Playlist, name: String) = ask {
        services.getMusicService()
            .updatePlaylist(playlist.id, name, playlist.comment, playlist.public ?: false)
    }

    suspend fun remove(playlist: Playlist, index: Int) = ask {
        services.getMusicService().removeSongFromPlaylist(playlist.id, index)
    }

    suspend fun delete(playlist: Playlist) = ask {
        services.getMusicService().deletePlaylist(playlist.id)
    }

    /** What the server knows of an artist; nothing when it knows nothing or cannot say. */
    suspend fun topSongs(artist: String?): List<Track> = maybe {
        services.getMusicService().getTopSongs(artist.orEmpty(), TOP)
    }

    suspend fun similarTo(id: String): List<Track> = maybe {
        services.getMusicService().getSimilarSongs(id, FOUND_SONGS)
    }

    private suspend fun maybe(call: () -> List<Track>): List<Track> = try {
        ask(call)
    } catch (cancelled: CancellationException) {
        throw cancelled
    } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
        Timber.w(e, "The server could not tell")
        emptyList()
    }

    suspend fun songsIn(entries: List<MusicDirectory.Child>): List<Track> = entries.flatMap {
        if (it is Track && !it.isDirectory) listOf(it) else contentsOf(it).filterIsInstance<Track>()
    }.filterNot { it.isDirectory }

    /** A server without podcasts answers with an error of its own, which is no lost connection. */
    suspend fun podcasts(): List<PodcastsChannel> = ask {
        try {
            services.getMusicService().getPodcastsChannels(true)
        } catch (error: IOException) {
            if (error.javaClass != IOException::class.java) throw error
            emptyList()
        }
    }

    suspend fun episodesOf(channel: PodcastsChannel): List<Track> = ask {
        services.getMusicService().getPodcastEpisodes(channel.id)?.getTracks().orEmpty()
    }

    suspend fun search(query: String): SearchResult = ask {
        services.getMusicService().search(SearchCriteria(query, FOUND, FOUND, FOUND_SONGS))
            ?: SearchResult()
    }

    private companion object {
        const val PAGE = 500
        const val MOST = 5000
        const val FOUND = 20
        const val TOP = 10
        const val FOUND_SONGS = 50
    }
}
