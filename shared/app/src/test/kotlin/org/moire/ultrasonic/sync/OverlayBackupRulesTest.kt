package org.moire.ultrasonic.sync

import java.io.File
import javax.xml.parsers.DocumentBuilderFactory
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.moire.ultrasonic.data.overlay.OverlayDatabase
import org.w3c.dom.Element

/**
 * The overlay holds the user's ratings and waiting changes: it must be in every backup (cloud and
 * device transfer), and the server list with its passwords must stay out.
 */
class OverlayBackupRulesTest {
    private fun section(file: String, tag: String): Element {
        val doc = DocumentBuilderFactory.newInstance().newDocumentBuilder()
            .parse(File("src/main/res/xml/$file"))
        return doc.getElementsByTagName(tag).item(0) as Element
    }

    private fun paths(section: Element, kind: String, domain: String = "database"): List<String> {
        val nodes = section.getElementsByTagName(kind)
        return (0 until nodes.length).map { nodes.item(it) as Element }
            .filter { it.getAttribute("domain") == domain }
            .map { it.getAttribute("path") }
    }

    private val name = OverlayDatabase.DB_NAME

    private fun assertCarried(section: Element, needsExplicitInclude: Boolean) {
        val excluded = paths(section, "exclude").filter {
            name.startsWith(it) || it.startsWith(name)
        }
        excluded shouldBeEqualTo emptyList()
        if (needsExplicitInclude) {
            val included = paths(section, "include")
            (name in included).shouldBeTrue()
            ("." in included).shouldBeTrue()
        }
        // The server list with its encrypted passwords is never carried.
        ("ultrasonic-database" in paths(section, "exclude")).shouldBeTrue()
    }

    @Test
    fun `cloud backup on Android 12 and up includes the overlay`() =
        assertCarried(section("backup_rules.xml", "cloud-backup"), needsExplicitInclude = true)

    @Test
    fun `device transfer carries the overlay`() {
        val transfer = section("backup_rules.xml", "device-transfer")
        // An include here would limit the transfer to what is listed, so there must be none.
        paths(transfer, "include", domain = "database") shouldBeEqualTo emptyList()
        assertCarried(transfer, needsExplicitInclude = false)
    }

    @Test
    fun `backup on Android 11 and lower includes the overlay`() =
        assertCarried(section("backup_descriptor.xml", "full-backup-content"), true)
}
