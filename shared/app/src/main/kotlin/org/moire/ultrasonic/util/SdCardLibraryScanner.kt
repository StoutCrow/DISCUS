/*
 * SdCardLibraryScanner.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.database.Cursor
import android.database.sqlite.SQLiteException
import android.net.Uri
import android.os.Build
import android.provider.MediaStore
import androidx.core.content.ContextCompat
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.data.SdCardLibraryDao
import org.moire.ultrasonic.data.SdCardTrackEntry
import org.moire.ultrasonic.sync.SyncJob
import org.moire.ultrasonic.sync.SyncStage
import org.moire.ultrasonic.sync.SyncStatus
import org.moire.ultrasonic.sync.TrackIdentity
import org.moire.ultrasonic.sync.TrackKeys
import timber.log.Timber

/**
 * Scans the music already on the device's removable SD card (not files this app downloaded,
 * and not the internal "primary" storage volume) using MediaStore, and stores what it finds
 * in [SdCardLibraryDao]. See docs/local-library-design.md.
 */
class SdCardLibraryScanner(private val dao: SdCardLibraryDao) {

    // Guards against overlapping rescans (e.g. triggered by rotation and by a nav return
    // in quick succession), which would otherwise race on deleteStaleForVolume.
    private val scanMutex = Mutex()

    companion object {
        private const val SCAN_BATCH_SIZE = 200
        private const val MILLIS_PER_SECOND = 1000
        private const val INTERNAL_VOLUME = MediaStore.VOLUME_EXTERNAL_PRIMARY

        /** Remixes sent from Disctop: the only music taken from the internal storage. */
        private const val REMIXES = "%/DiscusEdits/remixes/%"

        fun hasPermission(context: Context): Boolean {
            val permission = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                Manifest.permission.READ_MEDIA_AUDIO
            } else {
                Manifest.permission.READ_EXTERNAL_STORAGE
            }
            return ContextCompat.checkSelfPermission(context, permission) ==
                PackageManager.PERMISSION_GRANTED
        }

        fun permissionToRequest(): String =
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                Manifest.permission.READ_MEDIA_AUDIO
            } else {
                Manifest.permission.READ_EXTERNAL_STORAGE
            }

        /**
         * What to ask for: the audio permission, plus (Android 13+) image access so that
         * folder.jpg / cover.jpg can be shown. The scan only needs the first.
         */
        fun permissionsToRequest(): Array<String> =
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                arrayOf(Manifest.permission.READ_MEDIA_AUDIO, Manifest.permission.READ_MEDIA_IMAGES)
            } else {
                arrayOf(Manifest.permission.READ_EXTERNAL_STORAGE)
            }

        /** Opens this app's page in Android settings, where the permission can be granted. */
        fun openAppSettings(context: Context) {
            context.startActivity(
                Intent(
                    android.provider.Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                    Uri.fromParts("package", context.packageName, null)
                ).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            )
        }
    }

    /**
     * Finds the SD card's own MediaStore volume name(s), i.e. every mounted external audio
     * volume except the device's internal storage. Returns an empty set if there is no SD
     * card, or the OS version doesn't support per-volume MediaStore queries (API < 29): on
     * those, SD-card scanning is simply unavailable rather than accidentally scanning
     * internal storage under the SD card's name.
     */
    private fun sdCardVolumeNames(context: Context): Set<String> {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) return emptySet()
        return MediaStore.getExternalVolumeNames(context) - INTERNAL_VOLUME
    }

    fun hasSdCard(context: Context): Boolean = sdCardVolumeNames(context).isNotEmpty()

    /**
     * Rescans every SD-card volume. Paginates the cursor and upserts in batches so the full
     * result set is never held in memory at once (relevant on low-RAM devices).
     */
    suspend fun rescan(context: Context): Int = withContext(Dispatchers.IO) {
        if (!hasPermission(context)) return@withContext 0
        if (scanMutex.isLocked) return@withContext 0

        scanMutex.withLock {
            var total = 0
            // GENRE and DISC_NUMBER were only added to the audio columns in API 30; querying
            // for them on API 29 makes MediaProvider reject the whole projection.
            val hasGenreAndDisc = Build.VERSION.SDK_INT >= Build.VERSION_CODES.R

            for (volumeName in sdCardVolumeNames(context) + INTERNAL_VOLUME) {
                val scanStartedAt = System.currentTimeMillis()
                try {
                    val found = SyncStatus.during(SyncJob.CARD) {
                        scanVolume(context, volumeName, hasGenreAndDisc)
                    }
                    if (found >= 0) {
                        total += found
                        dao.deleteStaleForVolume(volumeName, scanStartedAt)
                    }
                } catch (e: SecurityException) {
                    logScanFailure(e, volumeName)
                } catch (e: IllegalArgumentException) {
                    logScanFailure(e, volumeName)
                } catch (e: IllegalStateException) {
                    logScanFailure(e, volumeName)
                } catch (e: SQLiteException) {
                    logScanFailure(e, volumeName)
                }
            }

            Timber.i("SdCardLibraryScanner: scanned %d tracks", total)
            total
        }
    }

    // A card can be unmounted mid-scan, or a device/OEM can expose a volume that then rejects
    // the query; either must not crash the app or the caller (this runs on every app launch).
    private fun logScanFailure(e: Exception, volumeName: String) {
        Timber.e(e, "SdCardLibraryScanner: failed to scan volume %s", volumeName)
    }

    private fun projectionFor(hasGenreAndDisc: Boolean): Array<String> {
        val baseProjection = arrayOf(
            MediaStore.Audio.Media._ID,
            MediaStore.Audio.Media.DATA,
            MediaStore.Audio.Media.TITLE,
            MediaStore.Audio.Media.ARTIST,
            MediaStore.Audio.Media.ALBUM,
            MediaStore.Audio.Media.TRACK,
            MediaStore.Audio.Media.DURATION,
            MediaStore.Audio.Media.SIZE,
            MediaStore.Audio.Media.DATE_MODIFIED
        )
        return if (hasGenreAndDisc) {
            baseProjection + arrayOf(
                MediaStore.Audio.Media.GENRE,
                MediaStore.Audio.Media.DISC_NUMBER
            )
        } else {
            baseProjection
        }
    }

    private fun musicOn(context: Context, volumeName: String, hasGenreAndDisc: Boolean): Cursor? {
        val remixesOnly = volumeName == INTERNAL_VOLUME
        val selection = "${MediaStore.Audio.Media.IS_MUSIC} != 0" +
            if (remixesOnly) " AND ${MediaStore.Audio.Media.DATA} LIKE ?" else ""
        return context.contentResolver.query(
            MediaStore.Audio.Media.getContentUri(volumeName),
            projectionFor(hasGenreAndDisc),
            selection,
            if (remixesOnly) arrayOf(REMIXES) else null,
            null
        )
    }

    private fun scanVolume(context: Context, volumeName: String, hasGenreAndDisc: Boolean): Int {
        var total = 0
        val batch = mutableListOf<SdCardTrackEntry>()
        val answer = musicOn(context, volumeName, hasGenreAndDisc)
        // A volume that does not answer (card pulled) keeps its rows: nothing is purged.
        answer?.use { cursor ->
            val idCol = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media._ID)
            val dataCol = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.DATA)
            val titleCol = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.TITLE)
            val artistCol = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.ARTIST)
            val albumCol = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.ALBUM)
            val genreCol = cursor.getColumnIndex(MediaStore.Audio.Media.GENRE)
            val trackCol = cursor.getColumnIndex(MediaStore.Audio.Media.TRACK)
            val discCol = cursor.getColumnIndex(MediaStore.Audio.Media.DISC_NUMBER)
            val durationCol = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.DURATION)
            val sizeCol = cursor.getColumnIndexOrThrow(MediaStore.Audio.Media.SIZE)
            val modifiedCol = cursor.getColumnIndex(MediaStore.Audio.Media.DATE_MODIFIED)

            SyncStatus.show(SyncStage.CARD, 0, cursor.count)
            while (cursor.moveToNext()) {
                // DATA is deprecated and nullable on some OEM builds/pending items; skip
                // rather than crash on a null path we couldn't play anyway.
                val path = cursor.getString(dataCol) ?: continue
                val title = cursor.getString(titleCol)
                val artist = cursor.getString(artistCol)
                val album = cursor.getString(albumCol)
                val seconds = cursor.getInt(durationCol) / MILLIS_PER_SECOND
                batch.add(
                    SdCardTrackEntry(
                        dateModified =
                            modifiedCol.takeIf { it >= 0 }?.let(cursor::getLong) ?: 0L,
                        trackKey = TrackKeys.create(
                            TrackIdentity(artist, album, title, seconds, null, path)
                        )?.value,
                        mediaStoreId = cursor.getLong(idCol),
                        volumeName = volumeName,
                        path = path,
                        title = cursor.getString(titleCol),
                        artist = cursor.getString(artistCol),
                        album = cursor.getString(albumCol),
                        genre = genreCol.takeIf { it >= 0 }?.let(cursor::getString),
                        // MediaStore packs disc/track as "disc*1000+track"; keep only
                        // the track component, the catalog doesn't need the composite.
                        trackNumber = trackCol.takeIf { it >= 0 }
                            ?.let(cursor::getInt)?.rem(1000),
                        discNumber = discCol.takeIf { it >= 0 }?.let(cursor::getInt),
                        duration = cursor.getInt(durationCol) / MILLIS_PER_SECOND,
                        size = cursor.getLong(sizeCol)
                    )
                )
                if (batch.size >= SCAN_BATCH_SIZE) {
                    dao.upsertAll(batch.toList())
                    total += batch.size
                    batch.clear()
                    SyncStatus.show(SyncStage.CARD, cursor.position, cursor.count)
                }
            }
        }
        if (batch.isNotEmpty()) {
            dao.upsertAll(batch)
            total += batch.size
        }
        return if (answer == null) -1 else total
    }
}
