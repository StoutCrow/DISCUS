/*
 * LibraryFragment.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import androidx.core.view.isVisible
import androidx.core.view.updateLayoutParams
import androidx.fragment.app.Fragment
import androidx.fragment.app.FragmentManager
import androidx.fragment.app.commit
import androidx.fragment.app.commitNow
import androidx.lifecycle.Lifecycle
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.tabs.TabLayout
import com.simplecityapps.recyclerview_fastscroll.views.FastScrollRecyclerView
import org.koin.androidx.scope.ScopeFragment
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.LetterPlace
import org.moire.ultrasonic.util.LetterPlaces
import org.moire.ultrasonic.util.LibraryLayout
import org.moire.ultrasonic.view.LetterBar
import org.moire.ultrasonic.view.PageBackdrop
import org.moire.ultrasonic.view.PageMotion

/**
 * The Library tab: the main lists, one tap or one swipe apart. One that was shown stays there
 * behind the others: building it anew took up to a sixth of a second, in which nothing moved.
 * A list in alphabetical order has its letters beside it.
 */
open class LibraryFragment : ScopeFragment() {
    protected open val place = LibraryTab.Place.LIBRARY

    /** The name of the list that was shown last. */
    protected open var open by LibraryLayout::open

    private var tabs: List<LibraryTab> = emptyList()
    private var bar: TabLayout? = null
    private var letters: LetterBar? = null
    private var places: List<LetterPlace> = emptyList()

    /** Where the next list comes from, for [PageMotion]. */
    private var side: PageMotion.From? = null

    private val listCallbacks = object : FragmentManager.FragmentLifecycleCallbacks() {
        private var watched: Pair<RecyclerView.Adapter<*>, RecyclerView.AdapterDataObserver>? = null

        override fun onFragmentViewCreated(
            fm: FragmentManager,
            f: Fragment,
            v: View,
            savedInstanceState: Bundle?
        ) {
            side?.let { PageMotion.enter(v, it) }
            side = null
            (f as? MultiListFragment<*>)?.let(::watch)
        }

        /** The letters follow [list], and no other. */
        fun watch(list: MultiListFragment<*>) {
            watched?.let { (adapter, changes) -> adapter.unregisterAdapterDataObserver(changes) }
            val changes = object : RecyclerView.AdapterDataObserver() {
                override fun onChanged() = showLetters(list)
                override fun onItemRangeInserted(start: Int, count: Int) = showLetters(list)
                override fun onItemRangeRemoved(start: Int, count: Int) = showLetters(list)
            }
            list.viewAdapter.registerAdapterDataObserver(changes)
            watched = list.viewAdapter to changes
            showLetters(list)
        }

        override fun onFragmentViewDestroyed(fm: FragmentManager, f: Fragment) {
            val (adapter, changes) = watched ?: return
            if ((f as? MultiListFragment<*>)?.viewAdapter !== adapter) return
            adapter.unregisterAdapterDataObserver(changes)
            watched = null
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        childFragmentManager.registerFragmentLifecycleCallbacks(listCallbacks, false)
        super.onCreate(savedInstanceState)
    }

    override fun onCreateView(
        inflater: LayoutInflater,
        container: ViewGroup?,
        savedInstanceState: Bundle?
    ): View = inflater.inflate(R.layout.library, container, false)

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        tabs = LibraryTab.arranged(LibraryLayout.order, LibraryLayout.hidden, emptySet())
            .filter { it.place == place }
            // With all of them turned off there is still something to see.
            .ifEmpty { listOf(LibraryTab.entries.first { it.place == place }) }
        val current = tabs.find { it.name == open } ?: tabs.first()
        // Back from another page: only the list that shows is built again at once.
        childFragmentManager.commitNow {
            childFragmentManager.fragments.filter { it.tag != current.name }.forEach(::detach)
        }
        letters = view.findViewById<LetterBar>(R.id.library_letters).apply { onLetter = ::goTo }
        bar = view.findViewById<TabLayout>(R.id.library_tabs).apply {
            offer(tabs.map { it.title }, tabs.indexOf(current), { show(tabs[it]) }, ::showTop)
        }
        show(current)
    }

    override fun onDestroyView() {
        bar = null
        letters = null
        super.onDestroyView()
    }

    /** Goes to the list beside the one shown; false when that was the last one. */
    fun step(by: Int): Boolean {
        val tabBar = bar ?: return false
        val next = tabBar.getTabAt(tabBar.selectedTabPosition + by) ?: return false
        tabBar.selectTab(next)
        return true
    }

    /** Back to the start of the list that is shown. */
    fun showTop() {
        shownList()?.listView?.scrollToPosition(0)
    }

    private fun show(tab: LibraryTab) {
        open = tab.name
        val lists = childFragmentManager
        val there = lists.findFragmentByTag(tab.name)
        if (there != null && there.isShown) return
        val now = tabs.indexOfFirst { it.name == shownList()?.tag }
        if (now >= 0) side = PageMotion.side(now, tabs.indexOf(tab))
        places = emptyList()
        // The colour behind a list goes with it.
        requireActivity().findViewById<PageBackdrop>(R.id.page_backdrop)?.leave()
        lists.commit {
            setReorderingAllowed(true)
            lists.fragments.filter { it.isShown }.forEach {
                hide(it)
                setMaxLifecycle(it, Lifecycle.State.STARTED)
            }
            if (there == null) {
                add(R.id.library_list, LibraryNavigation.listOf(tab), tab.name)
            } else {
                if (there.isDetached) attach(there)
                show(there)
                setMaxLifecycle(there, Lifecycle.State.RESUMED)
                runOnCommit { shownAgain(there) }
            }
        }
    }

    private fun shownAgain(page: Fragment) {
        val view = page.view ?: return
        side?.let { PageMotion.enter(view, it) }
        side = null
        val list = page as? MultiListFragment<*> ?: return
        listCallbacks.watch(list)
        list.look()
    }

    private fun shownList() = childFragmentManager.fragments
        .firstOrNull { it.isShown } as? MultiListFragment<*>

    private val Fragment.isShown get() = !isHidden && !isDetached

    private fun showLetters(list: MultiListFragment<*>) {
        val letterBar = letters ?: return
        places = LetterPlaces.of(list.viewAdapter.getCurrentList().map(list::letterName))
        val shown = places.isNotEmpty()
        letterBar.isVisible = shown
        letterBar.letters = places.map { it.letter }
        (list.listView as? FastScrollRecyclerView)?.setFastScrollEnabled(!shown)
        list.listView?.isVerticalScrollBarEnabled = !shown
        view?.findViewById<View>(R.id.library_list)
            ?.updateLayoutParams<ViewGroup.MarginLayoutParams> {
                marginEnd =
                    if (shown) resources.getDimensionPixelSize(R.dimen.letter_bar_width) else 0
            }
    }

    private fun goTo(letter: Int) {
        val place = places.getOrNull(letter) ?: return
        val manager = shownList()?.listView?.layoutManager as? LinearLayoutManager
        manager?.scrollToPositionWithOffset(place.position, 0)
    }
}

/** The Collection tab: what the user has on their shelves, one list for each kind of thing. */
class CollectionFragment : LibraryFragment() {
    override val place = LibraryTab.Place.COLLECTION
    override var open by LibraryLayout::openShelf
}
