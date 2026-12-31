/*
 * DiscShelfTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import java.io.File
import java.io.IOException
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.moire.ultrasonic.service.HistoryFolder
import org.robolectric.RobolectricTestRunner

/** A folder that the devices of a test share. */
internal class Folder : HistoryFolder {
    val texts = HashMap<String, String>()
    var away = false
    private var changes = 0L
    private val times = HashMap<String, Long>()
    override val name = "Discus"

    override fun files() = if (away) {
        throw IOException()
    } else {
        texts.map { HistoryFolder.Entry(it.key, it.value.length.toLong(), times[it.key] ?: 0) }
    }

    override fun read(file: String) = texts.getValue(file)

    override fun write(file: String, text: String, append: Boolean) {
        texts[file] = text
        times[file] = ++changes
    }
}

@RunWith(RobolectricTestRunner::class)
class DiscShelfTest {
    @get:Rule
    val temporary = TemporaryFolder()

    private val folders = DiscFile.entries.map { it.folder }.distinct().associateWith { Folder() }
    private var time = 1000L

    private fun shelf(id: String, folder: File = temporary.newFolder()) =
        DiscShelf(folder, DiscDevice({ id }, id), { folders[it.folder] }, { ++time })

    private val phone by lazy { shelf("phone") }
    private val desktop by lazy { shelf("desktop") }
    private val blue = Disc(DiscFormat.RECORD, "The Artist", "Blue", barcode = "0075992739429")

    private fun DiscShelf.albums(): List<String> {
        refresh()
        return state.value.owned.map { it.album }
    }

    private fun DiscShelf.wishes(): List<String> {
        refresh()
        return state.value.wanted.map { it.album }
    }

    @Test
    fun `a disc shows up on the other device and goes from both`() {
        phone.own(blue)
        assertEquals(listOf("Blue"), desktop.albums())
        desktop.disown(blue)
        assertEquals(emptyList<String>(), phone.albums())
        // Bought again, on the device that never removed it.
        phone.own(blue)
        assertEquals(listOf("Blue"), desktop.albums())
    }

    @Test
    fun `the last change counts, and at the same moment the one that keeps the disc`() {
        val kept = blue.copy(changedAt = 5)
        val gone = kept.copy(removed = true)
        folders.getValue("discs").texts += mapOf(
            "discs-a.jsonl" to DiscFile.OWNED.text("a", "A", listOf(kept)),
            "discs-b.jsonl" to DiscFile.OWNED.text("b", "B", listOf(gone))
        )
        assertEquals(listOf("Blue"), phone.albums())
        folders.getValue("discs").texts["discs-c.jsonl"] =
            DiscFile.OWNED.text("c", "C", listOf(gone.copy(changedAt = 6)))
        assertEquals(emptyList<String>(), phone.albums())
    }

    @Test
    fun `without the folder discs stay on the phone, and are shared once it is back`() {
        folders.values.forEach { it.away = true }
        val own = temporary.newFolder()
        shelf("phone", own).own(blue)
        assertEquals(listOf("Blue"), shelf("phone", own).albums())
        folders.values.forEach { it.away = false }
        assertEquals(emptyList<String>(), desktop.albums())
        shelf("phone", own).refresh()
        assertEquals(listOf("Blue"), desktop.albums())
    }

    @Test
    fun `lines and files that are not for this version are left alone`() {
        val shared = folders.getValue("discs").texts
        val good = DiscFile.OWNED.text("a", "A", listOf(blue))
        shared["discs-a.jsonl"] = good + "{\"format\":\"laserdisc\",\"album\":\"X\"}\nnot json\n"
        shared["discs-b.jsonl"] = good.replace("\"version\":1", "\"version\":2")
            .replace("Blue", "Newer")
        shared["discs-a.sync-conflict-1.jsonl"] = good.replace("Blue", "Conflict")
        assertEquals(listOf("Blue"), phone.albums())
        assertFalse(shared.containsKey("discs-phone.jsonl"))
    }

    @Test
    fun `getting a disc ends its wish, and selling it does not bring that back`() {
        phone.wish(blue)
        assertEquals(listOf("Blue"), desktop.wishes())
        desktop.own(blue)
        assertEquals(emptyList<String>(), phone.wishes())
        desktop.disown(blue)
        assertEquals(emptyList<String>(), phone.wishes())
        phone.wish(blue)
        assertEquals(listOf("Blue"), desktop.wishes())
        phone.wish(blue, wanted = false)
        assertEquals(emptyList<String>(), desktop.wishes())
    }

    @Test
    fun `another name moves the disc and keeps when it came`() {
        phone.own(blue.copy(releaseId = "r"))
        val old = phone.state.value.owned.single()
        phone.correct(old, old.copy(album = "Bluer", barcode = "4006381333931"), wish = false)
        val new = phone.state.value.owned.single()
        assertEquals("Bluer", new.album)
        assertEquals(old.addedAt, new.addedAt)
        assertEquals(null, new.releaseId)
        assertEquals(listOf("Bluer"), desktop.albums())
    }

    @Test
    fun `what this version does not know of a disc is kept`() {
        val own = temporary.newFolder()
        val text = DiscFile.OWNED.text("phone", "Phone", listOf(blue))
        File(own, "owned.jsonl").writeText(text.replace("\"album\"", "\"later\":7,\"album\""))
        val shelf = shelf("phone", own)
        shelf.refresh()
        shelf.own(blue.copy(year = 1971))
        val old = shelf.state.value.owned.single()
        shelf.correct(old, old.copy(album = "Bluer", year = null), wish = false)
        val lines = folders.getValue("discs").texts.getValue("discs-phone.jsonl").trim().lines()
        assertEquals(2, lines.count { "\"later\":7" in it })
        assertEquals("Bluer" to null, shelf.state.value.owned.single().let { it.album to it.year })
    }

    @Test
    fun `a scan says what is owned and wanted, also as a UPC`() {
        phone.own(blue)
        phone.wish(blue.copy(format = DiscFormat.CD, barcode = null))
        val found = phone.find("75992739429").single()
        assertEquals(listOf(DiscFormat.RECORD), found.owned)
        assertEquals(listOf(DiscFormat.CD), found.wanted)
        assertEquals(DiscFormat.RECORD, found.disc.format)
        assertTrue(phone.find("4006381333931").isEmpty())
    }

    @Test
    fun `a barcode that was looked up elsewhere is known, though the album is not had`() {
        folders.getValue("wishes").texts["barcodes-pc.jsonl"] =
            "{\"type\":\"discus-barcodes\",\"version\":1,\"device\":\"pc\",\"name\":\"PC\"}\n" +
            "{\"artist\":\"A\",\"album\":\"B\",\"codes\":[{\"barcode\":\"4006381333931\"}]}\n"
        phone.refresh()
        val found = phone.find("4006381333931").single()
        assertEquals("B", found.disc.album)
        assertFalse(found.sureOfFormat)
        assertTrue(found.owned.isEmpty() && found.wanted.isEmpty())
    }

    @Test
    fun `names count by their letters, and one of symbols only by those`() {
        assertEquals(Disc.keyOf("The Artist", "Blue!"), Disc.keyOf("the artist ", "BLUE"))
        assertEquals("a|+", Disc.keyOf("A", " + "))
    }

    @Test
    fun `saved discs that can't be read are not written over`() {
        val own = temporary.newFolder()
        // A folder in the place of the file can't be read.
        File(own, "owned.jsonl").mkdir()
        val broken = shelf("phone", own)
        assertThrows(IOException::class.java) { broken.own(blue) }
        broken.refresh()
        assertFalse(folders.getValue("discs").texts.containsKey("discs-phone.jsonl"))
    }
}
