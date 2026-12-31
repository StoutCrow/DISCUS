package org.moire.ultrasonic.adapters

import android.annotation.SuppressLint
import android.view.LayoutInflater
import android.view.Menu
import android.view.MenuItem
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.PopupMenu
import androidx.core.view.isVisible
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.Observer
import com.drakeet.multitype.ItemViewBinder
import org.koin.java.KoinJavaComponent
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.subsonic.ImageLoaderProvider

@Suppress("LongParameterList")
class TrackViewBinder(
    val onItemClick: (Track, Int) -> Unit,
    val onContextMenuClick: ((MenuItem, Track) -> Boolean)? = null,
    val checkable: Boolean,
    val draggable: Boolean,
    val lifecycleOwner: LifecycleOwner,
    val popupMenuFactory: PopupMenuFactory,
    val playback: PlaybackRepository,
    val activeServerProvider: ActiveServerProvider,
    val downloadManager: DownloadManager,
    val showPlayingInPlayOrder: Boolean = false,
    val menuLayout: Int = R.menu.context_menu_track,
    val prepareMenu: (Menu, Track) -> Unit = { _, _ -> },
    /** Checkboxes and tap-to-select stay hidden until [selectMode] is switched on. */
    val selectOnDemand: Boolean = false,
    /** Called by the sheet's "Select" row; the owner turns [selectMode] on. */
    val onSelectRequested: ((Track) -> Unit)? = null,
    /** Track numbers in place of covers, for the songs of one album. */
    var numbered: Boolean = false,
    /** A screen with its own dropdown (the queue) supplies it here; others get the sheet. */
    val createContextMenu: ((View, Track) -> PopupMenu)? = null
) : ItemViewBinder<Identifiable, TrackViewHolder>() {

    var startDrag: ((TrackViewHolder) -> Unit)? = null

    var selectMode = false

    private val checksShown: Boolean
        get() = checkable && (!selectOnDemand || selectMode)

    private val imageLoaderProvider by lazy {
        KoinJavaComponent.get<ImageLoaderProvider>(ImageLoaderProvider::class.java)
    }

    // Set our layout files
    val layout = if (showPlayingInPlayOrder) R.layout.list_item_queue else R.layout.list_item_track

    override fun onCreateViewHolder(inflater: LayoutInflater, parent: ViewGroup): TrackViewHolder =
        TrackViewHolder(
            inflater.inflate(layout, parent, false),
            playback,
            activeServerProvider,
            downloadManager
        )

    @SuppressLint("ClickableViewAccessibility")
    @Suppress("LongMethod")
    override fun onBindViewHolder(holder: TrackViewHolder, item: Identifiable) {
        val diffAdapter = adapter as BaseAdapter<*>

        val track = (item as? Track) ?: return

        // Remove observer before binding
        holder.observableChecked.removeObservers(lifecycleOwner)

        holder.setSong(
            song = track,
            checkable = checksShown,
            draggable = draggable,
            isSelected = diffAdapter.isSelected(track.longId),
            showPlayingInPlayOrder = showPlayingInPlayOrder,
            numbered = numbered
        )

        holder.itemView.setOnLongClickListener {
            if (onContextMenuClick != null && createContextMenu != null) {
                createContextMenu.invoke(holder.itemView, track)
                    .setOnMenuItemClickListener { menuItem ->
                        onContextMenuClick.invoke(menuItem, track)
                    }
            } else if (onContextMenuClick != null) {
                popupMenuFactory.showTrackSheet(
                    view = holder.itemView,
                    track = track,
                    layout = menuLayout,
                    loadCover = { cover ->
                        imageLoaderProvider.getImageLoader().loadImage(cover, track, false, 0)
                    },
                    onSelect = onSelectRequested?.takeIf { checkable && !track.isVideo }
                        ?.let { request -> { request(track) } },
                    prepareMenu = { menu -> prepareMenu(menu, track) },
                    onClick = { menuItem -> onContextMenuClick.invoke(menuItem, track) }
                )
            } else {
                // Minimize or maximize the Text view (if song title is very long)
                if (!track.isDirectory) {
                    holder.maximizeOrMinimize()
                }
            }

            true
        }

        holder.more?.isVisible = onContextMenuClick != null && !checksShown
        holder.more?.setOnClickListener { holder.itemView.performLongClick() }

        holder.itemView.setOnClickListener {
            if (checksShown && !track.isVideo) {
                val nowChecked = !holder.check.isChecked
                holder.isChecked = nowChecked
            } else {
                onItemClick(track, holder.bindingAdapterPosition)
            }
        }

        holder.drag.setOnTouchListener { _, event ->
            if (event.action == MotionEvent.ACTION_DOWN) {
                startDrag?.invoke(holder)
            }
            false
        }

        // Notify the adapter of selection changes
        holder.observableChecked.observe(
            lifecycleOwner
        ) { isCheckedNow ->
            if (isCheckedNow) {
                diffAdapter.notifySelected(holder.entry!!.longId)
            } else {
                diffAdapter.notifyUnselected(holder.entry!!.longId)
            }
        }

        // Listen to changes in selection status and update ourselves
        // One observer per row: a rebind replaces it instead of piling up another one.
        holder.selectionObserver?.let(diffAdapter.selectionRevision::removeObserver)
        val selectionObserver = Observer<Int> {
            val newStatus = diffAdapter.isSelected(track.longId)

            if (newStatus != holder.check.isChecked) holder.check.isChecked = newStatus
        }
        holder.selectionObserver = selectionObserver
        diffAdapter.selectionRevision.observe(lifecycleOwner, selectionObserver)
    }

    override fun onViewRecycled(holder: TrackViewHolder) {
        holder.selectionObserver?.let {
            (adapter as? BaseAdapter<*>)?.selectionRevision?.removeObserver(it)
        }
        holder.selectionObserver = null
        holder.dispose()
        super.onViewRecycled(holder)
    }
}
