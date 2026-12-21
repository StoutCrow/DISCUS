package org.moire.ultrasonic.playlist

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.overlay.LocalPlaylistItemRow
import org.moire.ultrasonic.sync.OpKind
import org.moire.ultrasonic.sync.OverlayFixture
import org.moire.ultrasonic.sync.PlaylistPayload
import org.moire.ultrasonic.sync.SongRef
import org.moire.ultrasonic.sync.TrackIdentity
import org.moire.ultrasonic.sync.TrackSource
import org.moire.ultrasonic.sync.song
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class PlaylistSyncTest {
    private lateinit var f: OverlayFixture
    private lateinit var sync: PlaylistSync

    @Before
    fun setUp() {
        f = OverlayFixture()
        f.config(1)
        sync = PlaylistSync(f.dao, f.resolver, f.outbox, f.clock)
    }

    @After
    fun tearDown() = f.close()

    private fun id(title: String) = song(title = title)

    private fun row(id: Long, pos: Int, key: String?, path: String?, title: String) =
        LocalPlaylistItemRow(id, pos, key, path, title, null, null, null, null)

    private fun server(vararg titles: String) = ServerPlaylist(
        "p1",
        "Mix",
        titles.map { ServerSong("srv-$it", id(it)) }
    )

    private fun keyOf(title: String) =
        f.resolver.resolve(id(title), TrackSource.server(1, "srv-$title"))!!.value

    private fun localItems(localId: Long) = f.dao.playlistItems(localId).map {
        it.title
            ?: it.rawPath
    }

    @Test
    fun `import keeps unmatched entries as missing`() {
        val matches = listOf(
            EntryMatch(
                PlaylistEntry(path = "/a.mp3", title = "A"),
                "k-a",
                org.moire.ultrasonic.sync.MatchTier.PATH_SUFFIX
            ),
            EntryMatch(PlaylistEntry(path = "/gone.mp3", title = "Gone"), null, null)
        )
        val id = sync.createLocal("Road", matches, listOf(PathRule("D:/", "/s/")))
        val items = f.dao.playlistItems(id)
        items.map { it.trackKey } shouldBeEqualTo listOf("k-a", null)
        items[1].rawPath shouldBeEqualTo "/gone.mp3"
        PathRule.decodeAll(f.dao.playlist(id)!!.pathRules) shouldBeEqualTo
            listOf(PathRule("D:/", "/s/"))
    }

    private fun linked(): Long {
        val remote = server("A", "B")
        val id = sync.createLocal(
            "Mix",
            listOf("A", "B").map {
                EntryMatch(
                    PlaylistEntry(title = it),
                    keyOf(it),
                    org.moire.ultrasonic.sync.MatchTier.TAGS
                )
            }
        )
        sync.link(id, 1, "p1", remote.songs.map { keyOf(it.identity.title!!) }, "Mix")
        return id
    }

    @Test
    fun `only the device changed pushes the whole list and backs up the server list`() {
        val id = linked()
        // add C on the device (C also exists on the server as a song)
        val kc = keyOf("C")
        f.dao.putPlaylistItems(
            listOf(
                row(id, 2, kc, null, "C")
            )
        )
        val remote = server("A", "B")
        val plan = sync.plan(id, 1, remote)!!
        plan.result.action shouldBeEqualTo PlaylistSyncAction.PUSH
        plan.result.summary.added shouldBeEqualTo 1
        sync.apply(plan, remote)
        val op = f.dao.allOps().single()
        op.kind shouldBeEqualTo OpKind.PL_REPLACE.name
        op.remoteId shouldBeEqualTo "p1"
        PlaylistPayload.decode(op.payload).songIds shouldBeEqualTo listOf("srv-A", "srv-B", "srv-C")
        f.dao.playlistBackups(1, "p1").single().songIds shouldBeEqualTo "srv-A\nsrv-B"
        // until the server confirmed, nothing more is planned
        sync.plan(id, 1, remote)!!.pending.shouldBeTrue()
        // confirmed: the agreed list is the new base
        sync.onSent(op, null)
        f.dao.playlistLinks(id).single().baseTrackKeys.lines().size shouldBeEqualTo 3
        sync.plan(id, 1, server("A", "B", "C"))!!.result.action shouldBeEqualTo
            PlaylistSyncAction.NONE
    }

    @Test
    fun `only the server changed pulls into the local list and queues nothing`() {
        val id = linked()
        val remote = server("B", "A", "D")
        val plan = sync.plan(id, 1, remote)!!
        plan.result.action shouldBeEqualTo PlaylistSyncAction.PULL
        sync.apply(plan, remote)
        localItems(id) shouldBeEqualTo listOf("B", "A", "D")
        f.dao.allOps().isEmpty().shouldBeTrue()
        sync.plan(id, 1, remote)!!.result.action shouldBeEqualTo PlaylistSyncAction.NONE
    }

    @Test
    fun `both changed merges, keeps device only songs at the end and pushes`() {
        val id = linked()
        // device: adds a card-only song (no server link)
        val sdKey = f.resolver.resolve(
            TrackIdentity("Zed", "Z", "Only here", 100),
            TrackSource.sd("v", "/v/z.mp3")
        )!!.value
        f.dao.putPlaylistItems(
            listOf(
                row(id, 2, sdKey, "/v/z.mp3", "Only here")
            )
        )
        // device: also removes B
        f.dao.clearPlaylistItems(id)
        f.dao.putPlaylistItems(
            listOf(
                org.moire.ultrasonic.data.overlay.LocalPlaylistItemRow(
                    id, 0,
                    keyOf(
                        "A"
                    ),
                    null, "A", null, null, null, null
                ),
                row(id, 1, sdKey, "/v/z.mp3", "Only here")
            )
        )
        val remote = server("A", "B", "N") // server added N
        val plan = sync.plan(id, 1, remote)!!
        plan.deviceOnly shouldBeEqualTo 1
        plan.result.action shouldBeEqualTo PlaylistSyncAction.MERGE
        sync.apply(plan, remote)
        PlaylistPayload.decode(f.dao.allOps().single().payload).songIds shouldBeEqualTo
            listOf("srv-A", "srv-N")
        localItems(id) shouldBeEqualTo listOf("A", "N", "Only here")
    }

    @Test
    fun `undo puts the previous server list back as a queued change`() {
        val id = linked()
        val remote = server("A", "B")
        f.dao.putPlaylistItems(
            listOf(
                org.moire.ultrasonic.data.overlay.LocalPlaylistItemRow(
                    id, 2,
                    keyOf(
                        "C"
                    ),
                    null, "C", null, null, null, null
                )
            )
        )
        sync.apply(sync.plan(id, 1, remote)!!, remote)
        sync.undoLastPush(1, "p1", id).shouldBeTrue()
        PlaylistPayload.decode(f.dao.allOps().single().payload).songIds shouldBeEqualTo
            listOf("srv-A", "srv-B")
        sync.undoLastPush(1, "p1", id).shouldBeFalse()
    }

    @Test
    fun `a playlist that is not linked has no plan`() {
        val id = sync.createLocal("Solo", emptyList())
        (sync.plan(id, 1, server("A")) == null).shouldBeTrue()
        SongRef(song(), TrackSource.server(1, "x")).source.kind shouldBeEqualTo "SERVER"
    }
}
