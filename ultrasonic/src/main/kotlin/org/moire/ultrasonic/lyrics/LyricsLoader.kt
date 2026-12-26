/*
 * LyricsLoader.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

import android.content.ContentUris
import android.content.Context
import android.net.Uri
import android.provider.MediaStore
import androidx.annotation.OptIn
import androidx.core.net.toUri
import androidx.media3.common.MediaItem
import androidx.media3.common.Metadata
import androidx.media3.common.util.UnstableApi
import androidx.media3.extractor.metadata.id3.BinaryFrame
import androidx.media3.extractor.metadata.vorbis.VorbisComment
import androidx.media3.inspector.MetadataRetriever
import java.io.File
import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.data.sdMediaStoreId
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.MusicServiceFactory
import timber.log.Timber

private const val EMBEDDED_TIMEOUT_S = 8L
private const val SD_ID_PARTS = 3

/** Path of the `.lrc` file that sits next to [audioPath] with the same name. */
fun siblingLrcPath(audioPath: String): String =
    audioPath.substringBeforeLast('.', audioPath) + ".lrc"

/** The song's file, when it is one of the phone's own. */
fun localAudioUri(track: Track): Uri? {
    track.path?.let { path ->
        if (File(path).canRead()) return File(path).toUri()
    }
    val mediaId = sdMediaStoreId(track.id) ?: return null
    val volume = track.id.split(':').takeIf { it.size >= SD_ID_PARTS }?.get(1) ?: return null
    return ContentUris.withAppendedId(MediaStore.Audio.Media.getContentUri(volume), mediaId)
}

/**
 * Finds the lyrics of a track, in this order: OpenSubsonic getLyricsBySongId, legacy
 * getLyrics, a sibling `.lrc`, lyrics embedded in the file (USLT, SYLT, Vorbis LYRICS).
 * Server sources are skipped for local-only tracks and while offline.
 */
@Suppress("TooGenericExceptionCaught") // every source is optional
class LyricsLoader(
    private val context: Context,
    private val musicServiceFactory: MusicServiceFactory,
    private val activeServerProvider: ActiveServerProvider,
    private val onlineLyrics: OnlineLyrics,
    private val shared: SharedLyrics
) {
    /**
     * What the user timed by hand; else the song's own lyrics, or those found online by this app
     * or on the PC when more exact.
     */
    suspend fun load(track: Track): LyricsDoc = withContext(Dispatchers.IO) {
        shared.timedByHand(track)?.let { return@withContext it }
        val own = ownLyrics(track)
        val saved = onlineLyrics.saved(track)
        val best = if (saved != null && saved.detail > own.detail) saved else own
        if (best.detail == MOST_DETAIL) best else shared.find(track) ?: best
    }

    /**
     * Whether to search online without being asked: allowed, and [shown] can improve. The Offline
     * server does not rule it out: it means no music server, not no internet.
     */
    suspend fun shouldSearch(track: Track, shown: LyricsDoc): Boolean =
        OnlineLyricsSettings.mode == OnlineLyricsSettings.ON && canImprove(track, shown)

    /** Whether to offer a search next to the lyrics [shown], where each one is asked for. */
    suspend fun shouldOffer(track: Track, shown: LyricsDoc): Boolean =
        OnlineLyricsSettings.mode == OnlineLyricsSettings.ASK && !shown.isEmpty &&
            canImprove(track, shown)

    private suspend fun canImprove(track: Track, shown: LyricsDoc) = shown.detail < MOST_DETAIL &&
        withContext(Dispatchers.IO) { onlineLyrics.worthSearching(track) }

    /** Searches online; null when nothing there beats [shown]. */
    @Throws(IOException::class)
    suspend fun search(track: Track, shown: LyricsDoc): LyricsDoc? = withContext(Dispatchers.IO) {
        val found = onlineLyrics.search(track)
        Timber.i("Online lyrics: detail %d, shown %d", found?.detail ?: 0, shown.detail)
        found?.takeIf { it.detail > shown.detail }
    }

    private fun ownLyrics(track: Track): LyricsDoc {
        val online = !isSdTrackId(track.id) && !activeServerProvider.isOffline()
        val sources = sequence {
            if (online) yield("server" to fromServer(track))
            yield("lrc file" to fromLrcFile(track))
            yield("tags" to fromEmbedded(track))
        }
        val (source, doc) = sources.firstOrNull { it.second != null } ?: ("none" to null)
        Timber.i(
            "Lyrics from %s: synced=%b, %d lines, %d with word times",
            source,
            doc?.synced,
            doc?.lines?.size ?: 0,
            doc?.lines?.count { it.words.isNotEmpty() } ?: 0
        )
        return doc ?: LyricsDoc.EMPTY
    }

    private fun fromServer(track: Track): LyricsDoc? {
        val service = musicServiceFactory.getMusicService()
        try {
            service.getStructuredLyrics(track.id)?.let { return it }
        } catch (e: Exception) {
            Timber.i(e, "No OpenSubsonic lyrics for %s", track.id)
        }
        val artist = track.artist
        val title = track.title
        if (artist.isNullOrBlank() || title.isNullOrBlank()) return null
        return try {
            service.getLyrics(artist, title)?.text?.let { LrcParser.parse(it) }
                ?.takeUnless { it.isEmpty }
        } catch (e: Exception) {
            Timber.i(e, "No legacy lyrics for %s", track.id)
            null
        }
    }

    private fun fromLrcFile(track: Track): LyricsDoc? {
        val path = track.path?.takeIf { it.isNotBlank() } ?: return null
        val lrc = siblingLrcPath(path)
        return try {
            val file = File(lrc)
            val text = if (file.canRead()) {
                file.readText()
            } else {
                readThroughMediaStore(lrc)
            }
            text?.let { LrcParser.parse(it) }?.takeUnless { it.isEmpty }
        } catch (e: Exception) {
            Timber.i(e, "Could not read %s", lrc)
            null
        }
    }

    // On scoped storage a plain File may be refused; MediaStore can still know the file.
    @Suppress("DEPRECATION") // _data is the only way to match a path on API < 29 rows
    private fun readThroughMediaStore(path: String): String? {
        val uri = MediaStore.Files.getContentUri(MediaStore.VOLUME_EXTERNAL)
        context.contentResolver.query(
            uri,
            arrayOf(MediaStore.Files.FileColumns._ID),
            "${MediaStore.Files.FileColumns.DATA} = ?",
            arrayOf(path),
            null
        )?.use { cursor ->
            if (!cursor.moveToFirst()) return null
            val fileUri = ContentUris.withAppendedId(uri, cursor.getLong(0))
            return context.contentResolver.openInputStream(fileUri)?.use {
                it.readBytes().toString(Charsets.UTF_8)
            }
        }
        return null
    }

    @OptIn(UnstableApi::class)
    private fun fromEmbedded(track: Track): LyricsDoc? {
        val uri = localAudioUri(track) ?: return null
        return try {
            MetadataRetriever.Builder(context, MediaItem.fromUri(uri)).build().use { retriever ->
                val groups = retriever.retrieveTrackGroups().get(
                    EMBEDDED_TIMEOUT_S,
                    TimeUnit.SECONDS
                )
                val found = (0 until groups.length).flatMap { g ->
                    val group = groups.get(g)
                    (0 until group.length).mapNotNull { group.getFormat(it).metadata }
                }.mapNotNull { fromMetadata(it) }
                // Synced lyrics win over plain text.
                found.firstOrNull { it.synced } ?: found.firstOrNull()
            }
        } catch (e: Exception) {
            Timber.i(e, "Could not read embedded lyrics of %s", track.id)
            null
        }
    }

    /** Reads the lyrics frames of one tag block; synced lyrics win over plain text. */
    @OptIn(UnstableApi::class)
    internal fun fromMetadata(metadata: Metadata): LyricsDoc? {
        val entries = (0 until metadata.length()).map { metadata[it] }
        val synced = entries.firstNotNullOfOrNull { entry ->
            (entry as? BinaryFrame)?.takeIf { it.id == "SYLT" }
                ?.let { EmbeddedLyrics.fromSylt(it.data) }
        }
        return synced ?: entries.firstNotNullOfOrNull(::plainLyrics)
    }

    @OptIn(UnstableApi::class)
    private fun plainLyrics(entry: Metadata.Entry): LyricsDoc? = when {
        entry is BinaryFrame && entry.id == "USLT" -> EmbeddedLyrics.fromUslt(entry.data)

        entry is VorbisComment && entry.key.uppercase() in VORBIS_KEYS ->
            LrcParser.parse(entry.value).takeUnless { it.isEmpty }

        else -> null
    }

    private companion object {
        val VORBIS_KEYS = setOf("LYRICS", "UNSYNCEDLYRICS", "SYNCEDLYRICS")
    }
}
