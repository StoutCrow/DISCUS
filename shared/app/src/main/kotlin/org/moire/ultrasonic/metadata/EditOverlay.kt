/*
 * EditOverlay.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import java.io.File
import java.time.Instant

/**
 * The phone's private list of accepted song edits: one JSON file in the app's own storage,
 * in the edit pack format. It never touches music files or the server.
 */
class EditOverlay(
    private val file: File,
    private val now: () -> String = { Instant.now().toString() }
) {
    @Synchronized
    fun all(): List<SongEdit> {
        if (!file.exists()) return emptyList()
        return runCatching { EditPackJson.read(file.readText()) }.getOrDefault(emptyList())
    }

    /** Stores [edit]; an older edit for the same song is replaced. */
    @Synchronized
    fun put(edit: SongEdit) {
        require(edit.key.isNotEmpty()) { "edit has neither a MusicBrainz id nor a path" }
        require(!edit.set.isEmpty) { "nothing was accepted" }
        val rest = all().filter { it.key != edit.key }
        file.parentFile?.mkdirs()
        file.writeText(EditPackJson.write(rest + edit, now()))
    }

    /** Writes every stored edit as a new pack file in [dir] and returns it. */
    @Synchronized
    fun exportPack(dir: File): File {
        dir.mkdirs()
        val stamp = now().replace(":", "").replace(".", "")
        val pack = File(dir, "$stamp.edits.json")
        pack.writeText(EditPackJson.write(all(), now()))
        return pack
    }
}
