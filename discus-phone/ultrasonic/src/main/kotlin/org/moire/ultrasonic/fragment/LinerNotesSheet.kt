/*
 * LinerNotesSheet.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.content.Context
import android.graphics.BitmapFactory
import android.text.method.LinkMovementMethod
import android.text.util.Linkify
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import androidx.annotation.AttrRes
import androidx.core.widget.NestedScrollView
import androidx.core.widget.TextViewCompat
import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import com.google.android.material.R as MaterialR
import com.google.android.material.bottomsheet.BottomSheetDialog
import com.google.android.material.color.MaterialColors
import java.io.IOException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONException
import org.koin.core.context.GlobalContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.discs.TitleText
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.metadata.ArtistAlbums
import org.moire.ultrasonic.metadata.LinerLookup
import org.moire.ultrasonic.metadata.LinerNotes
import timber.log.Timber

/** The back cover, credits and story of an album, looked up when it is opened for the first time. */
internal class LinerNotesSheet(private val fragment: Fragment) {
    private val context: Context = fragment.requireContext()
    private val lookup: LinerLookup = GlobalContext.get().get()
    private val pad = context.resources.getDimensionPixelSize(R.dimen.liner_pad)
    private val body = LinearLayout(context).apply {
        orientation = LinearLayout.VERTICAL
        setPadding(pad, pad / 2, pad, pad)
    }

    fun show(album: String, songs: List<Track>) = LookupContactDialog.need(context) {
        val dialog = BottomSheetDialog(context)
        say(context.getString(R.string.liner_looking))
        dialog.setContentView(NestedScrollView(context).apply { addView(body) })
        dialog.show()
        val artist = songs.mapNotNull { it.artist?.let(ArtistAlbums::firstArtist) }.distinct()
            .singleOrNull() ?: VARIOUS
        val year = songs.mapNotNull { it.year }.distinct().singleOrNull() ?: 0
        val job = fragment.viewLifecycleOwner.lifecycleScope.launch {
            val notes = withContext(Dispatchers.IO) { find(artist, album, songs.size, year) }
            when {
                notes == null -> say(context.getString(R.string.liner_failed))
                !notes.found -> say(context.getString(R.string.liner_none))
                else -> fill(notes)
            }
        }
        dialog.setOnDismissListener { job.cancel() }
    }

    private fun find(artist: String, album: String, songs: Int, year: Int): LinerNotes? = try {
        lookup.notes(artist, album, songs, year)
    } catch (e: IOException) {
        Timber.i(e, "No liner notes")
        null
    } catch (e: JSONException) {
        Timber.i(e, "Liner notes that make no sense")
        null
    }

    private fun say(text: String) {
        body.removeAllViews()
        title(R.string.liner_title, MaterialR.attr.textAppearanceTitleLarge)
        text(text)
    }

    private fun fill(notes: LinerNotes) {
        body.removeAllViews()
        title(R.string.liner_title, MaterialR.attr.textAppearanceTitleLarge)
        fun fact(id: Int, what: String) {
            if (what.isNotEmpty()) text(context.getString(id, what))
        }
        val first = TitleText.day(notes.firstReleased)?.let(TitleText::day)
        fact(R.string.liner_first, first ?: notes.firstReleased)
        fact(R.string.liner_edition, notes.edition)
        fact(R.string.liner_label, notes.labels.joinToString())
        notes.images.forEach { image ->
            val file = lookup.store.picture(image.file)
            val bitmap = BitmapFactory.decodeFile(file.path) ?: return@forEach
            val view = ImageView(context).apply {
                adjustViewBounds = true
                contentDescription = image.caption
                setImageBitmap(bitmap)
            }
            val size = LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT)
            size.topMargin = pad
            body.addView(view, size)
            text(image.caption, quiet = true)
        }
        title(R.string.liner_credits)
        if (notes.credits.isEmpty()) text(context.getString(R.string.liner_no_credits))
        notes.credits.groupBy { it.role }.forEach { (role, people) ->
            text(role, quiet = true)
            text(
                people.joinToString {
                    if (it.tracks.isEmpty()) {
                        it.name
                    } else {
                        context.getString(R.string.liner_tracks, it.name, it.tracks)
                    }
                }
            )
        }
        if (notes.story.isNotEmpty()) title(R.string.liner_story)
        notes.story.forEach {
            if (it.heading.isNotEmpty()) text(it.heading, quiet = true)
            text(it.text)
        }
        if (notes.storyUrl.isNotEmpty()) {
            link(context.getString(R.string.artist_source), notes.storyUrl)
        }
        link(context.getString(R.string.liner_source), notes.url)
    }

    private fun title(id: Int, @AttrRes look: Int = MaterialR.attr.textAppearanceTitleMedium) {
        text(context.getString(id), look = look).apply {
            setPadding(0, pad, 0, pad / 2)
            isAccessibilityHeading = true
        }
    }

    private fun link(what: String, url: String) = text("$what\n$url", quiet = true).apply {
        Linkify.addLinks(this, Linkify.WEB_URLS)
        movementMethod = LinkMovementMethod.getInstance()
        setPadding(0, pad, 0, 0)
    }

    private fun text(
        what: String,
        quiet: Boolean = false,
        @AttrRes look: Int = MaterialR.attr.textAppearanceBodyLarge
    ): TextView {
        val view = TextView(context)
        val style = MaterialColors.getColor(context, MaterialR.attr.colorOnSurface, 0)
        val dim = MaterialColors.getColor(context, MaterialR.attr.colorOnSurfaceVariant, style)
        val shape = if (quiet) MaterialR.attr.textAppearanceBodyMedium else look
        val found = context.obtainStyledAttributes(intArrayOf(shape))
        TextViewCompat.setTextAppearance(view, found.getResourceId(0, 0))
        found.recycle()
        view.setTextColor(if (quiet) dim else style)
        view.text = what
        if (quiet) view.setPadding(0, pad / 2, 0, 0)
        body.addView(view)
        return view
    }

    private companion object {
        const val VARIOUS = "Various Artists"
    }
}
