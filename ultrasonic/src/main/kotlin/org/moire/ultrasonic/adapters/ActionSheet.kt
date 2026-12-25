package org.moire.ultrasonic.adapters

import android.content.Context
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.ImageView
import android.widget.TextView
import androidx.core.view.isGone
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
    val loadDetails: (TextView) -> Unit = {}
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
        content.loadCover(root.findViewById(R.id.sheet_cover))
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
}
