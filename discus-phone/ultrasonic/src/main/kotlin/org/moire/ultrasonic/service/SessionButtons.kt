package org.moire.ultrasonic.service

import androidx.media3.common.Player
import androidx.media3.session.CommandButton
import androidx.media3.session.MediaSession
import androidx.media3.session.SessionCommand
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.util.toTrack

/** What the phone shows on the lock screen and in the notification: the buttons chosen in Settings. */
class SessionButtons(
    private val markOf: (Track) -> Mark? = { null },
    private val toggleMark: (Track, Mark) -> Unit = { _, _ -> }
) {
    val commands: List<CommandButton> get() = LockCommands.all

    fun heart(willHeart: Boolean): CommandButton.Builder = CommandButton.Builder(
        if (willHeart) CommandButton.ICON_HEART_UNFILLED else CommandButton.ICON_HEART_FILLED
    )
        .setDisplayName(if (willHeart) "Favorite" else "Remove from favorites")
        .setCustomIconResId(
            if (willHeart) R.drawable.widget_ic_heart else R.drawable.widget_ic_heart_full
        )

    fun layout(player: Player, choices: CommandChoices): List<CommandButton> =
        LockButtonSettings.order(LockButtonSettings.left, LockButtonSettings.right)
            .mapNotNull { button(it, player, choices) }

    private fun button(which: LockButton, player: Player, choices: CommandChoices): CommandButton? =
        when (which) {
            LockButton.HEART -> choices.heart

            LockButton.SHUFFLE -> choices.shuffle

            LockButton.REPEAT -> choices.repeat

            LockButton.LIKE, LockButton.DISLIKE -> {
                val mark = player.currentMediaItem?.toTrack()?.let(markOf)
                LockCommands.button(which, marked = mark?.name == which.name)
            }

            LockButton.BACK, LockButton.FORWARD -> LockCommands.button(which)

            LockButton.NONE -> choices.placeholder
        }

    /** A mark shows once it is saved: the service then calls updateMarks. */
    fun onCommand(session: MediaSession, command: SessionCommand, scope: CoroutineScope): Boolean {
        val which = listOf(LockButton.LIKE, LockButton.DISLIKE, LockButton.BACK, LockButton.FORWARD)
            .firstOrNull { it.isFor(command) } ?: return false
        val player = session.player
        val track = player.currentMediaItem?.toTrack()
        when {
            which == LockButton.BACK -> player.seekBack()

            which == LockButton.FORWARD -> player.seekForward()

            track != null -> {
                val mark = if (which == LockButton.LIKE) Mark.LIKE else Mark.DISLIKE
                scope.launch { toggleMark(track, mark) }
            }
        }
        return true
    }
}
