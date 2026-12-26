/*
 * BarcodeReader.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import kotlin.math.abs

/** A picture in shades of grey, as the camera gives it: [stride] bytes from line to line. */
class GreyPicture(
    private val bytes: ByteArray,
    val width: Int,
    val height: Int,
    private val stride: Int = width
) {
    private fun at(x: Int, y: Int) = bytes[y * stride + x].toInt() and BYTE

    fun row(y: Int) = IntArray(width) { at(it, y) }

    fun column(x: Int) = IntArray(height) { at(x, it) }

    private companion object {
        const val BYTE = 0xFF
    }
}

/**
 * Reads the barcode on a record, CD or tape: EAN-13, and UPC-A, which is the same with a zero in
 * front. Looks along a few lines of the picture both ways, so the phone can be held as one likes.
 */
object BarcodeReader {
    private const val LINES = 15
    private const val DIGITS = 13
    private val LENGTHS = listOf(8, 12, DIGITS)
    private const val WEIGHT = 3
    private const val HALF = 6
    private const val MODULES = 95
    private const val DIGIT_MODULES = 7
    private const val DIGIT_RUNS = 4
    private const val GUARD = 3
    private const val MIDDLE = 5
    private const val RUNS = GUARD + HALF * DIGIT_RUNS + MIDDLE + HALF * DIGIT_RUNS + GUARD
    private const val QUIET = 4

    /** How far a bar may be from its width, and all four of a digit together, in modules. */
    private const val OFF_ONE = 0.75f
    private const val OFF_ALL = 1.6f

    /** Part of the line that the light is averaged over, and how much must change to count. */
    private const val WINDOW = 6
    private const val SURE = 0.1f
    private const val LEAST_CONTRAST = 40

    // The widths of the bars and gaps of each digit; the other half of the set is these reversed.
    private val WIDTHS = listOf(
        "3211", "2221", "2122", "1411", "1132", "1231", "1114", "1312", "1213", "3112"
    ).map { digit -> digit.map { it.digitToInt() }.toIntArray() }
    private val REVERSED = WIDTHS.map { it.reversedArray() }

    // Which of the first six digits are reversed says what the very first digit is.
    private val FIRST = listOf(
        "......", "..x.xx", "..xx.x", "..xxx.", ".x..xx",
        ".xx..x", ".xxx..", ".x.x.x", ".x.xx.", ".xx.x."
    )

    /** The 13 digits, or null when no line shows a whole barcode. */
    fun read(picture: GreyPicture): String? = (1..LINES).firstNotNullOfOrNull { line ->
        readLine(picture.row(picture.height * line / (LINES + 1)))
            ?: readLine(picture.column(picture.width * line / (LINES + 1)))
    }

    fun readLine(light: IntArray): String? {
        val runs = runs(light)
        return search(runs) ?: search(runs.reversedArray())
    }

    /** Whether the last digit fits the others; for a typed number too, of 8, 12 or 13 digits. */
    fun isValid(code: String): Boolean {
        if (code.length !in LENGTHS || code.any { it !in '0'..'9' }) return false
        val sum = code.reversed().mapIndexed { place, digit ->
            digit.digitToInt() * if (place % 2 == 0) 1 else WEIGHT
        }.sum()
        return sum % 10 == 0
    }

    /**
     * How long it stays light and dark by turns, beginning and ending light. A change counts only
     * once it is clear, which moves every edge the same way and so leaves the widths alone.
     */
    private fun runs(light: IntArray): IntArray {
        val contrast = light.max() - light.min()
        if (contrast < LEAST_CONTRAST) return IntArray(0)
        val sure = contrast * SURE
        val half = light.size / WINDOW / 2
        val sums = light.runningFold(0, Int::plus)
        val runs = ArrayList<Int>()
        var dark = false
        var since = 0
        light.forEachIndexed { x, value ->
            val from = maxOf(0, x - half)
            val to = minOf(light.size, x + half + 1)
            val difference = value - (sums[to] - sums[from]) / (to - from).toFloat()
            if (if (dark) difference > sure else difference < -sure) {
                runs += x - since
                since = x
                dark = !dark
            }
        }
        runs += light.size - since
        if (dark) runs += 0
        return runs.toIntArray()
    }

    private fun search(runs: IntArray): String? {
        // Every other run is a bar.
        for (start in 1..runs.size - RUNS - 1 step 2) {
            val module = (start until start + RUNS).sumOf { runs[it] } / MODULES.toFloat()
            val quiet = minOf(runs[start - 1], runs[start + RUNS])
            if (module < 1 || quiet < QUIET * module || !areGuards(runs, start, module)) continue
            decode(runs, start)?.let { return it }
        }
        return null
    }

    /** The bars and gaps at both ends and in the middle are all of the least width. */
    private fun areGuards(runs: IntArray, start: Int, module: Float): Boolean {
        val middle = start + GUARD + HALF * DIGIT_RUNS
        val places = (start until start + GUARD) + (middle until middle + MIDDLE) +
            (start + RUNS - GUARD until start + RUNS)
        return places.all { abs(runs[it] / module - 1) <= OFF_ONE }
    }

    private fun decode(runs: IntArray, start: Int): String? {
        val reversed = StringBuilder()
        val digits = StringBuilder()
        repeat(HALF) { place ->
            val at = start + GUARD + place * DIGIT_RUNS
            val found = digit(runs, at, WIDTHS + REVERSED) ?: return null
            reversed.append(if (found < WIDTHS.size) '.' else 'x')
            digits.append(found % WIDTHS.size)
        }
        val second = start + GUARD + HALF * DIGIT_RUNS + MIDDLE
        repeat(HALF) { place ->
            digits.append(digit(runs, second + place * DIGIT_RUNS, WIDTHS) ?: return null)
        }
        val first = FIRST.indexOf(reversed.toString())
        return "$first$digits".takeIf { first >= 0 && isValid(it) }
    }

    private fun digit(runs: IntArray, at: Int, widths: List<IntArray>): Int? {
        val all = (at until at + DIGIT_RUNS).sumOf { runs[it] }
        if (all == 0) return null
        val scale = DIGIT_MODULES / all.toFloat()
        val off = widths.map { digit ->
            val each = digit.mapIndexed { place, width -> abs(runs[at + place] * scale - width) }
            if (each.max() > OFF_ONE) Float.MAX_VALUE else each.sum()
        }
        val best = off.indices.minBy { off[it] }
        return best.takeIf { off[it] < OFF_ALL }
    }
}
