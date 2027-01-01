package org.moire.ultrasonic.metadata

import java.io.File
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class EditPackTest {
    @get:Rule
    val folder = TemporaryFolder()

    private val full = SongEdit(
        EditMatch("rec-1", "Artist/Album/01 Song.flac"),
        EditValues(
            releaseDate = "1999-05-17",
            firstReleaseDate = "1999-05-17",
            credits = listOf(
                EditCredit("Carol C", "producer", "a-3"),
                EditCredit("Dan D", "guitar", null)
            ),
            coverUrl = "https://coverartarchive.org/release/rel-1/100.jpg"
        ),
        EditSource("rel-1", "rec-1")
    )
    private val dateOnly = SongEdit(
        EditMatch(null, "Other/02 Track.mp3"),
        EditValues(releaseDate = "2001"),
        EditSource(null, null)
    )

    @Test
    fun `pack round trips and omits what was not accepted`() {
        val json = EditPackJson.write(listOf(full, dateOnly), "2026-12-22T19:30:00Z")

        assertEquals(listOf(full, dateOnly), EditPackJson.read(json))
        assertTrue(json.contains("\"version\" : 1"))
        assertTrue(json.contains("\"device\" : \"phone\""))
        // the date-only edit has no credits, cover or first release date
        val second = json.substring(json.indexOf("Other/02 Track.mp3"))
        assertFalse(second.contains("credits"))
        assertFalse(second.contains("coverUrl"))
        assertFalse(second.contains("firstReleaseDate"))
    }

    @Test
    fun `reading ignores unknown fields and bad credits`() {
        val json = """
        {"version": 1, "future": true, "edits": [
          {"match": {"path": "a.mp3", "extra": 1},
           "set": {"credits": [{"name": "X"}, {"name": "Y", "role": "mix"}], "other": 5}}
        ]}
        """

        val edit = EditPackJson.read(json).single()

        assertEquals(listOf(EditCredit("Y", "mix", null)), edit.set.credits)
        assertEquals("a.mp3", edit.key)
    }

    @Test
    fun `overlay keeps one edit per song and survives a restart`() {
        val file = File(folder.root, "overlay.json")
        val overlay = EditOverlay(file) { "2026-12-22T19:30:00Z" }

        overlay.put(full)
        overlay.put(dateOnly)
        val newer = full.copy(set = EditValues(releaseDate = "2000"))
        overlay.put(newer)

        assertEquals(listOf(dateOnly, newer), EditOverlay(file).all())
    }

    @Test
    fun `overlay refuses empty or unkeyed edits`() {
        val overlay = EditOverlay(File(folder.root, "o.json"))

        assertTrue(runCatching { overlay.put(full.copy(set = EditValues())) }.isFailure)
        assertTrue(runCatching { overlay.put(full.copy(match = EditMatch(null, null))) }.isFailure)
        assertTrue(overlay.all().isEmpty())
    }

    @Test
    fun `export writes a pack file in the given folder`() {
        val overlay = EditOverlay(File(folder.root, "o.json")) { "2026-12-22T19:30:00.123Z" }
        overlay.put(full)

        val pack = overlay.exportPack(File(folder.root, "DiscusEdits"))

        assertEquals("2026-12-22T193000123Z.edits.json", pack.name)
        assertEquals(listOf(full), EditPackJson.read(pack.readText()))
    }
}
