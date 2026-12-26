/*
 * RemoteQueueAdapter.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import android.annotation.SuppressLint
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import androidx.recyclerview.widget.RecyclerView
import org.moire.ultrasonic.R
import org.moire.ultrasonic.link.HandoffSong
import org.moire.ultrasonic.link.PcRemote
import org.moire.ultrasonic.util.SongText

/** The queue of a PC. It can have thousands of songs, so each is asked for when it is seen. */
class RemoteQueueAdapter(
    private val need: (index: Int) -> Unit,
    private val onClick: (index: Int) -> Unit,
    private val onHold: (index: Int, song: HandoffSong) -> Unit
) : RecyclerView.Adapter<RemoteQueueAdapter.Holder>() {
    private var songs = emptyMap<Int, HandoffSong>()
    private var total = 0
    private var current = -1

    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val title: TextView = view.findViewById(R.id.remote_song_title)
        val artist: TextView = view.findViewById(R.id.remote_song_artist)
    }

    @SuppressLint("NotifyDataSetChanged") // a page of songs came in, or another queue
    fun show(view: PcRemote.View) {
        val state = view.state ?: return
        if (songs === view.songs && total == state.total && current == state.index) return
        songs = view.songs
        total = state.total
        current = state.index
        notifyDataSetChanged()
    }

    override fun getItemCount() = total

    override fun onCreateViewHolder(parent: ViewGroup, viewType: Int) = Holder(
        LayoutInflater.from(parent.context).inflate(R.layout.list_item_remote_song, parent, false)
    )

    override fun onBindViewHolder(holder: Holder, position: Int) {
        val song = songs[position]
        holder.title.text = song?.title
        holder.artist.text = SongText.artists(song?.artist)
        holder.title.isSelected = position == current
        holder.itemView.isEnabled = song != null
        holder.itemView.setOnClickListener { onClick(holder.bindingAdapterPosition) }
        holder.itemView.setOnLongClickListener {
            song?.let { onHold(holder.bindingAdapterPosition, it) }
            true
        }
        if (song == null) need(position)
    }
}
