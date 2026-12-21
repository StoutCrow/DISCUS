/*
 * ScrobbleOutbox.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

import android.content.SharedPreferences
import org.moire.ultrasonic.sync.NewOp
import org.moire.ultrasonic.sync.OpKind
import org.moire.ultrasonic.sync.Outbox
import org.moire.ultrasonic.sync.OutboxProcessor
import org.moire.ultrasonic.sync.OutboxRun

/**
 * The scrobble queue on the shared outbox: a play that could not be sent is stored with its own
 * server and play time, and sent again when the network is back. Blocking: call off the main thread.
 */
class ScrobbleOutbox(
    private val outbox: Lazy<Outbox>,
    private val processor: Lazy<OutboxProcessor>
) {
    /** Stores a play for later. The key holds the play time so two plays of a song never merge. */
    fun queue(entry: PendingScrobble) {
        outbox.value.enqueue(toOp(entry))
    }

    /** Sends the waiting scrobbles (and nothing else) of every server. */
    fun flush(): OutboxRun = processor.value.runDue(onlyKinds = setOf(OpKind.SCROBBLE))

    companion object {
        private const val LEGACY_KEY = "scrobbleQueue"

        /** The old queue as the app kept it in the preferences. */
        fun legacyQueue(prefs: SharedPreferences) = ScrobbleQueue(
            object : ScrobbleQueue.Store {
                override fun read(): String = prefs.getString(LEGACY_KEY, "").orEmpty()

                override fun write(value: String) {
                    prefs.edit().putString(LEGACY_KEY, value).apply()
                }
            }
        )

        fun toOp(entry: PendingScrobble) = NewOp(
            serverId = entry.serverId,
            kind = OpKind.SCROBBLE,
            targetKey = "${entry.trackId}@${entry.timeMs}",
            remoteId = entry.trackId,
            payload = entry.timeMs.toString()
        )

        /**
         * Moves the old text queue into the outbox: stores every entry first and forgets the
         * old queue only afterwards, so a crash in between loses nothing, and running it again
         * replaces the same rows instead of duplicating them. Returns how many were moved.
         */
        fun migrate(legacy: ScrobbleQueue, outbox: Outbox): Int {
            val entries = legacy.entries()
            if (entries.isEmpty()) return 0
            outbox.enqueueAll(entries.map(::toOp))
            legacy.clear()
            return entries.size
        }
    }
}
