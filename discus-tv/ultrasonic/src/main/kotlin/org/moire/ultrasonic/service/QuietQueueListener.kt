/*
 * QuietQueueListener.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.service

import androidx.media3.common.Player
import androidx.media3.common.Timeline
import java.lang.reflect.InvocationHandler
import java.lang.reflect.InvocationTargetException
import java.lang.reflect.Method
import java.lang.reflect.Proxy

/**
 * Media3 reports the whole queue as changed when a song's length becomes known, twice for every
 * song that starts. The session then copies every song of the queue to the system, which takes a
 * weak phone so long that the covers stutter. The queue is the same one, so [target] only hears
 * that the song's details changed; it reads the new length from the player then.
 *
 * A proxy, because Kotlin does not delegate the default methods of a Java interface.
 */
internal class QuietQueueListener private constructor(
    private val target: Player.Listener,
    private val player: Player
) : InvocationHandler {
    @Suppress("SpreadOperator") // the only way to pass a call on
    override fun invoke(proxy: Any, method: Method, args: Array<out Any?>?): Any? {
        // By its arguments: the release build renames the methods.
        if (args?.size == 2 && args[0] is Timeline &&
            args[1] == Player.TIMELINE_CHANGE_REASON_SOURCE_UPDATE
        ) {
            target.onMediaMetadataChanged(player.mediaMetadata)
            return null
        }
        if (method.name == "equals" && args?.size == 1) return proxy === args[0]
        return try {
            method.invoke(target, *args.orEmpty())
        } catch (wrapped: InvocationTargetException) {
            throw wrapped.targetException
        }
    }

    companion object {
        fun of(target: Player.Listener, player: Player) = Proxy.newProxyInstance(
            Player.Listener::class.java.classLoader,
            arrayOf(Player.Listener::class.java),
            QuietQueueListener(target, player)
        ) as Player.Listener
    }
}
