/*
 * ArtworkCache.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import java.io.File
import java.util.concurrent.atomic.AtomicInteger
import timber.log.Timber

/**
 * Keeps the cover art folder (server and local covers alike) under [MAX_BYTES]: when it grows
 * past the cap, the least recently used files go first. A file counts as used when it was
 * written or read, because readers call [touch].
 */
object ArtworkCache {
    /** Upper bound of the artwork folder, 150 MB. */
    const val MAX_BYTES = 150L * 1024 * 1024

    // Temporary files of a write in progress are left alone for this long.
    private const val TEMP_GRACE_MS = 60_000L
    private const val TRIM_EVERY_WRITES = 50
    private val writesSinceTrim = AtomicInteger()

    /** Marks [file] as just used, so it is evicted last. */
    fun touch(file: File) {
        if (file.exists()) file.setLastModified(System.currentTimeMillis())
    }

    /** Call after adding a file: trims the folder every [TRIM_EVERY_WRITES] writes. */
    fun noteWrite(dir: File?) {
        if (dir != null && writesSinceTrim.incrementAndGet() % TRIM_EVERY_WRITES == 0) {
            trim(dir)
        }
    }

    /**
     * Deletes least recently used files until the folder is within [maxBytes]; returns the
     * number of bytes freed.
     */
    fun trim(dir: File, maxBytes: Long = MAX_BYTES, now: Long = System.currentTimeMillis()): Long {
        val files = dir.listFiles { f -> f.isFile }?.toList() ?: return 0
        var total = files.sumOf { it.length() }
        if (total <= maxBytes) return 0
        var freed = 0L
        val candidates = files.sortedBy { it.lastModified() }
            .filterNot { it.name.endsWith(".tmp") && now - it.lastModified() < TEMP_GRACE_MS }
        for (file in candidates) {
            if (total <= maxBytes) break
            val size = file.length()
            if (file.delete()) {
                total -= size
                freed += size
            }
        }
        Timber.d("Artwork cache trimmed by %d bytes", freed)
        return freed
    }
}
