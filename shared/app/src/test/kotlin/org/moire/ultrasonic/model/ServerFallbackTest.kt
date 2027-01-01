package org.moire.ultrasonic.model

import androidx.test.core.app.ApplicationProvider
import java.net.ConnectException
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.any
import org.mockito.kotlin.eq
import org.mockito.kotlin.mock
import org.mockito.kotlin.never
import org.mockito.kotlin.verify
import org.moire.ultrasonic.service.OfflineException
import org.moire.ultrasonic.util.CommunicationError
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class ServerFallbackTest {
    private val communicationError: CommunicationError = mock()
    private val model = GenericListModel(
        ApplicationProvider.getApplicationContext(),
        mock(),
        mock(),
        communicationError
    )

    @Test
    fun `an unreachable server gives null, so the list can show local music`() {
        val result = model.serverOrNull<List<String>> { throw ConnectException("refused") }

        assertNull(result)
        verify(communicationError).handleError(any(), any(), eq(true), any())
    }

    @Test
    fun `a reachable server passes its answer through`() {
        assertEquals(listOf("A"), model.serverOrNull { listOf("A") })
        verify(communicationError, never()).handleError(any(), any(), any(), any())
    }

    @Test(expected = IllegalStateException::class)
    fun `other errors are not hidden`() {
        model.serverOrNull<Unit> { throw IllegalStateException("bad answer") }
    }

    @Test
    fun `an offline service gives null with the standard message, so local stars still show`() {
        val result = model.serverOrNull<List<String>> {
            throw OfflineException("Starred not available in offline mode")
        }

        assertNull(result)
        verify(communicationError).announceOffline(any())
        verify(communicationError, never()).handleError(any(), any(), any(), any())
    }
}
