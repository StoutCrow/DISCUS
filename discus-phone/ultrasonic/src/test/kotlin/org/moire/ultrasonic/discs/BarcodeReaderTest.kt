/*
 * BarcodeReaderTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import kotlin.math.roundToInt
import kotlin.random.Random
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class BarcodeReaderTest {
    private val codes = listOf("4006381333931", "0075992739429", "9780201379624", "5901234123457")

    /** The bars as printed: 95 modules, true for a bar. Written apart from the reader's tables. */
    private fun bars(code: String): List<Boolean> {
        val left = listOf(
            "0001101", "0011001", "0010011", "0111101", "0100011",
            "0110001", "0101111", "0111011", "0110111", "0001011"
        )
        val sets = listOf(
            "LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG",
            "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"
        )
        fun flip(digit: String) = digit.map { if (it == '0') '1' else '0' }.joinToString("")
        val digits = code.map { it.digitToInt() }
        val first = digits.subList(1, 7).mapIndexed { place, digit ->
            if (sets[digits[0]][place] == 'L') left[digit] else flip(left[digit]).reversed()
        }
        val second = digits.drop(7).map { flip(left[it]) }
        return ("101" + first.joinToString("") + "01010" + second.joinToString("") + "101")
            .map { it == '1' }
    }

    /** A line across the code, as a camera sees it: soft edges, uneven light and noise. */
    private fun line(code: String, module: Float, noise: Int = 0, blur: Int = 0): IntArray {
        val bars = bars(code)
        val margin = (module * 12).roundToInt()
        val width = margin * 2 + (module * bars.size).roundToInt()
        val sharp = IntArray(width) { x ->
            val at = ((x + 0.5f - margin) / module).toInt()
            if (x >= margin && bars.getOrElse(at) { false }) 50 else 190
        }
        val random = Random(1)
        return IntArray(width) { x ->
            val near = (x - blur..x + blur).map { sharp[it.coerceIn(0, width - 1)] }
            val shade = x * 40 / width
            near.average().toInt() - shade + if (noise > 0) random.nextInt(-noise, noise) else 0
        }
    }

    // Two pixels to the thinnest bar is the least: a code over a sixth of the picture.
    @Test
    fun `reads codes of every size the camera gives`() {
        codes.forEach { code ->
            listOf(2f, 2.7f, 4f, 7.3f).forEach { module ->
                assertEquals("$code at $module", code, BarcodeReader.readLine(line(code, module)))
            }
        }
    }

    @Test
    fun `reads through noise and soft edges, and upside down`() {
        codes.forEach { code ->
            val light = line(code, 4f, noise = 10, blur = 1)
            assertEquals(code, BarcodeReader.readLine(light))
            assertEquals(code, BarcodeReader.readLine(light.reversedArray()))
        }
    }

    @Test
    fun `finds the code in a picture held either way`() {
        val light = line(codes[0], 3f)
        val size = light.size
        val across = ByteArray(size * size) { light[it % size].toByte() }
        val along = ByteArray(size * size) { light[it / size].toByte() }
        assertEquals(codes[0], BarcodeReader.read(GreyPicture(across, size, size)))
        assertEquals(codes[0], BarcodeReader.read(GreyPicture(along, size, size)))
    }

    @Test
    fun `nothing is read from noise, a plain wall or half a code`() {
        val random = Random(2)
        repeat(500) {
            assertNull(BarcodeReader.readLine(IntArray(1280) { random.nextInt(256) }))
        }
        assertNull(BarcodeReader.readLine(IntArray(1280) { 128 }))
        val light = line(codes[0], 3f)
        assertNull(BarcodeReader.readLine(light.copyOf(light.size / 2)))
    }

    @Test
    fun `a typed number is checked by its last digit`() {
        assertTrue(BarcodeReader.isValid("4006381333931"))
        assertTrue(BarcodeReader.isValid("075992739429"))
        assertFalse(BarcodeReader.isValid("4006381333932"))
        assertFalse(BarcodeReader.isValid("400638133393"))
        assertFalse(BarcodeReader.isValid(""))
    }
}
