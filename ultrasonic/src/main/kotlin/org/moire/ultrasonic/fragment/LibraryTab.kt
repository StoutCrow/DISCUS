/*
 * LibraryTabs.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import org.moire.ultrasonic.R

/**
 * All the lists. Those of the Library and of the Collection stand side by side there, in this
 * order; the others open from "More" on Home, and some of those depend on what the server offers.
 */
enum class LibraryTab(
    @StringRes val title: Int,
    @DrawableRes val icon: Int,
    val place: Place = Place.MORE
) {
    SONGS(R.string.main_songs_title, R.drawable.ic_library, Place.LIBRARY),
    ALBUMS(R.string.main_albums_title, R.drawable.ic_library_album, Place.LIBRARY),
    ARTISTS(R.string.main_artists_title, R.drawable.ic_artist, Place.LIBRARY),
    GENRES(R.string.main_genres_title, R.drawable.ic_library_genre, Place.LIBRARY),
    PLAYLISTS(R.string.playlist_label, R.drawable.ic_menu_playlists, Place.LIBRARY),
    DISCS(R.string.disc_title, R.drawable.logo_record, Place.COLLECTION),
    MOVIES(R.string.title_movies, R.drawable.ic_baseline_videos, Place.COLLECTION),
    GAMES(R.string.title_games, R.drawable.ic_shelf_games, Place.COLLECTION),
    BOOKS(R.string.kind_books, R.drawable.ic_shelf_books, Place.COLLECTION),
    BOARD_GAMES(R.string.kind_board_games, R.drawable.ic_shelf_board_games, Place.COLLECTION),
    CONSOLES(R.string.kind_consoles, R.drawable.ic_shelf_consoles, Place.COLLECTION),
    TECH(R.string.kind_tech, R.drawable.ic_shelf_tech, Place.COLLECTION),
    CARDS(R.string.kind_cards, R.drawable.ic_shelf_cards, Place.COLLECTION),
    COLLECTIONS(R.string.kind_collections, R.drawable.ic_shelf_items, Place.COLLECTION),
    CONCERTS(R.string.diary_title, R.drawable.ic_ticket, Place.COLLECTION),
    STARRED(R.string.main_songs_starred, R.drawable.rating_star_hollow),
    RANDOM(R.string.main_songs_random, R.drawable.media_shuffle),
    PODCASTS(R.string.podcasts_label, R.drawable.ic_menu_podcasts),
    AIR(R.string.air_title, R.drawable.ic_air),
    DOWNLOADS(R.string.menu_downloads, R.drawable.ic_menu_download),
    HISTORY(R.string.history_title, R.drawable.ic_history),
    BOOKMARKS(R.string.button_bar_bookmarks, R.drawable.ic_menu_bookmark),
    SHARES(R.string.button_bar_shares, R.drawable.ic_menu_share),
    CHAT(R.string.button_bar_chat, R.drawable.ic_menu_chat),
    VIDEOS(R.string.main_videos, R.drawable.ic_baseline_videos);

    enum class Place { LIBRARY, COLLECTION, MORE }

    companion object {
        /**
         * Every row in the user's saved [order] (names, comma separated). Rows the saved text
         * doesn't name, such as ones added by an update, follow in their default place. Those
         * of one [place] stay together.
         */
        fun ordered(order: String): List<LibraryTab> {
            val saved = order.split(',').mapNotNull { name -> entries.find { it.name == name } }
                .distinct()
            return (saved + entries.filter { it !in saved }).sortedBy { it.place }
        }

        /** The rows to show: the user's order, less what they or the server hide. */
        fun arranged(order: String, userHidden: String, serverHidden: Set<LibraryTab>) =
            ordered(order).filter { it !in serverHidden && it !in parse(userHidden) }

        /** Rows as saved text, and back. */
        fun encode(tabs: Collection<LibraryTab>): String = tabs.joinToString(",") { it.name }

        fun parse(text: String): Set<LibraryTab> =
            text.split(',').mapNotNull { name -> entries.find { it.name == name } }.toSet()

        /** The empty-list text of a track list: its own for Starred and Random. */
        @StringRes
        fun emptyText(starred: Boolean, random: Boolean): Int = when {
            starred -> R.string.empty_starred
            random -> R.string.empty_random
            else -> R.string.search_no_match
        }
    }
}
