/*
 * DiscsFragment.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.content.Intent
import android.os.Bundle
import android.view.MenuItem
import android.view.View
import androidx.core.os.bundleOf
import androidx.lifecycle.LiveData
import androidx.lifecycle.lifecycleScope
import androidx.recyclerview.widget.GridLayoutManager
import kotlin.math.max
import org.koin.android.ext.android.inject
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.activity.ScanActivity
import org.moire.ultrasonic.activity.ScanCode
import org.moire.ultrasonic.adapters.DiscItem
import org.moire.ultrasonic.adapters.DiscRowBinder
import org.moire.ultrasonic.adapters.PosterRowBinder
import org.moire.ultrasonic.adapters.SectionBinder
import org.moire.ultrasonic.adapters.ShelfControlsBinder
import org.moire.ultrasonic.adapters.ShelfFront
import org.moire.ultrasonic.adapters.ShelfFrontBinder
import org.moire.ultrasonic.adapters.ShelfHeadingBinder
import org.moire.ultrasonic.adapters.ShelfPictures
import org.moire.ultrasonic.adapters.ShelfSpine
import org.moire.ultrasonic.adapters.ShelfSpineBinder
import org.moire.ultrasonic.adapters.ShelfTaps
import org.moire.ultrasonic.adapters.ShelfThing
import org.moire.ultrasonic.adapters.SpineMaker
import org.moire.ultrasonic.adapters.TitleRow
import org.moire.ultrasonic.adapters.TitleRowBinder
import org.moire.ultrasonic.discs.ShelfSort
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.model.DiscListModel
import org.moire.ultrasonic.util.ContextMenuUtil
import org.moire.ultrasonic.view.ShelfCase
import org.moire.ultrasonic.view.ShelfPlanks

/** One shelf of the Collection: records, CDs and tapes; or movies, or games. */
class DiscsFragment : MultiListFragment<Identifiable>() {
    override val listModel: DiscListModel by viewModel()
    internal val contextMenuUtil: ContextMenuUtil by inject()
    private val titles by lazy { TitleSheets(this, listModel) }
    private val discs by lazy { DiscSheets(this, listModel) }
    private var onCode: (String) -> Unit = {}

    /** The adapter has them only a moment later, and the page can get its width before that. */
    private var latest: List<Identifiable> = emptyList()
    private val scanner = registerForActivityResult(ScanCode()) { code -> code?.let(onCode) }

    /** Gives [onCode] the barcode that is read. */
    internal fun scan(onCode: (String) -> Unit) {
        this.onCode = onCode
        scanner.launch(Unit)
    }

    override val defaultObserver: (List<Identifiable>) -> Unit = { rows ->
        showEmpty(rows.isEmpty())
        latest = rows
        fit(rows)
        viewAdapter.submitList(rows)
    }

    override fun getLiveData(refresh: Boolean, append: Boolean): LiveData<List<Identifiable>> =
        listModel.page

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        listModel.start(TitleKind.entries.find { it.name == arguments?.getString(KIND) })
        super.onViewCreated(view, savedInstanceState)
        StatsFragment.offer(this)
        register()
        viewManager = GridLayoutManager(requireContext(), 1).apply {
            spanSizeLookup = object : GridLayoutManager.SpanSizeLookup() {
                override fun getSpanSize(position: Int) =
                    when (viewAdapter.getCurrentList().getOrNull(position)) {
                        is ShelfFront, is ShelfSpine -> 1
                        else -> spanCount
                    }
            }
        }
        listView?.apply {
            layoutManager = viewManager
            // The whole shelf moves when it is put in another order.
            itemAnimator = null
            addItemDecoration(ShelfPlanks(resources.displayMetrics.density))
            addOnLayoutChangeListener { list, left, _, right, _, oldLeft, _, oldRight, _ ->
                if (right - left != oldRight - oldLeft) {
                    list.post { fit(latest) }
                }
            }
        }
    }

    private fun register() {
        val taps = ShelfTaps(::tap, ::hold)
        val pictures = ShelfPictures(imageLoaderProvider)
        viewAdapter.register(ShelfControlsBinder(listModel::pick))
        viewAdapter.register(
            SectionBinder {
                listModel.choice.kind?.let(titles::add)
                    ?: startActivity(Intent(requireContext(), ScanActivity::class.java))
            }
        )
        viewAdapter.register(
            PosterRowBinder { row ->
                PosterDialog(this, listModel.posters).show(row.isOn) { listModel.look() }
            }
        )
        viewAdapter.register(ShelfHeadingBinder())
        viewAdapter.register(ShelfFrontBinder(pictures, taps))
        viewAdapter.register(
            ShelfSpineBinder(
                SpineMaker(imageLoaderProvider, viewLifecycleOwner.lifecycleScope),
                taps
            )
        )
        viewAdapter.register(DiscRowBinder(imageLoaderProvider, taps))
        viewAdapter.register(TitleRow::class.java, TitleRowBinder(taps))
    }

    /** As many beside each other as there is room for. */
    private fun fit(rows: List<Identifiable>) {
        val grid = viewManager as? GridLayoutManager ?: return
        val width = (listView?.width ?: 0) / resources.displayMetrics.density
        if (width == 0f) return
        val first = rows.firstOrNull { it is ShelfFront || it is ShelfSpine }
        val columns = when {
            first is ShelfSpine -> (width / SPINE_DP).toInt()
            first is ShelfFront && first.thing.case == ShelfCase.BOX -> max(BOXES, width / BOX_DP)
            first is ShelfFront -> max(DISCS, width / DISC_DP)
            else -> 1
        }
        if (grid.spanCount != columns) grid.spanCount = columns
        if (first is ShelfSpine) {
            // A row is more than the few views that are kept otherwise.
            val type = viewAdapter.types.firstIndexOf(ShelfSpine::class.java)
            listView?.recycledViewPool?.setMaxRecycledViews(type, columns * ROWS_KEPT)
        }
    }

    private fun max(least: Int, fitting: Float) = max(least, fitting.toInt())

    override fun look() {
        listModel.look()
    }

    override fun letterName(item: Identifiable): String? {
        if (listModel.choice.order != ShelfSort.NAME) return null
        val thing = when (item) {
            is ShelfFront -> item.thing
            is ShelfSpine -> item.thing
            else -> item as? ShelfThing
        }
        return thing?.name
    }

    override fun onContextMenuItemSelected(menuItem: MenuItem, item: Identifiable) = false

    override fun onItemClick(item: Identifiable) {
        (item as? ShelfThing)?.let(::tap)
    }

    private fun tap(thing: ShelfThing) {
        when (thing) {
            is DiscItem -> discs.tap(thing)
            is TitleRow -> titles.show(thing)
        }
    }

    private fun hold(thing: ShelfThing) {
        when (thing) {
            is DiscItem -> discs.show(thing)
            is TitleRow -> titles.show(thing)
        }
    }

    companion object {
        /** The shelf of [kind], or of music. */
        fun of(kind: TitleKind?) = DiscsFragment().apply {
            arguments = bundleOf(KIND to kind?.name)
        }

        private const val KIND = "kind"
        private const val SPINE_DP = 38
        private const val ROWS_KEPT = 3
        private const val DISC_DP = 168
        private const val DISCS = 2
        private const val BOX_DP = 120
        private const val BOXES = 3
    }
}
