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
import java.io.InputStream
import org.moire.ultrasonic.service.HistoryFolder

/**
 * The folder DiscusEdits/history inside a folder the user picked with Android's own picker, which
 * needs no permission for all files. If DiscusEdits itself was picked, that is the one. Discus
 * Desktop goes by the same rule. Such a folder can't replace a file in one step, only write into it.
 * [wanted] can name another folder in DiscusEdits, which is made only if this app [writes] there.
 */
class DocumentHistoryFolder(
    private val context: Context,
    tree: Uri,
    private val wanted: String = FOLDER,
    private val writes: Boolean = wanted == FOLDER
) : HistoryFolder {
    private val root = DocumentFile.fromTreeUri(context, tree)

    override val name: String by lazy { root?.name.orEmpty() }

    private fun folder(): DocumentFile {
        val picked = root?.takeIf { it.canWrite() } ?: throw FileNotFoundException("No folder")
        return when (picked.name) {
            wanted -> picked
            PARENT -> picked.inside(wanted)
            else -> picked.inside(PARENT).inside(wanted)
        }
    }

    private fun DocumentFile.inside(path: String): DocumentFile =
        path.split('/').fold(this) { folder, name -> folder.within(name) }

    private fun DocumentFile.within(name: String): DocumentFile {
        findFile(name)?.takeIf { it.isDirectory }?.let { return it }
        if (!writes) throw FileNotFoundException("No folder $name yet")
        return createDirectory(name) ?: throw IOException("No folder $name")
    }

    override fun files(): List<HistoryFolder.Entry> = folder().listFiles().mapNotNull { file ->
        file.name?.let { HistoryFolder.Entry(it, file.length(), file.lastModified()) }
    }

    override fun read(file: String): String = bytes(file).decodeToString()

    override fun bytes(file: String): ByteArray = open(file).use { it.readBytes() }

    /** The address of each file, by name. */
    @Throws(IOException::class)
    fun addresses(): Map<String, Uri> =
        folder().listFiles().mapNotNull { file -> file.name?.let { it to file.uri } }.toMap()

    @Throws(IOException::class)
    fun delete(file: String) {
        folder().findFile(file)?.delete()
    }

    /** For a file that may be large. */
    @Throws(IOException::class)
    fun open(file: String): InputStream {
        val found = folder().findFile(file) ?: throw FileNotFoundException(file)
        return context.contentResolver.openInputStream(found.uri)
            ?: throw FileNotFoundException(file)
    }

    override fun write(file: String, text: String, append: Boolean) =
        write(file, text.encodeToByteArray(), append)

    private fun write(file: String, bytes: ByteArray, append: Boolean) {
        val folder = folder()
        // A type Android knows would get its own ending after the name.
        val target = folder.findFile(file) ?: folder.createFile("application/octet-stream", file)
        val stream = target?.let {
            context.contentResolver.openOutputStream(it.uri, if (append) "wa" else "wt")
        } ?: throw IOException("Can't write $file")
        stream.use { it.write(bytes) }
    }

    override fun replace(file: String, text: String) = replace(file, text.encodeToByteArray())

    /** Written beside it under a name that Syncthing passes over, then put in its place. */
    @Throws(IOException::class)
    fun replace(file: String, bytes: ByteArray) {
        val next = "~syncthing~" + file.substringBeforeLast('.') + ".tmp"
        write(next, bytes, append = false)
        val folder = folder()
        val written = folder.findFile(next)
        folder.findFile(file)?.delete()
        if (written?.renameTo(file) == true) return
        write(file, bytes, append = false)
        written?.delete()
    }

    companion object {
        private const val PARENT = "DiscusEdits"
        private const val FOLDER = "history"
        const val MADE = "made"
        const val TAPES = "tapes"
        const val TRUCK = "truck"
        const val BACKUPS = "backups"
    }
}
