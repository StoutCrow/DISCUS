package org.moire.ultrasonic.service

import androidx.media3.common.Player
import androidx.media3.session.CommandButton
import androidx.media3.session.MediaSession
import androidx.media3.session.SessionCommand
import kotlinx.coroutines.CoroutineScope
import org.moire.ultrasonic.R

/** What the TV's media controls show: love, shuffle and repeat. */
class SessionButtons {
    val commands: List<CommandButton> get() = emptyList()

    fun heart(willHeart: Boolean): CommandButton.Builder = CommandButton.Builder(
        if (willHeart) CommandButton.ICON_STAR_UNFILLED else CommandButton.ICON_STAR_FILLED
    )
        .setDisplayName(if (willHeart) "Love" else "Dislike")
        .setCustomIconResId(
            if (willHeart) R.drawable.rating_star_hollow else R.drawable.rating_star_full
        )

    @Suppress("UNUSED_PARAMETER")
    fun layout(player: Player, choices: CommandChoices): List<CommandButton> =
        listOfNotNull(choices.heart, choices.shuffle, choices.repeat)

    @Suppress("UNUSED_PARAMETER")
    fun onCommand(session: MediaSession, command: SessionCommand, scope: CoroutineScope) = false
}
