/*
 * DeckDress.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view.analog

import org.moire.ultrasonic.R

/** The turntable's plinth, with Disctop's names and colours. [grain]: how much wood shows. */
@Suppress("MagicNumber") // colours
enum class DeckFinish(
    val key: String,
    val label: Int,
    val dark: Int,
    val light: Int,
    val grain: Double
) {
    WALNUT("walnut", R.string.finish_walnut, 0x33200F, 0x7A5231, 1.0),
    OAK("oak", R.string.finish_oak, 0x8A6238, 0xD2A96F, 1.0),
    BLACK("black", R.string.finish_black, 0x0B0B0D, 0x3A3A40, 0.0),
    WHITE("white", R.string.finish_white, 0xBDBAB3, 0xF4F2EC, 0.0),
    SILVER("silver", R.string.finish_silver, 0x84878E, 0xDADDE2, 0.0);

    companion object {
        fun parse(key: String?) = entries.firstOrNull { it.key == key } ?: WALNUT
    }
}

/** The vinyl: its colour in shade, and where the light lies on it. */
@Suppress("MagicNumber") // colours
enum class RecordColour(val key: String, val label: Int, val dark: Int, val light: Int) {
    BLACK("black", R.string.record_black, 0x060607, 0xC9D2E0),
    RED("red", R.string.record_red, 0x6E1014, 0xFF9C93),
    BLUE("blue", R.string.record_blue, 0x10275C, 0x9FC0FF),
    GREEN("green", R.string.record_green, 0x0E4527, 0x9CE6B8),
    AMBER("amber", R.string.record_amber, 0x7A4A0C, 0xFFD98C),
    IVORY("ivory", R.string.record_ivory, 0xC9C4B8, 0xFFFFFF);

    companion object {
        fun parse(key: String?) = entries.firstOrNull { it.key == key } ?: BLACK
    }
}

/** What a turntable is dressed in. */
data class DeckDress(
    val finish: DeckFinish = DeckFinish.WALNUT,
    val record: RecordColour = RecordColour.BLACK
)
