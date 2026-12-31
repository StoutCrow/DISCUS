/*
 * TvPlaylists.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.text.InputType
import android.view.View
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import android.widget.TextView
import androidx.core.view.doOnNextLayout
import androidx.core.view.isVisible
import androidx.recyclerview.widget.GridLayoutManager
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track

/** The server's playlists. OK opens one; holding OK renames or deletes it. */
class TvPlaylists(host: TvActivity) : TvScreen(host) {
    override val view = inflate(R.layout.tv_grid)
    override val place = TvPlace.PLAYLISTS
    private val note: TextView = view.findViewById(R.id.tv_note)
    private val items: RecyclerView = view.findViewById(R.id.tv_items)
    private val list: TvList<Playlist> = TvList<Playlist>(R.layout.tv_name) { row, playlist, _ ->
        (row as TextView).text = playlist.name
        row.setOnClickListener { open(playlist) }
        row.setOnLongClickListener {
            edit(playlist)
            true
        }
    }

    override fun start() {
        view.findViewById<TextView>(R.id.tv_title).setText(R.string.tv_playlists)
        items.layoutManager = GridLayoutManager(host, host.columns)
        items.adapter = list
        fill()
    }

    private fun fill() {
        load(note) {
            val found = host.library.playlists()
            list.show(found)
            if (found.isEmpty()) note.setText(R.string.tv_no_playlists)
            items.post { items.requestFocus() }
        }
    }

    private fun edit(playlist: Playlist): Unit = menu(
        playlist.name,
        listOf(
            text(R.string.tv_rename) to {
                askName(playlist.name) { name ->
                    host.fetch({ host.library.rename(playlist, name) }) { fill() }
                }
            },
            text(R.string.tv_delete) to {
                MaterialAlertDialogBuilder(host)
                    .setMessage(host.getString(R.string.tv_delete_sure, playlist.name))
                    .setPositiveButton(R.string.tv_delete) { _, _ ->
                        host.fetch({ host.library.delete(playlist) }) { fill() }
                    }
                    .setNegativeButton(R.string.common_cancel, null)
                    .show()
            }
        )
    )
}

/** One playlist. Holding OK on a song moves it, takes it out, or does what a song can. */
class TvPlaylist(host: TvActivity, private val playlist: Playlist) : TvScreen(host) {
    override val view = inflate(R.layout.tv_grid)
    private val note: TextView = view.findViewById(R.id.tv_note)
    private val items: RecyclerView = view.findViewById(R.id.tv_items)
    private val rows = LinearLayoutManager(host)
    private var songs: List<Track> = emptyList()
    private val list: TvList<Track> = songList(menu = ::edit) { songs }

    override fun start() {
        view.findViewById<TextView>(R.id.tv_title).text = playlist.name
        items.layoutManager = rows
        items.adapter = list
        val playAll = view.findViewById<View>(R.id.tv_play_all)
        playAll.setOnClickListener { play(songs, at = 0) }
        view.findViewById<View>(R.id.tv_shuffle).setOnClickListener { play(songs, shuffle = true) }
        view.findViewById<View>(R.id.tv_download).setOnClickListener { download(songs) }
        load(note) {
            show(host.library.songsOf(playlist))
            if (songs.isNotEmpty()) focusOn(playAll)
        }
    }

    private fun show(new: List<Track>, focusAt: Int? = null) {
        songs = new
        view.findViewById<View>(R.id.tv_actions).isVisible = new.isNotEmpty()
        note.setText(R.string.tv_empty_list)
        note.isVisible = new.isEmpty()
        list.show(new)
        if (focusAt == null || new.isEmpty()) return
        val at = focusAt.coerceIn(0, new.lastIndex)
        rows.scrollToPositionWithOffset(at, items.height / 3)
        items.doOnNextLayout { rows.findViewByPosition(at)?.requestFocus() }
    }

    private fun edit(song: Track, at: Int) {
        val actions = ArrayList<Pair<String, () -> Unit>>()
        fun move(label: Int, to: Int) {
            if (to !in songs.indices) return
            actions += text(label) to {
                val new = songs.toMutableList().apply { add(to, removeAt(at)) }
                host.fetch({ host.library.rewrite(playlist, new) }) { show(new, to) }
            }
        }
        move(R.string.tv_playlist_up, at - 1)
        move(R.string.tv_playlist_down, at + 1)
        actions += text(R.string.tv_playlist_remove) to {
            val new = songs.toMutableList().apply { removeAt(at) }
            host.fetch({ host.library.remove(playlist, at) }) { show(new, at) }
        }
        actions += text(R.string.tv_more) to { songMenu(song) }
        menu(song.title, actions)
    }
}

/** Puts [songs] in one of the server's lists, or in a new one. */
fun TvScreen.choosePlaylist(songs: List<Track>) =
    host.fetch({ host.library.playlists() }) { lists ->
        fun said(name: String) = host.toast(host.getString(R.string.tv_playlist_added, name))
        menu(
            text(R.string.tv_add_to_playlist),
            listOf(
                text(R.string.tv_new_playlist) to {
                    askName(null) { name ->
                        host.fetch({ host.library.create(name, songs) }) { said(name) }
                    }
                }
            ) + lists.map { chosen ->
                chosen.name to
                    { host.fetch({ host.library.add(chosen, songs) }) { said(chosen.name) } }
            }
        )
    }

private fun TvScreen.askName(now: String?, then: (String) -> Unit) {
    val field = EditText(host).apply {
        setText(now)
        setHint(R.string.tv_playlist_name)
        inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_CAP_SENTENCES
        imeOptions = EditorInfo.IME_ACTION_DONE or EditorInfo.IME_FLAG_NO_EXTRACT_UI
    }
    MaterialAlertDialogBuilder(host)
        .setTitle(R.string.tv_playlist_name)
        .setView(field)
        .setPositiveButton(android.R.string.ok) { _, _ ->
            field.text.toString().trim().takeIf { it.isNotEmpty() && it != now }?.let(then)
        }
        .setNegativeButton(R.string.common_cancel, null)
        .show()
    field.requestFocus()
}
