/*
 * RatingManager.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import androidx.media3.common.HeartRating
import androidx.media3.common.StarRating
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.data.LocalStars
import org.moire.ultrasonic.data.RatingUpdate
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.sync.RatingSync
import org.moire.ultrasonic.sync.ServerConfigSource
import org.moire.ultrasonic.sync.SongRef
import org.moire.ultrasonic.sync.SongRefs
import org.moire.ultrasonic.sync.SubmitResult
import org.moire.ultrasonic.sync.SyncMode
import org.moire.ultrasonic.util.CoroutinePatterns
import timber.log.Timber

/**
 * Subscribes to rating events and submits them.
 *
 * Songs go through [RatingSync] (the overlay first, then a queued change per server) when
 * sync is switched on for the server the song lives on, and always for songs on the SD card.
 * With sync off for a server (the default) a song is sent straight to its own server as before,
 * and the user still sees the failure toast if that fails. Only the manager should publish
 * RatingSubmitted events.
 *
 * [sync] and [configs] are lazy so the Room database is not opened while the app starts.
 */
@Suppress("LongParameterList")
class RatingManager(
    private val musicServiceFactory: MusicServiceFactory,
    private val localStars: LocalStars = LocalStars(),
    private val sync: Lazy<RatingSync>? = null,
    private val configs: Lazy<ServerConfigSource>? = null,
    private val activeServerId: () -> Int = { -1 },
    private val isOffline: () -> Boolean = { false },
    private val taste: Lazy<Taste>? = null
) : CoroutineScope by CoroutinePatterns.loggingScope(Dispatchers.Default) {
    private var ratingSubscription: Job? = null

    @Volatile
    var lastUpdate: RatingUpdate? = null

    init {
        ratingSubscription = launch {
            UltrasonicBus.ratingSubmitter.collect {
                submitRating(it)
            }
        }
    }

    internal fun submitRating(update: RatingUpdate) {
        // Don't submit the same rating twice. The marker is set immediately so that
        // identical updates arriving while this one is still in flight are suppressed.
        if (update.id == lastUpdate?.id && update.rating == lastUpdate?.rating) return
        lastUpdate = update

        launch {
            val success = withContext(Dispatchers.IO) {
                process(update).also { if (it) clearMark(update) }
            }

            // A failed submission must stay retryable: drop the dedupe marker, otherwise
            // submitting the exact same rating again would silently do nothing.
            if (!success) clearLastUpdate(update)

            UltrasonicBus.publishRatingPublished(update.copy(success = success))
        }
    }

    /** A heart stands above like and dislike, and none of them comes back when it goes. */
    @Suppress("TooGenericExceptionCaught") // the heart stands even so
    internal fun clearMark(update: RatingUpdate) {
        val track = update.track?.takeIf { update.rating is HeartRating } ?: return
        try {
            taste?.value?.set(track, null)
        } catch (e: Exception) {
            Timber.w(e, "The mark stays beside the heart")
        }
    }

    /** Does the work of one update on the calling (background) thread. True if it worked. */
    internal fun process(update: RatingUpdate): Boolean {
        val track = update.track
        val ref = track?.let { SongRefs.of(it, activeServerId()) }
        val sdTrack = isSdTrackId(update.id)

        if (sdTrack) {
            // SD-card songs don't exist on any server. The old heart store is still written so
            // the display fallback stays consistent.
            val rating = update.rating
            if (rating is HeartRating) localStars.set(update.id, rating.isHeart)
            val saved = ref != null && viaSync(ref, update) is SubmitResult.Saved
            return saved || rating is HeartRating
        }

        if (ref != null && track != null && useSync(ref)) {
            // NoKey (no tags and no id to key on) falls through to the direct call.
            if (viaSync(ref, update) is SubmitResult.Saved) return true
        }
        return sendDirect(update, track)
    }

    private fun useSync(ref: SongRef): Boolean {
        val source = configs?.value ?: return false
        if (sync == null || isOffline()) return false
        val serverId = ref.source.sourceId.toIntOrNull() ?: return false
        return source.config(serverId).mode != SyncMode.OFF
    }

    private fun viaSync(ref: SongRef, update: RatingUpdate): SubmitResult? {
        val engine = sync?.value ?: return null
        return when (val rating = update.rating) {
            is HeartRating -> engine.setStarred(ref, rating.isHeart)
            is StarRating -> engine.setRating(ref, rating.starRating.toInt())
            else -> null
        }
    }

    /** The old behaviour: straight to the server, but the song's own server, not the active one. */
    @Suppress("TooGenericExceptionCaught")
    private fun sendDirect(update: RatingUpdate, track: Track?): Boolean {
        val id = update.id
        Timber.i("Submitting rating to server: ${update.rating} for $id")
        return try {
            val own = track?.serverId?.takeIf { it > 0 && it != activeServerId() && !isOffline() }
            val service = if (own != null) {
                runBlocking { musicServiceFactory.forServer(own).musicService }
            } else {
                musicServiceFactory.getMusicService()
            }
            when (val rating = update.rating) {
                is HeartRating -> if (rating.isHeart) service.star(id) else service.unstar(id)
                is StarRating -> service.setRating(id, rating.starRating.toInt())
            }
            true
        } catch (all: Exception) {
            Timber.e(all)
            false
        }
    }

    @Synchronized
    private fun clearLastUpdate(update: RatingUpdate) {
        // Only clear if no newer rating was recorded in the meantime.
        if (lastUpdate == update) lastUpdate = null
    }
}
