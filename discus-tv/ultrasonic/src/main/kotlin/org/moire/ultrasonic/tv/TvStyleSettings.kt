/*
 * TvStyleSettings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.graphics.Typeface
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.tv.visual.Visual
import org.moire.ultrasonic.util.BooleanSetting
import org.moire.ultrasonic.util.StringSetting
import org.moire.ultrasonic.view.analog.AnalogLook

/** Whether the TV player & stage use the minimal UI or the rich visualizer & lyric mode. */
enum class TvUiMode(val key: String, val label: Int) {
    SIMPLE("simple", R.string.tv_mode_simple),
    COMPLEX("complex", R.string.tv_mode_complex);

    companion object {
        fun parse(key: String?) = entries.firstOrNull { it.key == key } ?: SIMPLE
    }
}

/** How strongly the GLSL visualizers react to bass, mid, high, and beat transients. */
enum class VisualReactivity(val key: String, val label: Int, val gain: Float) {
    CALM("calm", R.string.tv_reactivity_calm, 0.65f),
    BALANCED("balanced", R.string.tv_reactivity_balanced, 1.0f),
    VIVID("vivid", R.string.tv_reactivity_vivid, 1.35f);

    companion object {
        fun parse(key: String?) = entries.firstOrNull { it.key == key } ?: BALANCED
    }
}

/** How the album cover is presented in Complex mode on the TV player. */
enum class TvDeckStyle(val key: String, val label: Int) {
    FRAMED("framed", R.string.tv_deck_framed),
    GLOW("glow", R.string.tv_deck_glow),
    DISC("disc", R.string.tv_deck_disc);

    companion object {
        fun parse(key: String?) = entries.firstOrNull { it.key == key } ?: GLOW
    }
}

/** The letters of the lyrics; the same three as on the web. */
enum class TvLyricFont(val key: String, val label: Int, val face: Typeface) {
    PLAIN("plain", R.string.tv_font_plain, Typeface.DEFAULT),
    SERIF("serif", R.string.tv_font_serif, Typeface.SERIF),
    TYPEWRITER("typewriter", R.string.tv_font_typewriter, Typeface.MONOSPACE);

    companion object {
        fun parse(key: String?) = entries.firstOrNull { it.key == key } ?: PLAIN
    }
}

/** The accents every Discus offers, in the same order. The colours are in values/tv_look.xml. */
enum class TvAccentTheme(val key: String, val label: Int, val overlay: Int) {
    DEFAULT("default", R.string.tv_accent_default, R.style.Tv_Accent_Copper),
    RED("red", R.string.tv_accent_red, R.style.Tv_Accent_Red),
    AMBER("amber", R.string.tv_accent_amber, R.style.Tv_Accent_Amber),
    GREEN("green", R.string.tv_accent_green, R.style.Tv_Accent_Green),
    TEAL("teal", R.string.tv_accent_teal, R.style.Tv_Accent_Teal),
    BLUE("blue", R.string.tv_accent_blue, R.style.Tv_Accent_Blue),
    ULTRASONIC_2009(
        "ultrasonic_2009",
        R.string.tv_accent_ultrasonic_2009,
        R.style.Tv_Accent_Ultrasonic
    ),
    VIOLET("violet", R.string.tv_accent_violet, R.style.Tv_Accent_Violet),
    ROSE("rose", R.string.tv_accent_rose, R.style.Tv_Accent_Rose);

    companion object {
        fun parse(key: String?) = entries.firstOrNull { it.key == key } ?: DEFAULT
    }
}

/** Extracts edition, remaster, and master tags from album or track titles. */
object TvEditionTags {
    private val bracketed = Regex("""[\(\[]([^()\[\]]+)[\)\]]""")
    private val keywords = listOf(
        "remaster", "deluxe", "edition", "anniversary", "expanded",
        "reissue", "original", "master", "mono", "stereo", "bonus",
        "collector", "special", "acoustic", "live", "import", "uncut",
        "director", "24-bit", "24bit", "hi-res", "hires", "sacd", "mfsl", "vinyl"
    )

    fun extract(vararg titles: String?): String? {
        val found = LinkedHashSet<String>()
        for (title in titles) {
            if (title.isNullOrBlank()) continue
            for (match in bracketed.findAll(title)) {
                val inner = match.groupValues[1].trim()
                val lower = inner.lowercase()
                if (keywords.any { it in lower }) {
                    found += inner
                }
            }
        }
        return found.takeIf { it.isNotEmpty() }?.joinToString(" · ")
    }

    fun badgeText(
        isComplex: Boolean,
        artistIntent: Boolean,
        vararg titles: String?
    ): String? {
        if (!isComplex) return null
        val edition = extract(*titles)
        val intent = if (artistIntent) "Artist's Intent" else null
        return listOfNotNull(edition, intent).takeIf { it.isNotEmpty() }?.joinToString(" · ")
    }
}

/**
 * Persisted TV player style preferences. Defaults to [TvUiMode.SIMPLE] so the minimal TV UI
 * is preserved unless the user opts into Complex mode.
 */
object TvStyleSettings {
    private var modeKey by StringSetting("tv_ui_mode", TvUiMode.SIMPLE.key)
    private var visualKey by StringSetting("tv_visual", Visual.GROOVES.name)
    private var reactivityKey by StringSetting("tv_visual_reactivity", VisualReactivity.BALANCED.key)
    private var deckStyleKey by StringSetting("tv_deck_style", TvDeckStyle.GLOW.key)
    private var accentThemeKey by StringSetting("tv_accent_theme", TvAccentTheme.DEFAULT.key)

    var mode: TvUiMode
        get() = TvUiMode.parse(modeKey)
        set(value) {
            modeKey = value.key
        }

    val isComplex: Boolean get() = mode == TvUiMode.COMPLEX

    /** Large movements of pages and covers; Simple only has short fades. */
    val moves: Boolean get() = isComplex && !reduceEffects

    var reduceEffects by BooleanSetting("tv_reduce_effects", false)

    var lightTheme by BooleanSetting("tv_light_theme", false)

    /** Another visual every [AUTO_VISUAL_MS], as in Disctop's full-screen player. */
    var autoVisual by BooleanSetting("tv_visual_auto", false)

    private var lyricSizeText by StringSetting("tv_lyric_size", "100")
    private var lyricFontKey by StringSetting("tv_lyric_font", TvLyricFont.PLAIN.key)
    private var lyricLinesText by StringSetting("tv_lyric_lines", "0")
    private var fullAfterText by StringSetting("tv_full_after", "0")

    /** Zero: the player never goes full screen by itself. */
    var fullAfterSeconds: Int
        get() = fullAfterText.toIntOrNull() ?: 0
        set(value) {
            fullAfterText = value.toString()
        }

    /** Per cent of the usual size. */
    var lyricSize: Int
        get() = lyricSizeText.toIntOrNull()?.takeIf { it in LYRIC_SIZES } ?: 100
        set(value) {
            lyricSizeText = value.toString()
        }

    var lyricFont: TvLyricFont
        get() = TvLyricFont.parse(lyricFontKey)
        set(value) {
            lyricFontKey = value.key
        }

    /** How many lines show, the sung one in the middle; zero is all of them. */
    var lyricLines: Int
        get() = lyricLinesText.toIntOrNull()?.takeIf { it in LYRIC_LINES } ?: 0
        set(value) {
            lyricLinesText = value.toString()
        }

    var lyricCentered by BooleanSetting("tv_lyric_centered", false)

    val LYRIC_SIZES = listOf(70, 85, 100, 115, 130, 145, 160)
    val LYRIC_LINES = listOf(0, 1, 3, 5)
    val FULL_AFTER = listOf(0, 15, 30, 60, 120, 300)
    const val AUTO_VISUAL_MS = 20_000L

    /** Analog decks (Vinyl / Cassette / CD) are only available in Complex mode. */
    val allowAnalogDecks: Boolean get() = isComplex

    /** Cover-color tinting/wash is only used in Complex mode. */
    val useCoverColor: Boolean get() = isComplex

    /** Rounded/disc cover corners are only used in Complex mode (Simple uses 0dp). */
    val useCoverCorners: Boolean get() = isComplex

    /** Synced lyric word sweep, lift, distance fade, and blur are Complex-only. */
    val useRichLyrics: Boolean get() = isComplex

    var visual: Visual
        get() = Visual.parse(visualKey)
        set(value) {
            visualKey = value.name
        }

    var reactivity: VisualReactivity
        get() = VisualReactivity.parse(reactivityKey)
        set(value) {
            reactivityKey = value.key
        }

    var albumAccent by BooleanSetting("tv_album_accent", true)

    var deckStyle: TvDeckStyle
        get() = TvDeckStyle.parse(deckStyleKey)
        set(value) {
            deckStyleKey = value.key
        }

    var eraAnalog by BooleanSetting("tv_era_analog", false)

    var artistIntent by BooleanSetting("tv_artist_intent", false)

    var accentTheme: TvAccentTheme
        get() = TvAccentTheme.parse(accentThemeKey)
        set(value) {
            accentThemeKey = value.key
        }

    /** Returns [tracks] sorted in album disc/track order when [artistIntent] is enabled. */
    fun preferredAlbumOrder(tracks: List<Track>): List<Track> {
        if (!artistIntent || tracks.size <= 1) return tracks
        return tracks.sortedWith(
            compareBy<Track>({ it.discNumber ?: 0 }, { it.track ?: Int.MAX_VALUE })
        )
    }

    /** Auto-picks Vinyl (pre-1982), Cassette (1982–1992), or CD (1993+) by release year. */
    fun eraLookForYear(year: Int?, fallback: AnalogLook = AnalogLook.VINYL): AnalogLook {
        if (year == null || year <= 0) return fallback
        return when {
            year < 1982 -> AnalogLook.VINYL
            year <= 1992 -> AnalogLook.CASSETTE
            else -> AnalogLook.CD
        }
    }

    /** Resolves the active analog deck look, or null when Simple mode / analog is off. */
    fun resolvedAnalogLook(
        analogRequested: Boolean,
        year: Int?,
        fallback: AnalogLook = AnalogLook.VINYL
    ): AnalogLook? {
        if (!allowAnalogDecks || !analogRequested) return null
        return if (eraAnalog) eraLookForYear(year, fallback) else fallback
    }

    fun stepVisual(by: Int = 1): Visual {
        val next = visual.step(by)
        visual = next
        return next
    }
}
