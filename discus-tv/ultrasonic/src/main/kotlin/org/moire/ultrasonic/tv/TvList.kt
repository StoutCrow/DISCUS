/*
 * TvList.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.view.View
import android.view.ViewGroup
import android.widget.ImageView
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import org.moire.ultrasonic.R

/** A list of rows of one layout; [bind] fills a row and says what OK does. */
class TvList<T>(
    private val layout: Int,
    private val id: ((T) -> Long)? = null,
    private val bind: (View, T, Int) -> Unit
) : RecyclerView.Adapter<RecyclerView.ViewHolder>() {
    private var items: List<T> = emptyList()

    init {
        setHasStableIds(id != null)
    }

    override fun getItemId(position: Int) = id?.invoke(items[position]) ?: RecyclerView.NO_ID

    fun show(new: List<T>) {
        items = new
        // The whole list is new each time, and the remote's focus is set by the screen.
        @Suppress("NotifyDataSetChanged")
        notifyDataSetChanged()
    }

    override fun getItemCount() = items.size

    override fun onCreateViewHolder(parent: ViewGroup, viewType: Int): RecyclerView.ViewHolder {
        val view = android.view.LayoutInflater.from(parent.context).inflate(layout, parent, false)
        return object : RecyclerView.ViewHolder(view) {}
    }

    override fun onBindViewHolder(holder: RecyclerView.ViewHolder, position: Int) =
        bind(holder.itemView, items[position], position)
}

/** A named row of cards that is shown only when it has something. */
fun <T> TvScreen.shelf(parent: ViewGroup, title: Int, list: TvList<T>): (List<T>) -> Unit {
    val view = host.layoutInflater.inflate(R.layout.tv_shelf, parent, false)
    view.findViewById<TextView>(R.id.tv_shelf_title).setText(title)
    view.findViewById<RecyclerView>(R.id.tv_shelf_list).apply {
        layoutManager = LinearLayoutManager(context, LinearLayoutManager.HORIZONTAL, false)
        adapter = list
        itemAnimator = null
    }
    view.isVisible = false
    parent.addView(view)
    return { items ->
        list.show(items)
        view.isVisible = items.isNotEmpty()
    }
}

/** A card: a cover when [cover] is given, a name, and a line under it. */
fun card(
    view: View,
    name: String?,
    under: String?,
    cover: ((ImageView) -> Unit)?,
    open: () -> Unit
) {
    val image = view.findViewById<ImageView>(R.id.tv_card_cover)
    image.isVisible = cover != null
    cover?.invoke(image)
    view.findViewById<TextView>(R.id.tv_card_name).text = name
    view.findViewById<TextView>(R.id.tv_card_under).apply {
        text = under
        isVisible = !under.isNullOrBlank()
    }
    view.setOnClickListener { open() }
    view.setOnLongClickListener(null)
    view.isLongClickable = false
}
