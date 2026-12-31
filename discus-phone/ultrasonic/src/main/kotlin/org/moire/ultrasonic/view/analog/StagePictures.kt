/*
 * StagePictures.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view.analog

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
import java.io.File
import java.io.IOException
import java.nio.IntBuffer
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import timber.log.Timber

/** A part of a machine and where it goes, in the machine's units. */
class StagePicture(val bitmap: Bitmap, val place: Place)

/**
 * The pictures of a machine in the exact size of the screen. Painting them takes a small phone
 * some seconds, so that happens once: afterwards they are read from the cache.
 */
@Suppress("MagicNumber")
object StagePictures {
    const val BODY = "body"

    /** The play key pressed in: the song plays. */
    const val PLAY = "play"

    /** What turns with the record or the disc. */
    const val TURN = "turn"
    const val HUB = "hub"
    const val ARM = "arm"
    const val SHADOW = "shadow"
    const val PACK = "pack"
    const val SHELL = "shell"
    const val GLASS = "glass"

    // To be raised with every change of the drawings.
    private const val VERSION = 1
    private const val QUALITY = 100
    private const val HEX = 16

    private class Recipe(val name: String, val place: Place, val paint: () -> Bitmap)

    /** [scale]: pixels per unit. */
    suspend fun load(
        context: Context,
        at: MachineLayout,
        scale: Double,
        dress: DeckDress = DeckDress()
    ): Map<String, StagePicture> = withContext(Dispatchers.Default) {
        val folder = folder(context, at, scale, dress)
        recipes(at, scale, dress).associate { recipe ->
            ensureActive()
            recipe.name to StagePicture(kept(folder, recipe.name, recipe.paint), recipe.place)
        }
    }

    /** The cassette's shell in the [colour] of a mixtape. */
    suspend fun shell(context: Context, at: MachineLayout, scale: Double, colour: Int): Bitmap =
        withContext(Dispatchers.Default) {
            kept(folder(context, at, scale), "$SHELL-${colour.toString(HEX)}") {
                shell(scale * at.deckScale, colour)
            }
        }

    private fun folder(
        context: Context,
        at: MachineLayout,
        scale: Double,
        dress: DeckDress = DeckDress()
    ): File {
        val size = "${(at.width * scale).toInt()}x${(at.height * scale).toInt()}"
        return File(
            context.cacheDir,
            "stage/$VERSION-${at.look.key}${dressed(at, dress)}-$size"
        ).apply {
            mkdirs()
        }
    }

    private fun kept(folder: File, name: String, paint: () -> Bitmap): Bitmap {
        val file = File(folder, name)
        return BitmapFactory.decodeFile(file.path) ?: paint().also { save(it, file) }
    }

    private fun save(bitmap: Bitmap, file: File) {
        // Under another name first: a half written picture would stay for good.
        val part = File(file.path + ".part")
        try {
            part.outputStream().use { bitmap.compress(Bitmap.CompressFormat.PNG, QUALITY, it) }
            part.renameTo(file)
        } catch (full: IOException) {
            Timber.i(full, "Could not keep a picture of the player")
            part.delete()
        }
    }

    /** Only a turntable is dressed; the plain one keeps the name its pictures always had. */
    private fun dressed(at: MachineLayout, dress: DeckDress) =
        if (at.look != AnalogLook.VINYL || dress == DeckDress()) {
            ""
        } else {
            "-${dress.finish.key}-${dress.record.key}"
        }

    private fun recipes(at: MachineLayout, s: Double, dress: DeckDress): List<Recipe> {
        val k = s * at.deckScale
        val whole = Place(0.0, 0.0, at.width, at.height)
        val key = at.play.grown(5.0)
        val art = AnalogArt
        fun deck(name: String, x: Double, y: Double, w: Double, h: Double, paint: () -> Bitmap) =
            Recipe(name, at.deck(Place(x, y, w, h)), paint)

        fun body(still: ArtPicture): Bitmap =
            bitmap(AnalogMachine(at, s, finish = dress.finish).draw(playing = false)).also {
                Canvas(it).draw(still, at.deck(still.place), s)
            }

        val play =
            Recipe(PLAY, key) {
                bitmap(AnalogMachine(at, s, key, dress.finish).draw(playing = true))
            }
        return when (at.look) {
            AnalogLook.VINYL -> listOf(
                Recipe(BODY, whole) { body(art.platter(k, dress.record)) },
                play,
                deck(TURN, 19.0, 19.0, 212.0, 212.0) { bitmap(art.recordTurning(k)) },
                deck(SHADOW, 231.0, -3.0, 52.0, 220.0) { bitmap(art.armShadow(k)) },
                deck(ARM, 235.0, 1.0, 44.0, 212.0) { bitmap(art.arm(k)) }
            )

            AnalogLook.CD -> {
                val lid = at.deck(Place(20.0, 0.0, 250.0, 250.0))
                listOf(
                    Recipe(BODY, whole) { body(art.cdWell(k)) },
                    play,
                    deck(TURN, 39.0, 19.0, 212.0, 212.0) { bitmap(art.cdTurning(k)) },
                    deck(HUB, 123.0, 103.0, 44.0, 44.0) { bitmap(art.cdHub(k)) },
                    Recipe(GLASS, lid) { bitmap(AnalogMachine(at, s, lid).drawGlass()) }
                )
            }

            AnalogLook.CASSETTE -> listOf(
                Recipe(BODY, whole) { body(art.cassetteInside(k)) },
                play,
                deck(PACK, -47.0, -47.0, 94.0, 94.0) { bitmap(art.tapePack(k)) },
                deck(SHELL, 0.0, 0.0, 290.0, 250.0) { shell(k) },
                deck(HUB, -22.0, -22.0, 44.0, 44.0) { bitmap(art.reelHub(k)) },
                Recipe(GLASS, at.door) { bitmap(AnalogMachine(at, s, at.door).drawGlass()) }
            )
        }
    }

    /** The light on the window lies under the shell's edge. */
    private fun shell(k: Double, colour: Int? = null): Bitmap {
        val shell = AnalogArt.cassetteShell(k, colour)
        val glass = AnalogArt.cassetteGlass(k)
        val all = Bitmap.createBitmap(shell.width, shell.height, Bitmap.Config.ARGB_8888)
        Canvas(all).draw(glass, glass.place, k)
        Canvas(all).draw(shell, shell.place, k)
        return all
    }

    private fun Canvas.draw(picture: ArtPicture, place: Place, scale: Double) {
        val to = RectF(
            (place.x * scale).toFloat(),
            (place.y * scale).toFloat(),
            (place.right * scale).toFloat(),
            (place.bottom * scale).toFloat()
        )
        drawBitmap(bitmap(picture), null, to, Paint(Paint.FILTER_BITMAP_FLAG))
    }

    /** Android keeps the pixels as red, green, blue, alpha in memory, premultiplied as here. */
    fun bitmap(picture: ArtPicture): Bitmap {
        val pixels = IntArray(picture.argb.size) {
            val p = picture.argb[it]
            (p and 0xFF00FF00.toInt()) or ((p and 0xFF) shl 16) or ((p shr 16) and 0xFF)
        }
        return Bitmap.createBitmap(picture.width, picture.height, Bitmap.Config.ARGB_8888)
            .apply { copyPixelsFromBuffer(IntBuffer.wrap(pixels)) }
    }
}
