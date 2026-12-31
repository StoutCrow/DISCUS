package org.moire.ultrasonic.api.subsonic.response

import org.moire.ultrasonic.api.subsonic.SubsonicAPIVersions
import org.moire.ultrasonic.api.subsonic.SubsonicError
import org.moire.ultrasonic.api.subsonic.models.LyricsList

class GetLyricsBySongIdResponse(
    status: Status,
    version: SubsonicAPIVersions,
    error: SubsonicError?,
    val lyricsList: LyricsList = LyricsList()
) : SubsonicResponse(status, version, error)
