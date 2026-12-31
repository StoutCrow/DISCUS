package org.moire.ultrasonic.api.subsonic.response

import org.moire.ultrasonic.api.subsonic.SubsonicAPIVersions
import org.moire.ultrasonic.api.subsonic.SubsonicError
import org.moire.ultrasonic.api.subsonic.models.Playlist

/**
 * Answer of `createPlaylist`. Newer servers return the playlist that was created (so its id is
 * known); older ones return nothing, and [playlist] stays at its default with a blank id.
 */
class CreatePlaylistResponse(
    status: Status,
    version: SubsonicAPIVersions,
    error: SubsonicError?,
    val playlist: Playlist = Playlist()
) : SubsonicResponse(status, version, error)
