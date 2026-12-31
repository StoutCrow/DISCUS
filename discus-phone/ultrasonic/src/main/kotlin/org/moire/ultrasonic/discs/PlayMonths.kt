/*
 * PlayMonths.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.discs

import java.io.IOException
import java.util.TreeMap
import org.moire.ultrasonic.service.HistoryFolder
import timber.log.Timber

/**
 * How the play time of each game grew, month by month. Only a PC writes it down
 * (play-months-<device>.jsonl); from it follows how long a game was played in a year.
 */
class PlayMonths(private val shared: () -> HistoryFolder?) {
    /** [start] is the total on the day [since]: nobody knows when that was played. */
    data class Game(
        val title: String,
        val year: Int?,
        val since: String,
        val start: Long,
        val months: TreeMap<String, Long>
    ) {
        /** The minutes played in [year]. */
        fun minutesIn(year: Int): Long {
            if (since > "$year-99") return 0
            return maxOf(0, upTo("$year-12") - upTo("${year - 1}-12"))
        }

        private fun upTo(month: String) = months.floorEntry(month)?.value ?: start
    }

    private val files = Theirs(PREFIX, ::games)

    /** The games of every PC, those of the largest device id first. */
    var games: List<Game> = emptyList()
        private set

    @Synchronized
    fun refresh() {
        try {
            val folder = shared()
            if (folder == null) files.forget() else files.read(folder, folder.files())
        } catch (e: IOException) {
            Timber.i(e, "The months of the games could not be read")
        } catch (e: SecurityException) {
            Timber.w(e, "The shared folder may not be used any more")
        }
        games = files.all.entries.sortedByDescending { it.key }.flatMap { it.value }
    }

    companion object {
        const val PREFIX = "play-months"

        fun games(text: String): List<Game>? = linesOf(text, PREFIX)?.mapNotNull { line ->
            val json = parsed(line)?.takeIf { it.words("kind") == TitleKind.GAME.word }
            val title = json?.words("title")
            val since = json?.words("since")
            if (title == null || since == null) return@mapNotNull null
            val months = json.optJSONObject("months")
            Game(
                title,
                json.optInt("year").takeIf { it > 0 },
                since,
                json.optLong("start"),
                months?.keys()?.asSequence().orEmpty()
                    .associateWithTo(TreeMap()) { checkNotNull(months).optLong(it) }
            )
        }

        /** The line of [games] about [title]: of those from several PCs, the one that began first. */
        fun of(games: List<Game>, title: StatTitle, shelf: List<StatTitle>): Game? {
            val name = normed(title.name)
            val isOnly = shelf.count { it.kind == TitleKind.GAME && normed(it.name) == name } == 1
            return games.filter { normed(it.title) == name && (isOnly || it.year == title.year) }
                .minByOrNull { it.since }
        }
    }
}
