/*
 * TitleDetail.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import androidx.annotation.StringRes
import org.json.JSONObject
import org.moire.ultrasonic.R

private val STORIES =
    setOf(TitleKind.MOVIE, TitleKind.GAME, TitleKind.BOOK, TitleKind.BOARDGAME)
private val DEVICES = setOf(TitleKind.CONSOLE, TitleKind.TECH)

/** What else can be known of a thing on a shelf, as the user wrote it. In the order shown. */
enum class TitleDetail(
    val word: String,
    @param:StringRes val label: Int,
    /** Null for all. */
    private val kinds: Set<TitleKind>? = null
) {
    EDITION("edition", R.string.kind_edition),
    AKA("aka", R.string.kind_aka, STORIES - TitleKind.BOARDGAME),
    SERIES("series", R.string.kind_series, setOf(TitleKind.BOOK)),
    SEASON_EPISODE("episode", R.string.kind_episode, setOf(TitleKind.MOVIE)),
    GENRE("genre", R.string.kind_genre, STORIES),
    DIRECTOR("director", R.string.kind_director, setOf(TitleKind.MOVIE)),
    CAST("cast", R.string.kind_cast, setOf(TitleKind.MOVIE)),
    PLAYERS("players", R.string.kind_players, setOf(TitleKind.GAME, TitleKind.BOARDGAME)),
    LENGTH("length", R.string.kind_length, setOf(TitleKind.BOARDGAME)),
    MODEL("model", R.string.kind_model, DEVICES),
    COLOR("color", R.string.kind_color, DEVICES),
    PLATFORM("platform", R.string.kind_platform, DEVICES),
    PAIRED_TO("paired", R.string.kind_paired_to, DEVICES),
    STORAGE("storage", R.string.kind_storage, DEVICES),
    BATTERY("battery", R.string.kind_battery, DEVICES),
    WARRANTY("warranty", R.string.kind_warranty, DEVICES),
    CONDITION("condition", R.string.kind_condition),
    PLACE("place", R.string.kind_kept),
    SYNOPSIS("synopsis", R.string.kind_synopsis, STORIES),
    NOTE("note", R.string.kind_note);

    val isLong get() = this == SYNOPSIS || this == NOTE

    fun isOf(kind: TitleKind) = kinds == null || kind in kinds

    companion object {
        /** Also those that the kind of the thing does not have here. */
        internal fun allIn(json: JSONObject): Map<TitleDetail, String> =
            entries.mapNotNull { detail -> json.words(detail.word)?.let { detail to it } }.toMap()
    }
}
