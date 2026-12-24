package org.moire.ultrasonic.adapters

import android.graphics.Color
import android.graphics.drawable.Drawable
import android.graphics.drawable.LayerDrawable
import android.os.Build
import android.view.MenuInflater
import android.view.View
import android.view.ViewStub
import android.widget.Checkable
import android.widget.CheckedTextView
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.PopupMenu
import android.widget.TextView
import androidx.core.content.ContextCompat
import androidx.core.content.res.ResourcesCompat
import androidx.core.graphics.ColorUtils
import androidx.core.view.isGone
import androidx.core.view.isVisible
import androidx.lifecycle.MutableLiveData
import androidx.lifecycle.Observer
import androidx.media3.common.HeartRating
import androidx.media3.common.StarRating
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.color.MaterialColors
import com.google.android.material.progressindicator.CircularProgressIndicator
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.collect
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.java.KoinJavaComponent
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.data.RatingUpdate
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.DownloadState
import org.moire.ultrasonic.service.MixReason
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.PlaybackSnapshot
import org.moire.ultrasonic.service.SongMixer
import org.moire.ultrasonic.service.UltrasonicBus
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.CoroutinePatterns
import org.moire.ultrasonic.util.CoverColor
import org.moire.ultrasonic.util.FileUtil
import org.moire.ultrasonic.util.FormatUtil
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.ThemeSettings
import org.moire.ultrasonic.util.UiMode
import org.moire.ultrasonic.util.UiModes
import org.moire.ultrasonic.util.UiUtil.themeColor
import org.moire.ultrasonic.util.ViewSettings
import org.moire.ultrasonic.view.PlayingBars

const val INDICATOR_THICKNESS_INDEFINITE = 5
const val INDICATOR_THICKNESS_DEFINITE = 10

// A little above the 40dp row thumbnail, so it stays sharp on dense screens.
private const val THUMBNAIL_DECODE_DP = 48
private const val CURRENT_ROW_ALPHA = 0x18
private const val BARS_DP = 20

/**
 * Used to display songs and videos in a `ListView`.
 */
class TrackViewHolder(
    val view: View,
    private val playback: PlaybackRepository,
    private val activeServerProvider: ActiveServerProvider,
    private val downloadManager: DownloadManager
) : RecyclerView.ViewHolder(view),
    Checkable {

    // Each recycled ViewHolder gets a fresh scope; the previous one is cancelled in
    // dispose() instead of leaking idle scopes forever.
    private var scope: CoroutineScope = CoroutinePatterns.loggingScope(Dispatchers.IO)

    companion object {
        private const val NO_NUMBER = "\u2013"
        val COLOR_NEUTRAL = com.google.android.material.R.attr.colorSurfaceContainerHighest
    }

    var entry: Track? = null
        private set
    private var songLayout: LinearLayout = view.findViewById(R.id.song_layout)

    var check: CheckedTextView = view.findViewById(R.id.song_check)
    var drag: ImageView = view.findViewById(R.id.song_drag)
    var observableChecked = MutableLiveData(false)

    private var star: ImageView = view.findViewById(R.id.song_star)
    private var track: TextView = view.findViewById(R.id.song_track)
    private val number: TextView? = view.findViewById(R.id.song_number)
    private var title: TextView = view.findViewById(R.id.song_title)
    private var artist: TextView = view.findViewById(R.id.song_artist)
    private var duration: TextView = view.findViewById(R.id.song_duration)
    private var source: TextView = view.findViewById(R.id.song_source)
    private var statusImage: ImageView = view.findViewById(R.id.song_status_image)
    private val progressStub: ViewStub = view.findViewById(R.id.song_status_progress_stub)

    // Null until the row first shows a download in progress: see [progress].
    private var progressIndicator: CircularProgressIndicator? = null

    private fun progress(): CircularProgressIndicator = progressIndicator
        ?: (progressStub.inflate() as CircularProgressIndicator).also {
            it.max = 100
            progressIndicator = it
        }

    /** The selection observer this row added to the adapter, so a rebind can replace it. */
    var selectionObserver: Observer<Int>? = null

    private var ratingShown = false
    private var shownRating: Int? = null
    private var shownStarred = false

    private var isMaximized = false
    private var cachedStatus = DownloadState.UNKNOWN
    private var isPlayingCached = false

    private var busSubscription: Job? = null
    private var ratingSubscription: Job? = null
    private var playbackSubscription: Job? = null

    private var cover: ImageView = view.findViewById(R.id.song_cover)
    private var tintJob: Job? = null
    private var barsJob: Job? = null
    private var isInQueue = false
    private var badgeJob: Job? = null
    private val phoneCopies by lazy {
        KoinJavaComponent.get<PhoneCopies>(PhoneCopies::class.java)
    }
    private val mixer by lazy { KoinJavaComponent.get<SongMixer>(SongMixer::class.java) }
    private val imageLoaderProvider by lazy {
        KoinJavaComponent.get<ImageLoaderProvider>(ImageLoaderProvider::class.java)
    }

    /**
     * Tags tracks that live on this device, alone or as a second version of the server's song;
     * tracks only on the server are the default, so no tag.
     */
    private fun bindSourceBadge(song: Track) {
        val local = isSdTrackId(song.id)
        if (local) source.setText(R.string.track_source_local)
        // Offline, every song is on the phone.
        source.isVisible = local && !song.isVideo && !activeServerProvider.isOffline()
        if (local || song.isVideo) return
        badgeJob = scope.launch {
            if (phoneCopies.copy(PhoneCopies.keyOf(song)) == null) return@launch
            withContext(Dispatchers.Main) {
                source.setText(R.string.track_source_both)
                source.isVisible = true
            }
        }
    }

    /** The player's queue always has covers; elsewhere they are a setting. */
    private fun bindCover(song: Track, always: Boolean, never: Boolean) {
        val showCover = !never && (always || ViewSettings.songCovers) && !song.isVideo
        cover.isVisible = showCover
        if (showCover) {
            // The thumbnail is 48dp: decode it at that size, not at the 200dp default.
            imageLoaderProvider.getImageLoader().loadImage(
                cover,
                song,
                false,
                0,
                decodeCap = (THUMBNAIL_DECODE_DP * view.resources.displayMetrics.density).toInt()
            )
        } else {
            cover.setImageDrawable(null)
        }
        if (isPlayingCached) tintPlayIcon(song)
    }

    private fun markWhilePlaying(song: Track, inQueue: Boolean) {
        isInQueue = inQueue
        playbackSubscription = scope.launch(Dispatchers.Main) {
            playback.snapshot.collect {
                // A list has its own order: the song that plays is marked wherever it stands.
                setPlayIcon(
                    if (inQueue) {
                        it.isCurrentTrackAt(bindingAdapterPosition, song.id, usePlayOrder = true)
                    } else {
                        it.currentMediaItem?.mediaId == song.id
                    }
                )
                barsJob?.cancel()
                if (isPlayingCached) barsJob = bars?.follow(scope, it.isPlaying)
            }
        }
    }

    @Suppress("ComplexMethod")
    fun setSong(
        song: Track,
        checkable: Boolean,
        draggable: Boolean,
        isSelected: Boolean = false,
        showPlayingInPlayOrder: Boolean = false,
        numbered: Boolean = false
    ) {
        val songChanged = entry?.id != song.id
        entry = song

        if (songChanged) {
            // A recycled holder may still display the download state of the previously
            // bound song; reset it, so the new song never flashes a stale percentage.
            cachedStatus = DownloadState.UNKNOWN
            progressIndicator?.progress = 0
        }

        // Create new Jobs for the new Subscriptions
        cancelSubscriptions()
        bindCover(song, always = showPlayingInPlayOrder, never = numbered)
        number?.isVisible = numbered
        showNumber()
        markWhilePlaying(song, inQueue = showPlayingInPlayOrder)

        busSubscription = scope.launch(Dispatchers.Main) {
            UltrasonicBus.trackDownloadState.collect {
                if (it.id != song.id) return@collect
                updateStatus(it.state, it.progress)
            }
        }

        // Listen for rating updates
        ratingSubscription = scope.launch(Dispatchers.Main) {
            UltrasonicBus.ratingPublished.collect {
                // Ignore updates which are not for the current song
                if (it.id != song.id) return@collect

                if (it.rating is HeartRating) {
                    updateRatingDisplay(song.userRating, it.rating.isHeart)
                } else if (it.rating is StarRating) {
                    updateRatingDisplay(it.rating.starRating.toInt(), song.starred)
                }
            }
        }

        val entryDescription = FormatUtil.readableEntryDescription(song)

        // An album page says the year at its top; the queue is about what comes next.
        val year = song.year.takeUnless { numbered || showPlayingInPlayOrder }
        val why = mixer.takeIf { showPlayingInPlayOrder }?.why(song.id).orEmpty()
        artist.text = SongText.line(
            // The reason needs the room of the file's details.
            if (why.isEmpty()) entryDescription.artist else SongText.artists(song.artist),
            SongText.year(year),
            MixReason.say(view.resources, why)
        )
        title.text = entryDescription.title
        duration.text = entryDescription.duration
        bindSourceBadge(song)

        val withNumber = Settings.shouldShowTrackNumber && !numbered && (song.track ?: 0) > 0
        track.isVisible = withNumber
        if (withNumber) track.text = entryDescription.trackNumber

        val checkValue = (checkable && !song.isVideo)
        if (check.isVisible != checkValue) check.isVisible = checkValue
        if (checkValue) initChecked(isSelected)
        if (drag.isVisible != draggable) drag.isVisible = draggable

        if (activeServerProvider.isOffline()) {
            star.isGone = true
        } else {
            setupRating(song)
        }

        // Instead of blocking the UI thread while looking up the current state,
        // the request is made on an IO thread; see queryDownloadState.
        queryDownloadState(song)

        if (song.isVideo) {
            artist.isGone = true
            progressIndicator?.isGone = true
        }
    }

    /**
     * Looks up the current download state of the bound song on an IO thread.
     *
     * The result is applied directly to this row on the main thread: delivering it
     * only through the bus is racy, because the [trackDownloadState] collector in
     * [setSong] subscribes on the main looper and the event may be emitted (and
     * dropped) before that subscription is active. The bus publish keeps other
     * listeners in sync.
     */
    private fun queryDownloadState(song: Track) {
        scope.launch {
            val state = downloadManager.getDownloadState(song)
            // Include the last known progress: with parallel downloads rows are rebound
            // whenever another download starts or finishes, and without it the circle
            // would flash zero (or a stale value) until the next progress event.
            val progress = downloadManager.getDownloadProgress(song)
            withContext(Dispatchers.Main) {
                if (entry === song) updateStatus(state, progress)
            }
            UltrasonicBus.publishTrackDownloadState(
                UltrasonicBus.TrackDownloadState(song.id, state, progress)
            )
        }
    }

    // This is called when the Holder is recycled and receives a new Song
    private fun cancelSubscriptions() {
        busSubscription?.cancel()
        ratingSubscription?.cancel()
        playbackSubscription?.cancel()
        tintJob?.cancel()
        barsJob?.cancel()
        badgeJob?.cancel()
    }

    fun dispose() {
        cancelSubscriptions()
        scope.cancel()
        scope = CoroutinePatterns.loggingScope(Dispatchers.IO)
    }

    /** Complex mode has moving bars in place of the icon. */
    private val bars: PlayingBars? by lazy {
        if (UiModes.current != UiMode.COMPLEX) return@lazy null
        PlayingBars(
            (BARS_DP * view.resources.displayMetrics.density).toInt(),
            view.context.themeColor(com.google.android.material.R.attr.colorOnSurface)
        )
    }

    private val playingIcon: Drawable by lazy {
        bars ?: ContextCompat.getDrawable(view.context, R.drawable.ic_stat_play)!!.mutate()
    }

    /** On an album page the bars take the place of the number. */
    private fun showNumber() {
        val label = number ?: return
        val marked = isPlayingCached && label.isVisible && bars != null
        label.foreground = if (marked) bars else null
        label.text = if (marked) {
            ""
        } else {
            entry?.track?.takeIf { it > 0 }?.toString() ?: NO_NUMBER
        }
    }

    @Suppress("MagicNumber")
    private fun setPlayIcon(isPlaying: Boolean) {
        if (isPlaying && !isPlayingCached) {
            isPlayingCached = true
            showNumber()
            title.setCompoundDrawablesWithIntrinsicBounds(
                playingIcon.takeUnless { number?.foreground === it },
                null,
                null,
                null
            )
            // Flat and see-through: the player's coloured page is behind some rows.
            val text = MaterialColors.getColor(
                view,
                com.google.android.material.R.attr.colorOnSurface
            )
            songLayout.setBackgroundColor(ColorUtils.setAlphaComponent(text, CURRENT_ROW_ALPHA))
            entry?.let(::tintPlayIcon)
        } else if (!isPlaying && isPlayingCached) {
            isPlayingCached = false
            tintJob?.cancel()
            bars?.moves = false
            showNumber()
            title.setTextColor(
                view.context.themeColor(com.google.android.material.R.attr.colorOnSurface)
            )
            title.setCompoundDrawablesWithIntrinsicBounds(
                0,
                0,
                0,
                0
            )
            songLayout.setBackgroundColor(Color.TRANSPARENT)
        }
    }

    /**
     * The current row's play icon takes the cover colour, kept at 3:1 contrast against the row
     * (same rule as the player). With cover colours off, or no cover, it keeps the theme colour.
     */
    private fun tintPlayIcon(song: Track) {
        tintJob?.cancel()
        playingIcon.setTintList(null)
        if (!ThemeSettings.coverColours || song.isVideo) return
        tintJob = scope.launch(Dispatchers.Main) {
            val cover = runCatching {
                val image = imageLoaderProvider.getImageLoader()
                    .getImage(song, large = false, CoverColor.READ_PX).await()
                CoverColor.dominant(image)
            }.getOrNull() ?: return@launch
            if (!isPlayingCached || entry?.id != song.id) return@launch
            val accent = CoverColor.accent(
                MaterialColors.getColor(view, COLOR_NEUTRAL),
                MaterialColors.getColor(view, com.google.android.material.R.attr.colorOnSurface),
                cover,
                if (bars == null) CoverColor.MIN_CONTRAST else CoverColor.TEXT_CONTRAST
            )
            playingIcon.setTint(accent)
            title.invalidate()
            // The player's queue lies on the cover's colour already.
            if (bars == null || isInQueue) return@launch
            title.setTextColor(accent)
            songLayout.setBackgroundColor(
                ColorUtils.setAlphaComponent(accent, CURRENT_ROW_ALPHA)
            )
        }
    }
    private fun setupRating(track: Track) {
        star.isVisible = true
        updateRatingDisplay(track.userRating, track.starred)

        star.setOnClickListener { toggleHeart(track) }
        star.setOnLongClickListener { view -> showRatingPopup(view, track) }
    }

    private fun toggleHeart(track: Track) {
        track.starred = !track.starred
        updateRatingDisplay(track.userRating, track.starred)
        UltrasonicBus.publishRatingSubmitted(
            RatingUpdate(track.id, HeartRating(track.starred), track = track)
        )
    }

    @Suppress("MagicNumber")
    private fun showRatingPopup(view: View, track: Track): Boolean {
        val popup = PopupMenu(view.context, view)
        val inflater: MenuInflater = popup.menuInflater
        inflater.inflate(R.menu.rating, popup.menu)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) popup.setForceShowIcon(true)

        popup.setOnMenuItemClickListener {
            val rating = when (it.itemId) {
                R.id.popup_rate_1 -> 1
                R.id.popup_rate_2 -> 2
                R.id.popup_rate_3 -> 3
                R.id.popup_rate_4 -> 4
                R.id.popup_rate_5 -> 5
                else -> 0
            }
            track.userRating = rating
            updateRatingDisplay(track.userRating, track.starred)
            UltrasonicBus.publishRatingSubmitted(
                RatingUpdate(track.id, StarRating(5, rating.toFloat()), track = track)
            )
            true
        }
        popup.show()
        return true
    }

    @Suppress("MagicNumber")
    private fun updateRatingDisplay(rating: Int?, starred: Boolean) {
        // A recycled row often shows the same rating again: skip rebuilding the drawables.
        if (ratingShown && shownRating == rating && shownStarred == starred) return
        ratingShown = true
        shownRating = rating
        shownStarred = starred

        val ratingDrawable = when (rating) {
            1 -> R.drawable.rating_star_1

            2 -> R.drawable.rating_star_2

            3 -> R.drawable.rating_star_3

            4 -> R.drawable.rating_star_4

            5 -> R.drawable.rating_star_5

            else -> {
                R.drawable.rating_star_0
            }
        }

        val layers = if (starred) {
            arrayOf(
                ResourcesCompat.getDrawable(view.resources, ratingDrawable, null)!!,
                ResourcesCompat.getDrawable(
                    view.resources,
                    R.drawable.rating_heart_mini_overlay,
                    null
                )!!
            )
        } else {
            arrayOf(
                ResourcesCompat.getDrawable(view.resources, ratingDrawable, null)!!
            )
        }

        val ratingDisplay = LayerDrawable(layers)
        ratingDisplay.getDrawable(0).setTint(
            view.context.themeColor(com.google.android.material.R.attr.colorOnBackground)
        )
        if (starred) {
            ratingDisplay.getDrawable(1).setTint(
                view.context.themeColor(com.google.android.material.R.attr.colorTertiary)
            )
        }

        star.setImageDrawable(ratingDisplay)
        star.tintStar(starred || (rating ?: 0) > 0)
    }

    private fun updateStatus(status: DownloadState, progress: Int?) {
        // Only definite progress values may move the indicator: state-only updates
        // (progress == null) must not reset the displayed percentage, otherwise the
        // circle flickers between values while the track keeps downloading.
        if (progress != null) progressIndicator?.progress = progress

        if (status == cachedStatus) return
        cachedStatus = status

        when (status) {
            DownloadState.DONE -> {
                showStatusImage(R.drawable.ic_downloaded)
            }

            DownloadState.PINNED -> {
                showStatusImage(R.drawable.ic_menu_pin)
            }

            DownloadState.FAILED -> {
                showStatusImage(R.drawable.ic_baseline_error)
            }

            DownloadState.DOWNLOADING -> {
                showProgress(progress)
            }

            DownloadState.RETRYING,
            DownloadState.QUEUED
            -> {
                showIndefiniteProgress()
            }

            else -> {
                // This handles CANCELLED too.
                // Usually it means no error, just that the track wasn't downloaded
                showStatusImage(null)
            }
        }
    }

    private fun showStatusImage(image: Int?) {
        progressIndicator?.isGone = true
        statusImage.isVisible = true
        if (image != null) {
            statusImage.setImageResource(image)
        } else {
            statusImage.setImageDrawable(null)
        }
    }

    private fun showIndefiniteProgress() {
        statusImage.isGone = true
        val indicator = progress()
        indicator.isVisible = true
        indicator.isIndeterminate = true
        indicator.indicatorDirection =
            CircularProgressIndicator.INDICATOR_DIRECTION_COUNTERCLOCKWISE
        indicator.trackThickness = INDICATOR_THICKNESS_INDEFINITE
    }

    private fun showProgress(value: Int?) {
        statusImage.isGone = true
        val indicator = progress()
        indicator.isVisible = true
        indicator.isIndeterminate = false
        indicator.indicatorDirection = CircularProgressIndicator.INDICATOR_DIRECTION_CLOCKWISE
        indicator.trackThickness = INDICATOR_THICKNESS_DEFINITE
        if (value != null) indicator.progress = value
    }

    /*
     * Set the checked value and re-init the MutableLiveData.
     * If we would post a new value, there might be a short glitch where the track is shown with its
     * old selection status before the posted value has been processed.
     */
    private fun initChecked(newStatus: Boolean) {
        observableChecked = MutableLiveData(newStatus)
        check.isChecked = newStatus
    }

    /*
     * To be correct, this method doesn't directly set the checked status.
     * It only notifies the observable. If the selection tracker accepts the selection
     *  (might be false for Singular SelectionTrackers) then it will cause the actual modification.
     */
    override fun setChecked(newStatus: Boolean) {
        observableChecked.postValue(newStatus)
    }

    override fun isChecked(): Boolean = check.isChecked

    override fun toggle() {
        isChecked = isChecked
    }

    fun maximizeOrMinimize() {
        isMaximized = !isMaximized

        title.isSingleLine = !isMaximized
        artist.isSingleLine = !isMaximized
    }
}

internal fun PlaybackSnapshot.isCurrentTrackAt(
    displayedIndex: Int,
    mediaId: String,
    usePlayOrder: Boolean
): Boolean {
    val currentIndex = if (usePlayOrder) currentPlayOrderIndex else currentMediaItemIndex
    return currentMediaItem?.mediaId == mediaId && currentIndex == displayedIndex
}
