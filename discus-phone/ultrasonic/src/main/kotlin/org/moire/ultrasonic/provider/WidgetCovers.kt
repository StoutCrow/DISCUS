/*
 * WidgetCovers.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.provider

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.BitmapShader
import android.graphics.Canvas
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.Shader
import android.util.LruCache
import java.io.IOException
import org.moire.ultrasonic.domain.MusicDirectory
import timber.log.Timber

/**
 * Small square covers with round corners. A home screen that shows a dozen of them must not
 * decode a dozen full ones. Reads files, or the server: never on the main thread.
 */
object WidgetCovers {
    private const val KEPT = 48
    private const val ROUND = 0.06f
    private val kept = LruCache<String, Bitmap>(KEPT)

    fun of(context: Context, item: MusicDirectory.Child?, side: Int): Bitmap? {
        val uri = AlbumArtContentProvider.mapArtworkToContentProviderUri(item) ?: return null
        val key = "$side|$uri"
        kept[key]?.let { return it }
        return try {
            val file = context.contentResolver.openInputStream(uri)?.use { it.readBytes() }
            file?.let { decode(it, side) }?.also { kept.put(key, it) }
        } catch (missing: IOException) {
            Timber.i(missing, "Widget: no cover")
            null
        }
    }

    private fun decode(file: ByteArray, side: Int): Bitmap? {
        val options = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(file, 0, file.size, options)
        val shorter = minOf(options.outWidth, options.outHeight)
        if (shorter <= 0) return null
        options.inJustDecodeBounds = false
        options.inSampleSize = maxOf(1, shorter / side)
        val whole = BitmapFactory.decodeByteArray(file, 0, file.size, options) ?: return null
        return square(whole, side)
    }

    /** The middle of [whole]. */
    private fun square(whole: Bitmap, side: Int): Bitmap {
        val scale = side.toFloat() / minOf(whole.width, whole.height)
        val shader = BitmapShader(whole, Shader.TileMode.CLAMP, Shader.TileMode.CLAMP)
        shader.setLocalMatrix(
            Matrix().apply {
                setScale(scale, scale)
                postTranslate((side - whole.width * scale) / 2, (side - whole.height * scale) / 2)
            }
        )
        val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
        paint.shader = shader
        val all = Bitmap.createBitmap(side, side, Bitmap.Config.ARGB_8888)
        val edge = side.toFloat()
        Canvas(all).drawRoundRect(0f, 0f, edge, edge, edge * ROUND, edge * ROUND, paint)
        return all
    }
}
