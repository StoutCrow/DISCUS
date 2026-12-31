/*
 * DiscActivity.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.content.Context
import android.content.Intent
import android.os.Bundle
import android.view.View
import android.widget.TextView
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.isVisible
import androidx.core.view.updatePadding
import androidx.fragment.app.commit
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.button.MaterialButton
import com.google.android.material.progressindicator.LinearProgressIndicator
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.distinctUntilChangedBy
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.koin.core.context.GlobalContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.DiscSongAdapter
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.DiscPlayer
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.fragment.LyricsClock
import org.moire.ultrasonic.fragment.LyricsFragment
import org.moire.ultrasonic.fragment.LyricsHost
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.subsonic.ImageLoaderProvider
import org.moire.ultrasonic.util.FormatUtil.formatTotalDuration
import org.moire.ultrasonic.util.SongText
import timber.log.Timber

/** A record, CD or tape on the user's own player, followed with its lyrics. */
class DiscActivity :
    AppCompatActivity(),
    LyricsHost {
    private val player: DiscPlayer by inject()
    private val images: ImageLoaderProvider by inject()
    private val services: MusicServiceFactory by inject()
    private val servers: ActiveServerProvider by inject()
    private lateinit var songs: RecyclerView
    private val adapter = DiscSongAdapter(::sideName) {
        player.start(it)
        showSongs = false
    }

    /** The songs instead of the lyrics, also while the disc runs. */
    private var showSongs = false
        set(value) {
            field = value
            player.state.value?.let(::show)
        }

    override val lyricsClock = object : LyricsClock {
        override val track = player.state.map { it?.song?.track }.distinctUntilChangedBy { it?.id }
        override val plays get() = player.state.value?.running == true
        override val speed = 1f
        override suspend fun positionMs() = player.positionMs()

        /** "I hear this line now." */
        override fun seekTo(positionMs: Long) = player.shift(positionMs - player.positionMs())
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val album = player.album
        if (album == null) {
            // Android ended the app meanwhile, and the disc with it.
            finish()
            return
        }
        WindowCompat.setDecorFitsSystemWindows(window, false)
        setContentView(R.layout.disc_player)
        ViewCompat.setOnApplyWindowInsetsListener(findViewById(R.id.disc_page)) { page, insets ->
            val bars = insets.getInsets(
                WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout()
            )
            page.updatePadding(bars.left, bars.top, bars.right, bars.bottom)
            insets
        }
        songs = findViewById(R.id.disc_songs)
        songs.layoutManager = LinearLayoutManager(this)
        songs.adapter = adapter
        text(R.id.disc_album).text = album.title
        images.executeOn { it.loadImage(findViewById(R.id.disc_cover), album, false, 0) }
        if (savedInstanceState == null) {
            supportFragmentManager.commit { replace(R.id.disc_lyrics, LyricsFragment()) }
        }
        setButtons()
        lifecycleScope.launch {
            if (player.state.value == null) load(album)
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                player.state.collect { now -> now?.let(::show) }
            }
        }
    }

    private suspend fun load(album: Album) {
        val tracks = try {
            withContext(Dispatchers.IO) { songsOf(album) }
        } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
            Timber.w(e, "The songs of a disc can't be loaded")
            emptyList()
        }
        player.setSongs(tracks)
        if (tracks.isEmpty()) text(R.id.disc_hint).setText(R.string.disc_no_songs)
    }

    private fun songsOf(album: Album): List<Track> {
        val service = services.getMusicService()
        val directory = if (servers.shouldUseId3Tags()) {
            service.getAlbumAsDir(album.id, album.title, false)
        } else {
            service.getMusicDirectory(album.id, album.title, false)
        }
        return directory.getTracks().filter { !it.isVideo }
    }

    private fun setButtons() {
        on(R.id.disc_close, ::finish)
        on(R.id.disc_songs_button) { showSongs = !showSongs }
        on(R.id.disc_earlier) { player.shift(-SECOND) }
        on(R.id.disc_later) { player.shift(SECOND) }
        on(R.id.disc_next, player::next)
        on(R.id.disc_end, player::endSide)
        on(R.id.disc_forget, player::forgetSides)
        on(R.id.disc_play) {
            val now = player.state.value
            when {
                now == null -> Unit
                now.waiting -> player.start(now.index)
                now.running -> player.hold()
                else -> player.resume()
            }
        }
        text(R.id.disc_end).setText(
            if (player.disc?.format ==
                DiscFormat.CD
            ) {
                R.string.disc_end_disc
            } else {
                R.string.disc_end_side
            }
        )
    }

    private fun on(button: Int, act: () -> Unit) =
        findViewById<View>(button).setOnClickListener { act() }

    private fun text(id: Int) = findViewById<TextView>(id)

    private fun show(now: DiscPlayer.Now) {
        val page = findViewById<View>(R.id.disc_page)
        page.keepScreenOn = now.running
        val listed = now.waiting || showSongs
        songs.isVisible = listed
        findViewById<View>(R.id.disc_songs_button).isVisible = !now.waiting
        findViewById<View>(R.id.disc_forget).isVisible = now.waiting && now.sides > 1
        adapter.show(now)
        val onSide = now.songs.filter { it.side == now.song.side }
        text(R.id.disc_song).text = now.song.track.title
        text(R.id.disc_side).text = getString(
            R.string.disc_song_of,
            sideName(now.song.side),
            onSide.indexOf(now.song) + 1,
            onSide.size
        )
        showHint(now)
        showTime(now)
        findViewById<View>(R.id.disc_next).isVisible = now.hasNext
        findViewById<View>(R.id.disc_end).isVisible = now.mayEnd
        for (id in listOf(R.id.disc_earlier, R.id.disc_later)) {
            findViewById<View>(id).isEnabled = !now.waiting
        }
        findViewById<MaterialButton>(R.id.disc_play).apply {
            setIconResource(if (now.running) R.drawable.media_pause else R.drawable.media_start)
            contentDescription = when {
                now.waiting -> getString(R.string.disc_start_song, now.song.track.title)
                now.running -> getString(R.string.buttons_pause)
                else -> getString(R.string.buttons_play)
            }
        }
    }

    private fun showHint(now: DiscPlayer.Now) {
        val hint = when {
            now.finished -> R.string.disc_finished_hint
            now.waiting && now.index > 0 -> R.string.disc_start_next_hint
            now.waiting -> R.string.disc_start_hint
            now.slept -> R.string.disc_slept
            else -> null
        }
        text(R.id.disc_hint).isVisible = hint != null
        // Not again on every tick: a screen reader would say it each time.
        val words = hint?.let(::getString) ?: return
        if (text(R.id.disc_hint).text.toString() != words) text(R.id.disc_hint).text = words
    }

    private fun showTime(now: DiscPlayer.Now) {
        val length = now.song.lengthMs
        findViewById<LinearProgressIndicator>(R.id.disc_progress).apply {
            max = length.toInt().coerceAtLeast(1)
            progress = now.positionMs.toInt()
        }
        text(R.id.disc_time).text = SongText.line(
            formatTotalDuration(now.positionMs, true),
            length.takeIf { it > 0 }?.let { formatTotalDuration(it, true) }
        )
    }

    private fun sideName(side: Int): String = if (player.disc?.format == DiscFormat.CD) {
        getString(R.string.disc_number, side + 1)
    } else {
        getString(R.string.disc_side, ('A' + side).toString())
    }

    companion object {
        private const val SECOND = 1000L

        fun open(context: Context, disc: Disc, album: Album) {
            GlobalContext.get().get<DiscPlayer>().choose(disc, album)
            context.startActivity(Intent(context, DiscActivity::class.java))
        }
    }
}
