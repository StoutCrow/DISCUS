/*
 * ReleaseLabelsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import org.junit.Assert.assertEquals
import org.junit.Test

/** The cases of Disctop's ReleaseLabelsTests.cs. */
class ReleaseLabelsTest {
    private fun album(name: String, type: String? = null, total: Int = 0, minutes: Int = 0) =
        ReleaseLabels.text(ReleaseLabels.release(name, type, total, minutes * 60).labels).orEmpty()

    private fun song(title: String, album: String = "Some Album", total: Int = 0) =
        ReleaseLabels.text(
            ReleaseLabels.song(title, ReleaseLabels.release(album, null, total))
        ).orEmpty()

    @Test
    fun theTagComesFirst() = listOf(
        listOf("Album", "Album"),
        listOf("single", "Single"),
        listOf("EP", "EP"),
        listOf("Album, Live", "Live"),
        listOf("album; compilation", "Compilation"),
        listOf("Album, Soundtrack", "Soundtrack"),
        listOf("EP, Remix", "EP · Remix"),
        listOf("Single; Live", "Single · Live"),
        listOf("Album, Mixtape/Street", "Mixtape")
    ).forEach { (type, labels) -> assertEquals(labels, album("Double Life EP Sessions", type, 12)) }

    @Test
    fun albumNamesSayWhatTheyAre() = listOf(
        listOf("Hunky Dory (2015 Remaster)", "Remaster"),
        listOf("Violator (Deluxe)", "Deluxe"),
        listOf("Straight Up (Remastered 2010 / Deluxe Edition)", "Remaster · Deluxe"),
        listOf("Up From Below - 10th Anniversary Edition", "Anniversary"),
        listOf("Alright, Still (Bonus Track Version)", "Bonus tracks"),
        listOf("Locked Away EP", "EP"),
        listOf("Night Drive - Single", "Single"),
        listOf(
            "Interstellar (Original Motion Picture Soundtrack) [Expanded Edition]",
            "Soundtrack · Expanded"
        ),
        listOf("Red Dead Redemption Original Soundtrack", "Soundtrack"),
        listOf("The Very Best of Bonnie Tyler", "Compilation"),
        listOf("Greatest Hits", "Compilation"),
        listOf("Dancin (feat. Luvli) [Krono Remix]", "Remix"),
        listOf("Don't Forget About Me, Demos", "Demo"),
        listOf("MTV Unplugged in New York", "Live"),
        listOf("Live at Leeds", "Live"),
        listOf("Demon Days", ""),
        listOf("Live and Let Die", ""),
        listOf("Alive", ""),
        listOf("Deep", "")
    ).forEach { (name, labels) -> assertEquals(name, labels, album(name)) }

    @Test
    fun theReleasesOwnLengthTellsTheRest() = listOf(
        Triple(1, 4, "Single"),
        Triple(2, 9, "Single"),
        Triple(4, 15, "EP"),
        Triple(6, 34, "Album"),
        Triple(1, 48, "Album"),
        Triple(12, 4, "Album"),
        Triple(0, 4, "")
    ).forEach { (total, minutes, label) ->
        assertEquals(label, album("Homework", null, total, minutes))
    }

    @Test
    fun songTitlesSayWhichVersion() = listOf(
        listOf("Hotel California - 2013 Remaster", "Remaster"),
        listOf("Paranoid - 2012 - Remaster", "Remaster"),
        listOf("Don't Stop Me Now - Remastered 2011", "Remaster"),
        listOf("Blinding Lights - Live", "Live"),
        listOf("Rapp Snitch Knishes - Live Instrumental", "Live · Instrumental"),
        listOf("Hush - Still Woozy Remix", "Remix"),
        listOf(
            "Gypsy Woman (She's Homeless) (La Da Dee La Da Da) - Basement Boy Strip To The Bone Mix",
            "Remix"
        ),
        listOf("O Tannenbaum - Original Stereo Mix", "Original"),
        listOf("Get Lucky (Radio Edit) [feat. Pharrell Williams and Nile Rodgers]", "Radio edit"),
        listOf("Smooth Operator - Single Version", "Single version"),
        listOf("Messages from the Stars - Sped Up", "Sped up"),
        listOf("The Less I Know, The Better [Tame Impala Cover]", "Cover"),
        listOf("Dragonborn - lofi version", "Lo-fi"),
        listOf("Cupid - Twin Version", "Alternate version"),
        listOf("Layla (Acoustic)", "Acoustic"),
        listOf("Song 2 (Demo)", "Demo"),
        listOf("Live in the Moment", ""),
        listOf("Stayin Alive", ""),
        listOf(
            "The Chocolate Conquistadors (Instrumental) [From Grand Theft Auto Online: The Cayo Perico Heist]",
            "Instrumental"
        ),
        listOf("Copacabana (At the Copa)", ""),
        listOf("Time", "")
    ).forEach { (title, labels) -> assertEquals(title, labels, song(title)) }

    @Test
    fun aSongTakesTheReleaseItIsOnAndItsRemasterButNotTheAlbumsExtras() {
        assertEquals("Album · Remaster", song("Changes", "Hunky Dory (2015 Remaster)", 11))
        assertEquals("Album", song("Enjoy the Silence", "Violator (Deluxe)", 9))
        assertEquals("Single · Alternate version", song("Cupid - Twin Version", "Cupid", 1))
        assertEquals(
            "Soundtrack",
            song("Cornfield Chase", "Interstellar (Original Motion Picture Soundtrack)", 24)
        )
    }

    @Test
    fun aLiveSingleIsFilteredAsASingle() {
        assertEquals(ReleaseKind.SINGLE, ReleaseLabels.release("X", "Single; Live").kind)
        assertEquals(ReleaseKind.LIVE, ReleaseLabels.release("X", "Album; Live").kind)
    }
}
