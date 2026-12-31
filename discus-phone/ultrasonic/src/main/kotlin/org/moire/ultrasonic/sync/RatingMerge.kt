/*
 * RatingMerge.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

/** What one server does with our ratings. */
enum class SyncMode {
    /** Never read or write this server's ratings. */
    OFF,

    /** Send our edits and take its changes (default for the active server). */
    MIRROR,

    /** Read the server's values into the overlay; never write to it. */
    PULL_ONLY,

    /** Send our edits; never read the server's values. */
    PUSH_ONLY;

    val canPush: Boolean get() = this == MIRROR || this == PUSH_ONLY
    val canPull: Boolean get() = this == MIRROR || this == PULL_ONLY

    companion object {
        fun parse(value: String?): SyncMode = entries.firstOrNull { it.name == value } ?: OFF
    }
}

/** The two things we sync per song. They have separate bases and separate decisions. */
enum class SyncField { RATING, STAR }

/** Rating 0 and null both mean "no rating"; this is the one place that folds them together. */
fun normalizeRating(value: Int?): Int? = value?.takeIf { it in 1..MAX_STARS }

const val MAX_STARS = 5

/** What to do for one field of one song on one server. */
enum class MergeAction {
    /** Both sides agree, or there is nothing we may do. */
    NONE,

    /** Write the device value to the server. */
    PUSH,

    /** Write the server value into the overlay. */
    PULL,

    /** First time this song is linked and the sides differ: leave both alone. */
    SKIP
}

/** The result of [RatingMerge.decide]. [value] is what the target should hold afterwards. */
data class MergeDecision<T>(
    val action: MergeAction,
    val value: T?,
    /** Both sides changed since the base and differ. */
    val conflict: Boolean = false,
    /** There was no base: this song was never synced with this server. */
    val firstLink: Boolean = false
)

/** Three-way comparison of the device value, the server value and the last agreed value. */
object RatingMerge {
    /**
     * [hasBase] is false the first time a song is linked with a server: then nothing is ever
     * pushed, and the server value is only taken where the device has none
     * ([importIntoUnrated], the default the dry run offers).
     */
    @Suppress("LongParameterList")
    fun <T> decide(
        hasBase: Boolean,
        base: T?,
        local: T?,
        remote: T?,
        mode: SyncMode,
        serverIsMaster: Boolean,
        importIntoUnrated: Boolean = true
    ): MergeDecision<T> = when {
        mode == SyncMode.OFF || local == remote -> MergeDecision(MergeAction.NONE, local)

        !hasBase -> firstLink(local, remote, mode, importIntoUnrated)

        else -> {
            val localChanged = local != base
            val remoteChanged = remote != base
            when {
                localChanged && !remoteChanged -> push(local, mode)
                remoteChanged && !localChanged -> pull(remote, local, mode)
                else -> conflict(local, remote, mode, serverIsMaster)
            }
        }
    }

    private fun <T> firstLink(
        local: T?,
        remote: T?,
        mode: SyncMode,
        importIntoUnrated: Boolean
    ): MergeDecision<T> = if (mode.canPull && importIntoUnrated &&
        (isUnset(local) to isUnset(remote)) == (true to false)
    ) {
        MergeDecision(MergeAction.PULL, remote, firstLink = true)
    } else {
        MergeDecision(MergeAction.SKIP, local, firstLink = true)
    }

    private fun <T> push(local: T?, mode: SyncMode) = if (mode.canPush) {
        MergeDecision(
            MergeAction.PUSH,
            local
        )
    } else {
        MergeDecision(MergeAction.NONE, local)
    }

    private fun <T> pull(remote: T?, local: T?, mode: SyncMode) = if (mode.canPull) {
        MergeDecision(
            MergeAction.PULL,
            remote
        )
    } else {
        MergeDecision(MergeAction.NONE, local)
    }

    private fun <T> conflict(
        local: T?,
        remote: T?,
        mode: SyncMode,
        master: Boolean
    ): MergeDecision<T> {
        val serverWins = when (mode) {
            SyncMode.PULL_ONLY -> true
            SyncMode.PUSH_ONLY -> false
            else -> master
        }
        return if (serverWins) {
            MergeDecision(MergeAction.PULL, remote, conflict = true)
        } else {
            MergeDecision(MergeAction.PUSH, local, conflict = true)
        }
    }

    // null and false and 0 all mean "not set" for the first-link rule.
    private fun isUnset(value: Any?): Boolean = value == null || value == false || value == 0
}
