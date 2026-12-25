/*
 * LockButtons.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import android.content.Context
import android.os.Build
import android.os.Bundle
import androidx.annotation.DrawableRes
import androidx.annotation.OptIn
import androidx.media3.common.Player
import androidx.media3.common.util.UnstableApi
import androidx.media3.session.CommandButton
import androidx.media3.session.DefaultMediaNotificationProvider
import androidx.media3.session.MediaSession
import androidx.media3.session.SessionCommand
import com.google.common.collect.ImmutableList
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.StringSetting

/** What can stand beside previous, play and next on the lock screen and in the notification. */
enum class LockButton(vararg actions: String) {
    HEART(
        PlaybackService.CUSTOM_COMMAND_TOGGLE_HEART_ON,
        PlaybackService.CUSTOM_COMMAND_TOGGLE_HEART_OFF
    ),
    LIKE(PlaybackService.CUSTOM_COMMAND_LIKE),
    DISLIKE(PlaybackService.CUSTOM_COMMAND_DISLIKE),
    SHUFFLE(PlaybackService.CUSTOM_COMMAND_SHUFFLE),
    REPEAT(PlaybackService.CUSTOM_COMMAND_REPEAT_MODE),
    BACK(PlaybackService.CUSTOM_COMMAND_BACK),
    FORWARD(PlaybackService.CUSTOM_COMMAND_FORWARD),
    NONE;

    private val actions = actions.toSet()

    fun isFor(command: SessionCommand?) = command?.customAction in actions

    companion object {
        /** What cars and watches offer besides the two chosen ones. */
        val OTHERS = listOf(HEART, SHUFFLE, REPEAT)

        fun parse(name: String, default: LockButton) = entries.find { it.name == name } ?: default
    }
}

object LockButtonSettings {
    const val KEY_LEFT = "lock_left"
    const val KEY_RIGHT = "lock_right"
    private var leftName by StringSetting(KEY_LEFT, LockButton.HEART.name)
    private var rightName by StringSetting(KEY_RIGHT, LockButton.SHUFFLE.name)

    val left: LockButton get() = LockButton.parse(leftName, LockButton.HEART)
    val right: LockButton get() = LockButton.parse(rightName, LockButton.SHUFFLE)

    /**
     * Every button in its order: the first two are the outer ones for Android 13 and later. The
     * same button on both sides counts once.
     */
    fun order(left: LockButton, right: LockButton): List<LockButton> =
        listOf(left, right.takeIf { it != left } ?: LockButton.NONE) +
            LockButton.OTHERS.filter { it != left && it != right }
}

/** The buttons that only the lock screen has; the others belong to the session itself. */
@OptIn(UnstableApi::class)
object LockCommands {
    val all: List<CommandButton> = listOf(
        button(LockButton.LIKE, marked = false),
        button(LockButton.DISLIKE, marked = false),
        button(LockButton.BACK),
        button(LockButton.FORWARD)
    )

    fun button(which: LockButton, marked: Boolean = false): CommandButton = when (which) {
        LockButton.LIKE -> build(
            if (marked) {
                CommandButton.ICON_THUMB_UP_FILLED
            } else {
                CommandButton.ICON_THUMB_UP_UNFILLED
            },
            if (marked) R.drawable.widget_ic_like_full else R.drawable.widget_ic_like,
            "Like",
            PlaybackService.CUSTOM_COMMAND_LIKE
        )

        LockButton.DISLIKE -> build(
            if (marked) {
                CommandButton.ICON_THUMB_DOWN_FILLED
            } else {
                CommandButton.ICON_THUMB_DOWN_UNFILLED
            },
            if (marked) R.drawable.widget_ic_dislike_full else R.drawable.widget_ic_dislike,
            "Dislike",
            PlaybackService.CUSTOM_COMMAND_DISLIKE
        )

        LockButton.BACK -> build(
            CommandButton.ICON_SKIP_BACK,
            R.drawable.widget_ic_back,
            "Skip back",
            PlaybackService.CUSTOM_COMMAND_BACK
        )

        LockButton.FORWARD -> build(
            CommandButton.ICON_SKIP_FORWARD,
            R.drawable.widget_ic_forward,
            "Skip forward",
            PlaybackService.CUSTOM_COMMAND_FORWARD
        )

        else -> error("$which belongs to the session")
    }

    private fun build(icon: Int, @DrawableRes picture: Int, name: String, action: String) =
        CommandButton.Builder(icon)
            .setCustomIconResId(picture)
            .setDisplayName(name)
            .setSessionCommand(SessionCommand(action, Bundle.EMPTY))
            .build()
}

/**
 * Up to Android 12 the notification itself orders its buttons: the left one goes in front of
 * previous, the right one after next, and the rest stays away. Later versions of Android take
 * the order from the session.
 */
@OptIn(UnstableApi::class)
class LockButtonNotification(context: Context) : DefaultMediaNotificationProvider(context) {

    override fun getMediaButtons(
        session: MediaSession,
        playerCommands: Player.Commands,
        mediaButtonPreferences: ImmutableList<CommandButton>,
        showPauseButton: Boolean
    ): ImmutableList<CommandButton> {
        val all = super.getMediaButtons(
            session,
            playerCommands,
            mediaButtonPreferences,
            showPauseButton
        )
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) return all
        return ImmutableList.copyOf(
            arrange(all, LockButtonSettings.left, LockButtonSettings.right) { it.sessionCommand }
        )
    }

    companion object {
        internal fun <T> arrange(
            all: List<T>,
            left: LockButton,
            right: LockButton,
            commandOf: (T) -> SessionCommand?
        ): List<T> {
            val (own, player) = all.partition { commandOf(it) != null }
            val first = own.firstOrNull { left.isFor(commandOf(it)) }
            val last = own.firstOrNull { right.isFor(commandOf(it)) }.takeIf { right != left }
            return listOfNotNull(first) + player + listOfNotNull(last)
        }
    }
}
