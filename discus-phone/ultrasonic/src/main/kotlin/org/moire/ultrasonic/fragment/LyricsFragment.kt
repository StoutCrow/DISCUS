/*
 * LyricsFragment.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.graphics.LinearGradient
import android.graphics.Shader
import android.graphics.Typeface
import android.os.Bundle
import android.os.SystemClock
import android.text.Spannable
import android.text.Spanned
import android.text.TextPaint
import android.text.style.CharacterStyle
import android.text.style.ForegroundColorSpan
import android.util.TypedValue
import android.view.Choreographer
import android.view.Gravity
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.view.animation.DecelerateInterpolator
import android.widget.TextView
import androidx.core.graphics.ColorUtils
import androidx.core.os.bundleOf
import androidx.core.view.children
import androidx.core.view.doOnNextLayout
import androidx.core.view.isVisible
import androidx.fragment.app.Fragment
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import androidx.swiperefreshlayout.widget.SwipeRefreshLayout
import com.google.android.material.R as MaterialR
import com.google.android.material.color.MaterialColors
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import java.io.IOException
import kotlin.coroutines.resume
import kotlin.math.abs
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.distinctUntilChangedBy
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import org.koin.android.ext.android.inject
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.fragment.FragmentTitle.setTitle
import org.moire.ultrasonic.lyrics.LyricsDelay
import org.moire.ultrasonic.lyrics.LyricsDoc
import org.moire.ultrasonic.lyrics.LyricsLoader
import org.moire.ultrasonic.lyrics.LyricsStyle
import org.moire.ultrasonic.lyrics.OnlineLyricsSettings
import org.moire.ultrasonic.lyrics.Syllable
import org.moire.ultrasonic.lyrics.lingersAt
import org.moire.ultrasonic.lyrics.sungFraction
import org.moire.ultrasonic.lyrics.syllables
import org.moire.ultrasonic.lyrics.withIntro
import org.moire.ultrasonic.model.PlayerViewModel
import org.moire.ultrasonic.util.PowerProfiles
import org.moire.ultrasonic.util.RefreshableFragment
import org.moire.ultrasonic.util.RichMotion
import org.moire.ultrasonic.util.ThemeSettings
import org.moire.ultrasonic.util.UiMode
import org.moire.ultrasonic.util.UiModes
import org.moire.ultrasonic.util.UiUtil.applyTheme
import org.moire.ultrasonic.util.UiUtil.toast
import org.moire.ultrasonic.util.toTrack
import org.moire.ultrasonic.view.SyllableTextView
import timber.log.Timber

private const val PAUSED_TICK_MS = 1000L
private const val USER_SCROLL_HOLD_MS = 3000L
private const val TEXT_SP = 22f
private const val LINE_PADDING_DP = 10
private const val MIN_ROW_DP = 48
private const val CENTRE_DIVISOR = 12
private const val LINE_SCROLL_MS = 350
private const val REANCHOR_MS = 250L
private const val MIN_SWEEP_SATURATION = 0.25f

// Heavy animations: how far the lines at the edges fade, and how much the current one grows.
private const val FADE = 0.35f
private const val CURRENT_SCALE = 1.08f
private const val GROW_MS = 300L

// Complex mode, after Monochrome: large lines from the left, the current one near the top.
private const val LARGE_TEXT_SP = 28f
private const val ANCHOR = 0.5f
private const val LARGE_ANCHOR = 0.3f
private const val UNSUNG_ALPHA = 0x66
private const val OPAQUE_ALPHA = 0xFF
private const val MOST_BLUR = 4
private const val FADE_STEP = 0.14f

private const val HSL_PARTS = 3

private fun hsl(colour: Int) = FloatArray(HSL_PARTS).also { ColorUtils.colorToHSL(colour, it) }

/** What the lyrics follow. */
interface LyricsClock {
    val track: Flow<Track?>
    val plays: Boolean
    val speed: Float

    /** How much later than [positionMs] the song is heard. */
    val lateMs: Int get() = 0
    suspend fun positionMs(): Long
    fun seekTo(positionMs: Long)
}

/** An activity whose lyrics follow something else than the app's own player. */
interface LyricsHost {
    val lyricsClock: LyricsClock
}

private class PlayerClock(private val player: PlayerViewModel) : LyricsClock {
    override val track = player.uiState.map { it.currentMediaItem }
        .distinctUntilChangedBy { it?.mediaId }.map { it?.toTrack() }
    override val plays get() = player.uiState.value.isPlaying
    override val speed get() = player.uiState.value.speed
    override val lateMs get() = LyricsDelay.nowMs
    override suspend fun positionMs() = player.readProgress().currentPositionMs
    override fun seekTo(positionMs: Long) = player.seekTo(positionMs)
}

/**
 * Shows the lyrics of the song that is playing. Synced lyrics keep the current line
 * highlighted and centred, and a tap on a line seeks to it; unsynced lyrics are plain text.
 * With [RichMotion] on, the current line grows and is sung syllable by syllable, and the
 * others fade with their distance from the middle.
 */
class LyricsFragment :
    Fragment(),
    RefreshableFragment {
    private val loader: LyricsLoader by inject()
    private val playerViewModel: PlayerViewModel by viewModel()
    private val clock by lazy {
        (activity as? LyricsHost)?.lyricsClock ?: PlayerClock(playerViewModel)
    }
    private var song: Track? = null
    private var artistView: TextView? = null
    private var titleView: TextView? = null
    private var messageView: TextView? = null
    private var findButton: View? = null
    private var betterButton: View? = null
    private var listView: RecyclerView? = null
    private val adapter =
        LyricsAdapter(UiModes.current == UiMode.COMPLEX) { index -> onLineClicked(index) }
    override var swipeRefresh: SwipeRefreshLayout? = null

    private var doc: LyricsDoc = LyricsDoc.EMPTY
    private var currentIndex = -1

    // The current line's syllables, cut once per line and not on every frame.
    private var syllables: List<Syllable> = emptyList()

    // The line before, while its last note is still held.
    private var lingering = -1
    private var lingeringSyllables: List<Syllable> = emptyList()
    private var loadJob: Job? = null
    private var lastUserScroll = 0L

    // A line that was tapped is not left again before a late speaker gets to it.
    private var chosenMs = 0L
    private var chosenUntil = 0L

    /** Over the lock screen: black behind it, and nothing to search or set. */
    private val overLock get() = arguments?.getBoolean(OVER_LOCK) == true

    /** Complex mode's look; the lyrics are built again after the mode was changed. */
    private val large = UiModes.current == UiMode.COMPLEX
    private var blurs = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (!overLock) applyTheme(requireContext())
    }

    /** Inside the player, in the player's own dark look. */
    override fun onGetLayoutInflater(savedInstanceState: Bundle?): LayoutInflater {
        val inflater = super.onGetLayoutInflater(savedInstanceState)
        val player = (parentFragment as? PlayerFragment)?.view ?: return inflater
        return inflater.cloneInContext(player.context)
    }

    override fun onCreateView(
        inflater: LayoutInflater,
        container: ViewGroup?,
        savedInstanceState: Bundle?
    ): View? = inflater.inflate(R.layout.lyrics, container, false)

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        setTitle(this, R.string.download_menu_lyrics)
        swipeRefresh = view.findViewById(R.id.lyrics_refresh)
        swipeRefresh?.isEnabled = false
        artistView = view.findViewById(R.id.lyrics_artist)
        titleView = view.findViewById(R.id.lyrics_title)
        // Inside the player the song's title and artist are already on screen.
        if (parentFragment is PlayerFragment || activity is LyricsHost) {
            artistView?.visibility = View.GONE
            titleView?.visibility = View.GONE
        }
        messageView = view.findViewById(R.id.lyrics_text)
        findButton = view.findViewById(R.id.lyrics_find)
        betterButton = view.findViewById(R.id.lyrics_better)
        listView = view.findViewById<RecyclerView>(R.id.lyrics_list).also {
            it.layoutManager = LinearLayoutManager(requireContext())
            it.adapter = adapter
            it.itemAnimator = null
            it.addOnScrollListener(object : RecyclerView.OnScrollListener() {
                override fun onScrollStateChanged(recyclerView: RecyclerView, newState: Int) {
                    if (newState == RecyclerView.SCROLL_STATE_DRAGGING) {
                        lastUserScroll = SystemClock.elapsedRealtime()
                        // Someone who looks for a line wants to read them all.
                        if (large) recyclerView.children.forEach { sharpen(it) }
                    }
                }

                // Also called after a layout that changed which rows are on screen.
                override fun onScrolled(recyclerView: RecyclerView, dx: Int, dy: Int) {
                    if (adapter.rich) fadeByDistance(recyclerView)
                }
            })
        }
        val scope = viewLifecycleOwner.lifecycleScope
        val practice = view.takeIf { parentFragment is PlayerFragment }
            ?.let { PracticeBar(it.findViewById(R.id.practice_bar), playerViewModel, scope, ::doc) }
        scope.launch {
            viewLifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                launch { practice?.follow() }
                launch { followTrack() }
                launch { followPosition() }
                launch { RichMotion.enabled.collect(::setRich) }
                launch {
                    RichMotion.light.collect {
                        blurs = it
                        focus()
                    }
                }
            }
        }
    }

    override fun onDestroyView() {
        loadJob?.cancel()
        listView?.adapter = null
        listView = null
        super.onDestroyView()
    }

    companion object {
        private const val OVER_LOCK = "over_lock"

        fun overLock() = LyricsFragment().apply { arguments = bundleOf(OVER_LOCK to true) }
    }

    private suspend fun followTrack() {
        clock.track
            .collect { track ->
                song = track
                loadJob?.cancel()
                currentIndex = -1
                doc = LyricsDoc.EMPTY
                artistView?.text = track?.artist.orEmpty()
                titleView?.text = track?.title.orEmpty()
                if (track == null) {
                    show(LyricsDoc.EMPTY)
                    return@collect
                }
                showMessage(getString(R.string.lyrics_loading))
                loadJob = viewLifecycleOwner.lifecycleScope.launch {
                    val found = loader.load(track)
                    show(found)
                    findButton?.setOnClickListener { askToSearch(track, found) }
                    betterButton?.setOnClickListener { askToSearch(track, found) }
                    betterButton?.isVisible = !overLock && loader.shouldOffer(track, found)
                    if (loader.shouldSearch(track, found)) search(track, found, quiet = true)
                }
            }
    }

    private fun show(newDoc: LyricsDoc) {
        doc = if (large) newDoc.withIntro() else newDoc
        currentIndex = -1
        lingering = -1
        betterButton?.isVisible = false
        if (newDoc.isEmpty) {
            showMessage(getString(R.string.lyrics_empty))
            findButton?.isVisible = !overLock &&
                song != null &&
                OnlineLyricsSettings.mode != OnlineLyricsSettings.OFF
        } else {
            messageView?.visibility = View.GONE
            findButton?.isVisible = false
            adapter.submit(doc.lines.map { it.text }, doc.synced)
            listView?.doOnNextLayout {
                if (adapter.rich) fadeByDistance(it as RecyclerView)
                focus()
            }
        }
    }

    /** Asks before the song's name leaves the phone, until the user allows it for every song. */
    private fun askToSearch(track: Track, shown: LyricsDoc) {
        fun searchNow() {
            loadJob?.cancel()
            loadJob = viewLifecycleOwner.lifecycleScope.launch {
                search(track, shown, quiet = false)
            }
        }
        if (OnlineLyricsSettings.mode == OnlineLyricsSettings.ON) return searchNow()
        MaterialAlertDialogBuilder(requireContext())
            .setTitle(R.string.lyrics_online_ask_title)
            .setMessage(R.string.lyrics_online_ask_text)
            .setPositiveButton(R.string.lyrics_online_always) { _, _ ->
                OnlineLyricsSettings.mode = OnlineLyricsSettings.ON
                searchNow()
            }
            .setNegativeButton(R.string.lyrics_online_once) { _, _ -> searchNow() }
            .setNeutralButton(R.string.common_cancel, null)
            .show()
    }

    /** [quiet]: the user did not ask, so only a find changes the screen. */
    private suspend fun search(track: Track, shown: LyricsDoc, quiet: Boolean) {
        // Lyrics that are there stay while better ones are looked for.
        val empty = shown.isEmpty && !quiet
        if (empty) showMessage(getString(R.string.lyrics_loading))
        betterButton?.isVisible = false
        val found = try {
            loader.search(track, shown)
        } catch (e: IOException) {
            Timber.i(e, "Could not search for lyrics online")
            if (empty) {
                showMessage(getString(R.string.lyrics_online_failed))
                findButton?.isVisible = true
            } else if (!quiet) {
                toast(R.string.lyrics_online_failed)
                betterButton?.isVisible = true
            }
            return
        }
        when {
            found != null -> show(found)
            empty -> showMessage(getString(R.string.lyrics_online_none))
            !quiet -> toast(R.string.lyrics_online_no_better)
        }
    }

    private fun showMessage(text: String) {
        findButton?.isVisible = false
        adapter.submit(emptyList(), false)
        messageView?.text = text
        messageView?.visibility = View.VISIBLE
    }

    private fun setRich(on: Boolean) {
        if (adapter.rich == on) return
        adapter.rich = on
        val list = listView ?: return
        if (on) {
            fadeByDistance(list)
        } else {
            list.children.forEach {
                it.animate().cancel()
                it.scaleX = 1f
                it.scaleY = 1f
                it.alpha = 1f
                (it as SyllableTextView).stopSinging()
            }
        }
    }

    /** Large lines fade and blur with each line between them and the current one. */
    private fun focus() {
        val list = listView ?: return
        if (!large || !doc.synced) return
        if (SystemClock.elapsedRealtime() - lastUserScroll < USER_SCROLL_HOLD_MS) return
        list.children.forEach {
            val row = list.getChildAdapterPosition(it)
            val away = if (row == lingering) {
                0
            } else {
                abs(row - currentIndex.coerceAtLeast(0)).coerceAtMost(MOST_BLUR)
            }
            it.alpha = 1f - FADE_STEP * away
            (it as SyllableTextView).blur(if (blurs) away else 0)
        }
    }

    private fun sharpen(row: View) {
        row.alpha = 1f
        (row as SyllableTextView).blur(0)
    }

    private fun fadeByDistance(list: RecyclerView) {
        if (large) return focus()
        val middle = list.height / 2f
        if (middle <= 0f) return
        list.children.forEach {
            val distance = abs((it.top + it.bottom) / 2f - middle) / middle
            it.alpha = 1f - FADE * distance.coerceIn(0f, 1f)
        }
    }

    private suspend fun followPosition() {
        var anchorPos = 0L
        var anchorAt = 0L
        var frames = false
        while (true) {
            val playing = clock.plays
            // Battery saver keeps the sweep but moves it in steps instead of on every frame.
            val smooth = large && frames && playing && doc.synced && ThemeSettings.lyricsWordSweep
            if (doc.synced) {
                // Frames in between are extrapolated from the last read, so the sweep is
                // smooth without asking the player for its position 60 times a second.
                val now = SystemClock.elapsedRealtime()
                if (!smooth || now - anchorAt >= REANCHOR_MS) {
                    anchorPos = clock.positionMs()
                    anchorAt = SystemClock.elapsedRealtime()
                    frames = PowerProfiles.resolution().profile.budget.animations
                }
                val played = if (smooth) {
                    val speed = clock.speed
                    anchorPos + ((SystemClock.elapsedRealtime() - anchorAt) * speed).toLong()
                } else {
                    anchorPos
                }
                val heard = played - clock.lateMs
                val waits = SystemClock.elapsedRealtime() < chosenUntil
                val position = if (waits) maxOf(heard, chosenMs) else heard
                val index = doc.lineIndexAt(position)
                moveTo(index, position)
                // Also for the rows that came in since; it changes only what is different.
                focus()
                paintSweep(index, position)
            }
            if (smooth) {
                awaitFrame()
                // Half the frames still look smooth and spare a slow phone half the work.
                if (RichMotion.weakPhone) awaitFrame()
            } else {
                delay(if (playing) PowerProfiles.ui().lyricsTickMs else PAUSED_TICK_MS)
            }
        }
    }

    /** Suspends until the next display frame; the callback is removed if cancelled. */
    private suspend fun awaitFrame() = suspendCancellableCoroutine { cont ->
        val callback = Choreographer.FrameCallback { cont.resume(Unit) }
        Choreographer.getInstance().postFrameCallback(callback)
        cont.invokeOnCancellation { Choreographer.getInstance().removeFrameCallback(callback) }
    }

    /** Lights the sung part of the current line in the accent (the cover's, in the player). */
    private fun paintSweep(index: Int, positionMs: Long) {
        val list = listView ?: return
        val line = doc.lines.getOrNull(index) ?: return
        val sweeping = large && ThemeSettings.lyricsWordSweep
        val chars = if (sweeping) {
            sungFraction(line, doc.lines.getOrNull(index + 1)?.timeMs, positionMs)
        } else {
            0f
        }
        val accent = sungColour(list)
        val holder = rowOf(index)
        if (adapter.rich && sweeping) {
            holder?.text?.sing(syllables, positionMs, accent)
        } else {
            adapter.setSweep(chars, accent, holder)
        }
        if (lingering < 0) return
        if (index == lingering + 1 && doc.lines[lingering].lingersAt(positionMs)) {
            rowOf(lingering)?.text?.sing(lingeringSyllables, positionMs, accent)
        } else {
            adapter.release(lingering)
            lingering = -1
        }
    }

    private fun rowOf(index: Int) =
        listView?.findViewHolderForAdapterPosition(index) as? LyricsAdapter.Holder

    private fun sungColour(list: View): Int =
        // A near-grey cover (black and white art) would sweep in a dull grey that reads as
        // dimmer than the unsung text, so those fall back to the chosen accent.
        if (large) {
            MaterialColors.getColor(list, MaterialR.attr.colorOnSurface)
        } else {
            (parentFragment as? PlayerFragment)?.coverAccent
                ?.takeIf { hsl(it)[1] >= MIN_SWEEP_SATURATION }
                ?: MaterialColors.getColor(list, androidx.appcompat.R.attr.colorPrimary)
        }

    private fun moveTo(index: Int, positionMs: Long) {
        if (index == currentIndex) return
        val before = currentIndex
        if (lingering >= 0) adapter.release(lingering)
        lingering = -1
        val last = doc.lines.getOrNull(before)?.takeIf { index == before + 1 }
        val sings = adapter.rich && ThemeSettings.lyricsWordSweep
        if (sings && last?.lingersAt(positionMs) == true) {
            lingering = before
            lingeringSyllables = syllables
        }
        currentIndex = index
        syllables = doc.lines.getOrNull(index)
            ?.syllables(doc.lines.getOrNull(index + 1)?.timeMs).orEmpty()
        adapter.setCurrent(index, keep = lingering)
        val list = listView ?: return
        if (index < 0) return
        if (SystemClock.elapsedRealtime() - lastUserScroll < USER_SCROLL_HOLD_MS) return
        val manager = list.layoutManager as LinearLayoutManager
        val target = manager.findViewByPosition(index)
        if (target != null) {
            // The next line is on screen: glide it to the middle with an eased scroll. A short
            // scroll is cheap even on slow phones, so both modes use it.
            val anchor = if (large) LARGE_ANCHOR else ANCHOR
            val dy = (target.top + target.height / 2) - (list.height * anchor).toInt()
            list.smoothScrollBy(0, dy, DecelerateInterpolator(), LINE_SCROLL_MS)
        } else {
            // Far away (a seek, or the first sync): jump there.
            manager.scrollToPositionWithOffset(
                index,
                ((if (large) LARGE_ANCHOR else ANCHOR) * list.height).toInt() -
                    list.height / CENTRE_DIVISOR
            )
        }
    }

    private fun onLineClicked(index: Int) {
        if (!doc.synced) return
        val line = doc.lines.getOrNull(index) ?: return
        clock.seekTo(line.timeMs)
        chosenMs = line.timeMs
        val late = clock.lateMs
        chosenUntil = if (late > 0) SystemClock.elapsedRealtime() + late + REANCHOR_MS else 0
        lastUserScroll = 0
        moveTo(index, line.timeMs)
    }

    private class LyricsAdapter(private val large: Boolean, private val onClick: (Int) -> Unit) :
        RecyclerView.Adapter<LyricsAdapter.Holder>() {
        /** The current line grows into place instead of only turning bold. */
        var rich = false
        private var lines: List<String> = emptyList()
        private var synced = false
        private var current = -1
        private var sung = 0f
        private var accent = 0
        private var painted = false
        private var doneSpan: ForegroundColorSpan? = null
        private val frontSpan = SweepSpan()

        class Holder(val text: SyllableTextView) : RecyclerView.ViewHolder(text) {
            var line = RecyclerView.NO_POSITION
        }

        /** Paints the sweep's moving edge: a hard-stop gradient across one visual line. */
        private class SweepSpan : CharacterStyle() {
            var shader: Shader? = null
            override fun updateDrawState(tp: TextPaint) {
                tp.shader = shader
                // A gradient is dimmed by the text's own colour, which can be see-through.
                tp.alpha = OPAQUE_ALPHA
            }
        }

        /**
         * Colours the first [chars] characters of the current line (a fraction puts the edge
         * inside a letter). Wrapped lines sweep one after the other: finished lines are plain
         * accent spans, the line being sung gets the gradient. Only spans change, so no rebind
         * and no new layout.
         */
        fun setSweep(chars: Float, accent: Int, holder: Holder?) {
            if (chars == sung && accent == this.accent && painted) return
            sung = chars
            this.accent = accent
            // A row that is not laid out yet is painted on a later tick, even while paused.
            painted = holder != null && holder.text.layout != null &&
                !holder.text.isLayoutRequested
            holder?.let { applySweep(it.text) }
        }

        @Suppress("ReturnCount") // early exits keep the per-frame path flat
        private fun applySweep(view: TextView) {
            val text = view.text as? Spannable ?: return
            val layout = view.layout
            val length = text.length
            if (sung <= 0f || length == 0) {
                clearSpans(text)
                return
            }
            if (layout == null || view.isLayoutRequested) return
            if (sung >= length) {
                text.removeSpan(frontSpan)
                place(text, accentSpan(), 0, length)
                return
            }
            val offset = sung.toInt()
            val line = layout.getLineForOffset(offset)
            val lineStart = layout.getLineStart(line)
            val lineEnd = layout.getLineEnd(line).coerceAtMost(length)
            val left = layout.getLineLeft(line)
            val right = layout.getLineRight(line)
            if (right <= left) return
            val from = layout.getPrimaryHorizontal(offset)
            val to = layout.getPrimaryHorizontal((offset + 1).coerceAtMost(lineEnd))
            val edge = ((from + (to - from) * (sung - offset) - left) / (right - left))
                .coerceIn(0f, 1f)
            frontSpan.shader = LinearGradient(
                left,
                0f,
                right,
                0f,
                intArrayOf(accent, accent, view.currentTextColor, view.currentTextColor),
                floatArrayOf(0f, edge, edge, 1f),
                Shader.TileMode.CLAMP
            )
            if (lineStart > 0) {
                place(text, accentSpan(), 0, lineStart)
            } else {
                doneSpan?.let(text::removeSpan)
            }
            place(text, frontSpan, lineStart, lineEnd)
            view.invalidate()
        }

        private fun accentSpan(): ForegroundColorSpan {
            val span = doneSpan
            if (span != null && span.foregroundColor == accent) return span
            return ForegroundColorSpan(accent).also { doneSpan = it }
        }

        private fun place(text: Spannable, span: Any, start: Int, end: Int) {
            if (text.getSpanStart(span) == start && text.getSpanEnd(span) == end) return
            text.setSpan(span, start, end, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE)
        }

        private fun clearSpans(text: Spannable) {
            doneSpan?.let(text::removeSpan)
            text.removeSpan(frontSpan)
        }

        @Suppress("NotifyDataSetChanged") // a whole new document replaces the old one
        fun submit(newLines: List<String>, isSynced: Boolean) {
            lines = newLines
            synced = isSynced
            current = -1
            sung = 0f
            notifyDataSetChanged()
        }

        /** The line [keep] is still being sung: it stays as it is until [release]. */
        fun setCurrent(index: Int, keep: Int) {
            val old = current
            current = index
            sung = 0f
            painted = false
            if (old >= 0 && old != keep) notifyItemChanged(old)
            if (index >= 0) notifyItemChanged(index)
        }

        fun release(index: Int) = notifyItemChanged(index)

        override fun onCreateViewHolder(parent: ViewGroup, viewType: Int): Holder {
            val context = parent.context
            val density = context.resources.displayMetrics.density
            val pad = (LINE_PADDING_DP * density).toInt()
            val view = SyllableTextView(context).apply {
                layoutParams = RecyclerView.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT,
                    ViewGroup.LayoutParams.WRAP_CONTENT
                )
                gravity = LyricsStyle.side(
                    if (large) Gravity.START or Gravity.CENTER_VERTICAL else Gravity.CENTER
                )
                setPadding(pad * 2, pad, pad * 2, pad)
                minHeight = (MIN_ROW_DP * density).toInt()
            }
            return Holder(view).also { holder ->
                view.setOnClickListener {
                    val pos = holder.bindingAdapterPosition
                    if (pos != RecyclerView.NO_POSITION) onClick(pos)
                }
            }
        }

        override fun getItemCount() = lines.size

        override fun onBindViewHolder(holder: Holder, position: Int) {
            val view = holder.text
            view.stopSinging()
            view.forgetBlur()
            // Spannable, so the sweep can move its colour span in place.
            view.setText(lines[position], TextView.BufferType.SPANNABLE)
            val usual = if (large) LARGE_TEXT_SP else TEXT_SP
            view.setTextSize(TypedValue.COMPLEX_UNIT_SP, usual * LyricsStyle.size)
            val isCurrent = synced && position == current
            view.setTypeface(
                LyricsStyle.font,
                if (isCurrent ||
                    large
                ) {
                    Typeface.BOLD
                } else {
                    Typeface.NORMAL
                }
            )
            // Colour only tells the current line apart; everything else stays muted.
            if (isCurrent || !synced) {
                val lit = MaterialColors.getColor(view, MaterialR.attr.colorOnSurface)
                // Large lines are sung in white, so what is not sung yet is dim.
                val dim = large && isCurrent && ThemeSettings.lyricsWordSweep
                view.setTextColor(
                    if (dim) ColorUtils.setAlphaComponent(lit, UNSUNG_ALPHA) else lit
                )
            } else {
                view.setTextColor(view.context.getColorStateList(R.color.lyrics_quiet))
            }
            view.isClickable = synced
            val hidden = synced && LyricsStyle.hides(abs(position - current.coerceAtLeast(0)))
            view.visibility = if (hidden) View.INVISIBLE else View.VISIBLE
            if (isCurrent) applySweep(view)
            grow(holder, position, if (rich && isCurrent) CURRENT_SCALE else 1f)
        }

        /** Animated only when the row still shows the same line, not when it is recycled. */
        private fun grow(holder: Holder, position: Int, scale: Float) {
            val sameLine = holder.line == position
            if (large) holder.text.pivotX = 0f
            holder.line = position
            val view = holder.text
            view.animate().cancel()
            if (rich && sameLine) {
                view.animate().scaleX(scale).scaleY(scale).setDuration(GROW_MS)
                    .setInterpolator(DecelerateInterpolator()).start()
            } else {
                view.scaleX = scale
                view.scaleY = scale
                view.alpha = 1f
            }
        }
    }
}
