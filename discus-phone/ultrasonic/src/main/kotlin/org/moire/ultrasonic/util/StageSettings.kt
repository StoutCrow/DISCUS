/*
 * StageSettings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import org.moire.ultrasonic.view.ShelfMood
import org.moire.ultrasonic.view.analog.AnalogLook
import org.moire.ultrasonic.view.analog.DeckDress
import org.moire.ultrasonic.view.analog.DeckFinish
import org.moire.ultrasonic.view.analog.RecordColour

/** Analog mode, and the player in full screen. */
object StageSettings {
    private const val LOOK = "car_look"
    private const val ANALOG = "stage_analog"
    private const val AFTER_S = "30"
    private var lookKey by StringSetting(LOOK, AnalogLook.VINYL.key)
    private var after by StringSetting("stage_after", AFTER_S)

    var analog by BooleanSetting(ANALOG, false)
    var eraDependent by BooleanSetting("stage_era_dependent", false)

    /** The last of the three machines. */
    var look: AnalogLook
        get() = AnalogLook.parse(lookKey)
        set(value) {
            lookKey = value.key
        }

    private var finishKey by StringSetting("deck_finish", DeckFinish.WALNUT.key)
    private var recordKey by StringSetting("deck_record", RecordColour.BLACK.key)

    var finish: DeckFinish
        get() = DeckFinish.parse(finishKey)
        set(value) {
            finishKey = value.key
        }
    var record: RecordColour
        get() = RecordColour.parse(recordKey)
        set(value) {
            recordKey = value.key
        }
    val dress get() = DeckDress(finish, record)

    /** The machine that plays, or null for the cover. */
    val lookNow: AnalogLook? get() = look.takeIf { analog && UiModes.current == UiMode.COMPLEX }

    /** Resolves the active machine, respecting [eraDependent] when enabled. */
    fun resolveLook(year: Int?, isMixtape: Boolean = false): AnalogLook? {
        if (!analog || UiModes.current != UiMode.COMPLEX) return null
        return if (eraDependent) AnalogLook.forEra(year, isMixtape, look) else look
    }

    /** Zero: never by itself. */
    val afterSeconds: Int get() = after.toIntOrNull() ?: 0
    private var shelfMoodKey by StringSetting("shelf_mood", ShelfMood.WARM.key)
    var shelfMood: ShelfMood
        get() = ShelfMood.parse(shelfMoodKey)
        set(value) {
            shelfMoodKey = value.key
        }
    var clock by BooleanSetting("car_clock", true)
    var details by BooleanSetting("stage_details", true)
    var lyrics by BooleanSetting("stage_lyrics", true)
    var quality by BooleanSetting("stage_quality", true)
    var upNext by BooleanSetting("stage_up_next", true)
    var awake by BooleanSetting("stage_awake", true)
}
