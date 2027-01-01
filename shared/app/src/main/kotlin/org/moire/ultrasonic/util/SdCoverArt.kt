/*
 * SdCoverArt.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import android.content.ContentUris
import android.media.MediaMetadataRetriever
import android.provider.MediaStore
import java.io.File
import org.moire.ultrasonic.app.UApp
import timber.log.Timber

/**
 * Cover art for music files that aren't on the server: the picture embedded in the tags,
 * else a folder image next to the file. No picture means null, so callers show the
 * placeholder.
 */
object SdCoverArt {
    private val FOLDER_IMAGE_NAMES = listOf(
        "folder.jpg",
        "folder.jpeg",
        "folder.png",
        "cover.jpg",
        "cover.jpeg",
        "cover.png"
    )

    fun bytes(path: String): ByteArray? = embedded(path) ?: folderBytes(File(path).parentFile)

    private fun folderBytes(dir: File?): ByteArray? {
        val image = folderImage(dir)
        if (image == null) {
            // Android 11+ hides image files from File.listFiles(); ask MediaStore instead.
            return mediaStoreFolderBytes(dir)
        }
        return runCatching { image.readBytes() }
            .onFailure { Timber.w(it, "Could not read %s", image) }
            .getOrNull()
    }

    /** Needs the images permission (READ_MEDIA_IMAGES; READ_EXTERNAL_STORAGE below API 33). */
    private fun mediaStoreFolderBytes(dir: File?): ByteArray? {
        if (dir == null) return null
        return runCatching {
            val resolver = UApp.applicationContext().contentResolver
            val collection = MediaStore.Images.Media.getContentUri(MediaStore.VOLUME_EXTERNAL)
            val marks = FOLDER_IMAGE_NAMES.joinToString(",") { "?" }
            val found = mutableMapOf<String, Long>()
            resolver.query(
                collection,
                arrayOf(MediaStore.Images.Media._ID, MediaStore.Images.Media.DATA),
                "LOWER(${MediaStore.Images.Media.DISPLAY_NAME}) IN ($marks)",
                FOLDER_IMAGE_NAMES.toTypedArray(),
                null
            )?.use { cursor ->
                while (cursor.moveToNext()) {
                    val file = File(cursor.getString(1) ?: continue)
                    if (file.parentFile == dir) found[file.name.lowercase()] = cursor.getLong(0)
                }
            }
            val id = FOLDER_IMAGE_NAMES.firstNotNullOfOrNull { found[it] }
                ?: return@runCatching null
            resolver.openInputStream(ContentUris.withAppendedId(collection, id))
                ?.use { it.readBytes() }
        }.onFailure { Timber.d(it, "No MediaStore folder image in %s", dir) }.getOrNull()
    }

    /** The first of folder.jpg/cover.jpg (and the png/jpeg spellings) in [dir], any case. */
    internal fun folderImage(dir: File?): File? {
        val files = dir?.listFiles() ?: return null
        return FOLDER_IMAGE_NAMES.firstNotNullOfOrNull { name ->
            files.firstOrNull { it.isFile && it.name.equals(name, ignoreCase = true) }
        }
    }

    @Suppress("TooGenericExceptionCaught") // MediaMetadataRetriever throws on any bad file.
    private fun embedded(path: String): ByteArray? {
        val retriever = MediaMetadataRetriever()
        return try {
            retriever.setDataSource(path)
            retriever.embeddedPicture
        } catch (e: Exception) {
            Timber.d(e, "No embedded cover art in %s", path)
            null
        } finally {
            runCatching { retriever.release() }
        }
    }
}
