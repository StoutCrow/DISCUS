/*
 * ReleaseLabels.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import java.util.concurrent.ConcurrentHashMap
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Track

/** What sort of release something is; null in a [ReleaseLook] when nothing tells. */
enum class ReleaseKind(val label: String) {
    ALBUM("Album"),
    EP("EP"),
    SINGLE("Single"),
    LIVE("Live"),
    COMPILATION("Compilation"),
    SOUNDTRACK("Soundtrack"),
    REMIX("Remix"),
    DEMO("Demo"),
    MIXTAPE("Mixtape")
}

/** What [ReleaseLabels] could tell about a release. */
data class ReleaseLook(val kind: ReleaseKind?, val labels: List<String>) {
    /** Null when there is nothing to show. */
    val text: String? get() = ReleaseLabels.text(labels)
}

/**
 * The release types that the server's own tags give, by album. They come with every list of
 * albums, so they are kept here and not in the database.
 */
object ReleaseTypes {
    private val known = ConcurrentHashMap<String, String>()

    fun remember(albumId: String, types: List<String>) {
        if (albumId.isNotEmpty() && types.isNotEmpty()) known[albumId] = types.joinToString(",")
    }

    fun of(albumId: String?): String? = albumId?.let(known::get)
}

/**
 * The labels of songs and albums, by the rules of Disctop's ReleaseLabels.cs: what sort of release
 * (Album, EP, Single, Live, Soundtrack...) and which version (Remaster, Remix, Live, Deluxe...). The
 * release-type tag comes first, then the words in the name, then how many songs the release has by
 * its own tag. How many are in the library says nothing: most albums there are not whole. What
 * none of these tell has no label, and "Original" is only for what calls itself that.
 */
@Suppress("MaxLineLength") // the rules read best one to a line
object ReleaseLabels {
    private const val JOIN = " \u00B7 "
    private const val ALBUM_SONGS = 7
    private const val SINGLE_SONGS = 2
    private const val ALBUM_SECONDS = 30 * 60

    private class Rule(val words: Regex, val label: String)

    private fun loose(pattern: String) = Regex(pattern, RegexOption.IGNORE_CASE)
    private fun rule(pattern: String, label: String) = Rule(loose(pattern), label)

    private val songVersions = listOf(
        rule("""\bremaster(ed|ing)?\b""", "Remaster"),
        rule(
            """^original$|\boriginal( \w{1,20})? (mix|version|master|recording|release|pressing)\b""",
            "Original"
        ),
        rule("""\blive\b(?! your)|\bin concert\b|\bunplugged\b""", "Live"),
        rule("""\bacoustic\b""", "Acoustic"),
        rule("""\bdemos?\b|\brough mix\b|\bearly take\b""", "Demo"),
        rule("""\binstrumentals?\b""", "Instrumental"),
        rule("""\bkaraoke\b""", "Karaoke"),
        rule("""\bcover\b""", "Cover"),
        rule("""\bradio (edit|mix|version)\b""", "Radio edit"),
        rule("""\bsingle (edit|mix|version)\b""", "Single version"),
        rule("""\bextended\b|\bfull length\b""", "Extended"),
        rule("""\bre-?record(ed|ing)\b|\btaylor.s version\b""", "Re-recorded"),
        rule("""\bsped[ -]?up\b|\bnightcore\b""", "Sped up"),
        rule("""\bslowed\b""", "Slowed"),
        rule("""\blo-?fi\b""", "Lo-fi"),
        rule("""\b(vinyl|lp)[ _-]?rip\b|\bneedle ?drop\b""", "Vinyl rip"),
        rule("""\bmono\b""", "Mono"),
        rule(
            """\bremix(ed|es)?\b|\brework\b|\bmashup\b|(?<!\b(original|stereo|mono|radio|single|rough|extended)( \w{1,20})? )\bmix\b""",
            "Remix"
        )
    )

    private val albumEditions = listOf(
        rule("""\bremaster(ed|ing)?\b""", "Remaster"),
        rule("""\bdeluxe\b""", "Deluxe"),
        rule("""\bexpanded\b""", "Expanded"),
        rule("""\banniversary\b""", "Anniversary"),
        rule("""\bbonus\b""", "Bonus tracks"),
        rule("""\breissue\b""", "Reissue"),
        rule("""\b(special|limited|collector.?s) edition\b""", "Special edition"),
        rule("""\bre-?recorded\b|\btaylor.s version\b""", "Re-recorded"),
        rule("""\b(vinyl|lp)[ _-]?rip\b""", "Vinyl rip")
    )

    private val bracketed = Regex("""[\(\[]([^\(\)\[\]]+)[\)\]]""")
    private val dash = Regex("""\s+[-\u2013\u2014]\s+""")
    private val credit = loose("""^\s*(feat|ft|featuring|with|from|prod)\b""")
    private val soundtrack =
        loose("""\bsoundtrack\b|\bOST\b|\boriginal score\b|\bmotion picture\b""")
    private val compilation =
        loose(
            """\b(greatest hits|the hits|best of|anthology|compilation|the essential|the collection|complete singles)\b|\bhits$"""
        )
    private val liveName = loose("""\blive (at|from)\b|\bunplugged\b|\bin concert\b""")
    private val remixName = loose("""\bremixes$|\bthe remixes\b""")
    private val epName = Regex("""\bE\.?P\.?$|[\(\[]E\.?P\.?[\)\]]""")
    private val live = loose("""\blive\b(?! your)""")
    private val remix = loose("""\bremix(ed|es)?\b""")
    private val demo = loose("""\bdemos?\b""")
    private val demos = loose("""\bdemos$""")
    private val otherVersion = loose("""\bversion\b|\balternat(e|ive)\b|\btake \d+\b""")
    private val plainVersion = loose("""\b(album|explicit|clean) version\b""")
    private val separators = Regex("""[,;/+|]""")

    /**
     * What stands in brackets or after a dash, where names say which version they are. The name
     * itself is left out: "Live in the Moment" is not a live recording.
     */
    private fun qualifiers(name: String?): List<String> {
        if (name.isNullOrBlank()) return emptyList()
        val parts = bracketed.findAll(name).map { it.groupValues[1] } +
            dash.split(bracketed.replace(name, " ").trim()).drop(1)
        return parts.map(String::trim).filter {
            it.isNotEmpty() && !credit.containsMatchIn(it)
        }.toList()
    }

    private fun List<String>.say(words: Regex) = any(words::containsMatchIn)

    /** Which version of the song the title says it is; empty when it says nothing. */
    fun versions(title: String?): List<String> {
        val parts = qualifiers(title)
        val found = songVersions.filter { parts.say(it.words) }.map { it.label }
        if (found.isNotEmpty()) return found
        val other = parts.any {
            otherVersion.containsMatchIn(it) &&
                !plainVersion.containsMatchIn(it)
        }
        return if (other) listOf("Alternate version") else emptyList()
    }

    /**
     * What sort of release it is and its edition. [type] is the release-type tag, such as
     * "Album, Live"; [total] how many songs the whole release has, 0 when not known.
     */
    fun release(
        name: String?,
        type: String? = null,
        total: Int = 0,
        seconds: Int = 0
    ): ReleaseLook {
        val whole = name.orEmpty().trim()
        val tags = type.orEmpty().lowercase().split(separators).map(String::trim)
        val parts = qualifiers(whole)
        val size = sizeOf(whole, tags, parts, total, seconds)
        val sort = sortOf(whole, tags, parts)
        val labels = listOfNotNull(
            // A compilation is an album: saying so twice helps nobody.
            size?.takeIf { sort == null || it != ReleaseKind.ALBUM }?.label,
            sort?.label
        ) + albumEditions.filter { parts.say(it.words) }.map { it.label }
        // A live single is a single when the list is filtered; a live album is live.
        val small = size == ReleaseKind.EP || size == ReleaseKind.SINGLE
        return ReleaseLook(if (small) size else sort ?: size, labels)
    }

    @Suppress("CyclomaticComplexMethod") // one line for each sign
    private fun sizeOf(
        name: String,
        tags: List<String>,
        parts: List<String>,
        total: Int,
        seconds: Int
    ) = when {
        "single" in tags -> ReleaseKind.SINGLE
        "ep" in tags -> ReleaseKind.EP
        "album" in tags || "lp" in tags -> ReleaseKind.ALBUM
        epName.containsMatchIn(name) -> ReleaseKind.EP
        parts.any { it.equals("single", ignoreCase = true) } -> ReleaseKind.SINGLE
        total <= 0 -> null
        total >= ALBUM_SONGS || seconds >= ALBUM_SECONDS -> ReleaseKind.ALBUM
        total <= SINGLE_SONGS -> ReleaseKind.SINGLE
        else -> ReleaseKind.EP
    }

    @Suppress("CyclomaticComplexMethod") // one line for each sort
    private fun sortOf(name: String, tags: List<String>, parts: List<String>) = when {
        "live" in tags || liveName.containsMatchIn(name) || parts.say(live) -> ReleaseKind.LIVE
        "soundtrack" in tags || soundtrack.containsMatchIn(name) -> ReleaseKind.SOUNDTRACK
        "compilation" in tags || compilation.containsMatchIn(name) -> ReleaseKind.COMPILATION
        "remix" in tags || remixName.containsMatchIn(name) || parts.say(remix) -> ReleaseKind.REMIX
        "demo" in tags || parts.say(demo) || demos.containsMatchIn(name) -> ReleaseKind.DEMO
        "mixtape" in tags || "dj-mix" in tags -> ReleaseKind.MIXTAPE
        else -> null
    }

    /** A song's labels: the release it is on, then which version it is. */
    fun song(title: String?, release: ReleaseLook): List<String> {
        // A song on a remastered album is remastered; the album's other extras are not the song's.
        val own = release.labels.filter { label ->
            label == "Remaster" || albumEditions.none { it.label == label }
        }
        return (own + versions(title)).distinct()
    }

    fun of(album: MusicDirectory.Child): ReleaseLook =
        release(album.title ?: album.album ?: album.name, ReleaseTypes.of(album.id))

    fun of(track: Track): List<String> =
        song(track.title, release(track.album, ReleaseTypes.of(track.albumId)))

    fun text(labels: List<String>): String? = labels.takeIf { it.isNotEmpty() }?.joinToString(JOIN)
}
