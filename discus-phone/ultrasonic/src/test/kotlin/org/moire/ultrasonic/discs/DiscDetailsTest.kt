/*
 * DiscDetailsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import java.io.IOException
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class DiscDetailsTest {
    @get:Rule
    val temporary = TemporaryFolder()

    private val folder = Folder()
    private val photo = "0123456789abcdef0123456789abcdef.jpg"
    private var there: Map<String, Any>? = emptyMap()
    private var reads = 0
    private val details by lazy {
        DiscDetails(temporary.root, DiscDevice({ "phone" }, "Phone"), { folder }, {
            reads++
            there ?: throw IOException()
        })
    }
    private val disc = Disc(DiscFormat.RECORD, "Ann", "Blue")

    private fun fromPc() {
        folder.write(
            "disc-details-pc.jsonl",
            """{"type":"discus-disc-details","version":1,"device":"pc","name":"PC"}""" + "\n" +
                """{"format":"record","artist":"Ann","album":"Blue!","label":"Harvest",""" +
                """"catalog":"SHVL 804","tracks":["A1. One (1:07)","A2. Two"],""" +
                """"condition":"Good",""" +
                """"photo":"$photo","later":7,"changedAt":5}""" + "\n",
            false
        )
    }

    @Test
    fun `what Disctop wrote about a disc is known here`() {
        fromPc()
        details.refresh()
        val known = requireNotNull(details.state.value.of(disc))
        assertEquals("Harvest" to "SHVL 804", known.label to known.catalog)
        assertEquals(listOf("A1. One (1:07)", "A2. Two"), known.tracks)
        assertEquals(mapOf(TitleDetail.CONDITION to "Good"), known.details)
        assertNull(details.state.value.of(disc.copy(format = DiscFormat.CD)))
        // Nothing was changed here, so nothing is written.
        assertEquals(setOf("disc-details-pc.jsonl"), folder.texts.keys)
    }

    @Test
    fun `a disc with another name takes its details along, also what is not known here`() {
        fromPc()
        details.refresh()
        val bluer = disc.copy(album = "Bluer")
        details.move(disc, disc.copy(artist = "ann"))
        assertEquals("Harvest", details.state.value.of(disc)?.label)
        details.move(disc, bluer)
        assertNull(details.state.value.of(disc))
        assertEquals("Harvest", details.state.value.of(bluer)?.label)
        val mine = folder.texts.getValue("disc-details-phone.jsonl").trim().lines()
        assertEquals(3, mine.size)
        assertTrue(mine.drop(1).all { "\"later\":7" in it && "\"tracks\"" in it })
    }

    @Test
    fun `a photo is shown once it has arrived, and only by a safe name`() {
        fromPc()
        details.refresh(listOf("../secret.jpg"))
        assertNull(details.state.value.photo(photo))
        there = mapOf(photo to "here", "../secret.jpg" to "no", "x.jpg" to "no")
        details.refresh()
        assertEquals("here", details.state.value.photo(photo))
        assertEquals(setOf(photo), details.state.value.photos.keys)
        there = null
        val before = reads
        details.refresh()
        assertEquals("here" to before, details.state.value.photo(photo) to reads)
    }

    @Test
    fun `extended credits are parsed backward-compatibly and matched for the credits graph`() {
        folder.write(
            "disc-details-pc.jsonl",
            """{"type":"discus-disc-details","version":1,"device":"pc","name":"PC"}""" + "\n" +
                """{"format":"record","artist":"Ann","album":"Blue","label":"Harvest",""" +
                """"catalog":"SHVL 804","producer":"Alan Parsons, Ann","mastering":"Bob Ludwig",""" +
                """"mixing":"Alan Parsons","artwork":"Storm Thorgerson",""" +
                """"photographer":"Jill Furmanovsky","studio":"Abbey Road",""" +
                """"pressing_plant":"EMI Hayes","matrix_runout":"SHVL 804 A-1U",""" +
                """"tracks":["A1. One (1:07)","A2. Two (2:15)"],"changedAt":5}""" + "\n",
            false
        )
        details.refresh()
        val known = requireNotNull(details.state.value.of(disc))
        assertEquals("Alan Parsons, Ann", known.producer)
        assertEquals("Bob Ludwig", known.mastering)
        assertEquals("Alan Parsons", known.mixing)
        assertEquals("Storm Thorgerson", known.artwork)
        assertEquals("Jill Furmanovsky", known.photographer)
        assertEquals("Abbey Road", known.studio)
        assertEquals("EMI Hayes", known.pressingPlant)
        assertEquals("SHVL 804 A-1U", known.matrixRunout)

        assertTrue(known.matchesCredit("bob ludwig"))
        assertTrue(known.matchesCredit("Alan Parsons"))
        assertTrue(known.matchesCredit("Abbey Road"))
        assertTrue(known.matchesCredit("EMI Hayes"))
        assertFalse(known.matchesCredit("Electric Lady"))
    }

    @Test
    fun `preservation manifest exports credits json and cue summary`() {
        val detail = DiscDetail(
            format = "record",
            artist = "Ann",
            album = "Blue",
            label = "Harvest",
            catalog = "SHVL 804",
            tracks = listOf("A1. One (1:07)", "A2. Two (2:15)"),
            producer = "Alan Parsons",
            mastering = "Bob Ludwig",
            studio = "Abbey Road",
            pressingPlant = "EMI Hayes",
            matrixRunout = "SHVL 804 A-1U"
        )
        val record = disc.copy(year = 1973, barcode = "077774600125")
        val json = JSONObject(PreservationManifest.creditsJson(record, detail))
        assertEquals("record", json.getString("format"))
        assertEquals("Harvest", json.getString("label"))
        assertEquals("SHVL 804", json.getString("catalog"))
        val credits = json.getJSONObject("credits")
        assertEquals("Bob Ludwig", credits.getString("mastering"))
        assertEquals("EMI Hayes", credits.getString("pressingPlant"))
        assertEquals("SHVL 804 A-1U", credits.getString("matrixRunout"))

        val cue = PreservationManifest.cueSummary(record, detail)
        assertTrue("REM FORMAT RECORD" in cue)
        assertTrue("REM DATE 1973" in cue)
        assertTrue("REM STUDIO Abbey Road" in cue)
        assertTrue("TRACK 01 AUDIO" in cue)
        assertTrue("INDEX 01 00:00:00" in cue)
        assertTrue("TRACK 02 AUDIO" in cue)
        assertTrue("INDEX 01 01:07:00" in cue)
    }
}
