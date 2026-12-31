/*
 * ShelfBinders.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.graphics.drawable.GradientDrawable
import android.text.TextUtils
import android.view.HapticFeedbackConstants
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.core.view.updateLayoutParams
import androidx.recyclerview.widget.RecyclerView
import coil3.dispose
import coil3.load
import com.drakeet.multitype.ItemViewBinder
import java.lang.ref.WeakReference
import kotlinx.coroutines.Job
import org.moire.ultrasonic.R
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.imageloader.SteamPicture
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.view.ShelfPicture

/** Puts the right picture in a case. */
class ShelfPictures(private val covers: ImageLoaderProvider) {
    fun load(view: ShelfPicture, thing: ShelfThing, sizeDp: Int) {
        // One of the two loaders may still be busy with what stood there before.
        if (thing is DiscItem) view.dispose()
        when (thing) {
            is DiscItem -> if (thing.photo != null) {
                (view.getTag(R.id.cover_load_job) as? Job)?.cancel()
                view.load(thing.photo)
            } else if (thing.album == null) {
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

            is TitleRow.Audio -> view.load(null)
        }
    }

    companion object {
        const val FRONT_DP = 168
    }
}

class ShelfTaps(val onClick: (ShelfThing) -> Unit, val onHold: (ShelfThing) -> Unit) {
    private val anchors = HashMap<String, WeakReference<View>>()

    /** Returns the last bound or tapped shelf view for [thing], if still attached. */
    fun anchorFor(thing: ShelfThing): View? = anchors[thing.id]?.get()?.takeIf { it.isAttachedToWindow }

    fun attach(view: View, thing: ShelfThing, picture: ShelfPicture? = null) {
        val target = picture ?: view
        anchors[thing.id] = WeakReference(target)
        view.setOnClickListener {
            anchors[thing.id] = WeakReference(target)
            picture?.let {
                it.performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK)
                it.pulsePullOut()
            }
            onClick(thing)
        }
        view.setOnLongClickListener {
            anchors[thing.id] = WeakReference(target)
            picture?.pulsePullOut()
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
        val density = resources.displayMetrics.density
        val thing = item.thing
        holder.name.isSingleLine = false
        holder.name.maxLines = 2
        holder.name.ellipsize = TextUtils.TruncateAt.END
        holder.name.text = thing.name
        holder.below.text = thing.below(resources)
        holder.below.alpha = 0.85f
        val isPulledToday = thing is DiscItem && thing.isPulledToday
        val baseNote = thing.note(resources)
        holder.note.text = if (isPulledToday) {
            SongText.line(resources.getString(R.string.shelf_pulled_today), baseNote)
        } else {
            baseNote
        }
        holder.note.isVisible = holder.note.text.isNotEmpty()
        val isOwned = (thing is DiscItem && thing.isOwned) || thing is TitleRow.Owned
        val isWanted = thing is DiscItem && thing.isWanted
        bindNoteBadge(holder.note, isOwned || isPulledToday, isWanted, density)
        val badge = when (thing) {
            is TitleRow.Owned -> thing.title.formatName
            is TitleRow.Steam -> resources.getString(R.string.title_steam)
            is TitleRow.Audio -> TitleKind.BOOK.formats["audiobook"]
            else -> null
        }
        val isBurnedCdr = thing is DiscItem && thing.isBurnedCdr
        holder.picture.show(
            thing.case,
            thing.name,
            badge,
            isOwned = isOwned,
            isWanted = isWanted,
            isBurnedCdr = isBurnedCdr
        )
        holder.picture.setPulledToday(isPulledToday)
        pictures.load(holder.picture, thing, ShelfPictures.FRONT_DP)
        taps.attach(holder.itemView, thing, holder.picture)
    }

    private fun bindNoteBadge(
        note: TextView,
        isOwned: Boolean,
        isWanted: Boolean,
        density: Float
    ) {
        if (!note.isVisible || (!isOwned && !isWanted)) {
            note.background = null
            note.setPadding(0, 0, 0, 0)
            note.updateLayoutParams<ViewGroup.MarginLayoutParams> { topMargin = 0 }
            return
        }
        val fill = if (isOwned) OWNED_BADGE_FILL else WANTED_BADGE_FILL
        val stroke = if (isOwned) OWNED_BADGE_STROKE else WANTED_BADGE_STROKE
        note.background = GradientDrawable().apply {
            cornerRadius = 6f * density
            setColor(fill)
            setStroke((1f * density).toInt().coerceAtLeast(1), stroke)
        }
        val hPad = (7f * density).toInt()
        val vPad = (2f * density).toInt()
        note.setPadding(hPad, vPad, hPad, vPad)
        note.updateLayoutParams<ViewGroup.MarginLayoutParams> {
            topMargin = (4f * density).toInt()
        }
    }

    private companion object {
        const val OWNED_BADGE_FILL = 0x24D98A3C
        const val OWNED_BADGE_STROKE = 0x77D98A3C
        const val WANTED_BADGE_FILL = 0x14888888
        const val WANTED_BADGE_STROKE = 0x44888888
    }
}

class ShelfSpineBinder(private val spines: SpineMaker, private val taps: ShelfTaps) :
    ItemViewBinder<ShelfSpine, ShelfSpineBinder.Holder>() {
    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val picture: ShelfPicture = view.findViewById(R.id.shelf_picture)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup) =
        Holder(inflater.inflate(R.layout.list_item_shelf_spine, parent, false))

    override fun onBindViewHolder(holder: Holder, item: ShelfSpine) {
        val resources = holder.itemView.resources
        val thing = item.thing
        holder.itemView.contentDescription =
            SongText.line(thing.name, thing.below(resources), thing.note(resources))
        if (thing is DiscItem) {
            val text = SongText.line(thing.name, SongText.artists(thing.disc.artist))
            spines.show(holder.picture, thing, text)
            holder.picture.setPulledToday(thing.isPulledToday)
        } else {
            holder.picture.showEdge(thing.case, null)
            holder.picture.setPulledToday(false)
        }
        taps.attach(holder.itemView, thing, holder.picture)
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
