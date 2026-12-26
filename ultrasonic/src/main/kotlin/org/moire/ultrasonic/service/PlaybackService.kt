/*
 * PlaybackService.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import android.annotation.SuppressLint
import android.app.PendingIntent
import android.app.PendingIntent.FLAG_IMMUTABLE
import android.app.PendingIntent.FLAG_UPDATE_CURRENT
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.SharedPreferences
import android.media.AudioManager
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.app.TaskStackBuilder
import androidx.core.text.HtmlCompat
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.C.USAGE_MEDIA
import androidx.media3.common.HeartRating
import androidx.media3.common.MediaItem
import androidx.media3.common.PlaybackException
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.Player
import androidx.media3.common.Timeline
import androidx.media3.common.TrackSelectionParameters
import androidx.media3.common.Tracks
import androidx.media3.datasource.DataSource
import androidx.media3.datasource.ResolvingDataSource
import androidx.media3.datasource.okhttp.OkHttpDataSource
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.source.DefaultMediaSourceFactory
import androidx.media3.session.MediaLibraryService
import androidx.media3.session.MediaSession
import java.util.concurrent.atomic.AtomicBoolean
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.Credentials
import okhttp3.HttpUrl.Companion.toHttpUrl
import okhttp3.OkHttpClient
import org.koin.android.ext.android.get
import org.koin.core.component.KoinComponent
import org.koin.core.component.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.activity.MainActivity
import org.moire.ultrasonic.api.subsonic.allowSelfSignedCertificates
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.audiofx.EqualizerController
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.CachedDataSource
import org.moire.ultrasonic.data.LibraryAccessState
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.trackKey
import org.moire.ultrasonic.discs.DiscPlayer
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.imageloader.ArtworkBitmapLoader
import org.moire.ultrasonic.provider.UltrasonicAppWidgetProvider
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.RatingManager
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.Constants
import org.moire.ultrasonic.util.CoroutinePatterns
import org.moire.ultrasonic.util.CoverColor
import org.moire.ultrasonic.util.HardwarePlayback
import org.moire.ultrasonic.util.IconColour
import org.moire.ultrasonic.util.NotificationUtil
import org.moire.ultrasonic.util.NotificationUtil.stopForegroundRemoveNotification
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.Storage
import org.moire.ultrasonic.util.Util
import org.moire.ultrasonic.util.toMediaItem
import org.moire.ultrasonic.util.toTrack
import timber.log.Timber

private const val BOOKMARK_INTERVAL_MS = 30_000L
private const val GAPLESS_PRELOAD_US = 10_000_000L
private const val FADE_STEP_MS = 100L
private const val IDLE_STEP_MS = 1000L
private const val VOLUME_LOG_STEP = 0.1f
private const val CACHE_WAIT_MS = 1_000L

@SuppressLint("UnsafeOptInUsageError")
@Suppress("TooManyFunctions", "LargeClass") // Service lifecycle and Player.Listener callbacks
class PlaybackService :
    MediaLibraryService(),
    KoinComponent,
    CoroutineScope by CoroutinePatterns.loggingScope(Dispatchers.IO) {
    private lateinit var player: Player
    private lateinit var mediaLibrarySession: MediaLibrarySession
    private var equalizer: EqualizerController? = null
    private val activeServerProvider: ActiveServerProvider by inject()
    private val downloadManager: DownloadManager by inject()
    private val musicServiceFactory: MusicServiceFactory by inject()
    private val playbackStateSerializer: PlaybackStateSerializer by inject()
    private val phoneCopies: PhoneCopies by inject()
    private val ratingManager: RatingManager by inject()
    private val imageLoaderProvider: ImageLoaderProvider by inject()

    private lateinit var librarySessionCallback: MediaLibrarySessionCallback
    private lateinit var playbackStateStore: PlaybackStateStore
    private var headsetReceiver: BroadcastReceiver? = null
    private val scrobbler: Scrobbler by inject()
    private val discPlayer: DiscPlayer by inject()
    private val playHistory: PlayHistory by inject()
    private val radioStarter: RadioStarter by inject()
    private val carLibrary: CarLibrary by inject()
    private val sharedQueue: SharedQueue by inject()
    private val disctop: FromDisctop by inject()
    private val taste: Taste by inject()
    private val queueSharer = QueueSharer(
        this,
        player = { player.takeIf { isStarted && actualBackend == PlaybackBackend.LOCAL } },
        save = { sharedQueue.save(it) }
    )
    private val widgetFeed by lazy {
        WidgetFeed(this, this, get()) { player.takeIf { isStarted } }
    }

    // Held here: the settings keep only a weak hold on it.
    private var lockButtonChoice: SharedPreferences.OnSharedPreferenceChangeListener? = null
    private var keepPlayingJob: Job? = null
    private var previousMediaItem: MediaItem? = null
    private var lastAccessState: LibraryAccessState? = null
    private var backendSwitchGeneration = 0L

    private var accessStateSubscription: Job? = null
    private var bookmarkJob: Job? = null

    // Recovery state for failed playback items (see recoverFromPlaybackError).
    private val mainHandler = Handler(Looper.getMainLooper())
    private val failureTracker = PlaybackFailureTracker()
    private val playbackLoadErrorPolicy = PlaybackLoadErrorPolicy()
    private val startupLogger = PlaybackStartupLogger()
    private val probeInFlight = AtomicBoolean(false)
    private var pendingRecovery: Runnable? = null

    private var isStarted = false

    // The player volume is the product of three independent factors: ReplayGain, the sleep
    // timer's fade-out and the fade between albums.
    private var replayGainBase = 1f
    private var sleepFade = 1f
    private var crossFade = 1f
    private var fadeInPending = false

    /** The transition by which the current song was entered, until it has faded in. */
    private var entering: MadeTransition? = null
    private var sleepHeld = false
    private var fadeJob: Job? = null
    private var sleepWatch: Job? = null

    // The playback backend that is currently attached to the session; null until the
    // session and player have been initialized. Instance state on purpose: external
    // consumers observe the backend through the PlaybackRepository snapshot instead.
    private var actualBackend: PlaybackBackend? = null

    override fun onCreate() {
        Timber.i("onCreate called")
        super.onCreate()

        // Keep the media notification (and with it the foreground service) whenever the
        // queue is non-empty, even while the player sits in STATE_IDLE. The media3
        // default (AFTER_STOP_OR_ERROR) re-hides the notification for a queue that was
        // restored but not prepared yet, so a service restart after a fatal error could
        // leave playback dead with no notification and no way back into the player.
        // A visible notification for a stopped player lets the user resume or dismiss
        // it instead of silently losing playback (issue 1313).
        setShowNotificationForIdlePlayer(SHOW_NOTIFICATION_FOR_IDLE_PLAYER_ALWAYS)

        initializeSessionAndPlayer()
        setListener(MediaSessionServiceListener())
        setMediaNotificationProvider(LockButtonNotification(this))
        followLockButtons()
        widgetFeed.start()
        // Send scrobbles that an earlier offline session left in the queue.
        scrobbler.retryQueued()
        disctop.refresh()
        // A started or cancelled sleep timer wakes the fade loop. "End of track" makes the
        // player pause at the end of the current song instead of starting the next one.
        sleepWatch = launch(Dispatchers.Main) {
            SleepTimer.shared.state.collect {
                (player as? ExoPlayer)?.pauseAtEndOfMediaItems = SleepTimer.shared.stopsAtTrackEnd
                ensureFadeLoop()
            }
        }
        launch(Dispatchers.Main) {
            HardwarePlayback.states.collect { updateOffload() }
        }
        launch(Dispatchers.Main) {
            val practice = PracticePlayer({ player }, ::updateOffload)
            Practice.state.collect(practice::apply)
        }
    }

    /** Hearts, likes and the choice of buttons can change anywhere in the app. */
    private fun followLockButtons() {
        launch(Dispatchers.Main) {
            UltrasonicBus.ratingPublished.collect {
                val rating = it.rating as? HeartRating ?: return@collect
                if (it.success != true || it.id != player.currentMediaItem?.mediaId) return@collect
                updateCustomHeartButton(rating.isHeart)
                UltrasonicAppWidgetProvider.notifyHeart(applicationContext, rating.isHeart)
            }
        }
        launch(Dispatchers.Main) {
            taste.book.drop(1).collect { librarySessionCallback.updateMarks(mediaLibrarySession) }
        }
        lockButtonChoice = SharedPreferences.OnSharedPreferenceChangeListener { _, key ->
            if (key == LockButtonSettings.KEY_LEFT || key == LockButtonSettings.KEY_RIGHT) {
                librarySessionCallback.updateMarks(mediaLibrarySession)
            }
        }.also(Settings.preferences::registerOnSharedPreferenceChangeListener)
    }

    private fun getWakeModeFlag(): Int =
        if (activeServerProvider.isOffline()) C.WAKE_MODE_LOCAL else C.WAKE_MODE_NETWORK

    override fun onDestroy() {
        Timber.i("onDestroy called")
        Practice.close()
        if (isStarted) releasePlayerAndSession()
        super.onDestroy()
    }

    override fun onGetSession(controllerInfo: MediaSession.ControllerInfo): MediaLibrarySession =
        mediaLibrarySession

    override fun onTaskRemoved(rootIntent: Intent?) {
        // Android closes the app for a new icon; that is no reason for silence.
        if (IconColour.closed(this, rootIntent)) return
        Timber.i("Stopping the playback because we were swiped away")
        if (isStarted) releasePlayerAndSession()
        super.onTaskRemoved(rootIntent)
    }

    private fun releasePlayerAndSession() {
        Timber.i("Releasing player and session")
        stopPeriodicBookmarkSave()
        playHistory.onTrackChanged(null, playing = false)
        queueSharer.close()
        widgetFeed.stop()
        lockButtonChoice?.let(Settings.preferences::unregisterOnSharedPreferenceChangeListener)
        fadeJob?.cancel()
        sleepWatch?.cancel()
        SleepTimer.shared.cancel()
        cancel()
        cancelPendingRecovery()
        backendSwitchGeneration++
        playbackStateStore.close(player)
        headsetReceiver?.let(::unregisterReceiver)
        headsetReceiver = null
        player.removeListener(listener)
        releaseEqualizer()
        player.release()
        mediaLibrarySession.release()
        accessStateSubscription?.cancel()
        isStarted = false
        stopForegroundRemoveNotification()
        stopSelf()
    }

    private val resolver: ResolvingDataSource.Resolver = ResolvingDataSource.Resolver {
        val components = it.uri.toString().split('|')
        val id = components[0]
        val bitrate = components[1].toInt()
        val uri = musicServiceFactory.getMusicService().getStreamUrl(id, bitrate, null)!!

        val headers = HashMap<String, String>()
        val httpUrl = uri.toHttpUrl()
        if (httpUrl.username.isNotEmpty() &&
            httpUrl.password.isNotEmpty()
        ) {
            headers["Authorization"] =
                Credentials.basic(
                    httpUrl.username,
                    httpUrl.password
                )
        }

        // Set request headers to:
        // 1. Remove icy-metadata headers set by media3 (for AirSonic to stream correctly)
        // 2. Add the Authorization header for streaming with HTTP basic auth to work
        it.buildUpon().setUri(uri).setHttpRequestHeaders(headers).build()
    }

    private fun initializeSessionAndPlayer() {
        if (isStarted) return

        val desiredBackend = if (!activeServerProvider.isOffline() &&
            activeServerProvider.getActiveServer().jukeboxByDefault
        ) {
            Timber.i("Jukebox enabled by default")
            PlaybackBackend.JUKEBOX
        } else {
            PlaybackBackend.LOCAL
        }

        player = createNewBackend(desiredBackend)
        playbackStateStore = PlaybackStateStore(playbackStateSerializer)

        actualBackend = desiredBackend

        // Create browser interface
        librarySessionCallback = MediaLibrarySessionCallback(
            activeServerProvider,
            musicServiceFactory,
            ratingManager,
            ::moveInPlayOrder,
            { (player as? QueueAwarePlayer)?.shuffleFromStart() },
            ::updateBackendFromController,
            ::shutdownFromController,
            playbackStateStore::playbackResumption,
            carLibrary,
            markOf = { taste.book.value.of(it) },
            toggleMark = taste::toggle
        )

        // This will need to use the AutoCalls
        mediaLibrarySession = MediaLibrarySession.Builder(this, player, librarySessionCallback)
            .setSessionActivity(getPendingIntentForContent())
            .setBitmapLoader(ArtworkBitmapLoader(imageLoaderProvider))
            .build()

        // Send custom layout to legacy session.
        mediaLibrarySession.setCustomLayout(librarySessionCallback.defaultCustomCommands)

        // Reacts to library access state transitions; see observeAccessState.
        accessStateSubscription = observeAccessState()

        player.addListener(listener)
        isStarted = true
        playbackStateStore.restore { player }
        registerHeadsetReceiver()
    }

    /**
     * Reacts to library access state transitions. The StateFlow delivers the current
     * state on collection; the first emission only records the baseline. Silent refreshes
     * (server property edits) and automatic transitions intentionally do not rework the
     * queue, see [AccessStateTransitions].
     */
    private fun observeAccessState(): Job = launch(Dispatchers.Main) {
        activeServerProvider.accessState.collect { state ->
            val previous = lastAccessState
            lastAccessState = state
            if (previous == null) return@collect

            if (state.selectedServerId != previous.selectedServerId) {
                downloadManager.requestStop()
            }

            val desiredBackend = if (!activeServerProvider.isOffline() &&
                activeServerProvider.getActiveServer().jukeboxByDefault
            ) {
                PlaybackBackend.JUKEBOX
            } else {
                PlaybackBackend.LOCAL
            }
            when (
                val reaction = AccessStateTransitions.reaction(
                    previous,
                    state,
                    desiredBackend
                )
            ) {
                is AccessStateTransitions.Reaction.SwitchQueue -> updateBackend(
                    desiredBackend,
                    retainDownloadsOnly = reaction.retainDownloadsOnly,
                    discardQueue = reaction.discardQueue,
                    pruneInPlace = reaction.pruneInPlace
                )

                AccessStateTransitions.Reaction.WakeModeOnly -> Unit
            }
            // Set the player wake mode
            (player as? QueueAwarePlayer)?.setWakeMode(getWakeModeFlag())
        }
    }

    private fun registerHeadsetReceiver() {
        headsetReceiver = object : BroadcastReceiver() {
            override fun onReceive(context: Context, intent: Intent) {
                if (isInitialStickyBroadcast) return
                if (actualBackend == PlaybackBackend.JUKEBOX) return
                when (intent.getIntExtra("state", -1)) {
                    0 -> player.pause()

                    1 -> if (Settings.resumePlayOnHeadphonePlug && !player.isPlaying) {
                        playbackStateStore.whenRestored {
                            player.prepare()
                            player.play()
                        }
                    }
                }
            }
        }.also {
            registerReceiver(it, IntentFilter(AudioManager.ACTION_HEADSET_PLUG))
        }
    }

    private fun shutdownFromController() {
        Handler(Looper.getMainLooper()).post {
            if (isStarted) releasePlayerAndSession()
        }
    }

    private fun updateBackendFromController(newBackend: PlaybackBackend) {
        player.pause()
        if (newBackend == PlaybackBackend.JUKEBOX) downloadManager.requestStop()
        updateBackend(
            newBackend,
            resumePlayback = false,
            retainDownloadsOnly = activeServerProvider.isOffline()
        )
    }

    private fun updateBackend(
        newBackend: PlaybackBackend,
        resumePlayback: Boolean? = null,
        retainDownloadsOnly: Boolean = activeServerProvider.isOffline(),
        discardQueue: Boolean = false,
        pruneInPlace: Boolean = false
    ) {
        Timber.i("Switching player backends")
        cancelPendingRecovery()
        failureTracker.onPlaybackRecovered()
        val switchGeneration = ++backendSwitchGeneration
        val currentIndex = player.currentMediaItemIndex.coerceAtLeast(0)
        val items = (0 until player.mediaItemCount).map(player::getMediaItemAt)
        if (discardQueue) {
            replaceBackend(newBackend, items, emptyList(), resumePlayback)
        } else if (retainDownloadsOnly) {
            // Room rejects main-thread queries and this method is normally called from the
            // main-thread access state observable. Snapshot the queue here, filter it on IO,
            // then return to the main thread for the Media3 operations.
            launch {
                val retention = computeRetention(items)
                withContext(Dispatchers.Main) {
                    if (switchGeneration != backendSwitchGeneration) return@withContext
                    if (items.isEmpty() && actualBackend == newBackend) {
                        actualBackend = newBackend
                        return@withContext
                    }
                    // A LOCAL-to-LOCAL offline transition does not need a player rebuild:
                    // editing the timeline in place keeps the current item playing without
                    // a gap. Anything else falls back to the full rebuild.
                    val canPruneInPlace = pruneInPlace &&
                        actualBackend == newBackend &&
                        newBackend == PlaybackBackend.LOCAL &&
                        player.mediaItemCount == items.size
                    if (canPruneInPlace) {
                        val plan = OfflineQueuePruner.plan(items, currentIndex, retention)
                        if (plan.currentRetained) {
                            applyPrune(plan)
                            actualBackend = newBackend
                            return@withContext
                        }
                    }
                    replaceBackend(newBackend, items, retention.filterNotNull(), resumePlayback)
                }
            }
        } else {
            replaceBackend(newBackend, items, items, resumePlayback)
        }
    }

    /**
     * Decides which queue entries survive a switch to the local catalog. Returns one entry
     * per input item: null when the item is not available offline, the original item when
     * it already points at a file that exists, and a rebuilt item pointing at the
     * catalog's exact local path otherwise.
     */
    private suspend fun computeRetention(items: List<MediaItem>): List<MediaItem?> {
        val catalog = activeServerProvider.offlineMetaDatabase.localMediaCatalogDao()
        return items.map { item ->
            val track = item.toTrack()
            // Songs on the phone itself never depend on a server or on a download.
            if (isSdTrackId(track.id)) return@map item
            val serverId = if (track.serverId > 0) {
                track.serverId
            } else {
                activeServerProvider.getSelectedServerId()
            }
            val downloaded = catalog.get(serverId, track.id)?.let { entry ->
                if (entry.complete && Storage.isPathExists(entry.localPath)) {
                    // Queue entries may still contain a path generated while online. Keep
                    // them untouched when it already resolves, rebuild them so
                    // CachedDataSource receives the catalog's exact path otherwise.
                    if (item.sourceUriPath() == entry.localPath) {
                        item
                    } else {
                        track.copy(path = entry.localPath).toMediaItem(item.mediaId)
                    }
                } else {
                    null
                }
            }
            downloaded ?: item.takeIf { phoneCopies.find(track) != null }
        }
    }

    /**
     * Applies the planner's edit to the live player. Removals never include the playing
     * item, so playback continues without interruption; replacements keep the position.
     */
    private fun applyPrune(plan: OfflineQueuePruner.Plan) {
        plan.removals.asReversed().forEach { range ->
            player.removeMediaItems(range.first, range.last + 1)
        }
        plan.replacements.forEach { (index, item) ->
            player.replaceMediaItem(index, item)
        }
    }

    // The third component of the playback URI ("id|bitrate|path") is the file path the
    // item was built with; CachedDataSource resolves it against the disk cache.
    private fun MediaItem.sourceUriPath(): String? =
        localConfiguration?.uri?.toString()?.split('|')?.getOrNull(2)

    private fun replaceBackend(
        newBackend: PlaybackBackend,
        items: List<MediaItem>,
        retainedItems: List<MediaItem>,
        resumePlayback: Boolean? = null
    ) {
        val currentIndex = player.currentMediaItemIndex.coerceAtLeast(0)
        val currentPosition = player.currentPosition
        val playWhenReady = resumePlayback ?: player.playWhenReady
        val repeatMode = player.repeatMode
        val shuffleMode = player.shuffleModeEnabled
        val shuffleOrder = (player as? QueueAwarePlayer)?.currentShuffleOrder()
        val speed = player.playbackParameters

        // Remove old listeners
        player.removeListener(listener)
        releaseEqualizer()
        player.release()

        player = createNewBackend(newBackend)
        (player as? ExoPlayer)?.pauseAtEndOfMediaItems = SleepTimer.shared.stopsAtTrackEnd

        // Add fresh listeners
        player.addListener(listener)
        if (newBackend == PlaybackBackend.LOCAL) player.playbackParameters = speed
        onSpeed(player.playbackParameters.speed)

        mediaLibrarySession.player = player

        if (retainedItems.isNotEmpty()) {
            val oldCurrent = items.getOrNull(currentIndex)
            val restoredCurrentIndex = retainedItems.indexOfFirst {
                it.mediaId == oldCurrent?.mediaId &&
                    it.mediaMetadata.extras?.getInt("serverId") ==
                    oldCurrent.mediaMetadata.extras?.getInt("serverId")
            }
            val restoredIndex = restoredCurrentIndex.takeIf { it >= 0 } ?: 0
            player.setMediaItems(
                retainedItems,
                restoredIndex,
                if (restoredCurrentIndex >= 0) {
                    currentPosition
                } else {
                    0
                }
            )
            player.repeatMode = repeatMode
            player.shuffleModeEnabled = shuffleMode
            (player as? QueueAwarePlayer)?.restoreShuffleOrder(shuffleOrder)
            player.prepare()
            player.playWhenReady = playWhenReady
        }

        actualBackend = newBackend
    }

    private fun createNewBackend(newBackend: PlaybackBackend): Player = QueueAwarePlayer(
        if (newBackend == PlaybackBackend.JUKEBOX) {
            getJukeboxPlayer()
        } else {
            getLocalPlayer()
        },
        taste = { taste.book.value },
        disctop = disctop
    )

    private fun releaseEqualizer() {
        if (equalizer == null) return
        equalizer?.saveSettings()
        equalizer?.release()
        equalizer = null
    }

    private fun getJukeboxPlayer(): Player =
        JukeboxMediaPlayer(activeServerProvider, musicServiceFactory)

    private fun getLocalPlayer(): Player {
        // Create a new plain OkHttpClient
        val builder = OkHttpClient.Builder()
        if (activeServerProvider.getActiveServer().allowSelfSignedCertificate) {
            builder.allowSelfSignedCertificates()
        }
        val client = builder.build()

        // Create the wrapped data sources:
        // CachedDataSource is the first. If it cannot find a file,
        // it will forward to ResolvingDataSource, which will create a URL through the resolver
        // and pass it onto the OkHttpDataSource.
        val okHttpDataSource = OkHttpDataSource.Factory(client)
        val resolvingDataSource = ResolvingDataSource.Factory(okHttpDataSource, resolver)
        val cacheDataSourceFactory: DataSource.Factory =
            CachedDataSource.Factory(resolvingDataSource, phoneCopies::find)

        // Create the player
        val player = ExoPlayer.Builder(this, ListeningRenderersFactory(this))
            .setAudioAttributes(getAudioAttributes(), true)
            .setWakeMode(getWakeModeFlag())
            .setHandleAudioBecomingNoisy(true)
            .setMediaSourceFactory(
                DefaultMediaSourceFactory(cacheDataSourceFactory)
                    .setLoadErrorHandlingPolicy(playbackLoadErrorPolicy)
            )
            .setSeekBackIncrementMs(Settings.seekInterval.toLong())
            .setSeekForwardIncrementMs(Settings.seekInterval.toLong())
            .build()

        // Gapless: prepare the next song's decoder while the current one is still playing,
        // so consecutive songs join without a pause.
        player.preloadConfiguration = ExoPlayer.PreloadConfiguration(GAPLESS_PRELOAD_US)

        // Enable audio offload
        val useHwOffload = HardwarePlayback.allowed()
        Timber.i("Playback local backend created: hardwareOffload=%s", useHwOffload)
        player.setOffload(useHwOffload)

        // Setup Equalizer
        equalizer = EqualizerController.create(player.audioSessionId)

        return player
    }

    private fun onSpeed(speed: Float) {
        scrobbler.onSpeedChanged(speed)
        playHistory.onSpeedChanged(speed)
        SoundLevels.speed = speed
        updateOffload()
    }

    /** The audio chip of many phones plays at one speed only. */
    private fun updateOffload() {
        val normal = player.playbackParameters.speed == 1f && !Practice.state.value.on
        (player as? ExoPlayer)?.setOffload(HardwarePlayback.allowed() && normal)
    }

    private fun ExoPlayer.setOffload(on: Boolean) {
        val mode = if (on) {
            TrackSelectionParameters.AudioOffloadPreferences.AUDIO_OFFLOAD_MODE_ENABLED
        } else {
            TrackSelectionParameters.AudioOffloadPreferences.AUDIO_OFFLOAD_MODE_DISABLED
        }
        trackSelectionParameters = trackSelectionParameters.buildUpon()
            .setAudioOffloadPreferences(
                TrackSelectionParameters.AudioOffloadPreferences
                    .Builder()
                    .setAudioOffloadMode(mode)
                    .build()
            ).build()
    }

    fun insertMediaItemsAsNext(insertAt: Int, mediaItems: List<MediaItem>) {
        Handler(Looper.getMainLooper()).post {
            player.addMediaItems(insertAt, mediaItems)
        }
    }

    private fun moveInPlayOrder(from: Int, to: Int) {
        (player as? QueueAwarePlayer)?.moveInPlayOrder(from, to)
    }

    /**
     * Recovers from a failed playback item without disturbing the queue. A transient
     * connectivity failure gets a bounded number of same-item retries, other recoverable
     * failures (e.g. OfflineException for a queued streaming track while offline, or an
     * item-level error such as a bad HTTP status or an undecodable file) advance to the
     * next item in play order. The queue itself is never edited here: entries
     * survive so playback continues wherever material is available, and the original
     * queue is intact once the server is reachable again.
     *
     * Connectivity failures additionally trigger a background reachability probe; only a
     * failed probe - never the playback error itself - switches the library to automatic
     * offline mode.
     * Surfaces the reason why Jukebox playback failed before [updateBackend] falls back to
     * local playback. Jukebox errors carry a string resource as their error code (see
     * [JukeboxMediaPlayer.onError]); those messages are shown in an error notification.
     * Any other error is only logged.
     */
    private fun notifyJukeboxError(error: PlaybackException) {
        val messageRes = when (error.errorCode) {
            R.string.download_jukebox_not_authorized,
            R.string.download_jukebox_server_too_old,
            R.string.download_jukebox_offline -> error.errorCode

            else -> return
        }

        val notificationManagerCompat = NotificationManagerCompat.from(this@PlaybackService)
        NotificationUtil.ensureNotificationChannel(
            id = NOTIFICATION_CHANNEL_ID,
            name = NOTIFICATION_CHANNEL_NAME,
            notificationManager = notificationManagerCompat
        )

        // The Jukebox messages contain inline markup (e.g. <b>), render it for the notification
        val message = HtmlCompat.fromHtml(
            getString(messageRes),
            HtmlCompat.FROM_HTML_MODE_LEGACY
        )
        val fallback = getString(R.string.jukebox_fallback_text)

        val builder =
            NotificationCompat.Builder(this@PlaybackService, NOTIFICATION_CHANNEL_ID)
                .setContentIntent(createContentPendingIntent())
                .setSmallIcon(R.drawable.media3_notification_small_icon)
                .setContentTitle(getString(R.string.jukebox_error_title))
                .setStyle(
                    NotificationCompat.BigTextStyle().bigText(
                        "$message\n\n$fallback"
                    )
                )
                .setPriority(NotificationCompat.PRIORITY_DEFAULT)
                .setAutoCancel(true)

        NotificationUtil.postNotificationIfPermitted(
            notificationManagerCompat,
            JUKEBOX_ERROR_NOTIFICATION_ID,
            builder.build()
        )
    }

    private fun createContentPendingIntent(): PendingIntent =
        TaskStackBuilder.create(this@PlaybackService).run {
            addNextIntent(Intent(this@PlaybackService, MainActivity::class.java))

            val immutableFlag = FLAG_IMMUTABLE or FLAG_UPDATE_CURRENT
            getPendingIntent(0, immutableFlag)!!
        }

    private fun recoverFromPlaybackError(error: PlaybackException) {
        val category = PlaybackErrorClassifier.classify(error)
        if (category == PlaybackErrorClassifier.Category.UNEXPECTED) return

        val connectivity = category == PlaybackErrorClassifier.Category.TRANSIENT_CONNECTIVITY

        when (val recovery = failureTracker.onItemFailure(retryable = connectivity)) {
            is PlaybackFailureTracker.Recovery.RetrySameItem ->
                scheduleRecovery(recovery.delayMs) {
                    Timber.i("Playback failure recovery: re-preparing the failed item")
                    player.prepare()
                }

            PlaybackFailureTracker.Recovery.SkipToNext -> scheduleRecovery(0L) {
                if (player.hasNextMediaItem()) {
                    Timber.i("Playback failure recovery: advancing to the next item")
                    player.seekToNextMediaItem()
                    player.prepare()
                } else {
                    Timber.i("Playback failure recovery: end of the queue reached")
                }
            }

            PlaybackFailureTracker.Recovery.GiveUp ->
                Timber.w("Playback failure recovery stopped: too many consecutive failures")
        }

        if (connectivity) probeServerConnectivity()
    }

    /**
     * Checks the selected server in the background. A playback error can have causes that
     * do not indicate an outage (a broken track, a transcoding hiccup), so the probe - not
     * the playback error - is the evidence for switching the library to automatic offline.
     */
    private fun probeServerConnectivity() {
        val state = activeServerProvider.getLibraryAccessState()
        if (state.explicitOffline || state.selectedServerId < 1) return
        if (state.automaticOfflineReason != null) return
        if (!probeInFlight.compareAndSet(false, true)) return

        launch(Dispatchers.IO) {
            val probe = runCatching { musicServiceFactory.getMusicService().ping() }
            probeInFlight.set(false)
            probe.onFailure { e ->
                Timber.w(e, "Connectivity probe failed; switching the library to automatic offline")
                activeServerProvider.reportNetworkFailure(e)
            }
        }
    }

    private fun scheduleRecovery(delayMs: Long, action: () -> Unit) {
        cancelPendingRecovery()
        val runnable = Runnable {
            pendingRecovery = null
            if (isStarted) action()
        }
        pendingRecovery = runnable
        mainHandler.postDelayed(runnable, delayMs)
    }

    private fun cancelPendingRecovery() {
        pendingRecovery?.let(mainHandler::removeCallbacks)
        pendingRecovery = null
    }

    private val listener: Player.Listener = object : Player.Listener {
        override fun onPlayerError(error: PlaybackException) {
            Timber.w(error, "Playback error")
            if (actualBackend == PlaybackBackend.JUKEBOX) {
                mainHandler.post {
                    notifyJukeboxError(error)
                    updateBackend(PlaybackBackend.LOCAL, retainDownloadsOnly = false)
                }
                return
            }
            recoverFromPlaybackError(error)
        }

        override fun onShuffleModeEnabledChanged(shuffleModeEnabled: Boolean) {
            cacheNextSongs()
            librarySessionCallback.updateCustomShuffleButton(mediaLibrarySession)
            UltrasonicAppWidgetProvider.notifyShuffle(applicationContext, shuffleModeEnabled)
            widgetFeed.queueChanged()
            playbackStateStore.persist(player)
            queueSharer.onChanged()
        }

        override fun onTimelineChanged(timeline: Timeline, reason: Int) {
            // Handles playlist changes, e.g. when tracks are reordered or deleted
            cacheNextSongs()
            widgetFeed.queueChanged()
            playbackStateStore.persist(player)
            queueSharer.onChanged()
        }

        override fun onTracksChanged(tracks: Tracks) {
            startupLogger.onTracksChanged(tracks, player.currentMediaItem?.mediaId)
            updateReplayGain(tracks)
        }

        override fun onMediaItemTransition(mediaItem: MediaItem?, reason: Int) {
            Timber.d(
                "Transition reason=%d state=%d playing=%b",
                reason,
                player.playbackState,
                player.isPlaying
            )
            startupLogger.onMediaItemChanged(mediaItem, reason, player.playWhenReady)
            val previousTrack = previousMediaItem?.toTrack()
            scrobbler.onTrackChanged(mediaItem?.toTrack(), player.isPlaying)
            playHistory.onTrackChanged(mediaItem?.toTrack(), player.isPlaying)
            keepPlaying()
            disctop.refresh() // new transitions count from the next song on
            Practice.onSong()
            entering = entering?.takeIf { made ->
                mediaItem?.toTrack(false)?.let(made.to::isSame) == true
            }
            val auto = reason == Player.MEDIA_ITEM_TRANSITION_REASON_AUTO
            fadeInPending = auto && Settings.crossfadeSeconds > 0 &&
                CrossfadePlanner.shouldFade(previousTrack, mediaItem?.toTrack(false))
            if (auto && SleepTimer.shared.onTrackEnded()) stopForSleep()
            if (fadeInPending) ensureFadeLoop()
            if (previousTrack?.bookmarkPosition?.let { it > 0 } == true &&
                Settings.shouldClearBookmark
            ) {
                launch {
                    runCatching {
                        musicServiceFactory.getMusicService().deleteBookmark(previousTrack.id)
                    }
                        .onFailure { Timber.w(it, "Failed to clear completed bookmark") }
                }
            }
            previousMediaItem = mediaItem
            if (Settings.shouldSaveBookmarkOnPause && player.isPlaying) {
                startPeriodicBookmarkSave()
            }

            // Since we cannot update the metadata of the media item after creation,
            // we cannot set change the rating on it
            // Therefore the track must be our source of truth
            val track = mediaItem?.toTrack()
            if (track != null) {
                updateCustomHeartButton(track.starred)
            }
            updateWidgetTrack(track)
            widgetFeed.changed()
            cacheNextSongs()
            playbackStateStore.persist(player)
            queueSharer.onChanged()
        }

        override fun onPositionDiscontinuity(
            oldPosition: Player.PositionInfo,
            newPosition: Player.PositionInfo,
            reason: Int
        ) {
            if (reason != Player.DISCONTINUITY_REASON_SEEK) return
            queueSharer.onChanged()
            widgetFeed.changed()
        }

        override fun onIsPlayingChanged(isPlaying: Boolean) {
            SoundLevels.setPlaying(isPlaying)
            startupLogger.onIsPlayingChanged(isPlaying, player)
            if (isPlaying) failureTracker.onPlaybackRecovered()
            if (isPlaying) discPlayer.hold()
            updateWidgetPlayerState(isPlaying)
            widgetFeed.changed()
            cacheNextSongs()
            scrobbler.onPlayingChanged(isPlaying)
            playHistory.onPlayingChanged(isPlaying)
            queueSharer.onChanged()
            if (isPlaying) {
                ensureFadeLoop()
                keepPlaying()
            }
            if (Settings.shouldSaveBookmarkOnPause) {
                if (isPlaying) {
                    startPeriodicBookmarkSave()
                } else if (player.playbackState == Player.STATE_READY) {
                    stopPeriodicBookmarkSave()
                    saveBookmark()
                }
            }
        }

        override fun onRepeatModeChanged(repeatMode: Int) {
            playbackStateStore.persist(player)
            keepPlaying()
        }

        override fun onPlaybackParametersChanged(playbackParameters: PlaybackParameters) {
            onSpeed(playbackParameters.speed)
        }

        override fun onPlayWhenReadyChanged(playWhenReady: Boolean, reason: Int) {
            startupLogger.onPlayWhenReadyChanged(
                playWhenReady,
                reason,
                player.currentMediaItem?.mediaId
            )
            if (playWhenReady && sleepHeld) {
                // The user plays again after a sleep stop: bring the volume back.
                sleepHeld = false
                sleepFade = 1f
                applyVolume()
            }
            if (!playWhenReady &&
                reason == Player.PLAY_WHEN_READY_CHANGE_REASON_END_OF_MEDIA_ITEM &&
                SleepTimer.shared.onTrackEnded()
            ) {
                stopForSleep()
            }
            if (!playWhenReady) playbackStateStore.persist(player)
        }

        override fun onPlaybackStateChanged(playbackState: Int) {
            Timber.d("Playback state %d playing=%b", playbackState, player.isPlaying)
            startupLogger.onPlaybackStateChanged(playbackState, player)
            if (playbackState == Player.STATE_READY) failureTracker.onPlaybackRecovered()
            if (playbackState == Player.STATE_IDLE) playbackStateStore.persist(player)
            // The queue ran out: nothing is left for "end of track" to stop.
            if (playbackState == Player.STATE_ENDED) SleepTimer.shared.onTrackEnded()
        }
    }

    /** The last song of the queue started: puts songs like it behind it. */
    private fun keepPlaying() {
        if (keepPlayingJob?.isActive == true || !runsOut()) return
        val item = player.currentMediaItem ?: return
        val seed = item.toTrack(false)
        if (!KeepPlaying.continues(seed)) return
        val queue = List(player.mediaItemCount) { player.getMediaItemAt(it) }
        if (TapeDeck.endsWith(queue.map { it.mediaId })) return
        keepPlayingJob = launch {
            val queued = queue.mapTo(HashSet()) { trackKey(it.toTrack(false)) }
            val items = KeepPlaying.next(radioStarter.forSong(seed), queued).map {
                it.toMediaItem()
            }
            withContext(Dispatchers.Main) {
                // Meanwhile the user may have picked something else.
                if (isStarted && runsOut() && player.currentMediaItem?.mediaId == item.mediaId) {
                    Timber.i("Keep playing: %d songs added", items.size)
                    player.addMediaItems(player.currentMediaItemIndex + 1, items)
                }
            }
        }
    }

    private fun runsOut(): Boolean {
        val wanted = KeepPlaying.on && player.playWhenReady && !SleepTimer.shared.stopsAtTrackEnd
        return wanted && actualBackend == PlaybackBackend.LOCAL &&
            player.repeatMode == Player.REPEAT_MODE_OFF && !player.hasNextMediaItem()
    }

    private fun startPeriodicBookmarkSave() {
        bookmarkJob?.cancel()
        bookmarkJob = launch {
            delay(BOOKMARK_INTERVAL_MS)
            while (isActive) {
                saveBookmark()
                delay(BOOKMARK_INTERVAL_MS)
            }
        }
    }

    private fun stopPeriodicBookmarkSave() {
        bookmarkJob?.cancel()
        bookmarkJob = null
    }

    private fun saveBookmark() {
        val track = player.currentMediaItem?.toTrack() ?: return
        if (isSdTrackId(track.id)) return
        val positionMs = player.currentPosition
        launch {
            runCatching {
                withContext(Dispatchers.IO) {
                    musicServiceFactory.getMusicService()
                        .createBookmark(track.id, positionMs.toInt())
                }
            }.onFailure { Timber.w(it, "Failed to save bookmark") }
        }
    }

    private fun updateCustomHeartButton(isHeart: Boolean) {
        librarySessionCallback.updateCustomHeartButton(mediaLibrarySession, isHeart)
    }

    private var cacheJob: Job? = null

    private fun cacheNextSongs() {
        if (actualBackend == PlaybackBackend.JUKEBOX) return
        Timber.d("PlaybackService caching the next songs")
        val nextSongs = Util.getPlayListFromTimeline(
            player.currentTimeline,
            player.shuffleModeEnabled,
            player.currentMediaItemIndex,
            Settings.preloadCount
        ).map {
            // These items should skip the MediaItemConverter cache.
            // The cache contains the controller's items, which may be modified (e.g. their rating)
            it.toTrack(false)
        }

        cacheJob?.cancel()
        cacheJob = launch {
            // Not while the player glides to the new song, nor for songs that are skipped.
            delay(CACHE_WAIT_MS)
            // What plays from the phone's own files needs no download.
            val (needed, onPhone) = withContext(Dispatchers.IO) {
                nextSongs.partition { phoneCopies.find(it) == null }
            }
            downloadManager.download(needed, isHighPriority = true)
            // Downloads bring their cover along; these are taken out of the phone's files, so
            // the player and the notification have them in time.
            val loader = imageLoaderProvider.getImageLoader()
            onPhone.filterNot { it.coverArt.isNullOrEmpty() }.forEach {
                runCatching { loader.getImage(it, large = true, CoverColor.READ_PX).await() }
                    .onFailure { e -> if (e is CancellationException) throw e }
            }
        }
    }

    private var loggedVolume = -1f

    private fun applyVolume() {
        val volume = replayGainBase * sleepFade * crossFade
        player.volume = volume
        if (kotlin.math.abs(volume - loggedVolume) >= VOLUME_LOG_STEP) {
            loggedVolume = volume
            Timber.d(
                "Volume %.2f (replayGain %.2f, sleep %.2f, crossfade %.2f) at %d ms",
                volume,
                replayGainBase,
                sleepFade,
                crossFade,
                player.currentPosition
            )
        }
    }

    private fun ensureFadeLoop() {
        if (fadeJob?.isActive == true || !isStarted) return
        fadeJob = launch(Dispatchers.Main) {
            while (isActive && fadesNeeded()) {
                delay(updateFades())
            }
            // Nothing to fade any more: give the volume back (except after a sleep stop).
            sleepFade = if (sleepHeld) 0f else 1f
            crossFade = if (entering == null) 1f else 0f
            if (isStarted) applyVolume()
        }
    }

    private fun fadesNeeded() = isStarted && (
        SleepTimer.shared.isActive ||
            (
                player.isPlaying &&
                    (Settings.crossfadeSeconds > 0 || disctop.transitions.isNotEmpty())
                )
        )

    /** One step of the sleep timer and the album fade; returns when the next step is due. */
    private fun updateFades(): Long {
        val duration = player.duration.takeIf { it != C.TIME_UNSET && it > 0 }
        val position = player.currentPosition
        val tick = SleepTimer.shared.tick(
            SystemClock.elapsedRealtime(),
            duration?.let { it - position }
        )
        sleepFade = if (sleepHeld) 0f else tick.fade
        if (tick.stopNow) stopForSleep()

        updateMadeTransition(position, duration)?.let { return it }

        val seconds = Settings.crossfadeSeconds
        val half = CrossfadePlanner.fadeHalfMs(seconds)
        if (fadeInPending && position >= half) fadeInPending = false
        crossFade = if (seconds > 0 && !Practice.state.value.on) {
            val fadeOut = CrossfadePlanner.shouldFade(
                player.currentMediaItem?.toTrack(false),
                nextTrack()
            )
            CrossfadePlanner.factor(position, duration, seconds, fadeInPending, fadeOut)
        } else {
            1f
        }
        applyVolume()
        val moves = sleepFade < 1f || crossFade < 1f || nearEdge(position, duration, half)
        return if (moves) FADE_STEP_MS else IDLE_STEP_MS
    }

    private fun nearEdge(position: Long, duration: Long?, half: Long): Boolean {
        val toEnd = duration?.let { it - position } ?: Long.MAX_VALUE
        return half > 0 && (position <= half || toEnd <= half + IDLE_STEP_MS)
    }

    /** The user's own transition, if one is due: it beats the crossfade. Null when there is none. */
    private fun updateMadeTransition(position: Long, duration: Long?): Long? {
        entering?.fadeIn(position)?.let {
            crossFade = it
            applyVolume()
            return FADE_STEP_MS
        }
        entering = null
        val made = nextTransition()?.takeUnless { it.isMissed(position, duration) } ?: return null
        val left = made.leaveAt(duration) - position
        if (left <= 0) {
            entering = made
            crossFade = made.fadeIn(made.enterAt) ?: 1f
            applyVolume()
            player.seekTo(player.nextMediaItemIndex, made.enterAt)
            return FADE_STEP_MS
        }
        crossFade = made.fadeOut(position, duration)
        applyVolume()
        val step = if (left - made.length <= IDLE_STEP_MS) FADE_STEP_MS else IDLE_STEP_MS
        return minOf(step, (left / player.playbackParameters.speed).toLong().coerceAtLeast(1))
    }

    private fun nextTransition(): MadeTransition? {
        val stays =
            Practice.state.value.on || !player.isPlaying || actualBackend != PlaybackBackend.LOCAL ||
                player.repeatMode == Player.REPEAT_MODE_ONE || SleepTimer.shared.stopsAtTrackEnd
        if (stays || disctop.transitions.isEmpty()) return null
        return disctop.transition(player.currentMediaItem?.toTrack(false), nextTrack())
    }

    private fun nextTrack(): Track? {
        val index = player.nextMediaItemIndex
        if (index == C.INDEX_UNSET) return null
        return player.getMediaItemAt(index).toTrack(false)
    }

    /** The sleep timer ran out: stop, and stay silent until the user plays again. */
    private fun stopForSleep() {
        sleepHeld = true
        sleepFade = 0f
        applyVolume()
        player.pause()
    }

    private fun updateReplayGain(tracks: Tracks) {
        // Always reset the volume to the default in case we fail to set replaygain for some reason.
        replayGainBase = 1f
        applyVolume()
        val context = UApp.applicationContext()
        var replayGainType = ReplayGainType.TrackGainWithFallback
        when (Settings.replayGain) {
            context.getString(R.string.setting_key_replaygain_disabled) -> return

            context.getString(R.string.setting_key_replaygain_dynamic) -> {
                if (isSingleAlbumPlaylist(player)) {
                    replayGainType = ReplayGainType.AlbumGainWithFallback
                } else {
                    replayGainType = ReplayGainType.TrackGainWithFallback
                }
            }

            context.getString(R.string.setting_key_replaygain_prefer_track) -> {
                replayGainType = ReplayGainType.TrackGainWithFallback
            }

            context.getString(R.string.setting_key_replaygain_prefer_album) -> {
                replayGainType = ReplayGainType.AlbumGainWithFallback
            }

            context.getString(R.string.setting_key_replaygain_track_only) -> {
                replayGainType = ReplayGainType.TrackGain
            }

            context.getString(R.string.setting_key_replaygain_album_only) -> {
                replayGainType = ReplayGainType.AlbumGain
            }
        }
        // Gains the server sent win; local files (and servers without them) use the file's tags.
        val track = player.currentMediaItem?.toTrack(false)
        val serverGain = if (track?.replayGainTrack != null || track?.replayGainAlbum != null) {
            Gain(track.replayGainTrack ?: 0f, track.replayGainAlbum ?: 0f)
        } else {
            null
        }
        replayGainBase = serverGain?.let { replayGainVolume(replayGainType, it) }
            ?: getReplayGainVolume(replayGainType, tracks)
        Timber.d("Applying ReplayGain %s adjustment: %f", replayGainType, replayGainBase)
        applyVolume()
    }

    private fun getPendingIntentForContent(): PendingIntent {
        val intent = Intent(this, MainActivity::class.java)
            .addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP)
        val flags = FLAG_UPDATE_CURRENT or FLAG_IMMUTABLE
        intent.action = Intent.ACTION_MAIN
        intent.putExtra(Constants.INTENT_SHOW_PLAYER, true)
        return PendingIntent.getActivity(this, 0, intent, flags)
    }

    private fun getAudioAttributes(): AudioAttributes = AudioAttributes.Builder()
        .setUsage(USAGE_MEDIA)
        .setContentType(C.AUDIO_CONTENT_TYPE_MUSIC)
        .build()

    private fun updateWidgetTrack(song: Track?) {
        val context = UApp.applicationContext()
        UltrasonicAppWidgetProvider.notifyTrackChange(context, song)
    }

    private fun updateWidgetPlayerState(isPlaying: Boolean) {
        val context = UApp.applicationContext()
        UltrasonicAppWidgetProvider.notifyPlayerStateChange(context, isPlaying)
    }

    private inner class MediaSessionServiceListener : Listener {

        /**
         * This method is only required to be implemented on Android 12 or above when an attempt is made
         * by a media controller to resume playback when the {@link MediaSessionService} is in the
         * background.
         */
        override fun onForegroundServiceStartNotAllowedException() {
            val notificationManagerCompat = NotificationManagerCompat.from(this@PlaybackService)
            NotificationUtil.ensureNotificationChannel(
                id = NOTIFICATION_CHANNEL_ID,
                name = NOTIFICATION_CHANNEL_NAME,
                notificationManager = notificationManagerCompat
            )
            val builder =
                NotificationCompat.Builder(this@PlaybackService, NOTIFICATION_CHANNEL_ID)
                    .setContentIntent(createContentPendingIntent())
                    .setSmallIcon(R.drawable.media3_notification_small_icon)
                    .setContentTitle(getString(R.string.foreground_exception_title))
                    .setStyle(
                        NotificationCompat.BigTextStyle().bigText(
                            getString(R.string.foreground_exception_text)
                        )
                    )
                    .setPriority(NotificationCompat.PRIORITY_DEFAULT)
                    .setAutoCancel(true)

            NotificationUtil.postNotificationIfPermitted(
                notificationManagerCompat,
                NOTIFICATION_ID,
                builder.build()
            )
        }
    }

    companion object {
        private const val NOTIFICATION_CHANNEL_ID = "org.moire.ultrasonic.error"
        private const val NOTIFICATION_CHANNEL_NAME = "Discus error messages"
        const val CUSTOM_COMMAND_TOGGLE_HEART_ON =
            "org.moire.ultrasonic.HEART_ON"
        const val CUSTOM_COMMAND_TOGGLE_HEART_OFF =
            "org.moire.ultrasonic.HEART_OFF"
        const val CUSTOM_COMMAND_SHUFFLE =
            "org.moire.ultrasonic.SHUFFLE"
        const val CUSTOM_COMMAND_LIKE = "org.moire.ultrasonic.LIKE"
        const val CUSTOM_COMMAND_DISLIKE = "org.moire.ultrasonic.DISLIKE"
        const val CUSTOM_COMMAND_BACK = "org.moire.ultrasonic.BACK"
        const val CUSTOM_COMMAND_FORWARD = "org.moire.ultrasonic.FORWARD"
        const val CUSTOM_COMMAND_PLACEHOLDER =
            "org.moire.ultrasonic.PLACEHOLDER"
        const val CUSTOM_COMMAND_REPEAT_MODE =
            "org.moire.ultrasonic.REPEAT_MODE"
        const val CUSTOM_COMMAND_MOVE_IN_PLAY_ORDER =
            "org.moire.ultrasonic.MOVE_IN_PLAY_ORDER"
        const val CUSTOM_COMMAND_SET_BACKEND =
            "org.moire.ultrasonic.SET_BACKEND"
        const val CUSTOM_COMMAND_SHUTDOWN =
            "org.moire.ultrasonic.SHUTDOWN"
        const val COMMAND_ARGUMENT_FROM = "from"
        const val COMMAND_ARGUMENT_TO = "to"
        const val COMMAND_ARGUMENT_FROM_START = "fromStart"
        const val COMMAND_ARGUMENT_BACKEND = "backend"
        private const val NOTIFICATION_ID = 3009
        private const val JUKEBOX_ERROR_NOTIFICATION_ID = 3010
    }
}
