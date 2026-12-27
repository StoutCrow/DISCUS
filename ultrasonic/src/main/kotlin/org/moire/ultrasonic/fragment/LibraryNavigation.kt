/*
 * LibraryNavigation.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.os.Bundle
import androidx.fragment.app.Fragment
import androidx.navigation.ActionOnlyNavDirections
import androidx.navigation.NavController
import androidx.navigation.NavDirections
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.view.SortOrder

/** Opens the lists of [LibraryTab]. */
object LibraryNavigation {
    // As many albums as a server gives at once, so that the letters beside them are complete.
    private const val ALBUMS = 500

    fun open(navController: NavController, tab: LibraryTab) = navController.navigate(pageOf(tab))

    fun openAlbums(navController: NavController, title: String, order: String) =
        navController.navigate(R.id.albumListFragment, albums(title, order, Settings.maxAlbums))

    private fun albums(title: String?, order: String, size: Int) =
        NavigationGraphDirections.toAlbumList(AlbumListType.NEWEST, title = title, size = size)
            .arguments.apply { putString(AlbumListFragment.ARG_ORDER_TYPE, order) }

    /** One of the lists of the Library or the Collection. */
    @Suppress("CyclomaticComplexMethod") // one line for each
    fun listOf(tab: LibraryTab): Fragment = when (tab) {
        LibraryTab.ALBUMS -> AlbumListFragment().apply {
            val order = Settings.lastAlbumSortOrder.ifEmpty { SortOrder.BY_NAME.name }
            arguments = albums(null, order, maxOf(ALBUMS, Settings.maxAlbums))
        }

        LibraryTab.ARTISTS -> ArtistListFragment().apply {
            arguments = NavigationGraphDirections.toArtistList().arguments
        }

        LibraryTab.SONGS -> TrackCollectionFragment().apply {
            arguments = NavigationGraphDirections.toTrackCollection(getSongs = true).arguments
        }

        LibraryTab.PLAYLISTS -> PlaylistsFragment().apply { arguments = Bundle() }

        LibraryTab.GENRES -> SelectGenreFragment()

        LibraryTab.DISCS -> DiscsFragment.of(null)

        LibraryTab.MOVIES -> DiscsFragment.of(TitleKind.MOVIE)

        LibraryTab.GAMES -> DiscsFragment.of(TitleKind.GAME)

        LibraryTab.BOOKS -> DiscsFragment.of(TitleKind.BOOK)

        LibraryTab.BOARD_GAMES -> DiscsFragment.of(TitleKind.BOARDGAME)

        LibraryTab.CONSOLES -> DiscsFragment.of(TitleKind.CONSOLE)

        LibraryTab.TECH -> DiscsFragment.of(TitleKind.TECH)

        LibraryTab.CARDS -> DiscsFragment.of(TitleKind.CARD)

        LibraryTab.COLLECTIONS -> DiscsFragment.of(TitleKind.ITEM)

        LibraryTab.CONCERTS -> DiaryFragment()

        else -> error("$tab is not in the Library")
    }

    internal fun pageOf(tab: LibraryTab): NavDirections = when (tab) {
        LibraryTab.STARRED -> NavigationGraphDirections.toTrackCollection(getStarred = true)
        LibraryTab.RANDOM -> NavigationGraphDirections.toTrackCollection(getRandom = true)
        LibraryTab.BOOKMARKS -> NavigationGraphDirections.toBookmarks()
        LibraryTab.VIDEOS -> NavigationGraphDirections.toTrackCollection(getVideos = true)
        LibraryTab.PODCASTS -> ActionOnlyNavDirections(R.id.podcastFragment)
        LibraryTab.AIR -> ActionOnlyNavDirections(R.id.airFragment)
        LibraryTab.DOWNLOADS -> ActionOnlyNavDirections(R.id.downloadsFragment)
        LibraryTab.HISTORY -> ActionOnlyNavDirections(R.id.historyFragment)
        LibraryTab.SHARES -> ActionOnlyNavDirections(R.id.sharesFragment)
        LibraryTab.CHAT -> ActionOnlyNavDirections(R.id.chatFragment)
        else -> error("$tab opens in the Library")
    }
}
