package org.moire.ultrasonic.playlist

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.isLocalPlaylistId
import org.moire.ultrasonic.data.isOverlayPlaylistId
import org.moire.ultrasonic.data.overlayPlaylistId
import org.moire.ultrasonic.data.overlayPlaylistLocalId
import org.moire.ultrasonic.sync.OverlayFixture
import org.moire.ultrasonic.sync.TrackIdentity
import org.moire.ultrasonic.sync.TrackSource
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class PlaylistTransferTest {
    private lateinit var f: OverlayFixture
    private lateinit var sync: PlaylistSync
    private val root = "/storage/AAAA-BBBB/Music"

    @Before
    fun setUp() {
        f = OverlayFixture()
        f.config(1)
        sync = PlaylistSync(f.dao, f.resolver, f.outbox, f.clock)
    }

    @After
    fun tearDown() = f.close()

    private fun cardSong(title: String, path: String): LibraryTrack {
        val identity = TrackIdentity("Artist $title", "Album", title, 200, null, path)
        val key = f.resolver.resolve(identity, TrackSource.sd("AAAA-BBBB", path))!!
        return LibraryTrack(key.value, identity)
    }

    private fun importer(vararg songs: LibraryTrack) =
        PlaylistImporter(sync, { songs.toList() }, { listOf(root) })

    private fun m3u(vararg lines: String) = ("#EXTM3U\n" + lines.joinToString("\n")).toByteArray()

    @Test
    fun `a foreign folder is suggested only when songs are missing and none is applied yet`() {
        val imp = importer(cardSong("a", "$root/a.mp3"), cardSong("b", "$root/b.mp3"))
        val first = imp.preview("old.m3u", m3u("C:\\Old\\a.mp3", "C:\\Old\\b.mp3"))
        first.missing shouldBeEqualTo 2
        first.offersRules.shouldBeTrue()
        first.suggestedRules.first().to shouldBeEqualTo root

        val again = imp.preview(
            "old.m3u",
            m3u("C:\\Old\\a.mp3", "C:\\Old\\b.mp3"),
            first.suggestedRules
        )
        again.found shouldBeEqualTo 2
        again.missing shouldBeEqualTo 0
        again.offersRules.shouldBeFalse()
    }

    @Test
    fun `nothing is suggested when every song is found`() {
        val imp = importer(cardSong("a", "$root/a.mp3"))
        val preview = imp.preview("ok.m3u", m3u("$root/a.mp3"))
        preview.found shouldBeEqualTo 1
        preview.offersRules.shouldBeFalse()
        preview.suggestedRules shouldBeEqualTo emptyList()
    }

    @Test
    fun `saving keeps missing songs as rows and stores the name from the file name`() {
        val imp = importer(cardSong("a", "$root/a.mp3"))
        val preview = imp.preview("Road trip.m3u8", m3u("$root/a.mp3", "$root/gone.mp3"))
        val id = imp.save(preview)
        f.dao.playlist(id)!!.name shouldBeEqualTo "Road trip"
        val items = f.dao.playlistItems(id)
        items.size shouldBeEqualTo 2
        items[0].trackKey?.isNotEmpty() shouldBeEqualTo true
        items[1].trackKey shouldBeEqualTo null
    }

    @Test
    fun `an empty library imports with every song missing and never throws`() {
        val preview = importer().preview("x.m3u", m3u("$root/a.mp3"))
        preview.found shouldBeEqualTo 0
        preview.missing shouldBeEqualTo 1
    }

    @Test
    fun `export writes UTF-8 M3U8 with the file path of each song`() {
        val imp = importer(cardSong("a", "$root/a.mp3"))
        val id = imp.save(imp.preview("Mix.m3u", m3u("$root/a.mp3")))
        val (name, text) = PlaylistExporter.fromLocal(f.dao, id)!!
        name shouldBeEqualTo "Mix"
        text.startsWith("#EXTM3U\n").shouldBeTrue()
        text.contains("#PLAYLIST:Mix").shouldBeTrue()
        text.trim().endsWith("$root/a.mp3").shouldBeTrue()
    }

    @Test
    fun `export of an unknown playlist gives nothing, and file names are made safe`() {
        PlaylistExporter.fromLocal(f.dao, 999) shouldBeEqualTo null
        PlaylistExporter.fileName("A/B: C?") shouldBeEqualTo "A_B_ C_.m3u8"
        PlaylistExporter.fileName("  ") shouldBeEqualTo "playlist.m3u8"
    }

    @Test
    fun `device playlist ids are told apart from file playlists and round trip`() {
        val id = overlayPlaylistId(42)
        isOverlayPlaylistId(id).shouldBeTrue()
        isLocalPlaylistId(id).shouldBeFalse()
        overlayPlaylistLocalId(id) shouldBeEqualTo 42L
        overlayPlaylistLocalId("local-m3u:abc") shouldBeEqualTo null
        isOverlayPlaylistId("123").shouldBeFalse()
    }

    @Test
    fun `the link dry run stores nothing until the user confirms`() {
        val a = cardSong("a", "$root/a.mp3")
        val imp = importer(a)
        val id = imp.save(imp.preview("Mix.m3u", m3u("$root/a.mp3")))
        val serverSong = ServerSong("s9", TrackIdentity("Artist z", "Album", "z", 120))
        val snapshot = ServerPlaylist("p1", "Mix", listOf(serverSong))
        val linker = PlaylistLinker(sync)

        val plan = linker.dryRun(id, 1, snapshot)!!
        f.dao.playlistLinks(id).size shouldBeEqualTo 0 // dry run: no link yet
        f.dao.allOps().size shouldBeEqualTo 0 // and nothing queued
        linkSummary(plan).nothingToChange.shouldBeFalse()

        linker.confirm(plan, snapshot)
        // the merge changed something: it is either linked or queued for sending
        (f.dao.playlistLinks(id).isNotEmpty() || f.dao.allOps().isNotEmpty()).shouldBeTrue()
    }

    @Test
    fun `undo of the last push is refused when nothing was pushed`() {
        PlaylistLinker(sync).undoLastPush(1, 1, "p1").shouldBeFalse()
    }

    @Test
    fun `creating on the server is planned without sending and counts card-only songs`() {
        val a = cardSong("a", "$root/a.mp3")
        val imp = importer(a)
        val id = imp.save(imp.preview("Mix.m3u", m3u("$root/a.mp3")))
        val plan = sync.planCreate(id, 1)!!
        plan.sendable shouldBeEqualTo 0 // the song has no server link
        plan.deviceOnly shouldBeEqualTo 1
        sync.confirmCreate(plan).shouldBeFalse() // nothing to send: nothing queued
        f.dao.allOps().size shouldBeEqualTo 0
    }
}
