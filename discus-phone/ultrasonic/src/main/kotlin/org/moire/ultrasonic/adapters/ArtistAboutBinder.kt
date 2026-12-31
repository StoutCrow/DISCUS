/*
 * ArtistAboutBinder.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import androidx.core.net.toUri
import androidx.core.view.isVisible
import androidx.recyclerview.widget.RecyclerView
import com.drakeet.multitype.ItemViewBinder
import com.google.android.material.button.MaterialButton
import com.google.android.material.chip.Chip
import com.google.android.material.chip.ChipGroup
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.ArtistOrIndex
import org.moire.ultrasonic.fragment.LookupContactDialog
import org.moire.ultrasonic.metadata.ArtistAlbum
import org.moire.ultrasonic.model.ArtistAbout
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.UiUtil.toast
import timber.log.Timber

/** The part of an artist's page that tells about them, or offers to look them up online. */
class ArtistAboutBinder(
    private val onTurnOn: () -> Unit,
    private val onRetry: () -> Unit,
    private val onArtist: (ArtistOrIndex) -> Unit
) : ItemViewBinder<ArtistAbout, ArtistAboutBinder.ViewHolder>() {

    class ViewHolder(view: View) : RecyclerView.ViewHolder(view) {
        val offer: View = view.findViewById(R.id.about_offer)
        val title: View = view.findViewById(R.id.about_title)
        val who: TextView = view.findViewById(R.id.about_who)
        val bio: TextView = view.findViewById(R.id.about_bio)
        val source: View = view.findViewById(R.id.about_source)
        val similarTitle: View = view.findViewById(R.id.about_similar_title)
        val similarRow: View = view.findViewById(R.id.about_similar_row)
        val similar: ChipGroup = view.findViewById(R.id.about_similar)
        val others: TextView = view.findViewById(R.id.about_others)
        val missing: MaterialButton = view.findViewById(R.id.about_missing)
        val note: TextView = view.findViewById(R.id.about_note)
        val retry: View = view.findViewById(R.id.about_retry)
    }

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup): ViewHolder =
        ViewHolder(inflater.inflate(R.layout.list_item_artist_about, parent, false)).also { row ->
            row.offer.setOnClickListener { ask(it.context) }
            row.retry.setOnClickListener { onRetry() }
            row.bio.setOnClickListener {
                val isShort = row.bio.maxLines == SHORT
                row.bio.maxLines = if (isShort) Int.MAX_VALUE else SHORT
            }
        }

    override fun onBindViewHolder(holder: ViewHolder, item: ArtistAbout) {
        holder.offer.isVisible = !item.isOn
        holder.title.isVisible = item.isOn
        holder.who.show(item.who)
        holder.bio.maxLines = SHORT
        holder.bio.show(item.bio?.text)
        holder.source.isVisible = item.bio != null
        holder.source.setOnClickListener { view -> item.bio?.let { open(view.context, it.url) } }
        showSimilar(holder, item)
        val context = holder.itemView.context
        val count = item.missing.size
        holder.missing.isVisible = count > 0
        holder.missing.text =
            context.resources.getQuantityString(R.plurals.artist_missing, count, count)
        holder.missing.setOnClickListener { list(context, item.missing) }
        holder.note.show(item.note?.let(context::getString))
        holder.retry.isVisible = item.failed
    }

    private fun showSimilar(holder: ViewHolder, item: ArtistAbout) {
        holder.similarTitle.isVisible = item.mine.isNotEmpty() || item.others.isNotEmpty()
        holder.similarRow.isVisible = item.mine.isNotEmpty()
        holder.similar.removeAllViews()
        item.mine.forEach { artist ->
            val chip = Chip(holder.itemView.context)
            chip.text = artist.name
            chip.setOnClickListener { onArtist(artist) }
            holder.similar.addView(chip)
        }
        val others = item.others.takeIf { it.isNotEmpty() }?.joinToString(", ")
        holder.others.show(
            others?.let { holder.itemView.context.getString(R.string.artist_similar_others, it) }
        )
    }

    private fun TextView.show(what: String?) {
        text = what
        isVisible = !what.isNullOrEmpty()
    }

    private fun ask(context: Context) {
        MaterialAlertDialogBuilder(context)
            .setTitle(R.string.artist_offer)
            .setMessage(R.string.artist_offer_text)
            .setPositiveButton(R.string.artist_turn_on) { _, _ ->
                LookupContactDialog.need(context, onTurnOn)
            }
            .setNegativeButton(R.string.common_cancel, null)
            .show()
    }

    private fun list(context: Context, albums: List<ArtistAlbum>) {
        val rows = albums.map { SongText.line(it.title, it.year) }.toTypedArray()
        MaterialAlertDialogBuilder(context)
            .setTitle(R.string.artist_missing_title)
            .setItems(rows, null)
            .setPositiveButton(R.string.common_ok, null)
            .show()
    }

    private fun open(context: Context, url: String) {
        try {
            context.startActivity(Intent(Intent.ACTION_VIEW, url.toUri()))
        } catch (none: ActivityNotFoundException) {
            Timber.i(none, "No browser")
            toast(R.string.artist_no_browser, context = context)
        }
    }

    private companion object {
        const val SHORT = 5
    }
}
