/*
 * DiscSheets.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import androidx.core.view.isVisible
import androidx.navigation.fragment.findNavController
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.activity.DiscActivity
import org.moire.ultrasonic.adapters.ActionSheet
import org.moire.ultrasonic.adapters.DiscItem
import org.moire.ultrasonic.adapters.SheetAction
import org.moire.ultrasonic.adapters.SheetContent
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscForm
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.Thing
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.model.DiscListModel
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.util.SongText

/** What can be done with the discs of the Discs page. */
class DiscSheets(private val page: DiscsFragment, private val model: DiscListModel) {
    /** What a tap does: marks it, or opens its album. */
    fun tap(item: DiscItem) = when {
        !model.choice.isMarking -> item.album?.let(::open) ?: show(item)
        model.choice.format == null -> show(item)
        else -> toggle(item, item.disc.format)
    }

    private fun open(album: Album) = page.findNavController().navigate(
        NavigationGraphDirections.toTrackCollection(
            id = album.id,
            isAlbum = album.isDirectory,
            name = album.title,
            parentId = album.parent
        )
    )

    private fun toggle(item: DiscItem, format: DiscFormat) = model.change {
        val disc = known(item, format)
        if (format in item.owned) disown(disc) else own(disc)
    }

    /** The barcode and dates of what is there are of its own format. */
    private fun known(item: DiscItem, format: DiscFormat) = if (format == item.disc.format) {
        item.disc
    } else {
        Disc(format, item.disc.artist, item.disc.album, item.disc.year)
    }

    private val belongings
        get() = BelongingSheets(page.requireContext(), model::belongings, model::changeBelongings)

    fun show(item: DiscItem) {
        val disc = item.disc
        val thing = Thing.of(disc)
        ActionSheet.show(
            page.requireContext(),
            SheetContent(
                title = disc.album,
                subtitle = SongText.line(SongText.artists(disc.artist), disc.year?.toString()),
                loadCover = { cover ->
                    page.imageLoaderProvider.getImageLoader()
                        .loadImage(cover, item.album, false, 0)
                },
                primary = playing(item) + owning(item, disc.format) + editing(item) +
                    if (item.isOwned) belongings.actions(thing) else emptyList(),
                more = (DiscFormat.entries - disc.format).flatMap { owning(item, it) },
                loadDetails = {
                    it.isSingleLine = false
                    it.text = listOf(
                        item.copy(lentTo = null).note(page.resources),
                        belongings.details(thing)
                    ).filter(String::isNotEmpty).joinToString("\n")
                    it.isVisible = it.text.isNotEmpty()
                }
            )
        )
    }

    private fun playing(item: DiscItem): List<SheetAction> {
        val album = item.album ?: return emptyList()
        val own = SheetAction(page.getString(R.string.disc_play), R.drawable.logo_record) {
            DiscActivity.open(page.requireContext(), item.disc, album)
        }
        return listOfNotNull(
            SheetAction(page.getString(R.string.shelf_play), R.drawable.ic_sheet_play) {
                page.contextMenuUtil.playTracksAndToast(
                    page,
                    QueueInsertionMode.CLEAR,
                    id = album.id,
                    name = album.title
                )
            },
            SheetAction(page.getString(R.string.disc_open), R.drawable.ic_sheet_album) {
                open(album)
            },
            own.takeIf { item.isOwned }
        )
    }

    private fun owning(item: DiscItem, format: DiscFormat): List<SheetAction> {
        val words = WORDS.getValue(format)
        val isOwned = format in item.owned
        val isWanted = format in item.wanted
        val own = SheetAction(page.getString(if (isOwned) words.disown else words.own)) {
            toggle(item, format)
        }
        val want = SheetAction(
            page.getString(if (isWanted) R.string.disc_remove_wanted else words.want)
        ) {
            model.change { wish(known(item, format), wanted = !isWanted) }
        }
        return listOfNotNull(own, want.takeIf { !isOwned })
    }

    private fun editing(item: DiscItem): List<SheetAction> {
        if (!item.isOwned && !item.isWanted) return emptyList()
        return listOf(
            SheetAction(page.getString(R.string.disc_edit)) {
                DiscForm.show(
                    page.requireContext(),
                    item.disc,
                    model.albums,
                    R.string.common_save
                ) { new -> model.correct(item.disc, new, isWish = !item.isOwned) }
            }
        )
    }

    private class Words(val own: Int, val disown: Int, val want: Int)

    private companion object {
        val WORDS = mapOf(
            DiscFormat.RECORD to Words(
                R.string.shelf_own_record,
                R.string.shelf_disown_record,
                R.string.shelf_want_record
            ),
            DiscFormat.CD to Words(
                R.string.shelf_own_cd,
                R.string.shelf_disown_cd,
                R.string.shelf_want_cd
            ),
            DiscFormat.TAPE to Words(
                R.string.shelf_own_tape,
                R.string.shelf_disown_tape,
                R.string.shelf_want_tape
            )
        )
    }
}
