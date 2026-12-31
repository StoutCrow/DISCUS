/*
 * DiaryFragment.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.os.Bundle
import android.view.View
import androidx.core.os.bundleOf
import androidx.fragment.app.Fragment
import androidx.navigation.fragment.findNavController
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.AirRowBinder
import org.moire.ultrasonic.adapters.BaseAdapter
import org.moire.ultrasonic.adapters.SectionBinder
import org.moire.ultrasonic.adapters.ShelfHeadingBinder
import org.moire.ultrasonic.diary.DiaryEvent
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.model.DiaryModel
import org.moire.ultrasonic.util.UiUtil.toast

/** The concerts and other events the user went to, or is going to. */
class DiaryFragment : Fragment(R.layout.diary) {
    private val model: DiaryModel by viewModel()

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        FragmentTitle.setTitle(this, R.string.diary_title)
        val rows = BaseAdapter<Identifiable>()
        rows.register(SectionBinder { add() })
        rows.register(ShelfHeadingBinder())
        rows.register(AirRowBinder({ (it as? DiaryEvent)?.let(::open) }, {}))
        view.findViewById<RecyclerView>(R.id.diary_list).apply {
            layoutManager = LinearLayoutManager(context)
            adapter = rows
        }
        model.list.observe(viewLifecycleOwner, rows::submitList)
        model.failed.observe(viewLifecycleOwner) { failed ->
            if (failed == true) {
                toast(R.string.disc_not_saved)
                model.clearFailed()
            }
        }
    }

    override fun onResume() {
        super.onResume()
        model.look()
    }

    private fun add() =
        EventForm.show(requireContext(), DiaryEvent("")) { event -> model.save(event, ::open) }

    private fun open(event: DiaryEvent) {
        if (event.id.isBlank()) return
        findNavController().navigate(R.id.eventFragment, bundleOf(EventFragment.EVENT to event.id))
    }
}
