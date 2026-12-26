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
import androidx.lifecycle.LiveData
import androidx.navigation.fragment.findNavController
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.activity.DiscActivity
import org.moire.ultrasonic.activity.ScanActivity
import org.moire.ultrasonic.adapters.ActionSheet
import org.moire.ultrasonic.adapters.DiscRowBinder
import org.moire.ultrasonic.adapters.PosterRowBinder
import org.moire.ultrasonic.adapters.SectionBinder
import org.moire.ultrasonic.adapters.SheetAction
import org.moire.ultrasonic.adapters.SheetContent
import org.moire.ultrasonic.adapters.ShelvesBinder
import org.moire.ultrasonic.adapters.TitleRow
import org.moire.ultrasonic.adapters.TitleRowBinder
import org.moire.ultrasonic.discs.DiscForm
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.model.DiscListModel
import org.moire.ultrasonic.util.SongText

/** The records, CDs and tapes the user owns, then those they want; or their movies, or games. */
class DiscsFragment : MultiListFragment<Identifiable>() {
    override val listModel: DiscListModel by viewModel()
    private val titles by lazy { TitleSheets(this, listModel) }

    override fun getLiveData(refresh: Boolean, append: Boolean): LiveData<List<Identifiable>> =
        listModel.page

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        viewAdapter.register(
            ShelvesBinder({
                listModel.shown.value = it
            }, { listModel.tv.value = it })
        )
        viewAdapter.register(
            SectionBinder {
                listModel.shown.value?.let(titles::add)
                    ?: startActivity(Intent(requireContext(), ScanActivity::class.java))
            }
        )
        viewAdapter.register(TitleRow::class.java, TitleRowBinder(::onItemClick))
        viewAdapter.register(
            PosterRowBinder { row ->
                PosterDialog(this, listModel.posters).show(row.isOn) { listModel.look() }
            }
        )
        viewAdapter.register(DiscRowBinder(imageLoaderProvider, ::onItemClick, ::showSheet))
    }

    override fun look() {
        listModel.look()
    }

    override fun onContextMenuItemSelected(menuItem: MenuItem, item: Identifiable) = false

    override fun onItemClick(item: Identifiable) {
        when (item) {
            is DiscRowBinder.Row -> item.album?.let(::open) ?: showSheet(item)
            is TitleRow -> titles.show(item)
        }
    }

    private fun open(album: Album) = findNavController().navigate(
        NavigationGraphDirections.toTrackCollection(
            id = album.id,
            isAlbum = album.isDirectory,
            name = album.title,
            parentId = album.parent
        )
    )

    private fun showSheet(row: DiscRowBinder.Row) {
        val disc = row.disc
        val actions = buildList {
            row.album?.let { album ->
                add(
                    SheetAction(getString(R.string.disc_open), R.drawable.ic_sheet_album) {
                        open(album)
                    }
                )
                if (!row.wanted) {
                    add(
                        SheetAction(getString(R.string.disc_play), R.drawable.ic_sheet_play) {
                            DiscActivity.open(requireContext(), disc, album)
                        }
                    )
                }
            }
            if (row.wanted) {
                add(SheetAction(getString(R.string.disc_own)) { listModel.change { own(disc) } })
            }
            add(SheetAction(getString(R.string.disc_edit)) { edit(row) })
            if (row.wanted) {
                add(
                    SheetAction(getString(R.string.disc_remove_wanted)) {
                        listModel.change { wish(disc, wanted = false) }
                    }
                )
            } else {
                add(
                    SheetAction(getString(R.string.disc_remove_owned)) {
                        listModel.change { disown(disc) }
                    }
                )
            }
        }
        ActionSheet.show(
            requireContext(),
            SheetContent(
                title = disc.album,
                subtitle = SongText.line(
                    getString(disc.format.title),
                    SongText.artists(disc.artist)
                ),
                loadCover = { cover ->
                    imageLoaderProvider.getImageLoader().loadImage(cover, row.album, false, 0)
                },
                primary = actions,
                more = emptyList()
            )
        )
    }

    private fun edit(row: DiscRowBinder.Row) = DiscForm.show(
        requireContext(),
        row.disc,
        listModel.albums.value,
        R.string.common_save
    ) { new -> listModel.change { correct(row.disc, new, wish = row.wanted) } }
}
