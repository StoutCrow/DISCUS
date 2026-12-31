/*
 * OpenSubsonicInfo.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.service

/** The answer of `getOpenSubsonicExtensions`: the server's [type] and [extensions] by name. */
data class OpenSubsonicInfo(
    val type: String?,
    val serverVersion: String?,
    val extensions: List<String>
)
