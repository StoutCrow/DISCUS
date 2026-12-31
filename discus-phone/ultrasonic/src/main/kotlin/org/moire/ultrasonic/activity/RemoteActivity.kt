/*
 * RemoteActivity.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.content.Context
import android.content.Intent
import android.graphics.BitmapFactory
import android.os.Bundle
import android.os.SystemClock
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.isGone
import androidx.core.view.isInvisible
import androidx.core.view.isVisible
import androidx.core.view.updatePadding
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.button.MaterialButton
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.materialswitch.MaterialSwitch
import com.google.android.material.slider.Slider
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.ActionSheet
import org.moire.ultrasonic.adapters.RemoteQueueAdapter
import org.moire.ultrasonic.adapters.SheetAction
import org.moire.ultrasonic.adapters.SheetContent
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.link.DeviceLink
import org.moire.ultrasonic.link.HandoffSong
import org.moire.ultrasonic.link.LinkMessage.Repeat
import org.moire.ultrasonic.link.PairedDevice
import org.moire.ultrasonic.link.PcRemote
import org.moire.ultrasonic.link.RemoteState
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.PlaybackBackend
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.util.FormatUtil.formatTotalDuration
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.UiUtil.toast
import timber.log.Timber

/** Shows and controls what a paired PC or Subsonic Jukebox plays. */
class RemoteActivity : AppCompatActivity() {
    private val link: DeviceLink by inject()
    private val activeServerProvider: ActiveServerProvider by inject()
    private val musicServiceFactory: MusicServiceFactory by inject()
    private val playbackRepository: PlaybackRepository by inject()
    private val deviceId get() = intent.getStringExtra(ID).orEmpty()
    private val remote by lazy {
        PcRemote(link, deviceId, SystemClock::elapsedRealtime)
    }
    private val pc get() = intent.getStringExtra(NAME).orEmpty()
    private val queue by lazy {
        RemoteQueueAdapter(remote::need, remote::jump, ::showSheet)
    }
    private val place by lazy { findViewById<Slider>(R.id.remote_place) }
    private val volume by lazy { findViewById<Slider>(R.id.remote_volume) }
    private lateinit var jukeboxSwitch: MaterialSwitch
    private var updatingJukebox = false

    /** Which slider is under the finger: it must not move by itself. */
    private var held: Slider? = null
    private var shownCover: ByteArray? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        setContentView(R.layout.remote)
        ViewCompat.setOnApplyWindowInsetsListener(findViewById(R.id.remote_page)) { page, insets ->
            val bars = insets.getInsets(
                WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout()
            )
            page.updatePadding(bars.left, bars.top, bars.right, bars.bottom)
            insets
        }
        remote.onRefused = { refusal ->
            toast(
                getString(
                    if (refusal == PcRemote.Refusal.QUEUE_CHANGED) {
                        R.string.remote_queue_changed
                    } else {
                        R.string.remote_no
                    }
                ),
                this
            )
        }
        setButtons()
        setSliders()
        setupJukeboxRow()
        if (deviceId.isEmpty()) {
            text(R.id.remote_title).text = getString(R.string.remote_title)
            findViewById<View>(R.id.remote_queue_button).isGone = true
            findViewById<View>(R.id.remote_message).isGone = true
            findViewById<View>(R.id.remote_player).isGone = true
        }
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                launch {
                    playbackRepository.snapshot.collect { snapshot ->
                        updatingJukebox = true
                        jukeboxSwitch.isChecked = snapshot.backend == PlaybackBackend.JUKEBOX
                        updatingJukebox = false
                    }
                }
                if (deviceId.isNotEmpty()) {
                    launch { remote.follow() }
                    launch { remote.view.collect(::show) }
                    while (true) {
                        showPlace(remote.view.value)
                        delay(PLACE_MS)
                    }
                }
            }
        }
    }

    private fun setupJukeboxRow() {
        val density = resources.displayMetrics.density
        val padH = (20 * density).toInt()
        jukeboxSwitch = MaterialSwitch(this).apply {
            layoutParams = LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT)
            minHeight = (56 * density).toInt()
            setPadding(padH, 0, padH, 0)
            text = "Server speakers (Jukebox)"
            isGone = true
            setOnCheckedChangeListener { _, checked ->
                if (updatingJukebox) return@setOnCheckedChangeListener
                val target = if (checked) PlaybackBackend.JUKEBOX else PlaybackBackend.LOCAL
                lifecycleScope.launch { playbackRepository.setBackend(target) }
                toast(
                    getString(
                        if (checked) R.string.download_jukebox_on else R.string.download_jukebox_off
                    ),
                    this@RemoteActivity
                )
            }
        }
        findViewById<LinearLayout>(R.id.remote_page).addView(jukeboxSwitch, 1)
        if (!activeServerProvider.isOffline()) {
            lifecycleScope.launch {
                val available = withContext(Dispatchers.IO) {
                    runCatching { musicServiceFactory.getMusicService().isJukeboxAvailable() }
                        .onFailure { Timber.e(it) }
                        .getOrDefault(false)
                }
                jukeboxSwitch.isVisible = available
            }
        }
    }

    override fun onStart() {
        super.onStart()
        if (deviceId.isNotEmpty()) link.start()
    }

    override fun onStop() {
        super.onStop()
        if (deviceId.isNotEmpty()) link.stop()
    }

    private fun setButtons() {
        on(R.id.remote_close) { finish() }
        on(R.id.remote_again) { remote.ask() }
        on(R.id.remote_previous) { remote.skip(forward = false) }
        on(R.id.remote_next) { remote.skip(forward = true) }
        on(R.id.remote_play) { remote.view.value.state?.let { remote.play(!it.playing) } }
        on(R.id.remote_shuffle) { remote.view.value.state?.let { remote.shuffle(!it.shuffle) } }
        on(R.id.remote_repeat) {
            remote.view.value.state?.let {
                remote.repeat(Repeat.entries[(it.repeat.ordinal + 1) % Repeat.entries.size])
            }
        }
        val list = findViewById<RecyclerView>(R.id.remote_queue)
        list.layoutManager = LinearLayoutManager(this)
        list.adapter = queue
        findViewById<MaterialButton>(R.id.remote_queue_button)
            .addOnCheckedChangeListener { _, on ->
                list.isVisible = on
                val at = remote.view.value.state?.index ?: -1
                if (on && at >= 0) list.scrollToPosition(at)
            }
    }

    private fun on(button: Int, act: () -> Unit) =
        findViewById<View>(button).setOnClickListener { act() }

    private fun setSliders() {
        val touch = object : Slider.OnSliderTouchListener {
            override fun onStartTrackingTouch(slider: Slider) {
                held = slider
            }

            override fun onStopTrackingTouch(slider: Slider) {
                held = null
                if (slider === place) remote.seek(slider.value.toLong())
            }
        }
        place.addOnSliderTouchListener(touch)
        volume.addOnSliderTouchListener(touch)
        place.addOnChangeListener { _, value, byUser ->
            if (!byUser) return@addOnChangeListener
            // By a screen reader or the arrow keys there is no letting go.
            if (held == null) remote.seek(value.toLong()) else showTime(value.toLong())
        }
        volume.addOnChangeListener { _, value, byUser ->
            if (byUser) lifecycleScope.launch { remote.volume(value.toInt()) }
        }
    }

    private fun show(view: PcRemote.View) {
        val state = view.state
        val isOpen = view.contact == PcRemote.Contact.OPEN && state != null
        findViewById<View>(R.id.remote_player).isVisible = isOpen
        text(R.id.remote_title).text = if (isOpen) getString(R.string.remote_on, pc) else pc
        findViewById<View>(R.id.remote_queue_button).isVisible = isOpen
        findViewById<View>(R.id.remote_message).isGone = isOpen
        if (!isOpen) return showContact(view.contact)
        text(R.id.remote_song).text = state.song?.title ?: getString(R.string.remote_nothing)
        text(R.id.remote_artist).text = if (state.problem) {
            getString(R.string.remote_problem)
        } else {
            SongText.line(SongText.artists(state.song?.artist), state.song?.album)
        }
        showButtons(state)
        if (held !== volume) volume.value = state.volume.toFloat()
        showCover(view.cover?.second)
        showPlace(view)
        queue.show(view)
    }

    private fun showContact(contact: PcRemote.Contact) {
        text(R.id.remote_text).text = getString(
            when (contact) {
                PcRemote.Contact.NOT_ALLOWED -> R.string.remote_not_allowed
                PcRemote.Contact.TOO_OLD -> R.string.remote_too_old
                else -> R.string.remote_looking
            },
            pc
        )
        findViewById<View>(R.id.remote_again).isVisible =
            contact == PcRemote.Contact.NOT_ALLOWED
    }

    private fun showButtons(state: RemoteState) {
        button(
            R.id.remote_play,
            if (state.playing) R.drawable.media_pause else R.drawable.media_start,
            if (state.playing) R.string.buttons_pause else R.string.buttons_play
        )
        val (icon, words) = when (state.repeat) {
            Repeat.OFF -> R.drawable.media_repeat_off to R.string.remote_repeat_off
            Repeat.ALL -> R.drawable.media_repeat_all to R.string.remote_repeat_all
            Repeat.ONE -> R.drawable.media_repeat_one to R.string.remote_repeat_one
        }
        button(R.id.remote_repeat, icon, words).alpha =
            if (state.repeat == Repeat.OFF) FAINT else 1f
        findViewById<View>(R.id.remote_shuffle).apply {
            alpha = if (state.shuffle) 1f else FAINT
            isSelected = state.shuffle
        }
    }

    private fun button(id: Int, icon: Int, words: Int) = findViewById<MaterialButton>(id).apply {
        setIconResource(icon)
        contentDescription = getString(words)
    }

    private fun showCover(picture: ByteArray?) {
        if (picture === shownCover) return
        shownCover = picture
        val cover = findViewById<ImageView>(R.id.remote_cover)
        val bitmap = picture?.let { BitmapFactory.decodeByteArray(it, 0, it.size) }
        if (bitmap == null) {
            cover.setImageResource(R.drawable.ic_library_album)
        } else {
            cover.setImageBitmap(bitmap)
        }
        cover.alpha = if (bitmap == null) FAINT else 1f
    }

    private fun showPlace(view: PcRemote.View) {
        val state = view.state ?: return
        place.isInvisible = !state.canSeek
        if (held === place) return
        val at = state.positionAfter(SystemClock.elapsedRealtime() - view.saidAt)
        if (state.canSeek) {
            // Never a value outside of the slider, not even between the two lines.
            place.value = 0f
            place.valueTo = state.durationMs.toFloat()
            place.value = at.toFloat().coerceIn(0f, place.valueTo)
        }
        showTime(at)
    }

    private fun showTime(at: Long) {
        val length = remote.view.value.state?.durationMs?.takeIf { it > 0 }
        text(R.id.remote_time).text = SongText.line(
            formatTotalDuration(at, true),
            length?.let { formatTotalDuration(it, true) }
        )
    }

    private fun showSheet(index: Int, song: HandoffSong) {
        val current = remote.view.value.state?.index ?: -1
        ActionSheet.show(
            this,
            SheetContent(
                title = song.title,
                subtitle = SongText.artists(song.artist),
                loadCover = { it.isGone = true },
                primary = buildList {
                    if (index != current) {
                        val next = if (index < current) current else current + 1
                        add(
                            SheetAction(getString(R.string.remote_play_next)) {
                                remote.move(index, next)
                            }
                        )
                    }
                    add(SheetAction(getString(R.string.remote_remove)) { remote.remove(index) })
                },
                more = emptyList()
            )
        )
    }

    private fun text(id: Int) = findViewById<TextView>(id)

    companion object {
        private const val ID = "id"
        private const val NAME = "name"
        private const val PLACE_MS = 500L
        private const val FAINT = 0.5f

        /** With more than one PC the user picks. */
        fun open(context: Context, devices: List<PairedDevice>) {
            if (devices.isEmpty()) {
                return context.startActivity(Intent(context, RemoteActivity::class.java))
            }
            if (devices.size == 1) return open(context, devices.single())
            MaterialAlertDialogBuilder(context)
                .setTitle(R.string.remote_title)
                .setItems(devices.map { it.name }.toTypedArray()) { _, which ->
                    open(context, devices[which])
                }
                .show()
        }

        private fun open(context: Context, device: PairedDevice) = context.startActivity(
            Intent(context, RemoteActivity::class.java)
                .putExtra(ID, device.id).putExtra(NAME, device.name)
        )
    }
}
