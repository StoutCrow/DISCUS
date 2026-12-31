/*
 * TvStyleSettingsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import androidx.test.core.app.ApplicationProvider
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.bootstrapTestUApp
import org.moire.ultrasonic.tv.visual.TvVisualPalette
import org.moire.ultrasonic.tv.visual.Visual
import org.moire.ultrasonic.view.analog.AnalogLook
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class TvStyleSettingsTest {
    @Before
    fun setUp() {
        bootstrapTestUApp()
        TvStyleSettings.mode = TvUiMode.SIMPLE
        TvStyleSettings.visual = Visual.GROOVES
        TvStyleSettings.reactivity = VisualReactivity.BALANCED
        TvStyleSettings.albumAccent = true
        TvStyleSettings.deckStyle = TvDeckStyle.GLOW
        TvStyleSettings.eraAnalog = false
        TvStyleSettings.artistIntent = false
        TvStyleSettings.accentTheme = TvAccentTheme.DEFAULT
        AlbumsView.mood = ShelfMood.STUDIO
    }

    private fun themed(): android.content.Context {
        val app = ApplicationProvider.getApplicationContext<android.content.Context>()
        return android.view.ContextThemeWrapper(app, R.style.UltrasonicTheme_Black_Bare).apply {
            theme.applyStyle(TvStyleSettings.accentTheme.overlay, true)
        }
    }

    @Test
    fun `unknown keys fall back to safe defaults`() {
        TvUiMode.parse(null) shouldBeEqualTo TvUiMode.SIMPLE
        TvUiMode.parse("unknown") shouldBeEqualTo TvUiMode.SIMPLE
        TvUiMode.parse("complex") shouldBeEqualTo TvUiMode.COMPLEX

        VisualReactivity.parse(null) shouldBeEqualTo VisualReactivity.BALANCED
        VisualReactivity.parse("unknown") shouldBeEqualTo VisualReactivity.BALANCED
        VisualReactivity.parse("vivid") shouldBeEqualTo VisualReactivity.VIVID

        TvDeckStyle.parse(null) shouldBeEqualTo TvDeckStyle.GLOW
        TvDeckStyle.parse("unknown") shouldBeEqualTo TvDeckStyle.GLOW
        TvDeckStyle.parse("disc") shouldBeEqualTo TvDeckStyle.DISC
    }

    @Test
    fun `default mode is simple and toggles cleanly to complex`() {
        TvStyleSettings.mode shouldBeEqualTo TvUiMode.SIMPLE
        TvStyleSettings.isComplex.shouldBeFalse()

        TvStyleSettings.mode = TvUiMode.COMPLEX
        TvStyleSettings.isComplex.shouldBeTrue()
    }

    @Test
    fun `stylized options persist and step cleanly`() {
        TvStyleSettings.stepVisual(1) shouldBeEqualTo Visual.ORBIT
        TvStyleSettings.visual shouldBeEqualTo Visual.ORBIT

        TvStyleSettings.reactivity = VisualReactivity.VIVID
        TvStyleSettings.reactivity.gain shouldBeEqualTo 1.35f

        TvStyleSettings.albumAccent = false
        TvStyleSettings.albumAccent.shouldBeFalse()

        TvStyleSettings.deckStyle = TvDeckStyle.DISC
        TvStyleSettings.deckStyle shouldBeEqualTo TvDeckStyle.DISC

        TvStyleSettings.eraAnalog.shouldBeFalse()
        TvStyleSettings.eraAnalog = true
        TvStyleSettings.eraAnalog.shouldBeTrue()
    }

    @Test
    fun `eraLookForYear picks vinyl cassette or cd by release year`() {
        TvStyleSettings.eraLookForYear(1975) shouldBeEqualTo AnalogLook.VINYL
        TvStyleSettings.eraLookForYear(1981) shouldBeEqualTo AnalogLook.VINYL
        TvStyleSettings.eraLookForYear(1982) shouldBeEqualTo AnalogLook.CASSETTE
        TvStyleSettings.eraLookForYear(1989) shouldBeEqualTo AnalogLook.CASSETTE
        TvStyleSettings.eraLookForYear(1992) shouldBeEqualTo AnalogLook.CASSETTE
        TvStyleSettings.eraLookForYear(1993) shouldBeEqualTo AnalogLook.CD
        TvStyleSettings.eraLookForYear(2024) shouldBeEqualTo AnalogLook.CD
        TvStyleSettings.eraLookForYear(null, AnalogLook.CASSETTE) shouldBeEqualTo AnalogLook.CASSETTE
        TvStyleSettings.eraLookForYear(0, AnalogLook.CD) shouldBeEqualTo AnalogLook.CD
    }

    @Test
    fun `shelf mood parses safely and mixtape detection matches burned cdr albums`() {
        ShelfMood.parse(null) shouldBeEqualTo ShelfMood.STUDIO
        ShelfMood.parse("unknown") shouldBeEqualTo ShelfMood.STUDIO
        ShelfMood.parse("warm") shouldBeEqualTo ShelfMood.WARM
        ShelfMood.parse("darkroom") shouldBeEqualTo ShelfMood.DARKROOM

        AlbumsView.mood = ShelfMood.WARM
        AlbumsView.mood shouldBeEqualTo ShelfMood.WARM

        AlbumsView.isMixtape(Album(id = "1", title = "Late Night Mixtape")).shouldBeTrue()
        AlbumsView.isMixtape(Album(id = "2", title = "Demo CD-R")).shouldBeTrue()
        AlbumsView.isMixtape(Album(id = "3", title = "Abbey Road")).shouldBeFalse()
    }

    @Test
    fun `simple mode gates analog decks, cover color, corners, and rich lyrics`() {
        TvStyleSettings.mode = TvUiMode.SIMPLE
        TvStyleSettings.eraAnalog = true

        TvStyleSettings.allowAnalogDecks.shouldBeFalse()
        TvStyleSettings.useCoverColor.shouldBeFalse()
        TvStyleSettings.useCoverCorners.shouldBeFalse()
        TvStyleSettings.useRichLyrics.shouldBeFalse()
        TvStyleSettings.resolvedAnalogLook(
            analogRequested = true,
            year = 1975,
            fallback = AnalogLook.CD
        ).shouldBeNull()

        TvStyleSettings.mode = TvUiMode.COMPLEX
        TvStyleSettings.allowAnalogDecks.shouldBeTrue()
        TvStyleSettings.useCoverColor.shouldBeTrue()
        TvStyleSettings.useCoverCorners.shouldBeTrue()
        TvStyleSettings.useRichLyrics.shouldBeTrue()
        TvStyleSettings.resolvedAnalogLook(
            analogRequested = true,
            year = 1975,
            fallback = AnalogLook.CD
        ) shouldBeEqualTo AnalogLook.VINYL
        TvStyleSettings.eraAnalog = false
        TvStyleSettings.resolvedAnalogLook(
            analogRequested = true,
            year = 1975,
            fallback = AnalogLook.CD
        ) shouldBeEqualTo AnalogLook.CD
        TvStyleSettings.resolvedAnalogLook(
            analogRequested = false,
            year = 1975,
            fallback = AnalogLook.CD
        ).shouldBeNull()
    }

    @Test
    fun `staticAccent falls back to static copper accent`() {
        TvVisualPalette.staticAccent(themed()) shouldBeEqualTo themed().getColor(R.color.tv_accent_copper)
    }

    @Test
    fun `ultrasonic 2009 accent theme parses and overrides staticAccent`() {
        TvAccentTheme.parse(null) shouldBeEqualTo TvAccentTheme.DEFAULT
        TvAccentTheme.parse("unknown") shouldBeEqualTo TvAccentTheme.DEFAULT
        TvAccentTheme.parse("ultrasonic_2009") shouldBeEqualTo TvAccentTheme.ULTRASONIC_2009

        TvStyleSettings.accentTheme = TvAccentTheme.ULTRASONIC_2009
        TvVisualPalette.staticAccent(themed()) shouldBeEqualTo
            themed().getColor(R.color.tv_accent_ultrasonic)
    }

    @Test
    fun `the styles are those of every Discus, in the same order`() {
        Visual.entries.map { it.name } shouldBeEqualTo listOf(
            "GROOVES", "ORBIT", "LANDSCAPE", "INK", "AURORA",
            "RIPPLES", "PIXELS", "PARTICLES", "BARS", "OFF"
        )
        Visual.BARS.stepDrawn(1) shouldBeEqualTo Visual.GROOVES
        Visual.GROOVES.stepDrawn(-1) shouldBeEqualTo Visual.BARS
    }

    @Test
    fun `only complex moves, unless effects are reduced`() {
        TvStyleSettings.moves.shouldBeFalse()
        TvStyleSettings.mode = TvUiMode.COMPLEX
        TvStyleSettings.moves.shouldBeTrue()
        TvStyleSettings.reduceEffects = true
        TvStyleSettings.moves.shouldBeFalse()
        TvStyleSettings.reduceEffects = false
    }

    @Test
    fun `artistIntent orders tracks by disc and track number when enabled`() {
        val tracks = listOf(
            Track(id = "3", discNumber = 2, track = 1),
            Track(id = "1", discNumber = 1, track = 2),
            Track(id = "2", discNumber = 1, track = 1)
        )
        TvStyleSettings.artistIntent.shouldBeFalse()
        TvStyleSettings.preferredAlbumOrder(tracks).map { it.id } shouldBeEqualTo listOf("3", "1", "2")

        TvStyleSettings.artistIntent = true
        TvStyleSettings.preferredAlbumOrder(tracks).map { it.id } shouldBeEqualTo listOf("2", "1", "3")
    }

    @Test
    fun `edition tags extract remaster and deluxe markers in complex mode`() {
        TvEditionTags.extract("Kind of Blue (2011 Remaster)") shouldBeEqualTo "2011 Remaster"
        TvEditionTags.extract("OK Computer [Deluxe Edition] (Original Master)") shouldBeEqualTo
            "Deluxe Edition · Original Master"
        TvEditionTags.extract("Abbey Road").shouldBeNull()

        TvEditionTags.badgeText(isComplex = false, artistIntent = true, "OK Computer (Remastered)")
            .shouldBeNull()
        TvEditionTags.badgeText(isComplex = true, artistIntent = true, "OK Computer (Remastered)") shouldBeEqualTo
            "Remastered · Artist's Intent"
    }
}
