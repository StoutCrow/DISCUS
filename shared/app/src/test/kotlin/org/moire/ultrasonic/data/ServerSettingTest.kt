package org.moire.ultrasonic.data

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ServerSettingTest {

    @Test
    fun `toString never contains the password or the address`() {
        val setting = ServerSetting().apply {
            name = "Home"
            url = "https://music.example.test/music"
            userName = "someone"
            password = "s3cret-Pass+word/="
        }

        val text = setting.toString()

        assertFalse(text.contains("s3cret-Pass+word/="))
        assertFalse(text.contains("example.test"))
        assertTrue(text.contains("<redacted>"))
        assertTrue(text.contains("someone"))
    }
}
