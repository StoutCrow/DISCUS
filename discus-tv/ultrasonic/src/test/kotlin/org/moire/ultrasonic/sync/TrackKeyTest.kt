package org.moire.ultrasonic.sync

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.junit.Test

class TrackKeyTest {
    private fun song(
        artist: String? = "The Band",
        album: String? = "First Album",
        title: String? = "Song One",
        duration: Int? = 181,
        mbid: String? = null,
        path: String? = null
    ) = TrackIdentity(artist, album, title, duration, mbid, path)

    @Test
    fun `text is normalised to NFC, lower case, single spaces`() {
        // "e" + combining acute versus the single code point
        TrackText.base("  Cafe\u0301   Del  Mar ") shouldBeEqualTo
            TrackText.base("Caf\u00e9 del mar")
        TrackText.artist("The Band") shouldBeEqualTo "band"
    }

    @Test
    fun `edition suffixes do not split a song or album`() {
        TrackText.titleOrAlbum("Album (Remastered 2011)") shouldBeEqualTo "album"
        TrackText.titleOrAlbum("Album [Deluxe Edition]") shouldBeEqualTo "album"
        TrackText.titleOrAlbum("(Remastered)") shouldBeEqualTo "(remastered)"
        TrackText.titleOrAlbum("Song (Live)") shouldBeEqualTo "song (live)"
    }

    @Test
    fun `key kinds are mbid first then fingerprint then path`() {
        TrackKeys.create(
            song(mbid = " ABCDEF01-0000-0000-0000-000000000000 ")
        )!!.value shouldBeEqualTo
            "mb:abcdef01-0000-0000-0000-000000000000"
        TrackKeys.create(song())!!.value.startsWith("fp:").shouldBeTrue()
        TrackKeys.create(
            TrackIdentity(path = "/storage/x/Music/a.mp3")
        )!!.value.startsWith("pa:").shouldBeTrue()
        TrackKeys.create(TrackIdentity()).shouldBeNull()
    }

    @Test
    fun `same song with different case and suffix gets the same fingerprint key`() {
        TrackKeys.create(song())!! shouldBeEqualTo
            TrackKeys.create(
                song(artist = "band", album = "FIRST ALBUM (Remastered)", title = "song one")
            )!!
    }

    @Test
    fun `matcher tiers`() {
        val a = song(mbid = "id1")
        TrackMatcher.match(a, song(mbid = "ID1", title = "other")) shouldBeEqualTo MatchTier.MBID
        TrackMatcher.match(song(), song(duration = 182)) shouldBeEqualTo MatchTier.TAGS
        // 4 s apart: only the weak tier
        TrackMatcher.match(song(), song(duration = 185)) shouldBeEqualTo MatchTier.WEAK
        TrackMatcher.match(song(), song(duration = 200)).shouldBeNull()
        // unknown duration is never automatic
        TrackMatcher.match(song(), song(duration = null)) shouldBeEqualTo MatchTier.WEAK
        TrackMatcher.match(song(), song(duration = null))!!.isAutomatic.shouldBeFalse()
        // different album with the same title and artist is weak, not automatic
        TrackMatcher.match(song(), song(album = "Live")) shouldBeEqualTo MatchTier.WEAK
        TrackMatcher.match(song(), song(title = "Other")).shouldBeNull()
        TrackMatcher.match(song(artist = null), song(artist = null)).shouldBeNull()
    }

    @Test
    fun `path suffix uses three then two segments and rejects ambiguity`() {
        val candidates = mapOf(
            "/storage/AAAA/Music/Band/Album/01 One.mp3" to "A",
            "/storage/AAAA/Music/Band/Album/02 Two.mp3" to "B",
            "/storage/AAAA/Other/Album/01 One.mp3" to "C"
        )
        TrackMatcher.suffixMatch("Music/Band/Album/02 Two.mp3", candidates) shouldBeEqualTo "B"
        // last 3 segments are unique for A
        TrackMatcher.suffixMatch("D:\\Music\\Band\\Album\\01 One.mp3", candidates) shouldBeEqualTo
            "A"
        // last 2 segments match A and C: ambiguous
        TrackMatcher.suffixMatch("Album/01 One.mp3", candidates).shouldBeNull()
        TrackMatcher.suffixMatch("01 One.mp3", candidates).shouldBeNull()
    }
}
