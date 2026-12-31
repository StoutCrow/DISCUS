package org.moire.ultrasonic.api.subsonic.models

/** One extension an OpenSubsonic server supports, with the versions of it that it speaks. */
data class OpenSubsonicExtension(val name: String = "", val versions: List<Int> = emptyList())
