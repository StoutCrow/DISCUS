/*
 * EventFragment.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.fragment

import android.content.res.Resources
import android.os.Bundle
import android.text.InputType
import android.view.Menu
import android.view.MenuInflater
import android.view.MenuItem
import android.view.View
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.ImageView
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.annotation.StringRes
import androidx.core.view.MenuHost
import androidx.core.view.MenuProvider
import androidx.fragment.app.Fragment
import androidx.lifecycle.Lifecycle
import androidx.navigation.fragment.findNavController
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import coil3.load
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import org.koin.android.ext.android.inject
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.AirRowBinder
import org.moire.ultrasonic.adapters.BaseAdapter
import org.moire.ultrasonic.adapters.PictureRowBinder
import org.moire.ultrasonic.adapters.SectionBinder
import org.moire.ultrasonic.diary.DiaryPicture
import org.moire.ultrasonic.diary.DiarySong
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.model.DiaryModel
import org.moire.ultrasonic.service.PlaybackQueueActions
import org.moire.ultrasonic.util.UiUtil.toast

/** One concert or event: what it was, the songs that were played, and its tickets and photos. */
class EventFragment : Fragment(R.layout.diary) {
    private val model: DiaryModel by viewModel()
    private val playbackQueue: PlaybackQueueActions by inject()
    private val event get() = arguments?.getString(EVENT).orEmpty()
    private var isTicket = false

    private val pick = registerForActivityResult(
        ActivityResultContracts.PickMultipleVisualMedia(MOST)
    ) { found -> if (found.isNotEmpty()) model.add(event, found, isTicket) }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        val rows = BaseAdapter<Identifiable>()
        rows.register(SectionBinder { onSection(it.title) })
        rows.register(AirRowBinder(::play, ::play))
        rows.register(PictureRowBinder(::show))
        view.findViewById<RecyclerView>(R.id.diary_list).apply {
            layoutManager = LinearLayoutManager(context)
            adapter = rows
        }
        FragmentTitle.setTitle(this, R.string.diary_title)
        model.page(event).observe(viewLifecycleOwner) { page ->
            model.entry(event)?.let { FragmentTitle.setTitle(this, it.event.name) }
            rows.submitList(page.orEmpty())
        }
        model.failed.observe(viewLifecycleOwner) { toast(R.string.disc_not_saved) }
        (requireActivity() as MenuHost).addMenuProvider(
            RemoveMenu(),
            viewLifecycleOwner,
            Lifecycle.State.RESUMED
        )
    }

    private inner class RemoveMenu : MenuProvider {
        private var item: MenuItem? = null

        override fun onCreateMenu(menu: Menu, menuInflater: MenuInflater) {
            item = menu.add(R.string.diary_remove)
        }

        override fun onMenuItemSelected(menuItem: MenuItem): Boolean {
            if (menuItem !== item) return false
            confirm(R.string.diary_remove_ask) {
                model.change { remove(event) }
                findNavController().popBackStack()
            }
            return true
        }
    }

    private fun confirm(@StringRes question: Int, onYes: () -> Unit) {
        MaterialAlertDialogBuilder(requireContext())
            .setMessage(question)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.loan_remove) { _, _ -> onYes() }
            .show()
    }

    private fun onSection(@StringRes title: Int) {
        val entry = model.entry(event) ?: return
        when (title) {
            R.string.diary_about -> EventForm.show(requireContext(), entry.event) { model.save(it) }
            R.string.diary_songs -> editSongs(entry.songs)
            R.string.diary_pictures -> addPictures()
        }
    }

    private fun play(song: Any) {
        val (tracks, from) = model.playable(song as Int)
        playbackQueue.playIn(this, tracks, from)
    }

    private fun editSongs(songs: List<DiarySong>) = askText(
        R.string.diary_songs,
        R.string.diary_songs_hint,
        DiarySong.text(songs),
        LINES
    ) { model.save(event, DiarySong.read(it, songs)) }

    private fun addPictures() {
        val kinds = arrayOf(R.string.diary_photo, R.string.diary_ticket).map(::getString)
        MaterialAlertDialogBuilder(requireContext())
            .setTitle(R.string.diary_pictures)
            .setItems(kinds.toTypedArray()) { _, at ->
                isTicket = at == 1
                pick.launch(
                    PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly)
                )
            }
            .show()
    }

    /** The whole picture, and what can be done with it. */
    private fun show(picture: DiaryPicture) {
        val image = ImageView(requireContext()).apply {
            adjustViewBounds = true
            contentDescription = picture.caption
            maxHeight = Resources.getSystem().displayMetrics.heightPixels * 2 / THIRDS
            load(picture.file)
        }
        MaterialAlertDialogBuilder(requireContext())
            .setView(image)
            .setPositiveButton(R.string.air_close, null)
            .setNeutralButton(R.string.loan_remove) { _, _ ->
                confirm(R.string.diary_remove_picture) { model.change { remove(picture) } }
            }
            .setNegativeButton(R.string.diary_caption) { _, _ ->
                askText(R.string.diary_caption, null, picture.caption.orEmpty(), 1) { text ->
                    model.change { caption(picture, text.trim().ifEmpty { null }) }
                }
            }
            .show()
    }

    private fun askText(
        @StringRes title: Int,
        @StringRes about: Int?,
        text: String,
        lines: Int,
        onDone: (String) -> Unit
    ) {
        val field = EditText(requireContext()).apply {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_CAP_SENTENCES or
                if (lines > 1) InputType.TYPE_TEXT_FLAG_MULTI_LINE else 0
            setText(text)
            minLines = lines
            maxLines = lines * 2
        }
        val side = resources.getDimensionPixelSize(R.dimen.liner_pad)
        val frame = FrameLayout(requireContext()).apply {
            setPadding(side, 0, side, 0)
            addView(field)
        }
        MaterialAlertDialogBuilder(requireContext())
            .setTitle(title)
            .setMessage(about?.let(::getString))
            .setView(frame)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.common_save) { _, _ -> onDone(field.text.toString()) }
            .show()
    }

    companion object {
        const val EVENT = "event"
        private const val MOST = 20
        private const val LINES = 6
        private const val THIRDS = 3
    }
}
