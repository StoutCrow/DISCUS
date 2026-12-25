/*
 * WidgetSettingsActivity.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.appwidget.AppWidgetManager
import android.content.Context
import android.content.Intent
import android.os.Bundle
import android.util.Size
import android.view.Gravity
import android.view.View
import android.widget.FrameLayout
import android.widget.TextView
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.doOnLayout
import androidx.core.view.isVisible
import com.google.android.material.button.MaterialButtonToggleGroup
import com.google.android.material.chip.Chip
import com.google.android.material.chip.ChipGroup
import com.google.android.material.materialswitch.MaterialSwitch
import com.google.android.material.slider.Slider
import java.util.concurrent.Executors
import org.moire.ultrasonic.R
import org.moire.ultrasonic.fragment.choose
import org.moire.ultrasonic.provider.UltrasonicAppWidgetProvider
import org.moire.ultrasonic.provider.WidgetBackground
import org.moire.ultrasonic.provider.WidgetButton
import org.moire.ultrasonic.provider.WidgetChoices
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
    private val painter = Executors.newSingleThreadExecutor()

    override fun onCreate(savedInstanceState: Bundle?) {
        UiUtil.applyTheme(this)
        super.onCreate(savedInstanceState)
        id = intent.getIntExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, id)
        // Going back keeps a new widget too, with what is chosen so far.
        setResult(RESULT_OK, Intent().putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, id))
        if (id !in WidgetStore.ids(this)) {
            finish()
            return
        }
        choices = WidgetStore.of(this, id)
        setContentView(R.layout.widget_settings)
        keepClearOfBars(findViewById(R.id.widget_page))
        findViewById<View>(R.id.widget_done).setOnClickListener { finish() }
        setupBackground()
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
        val views = WidgetPainter(this, UltrasonicAppWidgetProvider.now).paint(choices, size)
        val widget = views.apply(applicationContext, place)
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
