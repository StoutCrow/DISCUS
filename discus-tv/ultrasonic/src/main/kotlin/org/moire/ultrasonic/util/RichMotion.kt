/*
 * RichMotion.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import android.animation.ValueAnimator
import android.app.ActivityManager
import androidx.core.content.getSystemService
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import org.moire.ultrasonic.app.UApp

/** The "Heavy animations" setting. [ALWAYS] overrides the weak phone check, never the battery. */
enum class RichMotionChoice(val key: String) {
    AUTO("auto"),
    ALWAYS("always"),
    OFF("off");

    companion object {
        fun parse(key: String?): RichMotionChoice = entries.firstOrNull { it.key == key } ?: AUTO
    }
}

/** Whether the heavy animations run, or the reason they don't. */
enum class RichMotionState { ON, SIMPLE_MODE, TURNED_OFF, ANDROID_OFF, SAVING_POWER, WEAK_PHONE }

/**
 * The one switch for Complex mode's heavy animations. They need the mode, the setting and
 * Android's own animations to be on, and they stop by themselves on a low battery, in battery
 * saver, on a warm phone and on phones with little memory.
 */
object RichMotion {
    const val KEY = "rich_motion"

    private var choice by StringSetting(KEY, RichMotionChoice.AUTO.key)

    // Phones sold with 3 GB report a little less than that; those with 2 GB stay below this.
    private const val WEAK_PHONE_BYTES = 2_500_000_000L

    val weakPhone: Boolean by lazy {
        val manager = UApp.applicationContext().getSystemService<ActivityManager>()
        val memory = ActivityManager.MemoryInfo()
        manager?.getMemoryInfo(memory)
        manager == null || manager.isLowRamDevice || memory.totalMem < WEAK_PHONE_BYTES
    }

    fun state(): RichMotionState = resolve(
        UiModes.profile,
        PowerProfiles.resolution(),
        RichMotionChoice.parse(choice),
        weakPhone,
        ValueAnimator.areAnimatorsEnabled()
    )

    /** Follows the mode and the phone's battery and heat while it is collected. */
    val states: Flow<RichMotionState>
        get() = combine(UiModes.mode, PowerMonitor.state) { _, _ -> state() }
            .distinctUntilChanged()

    val enabled: Flow<Boolean>
        get() = states.map { it == RichMotionState.ON }.distinctUntilChanged()

    /**
     * For motion that costs almost nothing, like the turning record: also on weak phones, but
     * never in Simple, on a low battery or with animations turned off.
     */
    val light: Flow<Boolean>
        get() = states.map { it == RichMotionState.ON || it == RichMotionState.WEAK_PHONE }
            .distinctUntilChanged()

    fun resolve(
        mode: UiProfile,
        power: PowerResolution,
        choice: RichMotionChoice,
        weakPhone: Boolean,
        androidAnimations: Boolean
    ): RichMotionState = when {
        !mode.richMotion -> RichMotionState.SIMPLE_MODE

        choice == RichMotionChoice.OFF -> RichMotionState.TURNED_OFF

        !androidAnimations -> RichMotionState.ANDROID_OFF

        // Background work is paused on a nearly empty battery and on a warm phone.
        !mode.cappedBy(power.profile.budget).richMotion || power.backgroundPaused ->
            RichMotionState.SAVING_POWER

        weakPhone && choice != RichMotionChoice.ALWAYS -> RichMotionState.WEAK_PHONE

        else -> RichMotionState.ON
    }
}
