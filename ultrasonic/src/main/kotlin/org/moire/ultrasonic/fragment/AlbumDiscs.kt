/*
 * AlbumDiscs.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.view.Menu
import android.view.MenuInflater
import android.view.MenuItem
import androidx.annotation.StringRes
import androidx.core.view.MenuHost
import androidx.core.view.MenuProvider
import androidx.fragment.app.Fragment
import androidx.lifecycle.Lifecycle
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.BaseAdapter
import org.moire.ultrasonic.adapters.DividerBinder
import org.moire.ultrasonic.adapters.PageHeader
import org.moire.ultrasonic.discs.DiscForm
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.model.AlbumExtrasModel

/** An album's page and the discs of it: what is owned shows on top, and the menu adds one. */
internal class AlbumDiscs(
    private val fragment: Fragment,
    private val model: AlbumExtrasModel,
    private val list: BaseAdapter<Identifiable>
) : MenuProvider {
    private var item: MenuItem? = null
    private var liner: MenuItem? = null
    private var page: List<Identifiable> = emptyList()

    init {
        val owner = fragment.viewLifecycleOwner
        (fragment.requireActivity() as MenuHost)
            .addMenuProvider(this, owner, Lifecycle.State.RESUMED)
        model.extras.observe(owner) { if (page.isNotEmpty()) list.submitList(rows()) }
    }

    override fun onCreateMenu(menu: Menu, menuInflater: MenuInflater) {
        liner = menu.add(R.string.liner_title)
        item = menu.add(R.string.disc_add_album)
    }

    override fun onMenuItemSelected(menuItem: MenuItem): Boolean {
        if (menuItem === liner) {
            val name = (page.firstOrNull() as? PageHeader)?.title ?: return true
            LinerNotesSheet(fragment).show(name, page.filterIsInstance<Track>())
            return true
        }
        if (menuItem !== item) return false
        model.album?.let {
            DiscForm.show(fragment.requireContext(), it, emptyList(), R.string.disc_own, model::own)
        }
        return true
    }

    /** Shows the album [id]: [page] is its header and its songs. */
    fun show(id: String?, page: List<Identifiable>) {
        this.page = page
        model.load(id, (page.first() as PageHeader).title, page.filterIsInstance<Track>())
        list.submitList(rows())
    }

    /** The [page] with the discs in the header, and more by the artist after the songs. */
    private fun rows(): List<Identifiable> {
        val header = page.first() as PageHeader
        val extras = model.extras.value ?: return page
        val disc = line(R.string.disc_owned, extras.owned)
            ?: line(R.string.disc_wanted, extras.wanted)
        val top = header.copy(details = listOfNotNull(header.details, disc).joinToString("\n"))
        if (extras.albums.isEmpty()) return listOf(top) + page.drop(1)
        return listOf(top) + page.drop(1) +
            DividerBinder.Divider(R.string.album_more_by_artist) + extras.albums
    }

    private fun line(@StringRes text: Int, formats: List<DiscFormat>) = formats
        .joinToString { fragment.getString(it.title) }.takeIf { it.isNotEmpty() }
        ?.let { fragment.getString(text, it) }
}
