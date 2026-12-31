/*
 * AudioBooks.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.air

import android.content.Context
import android.media.MediaMetadataRetriever
import android.net.Uri
import android.provider.DocumentsContract
import androidx.core.net.toUri
import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.time.LocalDate
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.discs.Named
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.discs.TitleNote
import org.moire.ultrasonic.discs.TitleShelf
import org.moire.ultrasonic.discs.TitleStatus
import org.moire.ultrasonic.discs.words
import org.moire.ultrasonic.util.StringSetting
import timber.log.Timber

/** An audiobook in the folder the user chose; [id] is where it is in there. */
data class AudioBook(val id: String, val title: String, val by: String?, val parts: List<Part>) {
    data class Part(val uri: String, val seconds: Int)

    val seconds = parts.sumOf { it.seconds }

    /** Without a year it belongs to the owned book of the same name. */
    val named get() = Named(TitleKind.BOOK, title, null)

    fun startOf(part: Int) = parts.take(part).sumOf { it.seconds }

    /** The part in which [second] of the whole book is, and which second of that it is. */
    fun at(second: Int): Pair<Int, Int> {
        var left = second.coerceIn(0, seconds)
        parts.forEachIndexed { index, part ->
            if (left < part.seconds || index == parts.lastIndex) return index to left
            left -= part.seconds
        }
        return 0 to 0
    }
}

/** A sound file in the folder; [path] are the folders it is in, from the chosen one on. */
data class AudioFile(
    val path: List<String>,
    val name: String,
    val uri: String,
    /** Says whether it is still the same file. */
    val stamp: String
)

data class AudioTags(
    val album: String? = null,
    val by: String? = null,
    val disc: Int = 0,
    val track: Int = 0,
    val seconds: Int = 0
)

/**
 * The audiobooks on this phone, and the place in each. Only the place is shared, as a fact about
 * the book (docs/owned-discs.md of Disctop); listening never reaches the history of the music.
 */
class AudioBooks(
    private val context: Context,
    private val own: File,
    private val shelf: TitleShelf,
    private val now: () -> Long = System::currentTimeMillis
) {
    private data class Place(val seconds: Int, val at: Long, val speed: Float)

    private val mutableState = MutableStateFlow<List<AudioBook>>(emptyList())
    val state: StateFlow<List<AudioBook>> = mutableState
    private val places by lazy {
        val json = load(PLACES)
        val all = HashMap<String, Place>()
        json.keys().forEach { id ->
            json.optJSONObject(id)?.let {
                val speed = it.optDouble("speed", 1.0).toFloat()
                all[id] = Place(it.optInt("seconds"), it.optLong("at"), speed)
            }
        }
        all
    }

    val hasFolder get() = folder.isNotEmpty()

    fun use(tree: Uri) {
        folder = "$tree"
        refresh()
    }

    /** Reads the folder; the tags only of files that are new. Can take a while the first time. */
    @Synchronized
    fun refresh() {
        if (!hasFolder) return
        try {
            val tree = folder.toUri()
            val files = ArrayList<AudioFile>()
            list(tree, DocumentsContract.getTreeDocumentId(tree), emptyList(), files)
            val known = load(TAGS)
            val saved = JSONObject()
            val tags = files.associate { file ->
                val key = "${file.uri} ${file.stamp}"
                val json = known.optJSONObject(key) ?: written(tagsOf(file))
                saved.put(key, json)
                file.uri to read(json)
            }
            save(TAGS, saved)
            mutableState.value = booksIn(files) { tags[it.uri] ?: AudioTags() }
        } catch (e: IOException) {
            Timber.i(e, "The folder of audiobooks could not be read")
        } catch (e: SecurityException) {
            Timber.w(e, "The folder of audiobooks may not be used any more")
        } catch (e: IllegalArgumentException) {
            Timber.w(e, "The folder of audiobooks is gone")
        }
    }

    private fun list(tree: Uri, id: String, path: List<String>, found: MutableList<AudioFile>) {
        if (path.size > DEEPEST) return
        val folder = DocumentsContract.buildChildDocumentsUriUsingTree(tree, id)
        val inside = ArrayList<Pair<String, String>>()
        context.contentResolver.query(folder, COLUMNS, null, null, null)?.use { rows ->
            while (rows.moveToNext()) {
                val child = rows.getString(0)
                val name = rows.getString(1).orEmpty()
                val type = rows.getString(2).orEmpty()
                if (type == DocumentsContract.Document.MIME_TYPE_DIR) {
                    inside += child to name
                } else if (type.startsWith("audio/") || isBook(name)) {
                    val uri = DocumentsContract.buildDocumentUriUsingTree(tree, child)
                    found += AudioFile(path, name, "$uri", "${rows.getLong(COLUMNS.lastIndex)}")
                }
            }
        }
        inside.forEach { (child, name) -> list(tree, child, path + name, found) }
    }

    @Suppress("TooGenericExceptionCaught") // the reader throws what it likes for a broken file
    private fun tagsOf(file: AudioFile): AudioTags {
        val reader = MediaMetadataRetriever()
        return try {
            reader.setDataSource(context, file.uri.toUri())
            fun tag(key: Int) = reader.extractMetadata(key)?.trim()?.ifEmpty { null }
            fun number(key: Int) = tag(key)?.takeWhile(Char::isDigit)?.toIntOrNull() ?: 0
            val length = tag(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull() ?: 0
            AudioTags(
                tag(MediaMetadataRetriever.METADATA_KEY_ALBUM),
                tag(MediaMetadataRetriever.METADATA_KEY_ALBUMARTIST)
                    ?: tag(MediaMetadataRetriever.METADATA_KEY_ARTIST),
                number(MediaMetadataRetriever.METADATA_KEY_DISC_NUMBER),
                number(MediaMetadataRetriever.METADATA_KEY_CD_TRACK_NUMBER),
                TimeUnit.MILLISECONDS.toSeconds(length).toInt()
            )
        } catch (e: Exception) {
            Timber.i("A sound file could not be read: %s", e.javaClass.simpleName)
            AudioTags()
        } finally {
            reader.release()
        }
    }

    private fun written(tags: AudioTags) = JSONObject().putOpt("album", tags.album)
        .putOpt("by", tags.by).put("disc", tags.disc).put("track", tags.track)
        .put("seconds", tags.seconds)

    private fun read(json: JSONObject) = AudioTags(
        json.words("album"),
        json.words("by"),
        json.optInt("disc"),
        json.optInt("track"),
        json.optInt("seconds")
    )

    /** Where to go on: here, or where another device left it if that was later. */
    @Synchronized
    fun placeOf(book: AudioBook): Int {
        val here = places[book.id]
        val there = shelf.state.value.book.lastOf(book.named)[TitleNote.What.LISTENED.word]
            ?.takeIf { !it.removed && isSameReading(book.seconds, it.of) }
        val isLater = there != null && there.changedAt > (here?.at ?: 0)
        return (if (isLater) there?.value?.toIntOrNull() else here?.seconds) ?: 0
    }

    @Synchronized
    fun speedOf(book: AudioBook) = places[book.id]?.speed ?: 1f

    /** The place on this phone; [speed] is null when it stays. */
    @Synchronized
    fun keep(book: AudioBook, seconds: Int, speed: Float? = null) {
        places[book.id] = Place(seconds, now(), speed ?: speedOf(book))
        val json = JSONObject()
        places.forEach { (id, place) ->
            json.put(
                id,
                JSONObject().put("seconds", place.seconds).put("at", place.at)
                    .put("speed", place.speed.toDouble())
            )
        }
        save(PLACES, json)
    }

    /** Tells the other devices too: each time is a file to sync, so only when it stops. */
    fun say(book: AudioBook, seconds: Int) {
        if (seconds <= 0 || book.seconds <= 0) return
        keep(book, seconds)
        val what = TitleNote.What.LISTENED
        share { shelf.reach(TitleNote(book.named, what, "$seconds", of = book.seconds)) }
    }

    /** It was heard to its end: it is read, and starts over the next time. */
    fun finish(book: AudioBook, today: LocalDate = LocalDate.now()) {
        keep(book, 0)
        val status = TitleNote.What.STATUS
        val read = TitleNote(book.named, status, TitleStatus.FINISHED.word, "$today")
        val listened = TitleNote(book.named, TitleNote.What.LISTENED)
        share { shelf.say(listOf(read to true, listened to false)) }
    }

    private fun share(change: () -> Unit) = try {
        change()
    } catch (e: IOException) {
        Timber.w(e, "The place in an audiobook could not be shared")
    }

    private fun load(name: String): JSONObject = try {
        JSONObject(File(own, name).takeIf { it.isFile }?.readText() ?: "{}")
    } catch (e: IOException) {
        Timber.w(e, "%s could not be read", name)
        JSONObject()
    } catch (e: JSONException) {
        Timber.w(e, "%s makes no sense", name)
        JSONObject()
    }

    private fun save(name: String, json: JSONObject) = try {
        own.mkdirs()
        val part = File(own, "$name.part")
        part.writeText("$json")
        val target = File(own, name).toPath()
        Files.move(part.toPath(), target, StandardCopyOption.REPLACE_EXISTING)
        Unit
    } catch (e: IOException) {
        Timber.w(e, "%s could not be saved", name)
    }

    companion object {
        private var folder by StringSetting("audiobook_folder")
        private const val PLACES = "audiobook-places.json"
        private const val TAGS = "audiobook-tags.json"
        private const val DEEPEST = 6
        private const val NEAR_S = 60
        private const val NEAR_PART = 100
        private val COLUMNS = arrayOf(
            DocumentsContract.Document.COLUMN_DOCUMENT_ID,
            DocumentsContract.Document.COLUMN_DISPLAY_NAME,
            DocumentsContract.Document.COLUMN_MIME_TYPE,
            DocumentsContract.Document.COLUMN_LAST_MODIFIED
        )

        /** Folders like "CD 1" belong to the one they are in. */
        private val DISC = Regex("(cd|dis[ck]|part|side)[ _.-]*(\\d+)", RegexOption.IGNORE_CASE)

        private fun isBook(name: String) = name.endsWith(".m4b", ignoreCase = true)

        /** Another reading of the book has its words elsewhere. */
        fun isSameReading(here: Int, there: Int?) = there != null &&
            kotlin.math.abs(here - there) <= maxOf(NEAR_S, here / NEAR_PART)

        /** One .m4b is a book, and so is a folder with other sound files, or a loose one. */
        fun booksIn(files: List<AudioFile>, tags: (AudioFile) -> AudioTags): List<AudioBook> =
            files.groupBy { file ->
                val folder = file.path.dropLastWhile { DISC.matches(it.trim()) }
                val isAlone = isBook(file.name) || folder.isEmpty()
                if (isAlone) file.path + file.name else folder
            }.map { (id, all) ->
                val sorted = all.sortedWith(
                    compareBy<AudioFile> { tags(it).disc.takeIf { disc -> disc > 0 } ?: discOf(it) }
                        .thenBy { tags(it).track }.thenBy { it.name.lowercase() }
                )
                val first = tags(sorted[0])
                val name = id.last().let { if (all.size == 1) it.substringBeforeLast('.') else it }
                AudioBook(
                    id.joinToString("/"),
                    first.album ?: name,
                    first.by,
                    sorted.map { AudioBook.Part(it.uri, tags(it).seconds) }
                )
            }.sortedBy { it.title.lowercase() }

        private fun discOf(file: AudioFile) = file.path.lastOrNull()
            ?.let { DISC.matchEntire(it.trim()) }?.groupValues?.get(2)?.toIntOrNull() ?: 0
    }
}
