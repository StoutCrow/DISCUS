/*
 * Scrobbler.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.CoroutinePatterns
import org.moire.ultrasonic.util.Settings
import timber.log.Timber

private const val QUEUE_KEY = "scrobbleQueue"
private const val MS_PER_SECOND = 1000L

/**
 * Scrobbles played songs to the server (and on to Last.fm or ListenBrainz): "now playing"
 * when a song starts, the submission once half of it, or four minutes, was really played
 * (see [ScrobbleRules]). Songs that only exist on this device are skipped. A submission
 * that fails (offline) is queued with its play time and sent again later.
 */
@Suppress("TooGenericExceptionCaught") // any failure of the server means "try again later"
class Scrobbler(
    private val activeServerProvider: ActiveServerProvider,
    private val musicServiceFactory: MusicServiceFactory,
    private val queue: ScrobbleQueue = ScrobbleQueue(PreferencesStore),
    private val now: () -> Long = System::currentTimeMillis,
    /** When set, plays that could not be sent wait in the shared outbox instead of the old text queue. */
    private val outbox: ScrobbleOutbox? = null
) : CoroutineScope by CoroutinePatterns.loggingScope(Dispatchers.IO) {
    private val tracker = ScrobbleTracker()
    private var current: Track? = null
    private var timer: Job? = null

    /** The player moved to [track] (null: nothing plays any more). */
    fun onTrackChanged(track: Track?, playing: Boolean) {
        // A song that was already long enough counts even if the user skipped right after.
        submitIfDue()
        timer?.cancel()
        current = track?.takeIf { ScrobbleRules.isScrobblable(it.id) }
        val scrobblable = current
        tracker.start(
            scrobblable?.id,
            scrobblable?.duration?.let { it * MS_PER_SECOND },
            now(),
            playing
        )
        if (scrobblable != null && enabled()) {
            if (playing) sendNowPlaying(scrobblable)
            scheduleSubmission()
        }
    }

    fun onPlayingChanged(playing: Boolean) {
        tracker.setPlaying(playing, now())
        timer?.cancel()
        val track = current ?: return
        if (!playing) {
            submitIfDue()
            return
        }
        if (!enabled()) return
        sendNowPlaying(track)
        scheduleSubmission()
        retryQueued()
    }

    fun onSpeedChanged(speed: Float) {
        tracker.setSpeed(speed, now())
        if (current != null && enabled()) scheduleSubmission()
    }

    private fun enabled() = activeServerProvider.isScrobblingEnabled()

    private fun scheduleSubmission() {
        val wait = tracker.msUntilDue(now()) ?: return
        timer?.cancel()
        timer = launch {
            delay(wait)
            submitIfDue()
        }
    }

    private fun submitIfDue() {
        val track = current ?: return
        if (!enabled() || !tracker.takeDue(now())) return
        val entry = PendingScrobble(serverIdOf(track), track.id, tracker.startedAtMs)
        launch {
            try {
                musicServiceFactory.getMusicService().scrobble(entry.trackId, true, entry.timeMs)
                Timber.i("Scrobbled submission for %s", track)
            } catch (all: Exception) {
                Timber.i(all, "Queued scrobble of %s for later", track)
                if (outbox != null) outbox.queue(entry) else queue.add(entry)
            }
        }
    }

    private fun sendNowPlaying(track: Track) {
        launch {
            try {
                musicServiceFactory.getMusicService().scrobble(track.id, false)
            } catch (all: Exception) {
                Timber.i(all, "Failed to send now playing for %s", track)
            }
        }
    }

    /** Sends what an earlier offline period left behind. */
    fun retryQueued() {
        if (!enabled() || activeServerProvider.isOffline()) return
        if (outbox != null) {
            launch {
                val run = outbox.flush()
                if (run.sent > 0) Timber.i("Sent %d queued scrobbles", run.sent)
            }
            return
        }
        if (queue.size() == 0) return
        launch {
            val sent = queue.flush(activeServerProvider.getSelectedServerId()) {
                musicServiceFactory.getMusicService().scrobble(it.trackId, true, it.timeMs)
            }
            if (sent > 0) Timber.i("Sent %d queued scrobbles", sent)
        }
    }

    private fun serverIdOf(track: Track): Int =
        if (track.serverId > 0) track.serverId else activeServerProvider.getSelectedServerId()

    private object PreferencesStore : ScrobbleQueue.Store {
        override fun read(): String = Settings.preferences.getString(QUEUE_KEY, "").orEmpty()
        override fun write(value: String) {
            Settings.preferences.edit().putString(QUEUE_KEY, value).apply()
        }
    }
}
