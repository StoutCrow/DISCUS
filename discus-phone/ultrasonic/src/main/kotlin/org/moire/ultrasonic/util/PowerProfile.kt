/*
 * PowerProfile.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

/**
 * How much work the app may do (docs: ANDROID-BUILD-PLAN.md section 1). A profile changes how
 * often and how big, never what is shown: that is the [UiMode]'s job.
 *
 * The order of the entries is the cost order: a later entry is cheaper. [compareTo] therefore
 * reads "is cheaper than", and the cheaper of two profiles is [maxOf].
 */
enum class PowerProfile(val key: String, val budget: PowerBudget) {
    PERFORMANCE(
        "performance",
        PowerBudget(
            minProgressIntervalMs = 0,
            minLyricsTickMs = 0,
            animations = true,
            maxCoverPx = Int.MAX_VALUE,
            thumbPx = 144,
            crossfadeStepMs = 50,
            searchDebounceMs = 250,
            stateWriteMs = 15_000,
            coverPrefetch = 3,
            maxParallelDownloads = Int.MAX_VALUE,
            reconcileIntervalHours = 3
        )
    ),

    /** Today's numbers: an install that never touches the setting sees no change. */
    BALANCED(
        "balanced",
        PowerBudget(
            minProgressIntervalMs = 0,
            minLyricsTickMs = 0,
            animations = true,
            maxCoverPx = Int.MAX_VALUE,
            thumbPx = 144,
            crossfadeStepMs = 100,
            searchDebounceMs = 250,
            stateWriteMs = 30_000,
            coverPrefetch = 1,
            maxParallelDownloads = Int.MAX_VALUE,
            reconcileIntervalHours = 12
        )
    ),
    BATTERY_SAVER(
        "battery_saver",
        PowerBudget(
            minProgressIntervalMs = 1000,
            minLyricsTickMs = 500,
            animations = false,
            maxCoverPx = 512,
            thumbPx = 96,
            crossfadeStepMs = 250,
            searchDebounceMs = 400,
            stateWriteMs = 60_000,
            coverPrefetch = 0,
            maxParallelDownloads = 1,
            reconcileIntervalHours = 48
        )
    );

    companion object {
        /** Unknown or missing values mean [BALANCED], so existing installs keep today's numbers. */
        fun parse(key: String?): PowerProfile = entries.firstOrNull { it.key == key } ?: BALANCED
    }
}

/**
 * The parameter table of one [PowerProfile]: caps that can only make the app cheaper than its
 * [UiMode] allows, never richer. Int.MAX_VALUE and 0 mean "no cap" for maxima and minima.
 *
 * @property minProgressIntervalMs groove and progress refresh, at least this long
 * @property minLyricsTickMs synced lyrics position check, at least this long
 * @property animations motion allowed at all (the mode can still switch it off)
 * @property maxCoverPx largest decoded cover bitmap
 * @property thumbPx decoded size of row thumbnails
 * @property crossfadeStepMs volume ramp step of crossfade and the sleep fade
 * @property searchDebounceMs wait after the last key before searching
 * @property stateWriteMs queue/state persistence while playing (events always write)
 * @property coverPrefetch covers fetched ahead of the queue position
 * @property maxParallelDownloads cap on the user's parallel downloads setting
 * @property reconcileIntervalHours background sync of ratings, playlists and capabilities
 */
data class PowerBudget(
    val minProgressIntervalMs: Long,
    val minLyricsTickMs: Long,
    val animations: Boolean,
    val maxCoverPx: Int,
    val thumbPx: Int,
    val crossfadeStepMs: Long,
    val searchDebounceMs: Long,
    val stateWriteMs: Long,
    val coverPrefetch: Int,
    val maxParallelDownloads: Int,
    val reconcileIntervalHours: Int
)

/** The mode's values, each lowered to the [budget] where the budget is cheaper. */
fun UiProfile.cappedBy(budget: PowerBudget): UiProfile = copy(
    fades = fades && budget.animations,
    animations = animations && budget.animations,
    richMotion = richMotion && budget.animations,
    maxCoverPx = minOf(maxCoverPx, budget.maxCoverPx),
    progressIntervalMs = maxOf(progressIntervalMs, budget.minProgressIntervalMs),
    lyricsTickMs = maxOf(lyricsTickMs, budget.minLyricsTickMs)
)

/** Cost classes of features (plan section 1.5). */
enum class Cost {
    /** No steady cost: a value, a label. */
    FREE,

    /** Costs only when the user opens or starts it; allowed in every profile. */
    ON_DEMAND,

    /** Runs without the user; must pass [PowerGate.allows] before it starts. */
    BACKGROUND
}

/** Every feature that does work on its own. A new timer, job, receiver or callback adds one. */
enum class FeatureId {
    RATING_FLUSH,
    RECONCILE_SYNC,
    LIBRARY_SCAN,
    LIBRARY_OBSERVER,
    TAG_READS,
    COVER_PREFETCH,
    NEXT_TRACK_WARM,
    AUTO_DOWNLOAD,
    SCROBBLE_NOW_PLAYING,
    SCROBBLE_FLUSH,
    CAPABILITY_PROBE
}

/**
 * When a feature may run. [disabledIn]: never in these profiles. [unmeteredIn]: in these
 * profiles only on an unmetered network. [chargingIn]: in these profiles only while charging.
 */
data class FeatureRule(
    val cost: Cost,
    val disabledIn: Set<PowerProfile> = emptySet(),
    val unmeteredIn: Set<PowerProfile> = emptySet(),
    val chargingIn: Set<PowerProfile> = emptySet()
) {
    val hasConstraints: Boolean
        get() = disabledIn.isNotEmpty() || unmeteredIn.isNotEmpty() || chargingIn.isNotEmpty()
}

private val ALL_PROFILES = PowerProfile.entries.toSet()
private val SAVER = setOf(PowerProfile.BATTERY_SAVER)

/** The cost registry; `when` makes a missing [FeatureId] a compile error. */
fun ruleOf(id: FeatureId): FeatureRule = when (id) {
    // User actions, a few hundred bytes: always at once, also on metered networks.
    FeatureId.RATING_FLUSH -> FeatureRule(Cost.ON_DEMAND)

    FeatureId.RECONCILE_SYNC ->
        FeatureRule(Cost.BACKGROUND, unmeteredIn = ALL_PROFILES, chargingIn = SAVER)

    FeatureId.LIBRARY_SCAN -> FeatureRule(Cost.BACKGROUND, chargingIn = SAVER)

    FeatureId.LIBRARY_OBSERVER -> FeatureRule(Cost.BACKGROUND, disabledIn = SAVER)

    FeatureId.TAG_READS -> FeatureRule(Cost.BACKGROUND, chargingIn = SAVER)

    FeatureId.COVER_PREFETCH ->
        FeatureRule(Cost.BACKGROUND, disabledIn = SAVER, unmeteredIn = ALL_PROFILES)

    FeatureId.NEXT_TRACK_WARM -> FeatureRule(
        Cost.BACKGROUND,
        disabledIn = setOf(PowerProfile.BALANCED, PowerProfile.BATTERY_SAVER),
        unmeteredIn = ALL_PROFILES
    )

    FeatureId.AUTO_DOWNLOAD ->
        FeatureRule(Cost.BACKGROUND, unmeteredIn = ALL_PROFILES, chargingIn = ALL_PROFILES)

    FeatureId.SCROBBLE_NOW_PLAYING -> FeatureRule(Cost.BACKGROUND, disabledIn = SAVER)

    // shortcut: Saver also flushes once 10 are queued; the scrobble queue owns that count.
    FeatureId.SCROBBLE_FLUSH -> FeatureRule(Cost.BACKGROUND, unmeteredIn = SAVER)

    FeatureId.CAPABILITY_PROBE -> FeatureRule(Cost.BACKGROUND, unmeteredIn = SAVER)
}
