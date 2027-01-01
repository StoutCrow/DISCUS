package org.moire.ultrasonic.api.subsonic

import org.amshove.kluent.`should be equal to`
import org.junit.Test

/** Integration test for the calls that keep the queue on the server. */
class SubsonicApiPlayQueueTest : SubsonicAPIClientTest() {
    @Test
    fun `Should read the queue with its place and who left it`() {
        mockWebServerRule.enqueueResponse("get_play_queue_by_index_ok.json")

        val response = client.api.getPlayQueueByIndex().execute()

        assertResponseSuccessful(response)
        with(response.body()!!.playQueueByIndex!!) {
            entriesList.map { it.id } `should be equal to` listOf("a", "b")
            currentIndex `should be equal to` 1
            position `should be equal to` 61_500L
            changed `should be equal to` "2026-12-23T18:00:00.123456789Z"
            changedBy `should be equal to` "DiscusDesktop"
        }
    }

    @Test
    fun `Should send the songs in the body, in their order`() {
        mockWebServerRule.enqueueResponse("ping_ok.json")

        client.api.savePlayQueueByIndex(listOf("a", "b", "a"), 2, 5_000).execute()

        val request = mockWebServerRule.mockWebServer.takeRequest()
        request.method `should be equal to` "POST"
        request.body.readUtf8() `should be equal to` "id=a&id=b&id=a&currentIndex=2&position=5000"
    }
}
