package org.moire.ultrasonic.api.subsonic.models

/** OpenSubsonic `replayGain` of a song. Gains are in dB; a missing value is null. */
data class ReplayGainInfo(
    val trackGain: Float? = null,
    val albumGain: Float? = null,
    val trackPeak: Float? = null,
    val albumPeak: Float? = null,
    val baseGain: Float? = null,
    val fallbackGain: Float? = null
)
