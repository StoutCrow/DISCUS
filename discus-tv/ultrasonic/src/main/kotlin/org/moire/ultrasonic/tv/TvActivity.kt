/*
 * TvActivity.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.content.res.Configuration
import android.graphics.Rect
import android.media.AudioManager
import android.os.Bundle
import android.view.KeyEvent
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.Toast
import androidx.activity.OnBackPressedCallback
import androidx.appcompat.app.AppCompatActivity
import androidx.appcompat.app.AppCompatDelegate
import androidx.appcompat.view.ContextThemeWrapper
import androidx.lifecycle.asFlow
import androidx.lifecycle.lifecycleScope
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.R
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.ServerSettingDao
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.link.DeviceLink
import org.moire.ultrasonic.link.HomeNetwork
import org.moire.ultrasonic.link.PairedDevices
import org.moire.ultrasonic.link.RemoteSpeaker
import org.moire.ultrasonic.link.RoomFollower
import org.moire.ultrasonic.lyrics.LyricsLoader
import org.moire.ultrasonic.model.DownloadListModel
import org.moire.ultrasonic.model.EditServerModel
import org.moire.ultrasonic.service.AllSongs
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.LibraryAlbums
import org.moire.ultrasonic.service.Mixes
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.PhoneQueue
import org.moire.ultrasonic.service.PlayHistory
import org.moire.ultrasonic.service.PlaybackQueueActions
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QueueReplacer
import org.moire.ultrasonic.service.RadioStarter
import org.moire.ultrasonic.service.RatingManager
import org.moire.ultrasonic.service.SharedQueue
import org.moire.ultrasonic.service.SongMixer
import org.moire.ultrasonic.service.Taste
import org.moire.ultrasonic.service.UltrasonicBus
import org.moire.ultrasonic.service.toSong
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.sync.SmartDownloads
import org.moire.ultrasonic.util.CommunicationError
import org.moire.ultrasonic.util.Constants
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.Waveforms
import org.moire.ultrasonic.view.FeatureTour
import org.moire.ultrasonic.view.TourLayer
import org.moire.ultrasonic.view.TourPart
import timber.log.Timber

/**
 * Discus on a television: its own screens, made for a remote. They share the player, the server
 * and the library with the phone's screens.
 */
class TvActivity : AppCompatActivity() {
    val playback: PlaybackRepository by inject()
    val queue: PlaybackQueueActions by inject()
    val images: ImageLoaderProvider by inject()
    val lyrics: LyricsLoader by inject()
    val radio: RadioStarter by inject()
    val albums: LibraryAlbums by inject()
    val servers: ServerSettingDao by inject()
    val activeServer: ActiveServerProvider by inject()
    val services: MusicServiceFactory by inject()
    val errors: CommunicationError by inject()
    val serverTest: EditServerModel by viewModel()

    val mixes: Mixes by inject()
    val mixer: SongMixer by inject()
    val taste: Taste by inject()
    val downloads: DownloadManager by inject()
    val smart: SmartDownloads by inject()
    val allSongs: AllSongs by inject()
    val downloadModel: DownloadListModel by viewModel()

    val deviceLink: DeviceLink by inject()
    val paired: PairedDevices by inject()
    val room: RoomFollower by inject()
    val remote: RemoteSpeaker by inject()

    val waveforms: Waveforms by inject()
    val ratings: RatingManager by inject()
    val sharedQueue: SharedQueue by inject()
    val replacer: QueueReplacer by inject()
    val history: PlayHistory by inject()

    val library by lazy { TvLibrary(services, activeServer) }

    /** Cards beside one another, with room for the side menu. */
    val columns = 3

    private val screens = ArrayList<TvScreen>()
    private lateinit var root: FrameLayout
    private lateinit var rail: ViewGroup

    private val back = object : OnBackPressedCallback(false) {
        override fun handleOnBackPressed() {
            if (screens.lastOrNull()?.onBack() != true) pop()
        }
    }

    override fun attachBaseContext(base: Context) {
        delegate.localNightMode = if (TvStyleSettings.lightTheme) {
            AppCompatDelegate.MODE_NIGHT_NO
        } else {
            AppCompatDelegate.MODE_NIGHT_YES
        }
        super.attachBaseContext(base)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        if (TvStyleSettings.lightTheme) setTheme(R.style.UltrasonicTheme_Light_Bare)
        theme.applyStyle(TvStyleSettings.accentTheme.overlay, true)
        // As in MainActivity: the application may have been recreated without its Koin.
        UApp.instance?.takeIf { !it.initiated }?.startKoin()
        super.onCreate(savedInstanceState)
        volumeControlStream = AudioManager.STREAM_MUSIC
        setContentView(R.layout.tv_frame)
        root = findViewById(R.id.tv_content)
        rail = findViewById(R.id.tv_rail)
        setRail()
        onBackPressedDispatcher.addCallback(this, back)
        // Likes and dislikes made elsewhere.
        lifecycleScope.launch(Dispatchers.IO) {
            taste.refresh()
            UltrasonicBus.activeServerChanged.collect { taste.refresh() }
        }
        lifecycleScope.launch {
            val none = withContext(Dispatchers.IO) { (servers.count() ?: 0) == 0 }
            if (none) {
                push(TvSignIn(this@TvActivity, first = true))
            } else {
                showHome()
                showPlayerIfAsked(intent)
                if (backToSettings) {
                    backToSettings = false
                    goTo(TvSettings(this@TvActivity))
                } else {
                    offerQueue()
                }
            }
        }
    }

    /** Another theme or accent: every page is drawn again, and Settings comes back. */
    fun redraw() {
        backToSettings = true
        recreate()
    }

    /** What another device played last, when nothing plays here. */
    private fun offerQueue() = lifecycleScope.launch {
        val position = playback.readProgress().currentPositionMs
        val now = playback.snapshot.value
        if (now.isPlaying) return@launch
        sharedQueue.look(PhoneQueue(listOfNotNull(now.currentMediaItem?.toSong()), 0, position))
        val queue = sharedQueue.offer.filterNotNull().first()
        if (playback.snapshot.value.isPlaying) return@launch
        val track = queue.tracks[queue.index]
        val from = if (queue.changedBy ==
            DESKTOP
        ) {
            getString(R.string.queue_your_pc)
        } else {
            queue.changedBy
        }
        val song = SongText.line(track.title, SongText.artists(track.artist))
        MaterialAlertDialogBuilder(this@TvActivity)
            .setMessage(getString(R.string.queue_offer, from, song))
            .setPositiveButton(R.string.queue_continue) { _, _ ->
                sharedQueue.answer(queue)
                val start = QueueReplacer.Start(queue.tracks, queue.index, queue.positionMs, true)
                lifecycleScope.launch {
                    replacer.replace(start, from)
                    showPlayer()
                }
            }
            .setNegativeButton(R.string.tv_not_now) { _, _ -> sharedQueue.answer(queue) }
            .show()
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        if (screens.firstOrNull() is TvHome) showPlayerIfAsked(intent)
    }

    override fun onStart() {
        super.onStart()
        // Before it connects: the PC is told then that this TV can play along and be controlled.
        deviceLink.room = room
        deviceLink.remote = remote
        if (HomeNetwork.allowed) {
            deviceLink.start()
            if (paired.all.value.isNotEmpty()) TvSpeakerService.start(this)
        }
    }

    override fun onStop() {
        // Keep DeviceLink alive on TV when paired so it remains reachable as a speaker.
        if (paired.all.value.isEmpty() && room.with.value == null) {
            deviceLink.stop()
        } else if (HomeNetwork.allowed && paired.all.value.isNotEmpty()) {
            TvSpeakerService.start(this)
        }
        super.onStop()
    }

    override fun onDestroy() {
        screens.forEach { it.scope.cancel() }
        super.onDestroy()
    }

    /** The system's "now playing" card opens the player. */
    private fun showPlayerIfAsked(intent: Intent) {
        if (intent.getBooleanExtra(Constants.INTENT_SHOW_PLAYER, false)) showPlayer()
        intent.removeExtra(Constants.INTENT_SHOW_PLAYER)
    }

    fun showHome() {
        while (screens.isNotEmpty()) drop()
        push(TvHome(this))
    }

    fun showPlayer() {
        if (screens.lastOrNull() !is TvPlayer) push(TvPlayer(this))
    }

    private fun setRail() {
        fun item(id: Int, act: () -> Unit) = findViewById<View>(id).setOnClickListener { act() }
        item(R.id.tv_rail_home) { goTo(null) }
        item(R.id.tv_rail_library) { goTo(TvLibraryScreen(this)) }
        item(R.id.tv_rail_search) { goTo(TvSearch(this)) }
        item(R.id.tv_rail_playlists) { goTo(TvPlaylists(this)) }
        item(R.id.tv_rail_settings) { goTo(TvSettings(this)) }
    }

    /** A place from the side menu: Back from it always leads Home. */
    private fun goTo(screen: TvScreen?) {
        while (screens.size > 1) drop()
        val home = screens.firstOrNull() ?: return
        if (screen == null) {
            home.view.visibility = View.VISIBLE
            back.isEnabled = false
            showRail()
            TvMotion.enter(home.view)
            home.view.post { home.focused?.requestFocus() ?: home.view.requestFocus() }
        } else {
            push(screen)
        }
    }

    private val offerTour = Runnable {
        val top = screens.lastOrNull()
        when {
            // A question first; its end looks again.
            !hasWindowFocus() -> Unit

            top is TvHome -> TourLayer.offer(this, TourPart.HOME, TvTour.home(this))

            top is TvPlayer && playback.snapshot.value.currentMediaItem != null ->
                TourLayer.offer(this, TourPart.PLAYER, TvTour.player(this))
        }
    }

    /** The feature tour, once the screen that opened has come to rest. */
    private fun lookForTour() {
        root.removeCallbacks(offerTour)
        root.postDelayed(offerTour, TvTour.REST_MS)
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) lookForTour()
    }

    /** From Settings. */
    fun replayTour() {
        FeatureTour.replay()
        goTo(null)
    }

    /** The side menu marks where you are; the player and the first sign-in have none. */
    private fun showRail() {
        val shown = screens.lastOrNull()
        rail.visibility =
            if (shown?.bare == true || screens.firstOrNull() !is TvHome) View.GONE else View.VISIBLE
        val place = screens.lastOrNull { it.place != null }?.place
        TvPlace.entries.forEach { findViewById<View>(it.item).isActivated = it == place }
        lookForTour()
    }

    override fun onUserInteraction() {
        super.onUserInteraction()
        screens.lastOrNull()?.onUse()
    }

    /**
     * Previous, play or pause, next and seek. In a room the PC leads: it is asked, and does it
     * for every room.
     */
    suspend fun transport(action: Transport, positionMs: Long = 0) {
        if (room.with.value != null) {
            val playing = playback.snapshot.value.playWhenReady
            val word = when (action) {
                Transport.TOGGLE -> if (playing) "pause" else "play"
                else -> action.name.lowercase()
            }
            room.press(word, positionMs.takeIf { action == Transport.SEEK })
            return
        }
        when (action) {
            Transport.PREVIOUS -> playback.seekToPrevious()
            Transport.TOGGLE -> playback.togglePlayPause()
            Transport.NEXT -> playback.seekToNext()
            Transport.SEEK -> playback.seekTo(positionMs)
        }
    }

    /** The remote's own play and skip keys would go past the room, to the player. */
    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        val action = when (event.keyCode) {
            KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE,
            KeyEvent.KEYCODE_MEDIA_PLAY,
            KeyEvent.KEYCODE_MEDIA_PAUSE -> Transport.TOGGLE

            KeyEvent.KEYCODE_MEDIA_NEXT -> Transport.NEXT

            KeyEvent.KEYCODE_MEDIA_PREVIOUS -> Transport.PREVIOUS

            else -> null
        }
        if (action == null || room.with.value == null) return super.dispatchKeyEvent(event)
        if (event.action == KeyEvent.ACTION_DOWN && event.repeatCount == 0) {
            lifecycleScope.launch { transport(action) }
        }
        return true
    }

    override fun onKeyDown(keyCode: Int, event: KeyEvent): Boolean {
        if (TourLayer.isUp(this)) return super.onKeyDown(keyCode, event)
        if (screens.lastOrNull()?.onKey(keyCode) == true) return true
        if (keyCode == KeyEvent.KEYCODE_MENU && currentFocus?.performLongClick() == true) {
            return true
        }
        return super.onKeyDown(keyCode, event)
    }

    /** Asks the server for something a menu needs; a failure is said, not thrown. */
    @Suppress("TooGenericExceptionCaught")
    fun <T> fetch(ask: suspend () -> T, then: (T) -> Unit) {
        lifecycleScope.launch {
            val found = try {
                ask()
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (e: Exception) {
                Timber.w(e, "The TV could not ask the server")
                toast(errors.getErrorMessage(e))
                return@launch
            }
            then(found)
        }
    }

    /** A chosen cover grows into the cover of the page that opened. */
    fun grow(source: ImageView, from: Rect, target: ImageView) =
        TvMotion.grow(root, source, from, target)

    /** The Downloads page's rows, for as long as [scope] lasts. */
    fun observeDownloads(scope: CoroutineScope, show: (List<Identifiable>) -> Unit): Job =
        scope.launch { downloadModel.page.asFlow().collect(show) }

    fun toast(message: CharSequence) = Toast.makeText(this, message, Toast.LENGTH_SHORT).show()

    fun push(screen: TvScreen) {
        screens.lastOrNull()?.let {
            // The side menu is not part of the screen: coming back keeps the screen's own place.
            it.view.findFocus()?.let { had -> it.focused = had }
            it.onHide()
            it.view.visibility = View.GONE
        }
        screens += screen
        root.addView(
            screen.view,
            ViewGroup.LayoutParams.MATCH_PARENT,
            FrameLayout.LayoutParams.MATCH_PARENT
        )
        back.isEnabled = screens.size > 1
        showRail()
        screen.start()
        screen.onShow()
        TvMotion.enter(screen.view)
    }

    fun pop() {
        if (screens.size < 2) return
        screens.lastOrNull()?.onHide()
        drop()
        val shown = screens.last()
        shown.view.visibility = View.VISIBLE
        shown.onShow()
        TvMotion.enter(shown.view)
        back.isEnabled = screens.size > 1
        showRail()
        // Back to where the remote was.
        shown.view.post { shown.focused?.requestFocus() ?: shown.view.requestFocus() }
    }

    private fun drop() {
        val gone = screens.removeAt(screens.lastIndex)
        gone.scope.cancel()
        root.removeView(gone.view)
    }

    companion object {
        /** The name Disctop gives to the server. */
        private const val DESKTOP = "DiscusDesktop"
        private var backToSettings = false

        fun isTelevision(context: Context) =
            context.packageManager.hasSystemFeature(PackageManager.FEATURE_LEANBACK)
    }
}

enum class Transport { PREVIOUS, TOGGLE, NEXT, SEEK }

/** The places of the side menu. */
enum class TvPlace(val item: Int) {
    HOME(R.id.tv_rail_home),
    LIBRARY(R.id.tv_rail_library),
    SEARCH(R.id.tv_rail_search),
    PLAYLISTS(R.id.tv_rail_playlists),
    SETTINGS(R.id.tv_rail_settings)
}

/** One full screen. [scope] ends when the screen is left with Back. */
abstract class TvScreen(val host: TvActivity) {
    val scope = CoroutineScope(
        SupervisorJob(host.lifecycleScope.coroutineContext.job) + Dispatchers.Main.immediate
    )
    abstract val view: View

    /** The side menu entry this screen is, if it is one. */
    open val place: TvPlace? = null

    /** Over the whole screen, without the side menu. */
    open val bare = false

    /** Any button of the remote. */
    open fun onUse() = Unit

    /** A key nothing on the screen wanted. */
    open fun onKey(keyCode: Int) = false

    /** Back, when the screen has something of its own to close first. */
    open fun onBack() = false

    /** What had the remote's focus when another screen went over this one. */
    var focused: View? = null

    open fun start() = Unit

    /** Called when this screen becomes the visible top screen. */
    open fun onShow() = Unit

    /** Called when this screen is covered by another screen or popped. */
    open fun onHide() = Unit

    fun inflate(layout: Int): View =
        host.layoutInflater.inflate(layout, host.findViewById(R.id.tv_content), false)

    /** For what lies over black pictures: light words, whatever the theme. */
    fun inflateDark(layout: Int): View {
        val dark = Configuration().apply { uiMode = Configuration.UI_MODE_NIGHT_YES }
        val context = ContextThemeWrapper(host, R.style.UltrasonicTheme_Black_Bare)
        context.applyOverrideConfiguration(dark)
        context.theme.applyStyle(TvStyleSettings.accentTheme.overlay, true)
        return LayoutInflater.from(
            context
        ).inflate(layout, host.findViewById(R.id.tv_content), false)
    }

    fun text(id: Int): String = host.getString(id)

    /** Gives the remote somewhere to start, without taking it from where it already is. */
    fun focusOn(target: View) {
        target.post { if (view.findFocus() == null) target.requestFocus() }
    }

    fun say(id: Int) = Toast.makeText(host, id, Toast.LENGTH_SHORT).show()

    val coverPx get() = host.resources.getDimensionPixelSize(R.dimen.tv_card)
}
