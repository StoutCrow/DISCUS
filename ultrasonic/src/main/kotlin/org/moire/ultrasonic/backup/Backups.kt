/*
 * Backups.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.backup

import android.content.Context
import android.net.Uri
import java.io.ByteArrayOutputStream
import java.io.FileNotFoundException
import java.io.IOException
import java.io.InputStream
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.HistoryFolder
import org.moire.ultrasonic.util.CoroutinePatterns
import org.moire.ultrasonic.util.DocumentHistoryFolder
import timber.log.Timber

/** Makes backups and puts them back, one thing at a time, also when its page is left. */
@OptIn(ExperimentalCoroutinesApi::class)
class Backups(
    private val context: Context,
    private val folder: () -> DocumentHistoryFolder?,
    private val maker: BackupMaker,
    private val planner: RestorePlanner,
    private val restore: Restore,
    /** After a restore, for what shows it. */
    private val onChanged: () -> Unit
) : CoroutineScope by CoroutinePatterns.loggingScope(Dispatchers.IO.limitedParallelism(1)) {
    sealed interface State {
        data object Idle : State

        data class Working(val text: String) : State

        /**
         * Something to tell. With a [newLook] the page is built anew, which has to wait until
         * this was read: a dialog that opens meanwhile would take the page's place for good.
         */
        data class Told(val text: String, val newLook: Boolean = false) : State

        /** Those in the shared folder, the newest first. */
        class Choice(val files: List<String>) : State

        class Ready(val plan: RestorePlan) : State
    }

    private val mutableState = MutableStateFlow<State>(State.Idle)
    val state: StateFlow<State> = mutableState

    val canUndo get() = restore.canUndo
    val hasFolder get() = folder() != null

    /** The page showed what there was to see. */
    fun seen() {
        if (mutableState.value !is State.Working) mutableState.value = State.Idle
    }

    private fun work(text: Int, block: () -> State) {
        if (mutableState.value is State.Working) return
        mutableState.value = State.Working(context.getString(text))
        launch { mutableState.value = attempt(block) }
    }

    @Suppress("TooGenericExceptionCaught") // whatever it is, the page must not wait forever
    private fun attempt(block: () -> State): State = try {
        block()
    } catch (e: NotABackup) {
        told(if (e.isNewer) R.string.backup_newer else R.string.backup_not_one)
    } catch (e: IOException) {
        failed(R.string.backup_file_failed, e)
    } catch (e: SecurityException) {
        failed(R.string.backup_file_failed, e)
    } catch (e: Exception) {
        failed(R.string.backup_failed, e)
    }

    private fun failed(text: Int, e: Exception): State {
        // Class name only: messages of network errors can carry the server's host name.
        Timber.w("The backup did not work: %s", e.javaClass.simpleName)
        return told(text)
    }

    private fun told(text: Int, vararg values: Any) = State.Told(context.getString(text, *values))

    /** To the shared folder, or to [target] where there is none. */
    fun save(target: Uri? = null) = work(R.string.backup_saving) {
        val now = System.currentTimeMillis()
        val backup = maker.make(now, context.getString(R.string.backup_no_server))
        val bytes = ByteArrayOutputStream().also(backup::write).toByteArray()
        val name = BackupFile.nameAt(now)
        if (target == null) {
            val shared = folder() ?: throw FileNotFoundException("No folder")
            shared.replace(name, bytes)
        } else {
            val stream = context.contentResolver.openOutputStream(target, "wt")
                ?: throw FileNotFoundException("No file")
            stream.use { it.write(bytes) }
        }
        val saved = context.getString(R.string.backup_saved, name.removeSuffix(BackupFile.ENDING))
        val notSaved = backup.about.strings("notSaved")
        State.Told((listOf(saved) + notSaved).joinToString("\n\n"))
    }

    fun choose() = work(R.string.backup_looking) {
        val files = try {
            folder()?.files().orEmpty()
        } catch (e: IOException) {
            Timber.i(e, "No backups in the shared folder")
            emptyList<HistoryFolder.Entry>()
        }
        State.Choice(
            files.filter { it.name.endsWith(BackupFile.ENDING) && "sync-conflict" !in it.name }
                .sortedByDescending { it.changedAt }.map { it.name }
        )
    }

    fun open(file: String) = compare {
        folder()?.open(file) ?: throw FileNotFoundException("No folder")
    }

    fun open(file: Uri) = compare {
        context.contentResolver.openInputStream(file) ?: throw FileNotFoundException("No file")
    }

    private fun compare(open: () -> InputStream) = work(R.string.backup_comparing) {
        State.Ready(planner.plan(open().use(BackupFile::read)))
    }

    fun restore(changes: List<Change>) = work(R.string.backup_restoring) {
        val failed = restore.apply(changes)
        onChanged()
        val done = changes.size - failed
        val newLook = changes.any { it is Change.ChangeSetting }
        val text = context.resources.getQuantityString(R.plurals.backup_restored, done, done)
        val again = context.getString(R.string.backup_again)
        val not = context.resources.getQuantityString(R.plurals.backup_not_done, failed, failed)
        State.Told(
            listOfNotNull(text, not.takeIf { failed > 0 }, again).joinToString("\n\n"),
            newLook
        )
    }

    fun undo() = work(R.string.backup_undoing) {
        val left = restore.undo()
        onChanged()
        State.Told(
            if (left == 0) {
                context.getString(R.string.backup_undone)
            } else {
                context.resources.getQuantityString(R.plurals.backup_undo_left, left, left)
            },
            newLook = true
        )
    }
}
