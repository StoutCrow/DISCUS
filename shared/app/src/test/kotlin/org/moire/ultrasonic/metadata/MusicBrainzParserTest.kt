package org.moire.ultrasonic.metadata

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class MusicBrainzParserTest {
    // Small hand-written samples in the shape of MusicBrainz fmt=json; not real records.
    private val lookup = """
    {
      "id": "rec-1", "title": "Sample Song", "length": 215000,
      "first-release-date": "1999-05-17",
      "artist-credit": [
        {"name": "Alice", "joinphrase": " & ", "artist": {"id": "a-1", "name": "Alice A"}},
        {"name": "Bob", "joinphrase": "", "artist": {"id": "a-2", "name": "Bob B"}}
      ],
      "releases": [
        {"id": "rel-1", "title": "Sample Album", "date": "1999-06", "country": "GB",
         "status": "Official",
         "release-group": {"id": "rg-1", "first-release-date": "1999-05-17"}},
        {"id": "rel-2", "title": "Greatest Hits", "date": "2005"}
      ],
      "relations": [
        {"type": "producer", "target-type": "artist", "attributes": [],
         "artist": {"id": "a-3", "name": "Carol C"}},
        {"type": "instrument", "target-type": "artist", "attributes": ["guitar", "bass"],
         "artist": {"id": "a-4", "name": "Dan D"}},
        {"type": "performance", "target-type": "work",
         "work": {"title": "Sample Work", "relations": [
           {"type": "composer", "target-type": "artist",
            "artist": {"id": "a-5", "name": "Eve E"}},
           {"type": "lyricist", "target-type": "artist",
            "artist": {"id": "a-5", "name": "Eve E"}}
         ]}},
        {"type": "producer", "target-type": "artist", "attributes": [],
         "artist": {"id": "a-3", "name": "Carol C"}},
        {"type": "recording of", "target-type": "url", "url": {"resource": "x"}}
      ]
    }
    """

    private val search = """
    {"count": 2, "recordings": [
      {"id": "r-a", "score": 100, "title": "Hit", "first-release-date": "2001",
       "artist-credit": [{"name": "Zed", "artist": {"id": "z", "name": "Zed"}}],
       "releases": [{"id": "x", "title": "Debut", "date": "2001-03-04"}]},
      {"id": "r-b", "score": 70, "title": "Hit (live)"}
    ]}
    """

    @Test
    fun `recording basics and artist credit`() {
        val r = MusicBrainzParser.parseRecording(lookup)

        assertEquals("rec-1", r.musicBrainzId)
        assertEquals("Sample Song", r.title)
        assertEquals("Alice & Bob", r.artistCredit)
        assertEquals(215000L, r.lengthMs)
        assertNull(r.score)
    }

    @Test
    fun `exact dates and release group first date`() {
        val r = MusicBrainzParser.parseRecording(lookup)

        assertEquals(PartialDate(1999, 5, 17), r.firstReleaseDate)
        assertTrue(r.firstReleaseDate!!.isExact)
        assertEquals(2, r.releases.size)
        assertEquals(PartialDate(1999, 6), r.releases[0].date)
        assertEquals(PartialDate(1999, 5, 17), r.releases[0].releaseGroupFirstReleaseDate)
        assertEquals("rg-1", r.releases[0].releaseGroupId)
        assertEquals("GB", r.releases[0].country)
        assertEquals(PartialDate(2005), r.releases[1].date)
        assertNull(r.releases[1].releaseGroupFirstReleaseDate)
        assertEquals(PartialDate(1999, 5, 17), r.bestDate)
    }

    @Test
    fun `contributors from artist and work relations, duplicates dropped`() {
        val c = MusicBrainzParser.parseRecording(lookup).contributors

        assertEquals(4, c.size)
        assertEquals(Contributor("Carol C", "a-3", "producer"), c[0])
        assertEquals(listOf("guitar", "bass"), c[1].details)
        assertEquals("instrument", c[1].role)
        assertEquals(Contributor("Eve E", "a-5", "composer", viaWork = "Sample Work"), c[2])
        assertEquals("lyricist", c[3].role)
    }

    @Test
    fun `search keeps order and score`() {
        val hits = MusicBrainzParser.parseSearch(search)

        assertEquals(listOf("r-a", "r-b"), hits.map { it.musicBrainzId })
        assertEquals(100, hits[0].score)
        assertEquals(PartialDate(2001), hits[0].firstReleaseDate)
        assertEquals("Zed", hits[0].artistCredit)
        assertEquals(PartialDate(2001, 3, 4), hits[0].bestDate)
        assertTrue(hits[1].releases.isEmpty())
        assertNull(hits[1].artistCredit)
    }

    @Test
    fun `empty and missing fields give empty results`() {
        assertTrue(MusicBrainzParser.parseSearch("""{"recordings": []}""").isEmpty())
        assertTrue(MusicBrainzParser.parseSearch("{}").isEmpty())
        val r = MusicBrainzParser.parseRecording("""{"id": "only"}""")
        assertEquals("only", r.musicBrainzId)
        assertNull(r.bestDate)
        assertTrue(r.contributors.isEmpty())
    }

    @Test
    fun `partial dates parse and reject bad input`() {
        assertEquals(PartialDate(1999), PartialDate.parse("1999"))
        assertEquals(PartialDate(1999, 5), PartialDate.parse("1999-05"))
        assertEquals("1999-05-07", PartialDate.parse("1999-05-07").toString())
        assertFalse(PartialDate.parse("1999-05")!!.isExact)
        assertNull(PartialDate.parse(""))
        assertNull(PartialDate.parse(null))
        assertNull(PartialDate.parse("1999-13-01"))
        assertNull(PartialDate.parse("May 1999"))
    }
}
