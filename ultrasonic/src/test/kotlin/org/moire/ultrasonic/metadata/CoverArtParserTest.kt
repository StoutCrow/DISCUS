package org.moire.ultrasonic.metadata

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class CoverArtParserTest {
    // Hand-written sample in the shape of a Cover Art Archive listing; not a real record.
    private val listing = """
    {"release": "http://musicbrainz.org/release/rel-1", "images": [
      {"id": "200", "types": ["Back"], "comment": "", "image": "http://coverartarchive.org/release/rel-1/200.jpg",
       "thumbnails": {"250": "http://coverartarchive.org/release/rel-1/200-250.jpg",
                      "500": "https://coverartarchive.org/release/rel-1/200-500.jpg"}},
      {"id": "100", "types": ["Front"], "comment": "Deluxe", "front": true,
       "image": "https://coverartarchive.org/release/rel-1/100.jpg",
       "thumbnails": {"small": "http://coverartarchive.org/release/rel-1/100-250.jpg",
                      "large": "http://coverartarchive.org/release/rel-1/100-500.jpg"}},
      {"id": "300", "types": ["Booklet"], "thumbnails": {}}
    ]}
    """

    @Test
    fun `front cover comes first and urls are https`() {
        val images = CoverArtParser.parse(listing)

        // the booklet page has no url at all, so it is dropped
        assertEquals(listOf("100", "200"), images.map { it.id })
        assertTrue(images[0].isFront)
        assertEquals("Deluxe", images[0].comment)
        assertEquals("https://coverartarchive.org/release/rel-1/100-250.jpg", images[0].thumb250)
        assertEquals("https://coverartarchive.org/release/rel-1/100-500.jpg", images[0].thumb500)
        assertEquals("https://coverartarchive.org/release/rel-1/200-250.jpg", images[1].thumb250)
        assertFalse(images[1].isFront)
        assertNull(images[1].comment)
    }

    @Test
    fun `image without any url is dropped, empty listing gives empty list`() {
        assertTrue(CoverArtParser.parse("""{"images": [{"id": "1", "types": []}]}""").isEmpty())
        assertTrue(CoverArtParser.parse("{}").isEmpty())
    }
}
