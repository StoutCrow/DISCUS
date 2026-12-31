/*
 * TvStyleSettings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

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

/** Accent palette options for Complex mode and TV UI highlights. */
enum class TvAccentTheme(val key: String, val label: Int, val color: Int?) {
    DEFAULT("default", R.string.tv_accent_default, null),
    ULTRASONIC_2009("ultrasonic_2009", R.string.tv_accent_ultrasonic_2009, 0xFF33B5E5.toInt());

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
