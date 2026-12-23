package org.moire.ultrasonic.sync

import android.content.Context
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.After
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.data.MetaDatabase
import org.moire.ultrasonic.data.MirrorPlaylist
import org.moire.ultrasonic.data.overlay.PendingOpRow
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.FeatureId
import org.moire.ultrasonic.util.PowerGate
import org.moire.ultrasonic.util.PowerProfile
import org.moire.ultrasonic.util.PowerRules
import org.moire.ultrasonic.util.PowerState
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class LibrarySyncPartsTest {
    private val context: Context = ApplicationProvider.getApplicationContext()
    private val meta: MetaDatabase = Room.inMemoryDatabaseBuilder(context, MetaDatabase::class.java)
        .allowMainThreadQueries().build()
    private val fx = OverlayFixture()
    private val prefs = context.getSharedPreferences("sync-test", Context.MODE_PRIVATE)
    private val keep = KeepList { prefs }

    @After
    fun tearDown() {
        meta.close()
        fx.close()
        prefs.edit().clear().commit()
    }

    private fun t(
        id: String,
        album: String = "al",
        starred: Boolean = false,
        rating: Int? = null,
        plays: Int? = null
    ) = Track(
        id = id, serverId = 1, albumId = album, title = "Song $id", artist = "Band",
        album = "Album $album", duration = 100, starred = starred, userRating = rating,
        playCount = plays
    )

    @Test
    fun `auto-download wants kept albums, kept playlists and starred songs, once each`() {
        meta.trackDao().upsert(listOf(t("1", "A"), t("2", "A"), t("3", "B")))
        meta.mirrorPlaylistDao().replace(MirrorPlaylist("p", "Mix"), listOf("3", "1"))
        keep.setKept(1, "A", playlist = false, keep = true)
        keep.setKept(1, "p", playlist = true, keep = true)
        val plan = AutoDownload(keep) { meta }.plan(1, starred = listOf(t("9", "Z")))
        plan.pin.map { it.id } shouldBeEqualTo listOf("1", "2", "3", "9")
        plan.unpin shouldBeEqualTo emptyList()
    }

    @Test
    fun `auto-download lets go only of what it pinned itself and no longer wants`() {
        meta.trackDao().upsert(listOf(t("1", "A"), t("2", "B")))
        keep.setPinned(1, setOf("1", "2"))
        keep.setKept(1, "A", playlist = false, keep = true)
        // One the user pinned before is not claimed, so it is never let go here.
        val theirs = AutoDownload(keep) { meta }.plan(1, listOf(t("9", "Z"))) { it.id == "9" }
        ("9" in theirs.claimed).shouldBeFalse()
        val plan = AutoDownload(keep) { meta }.plan(1, emptyList())
        plan.unpin.map { it.id } shouldBeEqualTo listOf("2")
        keep.isKept(1, "A", playlist = false).shouldBeTrue()
        keep.isKept(1, "A", playlist = true).shouldBeFalse()
    }

    @Test
    fun `a mirrored song missing from getStarred2 is reported unstarred, with its rating`() {
        val remote = MirrorSnapshotSource.merge(
            starred = listOf(t("1", starred = true, rating = 4)),
            mirrorRows = listOf(
                t("1", starred = true, rating = 4),
                t("2", starred = true),
                t("3", rating = 2)
            )
        )
        remote.map { it.songId to it.starred } shouldBeEqualTo
            listOf("1" to true, "2" to false, "3" to false)
        remote.first { it.songId == "3" }.rating shouldBeEqualTo 2
        remote.all { it.ratingReported }.shouldBeTrue()
    }

    @Test
    fun `server play counts raise the device count, never lower it`() {
        val pull = PlayCountPull(fx.dao, fx.resolver)
        pull.pull(1, listOf(t("1", plays = 5))) shouldBeEqualTo 1
        pull.pull(1, listOf(t("1", plays = 3))) shouldBeEqualTo 0
        val key = fx.dao.link("SERVER", "1", "1")!!.trackKey
        fx.dao.state(key)!!.playCount shouldBeEqualTo 5
    }

    @Test
    fun `after a sent rating or star the mirror row says the same`() {
        meta.trackDao().upsert(listOf(t("1", rating = 2)))
        MirrorAfterSend.apply(meta, op(OpKind.RATE, "5"))
        MirrorAfterSend.apply(meta, op(OpKind.STAR, "1"))
        val row = meta.trackDao().byRef(1, "1")!!
        row.userRating shouldBeEqualTo 5
        row.starred.shouldBeTrue()
        MirrorAfterSend.apply(meta, op(OpKind.RATE, "0"))
        meta.trackDao().byRef(1, "1")!!.userRating shouldBeEqualTo null
    }

    @Test
    fun `background sync and auto-download follow their power rules`() {
        val metered = PowerRules.resolve(
            PowerProfile.BALANCED,
            false,
            PowerState(metered = true, charging = true)
        )
        val wifiCharging = PowerRules.resolve(
            PowerProfile.BALANCED,
            false,
            PowerState(charging = true)
        )
        val wifiBattery = PowerRules.resolve(PowerProfile.BALANCED, false, PowerState())
        PowerGate.allows(FeatureId.RECONCILE_SYNC, metered).shouldBeFalse()
        PowerGate.allows(FeatureId.RECONCILE_SYNC, wifiBattery).shouldBeTrue()
        PowerGate.allows(FeatureId.AUTO_DOWNLOAD, wifiBattery).shouldBeFalse()
        PowerGate.allows(FeatureId.AUTO_DOWNLOAD, wifiCharging).shouldBeTrue()
    }

    private fun op(kind: OpKind, payload: String) = PendingOpRow(
        serverId = 1,
        kind = kind.name,
        targetKey = "k",
        remoteId = "1",
        payload = payload,
        coalesceKey = "c",
        createdAt = 0,
        updatedAt = 0
    )
}
