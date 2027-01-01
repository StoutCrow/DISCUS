/*
 * TvShelves.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.content.Context
import android.content.SharedPreferences
import androidx.annotation.StringRes
import java.util.Calendar
import java.util.Locale
import org.json.JSONObject
import org.moire.ultrasonic.R

/** 3-state progress tracker for non-music shelf items. */
enum class ShelfProgress(val key: String, val label: String) {
    NOT_STARTED("not_started", "Not started"),
    IN_PROGRESS("in_progress", "In progress"),
    FINISHED("finished", "Finished");

    companion object {
        fun parse(key: String?): ShelfProgress = when (key?.trim()?.lowercase(Locale.ROOT)) {
            "in_progress", "in progress", "started", "watching", "playing", "reading" -> IN_PROGRESS
            "finished", "done", "completed", "watched", "read", "played" -> FINISHED
            else -> NOT_STARTED
        }
    }
}

/** D-pad filter chips for non-music shelves. */
enum class ShelfProgressFilter(@param:StringRes val labelRes: Int, val status: ShelfProgress?) {
    ALL(R.string.tv_filter_all, null),
    NOT_STARTED(R.string.tv_progress_not_started, ShelfProgress.NOT_STARTED),
    IN_PROGRESS(R.string.tv_progress_in_progress, ShelfProgress.IN_PROGRESS),
    FINISHED(R.string.tv_progress_finished, ShelfProgress.FINISHED);

    fun matches(progress: ShelfProgress): Boolean = status == null || status == progress
}

/** Non-music shelves surfaced on Discus TV. */
enum class TvShelfKind(
    val key: String,
    @param:StringRes val labelRes: Int,
    val supportsProgress: Boolean = true
) {
    MUSIC_DISCS("music_discs", R.string.tv_shelf_music_discs, false),
    MOVIES_TV("movies_tv", R.string.tv_shelf_movies_tv, true),
    GAMES("games", R.string.tv_shelf_games, true),
    BOOKS_COMICS("books_comics", R.string.tv_shelf_books_comics, true),
    BOARD_GAMES("board_games", R.string.tv_shelf_board_games, true),
    DEVICES("devices", R.string.tv_shelf_devices, false)
}

/** Rich item representation across Movies & TV, Games, Books & Comics, Board Games, and Devices. */
data class TvShelfItem(
    val id: String,
    val kind: TvShelfKind,
    val title: String,
    val format: String,
    val year: Int? = null,
    val progress: ShelfProgress = ShelfProgress.NOT_STARTED,
    val lentTo: String? = null,
    val addedYear: Int = currentYear(),
    val finishedYear: Int? = null,
    val notes: String? = null,
    // Movies & TV
    val isTv: Boolean = false,
    val season: Int? = null,
    val episode: Int? = null,
    val director: String? = null,
    val cast: List<String> = emptyList(),
    val runtimeMinutes: Int? = null,
    // Games
    val steamMinutes: Int = 0,
    val consoleMinutes: Int = 0,
    val handheldMinutes: Int = 0,
    // Books & Comics
    val author: String? = null,
    val currentPage: Int? = null,
    val totalPages: Int? = null,
    val seriesName: String? = null,
    val seriesIndex: Int? = null,
    val seriesTotal: Int? = null,
    val isComic: Boolean = false,
    // Board Games
    val designer: String? = null,
    val players: String? = null,
    val playtimeMinutes: Int? = null,
    val playCount: Int = 0,
    // Devices
    val model: String? = null,
    val pairedTo: String? = null,
    val connectedTo: String? = null,
    val batteryPercent: Int? = null,
    val batteryHealth: String? = null,
    val warrantyUntil: String? = null,
    val photoUrl: String? = null
) {
    val totalGameMinutes: Int
        get() = steamMinutes + consoleMinutes + handheldMinutes

    fun lendingBadge(): String? = lentTo?.trim()?.takeIf { it.isNotEmpty() }?.let { "Lent to $it" }

    fun seasonEpisodeTag(): String? {
        val s = season?.takeIf { it > 0 }
        val e = episode?.takeIf { it > 0 }
        return when {
            s != null && e != null -> String.format(Locale.US, "S%02dE%02d", s, e)
            s != null -> String.format(Locale.US, "S%02d", s)
            e != null -> String.format(Locale.US, "E%02d", e)
            else -> null
        }
    }

    fun playtimeBreakdown(): String? {
        val total = totalGameMinutes
        if (total <= 0) return null
        val parts = buildList {
            if (steamMinutes > 0) add("PC ${formatDuration(steamMinutes)}")
            if (consoleMinutes > 0) add("Console ${formatDuration(consoleMinutes)}")
            if (handheldMinutes > 0) add("Handheld ${formatDuration(handheldMinutes)}")
        }
        return if (parts.size > 1) {
            "${formatDuration(total)} total (${parts.joinToString(" · ")})"
        } else {
            "${formatDuration(total)} played"
        }
    }

    fun bookProgressText(): String? {
        val pagePart = when {
            currentPage != null && totalPages != null && totalPages > 0 -> {
                val pct = ((currentPage.toFloat() / totalPages) * 100f).toInt().coerceIn(0, 100)
                "p. $currentPage/$totalPages ($pct%)"
            }

            totalPages != null && totalPages > 0 -> "$totalPages pages"

            currentPage != null && currentPage > 0 -> "p. $currentPage"

            else -> null
        }
        val seriesPart = when {
            !seriesName.isNullOrBlank() && seriesIndex != null && seriesTotal != null ->
                "$seriesName #$seriesIndex of $seriesTotal"

            !seriesName.isNullOrBlank() && seriesIndex != null -> "$seriesName #$seriesIndex"

            !seriesName.isNullOrBlank() -> seriesName

            else -> null
        }
        return listOfNotNull(pagePart, seriesPart).takeIf { it.isNotEmpty() }?.joinToString(" · ")
    }

    fun deviceConnectionText(): String? {
        val paired = pairedTo?.trim()?.takeIf { it.isNotEmpty() }?.let { "Paired: $it" }
        val connected = connectedTo?.trim()?.takeIf { it.isNotEmpty() }?.let { "Connected to: $it" }
        return listOfNotNull(paired, connected).takeIf { it.isNotEmpty() }?.joinToString(" · ")
    }

    fun deviceHealthText(): String? {
        val battery = when {
            batteryPercent != null && !batteryHealth.isNullOrBlank() ->
                "Battery: $batteryPercent% ($batteryHealth)"

            batteryPercent != null -> "Battery: $batteryPercent%"

            !batteryHealth.isNullOrBlank() -> "Battery: $batteryHealth"

            else -> null
        }
        val warranty = warrantyUntil?.trim()?.takeIf { it.isNotEmpty() }?.let { "Warranty: $it" }
        return listOfNotNull(battery, warranty).takeIf { it.isNotEmpty() }?.joinToString(" · ")
    }

    fun cardSubtitle(): String = when (kind) {
        TvShelfKind.MUSIC_DISCS -> listOfNotNull(author, format, year?.toString()).joinToString(" · ")

        TvShelfKind.MOVIES_TV -> listOfNotNull(
            format,
            seasonEpisodeTag(),
            director?.let { "Dir. $it" },
            year?.toString()
        ).joinToString(" · ")

        TvShelfKind.GAMES -> listOfNotNull(
            format,
            playtimeBreakdown(),
            year?.toString()
        ).joinToString(" · ")

        TvShelfKind.BOOKS_COMICS -> listOfNotNull(
            author,
            bookProgressText() ?: format,
            year?.toString()
        ).joinToString(" · ")

        TvShelfKind.BOARD_GAMES -> listOfNotNull(
            designer,
            players?.let { "$it players" },
            playCount.takeIf { it > 0 }?.let { "$it plays" }
        ).joinToString(" · ")

        TvShelfKind.DEVICES -> listOfNotNull(
            format,
            deviceConnectionText(),
            deviceHealthText()
        ).joinToString(" · ")
    }

    fun detailLines(): List<String> = buildList {
        val header = listOfNotNull(format, year?.toString()).joinToString(" · ")
        if (header.isNotBlank()) add(header)
        when (kind) {
            TvShelfKind.MUSIC_DISCS -> author?.let { add("Artist: $it") }

            TvShelfKind.MOVIES_TV -> {
                seasonEpisodeTag()?.let { add("Episode: $it") }
                director?.takeIf { it.isNotBlank() }?.let { add("Director: $it") }
                if (cast.isNotEmpty()) add("Cast: ${cast.joinToString(", ")}")
                runtimeMinutes?.takeIf { it > 0 }?.let { add("Runtime: ${formatDuration(it)}") }
            }

            TvShelfKind.GAMES -> {
                playtimeBreakdown()?.let { add("Playtime: $it") }
            }

            TvShelfKind.BOOKS_COMICS -> {
                author?.takeIf { it.isNotBlank() }?.let { add("Author: $it") }
                bookProgressText()?.let { add("Progress: $it") }
            }

            TvShelfKind.BOARD_GAMES -> {
                designer?.takeIf { it.isNotBlank() }?.let { add("Designer: $it") }
                players?.takeIf { it.isNotBlank() }?.let { add("Players: $it") }
                playtimeMinutes?.takeIf { it > 0 }?.let { add("Session: ${formatDuration(it)}") }
                if (playCount > 0) add("Logged plays: $playCount")
            }

            TvShelfKind.DEVICES -> {
                model?.takeIf { it.isNotBlank() }?.let { add("Model: $it") }
                deviceConnectionText()?.let { add(it) }
                deviceHealthText()?.let { add(it) }
            }
        }
        lendingBadge()?.let { add(it) }
        notes?.takeIf { it.isNotBlank() }?.let { add("Note: $it") }
    }

    companion object {
        fun formatDuration(minutes: Int): String {
            if (minutes < 60) return "${minutes}m"
            val h = minutes / 60
            val m = minutes % 60
            return if (m == 0) "${h}h" else "${h}h ${m}m"
        }

        fun currentYear(): Int = Calendar.getInstance().get(Calendar.YEAR)
    }
}

/** Unified Year in Media summary across all non-music shelves. */
data class YearInMediaStats(
    val year: Int,
    val totalItems: Int,
    val finishedCount: Int,
    val inProgressCount: Int,
    val notStartedCount: Int,
    val moviesWatchedMinutes: Int,
    val gamesPlayedMinutes: Int,
    val pagesRead: Int,
    val boardGamePlays: Int,
    val lentOutCount: Int,
    val deviceCount: Int,
    val byKindFinished: Map<TvShelfKind, Int>
) {
    fun summaryLines(): List<String> = listOf(
        "Completed in $year: $finishedCount finished · $inProgressCount in progress · $notStartedCount not started",
        "Movies & TV: ${byKindFinished[TvShelfKind.MOVIES_TV] ?: 0} finished (${TvShelfItem.formatDuration(
            moviesWatchedMinutes
        )} watched)",
        "Games: ${byKindFinished[TvShelfKind.GAMES] ?: 0} finished (${TvShelfItem.formatDuration(
            gamesPlayedMinutes
        )} unified playtime)",
        "Books & Comics: ${byKindFinished[TvShelfKind.BOOKS_COMICS] ?: 0} finished ($pagesRead pages tracked)",
        "Board Games: ${byKindFinished[TvShelfKind.BOARD_GAMES] ?: 0} finished ($boardGamePlays logged plays)",
        "Devices: $deviceCount tracked · Lent out: $lentOutCount"
    )
}

/**
 * The shelves besides music. What is on them comes from [catalog]; the progress set on this TV is
 * kept here. Without a catalog the shelves are empty: nothing is ever made up.
 */
class TvShelfStore(
    private val prefs: SharedPreferences,
    private val catalog: () -> List<TvShelfItem> = { emptyList() }
) {
    constructor(context: Context, catalog: () -> List<TvShelfItem> = { emptyList() }) : this(
        context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE),
        catalog
    )

    fun allItems(): List<TvShelfItem> {
        val base = catalog()
        val overrides = loadStatusOverrides()
        return base.map { item ->
            val override = overrides[item.id]
            if (override != null) {
                item.copy(
                    progress = override.first,
                    finishedYear = override.second ?: item.finishedYear
                )
            } else {
                item
            }
        }
    }

    fun itemsFor(
        kind: TvShelfKind,
        filter: ShelfProgressFilter = ShelfProgressFilter.ALL
    ): List<TvShelfItem> = allItems().filter {
        it.kind == kind &&
            (!kind.supportsProgress || filter.matches(it.progress))
    }

    fun setProgress(
        itemId: String,
        progress: ShelfProgress,
        year: Int = TvShelfItem.currentYear()
    ) {
        val json = loadOverridesJson()
        val entry = JSONObject()
            .put("progress", progress.key)
            .apply {
                if (progress == ShelfProgress.FINISHED) put("finishedYear", year)
            }
        json.put(itemId, entry)
        prefs.edit().putString(KEY_STATUS_OVERRIDES, json.toString()).apply()
    }

    fun yearInMedia(year: Int = TvShelfItem.currentYear()): YearInMediaStats {
        val all = allItems()
        val trackable = all.filter { it.kind.supportsProgress }
        val finishedThisYear = trackable.filter {
            it.progress == ShelfProgress.FINISHED &&
                (it.finishedYear == null || it.finishedYear == year)
        }
        val byKind = finishedThisYear.groupingBy { it.kind }.eachCount()
        return YearInMediaStats(
            year = year,
            totalItems = all.size,
            finishedCount = finishedThisYear.size,
            inProgressCount = trackable.count { it.progress == ShelfProgress.IN_PROGRESS },
            notStartedCount = trackable.count { it.progress == ShelfProgress.NOT_STARTED },
            moviesWatchedMinutes = all.filter {
                it.kind == TvShelfKind.MOVIES_TV &&
                    it.progress != ShelfProgress.NOT_STARTED
            }
                .sumOf { it.runtimeMinutes ?: 0 },
            gamesPlayedMinutes = all.filter { it.kind == TvShelfKind.GAMES }
                .sumOf { it.totalGameMinutes },
            pagesRead = all.filter { it.kind == TvShelfKind.BOOKS_COMICS }
                .sumOf { item ->
                    when (item.progress) {
                        ShelfProgress.FINISHED -> item.totalPages ?: item.currentPage ?: 0
                        ShelfProgress.IN_PROGRESS -> item.currentPage ?: 0
                        ShelfProgress.NOT_STARTED -> 0
                    }
                },
            boardGamePlays = all.filter {
                it.kind == TvShelfKind.BOARD_GAMES
            }.sumOf { it.playCount },
            lentOutCount = all.count { !it.lentTo.isNullOrBlank() },
            deviceCount = all.count { it.kind == TvShelfKind.DEVICES },
            byKindFinished = byKind
        )
    }

    private fun loadStatusOverrides(): Map<String, Pair<ShelfProgress, Int?>> {
        val json = loadOverridesJson()
        val result = HashMap<String, Pair<ShelfProgress, Int?>>()
        val keys = json.keys()
        while (keys.hasNext()) {
            val id = keys.next()
            val obj = json.optJSONObject(id) ?: continue
            val progress = ShelfProgress.parse(obj.optString("progress"))
            val year = obj.optInt("finishedYear").takeIf { it > 0 }
            result[id] = progress to year
        }
        return result
    }

    private fun loadOverridesJson(): JSONObject {
        val raw = prefs.getString(KEY_STATUS_OVERRIDES, null) ?: return JSONObject()
        return runCatching { JSONObject(raw) }.getOrElse { JSONObject() }
    }

    companion object {
        private const val PREFS_NAME = "tv_shelves_prefs"
        private const val KEY_STATUS_OVERRIDES = "status_overrides"
    }
}
