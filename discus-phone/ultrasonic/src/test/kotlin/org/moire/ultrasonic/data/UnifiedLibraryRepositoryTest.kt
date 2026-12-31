/*
 * UnifiedLibraryRepositoryTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.data

import kotlin.random.Random
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Artist
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Track

class UnifiedLibraryRepositoryTest {
    @Test
    fun `sd artist already on the server is not listed twice`() {
        val server = listOf(Artist(id = "1", name = "Abba"))
        val sd = listOf(SdArtistRow("abba ", "abba", 1), SdArtistRow("Queen", "queen", 2))

        mergeArtists(server, sd).map { it.name } shouldBeEqualTo listOf("Abba", "Queen")
    }

    @Test
    fun `sd album already on the server is not listed twice`() {
        val server = listOf(Album(id = "1", album = "Arrival", name = "Arrival", artist = "ABBA"))
        val sd = listOf(
            SdAlbumRow("Arrival", "arrival", "Abba", "abba", 10, 2000),
            SdAlbumRow("Waterloo", "waterloo", "Abba", "abba", 10, 2000)
        )

        mergeAlbums(server, sd).map { it.album } shouldBeEqualTo listOf("Arrival", "Waterloo")
    }

    @Test
    fun `a server album with only a title is matched too`() {
        val server = listOf(Album(id = "1", album = "", title = "Arrival", artist = "ABBA"))
        val sd = listOf(SdAlbumRow("Arrival", "arrival", "Abba", "abba", 10, 2000))

        mergeAlbums(server, sd).map { it.id } shouldBeEqualTo listOf("1")
    }

    @Test
    fun `an album without disc numbers on some songs stays in track order`() {
        val songs = listOf(track("B", no = 2), track("A", no = 1).apply { discNumber = 1 })

        songs.sortedWith(albumOrder).map { it.title } shouldBeEqualTo listOf("A", "B")
    }

    private fun track(
        title: String,
        artist: String = "Abba",
        album: String = "Arrival",
        no: Int? = null,
        id: String = title
    ) = Track(id = id, title = title, artist = artist, album = album, track = no)

    @Test
    fun `sd tracks join a server album, the server copy wins`() {
        val server = listOf(track("Dancing Queen", no = 2), track("Knowing Me", no = 3))
        val sd = listOf(
            track("dancing queen ", id = "local-sd:vol:1", no = 2),
            track("Fernando", id = "local-sd:vol:2", no = 1)
        )

        val merged = mergeAlbumTracks(server, sd).map { it.id }

        merged shouldBeEqualTo listOf("local-sd:vol:2", "Dancing Queen", "Knowing Me")
    }

    @Test
    fun `same album name by another artist is not merged`() {
        val server = listOf(track("Dancing Queen"))
        val sd = listOf(track("Hits", artist = "Queen", id = "local-sd:vol:9"))

        mergeAlbumTracks(server, sd) shouldBeEqualTo server
    }

    @Test
    fun `album merge leaves non-track children alone`() {
        val server = listOf(Album(id = "a1", album = "Disc 2", artist = "Abba"))

        mergeAlbumTracks(server, listOf(track("Fernando", id = "local-sd:vol:2"))) shouldBeEqualTo
            server
    }

    @Test
    fun `flat merge skips duplicates, repeats and respects the limit`() {
        val server = listOf<MusicDirectory.Child>(track("A", album = "X"))
        val sd = listOf(
            track("a", album = "x", id = "local-sd:vol:1"),
            track("B", album = "X", id = "local-sd:vol:2"),
            track("b", album = "X", id = "local-sd:vol:3"),
            track("C", album = "X", id = "local-sd:vol:4")
        )

        mergeFlat(server, sd).map { it.id } shouldBeEqualTo
            listOf("A", "local-sd:vol:2", "local-sd:vol:4")
        mergeFlat(server, sd, limit = 2).map { it.id } shouldBeEqualTo listOf("A", "local-sd:vol:2")
        mergeFlat(server, sd, limit = 1).map { it.id } shouldBeEqualTo listOf("A")
    }

    @Test
    fun `random merge is deduped and cut to size`() {
        val server = listOf<MusicDirectory.Child>(track("A"), track("B"))
        val sd = listOf(track("a", id = "local-sd:vol:1"), track("C", id = "local-sd:vol:2"))

        val merged = mergeRandom(server, sd, 3, Random(1))

        merged.size shouldBeEqualTo 3
        merged.map { it.id }.toSet() shouldBeEqualTo setOf("A", "B", "local-sd:vol:2")
        mergeRandom(server, sd, 2, Random(1)).size shouldBeEqualTo 2
    }

    @Test
    fun `empty server list gets the sd tracks, empty sd list changes nothing`() {
        val sd = listOf(track("A", id = "local-sd:vol:1"))

        mergeFlat(emptyList(), sd).map { it.id } shouldBeEqualTo listOf("local-sd:vol:1")
        mergeFlat(emptyList(), emptyList()) shouldBeEqualTo emptyList()
        mergeRandom(emptyList(), emptyList(), 5) shouldBeEqualTo emptyList()
        mergeAlbumTracks(emptyList(), sd) shouldBeEqualTo emptyList()
        mergeFlat(listOf(track("A")), emptyList(), limit = 0).size shouldBeEqualTo 1
    }

    @Test
    fun `untitled sd files are not collapsed into one`() {
        val sd = listOf(
            Track(id = "local-sd:vol:1"),
            Track(id = "local-sd:vol:2")
        )

        mergeFlat(emptyList(), sd).size shouldBeEqualTo 2
    }

    @Test
    fun `the same sd track twice joins a server album once`() {
        val server = listOf(track("Fernando", no = 1))
        val sd = listOf(
            track("Waterloo", id = "local-sd:vol:1", no = 2),
            track("waterloo", id = "local-sd:vol:2", no = 2)
        )

        mergeAlbumTracks(server, sd).size shouldBeEqualTo 2
    }

    @Test
    fun `a failing sd query leaves the server list as it was`() {
        val server = listOf<MusicDirectory.Child>(track("A"))

        sdOrServer(server) { error("database closed") } shouldBeEqualTo server
        sdOrServer(server) { server + track("B") }.size shouldBeEqualTo 2
    }

    @Test
    fun `track and cover ids are told apart from server ids`() {
        isSdTrackId("local-sd:EC95-4FBB:42").shouldBeTrue()
        isSdTrackId("42").shouldBeFalse()
        isSdTrackId(null).shouldBeFalse()
        sdMediaStoreId("local-sd:EC95-4FBB:42") shouldBeEqualTo 42L
        sdMediaStoreId("42") shouldBeEqualTo null
        isSdCoverId(sdCoverId("/storage/x/a.mp3")).shouldBeTrue()
        sdCoverPath(sdCoverId("/storage/x/a.mp3")!!) shouldBeEqualTo "/storage/x/a.mp3"
        isSdCoverId("cover-123").shouldBeFalse()
    }

    @Test
    fun `an sd entry becomes a playable track with cover art`() {
        val entry = SdCardTrackEntry(
            mediaStoreId = 7, volumeName = "EC95-4FBB", path = "/storage/EC95-4FBB/Music/a.mp3",
            title = "A", artist = "B", album = "C", genre = "Rock", trackNumber = 1,
            discNumber = null, duration = 10, size = 5
        )

        val track = entry.toTrack()

        track.id shouldBeEqualTo "local-sd:EC95-4FBB:7"
        track.path shouldBeEqualTo entry.path
        track.suffix shouldBeEqualTo "mp3"
        sdCoverPath(track.coverArt!!) shouldBeEqualTo entry.path
    }

    @Test
    fun `sd ids survive punctuation and are recognised`() {
        val id = sdAlbumId("ac:dc", "back in black")

        isSdCardId(id).shouldBeTrue()
        isSdCardId(sdArtistId("ac/dc")).shouldBeTrue()
        isSdCardId("42").shouldBeFalse()
        id.removePrefix("local-sd-album:").split(":").size shouldBeEqualTo 2
    }
}
