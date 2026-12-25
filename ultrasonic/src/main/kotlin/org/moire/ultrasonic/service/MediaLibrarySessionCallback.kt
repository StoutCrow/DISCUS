/*
 * MediaLibrarySessionCallback.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.content.ContentResolver
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.view.KeyEvent
import androidx.annotation.OptIn
import androidx.car.app.connection.CarConnection
import androidx.core.content.IntentCompat
import androidx.media3.common.C
import androidx.media3.common.HeartRating
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata.MEDIA_TYPE_FOLDER_ALBUMS
import androidx.media3.common.MediaMetadata.MEDIA_TYPE_FOLDER_ARTISTS
import androidx.media3.common.MediaMetadata.MEDIA_TYPE_FOLDER_MIXED
import androidx.media3.common.MediaMetadata.MEDIA_TYPE_FOLDER_PLAYLISTS
import androidx.media3.common.MediaMetadata.MEDIA_TYPE_MIXED
import androidx.media3.common.MediaMetadata.MEDIA_TYPE_PLAYLIST
import androidx.media3.common.Player
import androidx.media3.common.Rating
import androidx.media3.common.StarRating
import androidx.media3.common.util.UnstableApi
import androidx.media3.session.CommandButton
import androidx.media3.session.LibraryResult
import androidx.media3.session.MediaLibraryService
import androidx.media3.session.MediaSession
import androidx.media3.session.SessionCommand
import androidx.media3.session.SessionError
import androidx.media3.session.SessionResult
import androidx.media3.session.SessionResult.RESULT_SUCCESS
import com.google.common.collect.ImmutableList
import com.google.common.util.concurrent.Futures
import com.google.common.util.concurrent.ListenableFuture
import com.google.common.util.concurrent.SettableFuture
import java.util.Locale
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.guava.await
import kotlinx.coroutines.guava.future
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.RatingUpdate
import org.moire.ultrasonic.data.isSdCardId
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.SearchCriteria
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.FileUtil
import org.moire.ultrasonic.util.UiUtil
import org.moire.ultrasonic.util.Util
import org.moire.ultrasonic.util.buildMediaItem
import org.moire.ultrasonic.util.toMediaItem
import org.moire.ultrasonic.util.toTrack
import timber.log.Timber

private const val MEDIA_ROOT_ID = "MEDIA_ROOT_ID"
private const val MEDIA_ALBUM_ID = "MEDIA_ALBUM_ID"
private const val MEDIA_ALBUM_PAGE_ID = "MEDIA_ALBUM_PAGE_ID"
private const val MEDIA_ALBUM_NEWEST_ID = "MEDIA_ALBUM_NEWEST_ID"
private const val MEDIA_ALBUM_RECENT_ID = "MEDIA_ALBUM_RECENT_ID"
private const val MEDIA_ALBUM_FREQUENT_ID = "MEDIA_ALBUM_FREQUENT_ID"
private const val MEDIA_ALBUM_RANDOM_ID = "MEDIA_ALBUM_RANDOM_ID"
private const val MEDIA_ALBUM_STARRED_ID = "MEDIA_ALBUM_STARRED_ID"
private const val MEDIA_SONG_RANDOM_ID = "MEDIA_SONG_RANDOM_ID"
private const val MEDIA_SONG_STARRED_ID = "MEDIA_SONG_STARRED_ID"
private const val MEDIA_ARTIST_ID = "MEDIA_ARTIST_ID"
private const val MEDIA_LIBRARY_ID = "MEDIA_LIBRARY_ID"
private const val MEDIA_SHUFFLE_ALL_ID = "MEDIA_SHUFFLE_ALL_ID"
private const val MEDIA_PLAYLIST_ID = "MEDIA_PLAYLIST_ID"
private const val MEDIA_SHARE_ID = "MEDIA_SHARE_ID"
private const val MEDIA_BOOKMARK_ID = "MEDIA_BOOKMARK_ID"
private const val MEDIA_PODCAST_ID = "MEDIA_PODCAST_ID"
private const val MEDIA_ALBUM_ITEM = "MEDIA_ALBUM_ITEM"
private const val MEDIA_PLAYLIST_SONG_ITEM = "MEDIA_PLAYLIST_SONG_ITEM"
private const val MEDIA_PLAYLIST_ITEM = "MEDIA_PLAYLIST_ITEM"
private const val MEDIA_ARTIST_ITEM = "MEDIA_ARTIST_ITEM"
private const val MEDIA_ARTIST_PLAY_ID = "MEDIA_ARTIST_PLAY_ID"
private const val MEDIA_ARTIST_SECTION = "MEDIA_ARTIST_SECTION"
private const val MEDIA_ALBUM_SONG_ITEM = "MEDIA_ALBUM_SONG_ITEM"
private const val MEDIA_SONG_STARRED_ITEM = "MEDIA_SONG_STARRED_ITEM"
private const val MEDIA_SONG_RANDOM_ITEM = "MEDIA_SONG_RANDOM_ITEM"
private const val MEDIA_SHARE_ITEM = "MEDIA_SHARE_ITEM"
private const val MEDIA_SHARE_SONG_ITEM = "MEDIA_SHARE_SONG_ITEM"
private const val MEDIA_BOOKMARK_ITEM = "MEDIA_BOOKMARK_ITEM"
private const val MEDIA_PODCAST_ITEM = "MEDIA_PODCAST_ITEM"
private const val MEDIA_PODCAST_EPISODE_ITEM = "MEDIA_PODCAST_EPISODE_ITEM"
private const val MEDIA_GENRE_ID = "MEDIA_GENRE_ID"
private const val MEDIA_GENRE_ITEM = "MEDIA_GENRE_ITEM"
private const val MEDIA_GENRE_SONG_ITEM = "MEDIA_GENRE_SONG_ITEM"

// Currently the display limit for long lists is 100 items
private const val DISPLAY_LIMIT = 100
private const val SEARCH_LIMIT = 20

/** A song tapped in one of these lists plays with the rest of its list. */
private val SONGS_OF_A_LIST = setOf(
    MEDIA_PLAYLIST_SONG_ITEM,
    MEDIA_ALBUM_SONG_ITEM,
    MEDIA_SONG_STARRED_ITEM,
    MEDIA_SONG_RANDOM_ITEM,
    MEDIA_SHARE_SONG_ITEM,
    MEDIA_GENRE_SONG_ITEM
)

// List of available custom SessionCommands
const val PLAY_COMMAND = "play "

/**
 * MediaBrowserService implementation for e.g. Android Auto
 */
@Suppress("TooManyFunctions", "LargeClass", "UnusedPrivateMember", "LongParameterList")
@OptIn(UnstableApi::class)
class MediaLibrarySessionCallback(
    private val activeServerProvider: ActiveServerProvider,
    private val musicServiceFactory: MusicServiceFactory,
    private val ratingManager: RatingManager,
    private val moveInPlayOrder: (from: Int, to: Int) -> Unit,
    private val shuffleFromStart: () -> Unit,
    private val setBackend: (PlaybackBackend) -> Unit,
    private val shutdown: () -> Unit,
    private val playbackResumption: () ->
    ListenableFuture<MediaSession.MediaItemsWithStartPosition>,
    private val car: CarLibrary,
    private val markOf: (Track) -> Mark? = { null },
    private val toggleMark: (Track, Mark) -> Unit = { _, _ -> }
) : MediaLibraryService.MediaLibrarySession.Callback {

    private val serviceJob = SupervisorJob()
    private val serviceScope = CoroutineScope(Dispatchers.IO + serviceJob)
    private val mainScope = CoroutineScope(Dispatchers.Main)

    /** A list as it was last shown: it may hold random songs, or have changed since. */
    private class Shown(val id: String, val tracks: List<Track>)

    /** The songs behind a row, and which of them was tapped. */
    private class Choice(val tracks: List<Track>, val index: Int?)

    private var playlistCache: Shown? = null
    private var starredSongsCache: List<Track>? = null
    private var randomSongsCache: List<Track>? = null
    private var genreSongsCache: Shown? = null

    private val musicService get() = musicServiceFactory.getMusicService()
    private val isOffline get() = activeServerProvider.isOffline()
    private val musicFolderId get() = activeServerProvider.getActiveServer().musicFolderId

    private val placeholderButton = getPlaceholderButton()
    private val buttonPresses = ButtonPresses()

    private var heartIsCurrentlyOn = false
    private var customRepeatModeSet = false

    // This button is used for an unstarred track, and its action will star the track
    private val heartButtonToggleOn =
        getHeartCommandButton(
            SessionCommand(
                PlaybackService.CUSTOM_COMMAND_TOGGLE_HEART_ON,
                Bundle.EMPTY
            ),
            willHeart = true
        )

    // This button is used for an starred track, and its action will star the track
    private val heartButtonToggleOff =
        getHeartCommandButton(
            SessionCommand(
                PlaybackService.CUSTOM_COMMAND_TOGGLE_HEART_OFF,
                Bundle.EMPTY
            ),
            willHeart = false
        )

    private val shuffleOffButton: CommandButton
    private val shuffleOnButton: CommandButton

    private val repeatOffButton: CommandButton
    private val repeatOneButton: CommandButton
    private val repeatAllButton: CommandButton

    private val allCustomCommands: List<CommandButton>

    val defaultCustomCommands: List<CommandButton>

    init {
        val shuffleCommand = SessionCommand(PlaybackService.CUSTOM_COMMAND_SHUFFLE, Bundle.EMPTY)
        shuffleOffButton = getShuffleCommandButton(shuffleCommand, enabled = false)
        shuffleOnButton = getShuffleCommandButton(shuffleCommand, enabled = true)

        val repeatCommand = SessionCommand(PlaybackService.CUSTOM_COMMAND_REPEAT_MODE, Bundle.EMPTY)
        repeatOffButton = getRepeatModeButton(repeatCommand, Player.REPEAT_MODE_OFF)
        repeatOneButton = getRepeatModeButton(repeatCommand, Player.REPEAT_MODE_ONE)
        repeatAllButton = getRepeatModeButton(repeatCommand, Player.REPEAT_MODE_ALL)

        allCustomCommands = listOf(
            heartButtonToggleOn,
            heartButtonToggleOff,
            shuffleOffButton,
            shuffleOnButton,
            repeatOffButton,
            repeatOneButton,
            repeatAllButton
        ) + LockCommands.all

        defaultCustomCommands = listOf(heartButtonToggleOn, shuffleOffButton, repeatOffButton)
    }

    /**
     * Called when a {@link MediaBrowser} requests the root {@link MediaItem} by {@link
     * MediaBrowser#getLibraryRoot(LibraryParams)}.
     *
     * <p>Return a {@link ListenableFuture} to send a {@link LibraryResult} back to the browser
     * asynchronously. You can also return a {@link LibraryResult} directly by using Guava's
     * {@link Futures#immediateFuture(Object)}.
     *
     * <p>The {@link LibraryResult#params} may differ from the given {@link LibraryParams params}
     * if the session can't provide a root that matches with the {@code params}.
     *
     * <p>To allow browsing the media library, return a {@link LibraryResult} with {@link
     * LibraryResult#RESULT_SUCCESS} and a root {@link MediaItem} with a valid {@link
     * MediaItem#mediaId}. The media id is required for the browser to get the children under the
     * root.
     *
     * <p>Interoperability: If this callback is called because a legacy {@link
     * android.support.v4.media.MediaBrowserCompat} has requested a {@link
     * androidx.media.MediaBrowserServiceCompat.BrowserRoot}, then the main thread may be blocked
     * until the returned future is done. If your service may be queried by a legacy {@link
     * android.support.v4.media.MediaBrowserCompat}, you should ensure that the future completes
     * quickly to avoid blocking the main thread for a long period of time.
     *
     * @param session The session for this event.
     * @param browser The browser information.
     * @param params The optional parameters passed by the browser.
     * @return A pending result that will be resolved with a root media item.
     * @see SessionCommand#COMMAND_CODE_LIBRARY_GET_LIBRARY_ROOT
     */
    override fun onGetLibraryRoot(
        session: MediaLibraryService.MediaLibrarySession,
        browser: MediaSession.ControllerInfo,
        params: MediaLibraryService.LibraryParams?
    ): ListenableFuture<LibraryResult<MediaItem>> {
        Timber.i("onGetLibraryRoot")
        return Futures.immediateFuture(
            LibraryResult.ofItem(
                buildMediaItem(
                    "Root Folder",
                    MEDIA_ROOT_ID,
                    isPlayable = false,
                    isBrowsable = true,
                    mediaType = MEDIA_TYPE_FOLDER_MIXED
                ),
                params
            )
        )
    }

    override fun onConnectAsync(
        session: MediaSession,
        controller: MediaSession.ControllerInfo
    ): ListenableFuture<MediaSession.ConnectionResult> {
        Timber.i("onConnect")

        // media3 1.11 changed the default MediaSession.Callback.onConnect() to return a sentinel
        // result with EMPTY commands (it is only used to detect that the callback is not
        // overridden). Calling super and forwarding its player commands would therefore grant
        // connecting controllers no player commands at all, breaking playback and queue
        // updates. Build the connection result explicitly instead.
        val availableSessionCommands =
            MediaSession.ConnectionResult.DEFAULT_SESSION_AND_LIBRARY_COMMANDS.buildUpon()

        for (commandButton in allCustomCommands) {
            // Add custom command to available session commands.
            commandButton.sessionCommand?.let { availableSessionCommands.add(it) }
        }
        availableSessionCommands.add(
            SessionCommand(PlaybackService.CUSTOM_COMMAND_MOVE_IN_PLAY_ORDER, Bundle.EMPTY)
        )
        availableSessionCommands.add(
            SessionCommand(PlaybackService.CUSTOM_COMMAND_SET_BACKEND, Bundle.EMPTY)
        )
        availableSessionCommands.add(
            SessionCommand(PlaybackService.CUSTOM_COMMAND_SHUTDOWN, Bundle.EMPTY)
        )

        configureRepeatMode(session.player)

        return Futures.immediateFuture(
            MediaSession.ConnectionResult.accept(
                availableSessionCommands.build(),
                MediaSession.ConnectionResult.DEFAULT_PLAYER_COMMANDS
            )
        )
    }

    /**
     * Media3 knows the keys for next, previous, forward and rewind. A cable's one button is
     * counted here instead, unless the queue is still empty: Media3 brings that back itself.
     */
    override fun onMediaButtonEvent(
        session: MediaSession,
        controllerInfo: MediaSession.ControllerInfo,
        intent: Intent
    ): Boolean {
        val key = IntentCompat
            .getParcelableExtra(intent, Intent.EXTRA_KEY_EVENT, KeyEvent::class.java)
        val pressed = key?.action == KeyEvent.ACTION_DOWN && key.repeatCount == 0
        if (pressed) Timber.i("Button %s", KeyEvent.keyCodeToString(key.keyCode))
        // Discus's own buttons, like those in the notification, have a version.
        val outside = controllerInfo.controllerVersion == 0
        if (key == null || !outside || !ButtonPresses.isOneButton(key)) return false
        if (session.player.mediaItemCount == 0) return false
        if (pressed) buttonPresses.press(session.player)
        return true
    }

    @OptIn(UnstableApi::class)
    override fun onPlaybackResumption(
        mediaSession: MediaSession,
        controller: MediaSession.ControllerInfo,
        isForPlayback: Boolean
    ): ListenableFuture<MediaSession.MediaItemsWithStartPosition> = playbackResumption()

    private fun configureRepeatMode(player: Player) {
        Timber.d("Car app library available, observing CarConnection")

        val originalRepeatMode = player.repeatMode

        var lastCarConnectionType = -1

        CarConnection(UApp.applicationContext()).type.observeForever {
            if (lastCarConnectionType == it) {
                return@observeForever
            }

            lastCarConnectionType = it

            Timber.d("CarConnection type changed to %s", it)

            when (it) {
                CarConnection.CONNECTION_TYPE_PROJECTION ->
                    if (!customRepeatModeSet) {
                        Timber.d("[CarConnection] Setting repeat mode to ALL")
                        player.repeatMode = Player.REPEAT_MODE_ALL
                        customRepeatModeSet = true
                    }

                CarConnection.CONNECTION_TYPE_NOT_CONNECTED ->
                    if (customRepeatModeSet) {
                        Timber.d("[CarConnection] Resetting repeat mode")
                        player.repeatMode = originalRepeatMode
                        customRepeatModeSet = false
                    }
            }
        }
    }

    override fun onPostConnect(session: MediaSession, controller: MediaSession.ControllerInfo) {
        if (controller.controllerVersion != 0) {
            // Let Media3 controller (for instance the MediaNotificationProvider)
            // know about the custom layout right after it connected.
            with(session) {
                setCustomLayout(session.buildCustomCommands(canShuffle = canShuffle()))
            }
        }
    }

    private fun getHeartCommandButton(sessionCommand: SessionCommand, willHeart: Boolean) =
        CommandButton.Builder(
            if (willHeart) {
                CommandButton.ICON_HEART_UNFILLED
            } else {
                CommandButton.ICON_HEART_FILLED
            }
        )
            .setDisplayName(
                if (willHeart) {
                    "Favorite"
                } else {
                    "Remove from favorites"
                }
            )
            .setCustomIconResId(
                if (willHeart) {
                    R.drawable.widget_ic_heart
                } else {
                    R.drawable.widget_ic_heart_full
                }
            )
            .setSessionCommand(sessionCommand)
            .setEnabled(true)
            .build()

    private fun getShuffleCommandButton(sessionCommand: SessionCommand, enabled: Boolean) =
        CommandButton.Builder(
            if (enabled) CommandButton.ICON_SHUFFLE_ON else CommandButton.ICON_SHUFFLE_OFF
        )
            .setDisplayName(if (enabled) "Disable shuffle" else "Enable shuffle")
            .setSessionCommand(sessionCommand)
            .setEnabled(true)
            .build()

    private fun getPlaceholderButton() = CommandButton.Builder(CommandButton.ICON_UNDEFINED)
        .setDisplayName("Placeholder")
        .setCustomIconResId(android.R.color.transparent)
        .setSessionCommand(
            SessionCommand(
                PlaybackService.CUSTOM_COMMAND_PLACEHOLDER,
                Bundle.EMPTY
            )
        )
        .setEnabled(false)
        .build()

    private fun getRepeatModeButton(sessionCommand: SessionCommand, repeatMode: Int) =
        CommandButton.Builder(
            when (repeatMode) {
                Player.REPEAT_MODE_ONE -> CommandButton.ICON_REPEAT_ONE
                Player.REPEAT_MODE_ALL -> CommandButton.ICON_REPEAT_ALL
                else -> CommandButton.ICON_REPEAT_OFF
            }
        )
            .setDisplayName(
                when (repeatMode) {
                    Player.REPEAT_MODE_ONE -> "Repeat One"
                    Player.REPEAT_MODE_ALL -> "Repeat All"
                    else -> "Repeat None"
                }
            )
            .setCustomIconResId(
                when (repeatMode) {
                    Player.REPEAT_MODE_ONE -> R.drawable.media_repeat_one
                    Player.REPEAT_MODE_ALL -> R.drawable.media_repeat_all
                    else -> R.drawable.media_repeat_off
                }
            )
            .setSessionCommand(sessionCommand)
            .setEnabled(true)
            .build()

    @OptIn(UnstableApi::class)
    override fun onGetItem(
        session: MediaLibraryService.MediaLibrarySession,
        browser: MediaSession.ControllerInfo,
        mediaId: String
    ): ListenableFuture<LibraryResult<MediaItem>> {
        Timber.i("onGetItem")

        // TODO:
        // Create LRU Cache of MediaItems, fill it in the other calls
        // and retrieve it here.
        return serviceScope.future {
            val choice = choiceOf(mediaId)
            val mediaItem = choice?.tracks?.getOrNull(choice.index ?: 0)?.toMediaItem()
            if (mediaItem != null) {
                LibraryResult.ofItem(mediaItem, null)
            } else {
                LibraryResult.ofError(SessionError.ERROR_BAD_VALUE)
            }
        }
    }

    override fun onGetChildren(
        session: MediaLibraryService.MediaLibrarySession,
        browser: MediaSession.ControllerInfo,
        parentId: String,
        page: Int,
        pageSize: Int,
        params: MediaLibraryService.LibraryParams?
    ): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        Timber.i("onLoadChildren")
        return onLoadChildren(parentId)
    }

    override fun onCustomCommand(
        session: MediaSession,
        controller: MediaSession.ControllerInfo,
        customCommand: SessionCommand,
        args: Bundle
    ): ListenableFuture<SessionResult> {
        Timber.i("onCustomCommand %s", customCommand.customAction)
        var customCommandFuture: ListenableFuture<SessionResult>? = null

        when (customCommand.customAction) {
            PlaybackService.CUSTOM_COMMAND_TOGGLE_HEART_ON -> {
                customCommandFuture = onSetRating(session, controller, HeartRating(true))
                updateCustomHeartButton(session, isHeart = true)
            }

            PlaybackService.CUSTOM_COMMAND_TOGGLE_HEART_OFF -> {
                customCommandFuture = onSetRating(session, controller, HeartRating(false))
                updateCustomHeartButton(session, isHeart = false)
            }

            PlaybackService.CUSTOM_COMMAND_SHUFFLE -> {
                customCommandFuture = Futures.immediateFuture(SessionResult(RESULT_SUCCESS))
                handleShuffleCommand(session, args)
            }

            PlaybackService.CUSTOM_COMMAND_REPEAT_MODE -> {
                customCommandFuture = Futures.immediateFuture(SessionResult(RESULT_SUCCESS))
                customRepeatModeSet = true

                session.player.setNextRepeatMode()
                session.updateCustomCommands()
            }

            PlaybackService.CUSTOM_COMMAND_LIKE, PlaybackService.CUSTOM_COMMAND_DISLIKE,
            PlaybackService.CUSTOM_COMMAND_BACK, PlaybackService.CUSTOM_COMMAND_FORWARD -> {
                customCommandFuture = Futures.immediateFuture(SessionResult(RESULT_SUCCESS))
                onLockButton(session, customCommand)
            }

            PlaybackService.CUSTOM_COMMAND_MOVE_IN_PLAY_ORDER -> {
                val from = args.getInt(PlaybackService.COMMAND_ARGUMENT_FROM, -1)
                val to = args.getInt(PlaybackService.COMMAND_ARGUMENT_TO, -1)
                customCommandFuture = if (from >= 0 && to >= 0) {
                    moveInPlayOrder(from, to)
                    Futures.immediateFuture(SessionResult(RESULT_SUCCESS))
                } else {
                    Futures.immediateFuture(SessionResult(SessionError.ERROR_BAD_VALUE))
                }
            }

            PlaybackService.CUSTOM_COMMAND_SET_BACKEND ->
                customCommandFuture = onSetBackendCommand(args)

            PlaybackService.CUSTOM_COMMAND_SHUTDOWN -> {
                shutdown()
                customCommandFuture = Futures.immediateFuture(SessionResult(RESULT_SUCCESS))
            }

            else -> {
                Timber.d(
                    "CustomCommand not recognized %s with extra %s",
                    customCommand.customAction,
                    customCommand.customExtras.toString()
                )
            }
        }

        return customCommandFuture
            ?: super.onCustomCommand(
                session,
                controller,
                customCommand,
                args
            )
    }

    private fun onSetBackendCommand(args: Bundle): ListenableFuture<SessionResult> {
        val backend = args.getString(PlaybackService.COMMAND_ARGUMENT_BACKEND)
            ?.let { runCatching { PlaybackBackend.valueOf(it) }.getOrNull() }
        return if (backend != null) {
            setBackend(backend)
            Futures.immediateFuture(SessionResult(RESULT_SUCCESS))
        } else {
            Futures.immediateFuture(SessionResult(SessionError.ERROR_BAD_VALUE))
        }
    }

    /** The mark shows once it is saved: the service then calls [updateMarks]. */
    private fun onLockButton(session: MediaSession, command: SessionCommand) {
        val player = session.player
        val track = player.currentMediaItem?.toTrack()
        when {
            LockButton.BACK.isFor(command) -> player.seekBack()

            LockButton.FORWARD.isFor(command) -> player.seekForward()

            track == null -> Unit

            else -> {
                val mark = if (LockButton.LIKE.isFor(command)) Mark.LIKE else Mark.DISLIKE
                serviceScope.launch { toggleMark(track, mark) }
            }
        }
    }

    fun updateMarks(session: MediaSession) = session.updateCustomCommands()

    private fun handleShuffleCommand(session: MediaSession, args: Bundle) {
        if (args.getBoolean(PlaybackService.COMMAND_ARGUMENT_FROM_START, false)) {
            shuffleFromStart()
        } else {
            val enabled = !session.player.shuffleModeEnabled
            session.player.shuffleModeEnabled = enabled
            session.updateCustomCommands()
        }
    }

    override fun onSetRating(
        session: MediaSession,
        controller: MediaSession.ControllerInfo,
        rating: Rating
    ): ListenableFuture<SessionResult> {
        val mediaItem = session.player.currentMediaItem

        if (mediaItem != null) {
            val track = mediaItem.toTrack()
            if (rating is HeartRating) {
                track.starred = rating.isHeart
            } else if (rating is StarRating) {
                track.userRating = rating.starRating.toInt()
            }
            return submitRating(controller, mediaItem.mediaId, rating, track)
        }

        return super.onSetRating(session, controller, rating)
    }

    override fun onSetRating(
        session: MediaSession,
        controller: MediaSession.ControllerInfo,
        mediaId: String,
        rating: Rating
    ): ListenableFuture<SessionResult> = submitRating(controller, mediaId, rating, null)

    private fun submitRating(
        controller: MediaSession.ControllerInfo,
        mediaId: String,
        rating: Rating,
        track: Track?
    ): ListenableFuture<SessionResult> {
        // TODO: Through this methods it is possible to set a rating on an arbitrary MediaItem.
        // Right now the ratings are submitted, yet the underlying track is only updated when
        // coming from the other onSetRating(session, controller, rating)
        return serviceScope.future {
            Timber.i(controller.packageName)
            // This function even though its declared in AutoMediaBrowserCallback.kt is
            // actually called every time we set the rating on an MediaItem.
            // To avoid an event loop it does not emit a RatingUpdate event,
            // but calls the Manager directly
            ratingManager.submitRating(
                RatingUpdate(
                    id = mediaId,
                    rating = rating,
                    track = track
                )
            )
            return@future SessionResult(RESULT_SUCCESS)
        }
    }

    /*
     * For some reason the LocalConfiguration of MediaItem are stripped somewhere in ExoPlayer,
     * and thereby customarily it is required to rebuild it..
     * See also: https://stackoverflow.com/questions/70096715/adding-mediaitem-when-using-the-media3-library-caused-an-error
     */
    override fun onAddMediaItems(
        mediaSession: MediaSession,
        controller: MediaSession.ControllerInfo,
        mediaItems: MutableList<MediaItem>
    ): ListenableFuture<List<MediaItem>> {
        Timber.i("onAddMediaItems")

        if (mediaItems.isEmpty()) return Futures.immediateFuture(mediaItems)
        // Return early if its a search
        if (mediaItems[0].requestMetadata.searchQuery != null) {
            return playFromSearch(mediaItems[0].requestMetadata.searchQuery!!)
        }

        val updatedMediaItems: List<MediaItem> =
            mediaItems.mapNotNull { mediaItem ->
                if (mediaItem.requestMetadata.mediaUri != null) {
                    mediaItem.buildUpon()
                        .setUri(mediaItem.requestMetadata.mediaUri)
                        .build()
                } else {
                    null
                }
            }

        return if (updatedMediaItems.isNotEmpty()) {
            Futures.immediateFuture(updatedMediaItems)
        } else {
            // Android Auto devices still only use the MediaId to identify the selected Items
            // They also only select a single item at once
            onAddLegacyAutoItems(mediaItems)
        }
    }

    /** A song tapped in the car plays in its list, from there on. */
    override fun onSetMediaItems(
        mediaSession: MediaSession,
        controller: MediaSession.ControllerInfo,
        mediaItems: MutableList<MediaItem>,
        startIndex: Int,
        startPositionMs: Long
    ): ListenableFuture<MediaSession.MediaItemsWithStartPosition> {
        val mediaId = mediaItems.singleOrNull()?.mediaId.orEmpty()
        if (mediaId.substringBefore('|') !in SONGS_OF_A_LIST) {
            return super.onSetMediaItems(
                mediaSession,
                controller,
                mediaItems,
                startIndex,
                startPositionMs
            )
        }
        return serviceScope.future {
            val choice = requireNotNull(choiceOf(mediaId)) { "The song is not there any more" }
            MediaSession.MediaItemsWithStartPosition(
                choice.tracks.map { it.toMediaItem() },
                choice.index ?: C.INDEX_UNSET,
                C.TIME_UNSET
            )
        }
    }

    private fun onAddLegacyAutoItems(
        mediaItems: MutableList<MediaItem>
    ): ListenableFuture<List<MediaItem>> {
        val mediaId = mediaItems.first().mediaId
        Timber.i("onAddLegacyAutoItems %s", mediaId)
        // Not on this thread: the songs may come from the server.
        return serviceScope.future {
            val choice = choiceOf(mediaId)
            val tracks = choice?.index?.let { listOf(choice.tracks[it]) } ?: choice?.tracks
            tracks?.map { track -> track.toMediaItem() } ?: mediaItems
        }
    }

    @Suppress("ReturnCount", "ComplexMethod")
    private fun onLoadChildren(
        parentId: String
    ): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        Timber.d("AutoMediaBrowserService onLoadChildren called. ParentId: %s", parentId)

        val parentIdParts = parentId.split('|')

        return when (parentIdParts.first()) {
            MEDIA_ROOT_ID -> getRootItems()

            MEDIA_LIBRARY_ID -> getLibrary()

            MEDIA_ARTIST_ID -> getArtists()

            MEDIA_ARTIST_SECTION -> getArtists(parentIdParts[1])

            MEDIA_ALBUM_ID -> getAlbums(AlbumListType.SORTED_BY_NAME)

            MEDIA_ALBUM_PAGE_ID -> getAlbums(
                AlbumListType.fromName(parentIdParts[1]),
                parentIdParts[2].toInt()
            )

            MEDIA_PLAYLIST_ID -> getPlaylists()

            MEDIA_ALBUM_FREQUENT_ID -> getAlbums(AlbumListType.FREQUENT)

            MEDIA_ALBUM_NEWEST_ID -> getAlbums(AlbumListType.NEWEST)

            MEDIA_ALBUM_RECENT_ID -> getAlbums(AlbumListType.RECENT)

            MEDIA_ALBUM_RANDOM_ID -> getAlbums(AlbumListType.RANDOM)

            MEDIA_ALBUM_STARRED_ID -> getAlbums(AlbumListType.STARRED)

            MEDIA_SONG_RANDOM_ID -> getRandomSongs()

            MEDIA_SONG_STARRED_ID -> getStarredSongs()

            MEDIA_SHARE_ID -> getShares()

            MEDIA_BOOKMARK_ID -> getBookmarks()

            MEDIA_PODCAST_ID -> getPodcasts()

            MEDIA_PLAYLIST_ITEM -> getPlaylist(parentIdParts[1], parentIdParts[2])

            MEDIA_ARTIST_ITEM -> getAlbumsForArtist(
                parentIdParts[1],
                parentIdParts[2]
            )

            MEDIA_ALBUM_ITEM -> getSongsForAlbum(parentIdParts[1], parentIdParts[2])

            MEDIA_SHARE_ITEM -> getSongsForShare(parentIdParts[1])

            MEDIA_PODCAST_ITEM -> getPodcastEpisodes(parentIdParts[1])

            MEDIA_GENRE_ID -> getGenres()

            MEDIA_GENRE_ITEM -> getSongsForGenre(parentIdParts[1])

            else -> Futures.immediateFuture(LibraryResult.ofItemList(listOf(), null))
        }
    }

    private fun playFromSearch(query: String): ListenableFuture<List<MediaItem>> {
        Timber.i("AutoMediaBrowserService onSearch query: %s", query)
        val wanted = if (query.startsWith(PLAY_COMMAND, ignoreCase = true)) {
            query.drop(PLAY_COMMAND.length)
        } else {
            query
        }

        return serviceScope.future {
            val tracks = car.find(wanted).ifEmpty { searchOnServer(wanted) }
            // What plays now goes on when nothing was found.
            require(tracks.isNotEmpty()) { "Nothing found" }
            tracks.map { it.toMediaItem() }
        }
    }

    /** The server also knows other spellings. */
    private fun searchOnServer(query: String): List<Track> {
        val criteria = SearchCriteria(query, SEARCH_LIMIT, SEARCH_LIMIT, SEARCH_LIMIT)
        val found = callWithErrorHandling { musicService.search(criteria) } ?: return emptyList()
        val album = found.albums.firstOrNull()
        val artist = found.artists.firstOrNull()
        return found.songs.ifEmpty { null }
            ?: album?.let { playAlbum(it.id, it.name) }
            ?: artist?.let { playAllForArtist(it.id, it.name.orEmpty()) }
            ?: emptyList()
    }

    private fun choiceOf(mediaId: String): Choice? {
        val tracks = tracksFromMediaId(mediaId) ?: return null
        if (mediaId.substringBefore('|') !in SONGS_OF_A_LIST) return Choice(tracks, null)
        val songId = mediaId.substringAfterLast('|')
        val index = tracks.indexOfFirst { it.id == songId }
        return if (index < 0) null else Choice(tracks, index)
    }

    /** The songs behind a row; for a song of a list, that list. Blocks. */
    @Suppress("MagicNumber", "ComplexMethod")
    private fun tracksFromMediaId(mediaId: String): List<Track>? {
        val mediaIdParts = mediaId.split('|')

        return when (mediaIdParts.first()) {
            MEDIA_SHUFFLE_ALL_ID -> car.shuffled()

            MEDIA_ARTIST_PLAY_ID -> playAllForArtist(mediaIdParts[1], mediaIdParts[2])

            MEDIA_PLAYLIST_ITEM, MEDIA_PLAYLIST_SONG_ITEM ->
                playPlaylist(mediaIdParts[1], mediaIdParts[2])

            MEDIA_ALBUM_ITEM, MEDIA_ALBUM_SONG_ITEM ->
                playAlbum(mediaIdParts[1], mediaIdParts[2])

            MEDIA_SONG_STARRED_ID, MEDIA_SONG_STARRED_ITEM -> playStarredSongs()

            MEDIA_SONG_RANDOM_ID, MEDIA_SONG_RANDOM_ITEM -> playRandomSongs()

            MEDIA_SHARE_ITEM, MEDIA_SHARE_SONG_ITEM -> playShare(mediaIdParts[1])

            MEDIA_BOOKMARK_ITEM -> playBookmark(mediaIdParts[1])

            MEDIA_PODCAST_ITEM -> playPodcast(mediaIdParts[1])

            MEDIA_PODCAST_EPISODE_ITEM -> playPodcastEpisode(
                mediaIdParts[1],
                mediaIdParts[2]
            )

            MEDIA_GENRE_ITEM, MEDIA_GENRE_SONG_ITEM -> playGenre(mediaIdParts[1])

            else -> null
        }
    }

    private fun playAllForArtist(id: String, name: String): List<Track>? =
        car.phone.tracks(id) ?: albumsOfArtist(id, name)
            .flatMap { album -> playAlbum(album.id, album.name).orEmpty() }
            .ifEmpty { null }

    private fun albumsOfArtist(id: String, name: String): List<Album> {
        car.unified.directory(id)?.let { return it.getAlbums() }
        val server = callWithErrorHandling {
            if (activeServerProvider.shouldUseId3Tags()) {
                musicService.getAlbumsOfArtist(id, name, false)
            } else {
                musicService.getMusicDirectory(id, name, false).getAlbums()
            }
        }
        return car.unified.withSdAlbumsOfArtist(name, server.orEmpty())
    }

    private fun getGenres(): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        return mainScope.future {
            val genres = serviceScope.future {
                val server = callWithErrorHandling { musicService.getGenres(false) }
                car.unified.withSdGenres(server.orEmpty().map { it.name })
            }.await()

            genres.sorted().map { genre ->
                mediaItems.add(
                    genre,
                    listOf(MEDIA_GENRE_ITEM, genre).joinToString("|"),
                    mediaType = MEDIA_TYPE_FOLDER_MIXED,
                    isBrowsable = true
                )
            }
            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun getSongsForGenre(
        genre: String
    ): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        return mainScope.future {
            val tracks = serviceScope.future { songsOfGenre(genre) }.await()

            if (tracks.isNotEmpty()) {
                genreSongsCache = Shown(genre, tracks)

                if (tracks.size > 1) {
                    mediaItems.addPlayAllItem(listOf(MEDIA_GENRE_ITEM, genre).joinToString("|"))
                }

                tracks.map { song ->
                    mediaItems.add(
                        song.toMediaItem(
                            listOf(MEDIA_GENRE_SONG_ITEM, genre, song.id).joinToString("|")
                        )
                    )
                }
            }
            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun songsOfGenre(genre: String): List<Track> {
        val server = callWithErrorHandling {
            musicService.getSongsByGenre(genre, DISPLAY_LIMIT, 0).getChildren()
        }
        return car.unified.withSdGenre(genre, server.orEmpty(), DISPLAY_LIMIT, append = false)
            .filterIsInstance<Track>()
    }

    private fun playGenre(genre: String): List<Track> =
        genreSongsCache?.takeIf { it.id == genre }?.tracks ?: songsOfGenre(genre)

    /** A car shows four of these at most. */
    private fun getRootItems(): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        mediaItems.add(
            R.string.music_library_label,
            MEDIA_LIBRARY_ID,
            null,
            isBrowsable = true,
            mediaType = MEDIA_TYPE_FOLDER_MIXED,
            icon = R.drawable.ic_library
        )

        mediaItems.add(
            R.string.main_artists_title,
            MEDIA_ARTIST_ID,
            null,
            isBrowsable = true,
            mediaType = MEDIA_TYPE_FOLDER_ARTISTS,
            icon = R.drawable.ic_artist
        )

        mediaItems.add(
            R.string.main_albums_title,
            MEDIA_ALBUM_ID,
            null,
            isBrowsable = true,
            mediaType = MEDIA_TYPE_FOLDER_ALBUMS,
            icon = R.drawable.ic_menu_browse
        )

        mediaItems.add(
            R.string.playlist_label,
            MEDIA_PLAYLIST_ID,
            null,
            isBrowsable = true,
            mediaType = MEDIA_TYPE_FOLDER_PLAYLISTS,
            icon = R.drawable.ic_menu_playlists
        )

        return Futures.immediateFuture(LibraryResult.ofItemList(mediaItems, null))
    }

    private fun getLibrary(): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        mediaItems.add(
            R.string.shuffle_all,
            MEDIA_SHUFFLE_ALL_ID,
            R.string.main_songs_title,
            isBrowsable = false,
            mediaType = MEDIA_TYPE_PLAYLIST,
            icon = R.drawable.media_start
        )
        mediaItems.addPart(R.string.main_songs_random, MEDIA_SONG_RANDOM_ID)
        mediaItems.addPart(R.string.main_songs_starred, MEDIA_SONG_STARRED_ID)
        mediaItems.add(R.string.main_genres_title, MEDIA_GENRE_ID, R.string.main_songs_title)

        mediaItems.addPart(R.string.main_albums_newest, MEDIA_ALBUM_NEWEST_ID, albums = true)
        // Only a server keeps these.
        if (!isOffline) {
            mediaItems.addPart(R.string.main_albums_recent, MEDIA_ALBUM_RECENT_ID, albums = true)
            mediaItems.addPart(
                R.string.main_albums_frequent,
                MEDIA_ALBUM_FREQUENT_ID,
                albums = true
            )
        }
        mediaItems.addPart(R.string.main_albums_random, MEDIA_ALBUM_RANDOM_ID, albums = true)
        mediaItems.addPart(R.string.main_albums_starred, MEDIA_ALBUM_STARRED_ID, albums = true)

        if (!isOffline) {
            mediaItems.add(R.string.button_bar_shares, MEDIA_SHARE_ID, null)
            mediaItems.add(R.string.button_bar_bookmarks, MEDIA_BOOKMARK_ID, null)
            mediaItems.add(R.string.button_bar_podcasts, MEDIA_PODCAST_ID, null)
        }

        return Futures.immediateFuture(LibraryResult.ofItemList(mediaItems, null))
    }

    private fun MutableList<MediaItem>.addPart(
        title: Int,
        mediaId: String,
        albums: Boolean = false
    ) = add(
        title,
        mediaId,
        if (albums) R.string.main_albums_title else R.string.main_songs_title,
        mediaType = if (albums) MEDIA_TYPE_FOLDER_ALBUMS else MEDIA_TYPE_PLAYLIST
    )

    private fun getArtists(
        section: String? = null
    ): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        // It seems double scoping is required: Media3 requires the Main thread, network operations with musicService forbid the Main thread...
        return mainScope.future {
            var childMediaId: String = MEDIA_ARTIST_ITEM

            var artists = serviceScope.future {
                val server = if (activeServerProvider.shouldUseId3Tags()) {
                    // TODO this list can be big so we're not refreshing.
                    //  Maybe a refresh menu item can be added
                    callWithErrorHandling { musicService.getArtists(false) }
                } else {
                    // This will be handled at getSongsForAlbum, which supports navigation
                    childMediaId = MEDIA_ALBUM_ITEM
                    callWithErrorHandling { musicService.getIndexes(musicFolderId, false) }
                }
                car.unified.withSdArtists(server.orEmpty())
            }.await()

            if (artists.isNotEmpty()) {
                if (section != null) {
                    artists = artists.filter { artist ->
                        getSectionFromName(artist.name ?: "") == section
                    }
                }

                // If there are too many artists, create alphabetic index of them
                if (section == null && artists.count() > DISPLAY_LIMIT) {
                    val index = mutableListOf<String>()
                    // TODO This sort should use ignoredArticles somehow...
                    artists = artists.sortedBy { artist -> artist.name }
                    artists.map { artist ->
                        val currentSection = getSectionFromName(artist.name ?: "")
                        if (!index.contains(currentSection)) {
                            index.add(currentSection)
                            mediaItems.add(
                                currentSection,
                                listOf(MEDIA_ARTIST_SECTION, currentSection).joinToString("|")
                            )
                        }
                    }
                } else {
                    artists.map { artist ->
                        val kind = if (isSdCardId(artist.id)) MEDIA_ARTIST_ITEM else childMediaId
                        mediaItems.add(
                            artist.name ?: "",
                            listOf(kind, artist.id, artist.name).joinToString("|")
                        )
                    }
                }
            }
            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun getAlbumsForArtist(
        id: String,
        name: String
    ): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        return mainScope.future {
            val albums = serviceScope.future { albumsOfArtist(id, name) }.await()

            if (albums.isNotEmpty()) {
                mediaItems.addPlayAllItem(
                    listOf(MEDIA_ARTIST_PLAY_ID, id, name).joinToString("|")
                )
            }
            albums.map { album ->
                mediaItems.add(
                    album.title ?: "",
                    listOf(MEDIA_ALBUM_ITEM, album.id, album.name).joinToString("|"),
                    imageUri = album.toArtworkUri()
                )
            }
            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun getSongsForAlbum(
        id: String,
        name: String
    ): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        return mainScope.future {
            val songs = serviceScope.future { listSongsInMusicService(id, name) }.await()

            if (songs != null) {
                if (songs.getChildren(includeDirs = true, includeFiles = false).isEmpty() &&
                    songs.getChildren(includeDirs = false, includeFiles = true).isNotEmpty()
                ) {
                    mediaItems.addPlayAllItem(listOf(MEDIA_ALBUM_ITEM, id, name).joinToString("|"))
                }

                // TODO: Paging is not implemented for songs, is it necessary at all?
                val items = songs.getChildren().take(DISPLAY_LIMIT).toMutableList()

                items.sortWith { o1, o2 ->
                    if (o1.isDirectory && o2.isDirectory) {
                        (o1.title ?: "").compareTo(o2.title ?: "")
                    } else if (o1.isDirectory) {
                        -1
                    } else {
                        1
                    }
                }

                items.map { item ->
                    if (item.isDirectory) {
                        mediaItems.add(
                            item.title ?: "",
                            listOf(MEDIA_ALBUM_ITEM, item.id, item.name).joinToString("|"),
                            imageUri = item.toArtworkUri()
                        )
                    } else if (item is Track) {
                        mediaItems.add(
                            item.toMediaItem(
                                listOf(
                                    MEDIA_ALBUM_SONG_ITEM,
                                    id,
                                    name,
                                    item.id
                                ).joinToString("|")
                            )
                        )
                    }
                }
            }

            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun getAlbums(
        type: AlbumListType,
        page: Int? = null
    ): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        return mainScope.future {
            val offset = (page ?: 0) * DISPLAY_LIMIT

            val albums = serviceScope.future {
                if (activeServerProvider.shouldUseId3Tags()) {
                    callWithErrorHandling {
                        musicService.getAlbumList2(
                            type,
                            DISPLAY_LIMIT,
                            offset,
                            null,
                            null
                        )
                    }
                } else {
                    callWithErrorHandling {
                        musicService.getAlbumList(
                            type,
                            DISPLAY_LIMIT,
                            offset,
                            null
                        )
                    }
                }
            }.await()

            // The phone's albums come with the first page; by name they are all there.
            val size = if (type == AlbumListType.SORTED_BY_NAME) 0 else DISPLAY_LIMIT
            val shown = if (page == null) {
                serviceScope.future {
                    car.unified.withSdAlbums(albums.orEmpty(), type, null, size)
                }.await()
            } else {
                albums.orEmpty()
            }

            shown.map { album ->
                mediaItems.add(
                    album.title ?: "",
                    listOf(MEDIA_ALBUM_ITEM, album.id, album.name).joinToString("|"),
                    imageUri = album.toArtworkUri()
                )
            }

            if ((albums?.size ?: 0) >= DISPLAY_LIMIT) {
                mediaItems.add(
                    R.string.search_more,
                    listOf(MEDIA_ALBUM_PAGE_ID, type.typeName, (page ?: 0) + 1).joinToString("|"),
                    null
                )
            }

            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun getPlaylists(): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        return mainScope.future {
            val playlists = serviceScope.future {
                callWithErrorHandling { musicService.getPlaylists(true) }.orEmpty() +
                    car.phone.playlists()
            }.await()

            playlists.map { playlist ->
                mediaItems.add(
                    playlist.name,
                    listOf(MEDIA_PLAYLIST_ITEM, playlist.id, playlist.name)
                        .joinToString("|"),
                    mediaType = MEDIA_TYPE_PLAYLIST
                )
            }
            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun getPlaylist(
        id: String,
        name: String
    ): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        return mainScope.future {
            val content = serviceScope.future { songsOfPlaylist(id, name) }.await()

            if (content != null) {
                if (content.size > 1) {
                    mediaItems.addPlayAllItem(
                        listOf(MEDIA_PLAYLIST_ITEM, id, name).joinToString("|")
                    )
                }

                // Playlist should be cached as it may contain random elements
                playlistCache = Shown(id, content)
                content.take(DISPLAY_LIMIT).map { item ->
                    mediaItems.add(
                        item.toMediaItem(
                            listOf(
                                MEDIA_PLAYLIST_SONG_ITEM,
                                id,
                                name,
                                item.id
                            ).joinToString("|")
                        )
                    )
                }
            }
            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun songsOfPlaylist(id: String, name: String): List<Track>? = car.phone.tracks(id)
        ?: callWithErrorHandling { musicService.getPlaylist(id, name).getTracks() }

    // Android Auto may still show a list from before Discus was started.
    private fun playPlaylist(id: String, name: String): List<Track>? =
        playlistCache?.takeIf { it.id == id }?.tracks ?: songsOfPlaylist(id, name)

    private fun playAlbum(id: String, name: String?): List<Track>? =
        listSongsInMusicService(id, name)?.getTracks()

    private fun getPodcasts(): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        return mainScope.future {
            val podcasts = serviceScope.future {
                callWithErrorHandling { musicService.getPodcastsChannels(false) }
            }.await()

            podcasts?.map { podcast ->
                mediaItems.add(
                    podcast.title ?: "",
                    listOf(MEDIA_PODCAST_ITEM, podcast.id).joinToString("|"),
                    mediaType = MEDIA_TYPE_FOLDER_MIXED
                )
            }
            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun getPodcastEpisodes(
        id: String
    ): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()
        return mainScope.future {
            val episodes = serviceScope.future {
                callWithErrorHandling { musicService.getPodcastEpisodes(id) }
            }.await()

            if (episodes != null) {
                if (episodes.getTracks().count() > 1) {
                    mediaItems.addPlayAllItem(listOf(MEDIA_PODCAST_ITEM, id).joinToString("|"))
                }

                episodes.getTracks().map { episode ->
                    mediaItems.add(
                        episode.toMediaItem(
                            listOf(MEDIA_PODCAST_EPISODE_ITEM, id, episode.id)
                                .joinToString("|")
                        )
                    )
                }
            }
            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun playPodcast(id: String): List<Track>? {
        val episodes = serviceScope.future {
            callWithErrorHandling { musicService.getPodcastEpisodes(id) }
        }.get()
        if (episodes != null) {
            return episodes.getTracks()
        }
        return null
    }

    private fun playPodcastEpisode(id: String, episodeId: String): List<Track>? {
        val episodes = serviceScope.future {
            callWithErrorHandling { musicService.getPodcastEpisodes(id) }
        }.get()
        if (episodes != null) {
            val selectedEpisode = episodes
                .getTracks()
                .firstOrNull { episode -> episode.id == episodeId }
            if (selectedEpisode != null) return listOf(selectedEpisode)
        }
        return null
    }

    private fun getBookmarks(): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()
        return mainScope.future {
            val bookmarks = serviceScope.future {
                callWithErrorHandling { musicService.getBookmarks() }
            }.await()

            if (bookmarks != null) {
                val songs = Util.getSongsFromBookmarks(bookmarks)

                songs.getTracks().map { song ->
                    mediaItems.add(
                        song.toMediaItem(
                            listOf(MEDIA_BOOKMARK_ITEM, song.id).joinToString("|")
                        )
                    )
                }
            }
            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun playBookmark(id: String): List<Track>? {
        val bookmarks = serviceScope.future {
            callWithErrorHandling { musicService.getBookmarks() }
        }.get()
        if (bookmarks != null) {
            val songs = Util.getSongsFromBookmarks(bookmarks)
            val song = songs.getTracks().firstOrNull { song -> song.id == id }
            if (song != null) return listOf(song)
        }
        return null
    }

    private fun getShares(): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        return mainScope.future {
            val shares = serviceScope.future {
                callWithErrorHandling { musicService.getShares(false) }
            }.await()

            shares?.map { share ->
                mediaItems.add(
                    share.name ?: "",
                    listOf(MEDIA_SHARE_ITEM, share.id)
                        .joinToString("|"),
                    mediaType = MEDIA_TYPE_FOLDER_MIXED
                )
            }
            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun getSongsForShare(
        id: String
    ): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        return mainScope.future {
            val shares = serviceScope.future {
                callWithErrorHandling { musicService.getShares(false) }
            }.await()

            val selectedShare = shares?.firstOrNull { share -> share.id == id }
            if (selectedShare != null) {
                if (selectedShare.getEntries().count() > 1) {
                    mediaItems.addPlayAllItem(listOf(MEDIA_SHARE_ITEM, id).joinToString("|"))
                }

                selectedShare.getEntries().map { song ->
                    mediaItems.add(
                        song.toMediaItem(
                            listOf(MEDIA_SHARE_SONG_ITEM, id, song.id).joinToString("|")
                        )
                    )
                }
            }
            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun playShare(id: String): List<Track>? {
        val shares = serviceScope.future {
            callWithErrorHandling { musicService.getShares(false) }
        }.get()
        val selectedShare = shares?.firstOrNull { share -> share.id == id }
        if (selectedShare != null) {
            return selectedShare.getEntries()
        }
        return null
    }

    private fun getStarredSongs(): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        return mainScope.future {
            val songs = serviceScope.future {
                listStarredSongsInMusicService()
            }.await()

            if (songs.isNotEmpty()) {
                if (songs.size > 1) {
                    mediaItems.addPlayAllItem(listOf(MEDIA_SONG_STARRED_ID).joinToString("|"))
                }

                // TODO: Paging is not implemented for songs, is it necessary at all?
                val items = songs.take(DISPLAY_LIMIT)
                starredSongsCache = items
                items.map { song ->
                    mediaItems.add(
                        song.toMediaItem(
                            listOf(MEDIA_SONG_STARRED_ITEM, song.id).joinToString("|")
                        )
                    )
                }
            }
            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun playStarredSongs(): List<Track> =
        starredSongsCache ?: listStarredSongsInMusicService().also { starredSongsCache = it }

    private fun getRandomSongs(): ListenableFuture<LibraryResult<ImmutableList<MediaItem>>> {
        val mediaItems: MutableList<MediaItem> = ArrayList()

        return mainScope.future {
            val songs = serviceScope.future { randomSongs() }.await()

            if (songs.isNotEmpty()) {
                if (songs.size > 1) {
                    mediaItems.addPlayAllItem(listOf(MEDIA_SONG_RANDOM_ID).joinToString("|"))
                }

                // TODO: Paging is not implemented for songs, is it necessary at all?
                randomSongsCache = songs
                songs.map { song ->
                    mediaItems.add(
                        song.toMediaItem(
                            listOf(MEDIA_SONG_RANDOM_ITEM, song.id).joinToString("|")
                        )
                    )
                }
            }
            return@future LibraryResult.ofItemList(mediaItems, null)
        }
    }

    private fun randomSongs(): List<Track> {
        val server = callWithErrorHandling {
            musicService.getRandomSongs(DISPLAY_LIMIT).getChildren()
        }
        return car.unified.withSdRandom(server.orEmpty(), DISPLAY_LIMIT)
            .filterIsInstance<Track>()
    }

    // Android Auto may still show a list from before Discus was started.
    private fun playRandomSongs(): List<Track> =
        randomSongsCache ?: randomSongs().also { randomSongsCache = it }

    private fun listSongsInMusicService(id: String, name: String?): MusicDirectory? {
        car.unified.directory(id)?.let { return it }
        val server = callWithErrorHandling {
            if (activeServerProvider.shouldUseId3Tags()) {
                musicService.getAlbumAsDir(id, name, false)
            } else {
                musicService.getMusicDirectory(id, name, false)
            }
        } ?: return null
        return MusicDirectory().apply { addAll(car.unified.withSdTracksOfAlbum(server)) }
    }

    private fun listStarredSongsInMusicService(): List<Track> {
        val server = callWithErrorHandling {
            if (activeServerProvider.shouldUseId3Tags()) {
                musicService.getStarred2()
            } else {
                musicService.getStarred()
            }
        }
        return car.unified.withSdStarred(server?.songs.orEmpty()).filterIsInstance<Track>()
    }

    private fun MusicDirectory.Child.toArtworkUri(): Uri? {
        if (coverArt.isNullOrBlank()) return null
        val key = FileUtil.getAlbumArtKey(this, true) ?: return null
        val domain = UApp.applicationContext().packageName + ".provider.AlbumArtContentProvider"
        return Uri.Builder()
            .scheme(ContentResolver.SCHEME_CONTENT)
            .authority(domain)
            .path(String.format(Locale.ROOT, "%s|%s", coverArt, key))
            .build()
    }

    private fun MutableList<MediaItem>.add(
        title: String,
        mediaId: String,
        mediaType: Int = MEDIA_TYPE_MIXED,
        isBrowsable: Boolean = false,
        imageUri: Uri? = null
    ) {
        val mediaItem = buildMediaItem(
            title,
            mediaId,
            isPlayable = false,
            isBrowsable = isBrowsable,
            mediaType = mediaType,
            imageUri = imageUri
        )

        this.add(mediaItem)
    }

    @Suppress("LongParameterList")
    private fun MutableList<MediaItem>.add(
        resId: Int,
        mediaId: String,
        groupNameId: Int?,
        isBrowsable: Boolean = true,
        mediaType: Int = MEDIA_TYPE_FOLDER_MIXED,
        icon: Int? = null
    ) {
        val applicationContext = UApp.applicationContext()

        val mediaItem = buildMediaItem(
            applicationContext.getString(resId),
            mediaId,
            isPlayable = !isBrowsable,
            isBrowsable = isBrowsable,
            imageUri = if (icon != null) {
                UiUtil.getUriToDrawable(applicationContext, icon)
            } else {
                null
            },
            group = if (groupNameId != null) {
                applicationContext.getString(groupNameId)
            } else {
                null
            },
            mediaType = mediaType
        )

        this.add(mediaItem)
    }

    private fun MutableList<MediaItem>.addPlayAllItem(mediaId: String) {
        this.add(
            R.string.select_album_play_all,
            mediaId,
            null,
            false,
            icon = R.drawable.media_start
        )
    }

    private fun getSectionFromName(name: String): String {
        var section = name.firstOrNull()?.uppercaseChar() ?: '#'
        if (!section.isLetter()) section = '#'
        return section.toString()
    }

    private fun <T> callWithErrorHandling(function: () -> T): T? {
        // TODO Implement better error handling
        return try {
            function()
        } catch (all: Exception) {
            Timber.i(all)
            null
        }
    }

    private fun Player.setNextRepeatMode() {
        repeatMode =
            when (repeatMode) {
                Player.REPEAT_MODE_OFF -> Player.REPEAT_MODE_ALL
                Player.REPEAT_MODE_ALL -> Player.REPEAT_MODE_ONE
                else -> Player.REPEAT_MODE_OFF
            }
    }

    private fun MediaSession.updateCustomCommands() {
        setCustomLayout(
            buildCustomCommands(
                heartIsCurrentlyOn,
                canShuffle()
            )
        )
    }

    fun updateCustomHeartButton(session: MediaSession, isHeart: Boolean) {
        with(session) {
            setCustomLayout(
                buildCustomCommands(
                    isHeart = isHeart,
                    canShuffle = canShuffle()
                )
            )
        }
    }

    private fun MediaSession.canShuffle() = player.mediaItemCount > 2

    private fun MediaSession.buildCustomCommands(
        isHeart: Boolean = false,
        canShuffle: Boolean = false
    ): ImmutableList<CommandButton> {
        Timber.d("building custom commands (isHeart = %s, canShuffle = %s)", isHeart, canShuffle)

        heartIsCurrentlyOn = isHeart

        return ImmutableList.copyOf(
            buildList {
                // placeholder must come first here because if there is no next button the first
                // custom command button is place right next to the play/pause button
                if (
                    player.repeatMode != Player.REPEAT_MODE_ALL &&
                    player.currentMediaItemIndex == player.mediaItemCount - 1
                ) {
                    add(placeholderButton)
                }

                // due to the previous placeholder the left button will always appear to the left
                // of the default playback items; what does not fit ends up in the overflow menu
                val order = LockButtonSettings.order(
                    LockButtonSettings.left,
                    LockButtonSettings.right
                )
                addAll(order.mapNotNull { buttonOf(it, isHeart, canShuffle) })
            }.asIterable()
        )
    }

    private fun MediaSession.buttonOf(
        which: LockButton,
        isHeart: Boolean,
        canShuffle: Boolean
    ): CommandButton? = when (which) {
        LockButton.HEART -> if (isHeart) heartButtonToggleOff else heartButtonToggleOn

        LockButton.SHUFFLE -> when {
            !canShuffle -> null
            player.shuffleModeEnabled -> shuffleOnButton
            else -> shuffleOffButton
        }

        LockButton.REPEAT -> when (player.repeatMode) {
            Player.REPEAT_MODE_ONE -> repeatOneButton
            Player.REPEAT_MODE_ALL -> repeatAllButton
            else -> repeatOffButton
        }

        LockButton.LIKE, LockButton.DISLIKE -> {
            val mark = player.currentMediaItem?.toTrack()?.let(markOf)
            LockCommands.button(which, marked = mark?.name == which.name)
        }

        LockButton.BACK, LockButton.FORWARD -> LockCommands.button(which)

        LockButton.NONE -> placeholderButton
    }

    fun updateCustomShuffleButton(session: MediaSession) {
        session.updateCustomCommands()
    }
}
