/*
 * DocumentUpdateFolder.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.DocumentsContract
import androidx.core.net.toUri
import androidx.documentfile.provider.DocumentFile
import java.io.InputStream
import org.moire.ultrasonic.service.HistorySharing
import org.moire.ultrasonic.service.UpdateFolder
import timber.log.Timber

/**
 * The folder DiscusEdits/app, beside the shared history: the user picked that one with Android's
 * own picker already. Never made here, as only the PC puts something into it.
 */
class DocumentUpdateFolder(private val context: Context, private val tree: Uri) : UpdateFolder {
    private fun folder(): DocumentFile? {
        val picked = DocumentFile.fromTreeUri(context, tree)
        val shared = if (picked?.name == SHARED) picked else picked?.findFile(SHARED)
        return shared?.findFile(FOLDER)?.takeIf { it.isDirectory }
    }

    override fun read(file: String): String? = open(file)?.use { it.readBytes() }?.decodeToString()

    override fun size(file: String): Long? = folder()?.findFile(file)?.length()

    override fun open(file: String): InputStream? =
        folder()?.findFile(file)?.let { context.contentResolver.openInputStream(it.uri) }

    /** Shows the folder in Android's Files app, which may install what is in it. */
    fun show(): Boolean {
        val place = folder()?.uri ?: return false
        val plain = DocumentsContract.buildDocumentUri(
            place.authority,
            DocumentsContract.getDocumentId(place)
        )
        return try {
            context.startActivity(
                Intent(Intent.ACTION_VIEW)
                    .setDataAndType(plain, DocumentsContract.Document.MIME_TYPE_DIR)
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            )
            true
        } catch (none: ActivityNotFoundException) {
            Timber.i(none, "No app for folders")
            false
        } catch (refused: SecurityException) {
            Timber.i(refused, "The Files app does not take the folder")
            false
        }
    }

    companion object {
        private const val SHARED = "DiscusEdits"
        private const val FOLDER = "app"

        /** Null when no folder was picked for the shared history. */
        fun picked(context: Context): DocumentUpdateFolder? =
            HistorySharing.folder.takeIf { it.isNotEmpty() }
                ?.let { DocumentUpdateFolder(context, it.toUri()) }
    }
}
