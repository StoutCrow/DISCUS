/*
 * TitleNote.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import org.json.JSONArray
import org.json.JSONObject

/** One fact about a movie, show or game: what the user thinks of it, or how long it was played. */
data class TitleNote(
    val about: Named,
    val what: What,
    /** The rating, the word of the status, or the page, percentage or second. */
    val value: String? = null,
    /** The day a status is about, as yyyy-MM-dd. */
    val date: String? = null,
    val time: PlayedOn? = null,
    /** The last page, or how many seconds the whole audiobook has. */
    val of: Int? = null,
    val isPercent: Boolean = false,
    override val changedAt: Long = 0,
    override val removed: Boolean = false,
    override val line: String? = null
) : SharedLine {
    enum class What(val word: String) {
        RATING("rating"),
        STATUS("status"),
        TIME("time"),

        /** The page of a book that was reached. */
        PROGRESS("progress"),

        /** The second of an audiobook that was reached. */
        LISTENED("listened")
    }

    /** Which of the facts about one title it is. */
    val fact get() = what.word + time?.let { "|" + normed(it.source) }.orEmpty()
    override val key get() = "${about.nameKey}|${about.year ?: ""}|$fact"

    companion object {
        const val BEST = 10
        private const val WHOLE = 100
        private const val PERCENT = "percent"

        fun of(line: String): TitleNote? {
            val json = parsed(line) ?: return null
            val what = What.entries.find { it.word == json.words("what") } ?: return null
            val about = aboutOf(json) ?: return null
            val source = json.words("source")
            val time = source?.takeIf { what == What.TIME }
                ?.let { PlayedOn(it, json.minutes(), json.optJSONArray("includes").names()) }
            val note = TitleNote(
                about,
                what,
                json.words("value"),
                json.words("date"),
                time,
                json.number("of"),
                json.words("unit") == PERCENT,
                json.optLong("changedAt"),
                json.optBoolean("removed"),
                line
            )
            return note.takeIf { it.makesSense() }
        }

        /** An item is one of a collection. */
        private fun aboutOf(json: JSONObject): Named? {
            val kind = json.titleKind()
            val name = json.words("title")
            val collection = json.words("format").takeIf { kind == TitleKind.ITEM }
            if (kind == null || name == null) return null
            return Named(kind, name, json.number("year"), collection)
                .takeIf { kind != TitleKind.ITEM || collection != null }
        }

        private fun JSONArray?.names() =
            if (this == null) emptyList() else List(length()) { optString(it) }

        /** What is taken away needs no value any more. */
        private fun TitleNote.makesSense() = when (what) {
            What.RATING -> removed || value?.toIntOrNull() in 1..BEST

            What.STATUS -> removed || value != null

            What.TIME -> time != null && (removed || time.minutes > 0)

            What.PROGRESS ->
                removed || value?.toIntOrNull() in 1..(if (isPercent) WHOLE else Int.MAX_VALUE)

            What.LISTENED -> removed || (value?.toIntOrNull() in 0..Int.MAX_VALUE && of != null)
        }

        fun written(note: TitleNote): String = (note.line?.let(::parsed) ?: JSONObject())
            .put("kind", note.about.kind.word)
            .put("title", note.about.name)
            .orWithout("format", note.about.collection)
            .orWithout("year", note.about.year)
            .put("what", note.what.word)
            .orWithout("value", if (note.what == What.STATUS) note.value else note.value?.toInt())
            .orWithout("of", note.of)
            .orWithout("unit", PERCENT.takeIf { note.isPercent })
            .orWithout("date", note.date)
            .orWithout("source", note.time?.source)
            .orWithout("minutes", note.time?.minutes?.takeIf { it > 0 })
            .orWithout(
                "includes",
                note.time?.includes?.takeIf { it.isNotEmpty() }?.let { JSONArray(it) }
            )
            .put("changedAt", note.changedAt)
            .orWithout("removed", true.takeIf { note.removed })
            .toString()
    }
}

/** The [minutes] played in one place, with those of the places that it [includes]. */
data class PlayedOn(
    val source: String,
    val minutes: Long,
    val includes: List<String> = emptyList()
) {
    companion object {
        const val STEAM = "Steam"

        /** All the time together, with none of it twice. */
        fun total(times: List<PlayedOn>): Long {
            val at = times.associateBy { normed(it.source) }
            val direct = at.mapValues { (_, time) ->
                time.includes.map(::normed).filterTo(HashSet()) { it in at }
            }

            fun within(source: String): Set<String> {
                val found = LinkedHashSet<String>()
                val next = ArrayDeque(direct.getValue(source))
                while (next.isNotEmpty()) {
                    val one = next.removeFirst()
                    if (found.add(one)) next += direct.getValue(one)
                }
                return found
            }

            val all = at.keys.associateWith(::within)
            // Those that include each other are one.
            val first = at.keys.associateWith { source ->
                all.getValue(source).filter { source in all.getValue(it) }.plus(source).min()
            }
            val minutes = at.entries.groupBy({ first.getValue(it.key) }, { it.value.minutes })
                .mapValues { it.value.max() }
            val parts = HashMap<String, Long>()

            fun part(source: String): Long = parts.getOrPut(source) {
                val others = all.getValue(source).mapTo(HashSet()) { first.getValue(it) } - source
                maxOf(0, minutes.getValue(source) - others.sumOf(::part))
            }
            return minutes.keys.sumOf(::part)
        }
    }
}

/** All that is known about one title. */
data class TitleFacts(
    val rating: Int? = null,
    val status: String? = null,
    val date: String? = null,
    val times: List<PlayedOn> = emptyList(),
    /** How far a book is: the page or the second, whichever was reached last. */
    val place: TitleNote? = null
) {
    val minutes get() = PlayedOn.total(times)
}

/** Which of the [notes] belong to which title of the shelf: that depends on all that is there. */
class TitleBook(titles: List<Title>, steam: List<SteamGame>, notes: Collection<TitleNote>) {
    private val shelf =
        (titles.map { it.named } + steam.map { it.named }).groupBy({ it.nameKey }, { it.year })
    private val games = steam.groupBy { it.named.nameKey }
    private val notes = notes.groupBy { it.about.nameKey }

    private fun years(title: Named) = shelf[title.nameKey].orEmpty().filterNotNull().distinct()

    /** The year with which a fact about [title] is saved. */
    fun yearOf(title: Named): Int? = title.year ?: years(title).singleOrNull()

    /** Also those that were taken away. */
    fun notesOf(title: Named): List<TitleNote> {
        val all = notes[title.nameKey].orEmpty()
        val years = years(title)
        return when {
            years.size > 1 -> all.filter { it.about.year == title.year }
            years.isEmpty() -> all
            else -> all.filter { it.about.year == null || it.about.year == years[0] }
        }
    }

    /** Whether something on the shelf still uses [note]. */
    fun uses(note: TitleNote): Boolean {
        val years = shelf[note.about.nameKey] ?: return false
        return years.distinct().any { note in notesOf(note.about.copy(year = it)) }
    }

    /** The last one of each fact. */
    fun lastOf(title: Named): Map<String, TitleNote> = notesOf(title).groupBy { it.fact }
        .mapValues { (_, same) -> same.maxWith(compareBy({ it.changedAt }, { !it.removed })) }

    fun factsOf(title: Named): TitleFacts {
        val facts = lastOf(title).values.filter { !it.removed }
        val status = facts.find { it.what == TitleNote.What.STATUS }
        val onSteam = if (years(title).size > 1 && title.year != null) {
            0
        } else {
            games[title.nameKey].orEmpty().sumOf { it.minutes }
        }
        val times = facts.mapNotNull { it.time }
            .filter { onSteam == 0L || normed(it.source) != normed(PlayedOn.STEAM) }
            .sortedBy { it.source.lowercase() }
        val steam = listOf(PlayedOn(PlayedOn.STEAM, onSteam)).filter { onSteam > 0 }
        return TitleFacts(
            facts.find { it.what == TitleNote.What.RATING }?.value?.toIntOrNull(),
            status?.value,
            status?.date,
            steam + times,
            facts.filter {
                it.what == TitleNote.What.PROGRESS || it.what == TitleNote.What.LISTENED
            }.maxByOrNull { it.changedAt }
        )
    }
}
