package org.moire.ultrasonic.api.subsonic.response

import org.moire.ultrasonic.api.subsonic.SubsonicAPIVersions
import org.moire.ultrasonic.api.subsonic.SubsonicError
import org.moire.ultrasonic.api.subsonic.models.PlayQueue

/** Answer of `getPlayQueue` ([playQueue]) and of `getPlayQueueByIndex` ([playQueueByIndex]). */
class GetPlayQueueResponse(
    status: Status,
    version: SubsonicAPIVersions,
    error: SubsonicError?,
    val playQueue: PlayQueue? = null,
    val playQueueByIndex: PlayQueue? = null
) : SubsonicResponse(status, version, error)
