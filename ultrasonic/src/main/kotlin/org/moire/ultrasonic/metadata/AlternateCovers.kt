/*
 * AlternateCovers.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.util.TypedValue
import android.widget.HorizontalScrollView
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R

/**
 * The "Alternate covers" part of the song info dialog. Nothing is fetched until the user taps
 * the entry; thumbnails come from the Cover Art Archive and are only shown, never saved.
 */
internal object AlternateCovers {
    private const val MAX_COVERS = 12
    private const val THUMB_DP = 120
    private const val GAP_DP = 8

    /** Adds the tap target for [release] to [body]; [isShowing] guards late results. */
    fun addEntry(
        fragment: Fragment,
        client: MusicBrainzClient,
        body: LinearLayout,
        release: ReleaseInfo,
        choice: CoverChoice,
        isShowing: () -> Boolean
    ) {
        val context = body.context
        val entry = TextView(context).apply {
            text = context.getString(R.string.song_info_covers)
            setTextSize(TypedValue.COMPLEX_UNIT_SP, ENTRY_SP)
            setPadding(0, dp(context, GAP_DP), 0, dp(context, GAP_DP))
        }
        body.addView(entry)
        entry.setOnClickListener {
            entry.setOnClickListener(null)
            entry.text = context.getString(R.string.song_info_working)
            fragment.lifecycleScope.launch {
                val result = withContext(Dispatchers.IO) { runCatching { load(client, release) } }
                if (!isShowing()) return@launch
                result
                    .onSuccess { show(body, entry, it, choice) }
                    .onFailure {
                        entry.text = context.getString(R.string.song_info_failed, it.message)
                    }
            }
        }
    }

    private fun load(
        client: MusicBrainzClient,
        release: ReleaseInfo
    ): List<Pair<CoverImage, Bitmap>> =
        client.coverArt(release).take(MAX_COVERS).mapNotNull { image ->
            val url = image.thumb250 ?: image.thumb500 ?: return@mapNotNull null
            val bytes = client.imageBytes(url) ?: return@mapNotNull null
            BitmapFactory.decodeByteArray(bytes, 0, bytes.size)?.let { image to it }
        }

    private fun show(
        body: LinearLayout,
        entry: TextView,
        covers: List<Pair<CoverImage, Bitmap>>,
        choice: CoverChoice
    ) {
        val context = body.context
        if (covers.isEmpty()) {
            entry.text = context.getString(R.string.song_info_covers_none)
            return
        }
        entry.text = context.getString(R.string.song_info_covers_choose)
        val row = LinearLayout(context)
        val thumbs = mutableListOf<Pair<ImageView, String?>>()
        val size = dp(context, THUMB_DP)
        covers.forEach { (image, bitmap) ->
            val url = image.fullUrl ?: image.thumb500 ?: image.thumb250
            val thumb = ImageView(context).apply {
                setImageBitmap(bitmap)
                scaleType = ImageView.ScaleType.CENTER_CROP
                contentDescription = image.types.joinToString(", ")
                setOnClickListener {
                    choice.url = url
                    thumbs.forEach { (view, viewUrl) ->
                        view.alpha = if (viewUrl == url) 1f else DIMMED
                    }
                }
            }
            thumbs += thumb to url
            row.addView(
                thumb,
                LinearLayout.LayoutParams(size, size).apply { rightMargin = dp(context, GAP_DP) }
            )
        }
        body.addView(HorizontalScrollView(context).apply { addView(row) })
    }

    private fun dp(context: Context, value: Int): Int =
        (value * context.resources.displayMetrics.density).toInt()

    private const val ENTRY_SP = 15f
    private const val DIMMED = 0.4f
}
