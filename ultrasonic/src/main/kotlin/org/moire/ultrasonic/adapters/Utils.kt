package org.moire.ultrasonic.adapters

import android.view.Menu
import android.view.MenuInflater
import android.view.MenuItem
import android.view.View
import android.widget.ImageView
import android.widget.PopupMenu
import android.widget.Toast
import androidx.fragment.app.Fragment
import androidx.fragment.app.findFragment
import androidx.lifecycle.findViewTreeLifecycleOwner
import androidx.lifecycle.lifecycleScope
import androidx.navigation.fragment.findNavController
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.java.KoinJavaComponent
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.fragment.PlaylistForm
import org.moire.ultrasonic.service.Mark
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.Taste
import org.moire.ultrasonic.view.TasteButtons
import timber.log.Timber

/**
 * Creates the context menus shown on long-press in the list views. Hides the
 * download and share actions while the app is in offline mode.
 */
class PopupMenuFactory(
    private val activeServerProvider: ActiveServerProvider,
    private val taste: Lazy<Taste>
) {

    fun createPopupMenu(view: View, layout: Int = R.menu.context_menu_artist): PopupMenu {
        val popup = inflatePopup(view, layout)
        popup.show()
        return popup
    }

    private fun inflatePopup(view: View, layout: Int): PopupMenu {
        val popup = PopupMenu(view.context, view)
        val inflater: MenuInflater = popup.menuInflater
        inflater.inflate(layout, popup.menu)

        val downloadMenuItem = popup.menu.findItem(R.id.menu_download)
        downloadMenuItem?.isVisible = !activeServerProvider.isOffline()

        var shareButton = popup.menu.findItem(R.id.menu_item_share)
        shareButton?.isVisible = !activeServerProvider.isOffline()

        shareButton = popup.menu.findItem(R.id.song_menu_share)
        shareButton?.isVisible = !activeServerProvider.isOffline()

        return popup
    }

    /**
     * Long-press sheet for a song. The rows run the same handlers as the old dropdown:
     * [onClick] receives the matching menu item of [layout].
     */
    @Suppress("LongParameterList")
    fun showTrackSheet(
        view: View,
        track: Track,
        layout: Int,
        loadCover: (ImageView) -> Unit,
        onSelect: (() -> Unit)?,
        prepareMenu: (Menu) -> Unit,
        onClick: (MenuItem) -> Boolean
    ) {
        val menu = inflatePopup(view, layout).menu.also(prepareMenu)
        val used = mutableSetOf<Int>()
        fun item(id: Int, label: Int? = null, icon: Int? = null): SheetAction? {
            val entry = menu.findItem(id)?.takeIf { it.isVisible } ?: return null
            used += id
            return SheetAction(
                label?.let(view.context::getString) ?: (entry.title ?: ""),
                icon
            ) { onClick(entry) }
        }

        val online = !activeServerProvider.isOffline()
        val primary = listOfNotNull(
            item(R.id.song_menu_play_next, icon = R.drawable.ic_play_next),
            item(R.id.song_menu_play_last, R.string.sheet_add_to_queue, R.drawable.ic_play_last),
            item(R.id.song_menu_start_mix, icon = R.drawable.ic_sheet_mix),
            if (online) {
                SheetAction(
                    view.context.getString(R.string.download_add_to_playlist),
                    R.drawable.ic_sheet_playlist_add
                ) { addToPlaylist(view, track) }
            } else {
                null
            },
            if (track.isDirectory) {
                null
            } else {
                SheetAction(
                    view.context.getString(R.string.download_menu_show_album),
                    R.drawable.ic_sheet_album
                ) { goToAlbum(view, track) }
            },
            item(R.id.song_menu_download, icon = R.drawable.ic_menu_download)
        )
        ActionSheet.show(
            view.context,
            SheetContent(
                title = track.title.orEmpty(),
                subtitle = track.artist,
                loadCover = loadCover,
                primary = primary,
                more = marksOf(view, track) + remaining(menu, used, onClick),
                select = onSelect?.let {
                    SheetAction(
                        view.context.getString(R.string.sheet_select),
                        R.drawable.ic_sheet_select,
                        it
                    )
                }
            )
        )
    }

    /** Like and dislike; a song with a heart has neither. */
    private fun marksOf(view: View, track: Track): List<SheetAction> {
        if (track.starred || track.isDirectory || track.isVideo) return emptyList()
        val now = taste.value.book.value.of(track)
        return Mark.entries.map { mark ->
            val icon = if (mark == Mark.LIKE) R.drawable.taste_like else R.drawable.taste_dislike
            SheetAction(view.context.getString(TasteButtons.label(mark, now)), icon) {
                view.findViewTreeLifecycleOwner()?.lifecycleScope?.launch(Dispatchers.IO) {
                    taste.value.toggle(track, mark)
                }
            }
        }
    }

    /** Long-press sheet for an album or artist. */
    @Suppress("LongParameterList")
    fun showCollectionSheet(
        view: View,
        title: CharSequence,
        subtitle: CharSequence?,
        loadCover: (ImageView) -> Unit,
        onClick: (MenuItem) -> Boolean
    ) {
        val menu = inflatePopup(view, R.menu.context_menu_collection).menu
        val used = mutableSetOf<Int>()
        fun item(id: Int, label: Int? = null, icon: Int? = null): SheetAction? {
            val entry = menu.findItem(id)?.takeIf { it.isVisible } ?: return null
            used += id
            return SheetAction(
                label?.let(view.context::getString) ?: (entry.title ?: ""),
                icon
            ) { onClick(entry) }
        }

        val primary = listOfNotNull(
            item(R.id.menu_play_now, R.string.sheet_play, R.drawable.ic_sheet_play),
            item(R.id.menu_shuffle, icon = R.drawable.ic_sheet_shuffle),
            item(R.id.menu_play_next, icon = R.drawable.ic_play_next),
            item(R.id.menu_play_last, R.string.sheet_add_to_queue, R.drawable.ic_play_last),
            item(R.id.menu_start_mix, icon = R.drawable.ic_sheet_mix),
            item(R.id.menu_download, icon = R.drawable.ic_menu_download)
        )
        ActionSheet.show(
            view.context,
            SheetContent(title, subtitle, loadCover, primary, remaining(menu, used, onClick))
        )
    }

    /** Long-press sheet for a playlist: the first rows of [layout], the others under "More". */
    fun showPlaylistSheet(
        view: View,
        title: CharSequence,
        layout: Int,
        loadCover: (ImageView) -> Unit,
        onClick: (MenuItem) -> Boolean
    ) {
        val rows = remaining(inflatePopup(view, layout).menu, emptySet(), onClick)
        ActionSheet.show(
            view.context,
            SheetContent(
                title,
                null,
                loadCover,
                rows.take(PLAYLIST_ROWS),
                rows.drop(PLAYLIST_ROWS)
            )
        )
    }

    private fun remaining(
        menu: Menu,
        used: Set<Int>,
        onClick: (MenuItem) -> Boolean
    ): List<SheetAction> = (0 until menu.size()).mapNotNull { menu.getItem(it) }
        .filter { it.isVisible && it.itemId !in used }
        .map { entry ->
            val icon = when (entry.itemId) {
                R.id.song_menu_pin, R.id.menu_pin -> R.drawable.ic_menu_pin
                R.id.song_menu_unpin, R.id.menu_unpin -> R.drawable.ic_menu_unpin
                R.id.song_menu_play_now, R.id.playlist_menu_play_now -> R.drawable.ic_sheet_play
                R.id.playlist_menu_play_shuffled -> R.drawable.ic_sheet_shuffle
                R.id.playlist_menu_start_mix -> R.drawable.ic_sheet_mix
                R.id.playlist_menu_download -> R.drawable.ic_menu_download
                R.id.playlist_menu_pin -> R.drawable.ic_menu_pin
                R.id.playlist_menu_unpin -> R.drawable.ic_menu_unpin
                else -> null
            }
            SheetAction((entry.title ?: ""), icon) { onClick(entry) }
        }

    private fun goToAlbum(view: View, track: Track) {
        val fragment = runCatching { view.findFragment<Fragment>() }.getOrNull() ?: return
        val albumId = if (activeServerProvider.shouldUseId3Tags()) track.albumId else track.parent
        if (albumId == null) return
        fragment.findNavController().navigate(
            NavigationGraphDirections.toTrackCollection(
                id = albumId,
                isAlbum = true,
                name = track.album,
                parentId = track.parent
            )
        )
    }

    private fun addToPlaylist(view: View, track: Track) {
        val fragment = runCatching { view.findFragment<Fragment>() }.getOrNull() ?: return
        val context = view.context
        fragment.viewLifecycleOwner.lifecycleScope.launch {
            val service = KoinJavaComponent.get<MusicServiceFactory>(
                MusicServiceFactory::class.java
            )
            val playlists = try {
                withContext(Dispatchers.IO) { service.getMusicService().getPlaylists(false) }
            } catch (all: Exception) {
                Timber.e(all)
                Toast.makeText(context, R.string.download_load_playlists_error, Toast.LENGTH_SHORT)
                    .show()
                return@launch
            }
            fun save(change: (MusicService) -> Unit) {
                fragment.viewLifecycleOwner.lifecycleScope.launch {
                    val message = try {
                        withContext(Dispatchers.IO) { change(service.getMusicService()) }
                        R.string.download_add_to_playlist_success
                    } catch (all: Exception) {
                        Timber.e(all)
                        R.string.download_add_to_playlist_error
                    }
                    Toast.makeText(context, message, Toast.LENGTH_SHORT).show()
                }
            }
            val names = listOf(context.getString(R.string.playlist_new)) + playlists.map { it.name }
            MaterialAlertDialogBuilder(context)
                .setTitle(R.string.download_add_to_playlist)
                .setItems(names.toTypedArray()) { _, index ->
                    if (index == 0) {
                        PlaylistForm.create(context) { name ->
                            save { it.createPlaylist(null, name, listOf(track)) }
                        }
                    } else {
                        save { it.addSongToPlaylist(playlists[index - 1].id, track.id) }
                    }
                }
                .show()
        }
    }

    private companion object {
        const val PLAYLIST_ROWS = 5
    }
}

interface SectionedBinder {
    fun getSectionName(item: Identifiable): String
}
