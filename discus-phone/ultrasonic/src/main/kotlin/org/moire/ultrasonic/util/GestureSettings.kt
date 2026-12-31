/*
 * GestureSettings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

/** What swiping a song row one way does. */
enum class SwipeAction(val key: String) {
    PLAY_NEXT("play_next"),
    ADD_TO_QUEUE("add_to_queue"),
    STAR("star"),
    OFF("off");

    companion object {
        fun parse(key: String, fallback: SwipeAction): SwipeAction =
            entries.firstOrNull { it.key == key } ?: fallback
    }
}

/** Swipe gestures the user can change. The Settings screen uses the same keys in its XML. */
object GestureSettings {
    private var rightKey by StringSetting("swipe_song_right", SwipeAction.PLAY_NEXT.key)
    private var leftKey by StringSetting("swipe_song_left", SwipeAction.ADD_TO_QUEUE.key)

    val songRight get() = SwipeAction.parse(rightKey, SwipeAction.PLAY_NEXT)
    val songLeft get() = SwipeAction.parse(leftKey, SwipeAction.ADD_TO_QUEUE)

    var miniPlayerSkips by BooleanSetting("swipe_mini_player", true)
    var coverSkips by BooleanSetting("swipe_cover", true)
    var tabSwipes by BooleanSetting("swipe_tabs", true)
}
