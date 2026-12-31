/*
 * PlayerFragment.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.annotation.SuppressLint
import android.content.res.ColorStateList
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Color.argb
import android.graphics.Point
import android.graphics.Rect
import android.graphics.drawable.Drawable
import android.os.Build
import android.os.Bundle
import android.text.TextUtils
import android.util.TypedValue
import android.view.GestureDetector
import android.view.LayoutInflater
import android.view.Menu
import android.view.MenuInflater
import android.view.MenuItem
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.view.animation.AnimationUtils
import android.view.animation.DecelerateInterpolator
import android.widget.EditText
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.PopupMenu
import android.widget.SeekBar
import android.widget.SeekBar.OnSeekBarChangeListener
import android.widget.TextView
import android.widget.Toast
import android.widget.ViewFlipper
import androidx.appcompat.content.res.AppCompatResources
import androidx.appcompat.view.ContextThemeWrapper
import androidx.constraintlayout.widget.ConstraintLayout
import androidx.core.content.ContextCompat
import androidx.core.content.res.ResourcesCompat
import androidx.core.net.toUri
import androidx.core.os.bundleOf
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.doOnPreDraw
import androidx.core.view.isVisible
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.media3.common.C
import androidx.media3.common.HeartRating
import androidx.media3.common.Player
import androidx.media3.common.StarRating
import androidx.navigation.Navigation
import androidx.navigation.fragment.findNavController
import androidx.recyclerview.widget.ItemTouchHelper
import androidx.recyclerview.widget.ItemTouchHelper.ACTION_STATE_DRAG
import androidx.recyclerview.widget.ItemTouchHelper.ACTION_STATE_IDLE
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import androidx.viewpager2.widget.ViewPager2
import com.google.android.material.R as RM
import com.google.android.material.button.MaterialButton
import com.google.android.material.color.MaterialColors
import com.google.android.material.progressindicator.CircularProgressIndicator
import com.google.android.material.snackbar.Snackbar
import java.text.DateFormat
import java.text.SimpleDateFormat
import java.util.Collections
import java.util.Date
import java.util.Locale
import kotlin.coroutines.cancellation.CancellationException
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.koin.androidx.scope.ScopeFragment
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.R
import org.moire.ultrasonic.activity.MainActivity
import org.moire.ultrasonic.activity.RemoteActivity
import org.moire.ultrasonic.adapters.BaseAdapter
import org.moire.ultrasonic.adapters.PopupMenuFactory
import org.moire.ultrasonic.adapters.TrackViewBinder
import org.moire.ultrasonic.adapters.aboveBottomBar
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.data.RatingUpdate
import org.moire.ultrasonic.databinding.CurrentPlayingBinding
import org.moire.ultrasonic.diary.Diary
import org.moire.ultrasonic.diary.DiaryEvent
import org.moire.ultrasonic.diary.DiaryTracks
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.link.DeviceLink
import org.moire.ultrasonic.link.PairedDevices
import org.moire.ultrasonic.link.QueueSender
import org.moire.ultrasonic.lyrics.LyricsLoader
import org.moire.ultrasonic.metadata.SongInfoDialog
import org.moire.ultrasonic.model.PlayerViewModel
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.MusicVideos
import org.moire.ultrasonic.service.PlaybackBackend
import org.moire.ultrasonic.service.PlaybackProgress
import org.moire.ultrasonic.service.PlaybackQueueEntry
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.Practice
import org.moire.ultrasonic.service.SleepTimer
import org.moire.ultrasonic.service.Taste
import org.moire.ultrasonic.service.UltrasonicBus
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.subsonic.NetworkAndStorageChecker
import org.moire.ultrasonic.subsonic.ShareHandler
import org.moire.ultrasonic.subsonic.VideoPlayer
import org.moire.ultrasonic.util.CommunicationError
import org.moire.ultrasonic.util.ConfirmationDialog
import org.moire.ultrasonic.util.ContextMenuUtil
import org.moire.ultrasonic.util.CoroutinePatterns
import org.moire.ultrasonic.util.CoverColor
import org.moire.ultrasonic.util.FormatUtil
import org.moire.ultrasonic.util.GestureSettings
import org.moire.ultrasonic.util.PowerProfiles
import org.moire.ultrasonic.util.ReleaseLabels
import org.moire.ultrasonic.util.RichMotion
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.StageSettings
import org.moire.ultrasonic.util.ThemeSettings
import org.moire.ultrasonic.util.UiMode
import org.moire.ultrasonic.util.UiModes
import org.moire.ultrasonic.util.UiUtil
import org.moire.ultrasonic.util.UiUtil.toast
import org.moire.ultrasonic.util.Util
import org.moire.ultrasonic.util.Waveforms
import org.moire.ultrasonic.util.toTrack
import org.moire.ultrasonic.view.AutoRepeatButton
import org.moire.ultrasonic.view.ComplexPlayer
import org.moire.ultrasonic.view.CoverPager
import org.moire.ultrasonic.view.DiscSpin
import org.moire.ultrasonic.view.PlayerMotion
import org.moire.ultrasonic.view.PlayerPull
import org.moire.ultrasonic.view.RoundedCoverView
import org.moire.ultrasonic.view.TasteButtons
import org.moire.ultrasonic.view.analog.AnalogLook
import org.moire.ultrasonic.view.analog.PlayerStage
import org.moire.ultrasonic.view.analog.StageFeed
import org.moire.ultrasonic.view.analog.StageKey
import org.moire.ultrasonic.view.analog.StageView
import org.moire.ultrasonic.visual.canVisualize
import org.moire.ultrasonic.visual.lookOf
import timber.log.Timber

/**
 * Contains the Music Player screen of Ultrasonic with playback controls and the playlist
 *
 */
@Suppress("LargeClass", "TooManyFunctions", "MagicNumber")
class PlayerFragment :
    ScopeFragment(),
    GestureDetector.OnGestureListener,
    CoroutineScope by CoroutinePatterns.loggingScope(Dispatchers.Main) {

    // Settings
    private var swipeDistance = 0
    private var swipeVelocity = 0
    private var jukeboxAvailable = false

    // Detectors & Callbacks
    private lateinit var gestureScanner: GestureDetector
    private lateinit var dragTouchHelper: ItemTouchHelper

    // Data & Services
    private val activeServerProvider: ActiveServerProvider by inject()
    private val musicServiceFactory: MusicServiceFactory by inject()
    private val networkAndStorageChecker: NetworkAndStorageChecker by inject()
    private val playerViewModel: PlayerViewModel by viewModel()
    private val pairedDevices: PairedDevices by inject()
    private val shareHandler: ShareHandler by inject()
    private val imageLoaderProvider: ImageLoaderProvider by inject()
    private val playback: PlaybackRepository by inject()
    private val downloadManager: DownloadManager by inject()
    private val contextMenuUtil: ContextMenuUtil by inject()
    private val popupMenuFactory: PopupMenuFactory by inject()
    private val communicationError: CommunicationError by inject()
    private val videoPlayer: VideoPlayer by inject()
    private val diary: Diary by inject()
    private val musicVideos = MusicVideos()
    private var hasLinkedVideo: Boolean = false

    /** The song on the screen; while a swipe settles it is ahead of the player. */
    private var currentSong: Track? = null
    private var playingId: String? = null
    private var shownQueue: List<PlaybackQueueEntry>? = null
    private var queueTracks: List<Track> = emptyList()
    private var versions: SongVersions? = null
    private val phoneCopies: PhoneCopies by inject()
    private var coverPager: CoverPager? = null
    private lateinit var viewManager: LinearLayoutManager
    private var progressJob: Job? = null
    private var ioScope = CoroutinePatterns.loggingScope(Dispatchers.IO)
    private var pendingPlaylists: List<Playlist> = emptyList()
    private var pendingTrackForPlaylist: Track? = null

    // Views and UI Elements
    private lateinit var playlistNameView: EditText
    private lateinit var fiveStar1ImageView: ImageView
    private lateinit var fiveStar2ImageView: ImageView
    private lateinit var fiveStar3ImageView: ImageView
    private lateinit var fiveStar4ImageView: ImageView
    private lateinit var fiveStar5ImageView: ImageView
    private lateinit var heartRatingImageView: ImageView
    private lateinit var playlistFlipper: ViewFlipper
    private lateinit var emptyTextView: TextView
    private lateinit var emptyView: ConstraintLayout
    private lateinit var songTitleTextView: TextView
    private lateinit var artistTextView: TextView
    private lateinit var albumTextView: TextView
    private var setlistNoteView: TextView? = null
    private lateinit var bitrateFormatTextView: TextView
    private lateinit var coversView: ViewPager2
    private lateinit var playlistView: RecyclerView
    private lateinit var positionTextView: TextView
    private lateinit var queuePlaceView: TextView
    private lateinit var smallCover: ImageView
    private lateinit var lyricsButton: View
    private lateinit var queueButton: View
    private lateinit var durationTextView: TextView
    private lateinit var pauseButton: View
    private lateinit var playButton: View
    private lateinit var previousButton: MaterialButton
    private lateinit var nextButton: MaterialButton
    private lateinit var shuffleButton: View
    private lateinit var repeatButton: ImageView
    private lateinit var progressBar: SeekBar
    private lateinit var progressIndicator: CircularProgressIndicator

    private val hollowStar = R.drawable.player_star
    private val fullStar = R.drawable.player_star_full
    private val hollowHeart = R.drawable.player_heart
    private val fullHeart = R.drawable.player_heart_full
    private lateinit var hollowStarDrawable: Drawable
    private lateinit var fullStarDrawable: Drawable
    private lateinit var hollowHeartDrawable: Drawable
    private lateinit var fullHeartDrawable: Drawable

    private var motion: PlayerMotion? = null
    private var complex: ComplexPlayer? = null
    private var lastPlayOrderIndex = -1
    private var fragmentResumed = false
    private var waveJob: Job? = null
    private var lookJob: Job? = null
    private var scrubbing = false
    private var scrubbedTo = 0
    private var pull: PlayerPull? = null
    private val waveforms: Waveforms by inject()
    private val deviceLink: DeviceLink by inject()
    private val queueSender: QueueSender by inject()
    private val taste: Taste by inject()
    private var tasteButtons: TasteButtons? = null
    private var coverSend: CoverSend? = null
    private val lyricsLoader: LyricsLoader by inject()
    private var stage: PlayerStage? = null
    private var stageView: StageView? = null
    private var _binding: CurrentPlayingBinding? = null

    // This property is only valid between onCreateView and
    // onDestroyView.
    private val binding get() = _binding!!

    private val viewAdapter: BaseAdapter<Identifiable> by lazy {
        BaseAdapter(allowDuplicateEntries = true)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        UiUtil.applyTheme(this.context)
        super.onCreate(savedInstanceState)
    }

    /** Complex mode's player is always dark; Simple mode follows the active light/dark theme. */
    override fun onGetLayoutInflater(savedInstanceState: Bundle?): LayoutInflater {
        if (UiModes.current != UiMode.COMPLEX) {
            return super.onGetLayoutInflater(savedInstanceState)
        }
        val dark = ContextThemeWrapper(requireContext(), R.style.UltrasonicTheme_Dark)
        ThemeSettings.accentOverlay(ThemeSettings.accent)?.let { dark.theme.applyStyle(it, true) }
        return super.onGetLayoutInflater(savedInstanceState).cloneInContext(dark)
    }

    override fun onCreateView(
        inflater: LayoutInflater,
        container: ViewGroup?,
        savedInstanceState: Bundle?
    ): View {
        _binding = CurrentPlayingBinding.inflate(layoutInflater, container, false)
        return binding.root
    }

    // TODO: Switch them all over to use the view binding
    private fun findViews(view: View) {
        playlistFlipper = view.findViewById(R.id.current_playing_playlist_flipper)
        emptyTextView = view.findViewById(R.id.empty_list_text)
        emptyView = view.findViewById(R.id.emptyListView)
        progressIndicator = view.findViewById(R.id.progress_indicator)
        songTitleTextView = view.findViewById(R.id.current_playing_song)
        artistTextView = view.findViewById(R.id.current_playing_artist)
        albumTextView = view.findViewById(R.id.current_playing_album)
        initSetlistNoteView()
        bitrateFormatTextView = view.findViewById(R.id.current_playing_bitrate_format)
        coversView = view.findViewById(R.id.current_playing_covers)
        positionTextView = view.findViewById(R.id.current_playing_position)
        queuePlaceView = view.findViewById(R.id.queue_place)
        smallCover = view.findViewById(R.id.player_small_cover)
        lyricsButton = view.findViewById(R.id.button_lyrics)
        queueButton = view.findViewById(R.id.button_queue)
        durationTextView = view.findViewById(R.id.current_playing_duration)
        progressBar = view.findViewById(R.id.current_playing_progress_bar)
        playlistView = view.findViewById(R.id.playlist_view)

        pauseButton = view.findViewById(R.id.button_pause)
        playButton = view.findViewById(R.id.button_start)
        nextButton = view.findViewById(R.id.button_next)
        previousButton = view.findViewById(R.id.button_previous)
        repeatButton = view.findViewById(R.id.button_repeat)
        fiveStar1ImageView = view.findViewById(R.id.song_five_star_1)
        fiveStar2ImageView = view.findViewById(R.id.song_five_star_2)
        fiveStar3ImageView = view.findViewById(R.id.song_five_star_3)
        fiveStar4ImageView = view.findViewById(R.id.song_five_star_4)
        fiveStar5ImageView = view.findViewById(R.id.song_five_star_5)
        heartRatingImageView = view.findViewById(R.id.song_rating_heart)
    }

    override fun onSaveInstanceState(outState: Bundle) {
        if (this::playlistFlipper.isInitialized) {
            outState.putInt("playlistFlipper.displayedChild", playlistFlipper.displayedChild)
        }
        pendingTrackForPlaylist?.let { outState.putSerializable("pendingTrack", it) }
        if (pendingPlaylists.isNotEmpty()) {
            outState.putSerializable("pendingPlaylists", ArrayList(pendingPlaylists))
        }
        super.onSaveInstanceState(outState)
    }

    @Suppress("LongMethod", "CyclomaticComplexMethod")
    @SuppressLint("ClickableViewAccessibility")
    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        val originalBottomPadding = view.paddingBottom
        ViewCompat.setOnApplyWindowInsetsListener(view) { playerView, insets ->
            val bottomInset = insets.getInsets(
                WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout()
            ).bottom
            val bottomPadding = originalBottomPadding + bottomInset
            if (playerView.paddingBottom != bottomPadding) {
                playerView.setPadding(
                    playerView.paddingLeft,
                    playerView.paddingTop,
                    playerView.paddingRight,
                    bottomPadding
                )
            }
            insets
        }

        val windowManager = requireActivity().windowManager
        val width: Int
        val height: Int

        @Suppress("DEPRECATION")
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            val bounds = windowManager.currentWindowMetrics.bounds
            width = bounds.width()
            height = bounds.height()
        } else {
            val display = windowManager.defaultDisplay
            val size = Point()
            display.getSize(size)
            width = size.x
            height = size.y
        }

        setupPlaylistSelectionListener()

        swipeDistance = (width + height) * PERCENTAGE_OF_SCREEN_FOR_SWIPE / 100
        swipeVelocity = swipeDistance
        gestureScanner = GestureDetector(context, this)

        findViews(view)
        playlistFlipper.displayedChild =
            savedInstanceState?.getInt("playlistFlipper.displayedChild") ?: 0
        placeSongInfo()
        restorePlaylistSelectionState(savedInstanceState)
        val previousButton: AutoRepeatButton = view.findViewById(R.id.button_previous)
        val nextButton: AutoRepeatButton = view.findViewById(R.id.button_next)
        shuffleButton = view.findViewById(R.id.button_shuffle)
        updateShuffleButtonState(playerViewModel.uiState.value.shuffleModeEnabled)
        updateRepeatButtonState(playerViewModel.uiState.value.repeatMode)

        hollowStarDrawable = AppCompatResources.getDrawable(view.context, hollowStar)!!
        fullStarDrawable = AppCompatResources.getDrawable(view.context, fullStar)!!
        hollowHeartDrawable = AppCompatResources.getDrawable(view.context, hollowHeart)!!
        fullHeartDrawable = AppCompatResources.getDrawable(view.context, fullHeart)!!
        listOf(hollowHeartDrawable, fullHeartDrawable).forEach {
            it.mutate().setTint(requireContext().getColor(R.color.player_heart_on))
        }
        fiveStar1ImageView.setOnClickListener { setSongRating(1) }
        fiveStar2ImageView.setOnClickListener { setSongRating(2) }
        fiveStar3ImageView.setOnClickListener { setSongRating(3) }
        fiveStar4ImageView.setOnClickListener { setSongRating(4) }
        fiveStar5ImageView.setOnClickListener { setSongRating(5) }
        heartRatingImageView.setOnClickListener { setSongHeartRating() }
        tasteButtons = TasteButtons(view, taste, viewLifecycleOwner) { currentSong }

        val pager = CoverPager(coversView, coverListener).also {
            it.sharpCorners = UiModes.current != UiMode.COMPLEX
            coverPager = it
        }
        coverSend = CoverSend(
            view,
            viewLifecycleOwner.lifecycleScope,
            deviceLink,
            queueSender
        ) { pager.front() as? RoundedCoverView }
        // The mode is changed in the settings, and the player is built again after those.
        if (UiModes.current == UiMode.COMPLEX) {
            val page = activity?.findViewById<ViewGroup>(R.id.navigation_content)
                ?.takeIf { canVisualize(it.context) }
            complex = ComplexPlayer(view, pager, page) { cover, track ->
                imageLoaderProvider.executeOn {
                    it.loadImage(cover, track, false, 0, keepOld = true) { loaded ->
                        if (!loaded) cover.applyFallbackCover()
                    }
                }
            }.also { it.onNextTap(::onSwipe, ::toggleFullScreenAlbumArt) }

            complex?.setQueueShown(playlistFlipper.displayedChild == 1)
        }
        versions = SongVersions(
            bitrateFormatTextView,
            viewLifecycleOwner.lifecycleScope,
            phoneCopies,
            playerViewModel::reopen
        )

        previousButton.setOnClickListener {
            networkAndStorageChecker.warnIfNetworkOrStorageUnavailable()
            playerViewModel.seekToPrevious()
        }

        previousButton.setOnRepeatListener {
            seek(false)
        }

        nextButton.setOnClickListener {
            networkAndStorageChecker.warnIfNetworkOrStorageUnavailable()
            playerViewModel.seekToNext()
        }

        nextButton.setOnRepeatListener {
            seek(true)
        }

        pauseButton.setOnClickListener {
            playerViewModel.pause()
        }

        playButton.setOnClickListener {
            if (playerViewModel.uiState.value.backend != PlaybackBackend.JUKEBOX) {
                networkAndStorageChecker.warnIfNetworkOrStorageUnavailable()
            }

            playerViewModel.play()
        }

        shuffleButton.setOnClickListener {
            toggleShuffle()
        }

        repeatButton.setOnClickListener {
            val newRepeat = playerViewModel.cycleRepeatMode()

            onPlaylistChanged()

            when (newRepeat) {
                0 -> toast(
                    R.string.download_repeat_off
                )

                1 -> toast(
                    R.string.download_repeat_single
                )

                2 -> toast(
                    R.string.download_repeat_all
                )

                else -> {
                }
            }
        }

        progressBar.setOnSeekBarChangeListener(object : OnSeekBarChangeListener {
            override fun onStopTrackingTouch(seekBar: SeekBar) {
                playerViewModel.seekTo(progressBar.progress.toLong())
                scrubbing = false
                complex?.spin?.at(progressBar.progress.toLong(), playbackSpeed)
                complex?.spin?.held = false
            }

            override fun onStartTrackingTouch(seekBar: SeekBar) {
                scrubbing = true
                scrubbedTo = seekBar.progress
                complex?.spin?.held = true
            }

            override fun onProgressChanged(seekBar: SeekBar, progress: Int, fromUser: Boolean) {
                if (!fromUser) return
                positionTextView.text = FormatUtil.formatTotalDuration(progress.toLong(), true)
                val moved = (progress - scrubbedTo).toLong()
                scrubbedTo = progress
                complex?.spin?.turnBy(DiscSpin.degrees(moved, seekBar.max.toLong()))
            }
        })

        initPlaylistDisplay()

        initExtraButtons(view)
        initStage()

        // Before the player state is collected: its first value sets the cover in motion.
        observeRichMotion()
        showCoverColours()

        viewLifecycleOwner.lifecycleScope.launch {
            viewLifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                playerViewModel.uiState.collect {
                    onPlaylistChanged()
                    if (playingId != it.currentMediaItem?.mediaId) onTrackChanged()
                    updateButtonStates(it.playbackState)
                    updateShuffleButtonState(it.shuffleModeEnabled)
                    updateRepeatButtonState(it.repeatMode)
                    updateMediaButtonActivationState()
                }
            }
        }

        val sleepLabel = view.findViewById<TextView>(R.id.current_sleep_timer)
        viewLifecycleOwner.lifecycleScope.launch {
            viewLifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                SleepTimer.shared.state.collect { state ->
                    val text = SleepTimerDialog.label(requireContext(), state)
                    sleepLabel?.text = text
                    sleepLabel?.visibility = if (text == null) View.GONE else View.VISIBLE
                }
            }
        }

        lifecycleScope.launch {
            UltrasonicBus.ratingPublished.collect { update ->
                // Ignore updates which are not for the current song
                if (update.id != currentSong?.id) return@collect
                if (update.success == false) {
                    Toast.makeText(context, "Setting rating failed", Toast.LENGTH_SHORT)
                        .show()
                } else {
                    updateSongRatingDisplay()
                }
            }
        }

        // Query the Jukebox state in an IO Context
        ioScope.launch(communicationError.getHandler(context)) {
            try {
                jukeboxAvailable = musicServiceFactory.getMusicService().isJukeboxAvailable()
            } catch (all: Exception) {
                Timber.e(all)
            }
        }

        view.setOnTouchListener { _, event ->
            onSwipe(event)
            // Else the rest of a swipe that starts beside the controls would not arrive.
            true
        }
    }

    private fun updateShuffleButtonState(isEnabled: Boolean) {
        shuffleButton.isSelected = isEnabled
        markStage()
    }

    private fun updateRepeatButtonState(repeatMode: Int) {
        markStage()
        when (repeatMode) {
            0 -> {
                repeatButton.setImageResource(R.drawable.media_repeat_off)
                repeatButton.isSelected = false
            }

            1 -> {
                repeatButton.setImageResource(R.drawable.media_repeat_one)
                repeatButton.isSelected = true
            }

            2 -> {
                repeatButton.setImageResource(R.drawable.media_repeat_all)
                repeatButton.isSelected = true
            }

            else -> {
            }
        }
    }

    private fun toggleShuffle() {
        val isEnabled = playerViewModel.toggleShuffle()

        if (isEnabled) {
            toast(R.string.download_menu_shuffle_on)
        } else {
            toast(R.string.download_menu_shuffle_off)
        }

        updateShuffleButtonState(isEnabled)
    }

    @Suppress("TooGenericExceptionCaught")
    override fun onResume() {
        super.onResume()
        fragmentResumed = true
        updateMotionVisibility()
        coverPager?.setSwipes(GestureSettings.coverSkips)
        stage?.refresh()
        if (playerViewModel.uiState.value.currentMediaItem == null) {
            playlistFlipper.displayedChild = 1
            placeSongInfo()
        } else {
            // Download list and Album art must be updated when resumed
            shownQueue = null
            onPlaylistChanged()
            onTrackChanged()
        }

        progressJob = viewLifecycleOwner.lifecycleScope.launch {
            while (true) {
                try {
                    updateSeekBar(playerViewModel.readProgress())
                } catch (cancelled: CancellationException) {
                    throw cancelled
                } catch (error: Exception) {
                    Timber.w(error, "Unable to refresh playback progress")
                }
                delay(PowerProfiles.ui().progressIntervalMs)
            }
        }

        if (Settings.keepScreenOn) {
            requireActivity().window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        } else {
            requireActivity().window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        }
    }

    // Scroll to current playing.
    private fun scrollToCurrent() {
        val index = playerViewModel.uiState.value.currentPlayOrderIndex

        if (index != -1) {
            viewManager.scrollToPosition(index)
        }
    }

    override fun onPause() {
        super.onPause()
        fragmentResumed = false
        updateMotionVisibility()
        progressJob?.cancel()
        progressJob = null
    }

    override fun onHiddenChanged(hidden: Boolean) {
        super.onHiddenChanged(hidden)
        updateMotionVisibility()
    }

    private fun updateMotionVisibility() {
        val shown = fragmentResumed && !isHidden && stageView == null
        motion?.setVisible(shown)
        complex?.setVisible(shown)
    }

    override fun onDestroyView() {
        coverPager?.release()
        coverPager = null
        versions = null
        cancel("CoroutineScope cancelled because the view was destroyed")
        // The cover glow is painted on the activity's view: take it off with the player.
        pull?.release()
        pull = null
        coverSend?.release()
        coverSend = null
        stage?.release()
        stage = null
        stageView = null
        motion?.release()
        motion = null
        complex?.release()
        complex = null
        _binding = null
        super.onDestroyView()
    }

    override fun onDestroy() {
        // ioScope outlives the view (it may serve UI updates from background work),
        // so it is cancelled only when the fragment itself is destroyed.
        ioScope.cancel()
        super.onDestroy()
    }

    private fun showMenu(anchor: View, menuRes: Int) {
        val popup = PopupMenu(anchor.context, anchor)
        popup.inflate(menuRes)
        setupOptionsMenu(popup.menu)
        if (menuRes == R.menu.player_options) coverSend?.addTo(popup.menu)
        popup.setOnMenuItemClickListener {
            when (it.itemId) {
                R.id.menu_view -> (activity as? MainActivity)?.viewSheet?.show()
                else -> return@setOnMenuItemClickListener menuItemSelected(it.itemId, currentSong)
            }
            true
        }
        popup.show()
    }

    private fun setupOptionsMenu(menu: Menu) {
        val goToAlbum = menu.findItem(R.id.menu_show_album)
        val goToArtist = menu.findItem(R.id.menu_show_artist)
        val jukeboxOption = menu.findItem(R.id.menu_item_jukebox)
        val addToPlaylistMenuItem = menu.findItem(R.id.menu_item_add_to_playlist)

        val track = playerViewModel.uiState.value.currentMediaItem?.toTrack()

        if (track != null) {
            currentSong = track
        }

        val hasSong = currentSong != null
        showMixItems(menu)
        addToPlaylistMenuItem?.isVisible = hasSong && !activeServerProvider.isOffline()
        goToAlbum?.isVisible = hasSong
        goToArtist?.isVisible = hasSong
        val queued = queueTracks.isNotEmpty()
        menu.findItem(R.id.menu_play_music_video)?.isVisible =
            hasSong && hasLinkedMusicVideo(currentSong)
        menu.findItem(R.id.menu_queue_save)?.isVisible = queued
        menu.findItem(R.id.menu_queue_clear)?.isVisible = queued
        menu.findItem(R.id.menu_queue_share)?.isVisible =
            queued && !activeServerProvider.isOffline()

        val state = playerViewModel.uiState.value
        menu.findItem(R.id.menu_practice)?.isVisible =
            Player.COMMAND_SET_SPEED_AND_PITCH in state.availableCommands &&
            !Practice.state.value.on
        menu.findItem(R.id.menu_speed)?.apply {
            isVisible = Player.COMMAND_SET_SPEED_AND_PITCH in state.availableCommands
            title = getString(
                R.string.speed_menu,
                PlaybackSpeedDialog.label(requireContext(), state.speed)
            )
        }

        if (jukeboxOption != null) {
            val available = jukeboxAvailable && !activeServerProvider.isOffline()
            jukeboxOption.isEnabled = available
            jukeboxOption.isVisible = available
            jukeboxOption.setTitle(R.string.jukebox)
        }
    }

    private fun showMixItems(menu: Menu) {
        val mix = contextMenuUtil.hasMix
        menu.findItem(R.id.menu_mix_more)?.isVisible = mix
        menu.findItem(R.id.menu_mix_less)?.isVisible = mix
    }

    private fun onCreateContextMenu(view: View, track: Track): PopupMenu {
        val popup = PopupMenu(view.context, view)
        val inflater: MenuInflater = popup.menuInflater
        inflater.inflate(R.menu.nowplaying_context, popup.menu)

        if (track.parent == null) {
            val menuItem = popup.menu.findItem(R.id.menu_show_album)
            if (menuItem != null) {
                menuItem.isVisible = false
            }
        }

        // Only show the menu if the ID3 tags are available
        popup.menu.findItem(R.id.menu_show_artist)?.isVisible =
            activeServerProvider.shouldUseId3Tags()

        showMixItems(popup.menu)

        // Lyrics also come from .lrc files and tags, so they are available offline.
        popup.show()
        return popup
    }

    private fun onContextMenuItemSelected(menuItem: MenuItem, item: MusicDirectory.Child): Boolean {
        if (item !is Track) return false
        return menuItemSelected(menuItem.itemId, item)
    }

    @Suppress("ComplexMethod", "LongMethod", "ReturnCount")
    private fun menuItemSelected(menuItemId: Int, track: Track?): Boolean {
        when (menuItemId) {
            R.id.menu_show_artist -> {
                if (track == null) return false

                if (Settings.id3TagsEnabled) {
                    val action = PlayerFragmentDirections.playerToAlbumsList(
                        type = AlbumListType.SORTED_BY_NAME,
                        byArtist = true,
                        id = track.artistId,
                        title = track.artist,
                        offset = 0,
                        size = 1000
                    )
                    findNavController().navigate(action)
                }
                return true
            }

            R.id.menu_show_album -> {
                if (track == null) return false

                val albumId = if (activeServerProvider.shouldUseId3Tags()) {
                    track.albumId
                } else {
                    track.parent
                }

                val action = PlayerFragmentDirections.playerToSelectAlbum(
                    id = albumId,
                    name = track.album,
                    parentId = track.parent,
                    isAlbum = true
                )
                findNavController().navigate(action)
                return true
            }

            R.id.menu_lyrics -> {
                toggleLyrics()
                return true
            }

            R.id.menu_item_song_info -> {
                val current = track ?: return false
                SongInfoDialog.show(this, current)
                return true
            }

            R.id.menu_item_start_mix -> {
                val seed = track ?: return false
                contextMenuUtil.startMix(this, seed.title, replayed = true) { listOf(seed) }
                return true
            }

            R.id.menu_mix_more, R.id.menu_mix_less -> {
                val song = track ?: return false
                contextMenuUtil.adjustMix(this, song, more = menuItemId == R.id.menu_mix_more)
                return true
            }

            R.id.menu_shuffle -> {
                toggleShuffle()
                return true
            }

            R.id.menu_item_jukebox -> {
                RemoteActivity.open(requireContext(), pairedDevices.all.value)
                return true
            }

            R.id.menu_speed -> {
                PlaybackSpeedDialog.show(
                    requireContext(),
                    playerViewModel.uiState.value.speed,
                    playerViewModel::setSpeed
                )
                return true
            }

            R.id.menu_practice -> {
                Practice.open()
                // From the queue this brings them up too.
                if (!lyricsShown() || playlistFlipper.displayedChild == 1) toggleLyrics()
                return true
            }

            R.id.menu_lyrics_delay -> {
                if (!lyricsShown() || playlistFlipper.displayedChild == 1) toggleLyrics()
                LyricsDelaySheet.show(requireContext())
                return true
            }

            R.id.menu_play_music_video -> {
                val current = track ?: return false
                if (!videoPlayer.playMusicVideo(requireContext(), current)) {
                    MusicVideoSheet(this, current).show()
                }
                return true
            }

            R.id.menu_queue_save -> {
                showSavePlaylistDialog()
                return true
            }

            R.id.menu_queue_share -> {
                shareHandler.createShare(this, tracks = queueTracks)
                return true
            }

            R.id.menu_queue_clear -> {
                playerViewModel.clearQueueAndShuffle()
                onPlaylistChanged()
                return true
            }

            R.id.menu_item_add_to_playlist -> {
                if (track == null) return true
                showAddToPlaylistDialog(track)
                return true
            }

            else -> return false
        }
    }

    @SuppressLint("ClickableViewAccessibility") // a pull down ends as a click
    private fun initExtraButtons(view: View) {
        val close = view.findViewById<View>(R.id.player_close)
        close.setOnClickListener { pull?.close() }
        close.setOnTouchListener { handle, event ->
            val pulled = pull?.onTouch(event) == true
            if (!pulled && event.actionMasked == MotionEvent.ACTION_UP) handle.performClick()
            true
        }
        smallCover.setOnTouchListener { _, event -> onSwipe(event) }
        lyricsButton.setOnClickListener { menuItemSelected(R.id.menu_lyrics, currentSong) }
        queueButton.setOnClickListener { toggleFullScreenAlbumArt() }
        smallCover.setOnClickListener { toggleFullScreenAlbumArt() }
        view.findViewById<View>(R.id.button_timer).setOnClickListener {
            SleepTimerDialog.show(requireContext())
        }
        view.findViewById<View>(R.id.button_more).setOnClickListener {
            showMenu(it, R.menu.player_options)
        }
        view.findViewById<View>(R.id.button_song_menu).setOnClickListener {
            showMenu(it, R.menu.player_song)
        }
    }

    /** Analog mode and full screen lie over this page; their keys press the page's buttons. */
    private fun initStage() {
        val over = PlayerStage(requireActivity(), viewLifecycleOwner, binding.root, playback)
        stage = over
        over.onStage = {
            stageView = it
            updateMotionVisibility()
            markStage()
        }
        over.onSwipe = { up -> if (up) toggleFullScreenAlbumArt() else pull?.close() }
        over.start(StageFeed(playback, imageLoaderProvider, lyricsLoader), ::onStageKey)
        binding.root.findViewById<View>(R.id.button_analog)?.apply {
            isVisible = UiModes.current == UiMode.COMPLEX
            setOnClickListener {
                clearPage()
                over.look(StageSettings.look)
            }
        }
        coverStage()
    }

    private fun lyricsShown() =
        _binding?.root?.findViewById<View>(R.id.player_lyrics)?.isVisible == true

    /** The queue and the lyrics are read on the page itself. */
    private fun coverStage() {
        stage?.covered = playlistFlipper.displayedChild == 1 || lyricsShown()
    }

    private fun clearPage() {
        if (lyricsShown()) toggleLyrics()
        if (playlistFlipper.displayedChild == 1) toggleFullScreenAlbumArt()
    }

    private fun markStage() {
        val now = playerViewModel.uiState.value
        stageView?.setMarks(currentSong?.starred == true, now.shuffleModeEnabled, now.repeatMode)
    }

    fun showFullScreen() {
        clearPage()
        stage?.toggleFull()
    }

    /** Analog mode or its machine was changed in the View menu. */
    fun showStage() {
        if (UiModes.current == UiMode.COMPLEX && StageSettings.analog) clearPage()
        stage?.refresh()
    }

    @Suppress("CyclomaticComplexMethod") // one line for each key
    private fun onStageKey(key: StageKey, view: View) {
        when (key) {
            StageKey.ANALOG -> stage?.look(null)

            StageKey.VINYL -> stage?.look(AnalogLook.VINYL)

            StageKey.CD -> stage?.look(AnalogLook.CD)

            StageKey.CASSETTE -> stage?.look(AnalogLook.CASSETTE)

            StageKey.PREVIOUS -> previousButton.performClick()

            StageKey.PLAY ->
                if (pauseButton.isVisible) pauseButton.performClick() else playButton.performClick()

            StageKey.NEXT -> nextButton.performClick()

            StageKey.HEART -> heartRatingImageView.performClick()

            StageKey.SHUFFLE -> shuffleButton.performClick()

            StageKey.REPEAT -> repeatButton.performClick()

            StageKey.QUEUE -> {
                stage?.leave()
                toggleFullScreenAlbumArt()
            }

            StageKey.MORE -> showMenu(view, R.menu.player_options)

            StageKey.FULL -> stage?.toggleFull()
        }
    }

    private fun savePlaylistInBackground(playlistName: String) {
        toast(resources.getString(R.string.download_playlist_saving, playlistName))
        playerViewModel.suggestedPlaylistName = playlistName

        // The playlist can be acquired only from the main thread
        val entries = playerViewModel.uiState.value.queueInPlayOrder.map {
            it.mediaItem.toTrack()
        }

        ioScope.launch {
            val musicService = musicServiceFactory.getMusicService()
            musicService.createPlaylist(null, playlistName, entries)
        }.invokeOnCompletion {
            if (it == null || it is CancellationException) {
                toast(R.string.download_playlist_done)
            } else {
                Timber.e(it, "Exception has occurred in savePlaylistInBackground")
                communicationError.handleError(
                    it,
                    context,
                    showToast = true,
                    messagePrefix = resources.getString(R.string.download_playlist_error)
                )
            }
        }
    }

    private fun toggleFullScreenAlbumArt() {
        val toQueue = playlistFlipper.displayedChild == 0
        val leaving = if (toQueue) coversView else smallCover
        val from = Rect().takeIf(leaving::getGlobalVisibleRect)
        // The gliding cover is the change; a fading second one behind it would show double.
        playlistFlipper.outAnimation = null
        playlistFlipper.inAnimation = if (toQueue) {
            AnimationUtils.loadAnimation(context, android.R.anim.fade_in)
        } else {
            null
        }
        playlistFlipper.displayedChild = if (toQueue) 1 else 0
        scrollToCurrent()
        placeSongInfo()
        from?.let { glide(if (toQueue) smallCover else coversView, it) }
    }

    /** The cover grows or shrinks from the place it had [from] to its new one. */
    private fun glide(cover: View, from: Rect) {
        if (!cover.isVisible || !PowerProfiles.resolution().profile.budget.animations) return
        cover.doOnPreDraw {
            val to = Rect()
            if (!cover.getGlobalVisibleRect(to) || to.isEmpty) return@doOnPreDraw
            val scale = cover.scaleX
            cover.translationX = from.exactCenterX() - to.exactCenterX()
            cover.translationY = from.exactCenterY() - to.exactCenterY()
            cover.scaleX = scale * from.height() / to.height()
            cover.scaleY = cover.scaleX
            cover.animate().translationX(0f).translationY(0f).scaleX(scale).scaleY(scale)
                .setDuration(GLIDE_MS).setInterpolator(DecelerateInterpolator(2f)).start()
        }
    }

    /** Portrait: above the queue the song moves to the top with a small cover, else below it. */
    private fun placeSongInfo() {
        val root = _binding?.root as? LinearLayout ?: return
        val queue = playlistFlipper.displayedChild == 1
        queueButton.isSelected = queue
        val lyrics = root.findViewById<View>(R.id.player_lyrics)
        lyricsButton.isSelected = !queue && lyrics?.isVisible == true
        complex?.setQueueShown(queue)
        val song = root.findViewById<View>(R.id.player_song)
        // Landscape always has the song beside the queue.
        if (song.parent !== root) return
        if (queue != (root.indexOfChild(song) < root.indexOfChild(playlistFlipper))) {
            root.removeView(song)
            root.addView(song, root.indexOfChild(playlistFlipper) + if (queue) 0 else 1)
        }
        smallCover.isVisible = queue
        showSmallCover()
        albumTextView.isVisible = !queue
        root.findViewById<View>(R.id.song_rating).isVisible = !queue
        tasteButtons?.hidden = queue
        coverStage()
    }

    private fun initPlaylistDisplay() {
        // Create a View Manager
        viewManager = LinearLayoutManager(this.context)

        // Hook up the view with the manager and the adapter
        playlistView.apply {
            setHasFixedSize(true)
            layoutManager = viewManager
            adapter = viewAdapter
        }

        // Create listener
        val clickHandler: ((Track, Int) -> Unit) = { _, listPos ->
            playerViewModel.playAt(listPos)
        }

        viewAdapter.register(
            TrackViewBinder(
                onItemClick = clickHandler,
                onContextMenuClick = { menu, id -> onContextMenuItemSelected(menu, id) },
                checkable = false,
                draggable = true,
                lifecycleOwner = viewLifecycleOwner,
                popupMenuFactory = popupMenuFactory,
                playback = playback,
                activeServerProvider = activeServerProvider,
                downloadManager = downloadManager,
                showPlayingInPlayOrder = true
            ) { view, track -> onCreateContextMenu(view, track) }.apply {
                this.startDrag = { holder ->
                    dragTouchHelper.startDrag(holder)
                }
            }
        )

        val callback = object : ItemTouchHelper.SimpleCallback(
            ItemTouchHelper.UP or ItemTouchHelper.DOWN,
            ItemTouchHelper.LEFT or ItemTouchHelper.RIGHT
        ) {

            var dragging = false
            var startPosition = 0
            var endPosition = 0

            override fun onMove(
                recyclerView: RecyclerView,
                viewHolder: RecyclerView.ViewHolder,
                target: RecyclerView.ViewHolder
            ): Boolean {
                val from = viewHolder.bindingAdapterPosition
                val to = target.bindingAdapterPosition

                // The item must be moved manually in the viewAdapter, because it must be
                // moved synchronously, before this function returns. AsyncListDiffer would execute
                // the move too late
                val items = viewAdapter.getCurrentList().toMutableList()
                if (from < to) {
                    for (i in from until to) {
                        Collections.swap(items, i, i + 1)
                    }
                } else {
                    for (i in from downTo to + 1) {
                        Collections.swap(items, i, i - 1)
                    }
                }
                viewAdapter.setList(items)
                viewAdapter.notifyItemMoved(from, to)
                endPosition = to

                // When the user moves an item, onMove may be called many times quickly,
                // especially while scrolling. We only update the playlist when the item
                // is released (see onSelectedChanged)

                // It was moved, so return true
                return true
            }

            // Swipe to delete from playlist
            @SuppressLint("NotifyDataSetChanged")
            override fun onSwiped(viewHolder: RecyclerView.ViewHolder, direction: Int) {
                val viewPos = viewHolder.bindingAdapterPosition
                val item = playerViewModel.uiState.value.queueInPlayOrder
                    .getOrNull(viewPos)?.mediaItem

                // Remove the item from the list quickly
                val items = viewAdapter.getCurrentList().toMutableList()
                items.removeAt(viewPos)
                viewAdapter.setList(items)
                viewAdapter.notifyItemRemoved(viewPos)

                val songRemoved = String.format(
                    resources.getString(R.string.download_song_removed),
                    item?.mediaMetadata?.title
                )

                // Remove the item from the playlist
                playerViewModel.removeAt(viewPos)

                Snackbar.make(requireView(), songRemoved, Snackbar.LENGTH_LONG)
                    .aboveBottomBar(requireActivity())
                    .setAction(R.string.swipe_undo) {
                        if (item != null) playerViewModel.insertAt(viewPos, item)
                    }
                    .show()
            }

            override fun onSelectedChanged(viewHolder: RecyclerView.ViewHolder?, actionState: Int) {
                super.onSelectedChanged(viewHolder, actionState)

                if (actionState == ACTION_STATE_DRAG) {
                    viewHolder?.itemView?.alpha = ALPHA_DEACTIVATED
                    dragging = true
                    startPosition = viewHolder!!.bindingAdapterPosition
                }

                // We only move the item in the playlist when the user finished dragging
                if (actionState == ACTION_STATE_IDLE && dragging) {
                    dragging = false
                    // Move the item in the playlist separately
                    Timber.i("Moving item %s to %s", startPosition, endPosition)
                    playerViewModel.moveInPlayOrder(startPosition, endPosition)
                }
            }

            override fun clearView(
                recyclerView: RecyclerView,
                viewHolder: RecyclerView.ViewHolder
            ) {
                super.clearView(recyclerView, viewHolder)

                viewHolder.itemView.alpha = 1.0f
            }

            override fun isLongPressDragEnabled(): Boolean = false

            override fun onChildDraw(
                canvas: Canvas,
                recyclerView: RecyclerView,
                viewHolder: RecyclerView.ViewHolder,
                dX: Float,
                dY: Float,
                actionState: Int,
                isCurrentlyActive: Boolean
            ) {
                if (actionState == ItemTouchHelper.ACTION_STATE_SWIPE) {
                    val itemView = viewHolder.itemView
                    val drawable = ResourcesCompat.getDrawable(
                        resources,
                        R.drawable.ic_menu_remove_all,
                        null
                    )
                    val iconSize = UiUtil.dpToPx(ICON_SIZE, activity!!)
                    val swipeRatio = abs(dX) / viewHolder.itemView.width.toFloat()
                    val itemAlpha = ALPHA_FULL - swipeRatio
                    val backgroundAlpha = min(ALPHA_HALF + swipeRatio, ALPHA_FULL)
                    val backgroundColor = argb((backgroundAlpha * 255).toInt(), 255, 0, 0)

                    if (dX > 0) {
                        canvas.clipRect(
                            itemView.left.toFloat(),
                            itemView.top.toFloat(),
                            dX,
                            itemView.bottom.toFloat()
                        )
                        canvas.drawColor(backgroundColor)
                        val left = itemView.left + UiUtil.dpToPx(16, activity!!)
                        val top = itemView.top + (itemView.bottom - itemView.top - iconSize) / 2
                        drawable?.setBounds(left, top, left + iconSize, top + iconSize)
                        drawable?.draw(canvas)
                    } else {
                        canvas.clipRect(
                            itemView.right.toFloat() + dX,
                            itemView.top.toFloat(),
                            itemView.right.toFloat(),
                            itemView.bottom.toFloat()
                        )
                        canvas.drawColor(backgroundColor)
                        val left = itemView.right - UiUtil.dpToPx(16, activity!!) - iconSize
                        val top = itemView.top + (itemView.bottom - itemView.top - iconSize) / 2
                        drawable?.setBounds(left, top, left + iconSize, top + iconSize)
                        drawable?.draw(canvas)
                    }

                    // Fade out the view as it is swiped out of the parent's bounds
                    viewHolder.itemView.alpha = itemAlpha
                    viewHolder.itemView.translationX = dX
                } else {
                    super.onChildDraw(
                        canvas,
                        recyclerView,
                        viewHolder,
                        dX,
                        dY,
                        actionState,
                        isCurrentlyActive
                    )
                }
            }
        }

        dragTouchHelper = ItemTouchHelper(callback)

        dragTouchHelper.attachToRecyclerView(playlistView)
    }

    private fun onPlaylistChanged() {
        // Try to display playlist in play order
        val state = playerViewModel.uiState.value
        if (state.queueInPlayOrder !== shownQueue) {
            shownQueue = state.queueInPlayOrder
            queueTracks = state.queueInPlayOrder.map { it.mediaItem.toTrack() }
            viewAdapter.submitList(queueTracks)
            showPlace(state.currentPlayOrderIndex)
            complex?.setNext(queueTracks.getOrNull(state.currentPlayOrderIndex + 1))
        }
        emptyTextView.setText(R.string.playlist_empty)
        coverPager?.show(queueTracks, state.currentPlayOrderIndex)
        progressIndicator.isVisible = false
        emptyView.isVisible = queueTracks.isEmpty()

        updateRepeatButtonState(state.repeatMode)
    }

    private fun onTrackChanged() {
        val state = playerViewModel.uiState.value
        val track = state.currentMediaItem?.toTrack()
        playingId = track?.id
        scrollToCurrent()
        showSong(track, state.currentPlayOrderIndex)
        updateMediaButtonActivationState()
    }

    /** Everything on the screen about one song, so that nothing changes before the rest. */
    private fun showSong(track: Track?, playOrderIndex: Int) {
        if (currentSong != null && track != null && currentSong?.id != track.id) showStart(track)
        currentSong = track
        val details = Settings.showNowPlayingDetails
        val trackKey = track?.let { "${it.id}|${it.title.orEmpty()}|${it.artist.orEmpty()}" }
        val forward = lastPlayOrderIndex < 0 || playOrderIndex >= lastPlayOrderIndex
        lastPlayOrderIndex = if (track != null) playOrderIndex else -1
        val artistText = SongText.artists(track?.artist)
        motion?.updateTrackText(
            trackKey,
            forward,
            songTitleTextView,
            artistTextView,
            track?.title,
            artistText
        ) ?: run {
            songTitleTextView.text = track?.title
            artistTextView.text = artistText
        }
        albumTextView.text = if (details) {
            SongText.line(
                SongText.album(track?.album),
                SongText.year(track?.year),
                track?.let { ReleaseLabels.text(ReleaseLabels.of(it)) },
                track?.genre
            )
        } else {
            SongText.line(
                SongText.album(track?.album),
                track?.let { ReleaseLabels.text(ReleaseLabels.of(it)) }
            )
        }
        bitrateFormatTextView.isVisible = track != null && details
        hasLinkedVideo = hasLinkedMusicVideo(track)
        track?.let { versions?.show(it) }
        if (hasLinkedVideo && bitrateFormatTextView.isVisible) {
            val currentText = bitrateFormatTextView.text?.toString().orEmpty()
            if (!currentText.contains("[Video]")) {
                bitrateFormatTextView.text = if (currentText.isNotEmpty()) {
                    "$currentText · [Video]"
                } else {
                    "[Video]"
                }
            }
        }

        showPlace(playOrderIndex)
        complex?.setNext(queueTracks.getOrNull(playOrderIndex + 1))
        showWaveform(track)
        showLook(track)
        showSmallCover()
        showCoverColours()
        updateSongRatingDisplay()
        updateSetlistNote(track)
    }

    private fun initSetlistNoteView() {
        val parent = albumTextView.parent as? android.view.ViewGroup ?: return
        val note = TextView(requireContext()).apply {
            isVisible = false
            setTextAppearance(
                com.google.android.material.R.style.TextAppearance_Material3_BodySmall
            )
            setTextColor(ContextCompat.getColor(context, R.color.player_muted))
            gravity = albumTextView.gravity
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.END
            val padV = (2 * resources.displayMetrics.density).toInt()
            setPadding(0, padV, 0, padV)
            val typedValue = TypedValue()
            if (context.theme.resolveAttribute(
                    android.R.attr.selectableItemBackground,
                    typedValue,
                    true
                )
            ) {
                setBackgroundResource(typedValue.resourceId)
            }
        }
        val index = parent.indexOfChild(albumTextView)
        parent.addView(
            note,
            index + 1,
            android.view.ViewGroup.LayoutParams(
                android.view.ViewGroup.LayoutParams.WRAP_CONTENT,
                android.view.ViewGroup.LayoutParams.WRAP_CONTENT
            )
        )
        setlistNoteView = note
        if (diary.state.value.entries.isEmpty()) {
            ioScope.launch {
                diary.refresh()
                withContext(Dispatchers.Main) { updateSetlistNote(currentSong) }
            }
        }
    }

    private fun updateSetlistNote(track: Track?) {
        val note = setlistNoteView ?: return
        if (track == null) {
            note.isVisible = false
            note.setOnClickListener(null)
            return
        }
        val entries = diary.state.value.entries
        val match = entries.firstOrNull { entry ->
            entry.event.kind == DiaryEvent.CONCERT &&
                entry.songs.any {
                    DiaryTracks.pick(it, it.artist ?: entry.event.artist, listOf(track)) !=
                        null
                }
        } ?: entries.firstOrNull { entry ->
            entry.songs.any {
                DiaryTracks.pick(it, it.artist ?: entry.event.artist, listOf(track)) !=
                    null
            }
        }
        if (match == null) {
            note.isVisible = false
            note.setOnClickListener(null)
            return
        }
        val concertName = match.event.name.ifBlank {
            match.event.venue.orEmpty()
        }.ifBlank { "concert" }
        note.text = "From your $concertName setlist"
        note.isVisible = true
        note.setOnClickListener {
            val eventId = match.event.id
            if (eventId.isNotBlank()) {
                findNavController().navigate(
                    R.id.eventFragment,
                    bundleOf(EventFragment.EVENT to eventId)
                )
            } else {
                findNavController().navigate(R.id.mediaLibraryFragment)
            }
        }
    }

    private fun hasLinkedMusicVideo(track: Track?): Boolean {
        val current = track ?: return false
        val link = musicVideos.get(MusicVideos.songKey(current)) ?: return false
        val localReadable = !link.localUri.isNullOrBlank() && try {
            requireContext().contentResolver.openAssetFileDescriptor(
                link.localUri.toUri(),
                "r"
            )?.use { true } ?: false
        } catch (_: Exception) {
            false
        }
        return musicVideos.resolvePlayable(
            songKey = link.songKey,
            canReachLocal = localReadable,
            canReachServer = Util.hasUsableNetwork()
        ) != null
    }

    /** A song that comes up starts at zero, not where the last one was. */
    private fun showStart(track: Track) {
        if (scrubbing) return
        val length = (track.duration ?: 0) * MS_PER_SECOND
        positionTextView.text = FormatUtil.formatTotalDuration(0, true)
        durationTextView.text = "-" + FormatUtil.formatTotalDuration(length.toLong(), true)
        progressBar.progress = 0
        progressBar.secondaryProgress = 0
        if (length > 0) progressBar.max = length
        complex?.spin?.at(0, playbackSpeed)
    }

    private val playbackSpeed get() = playerViewModel.uiState.value.speed

    /** Only above the queue; a cover nobody sees would cost time while the covers glide. */
    private fun showSmallCover() {
        val track = currentSong ?: return
        if (smallCover.isVisible) {
            imageLoaderProvider.executeOn { it.loadImage(smallCover, track, false, 0) }
        }
    }

    /** The picture for the visuals behind the page. */
    private fun showLook(track: Track?) {
        val player = complex?.takeIf { it.wantsLook } ?: return
        lookJob?.cancel()
        lookJob = viewLifecycleOwner.lifecycleScope.launch {
            val cover = track?.let {
                runCatching {
                    imageLoaderProvider.getImageLoader().getImage(it, large = true, LOOK_PX).await()
                }.onFailure { if (it is CancellationException) throw it }.getOrNull()
            }
            player.setLook(withContext(Dispatchers.Default) { lookOf(cover, null) })
        }
    }

    private fun showWaveform(track: Track?) {
        val look = complex ?: return
        waveJob?.cancel()
        waveJob = viewLifecycleOwner.lifecycleScope.launch {
            // Until it is known, the plain bar: never the last song's waveform.
            look.setWaveform(null)
            if (track == null) return@launch
            // Someone who skips through songs does not wait for each of them.
            delay(WAVE_WAIT_MS)
            look.setWaveform(waveforms.of(track))
        }
    }

    /** The song's place in the queue and how long the whole queue plays. */
    private fun showPlace(playOrderIndex: Int) {
        val seconds = queueTracks.sumOf { (it.duration ?: 0).toLong() }
        queuePlaceView.text = SongText.line(
            getString(R.string.player_queue_place, playOrderIndex + 1, queueTracks.size),
            SongText.length(resources, seconds)
        )
    }

    // Collected only while the screen is started, so nothing animates in the background.
    private fun observeRichMotion() {
        val backdrop = activity?.findViewById<View>(R.id.navigation_content) ?: return
        val playerMotion = PlayerMotion(coversView, backdrop).also { motion = it }
        playerMotion.setColours(null, fade = false)
        pull = PlayerPull(binding.root, playerMotion::setPull) {
            val nav = findNavController()
            if (nav.currentDestination?.id == R.id.playerFragment) nav.navigateUp()
        }
        showLyrics(childFragmentManager.findFragmentById(R.id.player_lyrics) != null)
        viewLifecycleOwner.lifecycleScope.launch {
            viewLifecycleOwner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                updateMotionVisibility()
                try {
                    launch { RichMotion.light.collect { complex?.setAllowed(it) } }
                    RichMotion.enabled.collect(playerMotion::setRich)
                } finally {
                    playerMotion.setVisible(false)
                    complex?.setVisible(false)
                }
            }
        }
    }

    /** Shows or hides the lyrics over the cover's box. */
    private fun toggleLyrics() {
        val existing = childFragmentManager.findFragmentById(R.id.player_lyrics)
        val queue = playlistFlipper.displayedChild == 1
        if (queue) toggleFullScreenAlbumArt()
        // From the queue the button always brings the lyrics up.
        if (queue && existing != null) return
        val change = childFragmentManager.beginTransaction()
        if (existing != null) {
            change.remove(existing)
        } else {
            change.replace(R.id.player_lyrics, LyricsFragment())
        }
        change.commit()
        showLyrics(existing == null)
    }

    private fun showLyrics(on: Boolean) {
        view?.findViewById<View>(R.id.player_lyrics)?.isVisible = on
        lyricsButton.isSelected = on
        coverStage()
        motion?.setLyrics(on)
        complex?.setLyrics(on)
    }

    private val coverListener = object : CoverPager.Listener {
        override fun loadCover(view: ImageView, track: Track) {
            view.setTag(R.id.cover_track, track.id)
            (view as? RoundedCoverView)?.setFallbackCover(track.album, track.artist, track.title)
            loadCover(view, track, COVER_TRIES)
        }

        /** A weak connection loses covers: ask again while this cover is still wanted. */
        private fun loadCover(view: ImageView, track: Track, tries: Int) {
            imageLoaderProvider.executeOn { loader ->
                loader.loadImage(view, track, true, 0) { loaded ->
                    when {
                        view.getTag(R.id.cover_track) != track.id || _binding == null -> Unit

                        loaded -> coverPager?.coverLoaded(track)

                        tries > 1 -> view.postDelayed(
                            {
                                if (view.getTag(R.id.cover_track) == track.id) {
                                    loadCover(view, track, tries - 1)
                                }
                            },
                            COVER_RETRY_MS
                        )

                        else -> (view as? RoundedCoverView)?.applyFallbackCover()
                    }
                }
            }
        }

        override fun loadColours(track: Track) {
            if (UiModes.current != UiMode.COMPLEX ||
                !ThemeSettings.coverColours ||
                track.coverArt.isNullOrEmpty()
            ) {
                return
            }
            viewLifecycleOwner.lifecycleScope.launch {
                val colours = runCatching {
                    val image = imageLoaderProvider.getImageLoader()
                        .getImage(track, large = true, CoverColor.READ_PX).await()
                    withContext(Dispatchers.Default) { CoverColor.palette(image) }
                }.onFailure {
                    if (it is CancellationException) throw it
                    Timber.w(it, "Could not read the cover colour")
                }.getOrNull() ?: return@launch
                coverPager?.setColours(track, colours)
            }
        }

        override fun onSettled(settled: Boolean) {
            complex?.onCovers(settled)
        }

        override fun onColours(colours: IntArray, settled: Boolean) {
            if (UiModes.current != UiMode.COMPLEX || !ThemeSettings.coverColours) return
            motion?.setColours(colours, fade = settled)
            if (settled) setAccent(colours)
        }

        override fun onFront(position: Int) {
            // Read again: the stars may have changed since the queue was listed.
            val track = shownQueue?.getOrNull(position)?.mediaItem?.toTrack() ?: return
            if (track.id != currentSong?.id) showSong(track, position)
        }
        override fun onChosen(playOrderIndex: Int) {
            networkAndStorageChecker.warnIfNetworkOrStorageUnavailable()
            playerViewModel.skipTo(playOrderIndex)
        }

        override fun onTap() = toggleFullScreenAlbumArt()

        // With a PC to send to, up lifts the cover; else it opens the queue as beside the cover.
        override fun onTouch(event: MotionEvent) =
            coverSend?.onTouch(event) == true || onSwipe(event)
    }

    /** A song without readable colours, or colours turned off, gets the theme's own look. */
    private fun showCoverColours() {
        val song = currentSong
        if (UiModes.current != UiMode.COMPLEX ||
            song == null ||
            !ThemeSettings.coverColours ||
            song.coverArt.isNullOrEmpty()
        ) {
            setAccent(null)
            motion?.setColours(null, fade = false)
        }
    }

    /** The cover's accent, kept visible on this page, else null; the lyrics sweep uses it. */
    var coverAccent: Int? = null
        private set

    private fun setAccent(colours: IntArray?) {
        val root = _binding?.root ?: return
        if (UiModes.current != UiMode.COMPLEX) {
            coverAccent = null
            val accentAttr = if (ThemeSettings.accentOverlay(ThemeSettings.accent) != null) {
                androidx.appcompat.R.attr.colorPrimary
            } else {
                R.attr.accentFallbackColor
            }
            progressBar.progressTintList =
                ColorStateList.valueOf(MaterialColors.getColor(root, accentAttr))
            return
        }
        val text = MaterialColors.getColor(root, RM.attr.colorOnSurface)
        val pages = colours?.map { CoverColor.wash(text, it) }
            ?: listOf(MaterialColors.getColor(root, android.R.attr.colorBackground))
        coverAccent = colours?.let { CoverColor.accent(pages.first(), text, it.first()) }
        complex?.setColours(colours)
        // The progress bar takes the app's accent, as far as it shows on this page. The
        // waveform is in the play button's colour.
        val chosen = MaterialColors.getColor(root, androidx.appcompat.R.attr.colorPrimary)
        progressBar.progressTintList =
            ColorStateList.valueOf(
                complex?.fill?.takeIf { colours != null }
                    ?: CoverColor.accent(pages.last(), text, chosen)
            )
    }

    private fun updateMediaButtonActivationState() {
        val commands = playerViewModel.uiState.value.availableCommands
        // Dimmed where there is no other song, but holding them still moves within this one.
        nextButton.alpha = if (commands.contains(Player.COMMAND_SEEK_TO_NEXT)) 1f else DISABLED
        val previous = commands.contains(Player.COMMAND_SEEK_TO_PREVIOUS)
        previousButton.alpha = if (previous) 1f else DISABLED
    }

    private fun updateSeekBar(progress: PlaybackProgress) {
        // The bar follows the finger, not the song.
        if (scrubbing) return
        val state = playerViewModel.uiState.value
        // A swipe shows its song before the player is there.
        val playing = state.currentMediaItem?.mediaId
        if (playing != null && currentSong != null && playing != currentSong?.id) return
        val millisPlayed = progress.currentPositionMs.coerceIn(0, Int.MAX_VALUE.toLong()).toInt()
        val reportedDuration = progress.durationMs
        val duration = if (reportedDuration != C.TIME_UNSET) {
            reportedDuration.coerceIn(0, Int.MAX_VALUE.toLong()).toInt()
        } else {
            (state.currentMediaItem?.mediaMetadata?.extras?.getInt("duration") ?: 0) * 1000
        }

        complex?.spin?.at(millisPlayed.toLong(), state.speed)

        if (currentSong != null) {
            positionTextView.text = FormatUtil.formatTotalDuration(millisPlayed.toLong(), true)
            val left = (duration - millisPlayed).coerceAtLeast(0)
            // A paused player loads the next song too, but nobody waits for it.
            val waiting = state.playbackState == Player.STATE_BUFFERING && state.playWhenReady
            durationTextView.text = if (waiting) {
                getString(R.string.download_playerstate_loading)
            } else {
                "-" + FormatUtil.formatTotalDuration(left.toLong(), true)
            }
            progressBar.max = if (duration == 0) 100 else duration // Work-around for apparent bug.
            progressBar.progress = millisPlayed
            progressBar.isEnabled = true
        } else {
            positionTextView.setText(R.string.util_zero_time)
            durationTextView.setText(R.string.util_no_time)
            progressBar.progress = 0
            progressBar.max = 0
            progressBar.isEnabled = false
        }

        updateBufferProgress(state.playbackState, progress.bufferedPercentage)
    }

    private fun updateBufferProgress(playbackState: Int, progress: Int) {
        when (playbackState) {
            Player.STATE_BUFFERING, Player.STATE_READY -> {
                progressBar.secondaryProgress = progress
            }

            else -> { }
        }
    }

    private fun updateButtonStates(playbackState: Int) {
        val isPlaying = playerViewModel.uiState.value.isPlaying
        val waiting = playbackState == Player.STATE_BUFFERING &&
            playerViewModel.uiState.value.playWhenReady
        motion?.setPlaying(isPlaying || waiting)
        complex?.setPlaying(isPlaying)
        when (playbackState) {
            Player.STATE_READY -> {
                pauseButton.isVisible = isPlaying
                playButton.isVisible = !isPlaying
            }

            Player.STATE_BUFFERING -> {
                pauseButton.isVisible = waiting
                playButton.isVisible = !waiting
            }

            else -> {
                pauseButton.isVisible = false
                playButton.isVisible = true
            }
        }
    }

    private fun seek(forward: Boolean) {
        if (forward) playerViewModel.seekForward() else playerViewModel.seekBack()
        val step = Settings.seekInterval.toLong()
        complex?.spin?.skip(if (forward) step else -step)
    }

    /** A finger beside the controls: down pulls the player away, up opens the queue. */
    private fun onSwipe(event: MotionEvent): Boolean =
        pull?.onTouch(event) == true || gestureScanner.onTouchEvent(event)

    override fun onDown(me: MotionEvent): Boolean = false

    @Suppress("ReturnCount")
    override fun onFling(
        e1: MotionEvent?,
        e2: MotionEvent,
        velocityX: Float,
        velocityY: Float
    ): Boolean {
        val e1Y = e1?.y ?: 0F
        val e2Y = e2.y
        val absY = abs(velocityY)

        // Left/right swipes belong to CoverPager, those down to PlayerPull.

        // Mostly sideways: not meant for these.
        if (absY < abs(velocityX)) return false

        // Up: open the queue
        if (e1Y - e2Y > swipeDistance && absY > swipeVelocity) {
            if (playlistFlipper.displayedChild == 0) toggleFullScreenAlbumArt()
            return true
        }
        return false
    }

    override fun onLongPress(e: MotionEvent) {}
    override fun onScroll(
        e1: MotionEvent?,
        e2: MotionEvent,
        distanceX: Float,
        distanceY: Float
    ): Boolean = false

    override fun onShowPress(e: MotionEvent) {}
    override fun onSingleTapUp(e: MotionEvent): Boolean = false

    private fun updateSongRatingDisplay() {
        val rating = currentSong?.userRating ?: 0
        val isHeartSet = currentSong?.starred ?: false

        fiveStar1ImageView.setImageDrawable(getStarForRating(rating, 0))
        fiveStar2ImageView.setImageDrawable(getStarForRating(rating, 1))
        fiveStar3ImageView.setImageDrawable(getStarForRating(rating, 2))
        fiveStar4ImageView.setImageDrawable(getStarForRating(rating, 3))
        fiveStar5ImageView.setImageDrawable(getStarForRating(rating, 4))

        if (isHeartSet) {
            heartRatingImageView.setImageDrawable(fullHeartDrawable)
        } else {
            heartRatingImageView.setImageDrawable(hollowHeartDrawable)
        }
        tasteButtons?.show()
        markStage()
    }

    private fun getStarForRating(rating: Int, position: Int): Drawable =
        if (rating > position) fullStarDrawable else hollowStarDrawable

    private fun setSongRating(rating: Int) {
        if (currentSong == null) return
        currentSong?.userRating = rating
        updateSongRatingDisplay()

        UltrasonicBus.publishRatingSubmitted(
            RatingUpdate(
                currentSong!!.id,
                StarRating(5, rating.toFloat()),
                track = currentSong
            )
        )
    }

    private fun setSongHeartRating() {
        if (currentSong == null) return
        currentSong?.starred = !(currentSong?.starred ?: true)
        updateSongRatingDisplay()

        UltrasonicBus.publishRatingSubmitted(
            RatingUpdate(
                currentSong!!.id,
                HeartRating(currentSong?.starred ?: false),
                track = currentSong
            )
        )
    }

    @Suppress("DEPRECATION")
    private fun restorePlaylistSelectionState(savedInstanceState: Bundle?) {
        savedInstanceState ?: return
        pendingTrackForPlaylist = savedInstanceState.getSerializable("pendingTrack") as? Track
        @Suppress("UNCHECKED_CAST")
        val saved = savedInstanceState.getSerializable("pendingPlaylists") as? ArrayList<Playlist>
        pendingPlaylists = saved ?: emptyList()
    }

    private fun setupPlaylistSelectionListener() {
        childFragmentManager.setFragmentResultListener(
            ItemSelectionDialogFragment.REQUEST_KEY,
            viewLifecycleOwner
        ) { _, bundle ->
            if (bundle.getBoolean(ItemSelectionDialogFragment.RESULT_CANCELLED)) {
                return@setFragmentResultListener
            }
            val index = bundle.getInt(ItemSelectionDialogFragment.RESULT_SELECTED_INDEX, -1)
            val playlist = pendingPlaylists.getOrNull(index) ?: return@setFragmentResultListener
            val track = pendingTrackForPlaylist ?: return@setFragmentResultListener
            viewLifecycleOwner.lifecycleScope.launch {
                try {
                    withContext(Dispatchers.IO) {
                        musicServiceFactory
                            .getMusicService()
                            .addSongToPlaylist(playlist.id, track.id)
                    }
                    toast(R.string.download_add_to_playlist_success)
                } catch (all: Exception) {
                    Timber.e(all)
                    toast(R.string.download_add_to_playlist_error)
                }
            }
        }
    }

    private fun showAddToPlaylistDialog(track: Track) {
        viewLifecycleOwner.lifecycleScope.launch {
            val playlists = try {
                withContext(Dispatchers.IO) {
                    musicServiceFactory.getMusicService().getPlaylists(false)
                }
            } catch (all: Exception) {
                Timber.e(all)
                toast(R.string.download_load_playlists_error)
                return@launch
            }
            if (playlists.isEmpty()) {
                toast(R.string.select_playlist_empty)
                return@launch
            }
            pendingPlaylists = playlists
            pendingTrackForPlaylist = track
            val names = playlists.map { it.name }.toTypedArray()
            val tag = ItemSelectionDialogFragment.TAG
            if (childFragmentManager.findFragmentByTag(tag) == null) {
                ItemSelectionDialogFragment.create(R.string.download_add_to_playlist, names)
                    .show(childFragmentManager, ItemSelectionDialogFragment.TAG)
            }
        }
    }

    @SuppressLint("InflateParams")
    private fun showSavePlaylistDialog() {
        val layout = LayoutInflater.from(this.context)
            .inflate(R.layout.save_playlist, null)

        playlistNameView = layout.findViewById(R.id.save_playlist_name)

        val builder = ConfirmationDialog.Builder(requireContext())
        builder.setTitle(R.string.download_playlist_title)
        builder.setMessage(R.string.download_playlist_name)

        builder.setPositiveButton(R.string.common_save) { _, _ ->
            savePlaylistInBackground(
                playlistNameView.text.toString()
            )
        }

        builder.setNegativeButton(R.string.common_cancel) { dialog, _ -> dialog.cancel() }
        builder.setView(layout)
        builder.setCancelable(true)
        val dialog = builder.create()
        val playlistName = playerViewModel.suggestedPlaylistName
        if (playlistName != null) {
            playlistNameView.setText(playlistName)
        } else {
            val dateFormat: DateFormat = SimpleDateFormat("yyyy-MM-dd", Locale.getDefault())
            playlistNameView.setText(dateFormat.format(Date()))
        }
        dialog.show()
    }

    companion object {
        private const val COVER_TRIES = 4
        private const val COVER_RETRY_MS = 3_000L
        private const val WAVE_WAIT_MS = 1_500L
        private const val LOOK_PX = 512
        private const val MS_PER_SECOND = 1_000
        private const val DISABLED = 0.38f

        private const val PERCENTAGE_OF_SCREEN_FOR_SWIPE = 5
        private const val ALPHA_FULL = 1f
        private const val ALPHA_HALF = 0.5f
        private const val ALPHA_DEACTIVATED = 0.4f
        private const val GLIDE_MS = 300L
        private const val ICON_SIZE = 32
    }
}
