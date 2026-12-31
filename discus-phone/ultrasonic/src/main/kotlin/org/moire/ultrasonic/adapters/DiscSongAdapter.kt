/*
 * DiscSongAdapter.kt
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
import androidx.core.view.isVisible
import androidx.recyclerview.widget.RecyclerView
import org.moire.ultrasonic.R
import org.moire.ultrasonic.discs.DiscPlayer
import org.moire.ultrasonic.discs.DiscSong
import org.moire.ultrasonic.util.FormatUtil.formatTotalDuration

/** The songs of a real disc under the names of their sides, with the one it is at. */
class DiscSongAdapter(
    private val sideName: (Int) -> String,
    private val onClick: (index: Int) -> Unit
) : RecyclerView.Adapter<DiscSongAdapter.Holder>() {
    private var songs = emptyList<DiscSong>()
    private var current = -1

    class Holder(view: View) : RecyclerView.ViewHolder(view) {
        val side: TextView = view.findViewById(R.id.disc_song_side)
        val row: View = view.findViewById(R.id.disc_song_row)
        val title: TextView = view.findViewById(R.id.disc_song_title)
        val time: TextView = view.findViewById(R.id.disc_song_time)
    }

    @SuppressLint("NotifyDataSetChanged") // sides change together, and the list is short
    fun show(now: DiscPlayer.Now) {
        if (songs == now.songs && current == now.index) return
        songs = now.songs
        current = now.index
        notifyDataSetChanged()
    }

    override fun getItemCount() = songs.size

    override fun onCreateViewHolder(parent: ViewGroup, viewType: Int) = Holder(
        LayoutInflater.from(parent.context).inflate(R.layout.list_item_disc_song, parent, false)
    )

    override fun onBindViewHolder(holder: Holder, position: Int) {
        val song = songs[position]
        holder.side.isVisible = position == 0 || songs[position - 1].side != song.side
        holder.side.text = sideName(song.side)
        holder.title.text = song.track.title
        holder.time.text = formatTotalDuration(song.track.duration?.toLong())
        holder.title.isSelected = position == current
        holder.row.setOnClickListener { onClick(holder.bindingAdapterPosition) }
    }
}
