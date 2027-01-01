/*
 * EmbeddedLyrics.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.lyrics

import java.nio.charset.Charset

/**
 * Decodes lyrics frames of ID3v2 tags: USLT (unsynchronised) and SYLT (synchronised, in
 * milliseconds). Pure byte work, so it can be tested without a media file.
 */
object EmbeddedLyrics {
    private const val ENC_UTF16_BOM = 1
    private const val ENC_UTF16_BE = 2
    private const val ENC_UTF8 = 3
    private const val SYLT_MILLIS = 2
    private const val LANG_LENGTH = 3

    // SYLT: encoding, language, time stamp format, content type, then the descriptor.
    private const val SYLT_FORMAT_INDEX = 1 + LANG_LENGTH
    private const val SYLT_DESCRIPTOR_INDEX = SYLT_FORMAT_INDEX + 2
    private const val TIME_BYTES = 4
    private const val BYTE_MASK = 0xFFL
    private val BOM_LE = byteArrayOf(0xFF.toByte(), 0xFE.toByte())

    fun fromUslt(data: ByteArray): LyricsDoc? {
        if (data.size < 1 + LANG_LENGTH) return null
        val encoding = data[0].toInt()
        val pos = skipTerminated(data, 1 + LANG_LENGTH, encoding) ?: return null
        val text = String(data, pos, data.size - pos, charset(encoding, data, pos))
            .trim('\u0000', '﻿')
        // Some taggers store LRC text in USLT.
        return LrcParser.parse(text).takeUnless { it.isEmpty }
    }

    fun fromSylt(data: ByteArray): LyricsDoc? {
        if (data.size < SYLT_DESCRIPTOR_INDEX) return null
        val encoding = data[0].toInt()
        if (data[SYLT_FORMAT_INDEX].toInt() != SYLT_MILLIS) return null
        val start = skipTerminated(data, SYLT_DESCRIPTOR_INDEX, encoding) ?: return null
        val lines = ArrayList<LyricLine>()
        var entry = syltEntry(data, start, encoding)
        while (entry != null) {
            lines += entry.first
            entry = syltEntry(data, entry.second, encoding)
        }
        return LyricsDoc(lines.sortedBy { it.timeMs }, synced = true).takeUnless { it.isEmpty }
    }

    /** One SYLT entry (text, then a 4-byte time) at [from], and where the next one starts. */
    private fun syltEntry(data: ByteArray, from: Int, encoding: Int): Pair<LyricLine, Int>? {
        val wide = isWide(encoding)
        val end = findTerminator(data, from, wide) ?: return null
        val text = String(data, from, end - from, charset(encoding, data, from))
            .trim('﻿').trim('\n', '\r')
        val timePos = end + if (wide) 2 else 1
        if (timePos + TIME_BYTES > data.size) return null
        val time = (0 until TIME_BYTES).fold(0L) { acc, i ->
            (acc shl Byte.SIZE_BITS) or (data[timePos + i].toLong() and BYTE_MASK)
        }
        return LyricLine(time, text) to timePos + TIME_BYTES
    }

    private fun isWide(encoding: Int) = encoding == ENC_UTF16_BOM || encoding == ENC_UTF16_BE

    private fun skipTerminated(data: ByteArray, from: Int, encoding: Int): Int? {
        val wide = isWide(encoding)
        val end = findTerminator(data, from, wide) ?: return null
        return end + if (wide) 2 else 1
    }

    private fun findTerminator(data: ByteArray, from: Int, wide: Boolean): Int? {
        var i = from
        if (wide) {
            while (i + 1 < data.size) {
                if (data[i].toInt() == 0 && data[i + 1].toInt() == 0) return i
                i += 2
            }
        } else {
            while (i < data.size) {
                if (data[i].toInt() == 0) return i
                i++
            }
        }
        return null
    }

    private fun charset(encoding: Int, data: ByteArray, pos: Int): Charset = when (encoding) {
        ENC_UTF16_BOM -> {
            // Without a BOM assume big endian, as the ID3 specification says.
            if (pos + 1 < data.size && data[pos] == BOM_LE[0] && data[pos + 1] == BOM_LE[1]) {
                Charsets.UTF_16LE
            } else {
                Charsets.UTF_16BE
            }
        }

        ENC_UTF16_BE -> Charsets.UTF_16BE

        ENC_UTF8 -> Charsets.UTF_8

        else -> Charsets.ISO_8859_1
    }
}
