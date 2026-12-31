/*
 * WidgetSettingsActivity.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.appwidget.AppWidgetHostView
import android.appwidget.AppWidgetManager
import android.content.Context
import android.content.Intent
import android.os.Bundle
import android.util.Size
import android.view.Gravity
import android.view.View
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.RemoteViews
import android.widget.TextView
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.doOnLayout
import androidx.core.view.isVisible
import androidx.lifecycle.lifecycleScope
import com.google.android.material.button.MaterialButtonToggleGroup
import com.google.android.material.chip.Chip
import com.google.android.material.chip.ChipGroup
import com.google.android.material.materialswitch.MaterialSwitch
import com.google.android.material.slider.Slider
import java.util.concurrent.Executors
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.fragment.choose
import org.moire.ultrasonic.provider.UltrasonicAppWidgetProvider
import org.moire.ultrasonic.provider.WidgetBackground
import org.moire.ultrasonic.provider.WidgetButton
import org.moire.ultrasonic.provider.WidgetChoices
import org.moire.ultrasonic.provider.WidgetKind
import org.moire.ultrasonic.provider.WidgetOption
import org.moire.ultrasonic.provider.WidgetPages
import org.moire.ultrasonic.provider.WidgetPainter
import org.moire.ultrasonic.provider.WidgetStore
import org.moire.ultrasonic.util.UiUtil

/**
 * The settings of one widget, with a preview in its real size. Opened by the home screen when a
 * widget is placed, and by Discus itself. Every choice counts at once.
 */
class WidgetSettingsActivity : AppCompatActivity() {
    private var id = AppWidgetManager.INVALID_APPWIDGET_ID
    private lateinit var choices: WidgetChoices
    private lateinit var kind: WidgetKind
    private val painter = Executors.newSingleThreadExecutor()
    private var drawing: Job? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        UiUtil.applyTheme(this)
        super.onCreate(savedInstanceState)
        id = intent.getIntExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, id)
        // Going back keeps a new widget too, with what is chosen so far.
        setResult(RESULT_OK, Intent().putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, id))
        val placed = WidgetKind.of(this, id)
        if (placed == null) {
            finish()
            return
        }
        kind = placed
        choices = WidgetStore.of(this, id)
        setContentView(R.layout.widget_settings)
        keepClearOfBars(findViewById(R.id.widget_page))
        findViewById<View>(R.id.widget_done).setOnClickListener { finish() }
        findViewById<TextView>(R.id.widget_name).setText(kind.title)
        findViewById<View>(R.id.widget_button_group).isVisible = kind.hasPlayerButtons
        findViewById<View>(R.id.widget_line_group).isVisible = kind == WidgetKind.PLAYER
        setupBackground()
        setupOptions()
        setupButtons()
        setupLines()
        // Once its width is known, but not inside that layout: what is added there is never laid out.
        findViewById<View>(R.id.widget_preview).doOnLayout { it.post(::preview) }
    }

    override fun onDestroy() {
        painter.shutdown()
        super.onDestroy()
    }

    private fun keepClearOfBars(page: View) =
        ViewCompat.setOnApplyWindowInsetsListener(page) { view, insets ->
            val bars = insets.getInsets(
                WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout()
            )
            view.setPadding(bars.left, bars.top, bars.right, bars.bottom)
            insets
        }

    private fun change(how: (WidgetChoices) -> WidgetChoices) {
        val changed = how(choices)
        if (changed == choices) return
        choices = changed
        WidgetStore.set(this, id, changed)
        val app = applicationContext
        painter.execute { UltrasonicAppWidgetProvider.refresh(app) }
        preview()
    }

    private fun setupBackground() {
        findViewById<MaterialButtonToggleGroup>(R.id.widget_background)
            .choose(buttonOf(choices.background)) { id ->
                change { now ->
                    now.copy(background = WidgetBackground.entries.first { buttonOf(it) == id })
                }
            }
        val percent = findViewById<TextView>(R.id.widget_clear_value)
        fun tell() {
            percent.text = getString(R.string.widget_clear_percent, choices.clear)
        }
        tell()
        findViewById<Slider>(R.id.widget_clear).apply {
            valueTo = WidgetChoices.MOST_CLEAR.toFloat()
            value = choices.clear - choices.clear % stepSize
            addOnChangeListener { _, value, _ ->
                change { it.copy(clear = value.toInt()) }
                tell()
            }
        }
    }

    private fun buttonOf(background: WidgetBackground) = when (background) {
        WidgetBackground.THEME -> R.id.widget_theme
        WidgetBackground.COVER_COLOUR -> R.id.widget_colour
        WidgetBackground.COVER -> R.id.widget_picture
    }

    /** What only this kind of widget has. */
    private fun setupOptions() {
        val place = findViewById<LinearLayout>(R.id.widget_options)
        kind.options.forEach { option ->
            val part = layoutInflater.inflate(R.layout.widget_option, place, false)
            part.findViewById<TextView>(R.id.widget_option_title).setText(option.title)
            fillOption(part.findViewById(R.id.widget_option_values), option)
            place.addView(part)
        }
    }

    private fun fillOption(group: ChipGroup, option: WidgetOption) {
        val chips = option.values.associateWith { value ->
            val chip = layoutInflater.inflate(R.layout.widget_chip, group, false) as Chip
            chip.setText(value.title)
            group.addView(chip)
            chip
        }

        fun show() {
            val picked = option.picked(choices.more)
            chips.forEach { (value, chip) -> chip.isChecked = value.key in picked }
        }
        show()
        chips.forEach { (value, chip) ->
            // Not its checked state: showing what is picked changes that too.
            chip.setOnClickListener {
                val picked = option.with(option.picked(choices.more), value.key, chip.isChecked)
                change { it.copy(more = it.more + (option.key to picked)) }
                show()
            }
        }
    }

    private fun setupButtons() {
        val group = findViewById<ChipGroup>(R.id.widget_buttons)
        WidgetButton.entries.forEach { button ->
            val chip = layoutInflater.inflate(R.layout.widget_chip, group, false) as Chip
            chip.setText(button.title)
            chip.isChecked = button in choices.buttons
            chip.setOnCheckedChangeListener { _, on ->
                change {
                    it.copy(buttons = if (on) it.buttons + button else it.buttons - button)
                }
            }
            group.addView(chip)
        }
    }

    private fun setupLines() {
        findViewById<MaterialSwitch>(R.id.widget_syncing).apply {
            isChecked = choices.syncing
            setOnCheckedChangeListener { _, on -> change { it.copy(syncing = on) } }
        }
        findViewById<MaterialSwitch>(R.id.widget_lyrics).apply {
            isChecked = choices.lyrics
            setOnCheckedChangeListener { _, on -> change { it.copy(lyrics = on) } }
        }
    }

    /** The widget itself, in the size it has on the home screen as far as the page is wide. */
    private fun preview() {
        val place = findViewById<FrameLayout>(R.id.widget_preview)
        val density = resources.displayMetrics.density
        val options = AppWidgetManager.getInstance(this).getAppWidgetOptions(id)
        val real = WidgetPainter.sizesOf(options).first
        val widest = (place.width - place.paddingLeft - place.paddingRight) / density
        val size = Size(minOf(real.width, widest.toInt()), minOf(real.height, HIGHEST))
        val page = WidgetPages.pageOf(kind)
        if (page == null) {
            val painter = WidgetPainter(this, UltrasonicAppWidgetProvider.now)
            return show(place, painter.paint(choices, size), size)
        }
        drawing?.cancel()
        drawing = lifecycleScope.launch {
            val views = withContext(Dispatchers.IO) {
                page.paint(WidgetPages.frameOf(applicationContext, id, size))
            }
            show(place, views, size)
        }
    }

    private fun show(place: FrameLayout, views: RemoteViews, size: Size) {
        val density = resources.displayMetrics.density
        // Lists are only filled in what a home screen would hold them in.
        val widget = AppWidgetHostView(applicationContext)
        widget.setAppWidget(id, AppWidgetManager.getInstance(this).getAppWidgetInfo(id))
        widget.setPadding(0, 0, 0, 0)
        widget.updateAppWidget(views)
        // It only shows: a tap on it would start music.
        widget.importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS
        place.removeAllViews()
        place.addView(
            widget,
            FrameLayout.LayoutParams(
                (size.width * density).toInt(),
                (size.height * density).toInt(),
                Gravity.CENTER
            )
        )
        val cover = View(this).apply { isClickable = true }
        place.addView(cover)
        place.isVisible = true
    }

    companion object {
        private const val HIGHEST = 260

        fun open(context: Context, id: Int) = context.startActivity(
            Intent(context, WidgetSettingsActivity::class.java)
                .putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, id)
        )
    }
}
