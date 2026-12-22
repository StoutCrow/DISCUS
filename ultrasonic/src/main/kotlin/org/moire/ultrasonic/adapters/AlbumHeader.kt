package org.moire.ultrasonic.adapters

import android.content.res.Resources
import java.util.HashSet
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.util.FormatUtil
import org.moire.ultrasonic.util.FormatUtil.getGrandparent
import org.moire.ultrasonic.util.Settings.shouldUseFolderForArtistName

class AlbumHeader(var entries: List<MusicDirectory.Child>, var name: String?) {
    var isAllVideo: Boolean
        private set

    var totalDuration: Long
        private set

    var childCount = 0

    private val _artists: MutableSet<String>
    private val _grandParents: MutableSet<String>
    private val _genres: MutableSet<String>
    private val _years: MutableSet<Int>

    val artists: Set<String>
        get() = _artists

    val grandParents: Set<String>
        get() = _grandParents

    val genres: Set<String>
        get() = _genres

    val years: Set<Int>
        get() = _years

    private fun processGrandParents(entry: MusicDirectory.Child) {
        val grandParent = getGrandparent(entry.path)
        if (grandParent != null) {
            _grandParents.add(grandParent)
        }
    }

    @Suppress("NestedBlockDepth")
    private fun processEntries(list: List<MusicDirectory.Child>) {
        entries = list
        childCount = entries.size
        for (entry in entries) {
            if (!entry.isVideo) {
                isAllVideo = false
            }
            if (!entry.isDirectory) {
                if (shouldUseFolderForArtistName) {
                    processGrandParents(entry)
                }
                if (entry.artist != null) {
                    val duration = entry.duration
                    if (duration != null) {
                        totalDuration += duration.toLong()
                    }
                    _artists.add(entry.artist!!)
                }
                if (entry.genre != null) {
                    _genres.add(entry.genre!!)
                }
                if (entry.year != null) {
                    _years.add(entry.year!!)
                }
            }
        }
    }

    init {
        _artists = HashSet()
        _grandParents = HashSet()
        _genres = HashSet()
        _years = HashSet()

        isAllVideo = true
        totalDuration = 0

        processEntries(entries)
    }

    private fun artistName(resources: Resources): String {
        // A guest on one song does not make an album one of various artists.
        val most = entries.mapNotNull {
            it.artist
        }.groupingBy { it }.eachCount().maxByOrNull { it.value }
        return when {
            most != null && most.value * 2 > childCount -> most.key
            grandParents.size == 1 -> grandParents.first()
            else -> resources.getString(R.string.common_various_artists)
        }
    }

    /** The top of the page; an [album] also names its artist, genre and year. */
    fun toPage(resources: Resources, album: Boolean): PageHeader {
        val facts = listOfNotNull(
            genres.singleOrNull()?.takeIf { album && it.isNotBlank() },
            years.singleOrNull()?.takeIf { album }?.toString(),
            resources.getQuantityString(R.plurals.n_songs, childCount, childCount),
            FormatUtil.formatTotalDuration(totalDuration).takeIf { totalDuration > 0 }
        )
        return PageHeader(
            title = name,
            subtitle = if (album) artistName(resources) else null,
            details = facts.joinToString(PageHeader.SEPARATOR),
            entry = entries.firstOrNull { !it.coverArt.isNullOrEmpty() } ?: entries.firstOrNull()
        )
    }
}
