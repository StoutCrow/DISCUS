/*
 * StageView.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.view.analog

import android.animation.Animator
import android.animation.AnimatorListenerAdapter
import android.animation.ValueAnimator
import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapShader
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RadialGradient
import android.graphics.Shader
import android.graphics.SweepGradient
import android.graphics.Typeface
import android.graphics.drawable.Drawable
import android.text.TextPaint
import android.text.TextUtils
import android.view.View
import android.view.ViewGroup
import android.view.animation.AccelerateInterpolator
import android.view.animation.DecelerateInterpolator
import android.view.animation.PathInterpolator
import android.widget.ImageView
import androidx.appcompat.content.res.AppCompatResources
import androidx.core.view.isInvisible
import androidx.core.view.isVisible
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.service.PlayingTape
import org.moire.ultrasonic.service.SoundLevels
import org.moire.ultrasonic.util.UiMode
import org.moire.ultrasonic.util.UiModes
import org.moire.ultrasonic.view.DiscSpin

/**
 * What is to be shown: the machine of [look], or the cover without one. [full]: over the whole
 * screen. [brief]: in the car, only the time and the song. [bare]: a cover whose keys are
 * elsewhere.
 */
data class StageWish(
    val look: AnalogLook?,
    val full: Boolean,
    val brief: Boolean = false,
    val bare: Boolean = false
)

/** The room for it in units of the drawing, and how many pixels each unit has. */
class StageRoom(val size: Place, val unit: Double)

enum class StageKey(val label: Int) {
    ANALOG(R.string.stage_analog),
    VINYL(R.string.car_look_vinyl),
    CD(R.string.car_look_cd),
    CASSETTE(R.string.car_look_cassette),
    PREVIOUS(R.string.buttons_previous),
    PLAY(R.string.buttons_play),
    NEXT(R.string.buttons_next),
    HEART(R.string.download_menu_star),
    SHUFFLE(R.string.download_menu_shuffle),
    REPEAT(R.string.stage_repeat),
    QUEUE(R.string.stage_queue),
    MORE(R.string.stage_more),
    FULL(R.string.stage_full)
}

/** A key that answers a finger; the machine's picture has its body already. */
@SuppressLint("ViewConstructor") // only made in code
@Suppress("MagicNumber")
private class KeyView(context: Context, key: StageKey, private val u: Float) : View(context) {
    private val shade = Paint(Paint.ANTI_ALIAS_FLAG)
    private val text = TextPaint(Paint.ANTI_ALIAS_FLAG).apply {
        typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
        textAlign = Paint.Align.CENTER
    }
    var icon: Drawable? = null
        set(value) {
            field = value
            invalidate()
        }
    var word: String? = null
    var wordSize = 8.6f

    /** How far the word's foot is from the key's. */
    var wordFoot = 8.5f

    /** A body for keys that lie on nothing. */
    var body = 0

    init {
        isClickable = true
        contentDescription = context.getString(key.label)
    }

    fun ink(colour: Int) {
        text.color = colour
        icon?.setTint(colour)
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        val round = 5 * u
        shade.color = if (isPressed) PRESSED else body
        canvas.drawRoundRect(0f, 0f, width.toFloat(), height.toFloat(), round, round, shade)
        icon?.let {
            val half = (min(8f * u, height * 0.3f)).roundToInt()
            it.setBounds(width / 2 - half, height / 2 - half, width / 2 + half, height / 2 + half)
            it.draw(canvas)
        }
        word?.let {
            text.textSize = min(
                wordSize * u,
                wordSize * u * (width - 6 * u) / text.run {
                    textSize = wordSize * u
                    max(measureText(it), 1f)
                }
            )
            canvas.drawText(it, width / 2f, height - wordFoot * u, text)
        }
    }

    override fun drawableStateChanged() {
        super.drawableStateChanged()
        invalidate()
    }

    override fun getAccessibilityClassName(): CharSequence = "android.widget.Button"

    private companion object {
        const val PRESSED = 0x4D000000
    }
}

/**
 * The player as a machine, or as a large cover with the song's details. Everything that stands
 * still is one finished picture, so a frame only turns the record.
 */
@SuppressLint("ViewConstructor") // only made in code
@Suppress("MagicNumber", "TooManyFunctions") // a drawing
class StageView(
    context: Context,
    val wish: StageWish,
    private val machine: MachineLayout?,
    private val pictures: Map<String, StagePicture>,
    room: StageRoom,
    private val press: ((StageKey, View) -> Unit)?
) : ViewGroup(context) {
    private val size = room.size
    private val unit = room.unit
    private val places = LinkedHashMap<View, Place>()
    private val spins = mutableListOf<DiscSpin>()
    private val keys = mutableMapOf<StageKey, KeyView>()
    private val u = unit.toFloat()
    private val disc = ImageView(context).apply { scaleType = ImageView.ScaleType.FIT_XY }
    private var pressed: View? = null
    private var arms = emptyList<View>()
    private var armProgress = 0.0
    private var armLift = 1f
    private var armAnimator: ValueAnimator? = null
    private var packs = emptyList<View>()
    private var deckBounceViews = emptyList<View>()
    private var deckBounceAnimator: ValueAnimator? = null
    private var cdAnimator: ValueAnimator? = null
    private var hasShownCdCover = false
    private var cdSheen: CdSheenView? = null
    private var label: PaperLabel? = null
    private var shell: ImageView? = null
    private var tape: Pair<PlayingTape, Int>? = null
    private var needles = emptyList<View>()
    private var level = 0f
    private var moves = false
    private var playing = false
    private val round = wish.look != null || UiModes.current == UiMode.COMPLEX
    private val meter = Runnable(::moveNeedles)

    /** The switches of a cover in full screen show for a while after a touch. */
    private val hideKeys = Runnable { showKeys(false) }
    val display: StageDisplay

    init {
        setBackgroundColor(Color.BLACK)
        clipChildren = false
        clipToPadding = false
        if (round) disc.setLayerType(LAYER_TYPE_HARDWARE, null)
        val style: DisplayStyle
        val screen: Place
        if (machine == null) {
            style = DisplayStyle(0xFFF5F5F5.toInt(), 0xFFA6A6A6.toInt(), false, 1.08f)
            screen = cover()
        } else {
            style = when (machine.look) {
                AnalogLook.VINYL -> style(0xFFC877, 0xD99A4A)
                AnalogLook.CD -> style(0x8FF3FF, 0x4FB9CC)
                AnalogLook.CASSETTE -> style(0xB8FF9E, 0x6FC05A)
            }
            val p = machine.display
            screen = Place(p.x + 7, p.y + 3, p.width - 14, p.height - 5)
            deck(machine)
        }
        display = StageDisplay(context, u, style, wish.brief, machine == null)
        put(display, screen)
        if (press == null) {
            importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS
        } else {
            if (machine != null) {
                machineKeys(machine)
            } else if (!wish.bare) {
                coverKeys()
            }
        }
    }

    private fun style(bright: Int, dim: Int) =
        DisplayStyle(Color.BLACK or bright, Color.BLACK or dim, true, 1f)

    private fun <V : View> put(view: V, place: Place): V {
        places[view] = place
        addView(view)
        return view
    }

    private fun picture(name: String, dx: Double = 0.0, dy: Double = 0.0): ImageView {
        val part = pictures.getValue(name)
        val view = ImageView(context).apply {
            scaleType = ImageView.ScaleType.FIT_XY
            setImageBitmap(part.bitmap)
        }
        return put(view, part.place.copy(x = part.place.x + dx, y = part.place.y + dy))
    }

    private fun turn(view: View, turnMs: Long = RECORD_MS): DiscSpin {
        val spin = DiscSpin(turnMs, if (turnMs == RECORD_MS) SPIN_DOWN_MS else 0L) { view }
        spins += spin
        return spin
    }

    /** The cover's place, and what is left of the screen for the display. */
    private fun cover(): Place {
        val upright = size.height > size.width
        val wide = if (upright) min(222.0, size.height - 300) else size.height - 56
        val place =
            if (upright) {
                Place(
                    (size.width - wide) / 2,
                    22.0,
                    wide,
                    wide
                )
            } else {
                Place(24.0, 28.0, wide, wide)
            }
        put(disc, place)
        if (round) turn(disc)
        val foot = if (wish.bare) 8 else 72
        return if (upright) {
            Place(20.0, wide + 34, size.width - 40, size.height - wide - 34 - foot)
        } else {
            Place(wide + 48, 16.0, size.width - wide - 48 - 24, size.height - 10 - foot)
        }
    }

    private fun deck(at: MachineLayout) {
        picture(StagePictures.BODY)
        pressed = picture(StagePictures.PLAY).apply { isInvisible = true }
        val k = at.deckScale
        when (at.look) {
            AnalogLook.VINYL -> {
                val turnPlace = pictures.getValue(StagePictures.TURN).place
                put(disc, turnPlace)
                turn(disc)
                put(VinylSheenView(context), turnPlace)
                val shadow = picture(StagePictures.SHADOW, 4 * k, 5 * k)
                shadow.pivotX = (26 * k).toFloat() * u
                shadow.pivotY = (40 * k).toFloat() * u
                val arm = picture(StagePictures.ARM)
                arm.pivotX = (22 * k).toFloat() * u
                arm.pivotY = (36 * k).toFloat() * u
                arms = listOf(shadow, arm)
                updateArmPose()
            }

            AnalogLook.CD -> {
                val turnPlace = pictures.getValue(StagePictures.TURN).place
                put(disc, turnPlace)
                val spin = turn(disc)
                val sheen = put(CdSheenView(context), turnPlace)
                cdSheen = sheen
                spin.onStep = { rot -> sheen.updatePhase(-rot * 0.35f) }
                picture(StagePictures.GLASS)
            }

            AnalogLook.CASSETTE -> cassette(at)
        }
    }

    private fun cassette(at: MachineLayout) {
        val k = at.deckScale
        val reels = listOf(AnalogDecks.LEFT_X, AnalogDecks.RIGHT_X)
        val y = AnalogDecks.REEL_Y * k
        packs = reels.map { picture(StagePictures.PACK, it * k, y) }
        val shellView = picture(StagePictures.SHELL)
        shell = shellView
        val labelView = put(PaperLabel(context, (k * unit).toFloat()), at.deck(AnalogArt.PAPER))
        label = labelView
        val hubs = reels.map {
            picture(StagePictures.HUB, it * k, y).also { hub -> turn(hub, -REEL_MS) }
        }
        deckBounceViews = packs + listOf(shellView, labelView) + hubs
        picture(StagePictures.GLASS)
        needles = at.meters.map { p ->
            val (x, foot) = AnalogMachine.meterPivot(p)
            val part = p.height / 41
            val needle = View(context).apply { setBackgroundColor(NEEDLE) }
            put(needle, Place(x - 0.4, foot - 39 * part, 0.8, 27 * part)).apply {
                pivotX = 0.4f * u
                pivotY = (39 * part).toFloat() * u
                rotation = AnalogMachine.meterAngle(0.0).toFloat()
            }
        }
    }

    private fun key(key: StageKey, place: Place, set: KeyView.() -> Unit = {}) {
        val view = KeyView(context, key, u).apply(set)
        keys[key] = put(view, place)
        view.setOnClickListener { press?.invoke(key, it) }
    }

    private fun drawable(id: Int) = AppCompatResources.getDrawable(context, id)?.mutate()

    private fun ink() = if (wish.look == AnalogLook.CD) INK_LIGHT else INK_DARK

    private fun machineKeys(at: MachineLayout) {
        val power = at.power.copy(height = at.power.height + 12)
        key(StageKey.ANALOG, power) {
            word = context.getString(R.string.stage_analog).uppercase()
            wordSize = 7f
            wordFoot = 2.5f
            ink(ink())
        }
        LOOKS.forEachIndexed { i, look ->
            key(look, at.looks[i]) {
                word = context.getString(look.label).uppercase()
                ink(ink())
                isSelected = i == at.look.ordinal
            }
        }
        key(StageKey.PREVIOUS, at.previous)
        key(StageKey.PLAY, at.play)
        key(StageKey.NEXT, at.next)
        SMALL.entries.forEachIndexed { i, (small, picture) ->
            key(small, at.small[i]) {
                icon =
                    drawable(
                        if (small == StageKey.FULL &&
                            wish.full
                        ) {
                            R.drawable.stage_exit
                        } else {
                            picture
                        }
                    )
                ink(ink())
            }
        }
        if (wish.full) {
            keys[StageKey.FULL]?.contentDescription = context.getString(R.string.stage_exit)
        }
    }

    private fun coverKeys() {
        val upright = size.height > size.width
        val left = if (upright) 20.0 else size.height - 8
        val wide = (size.width - left - 20 - 12) / 4
        val y = size.height - 62
        val icons = listOf(
            StageKey.PREVIOUS to R.drawable.player_skip_previous,
            StageKey.PLAY to R.drawable.media_start,
            StageKey.NEXT to R.drawable.player_skip_next,
            StageKey.FULL to R.drawable.stage_exit
        )
        icons.forEachIndexed { i, (key, picture) ->
            key(key, Place(left + i * (wide + 4), y, wide, 48.0)) {
                body = KEY_BODY
                icon = drawable(picture)
                ink(Color.WHITE)
                isVisible = false
            }
        }
        keys[StageKey.FULL]?.contentDescription = context.getString(R.string.stage_exit)
    }

    /** After a touch on the cover in full screen. A machine always has its keys. */
    fun showKeys(on: Boolean) {
        if (machine != null) return
        keys.values.forEach { it.isVisible = on }
        removeCallbacks(hideKeys)
        if (on) postDelayed(hideKeys, KEYS_MS)
    }

    fun setMarks(heart: Boolean, shuffle: Boolean, repeat: Int) {
        keys[StageKey.HEART]?.apply {
            icon = drawable(if (heart) R.drawable.player_heart_full else R.drawable.player_heart)
            ink(if (heart) HEART else ink())
        }
        val on = if (wish.look == AnalogLook.CD) LAMP else LAMP_DARK
        keys[StageKey.SHUFFLE]?.ink(if (shuffle) on else ink())
        keys[StageKey.REPEAT]?.apply {
            icon =
                drawable(
                    if (repeat ==
                        1
                    ) {
                        R.drawable.media_repeat_one
                    } else {
                        R.drawable.media_repeat_all
                    }
                )
            ink(if (repeat != 0) on else ink())
        }
    }

    fun setPlaying(on: Boolean) {
        val changed = playing != on
        playing = on
        spins.forEach { it.playing = on }
        pressed?.isInvisible = !on
        keys[StageKey.PLAY]?.apply {
            contentDescription =
                context.getString(if (on) R.string.buttons_pause else R.string.buttons_play)
            if (machine == null) {
                icon = drawable(if (on) R.drawable.media_pause else R.drawable.media_start)
                ink(Color.WHITE)
            }
        }
        if (changed) {
            animateArmLift(lifted = !on)
            if (on) bounceDeck()
        }
        listen()
    }

    /** Whether the battery and the settings let it move. */
    fun setMoving(on: Boolean) {
        moves = on
        spins.forEach {
            it.allowed = on
            it.visible = on
        }
        listen()
    }

    fun setInfo(info: StageInfo) {
        display.info = info
        if (tape == null) {
            label?.show(info.title, info.artist, info.album.takeIf { it.isNotBlank() })
        }
    }

    /** The mixtape in the deck, and the place among its songs; null for other music. */
    suspend fun setTape(now: Pair<PlayingTape, Int>?) {
        tape = now
        val shell = shell ?: return
        val at = machine ?: return
        val colour = now?.first?.colour
        shell.setImageBitmap(
            if (colour == null) {
                pictures.getValue(StagePictures.SHELL).bitmap
            } else {
                StagePictures.shell(context, at, unit, colour)
            }
        )
        val (made, place) = now ?: return
        val side = if (made.isSideB(place)) R.string.tape_side_b else R.string.tape_side_a
        label?.show(made.name, context.getString(side), "${made.songs.size} tracks")
    }

    /** Prints the cover on what turns, once per song: a frame then turns a single picture. */
    suspend fun setCover(cover: Bitmap?) {
        if (wish.look == AnalogLook.CASSETTE) return
        val print = withContext(Dispatchers.Default) { print(cover) }
        if (wish.look == AnalogLook.CD && hasShownCdCover && ValueAnimator.areAnimatorsEnabled() &&
            disc.drawable != null
        ) {
            animateCdSwap(print)
        } else {
            disc.setImageBitmap(print)
        }
        if (wish.look == AnalogLook.CD) {
            hasShownCdCover = true
        }
    }

    private fun print(cover: Bitmap?): Bitmap {
        val under = pictures[StagePictures.TURN]?.bitmap
        val wide = under?.width ?: (places.getValue(disc).width * unit).roundToInt()
        val all = Bitmap.createBitmap(wide, wide, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(all)
        val middle = wide / 2f
        val dot = Paint(Paint.ANTI_ALIAS_FLAG)
        under?.let { canvas.drawBitmap(it, 0f, 0f, null) }
        val radius = when (wish.look) {
            AnalogLook.VINYL -> middle * 38.5f / 106
            AnalogLook.CD -> middle * 46f / 106
            else -> middle
        }
        val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
        paint.color = PLAIN
        // This canvas is in software, which cannot read a bitmap kept on the graphics chip.
        val soft = if (cover?.config == Bitmap.Config.HARDWARE) {
            cover.copy(Bitmap.Config.ARGB_8888, false)
        } else {
            cover
        }
        if (soft != null) paint.shader = shader(soft, middle, radius)
        if (round) {
            canvas.drawCircle(middle, middle, radius, paint)
        } else {
            canvas.drawRoundRect(0f, 0f, wide.toFloat(), wide.toFloat(), 8 * u, 8 * u, paint)
        }
        when (wish.look) {
            AnalogLook.CD -> {
                tape?.first?.let { drawBurnedCdrLabel(canvas, middle, radius, it.name) }
                pictures[StagePictures.HUB]?.bitmap?.let {
                    canvas.drawBitmap(it, middle - it.width / 2f, middle - it.height / 2f, null)
                }
            }

            AnalogLook.VINYL -> {
                dot.color = SPINDLE
                canvas.drawCircle(middle, middle, middle * 3f / 106, dot)
            }

            else -> if (round) {
                dot.color = Color.BLACK
                canvas.drawCircle(middle, middle, middle * 0.06f, dot)
            }
        }
        return all
    }

    /** The middle of the cover fills the circle. */
    private fun shader(cover: Bitmap, middle: Float, radius: Float) =
        BitmapShader(cover, Shader.TileMode.CLAMP, Shader.TileMode.CLAMP).apply {
            val scale = 2 * radius / min(cover.width, cover.height)
            setLocalMatrix(
                Matrix().apply {
                    setScale(scale, scale)
                    postTranslate(
                        middle - cover.width * scale / 2,
                        middle - cover.height * scale / 2
                    )
                }
            )
        }

    /** The song is [positionMs] in, or there is none if [durationMs] is unknown. */
    fun at(positionMs: Long, durationMs: Long, speed: Float) {
        spins.forEach { it.at(positionMs, speed) }
        display.at(positionMs, durationMs)
        val part = if (durationMs > 0) positionMs.toDouble() / durationMs else 0.0
        armProgress = part
        if (arms.isNotEmpty()) updateArmPose()
        if (packs.isNotEmpty()) {
            val wound = tape?.let { (made, place) -> made.part(place, positionMs) } ?: part
            val (left, right) = AnalogDecks.reels(wound)
            packs.zip(listOf(left, right)).forEach { (pack, radius) ->
                pack.scaleX = (radius / AnalogDecks.FULL).toFloat()
                pack.scaleY = pack.scaleX
            }
        }
    }

    private fun animateArmLift(lifted: Boolean) {
        if (arms.isEmpty()) return
        val target = if (lifted) 1f else 0f
        armAnimator?.cancel()
        if (!ValueAnimator.areAnimatorsEnabled()) {
            armLift = target
            updateArmPose()
            return
        }
        armAnimator = ValueAnimator.ofFloat(armLift, target).apply {
            duration = ARM_LIFT_MS
            interpolator = DecelerateInterpolator(1.8f)
            addUpdateListener {
                armLift = it.animatedValue as Float
                updateArmPose()
            }
            start()
        }
    }

    private fun updateArmPose() {
        if (arms.size < 2) return
        val groove = AnalogDecks.needleAngle(armProgress).toFloat()
        val angle = groove + armLift * PAUSE_ARM_OFFSET_DEG
        val liftScale = 1f + armLift * 0.025f
        val shadow = arms[0]
        val arm = arms[1]
        shadow.rotation = angle
        shadow.scaleX = liftScale
        shadow.scaleY = liftScale
        shadow.translationX = armLift * 2.5f * u
        shadow.translationY = armLift * 3.5f * u
        shadow.alpha = 1f - armLift * 0.18f
        arm.rotation = angle
        arm.scaleX = liftScale
        arm.scaleY = liftScale
    }

    private fun bounceDeck() {
        if (deckBounceViews.isEmpty() || !ValueAnimator.areAnimatorsEnabled()) return
        deckBounceAnimator?.cancel()
        val dip = 2.0f * u
        deckBounceAnimator = ValueAnimator.ofFloat(0f, 1f).apply {
            duration = DECK_BOUNCE_MS
            interpolator = DecelerateInterpolator(1.6f)
            addUpdateListener { anim ->
                val t = anim.animatedValue as Float
                // Quick press down, smooth settle back up.
                val offset = if (t < 0.35f) dip * (t / 0.35f) else dip * (1f - (t - 0.35f) / 0.65f)
                deckBounceViews.forEach { it.translationY = offset }
            }
            addListener(object : AnimatorListenerAdapter() {
                override fun onAnimationEnd(animation: Animator) {
                    deckBounceViews.forEach { it.translationY = 0f }
                }

                override fun onAnimationCancel(animation: Animator) {
                    deckBounceViews.forEach { it.translationY = 0f }
                }
            })
            start()
        }
    }

    private fun animateCdSwap(nextPrint: Bitmap) {
        cdAnimator?.cancel()
        val slideOutX = -32f * u
        disc.setLayerType(LAYER_TYPE_HARDWARE, null)
        cdAnimator = ValueAnimator.ofFloat(0f, 1f).apply {
            duration = CD_OUT_MS
            interpolator = AccelerateInterpolator(1.4f)
            addUpdateListener { anim ->
                val t = anim.animatedValue as Float
                disc.translationX = slideOutX * t
                disc.alpha = 1f - 0.85f * t
                val s = 1f - 0.06f * t
                disc.scaleX = s
                disc.scaleY = s
            }
            addListener(object : AnimatorListenerAdapter() {
                private var cancelled = false

                override fun onAnimationCancel(animation: Animator) {
                    cancelled = true
                    disc.translationX = 0f
                    disc.alpha = 1f
                    disc.scaleX = 1f
                    disc.scaleY = 1f
                    disc.setImageBitmap(nextPrint)
                }

                override fun onAnimationEnd(animation: Animator) {
                    if (cancelled) return
                    disc.setImageBitmap(nextPrint)
                    animateCdSlideIn()
                }
            })
            start()
        }
    }

    private fun animateCdSlideIn() {
        cdAnimator?.cancel()
        val startX = 36f * u
        disc.setLayerType(LAYER_TYPE_HARDWARE, null)
        cdAnimator = ValueAnimator.ofFloat(0f, 1f).apply {
            duration = CD_SWAP_MS
            interpolator = PathInterpolator(0.22f, 1f, 0.36f, 1f)
            addUpdateListener { anim ->
                val t = anim.animatedValue as Float
                disc.translationX = startX * (1f - t)
                disc.alpha = 0.25f + 0.75f * t
                val s = 0.94f + 0.06f * t
                disc.scaleX = s
                disc.scaleY = s
            }
            addListener(object : AnimatorListenerAdapter() {
                override fun onAnimationEnd(animation: Animator) {
                    disc.translationX = 0f
                    disc.alpha = 1f
                    disc.scaleX = 1f
                    disc.scaleY = 1f
                }

                override fun onAnimationCancel(animation: Animator) {
                    disc.translationX = 0f
                    disc.alpha = 1f
                    disc.scaleX = 1f
                    disc.scaleY = 1f
                }
            })
            start()
        }
    }

    private fun drawBurnedCdrLabel(canvas: Canvas, middle: Float, radius: Float, title: String) {
        val cdrPaint = Paint(Paint.ANTI_ALIAS_FLAG)
        // Subtle silver-cyan CD-R tint.
        cdrPaint.color = 0x55DCEEF8
        canvas.drawCircle(middle, middle, radius * 0.97f, cdrPaint)
        // Sharpie handwritten label across the upper arc.
        val sharpie = TextPaint(Paint.ANTI_ALIAS_FLAG).apply {
            color = 0xE6182038.toInt()
            typeface = Typeface.create("cursive", Typeface.BOLD)
            textSize = radius * 0.19f
            textAlign = Paint.Align.CENTER
        }
        val shown = TextUtils.ellipsize(
            title,
            sharpie,
            radius * 1.35f,
            TextUtils.TruncateAt.END
        ).toString()
        canvas.save()
        canvas.rotate(-8f, middle, middle)
        canvas.drawText(shown, middle, middle - radius * 0.56f, sharpie)
        canvas.restore()
    }

    /** Starts or stops the level meters; the sound is only measured while they are seen. */
    private fun listen() {
        if (needles.isEmpty()) return
        removeCallbacks(meter)
        SoundLevels.wanted = moves && isAttachedToWindow
        if (moves) post(meter)
    }

    private fun moveNeedles() {
        val heard = if (playing) SoundLevels.now()?.average()?.toFloat() ?: 0f else 0f
        val aim = min(heard * METER_GAIN, 1f)
        level += (aim - level) * if (aim > level) 0.45f else 0.15f
        val angle = AnalogMachine.meterAngle(level.toDouble()).toFloat()
        needles.forEach { it.rotation = angle }
        if (playing || level > 0.01f) postDelayed(meter, METER_MS)
    }

    override fun onAttachedToWindow() {
        super.onAttachedToWindow()
        listen()
    }

    override fun onDetachedFromWindow() {
        spins.forEach(DiscSpin::stop)
        armAnimator?.cancel()
        deckBounceAnimator?.cancel()
        cdAnimator?.cancel()
        removeCallbacks(meter)
        removeCallbacks(hideKeys)
        if (needles.isNotEmpty()) SoundLevels.wanted = false
        super.onDetachedFromWindow()
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        super.onMeasure(widthMeasureSpec, heightMeasureSpec)
        places.forEach { (view, p) ->
            view.measure(exactly(p.width), exactly(p.height))
        }
    }

    private fun exactly(length: Double) =
        MeasureSpec.makeMeasureSpec((length * unit).roundToInt(), MeasureSpec.EXACTLY)

    override fun onLayout(changed: Boolean, l: Int, t: Int, r: Int, b: Int) =
        places.forEach { (view, p) ->
            val x = (p.x * unit).roundToInt()
            val y = (p.y * unit).roundToInt()
            view.layout(x, y, x + view.measuredWidth, y + view.measuredHeight)
        }

    private companion object {
        const val RECORD_MS = 20_000L
        const val SPIN_DOWN_MS = 750L
        const val REEL_MS = 5_000L
        const val KEYS_MS = 6_000L
        const val METER_MS = 40L
        const val METER_GAIN = 1.6f
        const val ARM_LIFT_MS = 320L
        const val PAUSE_ARM_OFFSET_DEG = -7f
        const val DECK_BOUNCE_MS = 260L
        const val CD_OUT_MS = 140L
        const val CD_SWAP_MS = 360L
        val LOOKS = listOf(StageKey.VINYL, StageKey.CD, StageKey.CASSETTE)
        val SMALL = linkedMapOf(
            StageKey.HEART to R.drawable.player_heart,
            StageKey.SHUFFLE to R.drawable.media_shuffle,
            StageKey.REPEAT to R.drawable.media_repeat_all,
            StageKey.QUEUE to R.drawable.player_queue,
            StageKey.MORE to R.drawable.player_more,
            StageKey.FULL to R.drawable.stage_full
        )
        val INK_DARK = Color.rgb(0x2B, 0x2B, 0x2E)
        val INK_LIGHT = Color.rgb(0xE6, 0xE9, 0xEF)
        val HEART = Color.rgb(0xD4, 0x45, 0x2F)
        val LAMP = Color.rgb(0xFF, 0xB3, 0x47)
        val LAMP_DARK = Color.rgb(0xC2, 0x5E, 0x00)
        val PLAIN = Color.rgb(0xB5, 0x62, 0x3A)
        val SPINDLE = Color.rgb(0xD8, 0xD8, 0xDC)
        val NEEDLE = Color.rgb(0x1B, 0x14, 0x10)
        const val KEY_BODY = 0x33FFFFFF
    }
}

/** The song's name and J-card details on the cassette. [u]: pixels per unit of the cassette's drawing. */
@SuppressLint("ViewConstructor") // only made in code
@Suppress("MagicNumber")
private class PaperLabel(context: Context, private val u: Float) : View(context) {
    private val text = TextPaint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.rgb(0x22, 0x20, 0x1C)
    }
    private val rule = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.argb(38, 0x33, 0x2E, 0x28)
        strokeWidth = 0.6f * u
    }
    private var title = ""
    private var artist = ""
    private var extra: String? = null

    fun show(title: String, artist: String, extra: String? = null) {
        this.title = title
        this.artist = artist
        this.extra = extra
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        canvas.drawLine(8 * u, 19.5f * u, width - 8 * u, 19.5f * u, rule)
        canvas.drawLine(8 * u, 31.5f * u, width - 8 * u, 31.5f * u, rule)
        write(canvas, title, 12.5f, 15.5f, "sans-serif-medium", Color.rgb(0x1E, 0x1C, 0x18))
        val sub = if (extra.isNullOrBlank()) artist else "$artist · $extra"
        write(canvas, sub, 9.8f, 28.5f, "sans-serif", Color.rgb(0x45, 0x40, 0x38))
    }

    private fun write(
        canvas: Canvas,
        what: String,
        size: Float,
        y: Float,
        face: String,
        colour: Int
    ) {
        text.color = colour
        text.textSize = size * u
        text.typeface = Typeface.create(face, Typeface.NORMAL)
        val room = width - 18 * u
        val shown = TextUtils.ellipsize(what, text, room, TextUtils.TruncateAt.END)
        canvas.drawText(shown.toString(), 9 * u, y * u, text)
    }
}

/** Fixed studio light reflection across the spinning vinyl grooves. */
@Suppress("MagicNumber")
private class VinylSheenView(context: Context) : View(context) {
    private val clip = Path()
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private var shader: SweepGradient? = null

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        val cx = w / 2f
        val cy = h / 2f
        val outer = min(w, h) * 0.495f
        val inner = outer * 0.39f
        clip.reset()
        clip.fillType = Path.FillType.EVEN_ODD
        clip.addCircle(cx, cy, outer, Path.Direction.CW)
        clip.addCircle(cx, cy, inner, Path.Direction.CW)
        shader = SweepGradient(
            cx,
            cy,
            intArrayOf(
                0x00FFFFFF,
                0x26FFFFFF,
                0x00FFFFFF,
                0x00FFFFFF,
                0x1EFFFFFF,
                0x00FFFFFF
            ),
            floatArrayOf(0f, 0.12f, 0.25f, 0.50f, 0.62f, 0.78f)
        )
    }

    override fun onDraw(canvas: Canvas) {
        val s = shader ?: return
        paint.shader = s
        canvas.save()
        canvas.clipPath(clip)
        canvas.drawRect(0f, 0f, width.toFloat(), height.toFloat(), paint)
        canvas.restore()
    }
}

/** Rainbow holographic diffraction sheen across the spinning CD surface. */
@Suppress("MagicNumber")
private class CdSheenView(context: Context) : View(context) {
    private val clip = Path()
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val radialPaint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val matrix = Matrix()
    private var shader: SweepGradient? = null
    private var radialShader: RadialGradient? = null
    private var phase = 0f

    fun updatePhase(degrees: Float) {
        if (phase == degrees) return
        phase = degrees
        invalidate()
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        val cx = w / 2f
        val cy = h / 2f
        val outer = min(w, h) * 0.495f
        val inner = outer * 0.24f
        clip.reset()
        clip.fillType = Path.FillType.EVEN_ODD
        clip.addCircle(cx, cy, outer, Path.Direction.CW)
        clip.addCircle(cx, cy, inner, Path.Direction.CW)
        shader = SweepGradient(
            cx,
            cy,
            intArrayOf(
                0x00FFFFFF,
                0x2A7CF0FF,
                0x2CE77CC0,
                0x1EFFD97D,
                0x00FFFFFF,
                0x2AC8EE7A,
                0x2C5FA0F5,
                0x22B48CFF,
                0x00FFFFFF
            ),
            floatArrayOf(0f, 0.10f, 0.19f, 0.27f, 0.36f, 0.56f, 0.68f, 0.78f, 0.90f)
        )
        radialShader = RadialGradient(
            cx,
            cy,
            outer.coerceAtLeast(1f),
            intArrayOf(0x00FFFFFF, 0x16FFFFFF, 0x08FFFFFF, 0x18FFFFFF, 0x00FFFFFF),
            floatArrayOf(0.24f, 0.44f, 0.62f, 0.80f, 0.98f),
            Shader.TileMode.CLAMP
        )
    }

    override fun onDraw(canvas: Canvas) {
        val s = shader ?: return
        val cx = width / 2f
        val cy = height / 2f
        matrix.setRotate(phase, cx, cy)
        s.setLocalMatrix(matrix)
        paint.shader = s
        canvas.save()
        canvas.clipPath(clip)
        canvas.drawRect(0f, 0f, width.toFloat(), height.toFloat(), paint)
        radialShader?.let {
            radialPaint.shader = it
            canvas.drawRect(0f, 0f, width.toFloat(), height.toFloat(), radialPaint)
        }
        canvas.restore()
    }
}
