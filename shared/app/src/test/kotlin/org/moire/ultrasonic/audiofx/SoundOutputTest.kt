/*
 * SoundOutputTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.audiofx

import android.media.AudioDeviceInfo
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Test

class SoundOutputTest {
    private val phone = AudioDeviceInfo.TYPE_BUILTIN_SPEAKER to "SM-A115"
    private val earpiece = AudioDeviceInfo.TYPE_BUILTIN_EARPIECE to "SM-A115"
    private val cable = AudioDeviceInfo.TYPE_WIRED_HEADPHONES to "SM-A115"

    private fun speaker(name: String) = AudioDeviceInfo.TYPE_BLUETOOTH_A2DP to name

    @Test
    fun `music goes to a bluetooth speaker before a cable, and to a cable before the phone`() {
        val boom = SoundOutput(SoundOutput.Kind.BLUETOOTH, "Boom")
        assertEquals(boom, SoundOutput.choose(listOf(earpiece, phone, cable, speaker("Boom"))))
        assertEquals(
            SoundOutput(SoundOutput.Kind.CABLE),
            SoundOutput.choose(listOf(phone, cable))
        )
        assertEquals(
            SoundOutput(SoundOutput.Kind.PHONE),
            SoundOutput.choose(listOf(earpiece, phone))
        )
        assertEquals(SoundOutput(SoundOutput.Kind.PHONE), SoundOutput.choose(emptyList()))
    }

    @Test
    fun `two speakers are not one`() {
        assertNotEquals(
            SoundOutput.choose(listOf(speaker("Kitchen"))).key,
            SoundOutput.choose(listOf(speaker("Car"))).key
        )
    }

    @Test
    fun `a sound is read back as it was saved`() {
        val sound = EqualizerSound(true, -1, listOf(300, 0, -1500))
        assertEquals(sound, EqualizerSound.decode(sound.encode()))
        assertNull(EqualizerSound.decode(null))
        assertNull(EqualizerSound.decode("true;x;1"))
        assertNull(EqualizerSound.decode("true;1;1,b"))
    }
}
