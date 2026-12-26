/*
 * BackupRows.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import androidx.activity.result.contract.ActivityResultContracts
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.preference.Preference
import androidx.preference.PreferenceFragmentCompat
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.backup.BackupFile
import org.moire.ultrasonic.backup.Backups
import org.moire.ultrasonic.backup.RestoreKind
import org.moire.ultrasonic.backup.RestorePlan
import org.moire.ultrasonic.service.UltrasonicBus

/** The settings page that makes a backup and puts one back. Create it with the page. */
class BackupRows(private val page: PreferenceFragmentCompat, private val backups: () -> Backups) {
    private val newFile = page.registerForActivityResult(
        ActivityResultContracts.CreateDocument("application/octet-stream")
    ) { file -> if (file != null) backups().save(file) }

    private val oldFile = page.registerForActivityResult(
        ActivityResultContracts.OpenDocument()
    ) { file -> if (file != null) backups().open(file) }

    private val save get() = page.findPreference<Preference>("backup_save")
    private val restore get() = page.findPreference<Preference>("backup_restore")
    private val undo get() = page.findPreference<Preference>("backup_undo")

    fun setUp() {
        val saveRow = save ?: return
        saveRow.setOnPreferenceClickListener {
            if (backups().hasFolder) {
                backups().save()
            } else {
                newFile.launch(BackupFile.nameAt(System.currentTimeMillis()))
            }
            true
        }
        restore?.setOnPreferenceClickListener {
            backups().choose()
            true
        }
        undo?.setOnPreferenceClickListener {
            askToUndo()
            true
        }
        val owner = page.viewLifecycleOwner
        owner.lifecycleScope.launch {
            owner.repeatOnLifecycle(Lifecycle.State.STARTED) {
                backups().state.collect(::show)
            }
        }
    }

    private fun show(state: Backups.State) {
        val working = state as? Backups.State.Working
        listOf(save, restore, undo).forEach { it?.isEnabled = working == null }
        undo?.isVisible = backups().canUndo
        save?.summary = working?.text ?: page.getString(
            if (backups().hasFolder) R.string.backup_save_shared else R.string.backup_save_file
        )
        when (state) {
            is Backups.State.Told -> tell(state.text) {
                if (state.newLook) UltrasonicBus.publishThemeChanged()
            }

            is Backups.State.Choice -> choose(state.files)

            is Backups.State.Ready -> preview(state.plan)

            else -> return
        }
        backups().seen()
    }

    private fun tell(text: String, onRead: () -> Unit = {}) {
        MaterialAlertDialogBuilder(page.requireContext())
            .setMessage(text)
            .setPositiveButton(R.string.common_ok, null)
            .setOnDismissListener { onRead() }
            .show()
    }

    private fun choose(files: List<String>) {
        if (files.isEmpty()) {
            oldFile.launch(ANY)
            return
        }
        val names = files.map { it.removeSuffix(BackupFile.ENDING) } +
            page.getString(R.string.backup_other_file)
        MaterialAlertDialogBuilder(page.requireContext())
            .setTitle(R.string.backup_restore)
            .setItems(names.toTypedArray()) { _, which ->
                files.getOrNull(which)?.let { backups().open(it) } ?: oldFile.launch(ANY)
            }
            .setNegativeButton(R.string.common_cancel, null)
            .show()
    }

    /** Shows what would change before anything does. */
    private fun preview(plan: RestorePlan) {
        val kinds = RestoreKind.entries.filter { kind -> plan.changes.any { it.kind == kind } }
        if (kinds.isEmpty()) {
            tell(
                (listOf(page.getString(R.string.backup_nothing)) + notes(plan)).joinToString("\n\n")
            )
            return
        }
        val hasOther = plan.changes.any { it.differs }
        val rows = kinds.map { "${page.getString(it.title)}\n${counts(plan, it)}" } +
            listOfNotNull(page.getString(R.string.backup_replace).takeIf { hasOther })
        // Everything but the last: what is here stays unless the user says otherwise.
        val ticked = BooleanArray(rows.size) { it < kinds.size }
        MaterialAlertDialogBuilder(page.requireContext())
            .setTitle(R.string.backup_preview)
            .setMultiChoiceItems(rows.toTypedArray(), ticked) { _, which, on -> ticked[which] = on }
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.backup_restore_now) { _, _ ->
                val wanted = kinds.filterIndexed { index, _ -> ticked[index] }
                val replace = hasOther && ticked.last()
                backups().restore(
                    plan.changes.filter { it.kind in wanted && (replace || !it.differs) }
                )
            }
            .show()
        val notes = notes(plan)
        if (notes.isNotEmpty()) tell(notes.joinToString("\n\n"))
    }

    private fun notes(plan: RestorePlan) = listOfNotNull(
        page.getString(R.string.backup_server_away).takeIf { plan.noServer },
        page.getString(R.string.backup_from_desktop).takeIf { plan.isFromDesktop }
    )

    private fun counts(plan: RestorePlan, kind: RestoreKind): String {
        val (other, new) = plan.changes.filter { it.kind == kind }.partition { it.differs }
        val missing = plan.missing[kind] ?: 0
        val first = if (kind == RestoreKind.SETTINGS) {
            R.plurals.backup_count_settings
        } else {
            R.plurals.backup_count_new
        }
        return listOf(
            first to new.size,
            R.plurals.backup_count_other to other.size,
            R.plurals.backup_count_missing to missing
        ).filter { it.second > 0 }.joinToString(" · ") { (text, count) ->
            page.resources.getQuantityString(text, count, count)
        }
    }

    private fun askToUndo() {
        MaterialAlertDialogBuilder(page.requireContext())
            .setMessage(R.string.backup_undo_question)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.backup_undo) { _, _ -> backups().undo() }
            .show()
    }

    private companion object {
        val ANY = arrayOf("*/*")
    }
}
