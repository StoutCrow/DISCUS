package org.moire.ultrasonic.api.subsonic

import org.amshove.kluent.`should be equal to`
import org.junit.Test

/** Integration test for the OpenSubsonic getOpenSubsonicExtensions() call and createPlaylist's answer. */
class SubsonicApiOpenSubsonicExtensionsTest : SubsonicAPIClientTest() {
    @Test
    fun `Should handle error response`() {
        checkErrorCallParsed(mockWebServerRule) {
            client.api.getOpenSubsonicExtensions().execute()
        }
    }

    @Test
    fun `Should read the extensions and the server type`() {
        mockWebServerRule.enqueueResponse("get_open_subsonic_extensions_ok.json")

        val response = client.api.getOpenSubsonicExtensions().execute()

        assertResponseSuccessful(response)
        val body = response.body()!!
        body.type `should be equal to` "mock"
        body.serverVersion `should be equal to` "0.1"
        body.openSubsonicExtensions.map { it.name } `should be equal to` listOf(
            "songLyrics",
            "formPost"
        )
        body.openSubsonicExtensions[0].versions `should be equal to` listOf(1)
    }

    @Test
    fun `Should read the id of the created playlist`() {
        mockWebServerRule.enqueueResponse("create_playlist_with_playlist_ok.json")

        val response = client.api.createPlaylist(name = "Road trip").execute()

        assertResponseSuccessful(response)
        response.body()!!.playlist.id `should be equal to` "pl-42"
    }

    @Test
    fun `Should leave the playlist id blank when the server returns none`() {
        mockWebServerRule.enqueueResponse("ping_ok.json")

        val response = client.api.createPlaylist(name = "Road trip").execute()

        assertResponseSuccessful(response)
        response.body()!!.playlist.id `should be equal to` ""
    }
}
