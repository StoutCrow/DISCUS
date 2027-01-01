package org.moire.ultrasonic.api.subsonic.models

import com.fasterxml.jackson.annotation.JsonProperty

/**
 * The queue the server keeps for a user. [current] is the id of the song that plays, [currentIndex]
 * its place: which of the two is there depends on the call. [changed] is only compared, so it
 * stays text.
 */
data class PlayQueue(
    val current: String? = null,
    val currentIndex: Int? = null,
    val position: Long = 0,
    val changed: String? = null,
    val changedBy: String? = null,
    @JsonProperty("entry") val entriesList: List<MusicDirectoryChild> = emptyList()
)
