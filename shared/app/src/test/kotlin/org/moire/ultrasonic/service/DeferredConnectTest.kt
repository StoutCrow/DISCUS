/*
 * DeferredConnectTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import androidx.media3.session.MediaController
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.amshove.kluent.shouldBeEqualTo
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.mock
import org.robolectric.RobolectricTestRunner
import org.robolectric.shadows.ShadowLooper

/** The playback service must not be created while the first screen is being built. */
@RunWith(RobolectricTestRunner::class)
class DeferredConnectTest {
    private class CountingProvider(private val controller: MediaController) :
        MediaControllerProvider {
        var connects = 0
        override val connection: StateFlow<ControllerConnection> =
            MutableStateFlow(ControllerConnection.Disconnected)
        override var current: MediaController? = null
        override fun connect(onConnected: (MediaController) -> Unit) {
            connects++
        }

        override suspend fun awaitController(): MediaController = controller
        override fun release() {}
    }

    @Test
    fun `manager does not connect until the connect is scheduled`() {
        val provider = CountingProvider(mock())
        var scheduled: (() -> Unit)? = null
        MediaPlayerManager(provider) { scheduled = it }
        provider.connects shouldBeEqualTo 0
        scheduled!!.invoke()
        provider.connects shouldBeEqualTo 1
    }
}
