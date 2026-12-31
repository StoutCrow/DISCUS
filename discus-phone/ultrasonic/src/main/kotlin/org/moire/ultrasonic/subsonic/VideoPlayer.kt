package org.moire.ultrasonic.subsonic

import android.app.Activity
import android.content.Context
import android.content.Intent
import androidx.core.net.toUri
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.MusicVideos
import org.moire.ultrasonic.service.PlayableVideo
import org.moire.ultrasonic.util.UiUtil
import org.moire.ultrasonic.util.Util

/**
 * This utility class helps starting video playback (local-first music videos and server streams).
 */
class VideoPlayer(
    private val musicServiceFactory: MusicServiceFactory,
    private val musicVideos: MusicVideos = MusicVideos()
) {

    fun playVideo(context: Context, track: Track?) {
        if (track == null) return
        if (playMusicVideo(context, track)) return

        if (!Util.hasUsableNetwork()) {
            UiUtil.toast(R.string.select_album_no_network, true, context)
            return
        }
        val url = musicServiceFactory.getMusicService().getStreamUrl(
            track.id,
            maxBitRate = null,
            format = "raw"
        ) ?: return
        playUri(context, url, isLocal = false)
    }

    fun playMusicVideo(context: Context, track: Track): Boolean {
        val link = musicVideos.get(track) ?: return false
        val playable = musicVideos.resolvePlayable(
            songKey = link.songKey,
            canReachLocal = isLocalReadable(context, link.localUri),
            canReachServer = Util.hasUsableNetwork()
        ) ?: return false
        playUri(context, playable.target, isLocal = playable is PlayableVideo.Local)
        return true
    }

    fun playUri(context: Context, uriString: String, isLocal: Boolean) {
        if (!isLocal && !Util.hasUsableNetwork()) {
            UiUtil.toast(R.string.select_album_no_network, true, context)
            return
        }
        try {
            val intent = Intent(Intent.ACTION_VIEW).apply {
                setDataAndType(uriString.toUri(), "video/*")
                if (isLocal) {
                    addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                }
                if (context !is Activity) {
                    addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                }
            }
            context.startActivity(intent)
        } catch (all: Exception) {
            UiUtil.toast(all.toString(), false, context)
        }
    }

    private fun isLocalReadable(context: Context, uriString: String?): Boolean {
        if (uriString.isNullOrBlank()) return false
        return try {
            context.contentResolver.openAssetFileDescriptor(uriString.toUri(), "r")?.use { true }
                ?: false
        } catch (_: Exception) {
            false
        }
    }
}
