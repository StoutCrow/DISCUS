/*
 * AutoDjSheet.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.content.Context
import android.util.TypedValue
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.LinearLayout
import android.widget.TextView
import androidx.core.widget.NestedScrollView
import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import com.google.android.material.R as MaterialR
import com.google.android.material.bottomsheet.BottomSheetDialog
import com.google.android.material.button.MaterialButton
import com.google.android.material.button.MaterialButtonToggleGroup
import com.google.android.material.color.MaterialColors
import com.google.android.material.materialswitch.MaterialSwitch
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.core.context.GlobalContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.AllSongs
import org.moire.ultrasonic.service.AutoDj
import org.moire.ultrasonic.service.AutoDjConfig
import org.moire.ultrasonic.service.AutoDjRequest
import org.moire.ultrasonic.service.PlaybackQueueActions
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.util.UiUtil.toast
import org.moire.ultrasonic.util.toTrack

/** Bottom sheet to configure and start an on-device Auto DJ queue. */
class AutoDjSheet(private val fragment: Fragment) {
    private val context: Context = fragment.requireContext()
    private val pad = (PADDING_DP * context.resources.displayMetrics.density).toInt()
    private val smallGap = (SMALL_GAP_DP * context.resources.displayMetrics.density).toInt()

    private enum class EnergyPreset(val label: String, val target: Double?) {
        ANY("Any", null),
        CHILL("Chill", ENERGY_CHILL),
        BALANCED("Balanced", ENERGY_BALANCED),
        HIGH("High", ENERGY_HIGH)
    }

    fun show() {
        val koin = GlobalContext.get()
        val allSongs: AllSongs = koin.get()
        val playback: PlaybackRepository = koin.get()
        val queue: PlaybackQueueActions = koin.get()

        val dialog = BottomSheetDialog(context)
        val body = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(pad, pad / 2, pad, pad)
        }
        dialog.setContentView(NestedScrollView(context).apply { addView(body) })

        val snapshot = playback.snapshot.value
        val currentTrack = snapshot.currentMediaItem?.toTrack()
        val recentIds = snapshot.queueInPlayOrder.mapTo(HashSet()) { it.mediaItem.mediaId }

        addHeading(body, "Auto DJ")
        val seedLabel = currentTrack?.title?.let { title ->
            val artist = currentTrack.artist?.takeIf { it.isNotBlank() }
            if (artist != null) "Seed: $title — $artist" else "Seed: $title"
        } ?: "Seed: Library favourites"
        addBodyText(body, seedLabel, quiet = true)

        addBodyText(body, "Energy", quiet = false)
        var selectedEnergy = EnergyPreset.ANY
        val energyGroup = MaterialButtonToggleGroup(context).apply {
            isSingleSelection = true
            isSelectionRequired = true
        }
        val energyButtons = EnergyPreset.entries.associateWith { preset ->
            MaterialButton(
                context,
                null,
                MaterialR.attr.materialButtonOutlinedStyle
            ).apply {
                text = preset.label
                id = View.generateViewId()
                energyGroup.addView(this)
            }
        }
        energyButtons[selectedEnergy]?.let { energyGroup.check(it.id) }
        energyGroup.addOnButtonCheckedListener { _, checkedId, isChecked ->
            if (!isChecked) return@addOnButtonCheckedListener
            selectedEnergy = energyButtons.entries
                .firstOrNull { it.value.id == checkedId }?.key ?: EnergyPreset.ANY
        }
        body.addView(
            energyGroup,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )

        addBodyText(body, "Queue length", quiet = false)
        var selectedSize = AutoDjConfig.DEFAULT_SIZE
        val sizeGroup = MaterialButtonToggleGroup(context).apply {
            isSingleSelection = true
            isSelectionRequired = true
        }
        val sizeButtons = QUEUE_SIZES.associateWith { size ->
            MaterialButton(
                context,
                null,
                MaterialR.attr.materialButtonOutlinedStyle
            ).apply {
                text = "$size"
                id = View.generateViewId()
                sizeGroup.addView(this)
            }
        }
        sizeButtons[selectedSize]?.let { sizeGroup.check(it.id) }
        sizeGroup.addOnButtonCheckedListener { _, checkedId, isChecked ->
            if (!isChecked) return@addOnButtonCheckedListener
            selectedSize = sizeButtons.entries
                .firstOrNull { it.value.id == checkedId }?.key ?: AutoDjConfig.DEFAULT_SIZE
        }
        body.addView(
            sizeGroup,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )

        val avoidRepeatsSwitch = MaterialSwitch(context).apply {
            text = "Avoid recent repeats"
            isChecked = true
        }
        body.addView(
            avoidRepeatsSwitch,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )

        val startButton = MaterialButton(context).apply {
            text = "Start Auto DJ"
            setOnClickListener {
                isEnabled = false
                val avoidRepeats = avoidRepeatsSwitch.isChecked
                fragment.viewLifecycleOwner.lifecycleScope.launch {
                    val result = withContext(Dispatchers.IO) {
                        val pool = allSongs.load()
                        val seeds = if (currentTrack != null) {
                            listOf(currentTrack)
                        } else {
                            pool.filter { it.starred }.take(DEFAULT_SEED_COUNT)
                                .ifEmpty { pool.take(1) }
                        }
                        val config = AutoDjConfig(
                            size = selectedSize,
                            targetEnergy = selectedEnergy.target,
                            recentWindowMs = if (avoidRepeats) {
                                AutoDjConfig().recentWindowMs
                            } else {
                                0L
                            }
                        )
                        AutoDj.generate(
                            AutoDjRequest(
                                seeds = seeds,
                                pool = pool,
                                recentIds = if (avoidRepeats) recentIds else emptySet(),
                                nowMs = System.currentTimeMillis(),
                                config = config
                            )
                        )
                    }
                    if (result.tracks.isEmpty()) {
                        toast(fragment.getString(R.string.radio_failed), context)
                        isEnabled = true
                        return@launch
                    }
                    val mode = if (currentTrack != null) {
                        QueueInsertionMode.AFTER_CURRENT
                    } else {
                        QueueInsertionMode.CLEAR
                    }
                    queue.add(result.tracks, mode, autoPlay = currentTrack == null)
                    dialog.dismiss()
                }
            }
        }
        body.addView(
            startButton,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = pad / 2 }
        )

        dialog.show()
    }

    private fun addHeading(body: LinearLayout, text: String) {
        val out = TypedValue()
        context.theme.resolveAttribute(MaterialR.attr.textAppearanceTitleLarge, out, true)
        val view = TextView(context).apply {
            this.text = text
            setTextAppearance(out.resourceId)
        }
        body.addView(
            view,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = pad / 2 }
        )
    }

    private fun addBodyText(body: LinearLayout, text: String, quiet: Boolean): TextView {
        val view = TextView(context).apply {
            this.text = text
            if (quiet) {
                setTextColor(
                    MaterialColors.getColor(this, MaterialR.attr.colorOnSurfaceVariant)
                )
            }
        }
        body.addView(
            view,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )
        return view
    }

    private companion object {
        const val PADDING_DP = 20
        const val SMALL_GAP_DP = 8
        const val DEFAULT_SEED_COUNT = 3
        const val ENERGY_CHILL = 0.25
        const val ENERGY_BALANCED = 0.55
        const val ENERGY_HIGH = 0.85
        val QUEUE_SIZES = listOf(15, 30, 50)
    }
}
