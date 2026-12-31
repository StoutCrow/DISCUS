/*
 * LRUCache.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.util

import java.lang.ref.SoftReference

/**
 * A cache that deletes the least-recently-used items.
 */
class LRUCache<K, V>(private val capacity: Int) {
    // In order of use, so the oldest is the first one and nothing has to be searched for it.
    private val map = object : LinkedHashMap<K, SoftReference<V>>(capacity, LOAD, true) {
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<K, SoftReference<V>>) =
            size > capacity
    }

    @Synchronized
    operator fun get(key: K): V? = map[key]?.get()

    @Synchronized
    fun put(key: K, value: V) {
        map[key] = SoftReference(value)
    }

    @Synchronized
    fun clear() = map.clear()

    companion object {
        private const val LOAD = 0.75f
    }
}
