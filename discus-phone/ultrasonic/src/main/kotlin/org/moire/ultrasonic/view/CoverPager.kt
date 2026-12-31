/*
 * CoverPager.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.view

import android.animation.Animator
import android.animation.AnimatorListenerAdapter
import android.animation.ValueAnimator
import android.annotation.SuppressLint
import android.util.LruCache
import android.view.LayoutInflater
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.view.animation.PathInterpolator
import android.widget.ImageView
import androidx.core.graphics.ColorUtils
import androidx.recyclerview.widget.RecyclerView
import androidx.viewpager2.widget.ViewPager2
import coil3.dispose
import kotlinx.coroutines.Job
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track

/**
 * The covers of the queue side by side on the player. The finger moves them freely, several at
 * a time if it likes; the player is told only where they come to rest. In between, [Listener]
 * hears the colours for the background, mixed from the two covers on screen.
 */
class CoverPager(private val pager: ViewPager2, private val listener: Listener) {
    interface Listener {
        fun loadCover(view: ImageView, track: Track)

        /** Read the cover's colours and hand them to [setColours]. */
        fun loadColours(track: Track)

        /** Whether the covers rest: no finger or glide moves them. */
        fun onSettled(settled: Boolean)

        /** The background for what is on screen; [settled] as in [onSettled]. */
        fun onColours(colours: IntArray, settled: Boolean)

        /** The cover that is or will be in front, as a place in the queue. */
        fun onFront(position: Int)

        /** The user chose another song by swiping. */
        fun onChosen(playOrderIndex: Int)
        fun onTap()
        fun onTouch(event: MotionEvent): Boolean
    }

    private val colours = LruCache<String, IntArray>(COLOURS_KEPT)
    private var tracks: List<Track> = emptyList()
    private val choice = SwipeChoice()
    private var pageAnimator: ValueAnimator? = null

    private val callback = object : ViewPager2.OnPageChangeCallback() {
        override fun onPageScrolled(position: Int, offset: Float, offsetPixels: Int) =
            showColours(position, offset)

        override fun onPageSelected(position: Int) {
            if (choice.swiping) listener.onFront(position)
            loadWaiting { it == position }
        }

        override fun onPageScrollStateChanged(state: Int) {
            when (state) {
                ViewPager2.SCROLL_STATE_DRAGGING -> {
                    cancelPageGlide()
                    setPagesHardwareLayer(true)
                    choice.begin(pager.currentItem)
                }

                ViewPager2.SCROLL_STATE_IDLE -> {
                    setPagesHardwareLayer(false)
                    val chosen = choice.end(pager.currentItem)
                    if (chosen != null) {
                        listener.onChosen(chosen)
                        pager.postDelayed(giveUp, ANSWER_MS)
                    } else {
                        follow()
                    }
                    showColours(pager.currentItem, 0f)
                    if (pager.scrollState == ViewPager2.SCROLL_STATE_IDLE) loadWaiting { true }
                }
            }
        }
    }

    /** Covers beside the moving ones: decoding them meanwhile would make the glide stutter. */
    private val waiting = HashMap<Page, Int>()

    private fun loadWaiting(which: (Int) -> Boolean) {
        val now = waiting.filterValues(which)
        waiting -= now.keys
        now.forEach { (page, position) ->
            tracks.getOrNull(position)?.let { listener.loadCover(page.cover, it) }
        }
    }

    // The player did not go where the user swiped (an error, a changed queue): show its song.
    private val giveUp = Runnable {
        choice.forget()
        follow()
    }

    init {
        pager.adapter = Adapter()
        pager.offscreenPageLimit = 1
        pager.clipChildren = false
        pager.clipToPadding = false
        (pager.getChildAt(0) as? RecyclerView)?.apply {
            clipChildren = false
            clipToPadding = false
        }
        pager.registerOnPageChangeCallback(callback)
    }

    /** Records instead of square covers. */
    var discs = false
        @SuppressLint("NotifyDataSetChanged") // every cover changes its shape
        set(value) {
            if (field == value) return
            field = value
            pager.adapter?.notifyDataSetChanged()
        }

    /** A line in the accent colour around square covers. */
    var framed = false

    /** Sharp 0dp corners instead of rounded corners (used in Simple mode). */
    var sharpCorners = false
        @SuppressLint("NotifyDataSetChanged") // every cover changes its corners
        set(value) {
            if (field == value) return
            field = value
            pager.adapter?.notifyDataSetChanged()
        }

    /** The cover at rest in front, once it is laid out. */
    fun front(): View? {
        val list = pager.getChildAt(0) as? RecyclerView
        return (list?.findViewHolderForAdapterPosition(pager.currentItem) as? Page)?.cover
    }

    fun setSwipes(on: Boolean) {
        pager.isUserInputEnabled = on
    }

    /** The queue in play order and the player's place in it. */
    @SuppressLint("NotifyDataSetChanged") // the queue changes as a whole
    fun show(queue: List<Track>, current: Int) {
        val changed = queue !== tracks && queue.map { it.id } != tracks.map { it.id }
        if (changed) {
            val before = placeIn(queue)
            val after = queue.size - tracks.size - before
            val old = tracks.size
            tracks = queue
            choice.forget()
            if (before < 0) {
                pager.adapter?.notifyDataSetChanged()
            } else {
                // Only more songs around these: the cover on screen stays as it is.
                pager.adapter?.notifyItemRangeInserted(old, after)
                pager.adapter?.notifyItemRangeInserted(0, before)
            }
        }
        choice.playing = current
        follow(jump = changed)
    }

    /** Where the songs shown now sit, unbroken, in the longer [queue]; -1 if they don't. */
    private fun placeIn(queue: List<Track>): Int {
        val first = tracks.firstOrNull() ?: return -1
        val start = queue.indexOfFirst { it.id == first.id }
        if (start < 0 || start + tracks.size > queue.size) return -1
        return if (tracks.indices.all { queue[start + it].id == tracks[it].id }) start else -1
    }

    /** The cover is there, so its colours can be read without a second download. */
    fun coverLoaded(track: Track) {
        if (colours[track.id] == null) listener.loadColours(track)
    }

    /** The colours [Listener.loadColours] was asked for. */
    fun setColours(track: Track, found: IntArray) {
        colours.put(track.id, found)
        val front = tracks.getOrNull(pager.currentItem)
        if (front?.id == track.id && pager.scrollState == ViewPager2.SCROLL_STATE_IDLE) {
            showColours(pager.currentItem, 0f)
        }
    }

    fun release() {
        cancelPageGlide()
        setPagesHardwareLayer(false)
        pager.removeCallbacks(giveUp)
        pager.unregisterOnPageChangeCallback(callback)
        pager.adapter = null
    }

    private fun setPagesHardwareLayer(enabled: Boolean) {
        if (discs) return
        val list = pager.getChildAt(0) as? RecyclerView ?: return
        val layer = if (enabled) View.LAYER_TYPE_HARDWARE else View.LAYER_TYPE_NONE
        for (i in 0 until list.childCount) {
            val cover = (list.getChildViewHolder(list.getChildAt(i)) as? Page)?.cover
            cover?.setLayerType(layer, null)
        }
    }

    private fun cancelPageGlide() {
        pageAnimator?.cancel()
        pageAnimator = null
        if (pager.isFakeDragging) pager.endFakeDrag()
    }

    /** Goes to the player's song, unless a finger or an unanswered swipe has the covers. */
    private fun follow(jump: Boolean = false) {
        val target = choice.target() ?: return
        pager.removeCallbacks(giveUp)
        if (target !in tracks.indices) return
        val current = pager.currentItem
        val steps = kotlin.math.abs(target - current)
        if (steps != 0) {
            if (!jump && steps == 1 && pager.width > 0 && ValueAnimator.areAnimatorsEnabled()) {
                glideTo(current, target)
            } else {
                cancelPageGlide()
                pager.setCurrentItem(target, false)
            }
        }
        listener.onFront(target)
    }

    private fun glideTo(from: Int, target: Int) {
        cancelPageGlide()
        val distance = pager.width * (target - from).toFloat()
        if (distance == 0f || !pager.beginFakeDrag()) {
            pager.setCurrentItem(target, true)
            return
        }
        setPagesHardwareLayer(true)
        var previous = 0f
        pageAnimator = ValueAnimator.ofFloat(0f, -distance).apply {
            duration = SWAP_MS
            interpolator = PathInterpolator(0.22f, 1f, 0.36f, 1f)
            addUpdateListener { anim ->
                val value = anim.animatedValue as Float
                val delta = value - previous
                previous = value
                if (pager.isFakeDragging) pager.fakeDragBy(delta)
            }
            addListener(object : AnimatorListenerAdapter() {
                override fun onAnimationEnd(animation: Animator) {
                    if (pager.isFakeDragging) pager.endFakeDrag()
                    setPagesHardwareLayer(false)
                    pageAnimator = null
                }

                override fun onAnimationCancel(animation: Animator) {
                    if (pager.isFakeDragging) pager.endFakeDrag()
                    setPagesHardwareLayer(false)
                    pageAnimator = null
                }
            })
            start()
        }
    }

    private fun showColours(position: Int, offset: Float) {
        // Also for covers whose colours are not known, or never will be.
        listener.onSettled(offset == 0f)
        val here = tracks.getOrNull(position)?.let { colours[it.id] }
        val next = tracks.getOrNull(position + 1)?.let { colours[it.id] }
        val mixed = when {
            offset == 0f || next == null -> here
            here == null -> next
            else -> IntArray(here.size) { ColorUtils.blendARGB(here[it], next[it], offset) }
        } ?: return
        listener.onColours(mixed, offset == 0f)
    }

    private inner class Adapter : RecyclerView.Adapter<Page>() {
        @SuppressLint("ClickableViewAccessibility") // taps still arrive as clicks
        override fun onCreateViewHolder(parent: ViewGroup, viewType: Int): Page {
            val view = LayoutInflater.from(parent.context)
                .inflate(R.layout.player_cover, parent, false)
            view.setOnClickListener { listener.onTap() }
            view.setOnTouchListener { cover, event ->
                val taken = listener.onTouch(event)
                // From then on the finger does not move the covers sideways.
                if (taken) cover.parent.requestDisallowInterceptTouchEvent(true)
                taken
            }
            return Page(view)
        }

        override fun getItemCount() = tracks.size

        override fun onBindViewHolder(holder: Page, position: Int) {
            val track = tracks[position]
            holder.cover.disc = discs
            holder.cover.framed = framed
            holder.cover.cornerDp = if (sharpCorners) 0f else RoundedCoverView.DEFAULT_CORNER_DP
            holder.cover.rotation = 0f
            val moving = pager.scrollState != ViewPager2.SCROLL_STATE_IDLE
            if (moving && position != pager.currentItem) {
                // A load for the song this page had before must not end up here.
                (holder.cover.getTag(R.id.cover_load_job) as? Job)?.cancel()
                holder.cover.dispose()
                holder.cover.setImageDrawable(null)
                waiting[holder] = position
            } else {
                waiting.remove(holder)
                listener.loadCover(holder.cover, track)
            }
        }

        override fun onViewRecycled(holder: Page) {
            waiting.remove(holder)
        }
    }

    private class Page(view: View) : RecyclerView.ViewHolder(view) {
        val cover: RoundedCoverView = view.findViewById(R.id.player_page_cover)
    }

    private companion object {
        const val COLOURS_KEPT = 50
        const val ANSWER_MS = 2_000L
        const val SWAP_MS = 380L
    }
}

/**
 * Whether the covers follow the player or the player follows the covers. Kept free of views so
 * it can be tested.
 */
class SwipeChoice {
    /** The player's song, as a place in the queue. */
    var playing = -1
        set(value) {
            field = value
            if (value == asked) asked = null
        }

    var swiping = false
        private set
    private var from = -1
    private var asked: Int? = null

    fun begin(page: Int) {
        // A new touch before the last glide ended belongs to the same swipe.
        if (!swiping) from = page
        swiping = true
    }

    /** The song to play now that the covers rest on [page], or null when nothing was chosen. */
    fun end(page: Int): Int? {
        val chosen = swiping && page != from && page != playing
        swiping = false
        if (chosen) asked = page
        return page.takeIf { chosen }
    }

    fun forget() {
        swiping = false
        asked = null
    }

    /** Where the covers should be, or null while the user decides or the player catches up. */
    fun target(): Int? = playing.takeIf { !swiping && asked == null && it >= 0 }
}
