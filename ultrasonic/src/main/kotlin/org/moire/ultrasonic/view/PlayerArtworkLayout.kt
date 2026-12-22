package org.moire.ultrasonic.view

import android.content.Context
import android.util.AttributeSet
import android.view.View
import android.widget.LinearLayout
import androidx.core.view.isVisible
import kotlin.math.min
import org.moire.ultrasonic.R

/**
 * Gives the covers a square as wide as the screen, or smaller where the height runs out. The
 * visualizer then takes a part of the height for itself.
 */
class PlayerArtworkLayout(context: Context, attrs: AttributeSet?) : LinearLayout(context, attrs) {
    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val covers = findViewById<View>(R.id.current_playing_covers)
        val margins = 2 * resources.getDimensionPixelSize(R.dimen.player_cover_margin)
        val side = MeasureSpec.getSize(widthMeasureSpec) - margins
        val room = MeasureSpec.getSize(heightMeasureSpec)
        val ring = findViewById<SoundRing>(R.id.player_sound_ring)
        val height = min(side, if (ring.isVisible) room - 2 * ring.leastRoom else room)
            .coerceAtLeast(0)
        covers.layoutParams.height = height
        ring.layoutParams.height = height
        ring.spare = (room - height) / 2
        // A long list of lyrics must not push the controls away.
        findViewById<View>(R.id.player_lyrics).layoutParams.height = min(side, room)
        super.onMeasure(widthMeasureSpec, heightMeasureSpec)
    }
}
