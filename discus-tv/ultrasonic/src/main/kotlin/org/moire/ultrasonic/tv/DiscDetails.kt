/*
 * DiscDetails.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import java.util.Locale
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.ReleaseLabels
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.view.analog.AnalogLook

/** Extended human and archival credit roles displayed on TV disc faces and browsable as chips. */
enum class CreditRole(val label: String) {
    PRODUCER("Producer"),
    MASTERING("Mastering"),
    MIXING("Mixing"),
    ARTWORK("Artwork"),
    PHOTOGRAPHER("Photographer"),
    STUDIO("Studio"),
    PRESSING("Pressing"),
    MATRIX_RUNOUT("Matrix/Runout")
}

/** One clickable credit chip on a release. */
data class CreditEntry(val role: CreditRole, val name: String) {
    val chipText: String get() = "${role.label}: $name"

    fun matches(other: CreditEntry): Boolean =
        role == other.role && name.trim().equals(other.name.trim(), ignoreCase = true)
}

/** One page in the multi-page album booklet viewer. */
data class BookletPage(
    val title: String,
    val body: String,
    val pageNumber: Int,
    val totalPages: Int
)

/** Rich disc-case details, extended human credits, and multi-page booklet for a TV release. */
data class DiscDetail(
    val albumId: String,
    val catalogNumber: String,
    val masteringSummary: String,
    val artworkSummary: String,
    val credits: List<CreditEntry>,
    val bookletPages: List<BookletPage>
) {
    val backCreditsSummary: String
        get() = credits.take(4).joinToString(" · ") { it.chipText }
}

/** Builds [DiscDetail] from an album, its tracks, and TV style/analog context, and matches releases by credit. */
object DiscDetails {
    private val PRESSINGS = setOf(
        "Remaster",
        "Reissue",
        "Deluxe",
        "Expanded",
        "Anniversary",
        "Special edition",
        "Re-recorded",
        "Vinyl rip"
    )
    private const val SECONDS_PER_MINUTE = 60
    private val losslessFormats = setOf("FLAC", "ALAC", "WAV", "AIFF", "DSD", "DFF", "DSF")

    private val rolePatterns: List<Pair<CreditRole, List<Regex>>> = listOf(
        CreditRole.PRODUCER to listOf(
            Regex(
                """(?:Producer|Produced\s+by)\s*[:\-]\s*([^\]\)\n;|]+)""",
                RegexOption.IGNORE_CASE
            )
        ),
        CreditRole.MASTERING to listOf(
            Regex(
                """(?:Mastering|Mastered\s+by)\s*[:\-]\s*([^\]\)\n;|]+)""",
                RegexOption.IGNORE_CASE
            )
        ),
        CreditRole.MIXING to listOf(
            Regex("""(?:Mixing|Mixed\s+by)\s*[:\-]\s*([^\]\)\n;|]+)""", RegexOption.IGNORE_CASE)
        ),
        CreditRole.ARTWORK to listOf(
            Regex(
                """(?:Artwork|Sleeve|Design)(?:\s+by)?\s*[:\-]\s*([^\]\)\n;|]+)""",
                RegexOption.IGNORE_CASE
            )
        ),
        CreditRole.PHOTOGRAPHER to listOf(
            Regex(
                """(?:Photographer|Photography|Photo(?:s)?\s+by)\s*[:\-]\s*([^\]\)\n;|]+)""",
                RegexOption.IGNORE_CASE
            )
        ),
        CreditRole.STUDIO to listOf(
            Regex("""(?:Studio|Recorded\s+at)\s*[:\-]\s*([^\]\)\n;|]+)""", RegexOption.IGNORE_CASE)
        ),
        CreditRole.PRESSING to listOf(
            Regex(
                """(?:Pressing|Pressed\s+(?:at|by))\s*[:\-]\s*([^\]\)\n;|]+)""",
                RegexOption.IGNORE_CASE
            )
        ),
        CreditRole.MATRIX_RUNOUT to listOf(
            Regex(
                """(?:Matrix(?:/Runout)?|Runout)\s*[:\-]\s*([^\]\)\n;|]+)""",
                RegexOption.IGNORE_CASE
            )
        )
    )

    fun build(
        album: MusicDirectory.Child,
        songs: List<Track> = emptyList(),
        artistIntent: Boolean = runCatching { TvStyleSettings.artistIntent }.getOrDefault(false),
        analogLook: AnalogLook = runCatching { AlbumsView.kind }.getOrDefault(AnalogLook.CD),
        burnedCdr: Boolean = (album as? Album)?.let {
            runCatching { AlbumsView.isMixtape(it) }.getOrDefault(false)
        } == true
    ): DiscDetail {
        val year = album.year?.takeIf { it > 0 } ?: songs.firstNotNullOfOrNull { it.year }
        val formats = songs.mapNotNull { it.suffix?.uppercase(Locale.ROOT) }.distinct()
        val rates = songs.mapNotNull { it.bitRate?.takeIf { rate -> rate > 0 } }
        val minutes = songs.sumOf { it.duration ?: 0 } / SECONDS_PER_MINUTE
        val lossless = formats.any { it in losslessFormats }
        val rg = songs.firstNotNullOfOrNull { it.replayGainAlbum ?: it.replayGainTrack }

        val masterKind = when {
            artistIntent -> "Original Master (Album Order)"
            lossless -> "Lossless Master"
            else -> "Digital Master"
        }
        val masteringSummary = buildString {
            append(masterKind)
            if (formats.isNotEmpty()) append(" · ${formats.joinToString("/")}")
            if (rg != null) append(String.format(Locale.US, " (%+.1f dB)", rg))
        }
        val artworkSummary = if (album.coverArt != null || songs.any { it.coverArt != null }) {
            "Original cover sleeve"
        } else {
            "Archival sleeve"
        }
        val catalog = songs.firstNotNullOfOrNull { it.musicBrainzId }
            ?.take(12)
            ?.uppercase(Locale.ROOT)
            ?: album.id.takeLast(10).uppercase(Locale.ROOT)

        val sources = buildList {
            add(album.title)
            add(album.album)
            add(album.name)
            add(album.path)
            songs.firstOrNull()?.let { first ->
                add(first.album)
                add(first.path)
            }
        }.filterNotNull().filter { it.isNotBlank() }

        val extracted = extractExplicitCredits(sources)
        val editionTag = ReleaseLabels.of(album).labels.filter {
            it in PRESSINGS
        }.let(ReleaseLabels::text)

        val pressingValue = extracted[CreditRole.PRESSING] ?: when {
            burnedCdr -> "Burned CD-R"
            editionTag != null -> editionTag
            analogLook == AnalogLook.VINYL -> "Vinyl LP"
            analogLook == AnalogLook.CASSETTE -> "Cassette Edition"
            else -> "CD Pressing"
        }
        val matrixValue = extracted[CreditRole.MATRIX_RUNOUT] ?: catalog

        val credits = buildList {
            extracted[CreditRole.PRODUCER]?.let { add(CreditEntry(CreditRole.PRODUCER, it)) }
            add(
                CreditEntry(
                    CreditRole.MASTERING,
                    extracted[CreditRole.MASTERING] ?: masterKind
                )
            )
            extracted[CreditRole.MIXING]?.let { add(CreditEntry(CreditRole.MIXING, it)) }
            add(
                CreditEntry(
                    CreditRole.ARTWORK,
                    extracted[CreditRole.ARTWORK] ?: artworkSummary
                )
            )
            extracted[CreditRole.PHOTOGRAPHER]?.let {
                add(CreditEntry(CreditRole.PHOTOGRAPHER, it))
            }
            extracted[CreditRole.STUDIO]?.let { add(CreditEntry(CreditRole.STUDIO, it)) }
            add(CreditEntry(CreditRole.PRESSING, pressingValue))
            add(CreditEntry(CreditRole.MATRIX_RUNOUT, matrixValue))
        }

        val bookletPages = buildBookletPages(
            album = album,
            songs = songs,
            year = year,
            minutes = minutes,
            formats = formats,
            rates = rates,
            burnedCdr = burnedCdr,
            catalog = catalog,
            masteringSummary = masteringSummary,
            credits = credits
        )

        return DiscDetail(
            albumId = album.id,
            catalogNumber = catalog,
            masteringSummary = masteringSummary,
            artworkSummary = artworkSummary,
            credits = credits,
            bookletPages = bookletPages
        )
    }

    fun findMatchingAlbums(albums: List<Album>, target: CreditEntry): List<Album> =
        albums.filter { album ->
            build(album).credits.any { it.matches(target) }
        }

    private fun extractExplicitCredits(sources: List<String>): Map<CreditRole, String> {
        val result = LinkedHashMap<CreditRole, String>()
        for (source in sources) {
            for ((role, patterns) in rolePatterns) {
                if (role in result) continue
                for (pattern in patterns) {
                    val value = pattern.find(source)?.groupValues?.getOrNull(1)?.trim()
                    if (!value.isNullOrBlank()) {
                        result[role] = value
                        break
                    }
                }
            }
        }
        return result
    }

    private fun buildBookletPages(
        album: MusicDirectory.Child,
        songs: List<Track>,
        year: Int?,
        minutes: Int,
        formats: List<String>,
        rates: List<Int>,
        burnedCdr: Boolean,
        catalog: String,
        masteringSummary: String,
        credits: List<CreditEntry>
    ): List<BookletPage> {
        val rawPages = mutableListOf<Pair<String, String>>()

        val releaseKind = ReleaseLabels.of(album).text
        val overviewLines = listOfNotNull(
            SongText.artists(album.artist).takeIf { it.isNotBlank() },
            listOfNotNull(
                SongText.year(year)?.toString(),
                album.genre?.takeIf {
                    it.isNotBlank()
                },
                releaseKind
            )
                .joinToString(" · ")
                .takeIf { it.isNotBlank() },
            if (burnedCdr) "Burned CD-R" else null,
            if (songs.isNotEmpty()) "${songs.size} tracks · $minutes min" else null,
            rates.takeIf { it.isNotEmpty() }?.let { "${it.average().toInt()} kbps" }
        ).joinToString("\n")
        rawPages += "Liner Notes" to overviewLines.ifBlank { album.title ?: album.name.orEmpty() }

        val creditsBody = credits.joinToString("\n") { "${it.role.label}: ${it.name}" }
        rawPages += "Human Credits" to creditsBody

        val techLines = listOfNotNull(
            "Mastering: $masteringSummary",
            formats.takeIf { it.isNotEmpty() }?.let { "Formats: ${it.joinToString(", ")}" },
            "Catalog #: $catalog"
        ).joinToString("\n")
        rawPages += "Archival & Matrix" to techLines

        if (songs.size > 8) {
            songs.drop(8).chunked(6).forEachIndexed { chunkIdx, chunk ->
                val startNo = 9 + chunkIdx * 6
                val body = chunk.mapIndexed { offset, track ->
                    val dur = track.duration?.let { clock(it * 1000L) }.orEmpty()
                    "${startNo + offset}. ${track.title.orEmpty()} $dur".trim()
                }.joinToString("\n")
                rawPages += "Track Notes" to body
            }
        }

        val total = rawPages.size
        return rawPages.mapIndexed { index, (title, body) ->
            BookletPage(
                title = title,
                body = body,
                pageNumber = index + 1,
                totalPages = total
            )
        }
    }
}
