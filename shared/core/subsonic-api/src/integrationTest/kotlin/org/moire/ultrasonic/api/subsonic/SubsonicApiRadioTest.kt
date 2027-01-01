package org.moire.ultrasonic.api.subsonic

import org.amshove.kluent.`should be equal to`
import org.junit.Test

/**
 * Integration test for [SubsonicAPIClient] for getSimilarSongs2() and getTopSongs().
 */
class SubsonicApiRadioTest : SubsonicAPIClientTest() {
    @Test
    fun `Similar songs should handle error response`() {
        checkErrorCallParsed(mockWebServerRule) {
            client.api.getSimilarSongs2("id").execute()
        }
    }

    @Test
    fun `Similar songs should parse songs and replayGain`() {
        mockWebServerRule.enqueueResponse("get_similar_songs2_ok.json")

        val response = client.api.getSimilarSongs2("id").execute()

        assertResponseSuccessful(response)
        val songs = response.body()!!.songsList
        songs.size `should be equal to` 2
        songs[0].id `should be equal to` "s1"
        songs[0].replayGain!!.trackGain `should be equal to` -6.5f
        songs[0].replayGain!!.trackPeak `should be equal to` 0.98f
        songs[1].replayGain `should be equal to` null
    }

    @Test
    fun `Similar songs should pass id and count`() {
        mockWebServerRule.assertRequestParam(
            responseResourceName = "get_similar_songs2_ok.json",
            expectedParam = "id=seed&count=30"
        ) {
            client.api.getSimilarSongs2("seed", 30).execute()
        }
    }

    @Test
    fun `Top songs should handle error response`() {
        checkErrorCallParsed(mockWebServerRule) {
            client.api.getTopSongs("Artist").execute()
        }
    }

    @Test
    fun `Top songs should parse songs`() {
        mockWebServerRule.enqueueResponse("get_top_songs_ok.json")

        val response = client.api.getTopSongs("Artist").execute()

        assertResponseSuccessful(response)
        response.body()!!.songsList.map { it.id } `should be equal to` listOf("t1", "t2")
    }

    @Test
    fun `Top songs should pass artist and count`() {
        mockWebServerRule.assertRequestParam(
            responseResourceName = "get_top_songs_ok.json",
            expectedParam = "artist=Some%20Band&count=20"
        ) {
            client.api.getTopSongs("Some Band", 20).execute()
        }
    }
}
