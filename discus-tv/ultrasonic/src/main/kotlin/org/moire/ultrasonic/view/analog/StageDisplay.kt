/*
 * StageDisplay.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view.analog

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Shader
import android.graphics.Typeface
import android.text.TextPaint
import android.text.TextUtils
import android.text.format.DateFormat
import android.view.MotionEvent
import android.view.View
import androidx.core.graphics.ColorUtils
import java.util.Date
import kotlin.math.abs
import org.moire.ultrasonic.lyrics.LyricsDoc
import org.moire.ultrasonic.lyrics.syllables
import org.moire.ultrasonic.util.FormatUtil

/** What the display says about the song. Empty parts are left out. */
data class StageInfo(
    val title: String = "",
    val artist: String = "",
    val album: String = "",
    val quality: String = "",
    val next: String = "",
    val place: String = ""
)

/** How a display looks: its two colours, a glow around the letters, and how large they are. */
class DisplayStyle(val bright: Int, val dim: Int, val glow: Boolean, val zoom: Float)

/**
 * The machine's display, or the text beside the cover: the time, the song, how far it is, and
 * its lyrics in the room that is left. [unit]: pixels per unit of the drawing. The [brief] one
 * is for the car: large, and nothing to read at length.
 */
@SuppressLint("ViewConstructor") // only made in code
@Suppress("MagicNumber") // a drawing
class StageDisplay(
    context: Context,
    unit: Float,
    private val style: DisplayStyle,
    private val brief: Boolean,
    private val largeClock: Boolean
) : View(context) {
    private val u = unit * style.zoom
    private val text = TextPaint(Paint.ANTI_ALIAS_FLAG)
    private val line = Paint(Paint.ANTI_ALIAS_FLAG)
    private val medium = Typeface.create("sans-serif-medium", Typeface.NORMAL)
    private var bar = 0f
    private var scrubbed: Float? = null

    var showClock = true
    var richLyrics = false
    var accentColor = 0
    var info = StageInfo()
        set(value) {
            field = value
            describe()
            invalidate()
        }
    var words: LyricsDoc = LyricsDoc.EMPTY
        set(value) {
            field = value
            invalidate()
        }
    var positionMs = 0L
        private set
    private var durationMs = 0L

    /** Hears where a finger put the song, from 0 to 1. */
    var onSeek: ((Float) -> Unit)? = null

    fun at(positionMs: Long, durationMs: Long) {
        this.positionMs = positionMs
        this.durationMs = durationMs
        invalidate()
    }

    private fun describe() {
        contentDescription = listOf(info.title, info.artist, info.album)
            .filter(String::isNotEmpty).joinToString(", ")
    }

    private fun write(
        canvas: Canvas,
        what: String,
        y: Float,
        size: Float,
        bright: Boolean = false,
        bold: Boolean = false,
        end: Boolean = false,
        room: Float = width.toFloat()
    ) {
        if (what.isEmpty()) return
        text.textSize = size * u
        text.typeface = if (bold) medium else Typeface.DEFAULT
        text.color = if (bright) style.bright else style.dim
        if (style.glow) text.setShadowLayer(size * u * 0.35f, 0f, 0f, text.color and GLOW)
        val shown = TextUtils.ellipsize(what, text, room, TextUtils.TruncateAt.END).toString()
        val x = if (end) width - text.measureText(shown) else 0f
        canvas.drawText(shown, x, y, text)
    }

    override fun onDraw(canvas: Canvas) {
        bar = drawSong(canvas, drawTop(canvas))
        drawBar(canvas, bar)
        if (!brief) drawRest(canvas, bar + 14.5f * u)
    }

    /** The time and the sound quality; gives the foot of what it drew, as the next one does. */
    private fun drawTop(canvas: Canvas): Float {
        val clock = if (showClock) DateFormat.getTimeFormat(context).format(Date()) else ""
        if (clock.isEmpty() && info.quality.isEmpty()) return 0f
        var size = when {
            brief -> 52f
            largeClock -> 38f
            else -> 12f
        }
        // A large clock makes way for the quality beside it.
        if (!brief && clock.isNotEmpty() && info.quality.isNotEmpty()) {
            text.typeface = medium
            text.textSize = size * u
            val wide = text.measureText(clock)
            text.textSize = 9.5f * u
            val room = width - text.measureText(info.quality) - 8 * u
            if (wide > room) size *= room / wide
        }
        val y = (if (clock.isEmpty()) 12f else size * 1.02f) * u
        write(canvas, clock, y, size, bright = brief || largeClock, bold = true)
        if (!brief) write(canvas, info.quality, y, 9.5f, end = true)
        return y
    }

    private fun drawSong(canvas: Canvas, top: Float): Float {
        var y = top
        val titleSize = if (brief) 24f else 18f
        y += (titleSize + if (largeClock || brief) 8f else 3.5f) * u
        write(canvas, info.title, y, titleSize, bright = true, bold = true)
        y += (if (brief) 19f else 14.5f) * u
        write(canvas, info.artist, y, if (brief) 17f else 12.5f, bright = true)
        // On a low display the row at the foot needs that room.
        val fits = height > ALBUM_ROOM * u || (info.next.isEmpty() && info.place.isEmpty())
        if (info.album.isNotEmpty() && !brief && fits) {
            y += 13f * u
            write(canvas, info.album, y, 10.5f)
        }
        return y + (if (brief) 14f else 9f) * u
    }

    /** How far the song is, what comes next, and the lyrics between them. */
    private fun drawRest(canvas: Canvas, y: Float) {
        val shown = scrubbed?.let { (it * durationMs).toLong() } ?: positionMs
        write(canvas, time(shown), y, 10.5f)
        val left = "-" + time((durationMs - shown).coerceAtLeast(0))
        if (durationMs > 0) write(canvas, left, y, 10.5f, end = true)
        var bottom = height.toFloat()
        if (info.next.isNotEmpty() || info.place.isNotEmpty()) {
            bottom -= 7f * u
            text.textSize = 10.5f * u
            val beside = width - text.measureText(info.place) - 8 * u
            write(canvas, info.next, bottom, 10.5f, room = beside)
            write(canvas, info.place, bottom, 10.5f, end = true)
            bottom -= 12f * u
        }
        drawWords(canvas, y + 5 * u, bottom)
    }

    private fun drawBar(canvas: Canvas, y: Float) {
        val high = (if (brief) 5f else 3f) * u
        val part = scrubbed
            ?: if (durationMs > 0) (positionMs.toFloat() / durationMs).coerceIn(0f, 1f) else 0f
        line.color = style.dim and FAINT
        canvas.drawRoundRect(0f, y, width.toFloat(), y + high, high / 2, high / 2, line)
        line.color = style.bright
        canvas.drawRoundRect(0f, y, width * part, y + high, high / 2, high / 2, line)
        if (scrubbed != null) canvas.drawCircle(width * part, y + high / 2, high * 2, line)
    }

    /** The line that is sung with as many around it as there is room for. */
    private fun drawWords(canvas: Canvas, top: Float, bottom: Float) {
        val high = ROW * u
        val rows = ((bottom - top) / high).toInt()
        if (rows < 1 || words.isEmpty) return
        val now = words.lineIndexAt(positionMs)
        val first = when {
            rows < 3 -> now.coerceAtLeast(0)
            rows < 6 -> (now - 1).coerceAtLeast(0)
            else -> (now - 2).coerceAtLeast(0)
        }
        val used = minOf(rows, words.lines.size - first)
        var y = top + (bottom - top - used * high) / 2 + high * 0.7f
        for (i in first until first + used) {
            val sung = i == now
            if (richLyrics) {
                drawRichWordLine(canvas, i, sung, now, y)
            } else {
                text.alpha = 255
                write(canvas, words.lines[i].text, y, 10.5f, sung, sung)
            }
            y += high
        }
    }

    private fun drawRichWordLine(
        canvas: Canvas,
        index: Int,
        sung: Boolean,
        now: Int,
        y: Float
    ) {
        val lineText = words.lines[index].text
        if (lineText.isEmpty()) return
        val away = if (now >= 0) abs(index - now) else 1
        val alpha = when {
            sung -> 255
            away == 1 -> 180
            else -> 110
        }
        val size = if (sung) 12.8f else 10.5f
        val liftY = if (sung) y - 1.6f * u else y
        val accent = if (accentColor != 0) accentColor else style.bright
        if (!sung) {
            text.shader = null
            text.clearShadowLayer()
            text.textSize = size * u
            text.typeface = Typeface.DEFAULT
            text.color = ColorUtils.setAlphaComponent(style.dim, alpha)
            val shown = TextUtils.ellipsize(
                lineText,
                text,
                width.toFloat(),
                TextUtils.TruncateAt.END
            ).toString()
            canvas.drawText(shown, 0f, liftY, text)
            return
        }
        text.textSize = size * u
        text.typeface = medium
        val shown = TextUtils.ellipsize(
            lineText,
            text,
            width.toFloat(),
            TextUtils.TruncateAt.END
        ).toString()
        val nextStart = words.lines.getOrNull(index + 1)?.timeMs
        val syllables = words.lines[index].syllables(nextStart)
        val totalChars = shown.length.coerceAtLeast(1)
        var sungChars = 0f
        for (syllable in syllables) {
            if (syllable.start >= totalChars) break
            val span = (minOf(syllable.end, totalChars) - syllable.start).coerceAtLeast(0)
            sungChars += span * syllable.progress(positionMs)
        }
        val totalWidth = text.measureText(shown).coerceAtLeast(1f)
        val edge = (sungChars / totalChars).coerceIn(0f, 1f) * totalWidth
        val feather = (text.textSize * 0.45f).coerceAtLeast(1f)
        text.color = ColorUtils.setAlphaComponent(style.bright, 165)
        text.shader = null
        text.clearShadowLayer()
        canvas.drawText(shown, 0f, liftY, text)
        if (edge > 0f) {
            text.color = accent
            text.setShadowLayer(4f * u, 0f, 0f, ColorUtils.setAlphaComponent(accent, 0x70))
            text.shader = LinearGradient(
                (edge - feather).coerceAtLeast(0f),
                0f,
                edge,
                0f,
                accent,
                ColorUtils.setAlphaComponent(accent, 0),
                Shader.TileMode.CLAMP
            )
            canvas.drawText(shown, 0f, liftY, text)
            text.shader = null
            text.clearShadowLayer()
        }
    }

    private fun time(ms: Long): String = FormatUtil.formatTotalDuration(ms, true).orEmpty()

    @SuppressLint("ClickableViewAccessibility") // the player itself has a bar for those
    override fun onTouchEvent(event: MotionEvent): Boolean {
        val seek = onSeek ?: return false
        val part = (event.x / width).coerceIn(0f, 1f)
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                if (event.y < bar - REACH * u || event.y > bar + REACH * u) return false
                parent.requestDisallowInterceptTouchEvent(true)
                scrubbed = part
            }

            MotionEvent.ACTION_MOVE -> scrubbed = part

            MotionEvent.ACTION_UP -> {
                scrubbed = null
                positionMs = (part * durationMs).toLong()
                seek(part)
            }

            else -> scrubbed = null
        }
        invalidate()
        return true
    }

    private companion object {
        const val ROW = 15f
        const val ALBUM_ROOM = 106
        const val REACH = 15f
        const val GLOW = 0x73FFFFFF
        const val FAINT = 0x66FFFFFF
    }
}
