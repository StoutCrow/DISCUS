/*
 * CapabilityProbe.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import org.moire.ultrasonic.api.subsonic.SubsonicRESTException
import org.moire.ultrasonic.data.ServerSetting
import org.moire.ultrasonic.data.ServerSettingDao
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.OpenSubsonicInfo

/** What asking a server for its OpenSubsonic extensions came to. */
sealed interface ProbeOutcome {
    data class Supported(val info: OpenSubsonicInfo) : ProbeOutcome

    /** The server has no such method (404, 501, Subsonic error 20 or 30; also 70 "not found"). */
    data object Unsupported : ProbeOutcome

    /** Network or server trouble: nothing is known, nothing is stored, and the probe is tried again. */
    data object Failed : ProbeOutcome
}

/** Pure rules of the capability probe. */
object CapabilityProbe {
    /** The most often a server is asked: once a day. */
    const val RECHECK_MS = 24L * 60 * 60 * 1000

    /** What is stored in `openSubsonicExtensions` for a server that has no such method. */
    const val UNSUPPORTED = "unsupported"

    private const val ERR_NOT_FOUND = 70

    fun shouldProbe(lastCheck: Long?, now: Long): Boolean =
        lastCheck == null || now < lastCheck || now - lastCheck >= RECHECK_MS

    fun outcomeOf(error: Throwable): ProbeOutcome {
        if (error is SubsonicRESTException && error.code == ERR_NOT_FOUND) {
            return ProbeOutcome.Unsupported
        }
        return when (SendClassifier.classify(error)) {
            is SendResult.Unsupported -> ProbeOutcome.Unsupported
            else -> ProbeOutcome.Failed
        }
    }

    /** The names, as the text stored in [ServerSetting.openSubsonicExtensions] (one per line). */
    fun encode(extensions: List<String>): String = extensions.joinToString("\n")

    /** The extension names stored for a server; empty when none or unsupported. */
    fun decode(stored: String?): List<String> =
        if (stored.isNullOrEmpty() || stored == UNSUPPORTED) emptyList() else stored.lines()
}

/**
 * Asks a server what it supports and stores the answer on its [ServerSetting]. At most once per
 * [CapabilityProbe.RECHECK_MS], and only when the caller is off the main thread (every method
 * here blocks). The setting row is read again just before it is written, because the
 * server editor writes the same row.
 */
class CapabilityChecker(
    private val dao: ServerSettingDao,
    private val serviceFor: suspend (Int) -> MusicService,
    private val clock: () -> Long = System::currentTimeMillis
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    /** Fire and forget, off the main thread: for "the user picked this server". */
    fun checkInBackground(serverId: Int) {
        scope.launch { checkIfDue(serverId) }
    }

    /** Probes [serverId] if it is due (or [force]). Returns the outcome, or null when it was not due. */
    suspend fun checkIfDue(serverId: Int, force: Boolean = false): ProbeOutcome? {
        val setting = dao.findById(serverId) ?: return null
        if (!force && !CapabilityProbe.shouldProbe(setting.lastCapabilityCheck, clock())) {
            return null
        }
        val outcome = try {
            ProbeOutcome.Supported(serviceFor(serverId).getOpenSubsonicExtensions())
        } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
            CapabilityProbe.outcomeOf(e)
        }
        store(serverId, outcome)
        return outcome
    }

    private suspend fun store(serverId: Int, outcome: ProbeOutcome) {
        if (outcome == ProbeOutcome.Failed) return
        val fresh = dao.findById(serverId) ?: return
        fresh.lastCapabilityCheck = clock()
        when (outcome) {
            is ProbeOutcome.Supported -> {
                fresh.openSubsonicExtensions = CapabilityProbe.encode(outcome.info.extensions)
                fresh.serverType = outcome.info.type
                // Rating is part of Subsonic itself: an OpenSubsonic server has it unless a real
                // setRating said otherwise (that false is never turned back to true here).
                if (fresh.ratingSupport == null) fresh.ratingSupport = true
            }

            ProbeOutcome.Unsupported -> fresh.openSubsonicExtensions = CapabilityProbe.UNSUPPORTED

            ProbeOutcome.Failed -> Unit
        }
        dao.update(fresh)
    }
}
