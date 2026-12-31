/*
 * RoomPlayer.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.annotation.SuppressLint
import android.content.Context
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.Player
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.source.DefaultMediaSourceFactory
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.link.RoomSound
import org.moire.ultrasonic.util.toMediaItem

/** The sound of this phone while it plays along with a PC. */
@SuppressLint("UnsafeOptInUsageError")
class RoomPlayer(context: Context, source: SongSource, private val onTaken: () -> Unit) :
    RoomSound,
    Player.Listener {
    private val player = ExoPlayer.Builder(context)
        .setMediaSourceFactory(DefaultMediaSourceFactory(source.factory()))
        .setAudioAttributes(
            AudioAttributes.Builder().setUsage(C.USAGE_MEDIA)
                .setContentType(C.AUDIO_CONTENT_TYPE_MUSIC).build(),
            true
        )
        .setHandleAudioBecomingNoisy(true)
        // With it the player says where it is only a few times a second, up to 300 ms late.
        .experimentalSetDynamicSchedulingEnabled(false)
        .setWakeMode(C.WAKE_MODE_NETWORK)
        .build()
        .also {
            it.volume = 0f
            it.addListener(this)
        }

    override fun onPlayWhenReadyChanged(playWhenReady: Boolean, reason: Int) {
        val isTaken = reason == Player.PLAY_WHEN_READY_CHANGE_REASON_AUDIO_FOCUS_LOSS ||
            reason == Player.PLAY_WHEN_READY_CHANGE_REASON_AUDIO_BECOMING_NOISY
        if (!playWhenReady && isTaken) onTaken()
    }

    override fun place() = RoomSound.Place(
        id = player.currentMediaItem?.mediaId,
        positionMs = player.currentPosition,
        ready = player.playbackState == Player.STATE_READY &&
            player.playbackSuppressionReason == Player.PLAYBACK_SUPPRESSION_REASON_NONE,
        failed = player.playerError != null
    )

    override fun cue(song: Track, next: Track?, positionMs: Long) {
        player.playWhenReady = false
        val at = (0 until player.mediaItemCount).firstOrNull {
            player.getMediaItemAt(it).mediaId == song.id
        }
        if (at == null) {
            player.setMediaItems(listOfNotNull(song, next).map { it.toMediaItem() }, 0, positionMs)
        } else {
            player.seekTo(at, positionMs)
        }
        player.prepare()
    }

    override fun follow(next: Track?) {
        val after = player.currentMediaItemIndex + 1
        val count = player.mediaItemCount
        val isThere = count == after + 1 && player.getMediaItemAt(after).mediaId == next?.id
        if (isThere) return
        if (count > after) player.removeMediaItems(after, count)
        next?.let { player.addMediaItem(it.toMediaItem()) }
    }

    override fun play() = player.play()
    override fun pause() = player.pause()
    override fun speed(speed: Float) = player.setPlaybackSpeed(speed)

    override fun mute(on: Boolean) {
        player.volume = if (on) 0f else 1f
    }

    override fun close() {
        player.removeListener(this)
        player.release()
    }
}
