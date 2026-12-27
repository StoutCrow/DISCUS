/*
 * BackupTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.backup

import android.content.Context
import androidx.core.content.edit
import androidx.media3.common.HeartRating
import androidx.media3.common.StarRating
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.cancel
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.mockito.kotlin.any
import org.mockito.kotlin.anyOrNull
import org.mockito.kotlin.doAnswer
import org.mockito.kotlin.mock
import org.moire.ultrasonic.data.LocalStars
import org.moire.ultrasonic.data.RatingUpdate
import org.moire.ultrasonic.data.SdCardLibraryDatabase
import org.moire.ultrasonic.data.SdCardTrackEntry
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.overlay.PlayRow
import org.moire.ultrasonic.diary.Diary
import org.moire.ultrasonic.diary.DiaryEvent
import org.moire.ultrasonic.discs.Belonging
import org.moire.ultrasonic.discs.Belongings
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscDevice
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.DiscShelf
import org.moire.ultrasonic.discs.Thing
import org.moire.ultrasonic.discs.Title
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.discs.TitleNote
import org.moire.ultrasonic.discs.TitleShelf
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.SearchResult
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.HistoryFile
import org.moire.ultrasonic.service.Mark
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.Taste
import org.moire.ultrasonic.service.TasteBook
import org.moire.ultrasonic.sync.OverlayFixture
import org.moire.ultrasonic.sync.SongRefs
import org.robolectric.RobolectricTestRunner

/** Backups as Discus and Discus Desktop share them (docs/backup.md there). */
@RunWith(RobolectricTestRunner::class)
class BackupTest {
    @get:Rule
    val files = TemporaryFolder()
    private val scope = CoroutineScope(Dispatchers.Unconfined)
    private val phones = ArrayList<Phone>()

    @After
    fun tearDown() {
        scope.cancel()
        phones.forEach(Phone::close)
    }

    private class Server {
        var online = true
        val songs = listOf("a", "b", "c", "d")
        val hearted = sortedSetOf<String>()
        val lists = sortedMapOf<String, Pair<String, MutableList<String>>>()
        private var made = 0

        fun track(id: String) =
            Track(id, serverId = 1, title = "Title $id", artist = "Band", album = "LP")

        fun tracks(ids: Collection<String>) = ids.map(::track)

        private fun <T> answer(value: () -> T): T =
            if (online) value() else throw IOException("away")

        private fun lists(taste: Boolean) = answer {
            lists.filter { (_, list) -> Mark.entries.any { it.listName == list.first } == taste }
                .map { (id, list) -> Playlist(id, list.first) }
        }

        val service: MusicService = mock {
            on { getStarred2() } doAnswer { answer { SearchResult(songs = tracks(hearted)) } }
            on { getTasteLists() } doAnswer { lists(true) }
            on { getPlaylists(any()) } doAnswer { lists(false) }
            on { getTasteSongs(any()) } doAnswer {
                tracks(lists.getValue(it.getArgument(0)).second)
            }
            on { getPlaylist(any(), any()) } doAnswer {
                MusicDirectory().apply {
                    addAll(tracks(lists.getValue(it.getArgument(0)).second))
                }
            }
            on { createPlaylist(anyOrNull(), anyOrNull(), any()) } doAnswer {
                val songs = it.getArgument<List<Track>>(2).map(Track::id)
                lists["new${++made}"] = it.getArgument<String>(1) to songs.toMutableList()
            }
            on { addSongToPlaylist(any(), any()) } doAnswer {
                lists.getValue(it.getArgument(0)).second += it.getArgument<String>(1)
            }
            on { removeSongFromPlaylist(any(), any()) } doAnswer {
                lists.getValue(it.getArgument(0)).second.removeAt(it.getArgument<Int>(1))
                Unit
            }
            on { deletePlaylist(any()) } doAnswer {
                lists.remove(it.getArgument<String>(0))
                Unit
            }
        }
    }

    private class Widgets : WidgetCopies {
        val placed = HashMap<String, List<String>>()
        val waits = HashMap<String, List<String>>()

        override fun now() = placed
        override fun waiting(kind: String) = waits[kind].orEmpty()
        override fun checked(kind: String, choices: List<String>) = choices

        override fun set(kind: String, choices: List<String>, waiting: List<String>) {
            placed[kind]?.let { placed[kind] = choices.take(it.size) }
            waits[kind] = waiting
        }
    }

    private inner class Phone(val server: Server, name: String, music: String) {
        val f = OverlayFixture()
        private val context = ApplicationProvider.getApplicationContext<Context>()
        private val sd = Room.inMemoryDatabaseBuilder(context, SdCardLibraryDatabase::class.java)
            .allowMainThreadQueries().build()
        val prefs = context.getSharedPreferences(name, Context.MODE_PRIVATE)
        private val stars = context.getSharedPreferences("$name-stars", Context.MODE_PRIVATE)
        private val device = DiscDevice({ name }, "Phone $name")
        val shelf = DiscShelf(files.newFolder(name), device, shared = { null })
        val titles = TitleShelf(files.newFolder("$name-titles"), device, shared = { null })
        val belongings = Belongings(files.newFolder("$name-loans"), device, shared = { null })
        val diary = Diary(files.newFolder("$name-diary"), device, { null }, { null })
        private val taste = Taste(
            f.dao,
            f.outbox,
            Taste.Server({ 1 }, { true }, { server.service }),
            scope,
            f.clock
        )
        private val data =
            PhoneData(
                f.dao,
                sd.sdCardLibraryDao(),
                shelf,
                titles,
                taste,
                LocalStars { stars },
                belongings,
                diary
            )
        private val remote = BackupServer({ 1 }, { "me" }, { server.service }) {
            server.tracks(server.songs)
        }
        val widgets = Widgets()
        private val settings = PhoneSettings(widgets) { prefs }
        private val restore = Restore(data, remote, settings, ::rate, files.newFile("$name.undo"))
        val planner = RestorePlanner(data, remote, settings) { emptyList() }
        val songs get() = data.songs().associateBy { it.title.orEmpty() }
        val book get() = TasteBook(f.dao.allTaste())
        val rows get() = f.dao.allPlays().map { it.startedAt }

        init {
            phones += this
            sd.sdCardLibraryDao().upsertAll(
                (1L..4L).map {
                    SdCardTrackEntry(
                        mediaStoreId = it + name.length * 10, volumeName = "v",
                        path = "$music/Band/$it.mp3", title = "File $it", artist = "Band",
                        album = "Own", genre = null, trackNumber = null, discNumber = null,
                        duration = 100, size = 1
                    )
                }
            )
        }

        fun close() {
            f.close()
            sd.close()
        }

        fun rate(update: RatingUpdate): Boolean {
            val rating = update.rating
            if (isSdTrackId(update.id)) {
                val ref = SongRefs.of(update.track!!, 1)!!
                if (rating is HeartRating) f.ratings.setStarred(ref, rating.isHeart)
                if (rating is StarRating) f.ratings.setRating(ref, rating.starRating.toInt())
            } else if (rating is HeartRating) {
                if (rating.isHeart) server.hearted += update.id else server.hearted -= update.id
            }
            return true
        }

        fun heart(title: String) = songs.getValue(title).let {
            rate(RatingUpdate(it.id, HeartRating(true), track = it))
        }

        fun stars(title: String, count: Int) = songs.getValue(title).let {
            rate(RatingUpdate(it.id, StarRating(5, count.toFloat()), track = it))
        }

        fun mark(track: Track, mark: Mark) = taste.set(track, mark)

        fun save(): ByteArray = ByteArrayOutputStream().also {
            BackupMaker(data, remote, settings, device).make(5, "no server").write(it)
        }.toByteArray()

        fun plan(backup: ByteArray) = planner.plan(BackupFile.read(ByteArrayInputStream(backup)))

        fun restore(backup: ByteArray, replace: Boolean = false) =
            restore.apply(plan(backup).changes.filter { replace || !it.differs })

        fun undo() = restore.undo()
    }

    private fun play(at: Long) = PlayRow(
        at, "k", "a", 1, "Title a", "Band", null, "LP", null, null, null, null, null, 100, 90_000
    )

    /** A phone on which all kinds of things were chosen. */
    private fun oldPhone() = Phone(Server(), "old", "/storage/1111-2222/Music").apply {
        heart("File 1")
        stars("File 2", 4)
        mark(songs.getValue("File 3"), Mark.DISLIKE)
        server.hearted += "a"
        server.lists["1"] = Mark.LIKE.listName to mutableListOf("b")
        server.lists["2"] = "Road trip" to mutableListOf("c", "a")
        shelf.own(Disc(DiscFormat.RECORD, "Band", "LP", 1980, barcode = "123"))
        shelf.wish(Disc(DiscFormat.CD, "Band", "Other"))
        val tape = Title(TitleKind.MOVIE, "vhs", "Tape", 1987)
        titles.own(tape)
        diary.save(DiaryEvent("", title = "Sample Tour", date = "2026-05"))
        belongings.note(
            listOf(Belonging(Thing.of(tape), Belonging.What.LOAN, who = "Person A"))
        )
        titles.say(TitleNote(tape.named, TitleNote.What.RATING, "9"), true)
        f.dao.putPlay(play(10))
        prefs.edit {
            putString("theme", "dark")
            putBoolean("swipe_tabs", false)
            putString("cacheLocation", "content://secret")
            putString("paired_devices", "secret")
        }
    }

    private fun Phone.isEmpty() {
        assertFalse(songs.values.any { it.starred || (it.userRating ?: 0) > 0 })
        assertTrue(f.dao.allTaste().isEmpty())
        assertTrue(server.hearted.isEmpty())
        assertTrue(server.lists.isEmpty())
        assertEquals(DiscShelf.State(), shelf.state.value)
        assertTrue(belongings.state.value.all.isEmpty())
        assertTrue(diary.state.value.entries.isEmpty())
        val said = titles.state.value
        assertEquals(TitleShelf.State(notes = said.notes.filter { it.removed }), said)
        assertTrue(rows.isEmpty())
        assertNull(prefs.getString("theme", null))
    }

    @Test
    fun `a new phone and server get all of it, a second time nothing, and undo takes it away`() {
        val backup = oldPhone().save()
        val new = Phone(Server(), "newer", "/storage/emulated/0/Music")
        assertEquals(0, new.restore(backup))

        assertTrue(new.songs.getValue("File 1").starred)
        assertEquals(4, new.songs.getValue("File 2").userRating)
        assertEquals(Mark.DISLIKE, new.book.of(new.songs.getValue("File 3")))
        assertEquals(setOf("a"), new.server.hearted.toSet())
        assertEquals(Mark.LIKE, new.book.of(new.server.track("b")))
        assertEquals("Road trip" to listOf("c", "a"), new.server.lists.values.single())
        assertEquals("123", new.shelf.state.value.owned.single().barcode)
        assertEquals("Other", new.shelf.state.value.wanted.single().album)
        val tape = new.titles.state.value.titles.single()
        assertEquals("Sample Tour", new.diary.state.value.entries.single().event.name)
        assertEquals("Person A", new.belongings.state.value.loan(Thing.of(tape))?.who)
        assertEquals(9, new.titles.state.value.book.factsOf(tape.named).rating)
        assertEquals(listOf(10L), new.rows)
        assertEquals(HistoryFile.RESTORED, new.f.dao.allPlays().single().serverId)
        assertEquals("dark", new.prefs.getString("theme", null))
        assertFalse(new.prefs.getBoolean("swipe_tabs", true))
        assertEquals(emptyList<Change>(), new.plan(backup).changes)

        assertEquals(0, new.undo())
        new.isEmpty()
    }

    @Test
    fun `widgets get their settings back, and those to come find theirs waiting`() {
        val old = oldPhone()
        old.widgets.placed["ALBUMS"] = listOf("one", "two")
        old.prefs.edit { putString("sound_for_PHONE|", "true;-1;300,0,-200") }
        val backup = old.save()
        val new = Phone(Server(), "newer", "/storage/emulated/0/Music")
        new.widgets.placed["ALBUMS"] = listOf("plain")
        assertTrue(new.plan(backup).changes.any { it is Change.SetWidgets && it.isMissing })
        new.restore(backup)
        assertEquals(listOf("one"), new.widgets.placed["ALBUMS"])
        assertEquals(listOf("one", "two"), new.widgets.waiting("ALBUMS"))
        assertEquals("true;-1;300,0,-200", new.prefs.getString("sound_for_PHONE|", null))
        assertEquals(emptyList<Change>(), new.plan(backup).changes)
        new.undo()
        assertEquals(listOf("plain"), new.widgets.placed["ALBUMS"])
        assertEquals(emptyList<String>(), new.widgets.waiting("ALBUMS"))
    }

    @Test
    fun `what is here stays unless the backup's version is wanted`() {
        val backup = oldPhone().save()
        val new = Phone(Server(), "newer", "/storage/emulated/0/Music")
        new.stars("File 2", 1)
        new.mark(new.songs.getValue("File 3"), Mark.LIKE)
        new.server.lists["9"] = "road trip" to mutableListOf("d", "a")
        new.server.lists["8"] = Mark.DISLIKE.listName to mutableListOf("b")
        new.restore(backup)
        assertEquals(1, new.songs.getValue("File 2").userRating)
        assertEquals(Mark.LIKE, new.book.of(new.songs.getValue("File 3")))
        assertEquals(listOf("d", "a"), new.server.lists.getValue("9").second)

        new.restore(backup, replace = true)
        assertEquals(4, new.songs.getValue("File 2").userRating)
        assertEquals(Mark.DISLIKE, new.book.of(new.songs.getValue("File 3")))
        assertEquals(listOf("d", "a", "c"), new.server.lists.getValue("9").second)
        // On a server the mark that is there always stays.
        assertEquals(Mark.DISLIKE, new.book.of(new.server.track("b")))

        new.undo()
        assertEquals(1, new.songs.getValue("File 2").userRating)
        assertEquals(Mark.LIKE, new.book.of(new.songs.getValue("File 3")))
        assertEquals(listOf("d", "a"), new.server.lists.getValue("9").second)
    }

    @Test
    fun `a server that is away is named, not saved as empty, and waits in a restore`() {
        val old = oldPhone()
        val whole = old.save()
        old.server.online = false
        val backup = BackupFile.read(ByteArrayInputStream(old.save()))
        assertEquals(listOf("no server"), backup.about.strings("notSaved"))
        assertNull(backup.json(BackupFile.PLAYLISTS))
        assertNull(backup.json(BackupFile.LIKES)?.optJSONObject("server"))

        val new = Phone(Server().apply { online = false }, "newer", "/storage/emulated/0/Music")
        val plan = new.plan(whole)
        assertTrue(plan.noServer)
        assertTrue(plan.changes.any { it is Change.Heart })
        assertFalse(plan.changes.any { it is Change.NewList })
    }

    @Test
    fun `nothing private is in it, and no setting that is not on the list comes out of one`() {
        val backup = BackupFile.read(ByteArrayInputStream(oldPhone().save()))
        assertFalse("secret" in backup.text(BackupFile.PHONE).orEmpty())
        val new = Phone(Server(), "newer", "/storage/emulated/0/Music")
        val plan = new.plan(
            zip(
                "discus.json" to """{"settings":{"cacheLocation":"x","theme":3,"maxSongs":"many",
                    "swipe_tabs":"yes","maxAlbums":"30"}}"""
            )
        )
        assertEquals(listOf(Change.ChangeSetting("maxAlbums", "30")), plan.changes)
    }

    @Test
    fun `only backups are read, and of them only what is known`() {
        assertThrows(NotABackup::class.java) { BackupFile.read(ByteArrayInputStream(ByteArray(9))) }
        val file = oldPhone().save()
        assertThrows(NotABackup::class.java) {
            BackupFile.read(ByteArrayInputStream(file.copyOf(file.size / 3)))
        }
        val newer = """{"type":"discus-backup","version":2}"""
        val error = assertThrows(NotABackup::class.java) {
            BackupFile.read(ByteArrayInputStream(zip("backup.json" to newer)))
        }
        assertTrue(error.isNewer)
        val other = BackupFile.read(ByteArrayInputStream(zip("../likes.json" to "{}")))
        assertNull(other.text("../likes.json"))
        val song = """{"title":"x","file":"../../secret.mp3"}"""
        val songs = org.json.JSONObject("""{"s":[$song]}""").songs("s")
        assertNull(songs.single().onPhone(listOf(Track("1", path = "/a/../../secret.mp3"))))
    }

    private fun zip(vararg entries: Pair<String, String>): ByteArray {
        val bytes = ByteArrayOutputStream()
        ZipOutputStream(bytes).use { zip ->
            val about = "backup.json" to """{"type":"discus-backup","version":1}"""
            (mapOf(about) + entries).forEach { (name, text) ->
                zip.putNextEntry(ZipEntry(name))
                zip.write(text.encodeToByteArray())
            }
        }
        return bytes.toByteArray()
    }
}
