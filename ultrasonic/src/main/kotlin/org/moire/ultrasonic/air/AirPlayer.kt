/*
 * AirPlayer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.air

import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import androidx.annotation.MainThread
import androidx.annotation.OptIn
import androidx.core.net.toUri
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.common.util.UnstableApi
import androidx.media3.datasource.okhttp.OkHttpDataSource
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.source.DefaultMediaSourceFactory
import androidx.media3.session.CommandButton
import androidx.media3.session.MediaSession
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch
import okhttp3.OkHttpClient
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.CoroutinePatterns
import timber.log.Timber

/**
 * Plays a station or an episode, apart from the music: that keeps its queue and pauses, as this
 * does when the music starts. [AirService] keeps it going when the app is left.
 */
@OptIn(UnstableApi::class)
class AirPlayer(
    private val context: Context,
    private val client: OkHttpClient,
    private val agent: String,
    private val store: AirStore
) : CoroutineScope by CoroutinePatterns.loggingScope(Dispatchers.Main) {
    /** [song] is what the station says it plays. [episode] is null for a [station]. */
    data class Now(
        val station: Station? = null,
        val show: Show? = null,
        val episode: Episode? = null,
        val song: String = "",
        val isPlaying: Boolean = false,
        val isWaiting: Boolean = false,
        val hasFailed: Boolean = false
    )

    private val mutableNow = MutableStateFlow<Now?>(null)
    val now: StateFlow<Now?> = mutableNow
    private var player: ExoPlayer? = null
    private var ticks: Job? = null

    var session: MediaSession? = null
        private set

    val positionMs: Long get() = player?.currentPosition ?: 0
    val durationMs: Long get() = player?.duration?.takeIf { it != C.TIME_UNSET } ?: 0

    @MainThread
    fun play(station: Station) {
        remember()
        mutableNow.value = Now(station = station, isWaiting = true)
        val about = MediaMetadata.Builder().setStation(station.name).setArtist(station.name)
            .setMediaType(MediaMetadata.MEDIA_TYPE_RADIO_STATION)
        start(station.url, about.setArt(station.art), 0, 1f)
    }

    /** Goes on where it was left. */
    @MainThread
    fun play(show: Show, episode: Episode) {
        remember()
        mutableNow.value = Now(show = show, episode = episode, isWaiting = true)
        val about = MediaMetadata.Builder().setTitle(episode.title).setArtist(show.title)
            .setMediaType(MediaMetadata.MEDIA_TYPE_PODCAST_EPISODE)
        val from = store.state.value.place(show.feed, episode)?.seconds ?: 0
        val speed = store.state.value.show(show.feed)?.speed ?: show.speed
        start(episode.url, about.setArt(episode.art ?: show.art), from, speed)
    }

    private fun MediaMetadata.Builder.setArt(url: String?) = setArtworkUri(url?.toUri())

    private fun start(url: String, about: MediaMetadata.Builder, from: Int, speed: Float) {
        val player = player ?: create()
        val item = MediaItem.Builder().setMediaId(url).setUri(url).setMediaMetadata(about.build())
        player.setMediaItem(item.build(), TimeUnit.SECONDS.toMillis(from.toLong()))
        player.setPlaybackSpeed(speed)
        player.prepare()
        player.play()
        context.startService(Intent(context, AirService::class.java))
    }

    private fun create(): ExoPlayer {
        val sources = DefaultMediaSourceFactory(context)
            .setDataSourceFactory(OkHttpDataSource.Factory(client).setUserAgent(agent))
        val speech = AudioAttributes.Builder().setUsage(C.USAGE_MEDIA)
            .setContentType(C.AUDIO_CONTENT_TYPE_MUSIC).build()
        val made = ExoPlayer.Builder(context, sources).setAudioAttributes(speech, true)
            .setHandleAudioBecomingNoisy(true).setWakeMode(C.WAKE_MODE_NETWORK)
            .setSeekBackIncrementMs(BACK_MS).setSeekForwardIncrementMs(ON_MS).build()
        made.addListener(Listener())
        player = made
        val open = context.packageManager.getLaunchIntentForPackage(context.packageName)
        session = MediaSession.Builder(context, made).setId(SESSION)
            .apply {
                open?.let {
                    val flags = PendingIntent.FLAG_IMMUTABLE
                    setSessionActivity(PendingIntent.getActivity(context, 0, it, flags))
                }
            }.build()
        return made
    }

    @MainThread
    fun toggle() {
        val player = player ?: return
        if (player.playWhenReady && player.playbackState != Player.STATE_IDLE) {
            // A station goes on where it is by then, not where it was.
            if (now.value?.station != null) player.stop() else player.pause()
            return
        }
        if (player.playbackState == Player.STATE_IDLE) player.prepare()
        if (player.playbackState == Player.STATE_ENDED) player.seekTo(0)
        player.play()
        context.startService(Intent(context, AirService::class.java))
    }

    @MainThread
    fun back() = player?.seekBack()

    @MainThread
    fun on() = player?.seekForward()

    @MainThread
    fun seekTo(ms: Long) = player?.seekTo(ms)

    @MainThread
    fun setSpeed(speed: Float) {
        player?.setPlaybackSpeed(speed)
        val show = now.value?.show ?: return
        mutableNow.value = now.value?.copy(show = show.copy(speed = speed))
        launch(Dispatchers.IO) { store.setSpeed(show.feed, speed) }
    }

    /** Ends it; the place in an episode is kept. */
    @MainThread
    fun close() {
        remember()
        ticks?.cancel()
        mutableNow.value = null
        context.stopService(Intent(context, AirService::class.java))
        session?.release()
        session = null
        player?.release()
        player = null
    }

    private fun remember() {
        val (show, episode) = now.value?.let { it.show to it.episode } ?: return
        if (show == null || episode == null || player == null) return
        val at = TimeUnit.MILLISECONDS.toSeconds(positionMs).toInt()
        val length = TimeUnit.MILLISECONDS.toSeconds(durationMs).toInt()
        launch(Dispatchers.IO) { store.remember(show.feed, episode, at, length) }
    }

    private inner class Listener : Player.Listener {
        override fun onEvents(player: Player, events: Player.Events) {
            val waits = player.playbackState == Player.STATE_BUFFERING && player.playWhenReady
            mutableNow.value = mutableNow.value?.copy(
                isPlaying = player.isPlaying,
                isWaiting = waits,
                hasFailed = player.playerError != null
            )
            if (session?.mediaButtonPreferences.isNullOrEmpty() || events.contains(TRANSITION)) {
                session?.setMediaButtonPreferences(buttons())
            }
        }

        override fun onIsPlayingChanged(isPlaying: Boolean) {
            ticks?.cancel()
            if (!isPlaying) return remember()
            ticks = launch {
                while (true) {
                    delay(TICK_MS)
                    remember()
                }
            }
        }

        override fun onMediaMetadataChanged(mediaMetadata: MediaMetadata) {
            // For a station that is the title it sends along with the music.
            if (now.value?.station == null) return
            val song = mediaMetadata.title?.toString()?.trim().orEmpty()
            mutableNow.value = now.value?.copy(song = song)
        }

        override fun onPlayerError(error: PlaybackException) {
            Timber.i(error, "Radio or podcast stopped")
        }
    }

    private fun buttons(): List<CommandButton> = if (now.value?.episode == null) {
        emptyList()
    } else {
        listOf(
            CommandButton.Builder(CommandButton.ICON_SKIP_BACK_15)
                .setPlayerCommand(Player.COMMAND_SEEK_BACK)
                .setSlots(CommandButton.SLOT_BACK)
                .setDisplayName(context.getString(R.string.air_back)).build(),
            CommandButton.Builder(CommandButton.ICON_SKIP_FORWARD_30)
                .setPlayerCommand(Player.COMMAND_SEEK_FORWARD)
                .setSlots(CommandButton.SLOT_FORWARD)
                .setDisplayName(context.getString(R.string.air_on)).build()
        )
    }

    private companion object {
        /** That of the music has none. */
        const val SESSION = "air"
        const val BACK_MS = 15_000L
        const val ON_MS = 30_000L
        const val TICK_MS = 10_000L
        const val TRANSITION = Player.EVENT_MEDIA_ITEM_TRANSITION
    }
}
