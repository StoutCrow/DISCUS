package org.moire.ultrasonic.log

import org.junit.Assert.assertEquals
import org.junit.Test

class TimberOkHttpLoggerTest {
    @Test
    fun `request lines lose the host and every credential`() {
        val line = "--> GET https://music.example.org:8443/music/rest/getAlbum.view" +
            "?id=al-1&u=alice&c=Discus&f=json&v=1.16.0&p=secret&t=abc&s=xyz"
        assertEquals(
            "--> GET https://<host>/music/rest/getAlbum.view" +
                "?id=al-1&u=*&c=Discus&f=json&v=1.16.0&p=*&t=*&s=*",
            TimberOkHttpLogger.redact(line)
        )
    }

    @Test
    fun `other lines are left alone`() {
        val line = "content-type: image/jpeg; size=350"
        assertEquals(line, TimberOkHttpLogger.redact(line))
    }
}
