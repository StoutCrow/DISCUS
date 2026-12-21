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
 * The rows of the library home list, in the order they are shown. Each opens its own screen.
 * Search, Playlists and Settings are bottom tabs, not rows. The last rows are the pages the
 * side drawer used to hold; some depend on what the server offers.
 */
enum class LibraryTab(@StringRes val title: Int, @DrawableRes val icon: Int) {
    ARTISTS(R.string.main_artists_title, R.drawable.ic_artist),
    ALBUMS(R.string.main_albums_title, R.drawable.ic_library_album),
    NEWEST(R.string.main_albums_newest, R.drawable.ic_library_album),
    RECENT(R.string.main_albums_recent, R.drawable.ic_library_album),
    STARRED(R.string.main_songs_starred, R.drawable.rating_star_hollow),
    RANDOM(R.string.main_songs_random, R.drawable.media_shuffle),
    GENRES(R.string.main_genres_title, R.drawable.ic_library_genre),
    FOLDERS(R.string.music_library_label, R.drawable.ic_menu_browse),
    PODCASTS(R.string.podcasts_label, R.drawable.ic_menu_podcasts),
    DOWNLOADS(R.string.menu_downloads, R.drawable.ic_menu_download),
    BOOKMARKS(R.string.button_bar_bookmarks, R.drawable.ic_menu_bookmark),
    SHARES(R.string.button_bar_shares, R.drawable.ic_menu_share),
    CHAT(R.string.button_bar_chat, R.drawable.ic_menu_chat),
    VIDEOS(R.string.main_videos, R.drawable.ic_baseline_videos);

    companion object {
        /**
         * Every row in the user's saved [order] (names, comma separated). Rows the saved text
         * doesn't name, such as ones added by an update, follow in their default place.
         */
        fun ordered(order: String): List<LibraryTab> {
            val saved = order.split(',').mapNotNull { name -> entries.find { it.name == name } }
                .distinct()
            return saved + entries.filter { it !in saved }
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
