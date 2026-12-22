package org.moire.ultrasonic.view

import android.content.Context
import android.util.AttributeSet
import android.view.View
import android.widget.LinearLayout
import kotlin.math.min
import org.moire.ultrasonic.R

/** Gives the covers a square as wide as the screen, or smaller where the height runs out. */
class PlayerArtworkLayout(context: Context, attrs: AttributeSet?) : LinearLayout(context, attrs) {
    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val covers = findViewById<View>(R.id.current_playing_covers)
        val margins = 2 * resources.getDimensionPixelSize(R.dimen.player_cover_margin)
        val side = MeasureSpec.getSize(widthMeasureSpec) - margins
        val height = min(side, MeasureSpec.getSize(heightMeasureSpec)).coerceAtLeast(0)
        covers.layoutParams.height = height
        findViewById<View>(R.id.player_sound_ring).layoutParams.height = height
        // A long list of lyrics must not push the controls away.
        findViewById<View>(R.id.player_lyrics).layoutParams.height = height
        super.onMeasure(widthMeasureSpec, heightMeasureSpec)
    }
}
