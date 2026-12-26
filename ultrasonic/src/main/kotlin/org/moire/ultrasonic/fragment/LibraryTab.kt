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
 * The lists of music. The [main] ones stand side by side in the Library, in this order; the
 * others open from "More" on Home, and some of those depend on what the server offers.
 */
enum class LibraryTab(
    @StringRes val title: Int,
    @DrawableRes val icon: Int,
    val main: Boolean = false
) {
    SONGS(R.string.main_songs_title, R.drawable.ic_library, main = true),
    ALBUMS(R.string.main_albums_title, R.drawable.ic_library_album, main = true),
    ARTISTS(R.string.main_artists_title, R.drawable.ic_artist, main = true),
    GENRES(R.string.main_genres_title, R.drawable.ic_library_genre, main = true),
    PLAYLISTS(R.string.playlist_label, R.drawable.ic_menu_playlists, main = true),
    DISCS(R.string.disc_title, R.drawable.logo_record, main = true),
    STARRED(R.string.main_songs_starred, R.drawable.rating_star_hollow),
    RANDOM(R.string.main_songs_random, R.drawable.media_shuffle),
    PODCASTS(R.string.podcasts_label, R.drawable.ic_menu_podcasts),
    DOWNLOADS(R.string.menu_downloads, R.drawable.ic_menu_download),
    HISTORY(R.string.history_title, R.drawable.ic_history),
    BOOKMARKS(R.string.button_bar_bookmarks, R.drawable.ic_menu_bookmark),
    SHARES(R.string.button_bar_shares, R.drawable.ic_menu_share),
    CHAT(R.string.button_bar_chat, R.drawable.ic_menu_chat),
    VIDEOS(R.string.main_videos, R.drawable.ic_baseline_videos);

    companion object {
        /**
         * Every row in the user's saved [order] (names, comma separated). Rows the saved text
         * doesn't name, such as ones added by an update, follow in their default place. The
         * [main] rows always come before the others.
         */
        fun ordered(order: String): List<LibraryTab> {
            val saved = order.split(',').mapNotNull { name -> entries.find { it.name == name } }
                .distinct()
            return (saved + entries.filter { it !in saved }).sortedBy { !it.main }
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
