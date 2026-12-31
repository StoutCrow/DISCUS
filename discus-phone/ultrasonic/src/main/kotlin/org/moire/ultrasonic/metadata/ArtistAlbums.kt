/*
 * ArtistAlbums.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import java.text.Normalizer

/** Which of an artist's albums the library does not have, by the rules of Discus Desktop. */
object ArtistAlbums {
    private const val EDITIONS = "deluxe|expanded|remaster(ed)?|edition|anniversary|version|reissue"
    private const val COPIES = "bonus|explicit|clean|mono|stereo|disc|cd ?\\d"
    private val EDITION = Regex(
        """(\s*[(\[][^()\[\]]*\b($EDITIONS|$COPIES)\b[^()\[\]]*[)\]]""" +
            """|\s+-\s+[^-]*\b($EDITIONS)\b.*)+\s*$""",
        RegexOption.IGNORE_CASE
    )
    private val GUESTS =
        Regex("""\s*;\s*|\s+[(\[]?(?:feat\.?|ft\.?|featuring)\s""", RegexOption.IGNORE_CASE)

    /** For comparing names: letters and digits only, or the text itself without any ("!!!"). */
    fun key(text: String): String =
        Normalizer.normalize(text.replace("&", "and"), Normalizer.Form.NFKD).lowercase()
            .filter(Char::isLetterOrDigit).ifEmpty { text.trim() }

    /** "Discovery (Deluxe Edition)" is Discovery; "Human After All (Remixes)" is another album. */
    fun titleKey(title: String): String = key(bareTitle(title))

    /** The title without what tells its editions apart. */
    fun bareTitle(title: String): String = EDITION.replace(title, "").ifBlank { title }

    /** "A; B" and "A feat. B" are A. */
    fun firstArtist(artist: String): String =
        GUESTS.split(artist).first().trim().ifEmpty { artist.trim() }

    /** Newest first, undated last. What is not out by [today] (as 2026-12-24) is left out. */
    fun missing(all: List<ArtistAlbum>, owned: List<String>, today: String): List<ArtistAlbum> {
        val have = owned.mapTo(HashSet(), ::titleKey)
        return all.filter { it.released <= today && titleKey(it.title) !in have }
            .distinctBy { titleKey(it.title) }
            .sortedByDescending { it.released }
    }
}
