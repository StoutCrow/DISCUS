/*
 * FileTagSync.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.tags

import android.content.ContentUris
import android.content.Context
import android.net.Uri
import android.provider.MediaStore
import androidx.annotation.OptIn
import androidx.core.net.toUri
import androidx.media3.common.MediaItem
import androidx.media3.common.util.UnstableApi
import androidx.media3.inspector.MetadataRetriever
import java.io.File
import java.util.concurrent.TimeUnit
import org.moire.ultrasonic.data.PathStamp
import org.moire.ultrasonic.data.SdCardLibraryDao
import org.moire.ultrasonic.data.SdCardTrackEntry
import org.moire.ultrasonic.data.overlay.FileTagRow
import org.moire.ultrasonic.data.overlay.OverlayDao
import org.moire.ultrasonic.data.overlay.UserTrackState
import org.moire.ultrasonic.sync.SyncStage
import org.moire.ultrasonic.sync.SyncStatus
import org.moire.ultrasonic.sync.TrackIdentity
import org.moire.ultrasonic.sync.TrackKeyResolver
import org.moire.ultrasonic.sync.TrackSource
import timber.log.Timber

/** Reads the tags of one catalog file. Null means the file could not be read. */
fun interface TagSource {
    fun read(entry: SdCardTrackEntry): FileTagValues?
}

/** Which files need their tags read again: new ones, and those whose modification time changed. */
object IncrementalDiff {
    fun changed(stamps: List<PathStamp>, known: Map<String, Long>): List<PathStamp> =
        stamps.filter { known[it.path] != it.dateModified }
}

data class TagRunResult(
    val read: Int = 0,
    val unchanged: Int = 0,
    val errors: Int = 0,
    val ratingsImported: Int = 0,
    /** True when the run stopped early (asked to, or hit [FileTagSync.run]'s limit): run again to continue. */
    val more: Boolean = false
)

/**
 * Reads tags of new and changed SD files into the overlay: MusicBrainz id (to key the song),
 * rating and play count. Files are never written. A file's rating is imported only when the
 * overlay has none yet, so a rating given in this app is never overwritten by a file.
 */
class FileTagSync(
    private val sd: SdCardLibraryDao,
    private val overlay: OverlayDao,
    private val reader: TagSource,
    private val resolver: TrackKeyResolver,
    private val clock: () -> Long = System::currentTimeMillis
) {
    @Suppress("CyclomaticComplexMethod")
    fun run(
        volume: String,
        limit: Int = DEFAULT_LIMIT,
        shouldStop: () -> Boolean = { false }
    ): TagRunResult {
        val stamps = sd.pathStamps(volume)
        val known = HashMap<String, Long>()
        stamps.chunked(CHUNK).forEach { chunk ->
            overlay.fileTags(chunk.map { it.path }).forEach { known[it.path] = it.dateModified }
        }
        val todo = IncrementalDiff.changed(stamps, known)
        var result = TagRunResult(unchanged = stamps.size - todo.size)
        for (chunk in todo.chunked(CHUNK)) {
            val entries = sd.tracksByPaths(chunk.map { it.path }).associateBy { it.path }
            for (stamp in chunk) {
                if (shouldStop() ||
                    result.read + result.errors >= limit
                ) {
                    return result.copy(more = true)
                }
                SyncStatus.show(
                    SyncStage.TAGS,
                    result.unchanged + result.read + result.errors,
                    stamps.size
                )
                val entry = entries[stamp.path] ?: continue
                result = readOne(entry, stamp.dateModified, result)
            }
        }
        return result
    }

    @Suppress("LongMethod", "CyclomaticComplexMethod") // one decision list per file
    private fun readOne(entry: SdCardTrackEntry, modified: Long, so: TagRunResult): TagRunResult {
        val now = clock()
        val prior = overlay.fileTag(entry.path)
        val tags = try {
            reader.read(entry)
        } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
            Timber.w(e, "Tag read failed for %s", entry.path)
            null
        }
        if (tags == null) {
            // Keep MediaStore values; retry only after the file changes.
            overlay.upsertFileTag(
                FileTagRow(
                    entry.path,
                    modified,
                    entry.size,
                    null,
                    null,
                    null,
                    FileTagRow.ERROR,
                    now
                )
            )
            return so.copy(errors = so.errors + 1)
        }
        val key = resolver.resolve(
            TrackIdentity(
                entry.artist,
                entry.album,
                entry.title,
                entry.duration,
                tags.mbid,
                entry.path
            ),
            TrackSource.sd(entry.volumeName, entry.path)
        )
        var imported = false
        if (key != null) {
            val state = overlay.state(key.value) ?: UserTrackState(key.value)
            var updated = state
            if (tags.rating != null && state.rating == null && prior?.fileRating != tags.rating) {
                updated = updated.copy(rating = tags.rating, ratingAt = now)
                imported = true
            }
            tags.playCount?.let { count ->
                val added = if (prior?.filePlayCount ==
                    null
                ) {
                    count
                } else {
                    maxOf(0, count - prior.filePlayCount)
                }
                if (prior?.filePlayCount == null) {
                    updated = updated.copy(playCount = maxOf(updated.playCount, count))
                } else if (added > 0) {
                    updated = updated.copy(playCount = updated.playCount + added)
                }
            }
            if (updated != state) overlay.upsertState(updated)
        }
        overlay.upsertFileTag(
            FileTagRow(
                entry.path, modified, entry.size, tags.mbid, tags.rating, tags.playCount,
                FileTagRow.OK, now, ratingImported = imported || prior?.ratingImported == true
            )
        )
        return so.copy(
            read = so.read + 1,
            ratingsImported =
                so.ratingsImported + if (imported) 1 else 0
        )
    }

    private companion object {
        const val CHUNK = 500
        const val DEFAULT_LIMIT = 2_000
    }
}

/** Reads tags with Media3's [MetadataRetriever], one file at a time, off the main thread. */
@OptIn(UnstableApi::class)
class MediaTagReader(private val context: Context) : TagSource {
    @Suppress("NestedBlockDepth")
    override fun read(entry: SdCardTrackEntry): FileTagValues? {
        val uri = uriOf(entry) ?: return null
        return try {
            MetadataRetriever.Builder(context, MediaItem.fromUri(uri)).build().use { retriever ->
                val groups = retriever.retrieveTrackGroups().get(TIMEOUT_S, TimeUnit.SECONDS)
                var found = FileTagValues()
                for (g in 0 until groups.length) {
                    val group = groups.get(g)
                    for (i in 0 until group.length) {
                        val metadata = group.getFormat(i).metadata ?: continue
                        val values = TagExtractor.fromMetadata(metadata)
                        found = FileTagValues(
                            mbid = found.mbid ?: values.mbid,
                            rating = found.rating ?: values.rating,
                            playCount = found.playCount ?: values.playCount
                        )
                    }
                }
                found
            }
        } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
            Timber.w(e, "Cannot read tags of %s", entry.path)
            null
        }
    }

    private fun uriOf(entry: SdCardTrackEntry): Uri? {
        val file = File(entry.path)
        if (file.canRead()) return file.toUri()
        return ContentUris.withAppendedId(
            MediaStore.Audio.Media.getContentUri(entry.volumeName),
            entry.mediaStoreId
        )
    }

    private companion object {
        const val TIMEOUT_S = 8L
    }
}
