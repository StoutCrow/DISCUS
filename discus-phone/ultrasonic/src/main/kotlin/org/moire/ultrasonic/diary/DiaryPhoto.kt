/*
 * DiaryPhoto.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.diary

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Matrix
import android.graphics.Paint
import android.media.ExifInterface
import android.net.Uri
import java.io.ByteArrayOutputStream
import java.io.IOException
import kotlin.math.max
import kotlin.math.min

/** Makes the small copy of a picture that the diary keeps. */
object DiaryPhoto {
    private const val LONGEST = 2048
    private const val QUALITY = 85

    /** Upright, on white, and without what the camera wrote in it, such as the place. */
    @Throws(IOException::class)
    fun copyOf(context: Context, picture: Uri): ByteArray {
        val bytes = context.contentResolver.openInputStream(picture)?.use { it.readBytes() }
            ?: throw IOException("No picture")
        val size = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size, size)
        val options = BitmapFactory.Options().apply {
            inSampleSize = sample(max(size.outWidth, size.outHeight))
        }
        val whole = BitmapFactory.decodeByteArray(bytes, 0, bytes.size, options)
            ?: throw IOException("Not a picture")
        return jpeg(whole, turn(ExifInterface(bytes.inputStream())))
    }

    /** Read at half its size, or a quarter, as long as that is still large enough. */
    fun sample(longest: Int): Int {
        var sample = 1
        while (longest / (sample * 2) >= LONGEST) sample *= 2
        return sample
    }

    private fun turn(exif: ExifInterface) = Matrix().apply {
        val way = exif.getAttributeInt(
            ExifInterface.TAG_ORIENTATION,
            ExifInterface.ORIENTATION_NORMAL
        )
        when (way) {
            ExifInterface.ORIENTATION_FLIP_HORIZONTAL -> postScale(-1f, 1f)

            ExifInterface.ORIENTATION_ROTATE_180 -> postRotate(HALF)

            ExifInterface.ORIENTATION_FLIP_VERTICAL -> postScale(1f, -1f)

            ExifInterface.ORIENTATION_TRANSPOSE -> {
                postRotate(QUARTER)
                postScale(-1f, 1f)
            }

            ExifInterface.ORIENTATION_ROTATE_90 -> postRotate(QUARTER)

            ExifInterface.ORIENTATION_TRANSVERSE -> {
                postRotate(-QUARTER)
                postScale(-1f, 1f)
            }

            ExifInterface.ORIENTATION_ROTATE_270 -> postRotate(-QUARTER)
        }
    }

    private const val QUARTER = 90f
    private const val HALF = 180f

    private fun jpeg(whole: Bitmap, turn: Matrix): ByteArray {
        val scale = min(1f, LONGEST.toFloat() / max(whole.width, whole.height))
        turn.postScale(scale, scale)
        val upright = Bitmap.createBitmap(whole, 0, 0, whole.width, whole.height, turn, true)
        val white = Bitmap.createBitmap(upright.width, upright.height, Bitmap.Config.ARGB_8888)
        Canvas(white).apply {
            drawColor(Color.WHITE)
            drawBitmap(upright, 0f, 0f, Paint(Paint.FILTER_BITMAP_FLAG))
        }
        return ByteArrayOutputStream().also {
            white.compress(Bitmap.CompressFormat.JPEG, QUALITY, it)
        }.toByteArray()
    }
}
