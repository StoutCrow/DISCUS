/*
 * TvPlayer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.content.res.ColorStateList
import android.graphics.Bitmap
import android.graphics.Outline
import android.graphics.Typeface
import android.graphics.drawable.Drawable
import android.graphics.drawable.GradientDrawable
import android.os.SystemClock
import android.view.Gravity
import android.view.KeyEvent
import android.view.View
import android.view.ViewOutlineProvider
import android.view.animation.DecelerateInterpolator
import android.widget.FrameLayout
import android.widget.ImageButton
import android.widget.ImageView
import android.widget.ProgressBar
import android.widget.TextView
import androidx.core.graphics.ColorUtils
import androidx.core.view.isVisible
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.repeatOnLifecycle
import androidx.media3.common.Player
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import kotlin.math.abs
import kotlin.math.exp
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.lyrics.LyricsDelay
import org.moire.ultrasonic.lyrics.LyricsDoc
import org.moire.ultrasonic.lyrics.syllables
import org.moire.ultrasonic.service.Mark
import org.moire.ultrasonic.service.PlaybackSnapshot
import org.moire.ultrasonic.tv.visual.TvVisualBackdrop
import org.moire.ultrasonic.tv.visual.TvVisualPalette
import org.moire.ultrasonic.tv.visual.TvVisualizer
import org.moire.ultrasonic.tv.visual.Visual
import org.moire.ultrasonic.tv.visual.canVisualize
import org.moire.ultrasonic.util.ReleaseLabels
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.StageSettings
import org.moire.ultrasonic.util.toTrack
import org.moire.ultrasonic.view.SyllableTextView
import org.moire.ultrasonic.view.TasteButtons
import org.moire.ultrasonic.view.WaveformDrawable

private const val TICK_MS = 500L
private const val COMPLEX_TICK_MS = 33L
private const val LYRIC_SP = 22f
private const val WAVE_DP = 26
private const val WAVE_TRIES = 30
private const val WAVE_RETRY_MS = 8_000L
private const val STEP_MS = 10_000L
private const val BAR_STEPS = 1000
private const val COVER_PX = 720
private const val DISC_SPIN_MS = 18_000L
private const val DISC_DEG_PER_SEC = 360_000f / DISC_SPIN_MS
private const val SPIN_UP_TAU_MS = 180f
private const val SPIN_DOWN_TAU_MS = 480f
private const val MIN_SPIN_DEG_PER_SEC = 0.25f
private const val COVER_SLIDE_MS = 400L
private const val TITLE_SLIDE_MS = 380L
private const val META_SLIDE_MS = 410L
private const val COVER_LIFT_MS = 380L
private const val PAUSED_COVER_SCALE = 0.92f
private const val SLIDE_DP = 44f
private const val FRAME_RADIUS_DP = 16f
private const val GLOW_RADIUS_DP = 20f

/** The sung line sits this far down the words: a third. */
private const val LINES_ABOVE = 3

/** Now playing: the cover, the song, the buttons, and the words beside them. */
class TvPlayer(host: TvActivity) : TvScreen(host) {
    override val view = inflate(R.layout.tv_player)
    override val bare = true
    private val backdropView: FrameLayout = view.findViewById(R.id.tv_player_backdrop)
    private val scrimView: View = view.findViewById(R.id.tv_player_scrim)
    private val coverFrame: View = view.findViewById(R.id.tv_cover_frame)
    private val coverGlow: View = view.findViewById(R.id.tv_cover_glow)
    private val cover: ImageView = view.findViewById(R.id.tv_cover)
    private val title: TextView = view.findViewById(R.id.tv_title)
    private val artist: TextView = view.findViewById(R.id.tv_artist)
    private val album: TextView = view.findViewById(R.id.tv_album)
    private val editionBadge: TextView = view.findViewById(R.id.tv_edition_badge)
    private val bar: ProgressBar = view.findViewById(R.id.tv_progress)
    private val at: TextView = view.findViewById(R.id.tv_position)
    private val length: TextView = view.findViewById(R.id.tv_length)
    private val playButton: ImageButton = view.findViewById(R.id.tv_play)
    private val shuffle: ImageButton = view.findViewById(R.id.tv_shuffle)
    private val repeat: ImageButton = view.findViewById(R.id.tv_repeat)
    private val words: RecyclerView = view.findViewById(R.id.tv_lyrics)
    private val visualCycle: TextView = view.findViewById(R.id.tv_visual_cycle)

    private var doc = LyricsDoc.EMPTY
    private var line = -1
    private var lastPositionMs = 0L
    private var lastPlayOrderIndex = -1
    private var songId: String? = null
    private var lastUse = 0L
    private var shown = false
    private var waveJob: Job? = null
    private val plainBar: Drawable? = bar.progressDrawable
    private var lyricsJob: Job? = null
    private var lookJob: Job? = null
    private var backdropJob: Job? = null
    private var backdrop: TvVisualBackdrop? = null
    private var spinVelocity = 0f
    private var spinLastMs = 0L
    private var spinningActive = false
    private val spinStep = object : Runnable {
        override fun run() {
            if (!spinningActive) return
            val now = SystemClock.uptimeMillis()
            val dtMs = (now - spinLastMs).coerceIn(0L, 64L)
            spinLastMs = now
            val want = TvStyleSettings.isComplex && TvStyleSettings.deckStyle == TvDeckStyle.DISC
            if (!want) {
                stopDiscSpin()
                return
            }
            val target = if (isPlayingNow) DISC_DEG_PER_SEC else 0f
            val tau = if (isPlayingNow) SPIN_UP_TAU_MS else SPIN_DOWN_TAU_MS
            val alpha = 1f - exp(-dtMs / tau)
            spinVelocity += (target - spinVelocity) * alpha
            if (!isPlayingNow && abs(spinVelocity) < MIN_SPIN_DEG_PER_SEC) {
                spinVelocity = 0f
                spinningActive = false
                return
            }
            cover.rotation = (cover.rotation + spinVelocity * dtMs / 1000f) % 360f
            cover.postOnAnimation(this)
        }
    }
    private var currentCover: Bitmap? = null
    private var currentAccent: Int = 0
    private var isPlayingNow = false
    private var song: Track? = null
    private val heart: ImageButton = view.findViewById(R.id.tv_heart)
    private val like: ImageButton = view.findViewById(R.id.tv_like)
    private val dislike: ImageButton = view.findViewById(R.id.tv_dislike)

    private val lines = TvList<String>(R.layout.tv_lyric) { row, text, position ->
        val lyricView = row as SyllableTextView
        lyricView.text = text
        val face = TvStyleSettings.lyricFont.face
        lyricView.textSize = LYRIC_SP * TvStyleSettings.lyricSize / 100f
        lyricView.gravity =
            if (TvStyleSettings.lyricCentered) Gravity.CENTER_HORIZONTAL else Gravity.START
        // Unsynced words are all equally readable.
        val active = !doc.synced || position == line
        lyricView.isActivated = active
        if (!TvStyleSettings.useRichLyrics) {
            lyricView.stopSinging()
            lyricView.setActiveLift(false, animate = false)
            lyricView.forgetBlur()
            lyricView.alpha = 1f
            lyricView.setTypeface(
                face,
                if (doc.synced && position == line) Typeface.BOLD else Typeface.NORMAL
            )
            if (hiddenLine(position)) lyricView.alpha = 0f
            return@TvList
        }
        lyricView.setTypeface(face, Typeface.NORMAL)
        val away = if (!doc.synced || line < 0) 0 else abs(position - line)
        lyricView.alpha = when {
            !doc.synced || position == line -> 1f
            hiddenLine(position) -> 0f
            away == 1 -> 0.72f
            away == 2 -> 0.50f
            else -> 0.36f
        }
        if (doc.synced && position == line) {
            lyricView.setActiveLift(true, animate = true)
            val nextStart = doc.lines.getOrNull(position + 1)?.timeMs
            lyricView.sing(
                doc.lines[position].syllables(nextStart),
                lastPositionMs,
                currentAccent
            )
        } else {
            lyricView.stopSinging()
            lyricView.setActiveLift(false, animate = true)
        }
    }

    /** With a few lines shown, those further from the sung one are not. */
    private fun hiddenLine(position: Int): Boolean {
        val shown = TvStyleSettings.lyricLines
        return doc.synced && shown > 0 && abs(position - line.coerceAtLeast(0)) > shown / 2
    }

    override fun start() {
        currentAccent = TvVisualPalette.staticAccent(host)
        bar.progressTintList = ColorStateList.valueOf(currentAccent)
        words.layoutManager = LinearLayoutManager(host)
        words.adapter = lines
        words.itemAnimator = null
        setButtons()
        playButton.post { playButton.requestFocus() }
        scope.launch {
            host.repeatOnLifecycle(Lifecycle.State.STARTED) {
                launch { host.playback.snapshot.collectLatest(::show) }
                launch { host.taste.book.collect { showMarks() } }
                launch { host.room.with.collect(::showRoom) }
                while (isActive) {
                    tick()
                    goFullByItself()
                    val fast = TvStyleSettings.isComplex && isPlayingNow && doc.synced
                    delay(if (fast) COMPLEX_TICK_MS else TICK_MS)
                }
            }
        }
    }

    override fun onShow() {
        lastUse = SystemClock.uptimeMillis()
        shown = true
        applyStyleMode()
    }

    override fun onUse() {
        lastUse = SystemClock.uptimeMillis()
    }

    private fun goFullByItself() {
        val after = TvStyleSettings.fullAfterSeconds * MS
        if (after == 0L || !shown || !isPlayingNow) return
        if (SystemClock.uptimeMillis() - lastUse > after && view.hasWindowFocus()) {
            openStage(StageSettings.analog)
        }
    }

    override fun onHide() {
        shown = false
        backdropJob?.cancel()
        backdropJob = null
        backdrop?.stop()
        pauseDiscSpin()
    }

    private fun on(button: Int, act: suspend () -> Unit) =
        view.findViewById<View>(button).setOnClickListener { scope.launch { act() } }

    private fun setButtons() {
        val playback = host.playback
        on(R.id.tv_previous) { host.transport(Transport.PREVIOUS) }
        on(R.id.tv_play) { host.transport(Transport.TOGGLE) }
        on(R.id.tv_next) { host.transport(Transport.NEXT) }
        view.findViewById<View>(R.id.tv_leave).setOnClickListener { host.room.leave() }
        on(R.id.tv_shuffle) {
            playback.setShuffleModeEnabled(!playback.snapshot.value.shuffleModeEnabled)
        }
        on(R.id.tv_repeat) {
            val next = when (playback.snapshot.value.repeatMode) {
                Player.REPEAT_MODE_OFF -> Player.REPEAT_MODE_ALL
                Player.REPEAT_MODE_ALL -> Player.REPEAT_MODE_ONE
                else -> Player.REPEAT_MODE_OFF
            }
            playback.setRepeatMode(next)
        }
        view.findViewById<View>(R.id.tv_queue).setOnClickListener { host.push(TvQueue(host)) }
        view.findViewById<View>(R.id.tv_full).setOnClickListener { openStage(analog = false) }
        view.findViewById<View>(R.id.tv_analog).setOnClickListener { openStage(analog = true) }
        view.findViewById<View>(R.id.tv_visualizer)
            .setOnClickListener { host.push(TvVisualizer(host)) }
        visualCycle.setOnClickListener {
            TvStyleSettings.stepVisual(1)
            applyStyleMode()
        }
        heart.setOnClickListener {
            song?.let(::toggleHeart)
            showMarks()
        }
        like.setOnClickListener { song?.let { toggleMark(it, Mark.LIKE) } }
        dislike.setOnClickListener { song?.let { toggleMark(it, Mark.DISLIKE) } }
        view.findViewById<View>(R.id.tv_more).setOnClickListener {
            song?.let { songMenu(it, playing = true, lyrics = { doc }, changed = ::showMarks) }
        }
        // Left and right on the bar move through the song.
        bar.setOnKeyListener { _, key, event ->
            val step = when (key) {
                KeyEvent.KEYCODE_DPAD_LEFT -> -STEP_MS
                KeyEvent.KEYCODE_DPAD_RIGHT -> STEP_MS
                else -> return@setOnKeyListener false
            }
            if (event.action == KeyEvent.ACTION_DOWN) {
                scope.launch {
                    val now = playback.readProgress()
                    val to = (now.currentPositionMs + step).coerceAtLeast(0)
                    host.transport(Transport.SEEK, to)
                    tick()
                }
            }
            true
        }
    }

    /** While playing along, the queue and its order are the PC's. */
    private fun showRoom(pc: String?) {
        view.findViewById<TextView>(R.id.tv_room).apply {
            isVisible = pc != null
            text = pc?.let { host.getString(R.string.tv_room_with, it) }
        }
        val leave = view.findViewById<View>(R.id.tv_leave)
        val leaving = leave.hasFocus() && pc == null
        leave.isVisible = pc != null
        listOf(R.id.tv_shuffle, R.id.tv_repeat, R.id.tv_queue).forEach {
            view.findViewById<View>(it).isVisible = pc == null
        }
        // Its button has gone: the remote goes to play, not wherever Android drops it.
        if (leaving) view.findViewById<View>(R.id.tv_play).requestFocus()
    }

    private fun openStage(analog: Boolean) {
        StageSettings.analog = analog && TvStyleSettings.allowAnalogDecks
        host.push(TvStage(host))
    }

    /** A heart stands alone: with it there is no like or dislike. */
    private fun showMarks() {
        val track = song
        val hearted = track?.starred == true
        heart.isVisible = track != null && !host.activeServer.isOffline()
        heart.setImageResource(
            if (hearted) R.drawable.player_heart_full else R.drawable.player_heart
        )
        heart.contentDescription =
            text(if (hearted) R.string.sheet_no_heart else R.string.sheet_heart)
        like.isVisible = track != null && !hearted
        dislike.isVisible = like.isVisible
        if (track == null) return
        val mark = host.taste.book.value.of(track)
        like.setImageResource(
            if (mark == Mark.LIKE) R.drawable.taste_like_full else R.drawable.taste_like
        )
        like.contentDescription = text(TasteButtons.label(Mark.LIKE, mark))
        dislike.setImageResource(
            if (mark == Mark.DISLIKE) R.drawable.taste_dislike_full else R.drawable.taste_dislike
        )
        dislike.contentDescription = text(TasteButtons.label(Mark.DISLIKE, mark))
    }

    private fun show(now: PlaybackSnapshot) {
        isPlayingNow = now.isPlaying
        playButton.setImageResource(
            if (now.isPlaying) R.drawable.media_pause else R.drawable.media_start
        )
        playButton.contentDescription =
            text(if (now.isPlaying) R.string.buttons_pause else R.string.buttons_play)
        shuffle.isActivated = now.shuffleModeEnabled
        repeat.isActivated = now.repeatMode != Player.REPEAT_MODE_OFF
        repeat.setImageResource(
            when (now.repeatMode) {
                Player.REPEAT_MODE_ONE -> R.drawable.media_repeat_one
                Player.REPEAT_MODE_ALL -> R.drawable.media_repeat_all
                else -> R.drawable.media_repeat_off
            }
        )
        view.keepScreenOn = now.isPlaying
        updateDiscSpin()
        val track = now.currentMediaItem?.toTrack()
        updateCoverLift(hasSong = track != null)
        if (track?.id == songId && songId != null) return
        val previousSongId = songId
        val nextIndex = now.currentPlayOrderIndex
        val direction = if (previousSongId != null && nextIndex >= 0 && lastPlayOrderIndex >= 0 &&
            nextIndex < lastPlayOrderIndex
        ) {
            -1f
        } else {
            1f
        }
        lastPlayOrderIndex = nextIndex
        songId = track?.id
        song = track
        showMarks()
        if (previousSongId != null) {
            val slidePx = SLIDE_DP * host.resources.displayMetrics.density * direction
            slideIn(cover, slidePx, COVER_SLIDE_MS)
            slideIn(title, slidePx, TITLE_SLIDE_MS)
            slideIn(artist, slidePx, META_SLIDE_MS)
            slideIn(album, slidePx, META_SLIDE_MS)
        }
        title.text = track?.title ?: text(R.string.car_no_song)
        artist.text = SongText.artists(track?.artist)
        album.text = track?.album
        updateEditionBadge()
        if (track == null) {
            currentCover = null
            cover.setImageDrawable(null)
            refreshComplexLook()
        } else {
            host.images.executeOn { it.loadImage(cover, track, true, COVER_PX) }
            loadComplexLook(track)
        }
        showWords(track)
        showWave(track)
    }

    /**
     * Complex: the song's own waveform as the bar. It is read from the file, so a song that still
     * streams gets it once it has arrived.
     */
    private fun showWave(track: Track?) {
        waveJob?.cancel()
        setBar(plainBar)
        if (track == null || !TvStyleSettings.isComplex) return
        waveJob = scope.launch {
            repeat(WAVE_TRIES) {
                val peaks = host.waveforms.of(track)
                if (peaks != null) {
                    val density = host.resources.displayMetrics.density
                    val rest = ColorUtils.setAlphaComponent(host.getColor(R.color.tv_text), 0x55)
                    setBar(WaveformDrawable(peaks, WAVE_DP * density, rest, density).asProgress())
                    return@launch
                }
                delay(WAVE_RETRY_MS)
            }
        }
    }

    private fun setBar(look: Drawable?) {
        if (bar.progressDrawable === look) return
        val at = bar.progress
        bar.progressDrawable = look
        bar.progressTintList = ColorStateList.valueOf(currentAccent)
        // A new picture starts at zero until the progress changes.
        bar.progress = 0
        bar.progress = at
    }

    private fun loadComplexLook(track: Track) {
        lookJob?.cancel()
        if (!TvStyleSettings.isComplex) {
            currentCover = null
            refreshComplexLook()
            return
        }
        lookJob = scope.launch {
            val bitmap = runCatching {
                host.images.getImageLoader().getImage(track, large = true, COVER_PX).await()
            }.getOrNull()
            currentCover = bitmap
            refreshComplexLook()
        }
    }

    private fun applyStyleMode() {
        val complex = TvStyleSettings.isComplex
        val visualReady =
            complex && canVisualize(host) && TvStyleSettings.visual != Visual.OFF
        backdropView.isVisible = visualReady
        scrimView.isVisible = visualReady
        visualCycle.isVisible = complex && canVisualize(host)
        view.findViewById<View>(R.id.tv_visualizer).isVisible = visualCycle.isVisible
        view.findViewById<View>(R.id.tv_analog).isVisible = TvStyleSettings.allowAnalogDecks
        updateVisualCycleLabel()
        if (visualReady) {
            val active = backdrop ?: TvVisualBackdrop(host).also {
                it.attach(backdropView)
                backdrop = it
            }
            active.syncSettings()
            backdropJob?.cancel()
            backdropJob = scope.launch {
                host.repeatOnLifecycle(Lifecycle.State.STARTED) {
                    active.start(this, host.playback)
                }
            }
        } else {
            backdropJob?.cancel()
            backdropJob = null
            backdrop?.detach(backdropView)
            backdrop = null
        }
        refreshComplexLook()
        updateEditionBadge()
        showWave(song)
        song?.takeIf { complex && currentCover == null }?.let(::loadComplexLook)
        lines.notifyDataSetChanged()
    }

    private fun updateEditionBadge() {
        val labels = song?.let(ReleaseLabels::of).orEmpty() +
            listOfNotNull(text(R.string.tv_artist_intent).takeIf { TvStyleSettings.artistIntent })
        val badge = ReleaseLabels.text(labels)
        editionBadge.text = badge
        editionBadge.isVisible = badge != null
        if (badge != null) {
            val density = host.resources.displayMetrics.density
            editionBadge.background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = 6f * density
                setColor(ColorUtils.setAlphaComponent(currentAccent, 0x28))
            }
        }
    }

    private fun updateVisualCycleLabel() {
        visualCycle.text = host.getString(
            R.string.tv_style_cycle,
            text(TvStyleSettings.visual.title)
        )
    }

    private fun refreshComplexLook() {
        val complex = TvStyleSettings.useCoverColor
        currentAccent = if (complex) {
            TvVisualPalette.uiAccent(host, currentCover, TvStyleSettings.albumAccent)
        } else {
            TvVisualPalette.staticAccent(host)
        }
        bar.progressTintList = ColorStateList.valueOf(currentAccent)
        applyDeckStyle(TvStyleSettings.useCoverCorners)
        updateEditionBadge()
        if (complex) {
            backdrop?.setLook(
                TvVisualPalette.fromCover(host, currentCover, TvStyleSettings.albumAccent)
            )
        }
    }

    private fun applyDeckStyle(complex: Boolean) {
        if (!complex) {
            coverGlow.isVisible = false
            cover.clipToOutline = false
            cover.outlineProvider = ViewOutlineProvider.BACKGROUND
            stopDiscSpin()
            return
        }
        val density = host.resources.displayMetrics.density
        when (TvStyleSettings.deckStyle) {
            TvDeckStyle.FRAMED -> {
                stopDiscSpin()
                setRoundedOutline(FRAME_RADIUS_DP * density)
                coverGlow.isVisible = true
                coverGlow.background = GradientDrawable().apply {
                    shape = GradientDrawable.RECTANGLE
                    cornerRadius = (FRAME_RADIUS_DP + 4f) * density
                    setStroke(
                        (2f * density).toInt().coerceAtLeast(1),
                        ColorUtils.setAlphaComponent(currentAccent, 0x99)
                    )
                    setColor(ColorUtils.setAlphaComponent(currentAccent, 0x18))
                }
            }

            TvDeckStyle.GLOW -> {
                stopDiscSpin()
                setRoundedOutline(GLOW_RADIUS_DP * density)
                coverGlow.isVisible = true
                coverGlow.background = GradientDrawable().apply {
                    shape = GradientDrawable.RECTANGLE
                    gradientType = GradientDrawable.RADIAL_GRADIENT
                    gradientRadius = 150f * density
                    colors = intArrayOf(
                        ColorUtils.setAlphaComponent(currentAccent, 0x90),
                        ColorUtils.setAlphaComponent(currentAccent, 0x00)
                    )
                }
            }

            TvDeckStyle.DISC -> {
                val inset = (2f * density).toInt().coerceAtLeast(1)
                cover.clipToOutline = true
                cover.outlineProvider = object : ViewOutlineProvider() {
                    override fun getOutline(view: View, outline: Outline) {
                        outline.setOval(inset, inset, view.width - inset, view.height - inset)
                    }
                }
                coverGlow.isVisible = true
                coverGlow.background = GradientDrawable().apply {
                    shape = GradientDrawable.OVAL
                    gradientType = GradientDrawable.RADIAL_GRADIENT
                    gradientRadius = 150f * density
                    colors = intArrayOf(
                        ColorUtils.setAlphaComponent(currentAccent, 0x80),
                        ColorUtils.setAlphaComponent(currentAccent, 0x00)
                    )
                }
                updateDiscSpin()
            }
        }
    }

    private fun setRoundedOutline(radiusPx: Float) {
        cover.clipToOutline = true
        cover.outlineProvider = object : ViewOutlineProvider() {
            override fun getOutline(view: View, outline: Outline) {
                outline.setRoundRect(0, 0, view.width, view.height, radiusPx)
            }
        }
    }

    private fun slideIn(target: View, fromX: Float, durationMs: Long) {
        target.animate().cancel()
        if (!TvStyleSettings.moves) {
            target.translationX = 0f
            target.alpha = 0f
            target.animate().alpha(1f).setDuration(TvMotion.FADE_MS).start()
            return
        }
        target.setLayerType(View.LAYER_TYPE_HARDWARE, null)
        target.translationX = fromX
        target.alpha = 0f
        target.animate()
            .translationX(0f)
            .alpha(1f)
            .setDuration(durationMs)
            .setInterpolator(DecelerateInterpolator(2f))
            .withEndAction { target.setLayerType(View.LAYER_TYPE_NONE, null) }
            .start()
    }

    private fun updateCoverLift(hasSong: Boolean) {
        val targetScale = if (isPlayingNow && hasSong) 1f else PAUSED_COVER_SCALE
        val targetAlpha = if (hasSong) 1f else 0.72f
        if (!TvStyleSettings.moves) {
            coverFrame.animate().cancel()
            coverFrame.scaleX = 1f
            coverFrame.scaleY = 1f
            coverFrame.alpha = targetAlpha
            return
        }
        if (coverFrame.scaleX == targetScale && coverFrame.alpha == targetAlpha) return
        coverFrame.animate().cancel()
        coverFrame.setLayerType(View.LAYER_TYPE_HARDWARE, null)
        coverFrame.animate()
            .scaleX(targetScale)
            .scaleY(targetScale)
            .alpha(targetAlpha)
            .setDuration(COVER_LIFT_MS)
            .setInterpolator(DecelerateInterpolator(2f))
            .withEndAction { coverFrame.setLayerType(View.LAYER_TYPE_NONE, null) }
            .start()
    }

    private fun updateDiscSpin() {
        val wantSpin = TvStyleSettings.moves && TvStyleSettings.deckStyle == TvDeckStyle.DISC
        if (!wantSpin) {
            stopDiscSpin()
            return
        }
        if ((isPlayingNow || spinVelocity > MIN_SPIN_DEG_PER_SEC) && !spinningActive) {
            spinningActive = true
            spinLastMs = SystemClock.uptimeMillis()
            cover.postOnAnimation(spinStep)
        }
    }

    private fun pauseDiscSpin() {
        spinningActive = false
        cover.removeCallbacks(spinStep)
    }

    private fun stopDiscSpin() {
        pauseDiscSpin()
        spinVelocity = 0f
        cover.rotation = 0f
    }

    private fun showWords(track: Track?) {
        lyricsJob?.cancel()
        setWords(LyricsDoc.EMPTY)
        if (track == null) return
        lyricsJob = scope.launch {
            val own = host.lyrics.load(track)
            setWords(own)
            // Better words from online, when the settings allow looking for them.
            if (host.lyrics.shouldSearch(track, own)) {
                host.lyrics.search(track, own)?.let(::setWords)
            }
        }
    }

    private fun setWords(new: LyricsDoc) {
        doc = new
        line = -1
        words.isVisible = !new.isEmpty
        lines.show(new.lines.map { it.text })
        words.scrollToPosition(0)
    }

    private suspend fun tick() {
        val now = host.playback.readProgress()
        lastPositionMs = LyricsDelay.heard(now.currentPositionMs)
        val duration = now.durationMs.coerceAtLeast(0)
        bar.progress =
            if (duration == 0L) 0 else (now.currentPositionMs * BAR_STEPS / duration).toInt()
        at.text = clock(now.currentPositionMs)
        length.text = clock(duration)
        val heard = LyricsDelay.heard(now.currentPositionMs)
        val sung = doc.lineIndexAt(heard)
        if (sung == line) {
            if (TvStyleSettings.isComplex && doc.synced && sung >= 0) {
                val holder = words.findViewHolderForAdapterPosition(sung)
                val lyricView = holder?.itemView as? SyllableTextView
                val nextStart = doc.lines.getOrNull(sung + 1)?.timeMs
                lyricView?.sing(
                    doc.lines[sung].syllables(nextStart),
                    heard,
                    currentAccent
                )
            }
            return
        }
        val before = line
        line = sung
        lines.notifyItemChanged(before)
        lines.notifyItemChanged(sung)
        if (TvStyleSettings.lyricLines > 0) {
            lines.notifyDataSetChanged()
        } else if (TvStyleSettings.isComplex) {
            if (before - 1 >= 0) lines.notifyItemChanged(before - 1)
            if (sung + 1 < doc.lines.size) lines.notifyItemChanged(sung + 1)
        }
        if (sung >= 0) {
            (words.layoutManager as LinearLayoutManager)
                .scrollToPositionWithOffset(sung, words.height / LINES_ABOVE)
        }
    }
}
