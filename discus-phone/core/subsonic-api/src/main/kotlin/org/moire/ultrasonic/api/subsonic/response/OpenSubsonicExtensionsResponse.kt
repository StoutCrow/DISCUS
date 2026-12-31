package org.moire.ultrasonic.api.subsonic.response

import org.moire.ultrasonic.api.subsonic.SubsonicAPIVersions
import org.moire.ultrasonic.api.subsonic.SubsonicError
import org.moire.ultrasonic.api.subsonic.models.OpenSubsonicExtension

/**
 * Answer of the OpenSubsonic `getOpenSubsonicExtensions`. The envelope of OpenSubsonic servers
 * also names the server [type] and [serverVersion]; both are null on servers that don't.
 */
class OpenSubsonicExtensionsResponse(
    status: Status,
    version: SubsonicAPIVersions,
    error: SubsonicError?,
    val openSubsonicExtensions: List<OpenSubsonicExtension> = emptyList(),
    val type: String? = null,
    val serverVersion: String? = null
) : SubsonicResponse(status, version, error)
