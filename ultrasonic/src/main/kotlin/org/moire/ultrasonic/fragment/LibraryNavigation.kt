/*
 * LibraryNavigation.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.content.Context
import android.os.Bundle
import androidx.navigation.ActionOnlyNavDirections
import androidx.navigation.NavController
import androidx.navigation.NavDirections
import androidx.navigation.NavOptions
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.view.SortOrder

/** Opens the screens of the Library, from its home and from [LibrarySectionBar]. */
object LibraryNavigation {
    // One step below the home, so Back leads home however many lists were visited.
    private val belowHome = NavOptions.Builder().setPopUpTo(R.id.mainFragment, false).build()

    fun open(navController: NavController, context: Context, tab: LibraryTab) {
        val title = context.getString(tab.title)
        if (tab == LibraryTab.ALBUMS) {
            val order = Settings.lastAlbumSortOrder.ifEmpty { SortOrder.BY_NAME.name }
            openAlbums(navController, title, order)
        } else {
            navController.navigate(directionsFor(tab, title), belowHome)
        }
    }

    fun openAlbums(navController: NavController, title: String, order: String) {
        val args = NavigationGraphDirections.toAlbumList(
            AlbumListType.NEWEST,
            title = title,
            size = Settings.maxAlbums
        ).arguments
        args.putString(AlbumListFragment.ARG_ORDER_TYPE, order)
        navController.navigate(R.id.albumListFragment, args, belowHome)
    }

    /** The main list a screen shows; null for every other screen, such as one artist's albums. */
    fun sectionOf(destinationId: Int, arguments: Bundle?): LibraryTab? {
        fun given(name: String) = arguments?.getBoolean(name) == true
        return when (destinationId) {
            R.id.artistListFragment -> LibraryTab.ARTISTS

            R.id.albumListFragment -> LibraryTab.ALBUMS.takeUnless { given("byArtist") }

            R.id.selectGenreFragment -> LibraryTab.GENRES

            R.id.trackCollectionFragment -> when {
                given("getSongs") -> LibraryTab.SONGS
                given("getStarred") -> LibraryTab.STARRED
                else -> null
            }

            else -> null
        }
    }

    private fun directionsFor(tab: LibraryTab, title: String): NavDirections = when (tab) {
        LibraryTab.ARTISTS -> NavigationGraphDirections.toArtistList(title = title)
        LibraryTab.SONGS -> NavigationGraphDirections.toTrackCollection(getSongs = true)
        LibraryTab.STARRED -> NavigationGraphDirections.toTrackCollection(getStarred = true)
        LibraryTab.RANDOM -> NavigationGraphDirections.toTrackCollection(getRandom = true)
        LibraryTab.GENRES -> NavigationGraphDirections.toGenreList()
        LibraryTab.BOOKMARKS -> NavigationGraphDirections.toBookmarks()
        LibraryTab.VIDEOS -> NavigationGraphDirections.toTrackCollection(getVideos = true)
        LibraryTab.PODCASTS -> ActionOnlyNavDirections(R.id.podcastFragment)
        LibraryTab.DOWNLOADS -> ActionOnlyNavDirections(R.id.downloadsFragment)
        LibraryTab.HISTORY -> ActionOnlyNavDirections(R.id.historyFragment)
        LibraryTab.SHARES -> ActionOnlyNavDirections(R.id.sharesFragment)
        LibraryTab.CHAT -> ActionOnlyNavDirections(R.id.chatFragment)
        LibraryTab.ALBUMS -> error("Albums open through openAlbums")
    }
}
