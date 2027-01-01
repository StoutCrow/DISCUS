package org.moire.ultrasonic.api.subsonic

import org.amshove.kluent.`should be equal to`
import org.junit.Test

/**
 * Integration test for [SubsonicAPIClient] for the OpenSubsonic getLyricsBySongId() call.
 */
class SubsonicApiGetLyricsBySongIdTest : SubsonicAPIClientTest() {
    @Test
    fun `Should handle error response`() {
        checkErrorCallParsed(mockWebServerRule) {
            client.api.getLyricsBySongId("id").execute()
        }
    }

    @Test
    fun `Should handle ok response`() {
        mockWebServerRule.enqueueResponse("get_lyrics_by_song_id_ok.json")

        val response = client.api.getLyricsBySongId("id").execute()

        assertResponseSuccessful(response)
        val lyrics = response.body()!!.lyricsList.structuredLyrics
        lyrics.size `should be equal to` 2
        with(lyrics[0]) {
            displayArtist `should be equal to` "Test Artist"
            synced `should be equal to` true
            offset `should be equal to` -100L
            line.size `should be equal to` 2
            line[1].start `should be equal to` 2500L
            line[1].value `should be equal to` "Second line"
        }
        with(lyrics[1]) {
            synced `should be equal to` false
            line[0].start `should be equal to` null
        }
    }

    @Test
    fun `Should read word times`() {
        mockWebServerRule.enqueueResponse("get_lyrics_by_song_id_enhanced.json")

        val response = client.api.getLyricsBySongId("id").execute()

        assertResponseSuccessful(response)
        val lyrics = response.body()!!.lyricsList.structuredLyrics
        lyrics.map { it.kind } `should be equal to` listOf("main", "translation")
        with(lyrics[0].cueLine.single()) {
            index `should be equal to` 0
            value `should be equal to` "Hello"
            cue.map { it.byteStart } `should be equal to` listOf(0, 2)
            cue[1].start `should be equal to` 1400L
            cue[1].end `should be equal to` 1800L
        }
    }

    @Test
    fun `Should ask for word times`() {
        mockWebServerRule.assertRequestParam(
            responseResourceName = "get_lyrics_by_song_id_ok.json",
            expectedParam = "enhanced=true"
        ) {
            client.api.getLyricsBySongId("song-1").execute()
        }
    }

    @Test
    fun `Should pass id param in request`() {
        mockWebServerRule.assertRequestParam(
            responseResourceName = "get_lyrics_by_song_id_ok.json",
            expectedParam = "id=song-1"
        ) {
            client.api.getLyricsBySongId("song-1").execute()
        }
    }
}
