/*
 * LockButtonsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.os.Bundle
import androidx.media3.session.SessionCommand
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.service.LockButton.FORWARD
import org.moire.ultrasonic.service.LockButton.HEART
import org.moire.ultrasonic.service.LockButton.NONE
import org.moire.ultrasonic.service.LockButton.REPEAT
import org.moire.ultrasonic.service.LockButton.SHUFFLE
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class LockButtonsTest {
    private val commands = mapOf(
        "heart" to PlaybackService.CUSTOM_COMMAND_TOGGLE_HEART_OFF,
        "shuffle" to PlaybackService.CUSTOM_COMMAND_SHUFFLE,
        "repeat" to PlaybackService.CUSTOM_COMMAND_REPEAT_MODE,
        "gap" to PlaybackService.CUSTOM_COMMAND_PLACEHOLDER
    )

    private fun arranged(left: LockButton, right: LockButton) = LockButtonNotification.arrange(
        listOf("previous", "play", "next", "gap", "heart", "shuffle", "repeat"),
        left,
        right
    ) { name -> commands[name]?.let { SessionCommand(it, Bundle.EMPTY) } }

    @Test
    fun `the chosen two come first and the others follow for cars`() {
        assertEquals(
            listOf(HEART, SHUFFLE, REPEAT),
            LockButtonSettings.order(HEART, SHUFFLE)
        )
        assertEquals(
            listOf(NONE, FORWARD, HEART, SHUFFLE, REPEAT),
            LockButtonSettings.order(NONE, FORWARD)
        )
        assertEquals(
            listOf(HEART, NONE, SHUFFLE, REPEAT),
            LockButtonSettings.order(HEART, HEART)
        )
    }

    @Test
    fun `up to Android 12 they stand on both sides of the player's own`() {
        assertEquals(
            listOf("heart", "previous", "play", "next", "shuffle"),
            arranged(HEART, SHUFFLE)
        )
        assertEquals(listOf("previous", "play", "next", "repeat"), arranged(NONE, REPEAT))
        assertEquals(listOf("heart", "previous", "play", "next"), arranged(HEART, HEART))
    }

    @Test
    fun `an unknown saved name gives the default`() {
        assertEquals(HEART, LockButton.parse("OLD", HEART))
    }
}
