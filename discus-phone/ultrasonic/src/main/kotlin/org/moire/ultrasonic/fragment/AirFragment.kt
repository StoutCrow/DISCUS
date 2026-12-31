/*
 * AirFragment.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.os.Bundle
import android.text.InputType
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.TextView
import androidx.activity.OnBackPressedCallback
import androidx.annotation.StringRes
import androidx.core.view.isVisible
import androidx.fragment.app.Fragment
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.tabs.TabLayout
import com.google.android.material.textfield.TextInputLayout
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.AirRowBinder
import org.moire.ultrasonic.adapters.BaseAdapter
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.model.AirModel
import org.moire.ultrasonic.util.UiUtil.hideKeyboard

/** Radio and podcasts, with what plays of them at the bottom. */
class AirFragment : Fragment(R.layout.air) {
    private val model: AirModel by viewModel()
    private var action = 0

    private val back = object : OnBackPressedCallback(false) {
        override fun handleOnBackPressed() = model.goBack()
    }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        FragmentTitle.setTitle(this, R.string.air_title)
        requireActivity().onBackPressedDispatcher.addCallback(viewLifecycleOwner, back)
        val isRadio = model.page.value?.isRadio != false
        view.findViewById<TabLayout>(R.id.air_tabs).offer(
            listOf(R.string.air_radio, R.string.air_podcasts),
            if (isRadio) 0 else 1,
            onChoice = {
                field().text = null
                model.choose(isRadio = it == 0)
            }
        )
        val rows = BaseAdapter<Identifiable>()
        rows.register(AirRowBinder(model::onRow, model::onRowAction))
        view.findViewById<RecyclerView>(R.id.air_list).apply {
            layoutManager = LinearLayoutManager(context)
            adapter = rows
            itemAnimator = null
        }
        setupFind()
        view.findViewById<TextView>(R.id.air_do).setOnClickListener { onAction() }
        model.page.observe(viewLifecycleOwner) {
            show(it)
            rows.submitList(it.rows)
        }
        AirBar(view, model.player).follow(viewLifecycleOwner)
    }

    private fun box(): TextInputLayout = requireView().findViewById(R.id.air_find)
    private fun field(): EditText = checkNotNull(box().editText)

    private fun setupFind() {
        fun find() {
            hideKeyboard(activity)
            model.find(field().text.toString())
        }
        box().setEndIconOnClickListener { find() }
        field().setOnEditorActionListener { _, id, _ ->
            (id == EditorInfo.IME_ACTION_SEARCH).also { if (it) find() }
        }
    }

    private fun show(page: AirModel.Page) {
        back.isEnabled = page.canGoBack
        action = page.action
        val view = requireView()
        box().isVisible = page.canFind
        box().hint =
            getString(if (page.isRadio) R.string.air_find_station else R.string.air_find_show)
        view.findViewById<TextView>(R.id.air_heading).text = page.heading
        view.findViewById<TextView>(R.id.air_status).apply {
            text = page.status
            isVisible = page.status.isNotEmpty()
        }
        view.findViewById<TextView>(R.id.air_do).setText(page.action)
    }

    private fun onAction() {
        when (action) {
            R.string.air_subscribe -> model.subscribe(true)

            R.string.air_unsubscribe -> model.subscribe(false)

            else -> askAddress(
                if (model.page.value?.isRadio == true) {
                    R.string.air_add_station
                } else {
                    R.string.air_add_show
                }
            )
        }
    }

    private fun askAddress(@StringRes what: Int) {
        val field = EditText(requireContext()).apply {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI
        }
        val side = resources.getDimensionPixelSize(R.dimen.liner_pad)
        val frame = FrameLayout(requireContext()).apply {
            setPadding(side, 0, side, 0)
            addView(field)
        }
        MaterialAlertDialogBuilder(requireContext())
            .setTitle(R.string.air_add)
            .setMessage(what)
            .setView(frame)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.air_add_it) { _, _ -> model.add(field.text.toString()) }
            .show()
    }
}
