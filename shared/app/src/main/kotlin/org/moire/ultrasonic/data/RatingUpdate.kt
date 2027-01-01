/*
 * RatingUpdate.kt
 * Copyright (C) 2009-2023 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.data

import androidx.media3.common.Rating
import org.moire.ultrasonic.domain.Track

/**
 * A rating or star the user set. [track] is the song when the sender knows it (needed to route
 * the change by server and to key it in the overlay); null for albums and bare ids.
 */
data class RatingUpdate(
    val id: String,
    val rating: Rating,
    val success: Boolean? = null,
    val track: Track? = null
)
