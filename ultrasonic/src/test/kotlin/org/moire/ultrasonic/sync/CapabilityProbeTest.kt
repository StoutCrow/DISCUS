package org.moire.ultrasonic.sync

import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import java.io.IOException
import kotlinx.coroutines.runBlocking
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.doReturn
import org.mockito.kotlin.doThrow
import org.mockito.kotlin.mock
import org.moire.ultrasonic.api.subsonic.SubsonicError
import org.moire.ultrasonic.api.subsonic.SubsonicRESTException
import org.moire.ultrasonic.data.AppDatabase
import org.moire.ultrasonic.data.ServerSetting
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.OpenSubsonicInfo
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class CapabilityProbeTest {
    private lateinit var db: AppDatabase
    private var now = 10 * CapabilityProbe.RECHECK_MS
    private val service: MusicService = mock()

    @Before
    fun setUp() {
        db = Room.inMemoryDatabaseBuilder(
            ApplicationProvider.getApplicationContext(),
            AppDatabase::class.java
        ).allowMainThreadQueries().build()
        runBlocking { db.serverSettingDao().insert(server(1)) }
    }

    @After
    fun tearDown() = db.close()

    private fun server(id: Int) = ServerSetting(
        id = id,
        index = id,
        name = "S$id",
        url = "https://example.invalid",
        userName = "u",
        password = "p",
        jukeboxByDefault = false,
        allowSelfSignedCertificate = false,
        forcePlainTextPassword = false,
        musicFolderId = null,
        minimumApiVersion = null
    )

    private fun checker() = CapabilityChecker(db.serverSettingDao(), { service }, { now })

    private fun row() = runBlocking { db.serverSettingDao().findById(1)!! }

    @Test
    fun `due when never checked, after a day, or when the clock went back`() {
        CapabilityProbe.shouldProbe(null, now).shouldBeTrue()
        CapabilityProbe.shouldProbe(now - 1000, now).shouldBeFalse()
        CapabilityProbe.shouldProbe(now - CapabilityProbe.RECHECK_MS, now).shouldBeTrue()
        CapabilityProbe.shouldProbe(now + 5, now).shouldBeTrue()
    }

    @Test
    fun `missing method answers read as unsupported and other trouble as failed`() {
        CapabilityProbe.outcomeOf(IOException("Server error, code: 404")) shouldBeEqualTo
            ProbeOutcome.Unsupported
        CapabilityProbe.outcomeOf(IOException("Server error, code: 501")) shouldBeEqualTo
            ProbeOutcome.Unsupported
        CapabilityProbe.outcomeOf(
            SubsonicRESTException(SubsonicError.IncompatibleClientProtocolVersion)
        ) shouldBeEqualTo ProbeOutcome.Unsupported
        CapabilityProbe.outcomeOf(
            SubsonicRESTException(SubsonicError.IncompatibleServerProtocolVersion)
        ) shouldBeEqualTo ProbeOutcome.Unsupported
        CapabilityProbe.outcomeOf(
            SubsonicRESTException(SubsonicError.RequestedDataWasNotFound)
        ) shouldBeEqualTo
            ProbeOutcome.Unsupported
        CapabilityProbe.outcomeOf(IOException("timeout")) shouldBeEqualTo ProbeOutcome.Failed
        CapabilityProbe.outcomeOf(IOException("Server error, code: 500")) shouldBeEqualTo
            ProbeOutcome.Failed
        CapabilityProbe.outcomeOf(
            SubsonicRESTException(SubsonicError.WrongUsernameOrPassword)
        ) shouldBeEqualTo ProbeOutcome.Failed
    }

    @Test
    fun `a supported server stores its extensions, type and time`() = runBlocking<Unit> {
        org.mockito.kotlin.whenever(service.getOpenSubsonicExtensions()).doReturn(
            OpenSubsonicInfo("mock", "1.0", listOf("songLyrics", "formPost"))
        )
        checker().checkIfDue(1).shouldBeEqualTo(
            ProbeOutcome.Supported(
                OpenSubsonicInfo("mock", "1.0", listOf("songLyrics", "formPost"))
            )
        )
        row().let {
            CapabilityProbe.decode(it.openSubsonicExtensions) shouldBeEqualTo
                listOf("songLyrics", "formPost")
            it.serverType shouldBeEqualTo "mock"
            it.ratingSupport shouldBeEqualTo true
            it.lastCapabilityCheck shouldBeEqualTo now
        }
    }

    @Test
    fun `an unsupported server is marked and not asked again within a day`() = runBlocking<Unit> {
        org.mockito.kotlin.whenever(service.getOpenSubsonicExtensions())
            .doThrow(IOException("Server error, code: 404"))
        checker().checkIfDue(1) shouldBeEqualTo ProbeOutcome.Unsupported
        row().openSubsonicExtensions shouldBeEqualTo CapabilityProbe.UNSUPPORTED
        row().ratingSupport.shouldBeNull()

        now += CapabilityProbe.RECHECK_MS - 1
        checker().checkIfDue(1).shouldBeNull()
        now += 1
        checker().checkIfDue(1) shouldBeEqualTo ProbeOutcome.Unsupported
    }

    @Test
    fun `a network failure stores nothing so the next start asks again`() = runBlocking<Unit> {
        org.mockito.kotlin.whenever(service.getOpenSubsonicExtensions())
            .doThrow(IOException("timeout"))
        checker().checkIfDue(1) shouldBeEqualTo ProbeOutcome.Failed
        row().lastCapabilityCheck.shouldBeNull()
        row().openSubsonicExtensions.shouldBeNull()
    }

    @Test
    fun `a rating failure learned earlier is never turned back on`() = runBlocking<Unit> {
        db.serverSettingDao().update(row().also { it.ratingSupport = false })
        org.mockito.kotlin.whenever(service.getOpenSubsonicExtensions())
            .doReturn(OpenSubsonicInfo("mock", null, emptyList()))
        checker().checkIfDue(1)
        row().ratingSupport shouldBeEqualTo false
    }
}
