/*
 * AlbumRowBinder.kt
 * Copyright (C) 2009-2021 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.content.Context
import android.view.LayoutInflater
import android.view.MenuItem
import android.view.View
import android.view.ViewGroup
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import androidx.appcompat.R as AppCompatR
import androidx.core.view.isVisible
import androidx.core.view.updateLayoutParams
import androidx.media3.common.HeartRating
import androidx.recyclerview.widget.RecyclerView
import com.drakeet.multitype.ItemViewDelegate
import com.google.android.material.R as MaterialR
import com.google.android.material.color.MaterialColors
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.RatingUpdate
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.service.UltrasonicBus
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.LayoutType
import org.moire.ultrasonic.util.LibraryLayout
import org.moire.ultrasonic.util.ReleaseKind
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.ViewSettings
import org.moire.ultrasonic.view.CoverView

/**
 * Creates a Row in a RecyclerView which contains the details of an Album
 */
open class AlbumRowDelegate(
    open val onItemClick: (Album) -> Unit,
    open val onContextMenuClick: (MenuItem, Album) -> Boolean,
    private val imageLoaderProvider: ImageLoaderProvider,
    private val popupMenuFactory: PopupMenuFactory
) : ItemViewDelegate<Album, AlbumRowDelegate.ListViewHolder>() {

    private val starDrawable: Int = R.drawable.rating_star_full
    private val starHollowDrawable: Int = R.drawable.rating_star_hollow

    open var layoutType = LayoutType.LIST

    override fun onBindViewHolder(holder: ListViewHolder, item: Album) {
        val (name, below) = SongText.albumLines(holder.itemView.resources, item)
        holder.album.text = name
        holder.artist.text = SongText.line(below, SongText.year(item.year))
        val releaseBadge = ReleaseKind.classify(item).badge
        holder.releaseBadge?.text = releaseBadge
        holder.releaseBadge?.isVisible = releaseBadge != null
        holder.details.setOnClickListener { onItemClick(item) }
        holder.coverArt.setOnClickListener { onItemClick(item) }
        holder.details.setOnLongClickListener {
            popupMenuFactory.showCollectionSheet(
                view = holder.itemView,
                title = name,
                subtitle = below,
                loadCover = { cover ->
                    imageLoaderProvider.getImageLoader().loadImage(
                        cover,
                        item,
                        false,
                        0,
                        R.drawable.unknown_album
                    )
                },
                first = heartAction(holder, item),
                onClick = { menuItem -> onContextMenuClick(menuItem, item) }
            )

            true
        }
        holder.coverArtId = item.coverArt
        showStar(holder, item.starred)
        holder.star.setOnClickListener { onStarClick(item, holder) }

        (holder.coverArt as? CoverView)?.disc =
            LibraryLayout.albumLook.takeIf { layoutType == LayoutType.COVER && it.isDisc }

        // Bind the load request synchronously: Coil keys its requests per view and
        // retargets them when the holder is rebound, so a background dispatcher hop is
        // not needed and would only risk binding the request to a stale holder.
        imageLoaderProvider.getImageLoader().loadImage(
            holder.coverArt,
            item,
            false,
            0,
            R.drawable.unknown_album,
            decodeCap = coverPx(holder.coverArt)
        )
    }

    /** A larger picture would have to be made smaller again in each frame of a scroll. */
    private fun coverPx(cover: ImageView): Int = if (layoutType == LayoutType.COVER) {
        val screen = cover.resources
        screen.displayMetrics.widthPixels / ViewSettings.albumColumns(screen.configuration)
    } else {
        cover.layoutParams.height
    }

    /**
     * Holds the view properties of an Item row
     */
    open class ListViewHolder(view: View) : RecyclerView.ViewHolder(view) {

        var album: TextView
        var artist: TextView
        var releaseBadge: TextView?
        var details: LinearLayout
        var coverArt: ImageView
        var star: ImageView
        var coverArtId: String? = null

        constructor(parent: ViewGroup, inflater: LayoutInflater) : this(
            inflater.inflate(R.layout.list_item_album, parent, false)
        )

        init {
            album = view.findViewById(R.id.album_title)
            artist = view.findViewById(R.id.album_artist)
            releaseBadge = view.findViewById(R.id.album_release_badge)
            details = view.findViewById(R.id.row_album_details)
            coverArt = view.findViewById(R.id.cover_art)
            star = view.findViewById(R.id.album_star)
            coverArtId = null
        }
    }

    /**
     * Holds the view properties of an Item row
     */
    class CoverViewHolder(view: View) : ListViewHolder(view) {
        constructor(parent: ViewGroup, inflater: LayoutInflater) : this(
            inflater.inflate(R.layout.grid_item_album, parent, false)
        )
    }

    private fun heartAction(holder: ListViewHolder, item: Album): SheetAction {
        val label = if (item.starred) R.string.sheet_no_heart else R.string.sheet_heart
        return SheetAction(holder.itemView.context.getString(label), R.drawable.player_heart) {
            onStarClick(item, holder)
        }
    }

    private fun showStar(holder: ListViewHolder, starred: Boolean) {
        val star = holder.star
        if (layoutType == LayoutType.COVER) {
            // There is little room under a cover: the names get it all when there is no star.
            star.isVisible = starred
            holder.artist.updateLayoutParams<ViewGroup.MarginLayoutParams> {
                marginEnd = if (starred) star.layoutParams.width else 0
            }
            if (!starred) return
        }
        star.setImageResource(if (starred) starDrawable else starHollowDrawable)
        star.tintStar(starred)
    }

    /**
     * Handles the star / unstar action for an album
     */
    private fun onStarClick(entry: Album, holder: ListViewHolder) {
        entry.starred = !entry.starred
        showStar(holder, entry.starred)

        UltrasonicBus.publishRatingSubmitted(
            RatingUpdate(
                entry.id,
                HeartRating(entry.starred)
            )
        )
    }

    override fun onCreateViewHolder(context: Context, parent: ViewGroup): ListViewHolder =
        when (layoutType) {
            LayoutType.LIST -> ListViewHolder(
                parent,
                LayoutInflater.from(context)
            )

            else -> CoverViewHolder(
                parent,
                LayoutInflater.from(context)
            )
        }
}

class AlbumGridDelegate(
    onItemClick: (Album) -> Unit,
    onContextMenuClick: (MenuItem, Album) -> Boolean,
    imageLoaderProvider: ImageLoaderProvider,
    popupMenuFactory: PopupMenuFactory
) : AlbumRowDelegate(onItemClick, onContextMenuClick, imageLoaderProvider, popupMenuFactory) {
    override var layoutType = LayoutType.COVER
}

/** A star that is not set stays quiet, so that a list of them does not shout. */
internal fun ImageView.tintStar(starred: Boolean) = setColorFilter(
    MaterialColors.getColor(
        this,
        if (starred) AppCompatR.attr.colorPrimary else MaterialR.attr.colorOnSurfaceVariant
    )
)
