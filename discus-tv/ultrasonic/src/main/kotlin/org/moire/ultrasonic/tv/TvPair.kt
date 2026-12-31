/*
 * TvPair.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.view.View
import android.widget.TextView
import androidx.core.view.doOnNextLayout
import androidx.core.view.isVisible
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import org.moire.ultrasonic.BuildConfig
import org.moire.ultrasonic.R
import org.moire.ultrasonic.link.DeviceLink.PairResult
import org.moire.ultrasonic.link.FoundDevice
import org.moire.ultrasonic.link.HomeNetwork

/** Pairing with a PC without a camera: both screens show a number, and the person compares. */
class TvPair(host: TvActivity) : TvScreen(host) {
    override val view = inflate(R.layout.tv_grid)
    override val place = TvPlace.SETTINGS

    private val found = LinkedHashMap<String, FoundDevice>()
    private val note: TextView = view.findViewById(R.id.tv_note)
    private val items: RecyclerView = view.findViewById(R.id.tv_items)
    private val same: TextView = view.findViewById(R.id.tv_play_all)
    private var pairing: Job? = null

    private val list =
        TvList<FoundDevice>(R.layout.tv_setting, { it.id.hashCode().toLong() }) { row, pc, _ ->
            row.findViewById<TextView>(R.id.tv_setting_name).text = pc.name
            val paired = host.paired.all.value.any { it.id == pc.id }
            row.findViewById<TextView>(R.id.tv_setting_value).text =
                if (paired) text(R.string.tv_paired) else ""
            row.setOnClickListener { if (paired) forget(pc) else pair(pc) }
        }

    override fun start() {
        view.findViewById<TextView>(R.id.tv_title).setText(R.string.tv_pair)
        view.findViewById<View>(R.id.tv_shuffle).isVisible = false
        view.findViewById<View>(R.id.tv_download).isVisible = false
        same.setText(R.string.tv_pair_same)
        items.layoutManager = LinearLayoutManager(host)
        items.adapter = list
        say(text(R.string.tv_pair_looking))
        if (!HomeNetwork.allowed) return
        debugPc()?.let(::add)
        scope.launch { host.deviceLink.nearby().collect(::add) }
    }

    /** In test builds only: an emulator can't hear the PC announce itself. */
    private fun debugPc(): FoundDevice? {
        if (!BuildConfig.DEBUG) return null
        val at = host.intent.getStringExtra("tv_pair_pc")?.split(":") ?: return null
        return FoundDevice("debug", at[0], at[1].toInt(), "Test PC")
    }

    private fun add(pc: FoundDevice) {
        val new = found.put(pc.id, pc) == null
        list.show(found.values.toList())
        if (pairing == null) say(text(R.string.tv_pair_choose))
        if (new && found.size == 1) focusFirst()
    }

    /** The rows are there a layout later than the list: then the remote goes to the first. */
    private fun focusFirst() {
        items.doOnNextLayout { items.getChildAt(0)?.requestFocus() }
    }

    private fun forget(pc: FoundDevice) {
        MaterialAlertDialogBuilder(host)
            .setTitle(pc.name)
            .setPositiveButton(R.string.tv_unpair) { _, _ ->
                host.paired.remove(pc.id)
                list.show(found.values.toList())
            }
            .setNegativeButton(R.string.common_cancel, null)
            .show()
    }

    private fun pair(pc: FoundDevice) {
        if (pairing != null) return
        say(text(R.string.tv_pair_asking))
        val agreed = CompletableDeferred<Unit>()
        pairing = scope.launch {
            val result = host.deviceLink.pairByNumber(
                pc,
                show = { number -> view.post { showNumber(number, agreed) } },
                agreed = {
                    agreed.await()
                    true
                }
            )
            pairing = null
            actions(false)
            title(text(R.string.tv_pair))
            list.show(found.values.toList())
            say(
                text(
                    when (result) {
                        PairResult.PAIRED -> R.string.tv_pair_done
                        PairResult.DECLINED -> R.string.tv_pair_declined
                        PairResult.EXPIRED -> R.string.tv_pair_closed
                        else -> R.string.tv_pair_failed
                    }
                )
            )
            focusFirst()
        }
    }

    private fun showNumber(number: String, agreed: CompletableDeferred<Unit>) {
        val shown = "${number.take(HALF)} ${number.drop(HALF)}"
        // The number is read from the sofa, so it takes the title's place.
        title(shown)
        say(text(R.string.tv_pair_number))
        actions(true)
        same.setOnClickListener {
            say(text(R.string.tv_pair_waiting))
            actions(false)
            // Last: the PC may have said yes already, and then this finishes the pairing.
            agreed.complete(Unit)
        }
        same.requestFocus()
    }

    private fun title(words: String) {
        view.findViewById<TextView>(R.id.tv_title).text = words
    }

    private fun actions(shown: Boolean) {
        view.findViewById<View>(R.id.tv_actions).isVisible = shown
    }

    private fun say(words: String) {
        note.text = words
        note.isVisible = true
    }

    private companion object {
        const val HALF = 3
    }
}
