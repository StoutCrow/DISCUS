/*
 * MixtapeSheet.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.content.Context
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.LinearLayout
import android.widget.TextView
import androidx.core.widget.NestedScrollView
import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import androidx.media3.common.Player
import com.google.android.material.R as MaterialR
import com.google.android.material.bottomsheet.BottomSheetDialog
import com.google.android.material.button.MaterialButton
import com.google.android.material.button.MaterialButtonToggleGroup
import com.google.android.material.color.MaterialColors
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.textfield.TextInputEditText
import com.google.android.material.textfield.TextInputLayout
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.core.context.GlobalContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.LocalPlaylists
import org.moire.ultrasonic.data.OverlayPlaylists
import org.moire.ultrasonic.data.isLocalPlaylistId
import org.moire.ultrasonic.data.isOverlayPlaylistId
import org.moire.ultrasonic.domain.Playlist
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.AllSongs
import org.moire.ultrasonic.service.FoundList
import org.moire.ultrasonic.service.MadeList
import org.moire.ultrasonic.service.MadeLists
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.PhoneMixtapes
import org.moire.ultrasonic.service.PlaybackQueueActions
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.service.TapeBalancer
import org.moire.ultrasonic.service.TapeDeck
import org.moire.ultrasonic.service.isMadeListId
import org.moire.ultrasonic.service.isSmartListId
import org.moire.ultrasonic.util.UiUtil.toast
import org.moire.ultrasonic.util.toTrack

/** Bottom sheet to browse, create (with Side A/B balancing), and play cassette mixtapes. */
class MixtapeSheet(
    private val fragment: Fragment,
    private val phoneMixtapes: PhoneMixtapes = PhoneMixtapes()
) {
    private val context: Context = fragment.requireContext()
    private val pad = (PADDING_DP * context.resources.displayMetrics.density).toInt()
    private val smallGap = (SMALL_GAP_DP * context.resources.displayMetrics.density).toInt()

    fun show() {
        val koin = GlobalContext.get()
        val allSongs: AllSongs = koin.get()
        val madeLists: MadeLists = koin.get()
        val playback: PlaybackRepository = koin.get()
        val queue: PlaybackQueueActions = koin.get()

        val dialog = BottomSheetDialog(context)
        val body = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(pad, pad / 2, pad, pad)
        }
        dialog.setContentView(NestedScrollView(context).apply { addView(body) })
        dialog.show()

        renderContent(dialog, body, allSongs, madeLists, playback, queue)
    }

    private fun renderContent(
        dialog: BottomSheetDialog,
        body: LinearLayout,
        allSongs: AllSongs,
        madeLists: MadeLists,
        playback: PlaybackRepository,
        queue: PlaybackQueueActions
    ) {
        body.removeAllViews()
        addHeading(body, "Mixtapes", MaterialR.attr.textAppearanceTitleLarge)
        addBodyText(
            body,
            "Two sides of the same coin: a playlist with Side A/B tape limits.",
            quiet = true
        )

        val queueTracks = playback.snapshot.value.queueInPlayOrder
            .map { it.mediaItem.toTrack() }
            .filter { !it.isVideo }

        addCreateSection(dialog, body, queueTracks, allSongs, playback, queue)
        addHeading(body, "Saved Mixtapes", MaterialR.attr.textAppearanceTitleMedium)

        val loading = addBodyText(body, "Loading mixtapes...", quiet = true)
        fragment.viewLifecycleOwner.lifecycleScope.launch {
            val phone = phoneMixtapes.list()
            val disctop = withContext(Dispatchers.IO) {
                madeLists.list().mapNotNull { madeLists.find(it.id) }
            }
            body.removeView(loading)
            if (phone.isEmpty() && disctop.isEmpty()) {
                addBodyText(body, "No mixtapes yet. Create one from your queue or library.", true)
                return@launch
            }
            phone.forEach { tape ->
                addPhoneTapeRow(dialog, body, tape, allSongs, playback, queue) {
                    renderContent(dialog, body, allSongs, madeLists, playback, queue)
                }
            }
            disctop.forEach { found ->
                addDisctopTapeRow(dialog, body, found, playback, queue)
            }
        }
    }

    private fun addCreateSection(
        dialog: BottomSheetDialog,
        body: LinearLayout,
        queueTracks: List<Track>,
        allSongs: AllSongs,
        playback: PlaybackRepository,
        queue: PlaybackQueueActions
    ) {
        val nameInput = TextInputEditText(context).apply { hint = "Mixtape name" }
        body.addView(
            TextInputLayout(context).apply { addView(nameInput) },
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )

        val noteInput = TextInputEditText(context).apply { hint = "Note (optional)" }
        body.addView(
            TextInputLayout(context).apply { addView(noteInput) },
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )

        var selectedMinutes = TapeBalancer.DEFAULT_TAPE_MINUTES
        val balancePreview = addBodyText(body, "", quiet = true)
        val lengthGroup = MaterialButtonToggleGroup(context).apply {
            isSingleSelection = true
            isSelectionRequired = true
        }
        val buttonsByMinutes = TAPE_LENGTHS.associateWith { mins ->
            MaterialButton(
                context,
                null,
                MaterialR.attr.materialButtonOutlinedStyle
            ).apply {
                text = "${mins}m"
                id = android.view.View.generateViewId()
                lengthGroup.addView(this)
            }
        }
        buttonsByMinutes[selectedMinutes]?.let { lengthGroup.check(it.id) }

        fun updatePreview(source: List<Track>) {
            if (source.isEmpty()) {
                balancePreview.text = "Source: library songs (auto-balanced on save)"
                return
            }
            val balanced = TapeBalancer.balance(source, selectedMinutes)
            val capMin = balanced.sideCapacitySeconds / SECONDS_PER_MINUTE
            val aMin = balanced.sideASeconds / SECONDS_PER_MINUTE
            val bMin = balanced.sideBSeconds / SECONDS_PER_MINUTE
            val overflowText = if (balanced.overflow.isNotEmpty()) {
                " • ${balanced.overflow.size} overflow"
            } else {
                ""
            }
            balancePreview.text =
                "Side A: ${aMin}m/${capMin}m (${balanced.sideA.size}) • " +
                "Side B: ${bMin}m/${capMin}m (${balanced.sideB.size})$overflowText"
        }

        updatePreview(queueTracks)
        lengthGroup.addOnButtonCheckedListener { _, checkedId, isChecked ->
            if (!isChecked) return@addOnButtonCheckedListener
            selectedMinutes = buttonsByMinutes.entries
                .firstOrNull { it.value.id == checkedId }?.key ?: TapeBalancer.DEFAULT_TAPE_MINUTES
            updatePreview(queueTracks)
        }
        body.addView(
            lengthGroup,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )

        val createButton = MaterialButton(context).apply {
            text = if (queueTracks.isNotEmpty()) {
                "Save & Play Queue as Mixtape"
            } else {
                "Create & Play from Library"
            }
            setOnClickListener {
                isEnabled = false
                val name = nameInput.text?.toString().orEmpty()
                val note = noteInput.text?.toString().orEmpty()
                fragment.viewLifecycleOwner.lifecycleScope.launch {
                    val pool = withContext(Dispatchers.IO) {
                        queueTracks.ifEmpty { allSongs.load().take(FALLBACK_TRACK_LIMIT) }
                    }
                    if (pool.isEmpty()) {
                        toast(fragment.getString(R.string.radio_failed), context)
                        isEnabled = true
                        return@launch
                    }
                    val (made, overflow) = phoneMixtapes.create(
                        name = name,
                        note = note,
                        minutes = selectedMinutes,
                        colour = null,
                        tracks = pool
                    )
                    val found = phoneMixtapes.resolve(made, pool)
                    playTape(found, playback, queue)
                    if (overflow.isNotEmpty()) {
                        toast("${overflow.size} tracks did not fit on the tape", context)
                    }
                    dialog.dismiss()
                }
            }
        }
        body.addView(
            createButton,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )

        val importButton = MaterialButton(
            context,
            null,
            MaterialR.attr.materialButtonOutlinedStyle
        ).apply {
            text = "Import from Playlist"
            setOnClickListener {
                importFromPlaylist(
                    dialog = dialog,
                    defaultName = nameInput.text?.toString().orEmpty(),
                    minutes = selectedMinutes,
                    playback = playback,
                    queue = queue
                )
            }
        }
        body.addView(
            importButton,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )
    }

    private fun addPhoneTapeRow(
        dialog: BottomSheetDialog,
        body: LinearLayout,
        tape: MadeList,
        allSongs: AllSongs,
        playback: PlaybackRepository,
        queue: PlaybackQueueActions,
        onDeleted: () -> Unit
    ) {
        val minutes = tape.tape?.minutes ?: TapeBalancer.DEFAULT_TAPE_MINUTES
        val summary = "${tape.name} (${minutes}m • A:${tape.sideA.size} B:${tape.sideB.size})"
        val row = LinearLayout(context).apply {
            orientation = LinearLayout.HORIZONTAL
        }
        val playButton = MaterialButton(
            context,
            null,
            MaterialR.attr.materialButtonOutlinedStyle
        ).apply {
            text = summary
            setOnClickListener {
                fragment.viewLifecycleOwner.lifecycleScope.launch {
                    val available = withContext(Dispatchers.IO) { allSongs.load() }
                    val found = phoneMixtapes.resolve(tape, available)
                    if (found.songs.isEmpty()) {
                        toast(fragment.getString(R.string.radio_failed), context)
                        return@launch
                    }
                    playTape(found, playback, queue)
                    dialog.dismiss()
                }
            }
        }
        val queueButton = MaterialButton(
            context,
            null,
            MaterialR.attr.materialButtonOutlinedStyle
        ).apply {
            text = "Queue"
            setOnClickListener {
                fragment.viewLifecycleOwner.lifecycleScope.launch {
                    val available = withContext(Dispatchers.IO) { allSongs.load() }
                    val tracks = phoneMixtapes.toTracks(tape, available)
                    if (tracks.isEmpty()) {
                        toast(fragment.getString(R.string.radio_failed), context)
                        return@launch
                    }
                    TapeDeck.clear()
                    queue.add(tracks, QueueInsertionMode.CLEAR, autoPlay = false)
                    toast("Queued ${tracks.size} tracks as playlist", context)
                    dialog.dismiss()
                }
            }
        }
        val deleteButton = MaterialButton(
            context,
            null,
            MaterialR.attr.materialButtonOutlinedStyle
        ).apply {
            text = "Delete"
            setOnClickListener {
                phoneMixtapes.delete(tape.id)
                onDeleted()
            }
        }
        row.addView(playButton, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        row.addView(
            queueButton,
            LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginStart = smallGap }
        )
        row.addView(
            deleteButton,
            LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginStart = smallGap }
        )
        body.addView(
            row,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )
    }

    private fun addDisctopTapeRow(
        dialog: BottomSheetDialog,
        body: LinearLayout,
        found: FoundList,
        playback: PlaybackRepository,
        queue: PlaybackQueueActions
    ) {
        val minutes = found.list.tape?.minutes ?: TapeBalancer.DEFAULT_TAPE_MINUTES
        val button = MaterialButton(
            context,
            null,
            MaterialR.attr.materialButtonOutlinedStyle
        ).apply {
            text = "${found.list.name} (${minutes}m • A:${found.sideA.size} B:${found.sideB.size})"
            setOnClickListener {
                fragment.viewLifecycleOwner.lifecycleScope.launch {
                    if (found.songs.isEmpty()) {
                        toast(fragment.getString(R.string.radio_failed), context)
                        return@launch
                    }
                    playTape(found, playback, queue)
                    dialog.dismiss()
                }
            }
        }
        body.addView(
            button,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )
    }

    private fun importFromPlaylist(
        dialog: BottomSheetDialog,
        defaultName: String,
        minutes: Int,
        playback: PlaybackRepository,
        queue: PlaybackQueueActions
    ) {
        val koin = GlobalContext.get()
        val activeServerProvider: ActiveServerProvider = koin.get()
        val musicServiceFactory: MusicServiceFactory = koin.get()
        val localPlaylists: LocalPlaylists = koin.get()
        val overlayPlaylists: OverlayPlaylists = koin.get()

        fragment.viewLifecycleOwner.lifecycleScope.launch {
            val playlists = withContext(Dispatchers.IO) {
                val server = if (activeServerProvider.isOffline()) {
                    emptyList()
                } else {
                    runCatching { musicServiceFactory.getMusicService().getPlaylists(false) }
                        .getOrDefault(emptyList())
                }
                val local = runCatching { localPlaylists.list() }.getOrDefault(emptyList())
                val overlay = runCatching { overlayPlaylists.list() }.getOrDefault(emptyList())
                (server + local + overlay).filterNot { isMadeListId(it.id) || isSmartListId(it.id) }
            }
            if (playlists.isEmpty()) {
                toast("No playlists available", context)
                return@launch
            }
            MaterialAlertDialogBuilder(context)
                .setTitle("Import from Playlist")
                .setItems(playlists.map { it.name }.toTypedArray()) { _, which ->
                    val chosen = playlists[which]
                    convertPlaylistToMixtape(
                        dialog, chosen, defaultName, minutes,
                        musicServiceFactory, localPlaylists, overlayPlaylists,
                        playback, queue
                    )
                }
                .show()
        }
    }

    @Suppress("LongParameterList")
    private fun convertPlaylistToMixtape(
        dialog: BottomSheetDialog,
        playlist: Playlist,
        defaultName: String,
        minutes: Int,
        musicServiceFactory: MusicServiceFactory,
        localPlaylists: LocalPlaylists,
        overlayPlaylists: OverlayPlaylists,
        playback: PlaybackRepository,
        queue: PlaybackQueueActions
    ) {
        fragment.viewLifecycleOwner.lifecycleScope.launch {
            val tracks = withContext(Dispatchers.IO) {
                val raw = when {
                    isOverlayPlaylistId(playlist.id) -> overlayPlaylists.tracks(playlist.id)

                    isLocalPlaylistId(playlist.id) -> localPlaylists.tracks(playlist.id)

                    else -> runCatching {
                        musicServiceFactory.getMusicService()
                            .getPlaylist(playlist.id, playlist.name)
                            .getTracks()
                    }.getOrDefault(emptyList())
                }
                raw.filter { !it.isVideo }
            }
            if (tracks.isEmpty()) {
                toast(fragment.getString(R.string.playlist_empty), context)
                return@launch
            }
            val tapeName = defaultName.trim().ifEmpty { playlist.name }
            val (made, overflow) = phoneMixtapes.fromTracks(tapeName, tracks, minutes)
            val found = phoneMixtapes.resolve(made, tracks)
            playTape(found, playback, queue)
            if (overflow.isNotEmpty()) {
                toast("${overflow.size} tracks did not fit on the tape", context)
            }
            dialog.dismiss()
        }
    }

    private suspend fun playTape(
        found: FoundList,
        playback: PlaybackRepository,
        queue: PlaybackQueueActions
    ) {
        TapeDeck.put(found)
        playback.setShuffleModeEnabled(false)
        playback.setRepeatMode(Player.REPEAT_MODE_OFF)
        queue.add(found.songs, QueueInsertionMode.CLEAR, autoPlay = true)
    }

    private fun addHeading(body: LinearLayout, text: String, attr: Int) {
        val view = TextView(context).apply {
            this.text = text
            setTextAppearance(resolveAttr(attr))
        }
        body.addView(
            view,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = pad / 2 }
        )
    }

    private fun addBodyText(body: LinearLayout, text: String, quiet: Boolean): TextView {
        val view = TextView(context).apply {
            this.text = text
            if (quiet) {
                setTextColor(
                    MaterialColors.getColor(this, MaterialR.attr.colorOnSurfaceVariant)
                )
            }
        }
        body.addView(
            view,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )
        return view
    }

    private fun resolveAttr(attr: Int): Int {
        val out = android.util.TypedValue()
        context.theme.resolveAttribute(attr, out, true)
        return out.resourceId
    }

    private companion object {
        const val PADDING_DP = 20
        const val SMALL_GAP_DP = 8
        const val SECONDS_PER_MINUTE = 60
        const val FALLBACK_TRACK_LIMIT = 40
        val TAPE_LENGTHS = listOf(45, 60, 90, 120)
    }
}
