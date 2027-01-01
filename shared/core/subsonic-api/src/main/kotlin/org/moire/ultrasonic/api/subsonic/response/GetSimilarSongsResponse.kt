package org.moire.ultrasonic.api.subsonic.response

import com.fasterxml.jackson.annotation.JsonProperty
import org.moire.ultrasonic.api.subsonic.SubsonicAPIVersions
import org.moire.ultrasonic.api.subsonic.SubsonicError
import org.moire.ultrasonic.api.subsonic.models.MusicDirectoryChild

class GetSimilarSongsResponse(status: Status, version: SubsonicAPIVersions, error: SubsonicError?) :
    SubsonicResponse(status, version, error) {
    @JsonProperty("similarSongs2")
    private val songsWrapper = SimilarSongsWrapper()

    val songsList
        get() = songsWrapper.songsList
}

private class SimilarSongsWrapper(
    @JsonProperty("song") val songsList: List<MusicDirectoryChild> = emptyList()
)
