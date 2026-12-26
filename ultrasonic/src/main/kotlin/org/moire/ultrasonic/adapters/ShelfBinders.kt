/*
 * ShelfBinders.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.recyclerview.widget.RecyclerView
import coil3.load
import com.drakeet.multitype.ItemViewBinder
import org.moire.ultrasonic.R
import org.moire.ultrasonic.imageloader.SteamPicture
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.view.ShelfPicture

/** Puts the right picture in a case. */
class ShelfPictures(private val covers: ImageLoaderProvider) {
    fun load(view: ShelfPicture, thing: ShelfThing, sizeDp: Int) {
        when (thing) {
            is DiscItem -> if (thing.album == null) {
                // Also stops what was being loaded for what stood there before.
                covers.getImageLoader().loadImage(view, null, false, 0)
                view.setImageDrawable(null)
            } else {
                covers.getImageLoader().loadImage(
                    view,
                    thing.album,
                    false,
                    0,
                    decodeCap = (sizeDp * view.resources.displayMetrics.density).toInt()
                )
            }

            is TitleRow.Owned -> view.load(thing.poster)

            is TitleRow.Steam -> view.load(SteamPicture(thing.game.appId))
        }
    }

    companion object {
        const val FRONT_DP = 168

        /** Only its colors are seen. */
        const val SPINE_DP = 32
    }
}

class ShelfTaps(val onClick: (ShelfThing) -> Unit, val onHold: (ShelfThing) -> Unit) {
    fun attach(view: View, thing: ShelfThing) {
        view.setOnClickListener { onClick(thing) }
        view.setOnLongClickListener {
            onHold(thing)
            true
        }
    }
}

class ShelfFrontBinder(private val pictures: ShelfPictures, private val taps: ShelfTaps) :
    ItemViewBinder<ShelfFront, ShelfFrontBinder.Holder>() {
    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val picture: ShelfPicture = view.findViewById(R.id.shelf_picture)
        val name: TextView = view.findViewById(R.id.shelf_name)
        val below: TextView = view.findViewById(R.id.shelf_below)
        val note: TextView = view.findViewById(R.id.shelf_note)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_shelf_front, parent, false))

    override fun onBindViewHolder(holder: Holder, item: ShelfFront) {
        val resources = holder.itemView.resources
        val thing = item.thing
        holder.name.text = thing.name
        holder.below.text = thing.below(resources)
        holder.note.text = thing.note(resources)
        holder.note.isVisible = holder.note.text.isNotEmpty()
        val badge = when (thing) {
            is TitleRow.Owned -> thing.title.formatName
            is TitleRow.Steam -> resources.getString(R.string.title_steam)
            else -> null
        }
        holder.picture.show(thing.case, thing.name, badge)
        pictures.load(holder.picture, thing, ShelfPictures.FRONT_DP)
        taps.attach(holder.itemView, thing)
    }
}

class ShelfSpineBinder(private val pictures: ShelfPictures, private val taps: ShelfTaps) :
    ItemViewBinder<ShelfSpine, ShelfSpineBinder.Holder>() {
    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val picture: ShelfPicture = view.findViewById(R.id.shelf_picture)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_shelf_spine, parent, false)).also {
            // Some fifty are on the screen at once: each is drawn once and then only moved.
            it.picture.setLayerType(View.LAYER_TYPE_HARDWARE, null)
        }

    override fun onBindViewHolder(holder: Holder, item: ShelfSpine) {
        val resources = holder.itemView.resources
        val thing = item.thing
        val disc = thing as? DiscItem
        val text = SongText.line(thing.name, disc?.let { SongText.artists(it.disc.artist) })
        holder.picture.showEdge(thing.case, text, disc?.isOwned == true)
        holder.itemView.contentDescription =
            SongText.line(thing.name, thing.below(resources), thing.note(resources))
        pictures.load(holder.picture, thing, ShelfPictures.SPINE_DP)
        taps.attach(holder.itemView, thing)
    }
}

class ShelfHeadingBinder : ItemViewBinder<ShelfHeading, ShelfHeadingBinder.Holder>() {
    class Holder(val text: TextView) : RecyclerView.ViewHolder(text)

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_shelf_heading, parent, false) as TextView)

    override fun onBindViewHolder(holder: Holder, item: ShelfHeading) {
        holder.text.text = item.text
    }
}
