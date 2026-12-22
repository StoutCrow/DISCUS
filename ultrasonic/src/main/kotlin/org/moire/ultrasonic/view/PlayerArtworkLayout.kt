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
        covers.layoutParams.height =
            min(side, MeasureSpec.getSize(heightMeasureSpec)).coerceAtLeast(0)
        super.onMeasure(widthMeasureSpec, heightMeasureSpec)
    }
}
