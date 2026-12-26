/*
 * LyricsDelayTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

import android.app.Application
import androidx.test.core.app.ApplicationProvider
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.audiofx.SoundOutput
import org.moire.ultrasonic.service.bootstrapTestUApp
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class LyricsDelayTest {
    private val context get() = ApplicationProvider.getApplicationContext<Application>()

    @Test
    fun `each speaker keeps its own, and the lyrics follow the one in use`() {
        bootstrapTestUApp()
        val here = SoundOutput.current(context)
        val boom = SoundOutput(SoundOutput.Kind.BLUETOOTH, "Boom")
        LyricsDelay.set(boom, 250)
        assertEquals(0, LyricsDelay.of(here))
        assertEquals(5000, LyricsDelay.heard(5000))
        LyricsDelay.set(here, 200)
        assertEquals(4800, LyricsDelay.heard(5000))
        assertEquals(250, LyricsDelay.of(boom))
        LyricsDelay.set(here, -9000)
        assertEquals(7000, LyricsDelay.heard(5000))
        LyricsDelay.set(here, 0)
        assertEquals(5000, LyricsDelay.heard(5000))
    }
}
