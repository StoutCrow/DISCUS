/*
 * ViewSheet.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.content.Context
import android.view.LayoutInflater
import android.view.View
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.fragment.app.Fragment
import androidx.fragment.app.commitNow
import com.google.android.material.bottomsheet.BottomSheetDialog
import com.google.android.material.button.MaterialButtonToggleGroup
import com.google.android.material.materialswitch.MaterialSwitch
import org.koin.core.context.GlobalContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.activity.CarActivity
import org.moire.ultrasonic.activity.RemoteActivity
import org.moire.ultrasonic.link.HomeNetwork
import org.moire.ultrasonic.link.PairedDevices
import org.moire.ultrasonic.util.StageSettings
import org.moire.ultrasonic.util.UiMode
import org.moire.ultrasonic.util.UiModes
import org.moire.ultrasonic.view.analog.AnalogLook

/**
 * The View menu: Simple or Complex, Analog mode and its machine, full screen and car mode. Every
 * choice shows at once on the [page] behind it.
 */
class ViewSheet(private val context: Context, private val page: () -> Fragment?) {

    fun show() {
        val dialog = BottomSheetDialog(context)
        val root = LayoutInflater.from(context).inflate(R.layout.view_sheet, null)
        setupLook(root)
        setupAnalog(root)
        root.findViewById<View>(R.id.view_full).apply {
            isVisible = page() is PlayerFragment
            setOnClickListener {
                dialog.dismiss()
                (page() as? PlayerFragment)?.showFullScreen()
            }
        }
        root.findViewById<View>(R.id.view_car).setOnClickListener {
            dialog.dismiss()
            CarActivity.open(context)
        }
        val devices: PairedDevices = GlobalContext.get().get()
        root.findViewById<View>(R.id.view_remote).apply {
            isVisible = HomeNetwork.allowed && devices.all.value.isNotEmpty()
            setOnClickListener {
                dialog.dismiss()
                RemoteActivity.open(context, devices.all.value)
            }
        }
        dialog.setContentView(root)
        dialog.show()
    }

    private fun setupLook(root: View) {
        val hint = root.findViewById<TextView>(R.id.view_look_hint)
        fun explain() = hint.setText(
            if (UiModes.current == UiMode.COMPLEX) {
                R.string.settings_ui_mode_complex_hint
            } else {
                R.string.settings_ui_mode_simple_hint
            }
        )
        explain()
        root.findViewById<MaterialButtonToggleGroup>(R.id.view_look).choose(
            if (UiModes.current == UiMode.COMPLEX) R.id.view_complex else R.id.view_simple
        ) { id ->
            UiModes.set(if (id == R.id.view_complex) UiMode.COMPLEX else UiMode.SIMPLE)
            explain()
            page()?.buildAgain()
        }
    }

    private fun setupAnalog(root: View) {
        val machines = root.findViewById<MaterialButtonToggleGroup>(R.id.view_machine)
        machines.isVisible = StageSettings.analog
        machines.choose(buttonOf(StageSettings.look)) { id ->
            StageSettings.look = AnalogLook.entries.first { buttonOf(it) == id }
            showStage()
        }
        root.findViewById<MaterialSwitch>(R.id.view_analog).apply {
            isChecked = StageSettings.analog
            setOnCheckedChangeListener { _, on ->
                StageSettings.analog = on
                machines.isVisible = on
                showStage()
            }
        }
    }

    private fun showStage() {
        (page() as? PlayerFragment)?.showStage()
    }

    private fun buttonOf(look: AnalogLook) = when (look) {
        AnalogLook.VINYL -> R.id.view_vinyl
        AnalogLook.CD -> R.id.view_cd
        AnalogLook.CASSETTE -> R.id.view_cassette
    }
}

/** Checks the button [now] and hears of every other choice. */
internal fun MaterialButtonToggleGroup.choose(now: Int, onChoice: (Int) -> Unit) {
    check(now)
    addOnButtonCheckedListener { _, id, checked -> if (checked) onChoice(id) }
}

/** Builds the view of a page anew, which then follows the changed settings and keeps its place. */
internal fun Fragment.buildAgain() {
    if (parentFragmentManager.isStateSaved) return
    // Taking a page off also ends its being the one in front.
    val front = parentFragmentManager.primaryNavigationFragment === this
    parentFragmentManager.commitNow { detach(this@buildAgain) }
    parentFragmentManager.commitNow {
        attach(this@buildAgain)
        if (front) setPrimaryNavigationFragment(this@buildAgain)
    }
}
