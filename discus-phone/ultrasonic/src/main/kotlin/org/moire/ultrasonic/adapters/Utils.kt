package org.moire.ultrasonic.adapters

import android.view.Menu
import android.view.MenuInflater
import android.view.MenuItem
import android.view.View
import android.widget.ImageView
import android.widget.PopupMenu
import android.widget.TextView
import android.widget.Toast
import androidx.core.view.isVisible
import androidx.fragment.app.Fragment
import androidx.fragment.app.findFragment
import androidx.lifecycle.findViewTreeLifecycleOwner
import androidx.lifecycle.lifecycleScope
import androidx.media3.common.HeartRating
import androidx.media3.common.Rating
import androidx.media3.common.StarRating
import androidx.navigation.fragment.findNavController
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.java.KoinJavaComponent
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.PhoneCopies
import org.moire.ultrasonic.data.RatingUpdate
import org.moire.ultrasonic.data.isSdTrackId
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.fragment.PlaylistForm
import org.moire.ultrasonic.service.Mark
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.Taste
import org.moire.ultrasonic.service.UltrasonicBus
import org.moire.ultrasonic.util.EditionTags
import org.moire.ultrasonic.util.FormatUtil
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.view.TasteButtons
import timber.log.Timber

/**
 * Creates the context menus shown on long-press in the list views. Hides the
 * download and share actions while the app is in offline mode.
 */
class PopupMenuFactory(
    private val activeServerProvider: ActiveServerProvider,
    private val taste: Lazy<Taste>,
    private val phoneCopies: Lazy<PhoneCopies>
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
                subtitle = SongText.artists(track.artist),
                loadCover = loadCover,
                loadDetails = { showFile(it, view, track) },
                primary = primary,
                more =
                    heartAndStars(view, track) + marksOf(view, track) +
                        remaining(menu, used, onClick),
                select = onSelect?.let {
                    SheetAction(
                        view.context.getString(R.string.sheet_select),
                        R.drawable.ic_sheet_select,
                        it
                    )
                },
                badges = EditionTags.badges(
                    EditionTags.detect(
                        title = track.title,
                        album = track.album,
                        path = track.path
                    ),
                    artistIntent = Settings.artistIntent,
                    includeOriginalFallback = false
                )
            )
        )
    }

    /** What kind of file the song is, and where it is kept. */
    private fun showFile(line: TextView, view: View, track: Track) {
        view.findViewTreeLifecycleOwner()?.lifecycleScope?.launch {
            val place = withContext(Dispatchers.IO) { placeOf(track) }
            val file = FormatUtil.readableEntryDescription(track)
            line.text = SongText.line(
                file.fileFormat?.uppercase(),
                file.bitrate,
                place?.let(line.context::getString)
            )
            line.isVisible = line.text.isNotEmpty()
        }
    }

    /** Offline every song is on the phone, so nothing is said. */
    private fun placeOf(track: Track): Int? = when {
        activeServerProvider.isOffline() -> null
        isSdTrackId(track.id) -> R.string.track_source_local
        phoneCopies.value.copy(PhoneCopies.keyOf(track)) != null -> R.string.track_source_both
        else -> R.string.track_source_server
    }

    private fun heartAndStars(view: View, track: Track): List<SheetAction> {
        if (activeServerProvider.isOffline() || track.isDirectory || track.isVideo) {
            return emptyList()
        }
        val heart = if (track.starred) R.string.sheet_no_heart else R.string.sheet_heart
        return listOf(
            SheetAction(view.context.getString(heart), R.drawable.player_heart) {
                track.starred = !track.starred
                rate(track, HeartRating(track.starred))
            },
            SheetAction(view.context.getString(R.string.sheet_rate), R.drawable.player_star) {
                chooseStars(view, track)
            }
        )
    }

    private fun chooseStars(view: View, track: Track) {
        val none = view.context.getString(R.string.menu_rating_no_rating)
        val choices = (0..MOST_STARS).map { stars ->
            if (stars == 0) none else "\u2605".repeat(stars) + "\u2606".repeat(MOST_STARS - stars)
        }
        MaterialAlertDialogBuilder(view.context)
            .setTitle(track.title)
            .setSingleChoiceItems(choices.toTypedArray(), track.userRating ?: 0) { dialog, stars ->
                track.userRating = stars
                rate(track, StarRating(MOST_STARS, stars.toFloat()))
                dialog.dismiss()
            }
            .show()
    }

    /** The server hears of it, and so do the rows that show the song. */
    private fun rate(track: Track, rating: Rating) =
        UltrasonicBus.publishRatingSubmitted(RatingUpdate(track.id, rating, track = track))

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

    /** Long-press sheet for an album or artist; [first] comes at the top of "More". */
    @Suppress("LongParameterList")
    fun showCollectionSheet(
        view: View,
        title: CharSequence,
        subtitle: CharSequence?,
        loadCover: (ImageView) -> Unit,
        first: SheetAction? = null,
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
            SheetContent(
                title,
                subtitle,
                loadCover,
                primary,
                listOfNotNull(first) + remaining(menu, used, onClick),
                badges = EditionTags.badges(
                    EditionTags.detect(album = title.toString()),
                    artistIntent = Settings.artistIntent,
                    includeOriginalFallback = true
                )
            )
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
        const val MOST_STARS = 5
    }
}

interface SectionedBinder {
    fun getSectionName(item: Identifiable): String
}
