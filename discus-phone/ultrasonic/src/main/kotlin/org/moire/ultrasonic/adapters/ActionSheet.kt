package org.moire.ultrasonic.adapters

import android.animation.ValueAnimator
import android.annotation.SuppressLint
import android.content.Context
import android.graphics.drawable.GradientDrawable
import android.view.LayoutInflater
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.view.animation.DecelerateInterpolator
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import androidx.core.view.isGone
import androidx.core.view.isVisible
import com.google.android.material.bottomsheet.BottomSheetDialog
import org.moire.ultrasonic.R

/** One tappable row of the long-press sheet. */
class SheetAction(val label: CharSequence, val icon: Int? = null, val run: () -> Unit)

/** What a long-press sheet shows: a header, up to five main rows, then More and Select. */
class SheetContent(
    val title: CharSequence,
    val subtitle: CharSequence?,
    val loadCover: (ImageView) -> Unit,
    val primary: List<SheetAction>,
    val more: List<SheetAction>,
    val select: SheetAction? = null,
    /** Fills in the line under the subtitle, which stays hidden without. */
    val loadDetails: (TextView) -> Unit = {},
    /** Optional interactive detail panel above the action rows. */
    val loadExtra: ((FrameLayout) -> Unit)? = null,
    /** Edition/version badges shown as compact pills in the header. */
    val badges: List<String> = emptyList()
)

/** The Material bottom sheet that replaces the dropdown menu on long-press. */
object ActionSheet {

    fun show(context: Context, content: SheetContent) {
        val dialog = BottomSheetDialog(context)
        val root = LayoutInflater.from(context).inflate(R.layout.sheet_actions, null)
        root.findViewById<TextView>(R.id.sheet_title).text = content.title
        root.findViewById<TextView>(R.id.sheet_subtitle).apply {
            text = content.subtitle
            isGone = content.subtitle.isNullOrEmpty()
        }
        content.loadDetails(root.findViewById(R.id.sheet_details))
        bindBadges(root.findViewById(R.id.sheet_badges), content.badges)
        val cover = root.findViewById<ImageView>(R.id.sheet_cover)
        content.loadCover(cover)
        attachCoverTilt(cover)
        val extra = root.findViewById<FrameLayout>(R.id.sheet_extra)
        content.loadExtra?.let {
            extra.visibility = View.VISIBLE
            it(extra)
        }
        val rows = root.findViewById<ViewGroup>(R.id.sheet_rows)

        fun fill(list: List<SheetAction>, showMore: Boolean) {
            rows.removeAllViews()
            list.forEach { action ->
                addRow(rows, action) {
                    dialog.dismiss()
                    action.run()
                }
            }
            if (showMore) {
                if (content.more.isNotEmpty()) {
                    val more = SheetAction(
                        context.getString(R.string.sheet_more),
                        R.drawable.ic_sheet_more
                    ) {}
                    addRow(rows, more) { fill(content.more, showMore = false) }
                }
                content.select?.let { select ->
                    addRow(rows, select) {
                        dialog.dismiss()
                        select.run()
                    }
                }
            }
        }
        fill(content.primary, showMore = true)

        dialog.setContentView(root)
        dialog.show()
    }

    private fun addRow(parent: ViewGroup, action: SheetAction, onClick: () -> Unit) {
        val row = LayoutInflater.from(parent.context)
            .inflate(R.layout.sheet_action_row, parent, false)
        row.findViewById<TextView>(R.id.sheet_row_label).text = action.label
        val icon = row.findViewById<ImageView>(R.id.sheet_row_icon)
        if (action.icon != null) {
            icon.setImageResource(action.icon)
        } else {
            icon.visibility = View.INVISIBLE
        }
        row.setOnClickListener { onClick() }
        parent.addView(row)
    }

    private fun bindBadges(container: LinearLayout, badges: List<String>) {
        container.removeAllViews()
        container.isVisible = badges.isNotEmpty()
        if (badges.isEmpty()) return
        val density = container.resources.displayMetrics.density
        val hPad = (7f * density).toInt()
        val vPad = (2f * density).toInt()
        val gap = (6f * density).toInt()
        badges.forEachIndexed { index, label ->
            val pill = TextView(container.context).apply {
                text = label
                textSize = 11f
                setPadding(hPad, vPad, hPad, vPad)
                background = GradientDrawable().apply {
                    cornerRadius = 6f * density
                    setColor(0x20888888)
                    setStroke((1f * density).toInt().coerceAtLeast(1), 0x44888888)
                }
            }
            val lp = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            ).apply {
                if (index > 0) marginStart = gap
            }
            container.addView(pill, lp)
        }
    }

    @SuppressLint("ClickableViewAccessibility")
    private fun attachCoverTilt(cover: ImageView) {
        if (!ValueAnimator.areAnimatorsEnabled()) return
        val density = cover.resources.displayMetrics.density
        cover.cameraDistance = 6000f * density
        cover.setOnTouchListener { v, event ->
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE -> {
                    v.parent?.requestDisallowInterceptTouchEvent(true)
                    v.setLayerType(View.LAYER_TYPE_HARDWARE, null)
                    val nx = ((event.x / v.width.coerceAtLeast(1)) - 0.5f) * 2f
                    val ny = ((event.y / v.height.coerceAtLeast(1)) - 0.5f) * 2f
                    v.rotationY = (nx * 14f).coerceIn(-16f, 16f)
                    v.rotationX = (-ny * 14f).coerceIn(-16f, 16f)
                    v.scaleX = 1.05f
                    v.scaleY = 1.05f
                    true
                }

                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    v.animate()
                        .rotationX(0f)
                        .rotationY(0f)
                        .scaleX(1f)
                        .scaleY(1f)
                        .setDuration(200L)
                        .setInterpolator(DecelerateInterpolator())
                        .withEndAction { v.setLayerType(View.LAYER_TYPE_NONE, null) }
                        .start()
                    true
                }

                else -> false
            }
        }
    }
}
