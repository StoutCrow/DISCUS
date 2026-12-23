/*
 * DocumentHistoryFolder.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import android.content.Context
import android.net.Uri
import androidx.documentfile.provider.DocumentFile
import java.io.FileNotFoundException
import java.io.IOException
import org.moire.ultrasonic.service.HistoryFolder

/**
 * The folder DiscusEdits/history inside a folder the user picked with Android's own picker, which
 * needs no permission for all files. If DiscusEdits itself was picked, that is the one. Discus
 * Desktop goes by the same rule. Such a folder can't replace a file in one step, only write into it.
 */
class DocumentHistoryFolder(private val context: Context, tree: Uri) : HistoryFolder {
    private val root = DocumentFile.fromTreeUri(context, tree)

    override val name: String by lazy { root?.name.orEmpty() }

    private fun folder(): DocumentFile {
        val picked = root?.takeIf { it.canWrite() } ?: throw FileNotFoundException("No folder")
        return when (picked.name) {
            FOLDER -> picked
            PARENT -> picked.inside(FOLDER)
            else -> picked.inside(PARENT).inside(FOLDER)
        }
    }

    private fun DocumentFile.inside(name: String) = findFile(name)?.takeIf { it.isDirectory }
        ?: createDirectory(name) ?: throw IOException("No folder $name")

    override fun files(): List<HistoryFolder.Entry> = folder().listFiles().mapNotNull { file ->
        file.name?.let { HistoryFolder.Entry(it, file.length(), file.lastModified()) }
    }

    override fun read(file: String): String {
        val found = folder().findFile(file) ?: throw FileNotFoundException(file)
        val stream = context.contentResolver.openInputStream(found.uri)
            ?: throw FileNotFoundException(file)
        return stream.use { it.readBytes() }.decodeToString()
    }

    override fun write(file: String, text: String, append: Boolean) {
        val folder = folder()
        // A type Android knows would get its own ending after the name.
        val target = folder.findFile(file) ?: folder.createFile("application/octet-stream", file)
        val stream = target?.let {
            context.contentResolver.openOutputStream(it.uri, if (append) "wa" else "wt")
        } ?: throw IOException("Can't write $file")
        stream.use { it.write(text.encodeToByteArray()) }
    }

    private companion object {
        const val PARENT = "DiscusEdits"
        const val FOLDER = "history"
    }
}
