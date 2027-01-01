package org.moire.ultrasonic.playlist

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.moire.ultrasonic.sync.MatchTier
import org.moire.ultrasonic.sync.TrackIdentity

class PlaylistMatcherMergeTest {
    private fun lib(
        ref: String,
        title: String,
        path: String,
        mbid: String? = null,
        duration: Int = 200,
        artist: String = "Band",
        album: String = "Alb"
    ) = LibraryTrack(ref, TrackIdentity(artist, album, title, duration, mbid, path))

    private val tracks = listOf(
        lib("1", "One", "/storage/AAAA/Music/Band/Alb/01 One.mp3", mbid = "mb-1"),
        lib("2", "Two", "/storage/AAAA/Music/Band/Alb/02 Two.mp3"),
        lib("3", "Three", "/storage/AAAA/Music/Other/Alb/03 Three.mp3"),
        lib("4", "Three", "/storage/AAAA/Music/Another/Alb/03 Three.mp3", artist = "Other Band")
    )
    private val matcher = PlaylistMatcher(tracks)

    @Test
    fun `tiers in order, first hit wins`() {
        // mbid beats a wrong path
        matcher.matchOne(PlaylistEntry(path = "/x/nope.mp3", mbid = "MB-1")).let {
            it.ref shouldBeEqualTo "1"
            it.tier shouldBeEqualTo MatchTier.MBID
        }
        // windows path with a rule: exact path
        val rule = listOf(PathRule("D:/Music", "/storage/AAAA/Music"))
        matcher.matchOne(PlaylistEntry(path = "D:/Music/Band/Alb/02 Two.mp3"), rule).let {
            it.ref shouldBeEqualTo "2"
            it.tier shouldBeEqualTo MatchTier.PATH_SUFFIX
        }
        // no rule: the last three segments still find it
        matcher.matchOne(
            PlaylistEntry(path = "D:/Elsewhere/Band/Alb/02 Two.mp3")
        ).ref shouldBeEqualTo
            "2"
    }

    @Test
    fun `ambiguous suffix is rejected and falls to tags, then weak, then missing`() {
        // last 3 segments are unique here (Other/Alb/03 Three.mp3 vs Another/Alb/...): found
        matcher.matchOne(PlaylistEntry(path = "X/Other/Alb/03 Three.mp3")).ref shouldBeEqualTo "3"
        // last 2 segments are shared by 3 and 4: ambiguous, no tags -> missing
        matcher.matchOne(PlaylistEntry(path = "Alb/03 Three.mp3")).isMissing.shouldBeTrue()
        // tags: artist, title, duration but no album given: weak
        matcher.matchOne(
            PlaylistEntry(
                path = "gone/x.mp3",
                artist = "Other Band",
                title = "Three",
                durationSec = 201
            )
        ).let {
            it.ref shouldBeEqualTo "4"
            it.tier shouldBeEqualTo MatchTier.WEAK
            it.needsReview.shouldBeTrue()
        }
        // album given and the same: automatic tags tier
        matcher.matchOne(
            PlaylistEntry(artist = "band", album = "ALB", title = "two", durationSec = 199)
        ).tier shouldBeEqualTo
            MatchTier.TAGS
        matcher.matchOne(
            PlaylistEntry(path = "nothing/here.mp3", title = "Unknown")
        ).isMissing.shouldBeTrue()
    }

    @Test
    fun `merge covers the nine change combinations`() {
        val base = listOf("a", "b", "c")
        PlaylistMerge.merge(base, base, base).action shouldBeEqualTo PlaylistSyncAction.NONE
        PlaylistMerge.merge(base, listOf("a", "b", "c", "d"), base).action shouldBeEqualTo
            PlaylistSyncAction.PUSH
        PlaylistMerge.merge(base, base, listOf("c", "b", "a")).action shouldBeEqualTo
            PlaylistSyncAction.PULL
        PlaylistMerge.merge(base, listOf("a", "x"), listOf("a", "x")).action shouldBeEqualTo
            PlaylistSyncAction.NONE
        val both = PlaylistMerge.merge(base, listOf("a", "b", "c", "L"), listOf("R", "a", "b", "c"))
        both.action shouldBeEqualTo PlaylistSyncAction.MERGE
        // remote order, then device additions
        both.merged shouldBeEqualTo listOf("R", "a", "b", "c", "L")
    }

    @Test
    fun `removal on one side, untouched on the other is removed and moved beats removed`() {
        val base = listOf("a", "b", "c", "d")
        // device removed b; server added e
        PlaylistMerge.merge(
            base,
            listOf("a", "c", "d"),
            listOf("a", "b", "c", "d", "e")
        ).merged shouldBeEqualTo
            listOf("a", "c", "d", "e")
        // device removed b; server moved b to the front: keep it
        PlaylistMerge.merge(
            base,
            listOf("a", "c", "d"),
            listOf("b", "a", "c", "d")
        ).merged shouldBeEqualTo
            listOf("b", "a", "c", "d")
        // both removed c
        PlaylistMerge.merge(
            base,
            listOf("a", "b", "d"),
            listOf("a", "b", "d", "z")
        ).merged shouldBeEqualTo
            listOf("a", "b", "d", "z")
        // both added the same song: once
        PlaylistMerge.merge(base, base + "n", listOf("n") + base).merged shouldBeEqualTo
            listOf("n", "a", "b", "c", "d")
    }

    @Test
    fun `duplicates are kept by count`() {
        val base = listOf("a", "b", "a")
        PlaylistMerge.merge(
            base,
            listOf("a", "b", "a", "a"),
            listOf("b", "a", "a")
        ).merged shouldBeEqualTo
            listOf("b", "a", "a", "a")
        PlaylistMerge.merge(base, listOf("a", "b"), base).merged shouldBeEqualTo listOf("a", "b")
    }

    @Test
    fun `summary counts added removed and moved`() {
        val s = PlaylistMerge.summarize(listOf("a", "b", "c"), listOf("c", "a", "d"))
        s.added shouldBeEqualTo 1
        s.removed shouldBeEqualTo 1
        s.moved shouldBeEqualTo 1
        PlaylistMerge.summarize(listOf("a", "b"), listOf("a", "b")).isEmpty.shouldBeTrue()
        PlaylistMerge.summarize(listOf("a", "b"), listOf("b", "a")).isEmpty.shouldBeFalse()
    }

    @Test
    fun `ten thousand entries match without trouble`() {
        val big = (0 until 10_000).map {
            lib("t$it", "Title $it", "/s/Music/Artist ${it % 50}/Album ${it % 500}/$it Title.mp3")
        }
        val m = PlaylistMatcher(big)
        val entries = big.map {
            PlaylistEntry(path = "D:/Music/${it.identity.path!!.removePrefix("/s/Music/")}")
        }
        m.match(entries).count { it.ref != null } shouldBeEqualTo 10_000
    }
}
