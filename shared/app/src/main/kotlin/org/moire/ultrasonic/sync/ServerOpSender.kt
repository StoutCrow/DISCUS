/*
 * ServerOpSender.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.sync

import kotlinx.coroutines.runBlocking
import org.moire.ultrasonic.api.subsonic.SubsonicRESTException
import org.moire.ultrasonic.data.overlay.PendingOpRow
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.Mark
import org.moire.ultrasonic.service.MusicService
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.Taste

/** Turns what a server call threw into a [SendResult]. Pure. The error codes are Subsonic's. */
object SendClassifier {
    private const val ERR_CLIENT_TOO_OLD = 20
    private const val ERR_SERVER_TOO_OLD = 30
    private const val ERR_BAD_CREDENTIALS = 40
    private const val ERR_TOKEN_UNSUPPORTED = 41
    private const val ERR_NOT_AUTHORIZED = 50
    private const val ERR_NOT_FOUND = 70
    private val httpCode = Regex("code: (\\d{3})")

    fun classify(error: Throwable): SendResult {
        val message = error.message
        if (error is SubsonicRESTException) {
            return when (error.code) {
                ERR_BAD_CREDENTIALS, ERR_TOKEN_UNSUPPORTED, ERR_NOT_AUTHORIZED ->
                    SendResult.AuthFailed(message)

                // The server does not know the method (or speaks another version): do not keep asking.
                ERR_CLIENT_TOO_OLD, ERR_SERVER_TOO_OLD -> SendResult.Unsupported(message)

                // Song or playlist is gone on the server: this change can never succeed.
                ERR_NOT_FOUND -> SendResult.Rejected(message)

                else -> SendResult.Retry(message)
            }
        }
        // ServerError "Server error, code: 404": a missing method looks like this on some servers.
        val http = message?.let { httpCode.find(it)?.groupValues?.get(1)?.toIntOrNull() }
        return when (http) {
            HTTP_NOT_FOUND, HTTP_NOT_IMPLEMENTED -> SendResult.Unsupported(message)
            HTTP_UNAUTHORIZED, HTTP_FORBIDDEN -> SendResult.AuthFailed(message)
            else -> SendResult.Retry(message)
        }
    }

    private const val HTTP_UNAUTHORIZED = 401
    private const val HTTP_FORBIDDEN = 403
    private const val HTTP_NOT_FOUND = 404
    private const val HTTP_NOT_IMPLEMENTED = 501
}

/**
 * Sends queued changes through the existing client of the change's own server
 * ([MusicServiceFactory.forServer]), never the active one. Blocking: call off the main thread.
 */
class ServerOpSender(
    private val factory: MusicServiceFactory,
    private val playlists: ServerPlaylists? = null
) : OpSender {
    override fun send(op: PendingOpRow): SendResult {
        val service = try {
            runBlocking { factory.forServer(op.serverId).musicService }
        } catch (expected: IllegalArgumentException) {
            // The server was deleted: its changes can never be sent. Retrying kept the whole
            // outbox in backoff for hours, so a new playlist edit waited behind them.
            return SendResult.Rejected("server ${op.serverId} no longer exists")
        }
        return try {
            dispatch(service, op)
        } catch (@Suppress("TooGenericExceptionCaught") e: Exception) {
            SendClassifier.classify(e)
        }
    }

    private fun createPlaylist(service: MusicService, op: PendingOpRow): SendResult {
        val payload = PlaylistPayload.decode(op.payload)
        val name = payload.name ?: "Playlist"
        // Newer servers name the new playlist in the answer: use that id. Older ones do
        // not: look the list up by name, newest first (the name may exist twice).
        val createdId = service.createPlaylistReturningId(
            null,
            name,
            payload.songIds.map { Track(id = it) }
        ) ?: PlaylistFinder.newestNamed(service.getPlaylists(true), name)?.id
        return if (createdId != null) SendResult.Created(createdId) else SendResult.Ok
    }

    private fun dispatch(service: MusicService, op: PendingOpRow): SendResult {
        val remoteId = op.remoteId
        return when (OpKind.valueOf(op.kind)) {
            OpKind.RATE -> {
                service.setRating(remoteId.orEmpty(), op.payload?.toIntOrNull() ?: 0)
                SendResult.Ok
            }

            OpKind.STAR -> {
                if (op.payload == "1") service.star(remoteId) else service.unstar(remoteId)
                SendResult.Ok
            }

            // Rebases on the server's current list and also sends a changed name.
            OpKind.PL_REPLACE -> playlists?.send(service, op) ?: run {
                val payload = PlaylistPayload.decode(op.payload)
                // Replaces the whole list and keeps id and name on Subsonic-compatible servers (verify per server).
                service.createPlaylist(remoteId, null, payload.songIds.map { Track(id = it) })
                SendResult.Ok
            }

            OpKind.PL_CREATE -> createPlaylist(service, op)

            OpKind.SCROBBLE -> {
                // Payload is the play time in ms; the song id is the remote id.
                service.scrobble(remoteId.orEmpty(), true, op.payload?.toLongOrNull())
                SendResult.Ok
            }

            OpKind.TASTE -> {
                Taste.send(service, remoteId.orEmpty(), Mark.named(op.payload))
                SendResult.Ok
            }

            OpKind.PL_DELETE -> {
                service.deletePlaylist(remoteId.orEmpty())
                SendResult.Ok
            }
        }
    }
}
