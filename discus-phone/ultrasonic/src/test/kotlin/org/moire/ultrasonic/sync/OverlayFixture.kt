package org.moire.ultrasonic.sync

import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import org.moire.ultrasonic.data.overlay.OverlayDatabase

/** An in-memory overlay with a fake clock and fake per-server settings. */
class OverlayFixture {
    val db: OverlayDatabase = Room.inMemoryDatabaseBuilder(
        ApplicationProvider.getApplicationContext(),
        OverlayDatabase::class.java
    ).allowMainThreadQueries().build()
    val dao = db.overlayDao()
    var now = 1_000_000L
    val configs = HashMap<Int, ServerSyncConfig>()
    val clock: () -> Long = { now }
    val resolver = TrackKeyResolver(dao, clock)
    val outbox = Outbox(dao, clock)
    val source = ServerConfigSource { configs[it] ?: ServerSyncConfig(it) }
    val ratings = RatingSync(dao, resolver, outbox, source, clock)
    val engine = RatingSyncEngine(dao, resolver, outbox, source, clock)

    fun config(
        id: Int,
        mode: SyncMode = SyncMode.MIRROR,
        master: Boolean = false,
        rating: Boolean? = null
    ) {
        configs[id] = ServerSyncConfig(id, mode, master, rating)
    }

    fun close() = db.close()
}

fun song(
    title: String = "Song One",
    artist: String = "The Band",
    album: String = "First Album",
    duration: Int = 181,
    mbid: String? = null,
    path: String? = null
) = TrackIdentity(artist, album, title, duration, mbid, path)
