/*
 * NowPlayingFragment.kt
 * Copyright (C) 2009-2022 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.content.res.ColorStateList
import android.os.Bundle
import android.os.SystemClock
import android.view.LayoutInflater
import android.view.MotionEvent
import android.view.View
import android.view.ViewConfiguration
import android.view.ViewGroup
import android.widget.ImageView
import android.widget.TextView
import androidx.core.graphics.ColorUtils
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.navigation.Navigation
import androidx.navigation.fragment.findNavController
import com.google.android.material.R as MaterialR
import com.google.android.material.button.MaterialButton
import com.google.android.material.card.MaterialCardView
import com.google.android.material.color.MaterialColors
import com.google.android.material.progressindicator.LinearProgressIndicator
import java.lang.Exception
import kotlin.math.abs
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.koin.androidx.scope.ScopeFragment
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.model.NowPlayingUiState
import org.moire.ultrasonic.model.NowPlayingViewModel
import org.moire.ultrasonic.service.PlaybackProgress
import org.moire.ultrasonic.service.UltrasonicBus
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.CoverColor
import org.moire.ultrasonic.util.FileUtil
import org.moire.ultrasonic.util.GestureSettings
import org.moire.ultrasonic.util.RetryBackoff
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.ThemeSettings
import org.moire.ultrasonic.util.UiModes
import org.moire.ultrasonic.util.UiUtil.applyTheme
import org.moire.ultrasonic.util.Util.getNotificationImageSize
import org.moire.ultrasonic.util.toTrack
import timber.log.Timber

/**
 * Contains the mini-now playing information box displayed at the bottom of the screen
 */
class NowPlayingFragment : ScopeFragment() {

    private var downX = 0f
    private var downY = 0f

    private var playButton: MaterialButton? = null
    private var progress: LinearProgressIndicator? = null
    private var nowPlayingAlbumArtImage: ImageView? = null
    private var nowPlayingTrack: TextView? = null
    private var nowPlayingArtist: TextView? = null
    private var shownCoverTrackId: String? = null
    private var coverFailures = 0
    private var lastCoverFailureAt = 0L
    private var coverLoading = false
    private val coverRetry = RetryBackoff()
    private var tintJob: Job? = null
    private var defaultPlayTint: ColorStateList? = null

    private val viewModel: NowPlayingViewModel by viewModel()
    private val imageLoaderProvider: ImageLoaderProvider by inject()

    override fun onCreate(savedInstanceState: Bundle?) {
        applyTheme(this.context)
        super.onCreate(savedInstanceState)
    }

    override fun onCreateView(
        inflater: LayoutInflater,
        container: ViewGroup?,
        savedInstanceState: Bundle?
    ): View? = inflater.inflate(R.layout.now_playing, container, false)

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        shownCoverTrackId = null
        coverFailures = 0
        coverLoading = false
        playButton = view.findViewById(R.id.now_playing_control_play)
        nowPlayingAlbumArtImage = view.findViewById(R.id.now_playing_image)
        nowPlayingTrack = view.findViewById(R.id.now_playing_title)
        nowPlayingArtist = view.findViewById(R.id.now_playing_artist)
        progress = view.findViewById(R.id.now_playing_progress)
        viewLifecycleOwner.lifecycleScope.launch {
            viewLifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                viewModel.uiState.collect(::render)
            }
        }
        // The progress line moves once a second while playing and the pill is on screen;
        // only its value changes, so no text is laid out again.
        viewLifecycleOwner.lifecycleScope.launch {
            viewLifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                viewModel.uiState.map { it.isPlaying to it.currentMediaItem?.mediaId }
                    .distinctUntilChanged()
                    .collectLatest { (playing, _) ->
                        do {
                            if (view.isShown) showProgress(viewModel.readProgress())
                            if (playing) delay(PROGRESS_TICK_MS)
                        } while (playing)
                    }
            }
        }
        view.setOnTouchListener(::handleOnTouch)
        view.setOnClickListener {
            Navigation.findNavController(requireActivity(), R.id.nav_host_fragment)
                .navigate(R.id.playerFragment)
        }
        playButton!!.setOnClickListener { viewModel.togglePlayPause() }
    }

    private fun render(state: NowPlayingUiState) {
        try {
            // One toggle: its icon and its spoken name always say what a tap will do.
            if (state.isPlaying) {
                playButton!!.setIconResource(R.drawable.media_pause)
                playButton!!.contentDescription = getString(R.string.buttons_pause)
            } else {
                playButton!!.setIconResource(R.drawable.media_start)
                playButton!!.contentDescription = getString(R.string.buttons_play)
            }

            val file = state.currentMediaItem?.toTrack()
            if (file != null) {
                val title = file.title
                val artist = file.artist
                val size = getNotificationImageSize(requireContext())

                // render() runs on every state change (play, pause, seek): reload the cover
                // only when the track changed, not each time.
                // A failed load is tried again on a later change, after a growing pause, a few
                // times at most.
                val trackChanged = file.id != shownCoverTrackId
                if (trackChanged) coverFailures = 0
                val retry = !trackChanged && coverFailures > 0 && !coverLoading &&
                    coverRetry.mayRetry(
                        coverFailures,
                        SystemClock.elapsedRealtime() - lastCoverFailureAt
                    )
                if (trackChanged) tintFromCover(file)
                if (trackChanged || retry) {
                    shownCoverTrackId = file.id
                    coverLoading = true
                    imageLoaderProvider.executeOn {
                        it.loadImage(
                            nowPlayingAlbumArtImage,
                            file,
                            false,
                            size,
                            onResult = ::onCoverResult
                        )
                    }
                }

                nowPlayingTrack!!.text = title
                nowPlayingArtist!!.text = artist

                nowPlayingAlbumArtImage!!.setOnClickListener {
                    val id3 = Settings.id3TagsEnabled
                    val action = NavigationGraphDirections.toTrackCollection(
                        isAlbum = true,
                        id = if (id3) file.albumId else file.parent,
                        name = file.album
                    )
                    findNavController().navigate(action)
                }
            }
        } catch (all: Exception) {
            Timber.w(all, "Failed to get notification cover art")
        }
    }

    private fun showProgress(state: PlaybackProgress) {
        val value = if (state.durationMs > 0) {
            (state.currentPositionMs * PROGRESS_MAX / state.durationMs).toInt()
        } else {
            0
        }
        progress?.setProgressCompat(value.coerceIn(0, PROGRESS_MAX.toInt()), false)
    }

    /**
     * With cover colours on (Complex mode, or Follow the cover), the pill takes a light wash
     * of the cover and its progress line and play button take the cover's accent, as the
     * player does. Otherwise the theme colours stay.
     */
    private fun tintFromCover(track: Track) {
        tintJob?.cancel()
        val card = view as? MaterialCardView ?: return
        if (!(UiModes.profile.coverColors || ThemeSettings.accentFollowsCover)) {
            applyTint(card, null)
            return
        }
        tintJob = viewLifecycleOwner.lifecycleScope.launch {
            val cover = runCatching {
                val key = withContext(Dispatchers.IO) { FileUtil.getAlbumArtKey(track, false) }
                val image = imageLoaderProvider.getImageLoader()
                    .getImage(track.coverArt, key, false, 0).await()
                CoverColor.dominant(image)
            }.onFailure {
                if (it is CancellationException) throw it
                Timber.w(it, "Could not read the cover colour")
            }.getOrNull()
            applyTint(card, cover)
        }
    }

    private fun applyTint(card: MaterialCardView, cover: Int?) {
        val surface = MaterialColors.getColor(card, MaterialR.attr.colorSurfaceContainerHigh)
        if (cover == null) {
            card.setCardBackgroundColor(surface)
            progress?.setIndicatorColor(
                MaterialColors.getColor(card, androidx.appcompat.R.attr.colorPrimary)
            )
            playButton?.iconTint = defaultPlayTint ?: playButton?.iconTint
            return
        }
        if (defaultPlayTint == null) defaultPlayTint = playButton?.iconTint
        val accent = CoverColor.accent(
            surface,
            MaterialColors.getColor(card, MaterialR.attr.colorOnSurface),
            cover
        )
        card.setCardBackgroundColor(ColorUtils.blendARGB(surface, cover, PILL_WASH))
        progress?.setIndicatorColor(accent)
        playButton?.iconTint = ColorStateList.valueOf(accent)
    }

    private fun onCoverResult(success: Boolean) {
        coverLoading = false
        if (success) {
            coverFailures = 0
        } else {
            coverFailures++
            lastCoverFailureAt = SystemClock.elapsedRealtime()
        }
    }

    /** Tap opens the player, a swipe up dismisses, a sideways drag changes song. */
    private fun handleOnTouch(view: View, event: MotionEvent): Boolean {
        // Raw coordinates: the pill moves under the finger.
        val deltaX = event.rawX - downX
        val deltaY = event.rawY - downY
        val sideways = GestureSettings.miniPlayerSkips && abs(deltaX) > abs(deltaY)
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                view.animate().cancel()
                downX = event.rawX
                downY = event.rawY
            }

            MotionEvent.ACTION_MOVE ->
                view.translationX = if (sideways) deltaX * DRAG_FOLLOW else 0f

            MotionEvent.ACTION_UP -> {
                springBack(view)
                val slop = ViewConfiguration.get(view.context).scaledTouchSlop
                val far = SKIP_DISTANCE_DP * view.resources.displayMetrics.density
                when {
                    sideways && abs(deltaX) > far ->
                        if (deltaX > 0) viewModel.seekToPrevious() else viewModel.seekToNext()

                    deltaY > far -> UltrasonicBus.publishDismissNowPlayingCommand()

                    abs(deltaX) <= slop && abs(deltaY) <= slop -> view.performClick()
                }
            }

            MotionEvent.ACTION_CANCEL -> springBack(view)
        }
        return true
    }

    private fun springBack(view: View) {
        view.animate().translationX(0f).setDuration(SPRING_MS)
    }
    companion object {
        private const val SKIP_DISTANCE_DP = 48
        private const val DRAG_FOLLOW = 0.5f
        private const val SPRING_MS = 150L
        private const val PROGRESS_TICK_MS = 1_000L
        private const val PROGRESS_MAX = 1_000L

        // How much of the cover colour washes over the pill's background.
        private const val PILL_WASH = 0.14f
    }
}
