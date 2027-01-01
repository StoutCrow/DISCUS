/*
 * SdAlbumListTypeTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.data

import kotlin.random.Random
import org.amshove.kluent.shouldBeEqualTo
import org.junit.Test
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.domain.Album

class SdAlbumListTypeTest {
    private fun row(name: String, artist: String = "Abba") =
        SdAlbumRow(name, name.lowercase(), artist, artist.lowercase(), 10, 1000)

    private val rows = listOf(row("Arrival"), row("Waterloo"), row("Voulez-Vous"))

    @Test
    fun `every list type shows the local albums when the server has none`() {
        AlbumListType.entries.forEach { type ->
            mergeAlbumsForType(type, emptyList(), rows, 0)
                .map { it.album }.toSet() shouldBeEqualTo
                setOf("Arrival", "Waterloo", "Voulez-Vous")
        }
    }

    @Test
    fun `order of the rows is kept for newest and alphabetical types`() {
        val newest = listOf(row("Waterloo"), row("Arrival"))
        mergeAlbumsForType(AlbumListType.NEWEST, emptyList(), newest, 0)
            .map { it.album } shouldBeEqualTo listOf("Waterloo", "Arrival")
    }

    @Test
    fun `size caps the list and server albums come first`() {
        val server =
            listOf(Album(id = "1", album = "Ring Ring", name = "Ring Ring", artist = "Abba"))
        mergeAlbumsForType(AlbumListType.FREQUENT, server, rows, 2)
            .map { it.album } shouldBeEqualTo listOf("Ring Ring", "Arrival")
    }

    @Test
    fun `the alphabet runs through both sides once the server sent everything`() {
        val server = listOf(
            Album(id = "1", title = "Ring Ring", artist = "Abba"),
            Album(id = "2", title = "Zoo", artist = "Aa")
        )
        fun shown(type: AlbumListType, size: Int) =
            mergeAlbumsForType(type, server, rows, size).map { it.title ?: it.album }
        shown(AlbumListType.SORTED_BY_NAME, 50) shouldBeEqualTo
            listOf("Arrival", "Ring Ring", "Voulez-Vous", "Waterloo", "Zoo")
        shown(AlbumListType.SORTED_BY_ARTIST, 50).first() shouldBeEqualTo "Zoo"
        shown(AlbumListType.SORTED_BY_NAME, 2) shouldBeEqualTo listOf("Ring Ring", "Zoo")
    }

    @Test
    fun `random mixes the sources and respects size`() {
        val result = mergeAlbumsForType(AlbumListType.RANDOM, emptyList(), rows, 2, Random(1))
        result.size shouldBeEqualTo 2
        (result.map { it.album }.toSet() - setOf("Arrival", "Waterloo", "Voulez-Vous"))
            .size shouldBeEqualTo 0
    }

    @Test
    fun `an album on both sides is listed once`() {
        val server = listOf(Album(id = "1", album = "Arrival", name = "Arrival", artist = "ABBA"))
        mergeAlbumsForType(AlbumListType.NEWEST, server, rows, 0)
            .map { it.album } shouldBeEqualTo listOf("Arrival", "Waterloo", "Voulez-Vous")
    }
}
