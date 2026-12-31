/*
 * ThemeTokensTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import java.io.File
import javax.xml.parsers.DocumentBuilderFactory
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeTrue
import org.amshove.kluent.shouldNotBeEqualTo
import org.junit.Test
import org.w3c.dom.Element

/**
 * Reads the theme XML itself: unit tests here run without the app's merged resources, so the
 * themes are resolved from the themes.xml files and colors.xml by name.
 */
class ThemeTokensTest {
    private val res = listOf(File("src/main/res"), File("ultrasonic/src/main/res"))
        .first { it.isDirectory }

    private fun elements(file: String, tag: String): List<Element> {
        val doc = DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(File(res, file))
        val nodes = doc.getElementsByTagName(tag)
        return (0 until nodes.length).map { nodes.item(it) as Element }
    }

    private val colors: Map<String, Int> = elements("values/colors.xml", "color")
        .associate { it.getAttribute("name") to it.textContent.trim().removePrefix("#") }
        .mapValues { (_, hex) -> hex.takeLast(6).toInt(16) }

    private data class Style(val parent: String, val items: Map<String, String>)

    private fun styles(file: String): Map<String, Style> = elements(file, "style").associate {
        val items = it.getElementsByTagName("item")
        it.getAttribute("name") to Style(
            it.getAttribute("parent"),
            (0 until items.length).map { i -> items.item(i) as Element }
                .associate { item -> item.getAttribute("name") to item.textContent.trim() }
        )
    }

    private val day = styles("values/themes.xml")
    private val night = day + styles("values-night/themes.xml")

    /** The RGB colour an item resolves to in [style], following parents in these files. */
    private fun colour(table: Map<String, Style>, style: String, item: String): Int {
        var current: String? = style
        while (current != null) {
            val s = table[current] ?: error("$item not set in $style")
            s.items[item]?.let { value ->
                return colors[value.removePrefix("@color/")] ?: error("$value is not a colour")
            }
            current = s.parent.takeIf { it.startsWith("UltrasonicTheme") }
        }
        error("$item not set in $style")
    }

    private val themes = listOf(
        day to "UltrasonicTheme.Light",
        day to "UltrasonicTheme.Dark",
        day to "UltrasonicTheme.Black",
        day to "UltrasonicTheme.DayNight",
        night to "UltrasonicTheme.DayNight"
    )

    @Test
    fun `light and dark use the fixed neutral palette`() {
        colour(day, "UltrasonicTheme.Light", "colorSurface") shouldBeEqualTo 0xF6F4F0
        colour(day, "UltrasonicTheme.Light", "colorOnSurface") shouldBeEqualTo 0x1B1A18
        colour(day, "UltrasonicTheme.Light", "grooveTrackColor") shouldBeEqualTo 0xCFCAC0
        colour(day, "UltrasonicTheme.Light", "accentFallbackColor") shouldBeEqualTo 0x8A4A1F
        colour(day, "UltrasonicTheme.Dark", "colorSurface") shouldBeEqualTo 0x141311
        colour(day, "UltrasonicTheme.Dark", "colorOnSurface") shouldBeEqualTo 0xEDEBE6
        colour(day, "UltrasonicTheme.Dark", "grooveTrackColor") shouldBeEqualTo 0x46433E
        colour(day, "UltrasonicTheme.Dark", "accentFallbackColor") shouldBeEqualTo 0xE3A06B
        colour(day, "UltrasonicTheme.Black", "android:colorBackground") shouldBeEqualTo 0
        colour(night, "UltrasonicTheme.DayNight", "colorSurface") shouldBeEqualTo 0x141311
    }

    @Test
    fun `no wallpaper parent and no pink tertiary`() {
        (day.values + night.values).forEach {
            it.parent.contains("DynamicColors") shouldBeEqualTo
                false
        }
        colors.values.forEach { it shouldNotBeEqualTo 0xEC407A }
        themes.forEach { (table, style) ->
            // Tertiary is ink: the playing track is the only coloured thing.
            colour(table, style, "colorTertiary") shouldBeEqualTo
                colour(table, style, "colorOnSurface")
        }
    }

    @Test
    fun `token pairs meet the contrast rules in every theme`() {
        themes.forEach { (table, style) ->
            fun ratio(a: String, b: String) = CoverColour.contrast(
                colour(table, style, a) or OPAQUE,
                colour(table, style, b) or OPAQUE
            )
            (ratio("colorOnSurface", "android:colorBackground") >= 4.5).shouldBeTrue()
            (ratio("colorOnSurfaceVariant", "colorSurfaceContainer") >= 4.5).shouldBeTrue()
            (ratio("colorOnSurfaceVariant", "colorSurfaceContainerHighest") >= 4.5).shouldBeTrue()
            (ratio("colorError", "colorSurface") >= 4.5).shouldBeTrue()
            (ratio("groovePlayedColor", "grooveTrackColor") >= 3.0).shouldBeTrue()
            (ratio("accentFallbackColor", "complexSurfaceColor") >= 3.0).shouldBeTrue()
            (ratio("accentFallbackColor", "grooveTrackColor") >= 3.0).shouldBeTrue()
            (ratio("onAccentFallbackColor", "accentFallbackColor") >= 4.5).shouldBeTrue()
        }
    }

    private companion object {
        const val OPAQUE = 0xFF000000.toInt()
    }
}
