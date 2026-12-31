/*
 * StatsFragment.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.net.Uri
import android.os.Bundle
import android.view.Menu
import android.view.MenuInflater
import android.view.MenuItem
import android.view.View
import androidx.activity.result.contract.ActivityResultContracts
import androidx.annotation.StringRes
import androidx.core.os.bundleOf
import androidx.core.view.MenuHost
import androidx.core.view.MenuProvider
import androidx.core.view.isVisible
import androidx.fragment.app.Fragment
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LiveData
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.map
import androidx.navigation.fragment.findNavController
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.tabs.TabLayout
import java.io.IOException
import java.time.LocalDate
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.SectionBinder
import org.moire.ultrasonic.adapters.StatRowBinder
import org.moire.ultrasonic.adapters.TopRowBinder
import org.moire.ultrasonic.discs.Belonging
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.model.StatsListModel
import org.moire.ultrasonic.service.PlaybackQueueActions
import org.moire.ultrasonic.util.UiUtil.toast
import timber.log.Timber

/** Year in music, with a tab for each year, or the stats of the collection. */
class StatsFragment : MultiListFragment<Identifiable>() {
    private val playbackQueue: PlaybackQueueActions by inject()
    override val listModel: StatsListModel by viewModel()
    private val isYear get() = arguments?.getBoolean(YEAR) == true

    override val mainLayout = R.layout.list_layout_tabs

    override fun getLiveData(refresh: Boolean, append: Boolean): LiveData<List<Identifiable>> =
        if (isYear) listModel.year.map { it.rows } else listModel.collection

    override val defaultObserver: (List<Identifiable>) -> Unit = { viewAdapter.submitList(it) }

    override fun setTitle(title: String?) =
        FragmentTitle.setTitle(this, if (isYear) R.string.year_title else R.string.stats_title)

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        setTitle(null)
        // The page follows what it counts by itself.
        swipeRefresh?.isEnabled = false
        val tabs = view.findViewById<TabLayout>(R.id.list_tabs)
        tabs.isVisible = isYear
        if (isYear) listModel.year.observe(viewLifecycleOwner) { offer(tabs, it) }
        viewAdapter.register(
            SectionBinder {
                if (isYear) {
                    playbackQueue.playIn(this, listModel.topSongs, 0)
                } else {
                    val name = getString(R.string.loan_list)
                    saveList.launch("$name ${LocalDate.now()}.html")
                }
            }
        )
        viewAdapter.register(StatRowBinder { (it as? Belonging)?.let(::askBack) })
        viewAdapter.register(TopRowBinder(imageLoaderProvider, ::onTopClick))
    }

    private fun askBack(loan: Belonging) {
        MaterialAlertDialogBuilder(requireContext())
            .setMessage(getString(R.string.loan_is_back, loan.thing.title))
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.loan_back) { _, _ -> listModel.isBack(loan) }
            .show()
    }

    private val saveList =
        registerForActivityResult(ActivityResultContracts.CreateDocument("text/html")) { place ->
            if (place == null) return@registerForActivityResult
            viewLifecycleOwner.lifecycleScope.launch {
                val isSaved = withContext(Dispatchers.IO) { write(place) }
                toast(if (isSaved) R.string.loan_list_saved else R.string.loan_list_failed)
            }
        }

    private fun write(place: Uri): Boolean = try {
        requireContext().contentResolver.openOutputStream(place, "wt")
            ?.use { it.write(listModel.insurance().toByteArray()) } != null
    } catch (e: IOException) {
        Timber.w(e, "The insurance list could not be saved")
        false
    }

    private fun offer(tabs: TabLayout, page: StatsListModel.YearPage) {
        val shown = (0 until tabs.tabCount).map { tabs.getTabAt(it)?.tag }
        if (shown == page.years) return
        tabs.clearOnTabSelectedListeners()
        tabs.removeAllTabs()
        page.years.forEach {
            tabs.addTab(tabs.newTab().setText("$it").setTag(it), it == page.chosen)
        }
        tabs.addOnTabSelectedListener(object : TabLayout.OnTabSelectedListener {
            override fun onTabSelected(tab: TabLayout.Tab) {
                listModel.choose(tab.tag as Int)
                listView?.scrollToPosition(0)
            }

            override fun onTabUnselected(tab: TabLayout.Tab) = Unit
            override fun onTabReselected(tab: TabLayout.Tab) = Unit
        })
    }

    private fun onTopClick(row: TopRowBinder.Row) {
        if (row.artist) return openArtist(row.track.artistId, row.name)
        val songs = listModel.topSongs
        playbackQueue.playIn(this, songs, songs.indexOfFirst { it.id == row.track.id })
    }

    override fun onContextMenuItemSelected(menuItem: MenuItem, item: Identifiable) = false
    override fun onItemClick(item: Identifiable) = Unit

    companion object {
        private const val YEAR = "year"

        fun openYear(from: Fragment) = open(from, year = true)

        private fun open(from: Fragment, year: Boolean) = from.findNavController()
            .navigate(R.id.statsFragment, bundleOf(YEAR to year))

        /** Puts the stats of the collection in the menu of the page [of] one of its shelves. */
        fun offer(of: Fragment) = of.offerMenu(R.string.stats_title) { open(of, year = false) }
    }
}

/** Puts a line in the menu of the page while it is shown. */
internal fun Fragment.offerMenu(@StringRes title: Int, onClick: () -> Unit) =
    (requireActivity() as MenuHost).addMenuProvider(
        object : MenuProvider {
            private var item: MenuItem? = null

            override fun onCreateMenu(menu: Menu, menuInflater: MenuInflater) {
                item = menu.add(title)
            }

            override fun onMenuItemSelected(menuItem: MenuItem): Boolean {
                if (menuItem !== item) return false
                onClick()
                return true
            }
        },
        viewLifecycleOwner,
        Lifecycle.State.RESUMED
    )
