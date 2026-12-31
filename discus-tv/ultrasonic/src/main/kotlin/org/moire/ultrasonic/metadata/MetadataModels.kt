/*
 * MetadataModels.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

/** A date as MusicBrainz stores it: the year is always known, month and day may be missing. */
data class PartialDate(val year: Int, val month: Int? = null, val day: Int? = null) {
    /** True when the day is known, so the date is exact. */
    val isExact: Boolean get() = month != null && day != null

    override fun toString(): String = when {
        month == null -> "%04d".format(year)
        day == null -> "%04d-%02d".format(year, month)
        else -> "%04d-%02d-%02d".format(year, month, day)
    }

    companion object {
        private val validMonths = 1..12
        private val validDays = 1..31
        private val pattern = Regex("""^(\d{4})(?:-(\d{2})(?:-(\d{2}))?)?$""")

        /** Parses "YYYY", "YYYY-MM" or "YYYY-MM-DD"; anything else is null. */
        fun parse(text: String?): PartialDate? {
            val match = pattern.matchEntire(text?.trim().orEmpty()) ?: return null
            val (year, month, day) = match.destructured
            val m = month.toIntOrNull()
            val d = day.toIntOrNull()
            val badMonth = m != null && m !in validMonths
            val badDay = d != null && d !in validDays
            if (badMonth || badDay) return null
            return PartialDate(year.toInt(), m, d)
        }
    }
}

/** What the user knows about a song; the MusicBrainz id wins when present. */
data class SongQuery(
    val artist: String?,
    val title: String?,
    val album: String? = null,
    val musicBrainzTrackId: String? = null
)

/**
 * One person credited on a recording.
 *
 * [role] is MusicBrainz's relationship type (producer, composer, lyricist, instrument, vocal,
 * mix, ...). [details] holds its attributes, such as the instrument or "lead vocals".
 * [viaWork] is the work title when the credit comes from the composition, not the recording.
 */
data class Contributor(
    val name: String,
    val musicBrainzId: String?,
    val role: String,
    val details: List<String> = emptyList(),
    val viaWork: String? = null
)

data class ReleaseInfo(
    val id: String,
    val title: String?,
    val date: PartialDate?,
    val country: String?,
    val status: String?,
    val releaseGroupId: String?,
    /** Earliest date of any release in the release group, when the response carried it. */
    val releaseGroupFirstReleaseDate: PartialDate?
)

data class RecordingInfo(
    val musicBrainzId: String,
    val title: String?,
    val artistCredit: String?,
    val lengthMs: Long?,
    /** Earliest release date of this recording. */
    val firstReleaseDate: PartialDate?,
    val releases: List<ReleaseInfo>,
    val contributors: List<Contributor>,
    /** Search relevance 0-100; null for a direct lookup. */
    val score: Int? = null
) {
    /**
     * The most exact date known: the first release date, else the earliest dated release.
     * Prefers a full day over a bare year.
     */
    val bestDate: PartialDate?
        get() {
            val all = listOfNotNull(firstReleaseDate) + releases.mapNotNull { it.date }
            return all.filter { it.isExact }.minByOrNull { it.toString() }
                ?: all.minByOrNull { it.toString() }
        }
}
