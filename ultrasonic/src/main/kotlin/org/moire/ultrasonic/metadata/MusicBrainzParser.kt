/*
 * MusicBrainzParser.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import com.fasterxml.jackson.databind.JsonNode
import com.fasterxml.jackson.databind.ObjectMapper

/** Turns MusicBrainz web service JSON (fmt=json) into plain data classes. No I/O. */
object MusicBrainzParser {
    private val mapper = ObjectMapper()

    /** A recording lookup: /ws/2/recording/{id}?inc=... */
    fun parseRecording(json: String): RecordingInfo = recording(mapper.readTree(json))

    /** A recording search: /ws/2/recording?query=... Candidates keep the server's order. */
    fun parseSearch(json: String): List<RecordingInfo> =
        mapper.readTree(json).path("recordings").map { recording(it) }

    private fun recording(node: JsonNode) = RecordingInfo(
        musicBrainzId = text(node, "id").orEmpty(),
        title = text(node, "title"),
        artistCredit = artistCredit(node.path("artist-credit")),
        lengthMs = node.path("length").takeIf { it.isNumber }?.asLong(),
        firstReleaseDate = PartialDate.parse(text(node, "first-release-date")),
        releases = node.path("releases").map { release(it) },
        contributors = contributors(node.path("relations")),
        score = node.path("score").takeIf { it.isNumber }?.asInt()
    )

    private fun release(node: JsonNode): ReleaseInfo {
        val group = node.path("release-group")
        return ReleaseInfo(
            id = text(node, "id").orEmpty(),
            title = text(node, "title"),
            date = PartialDate.parse(text(node, "date")),
            country = text(node, "country"),
            status = text(node, "status"),
            releaseGroupId = text(group, "id"),
            releaseGroupFirstReleaseDate = PartialDate.parse(text(group, "first-release-date"))
        )
    }

    private fun artistCredit(node: JsonNode): String? {
        val credit = node.joinToString("") {
            (text(it, "name") ?: text(it.path("artist"), "name").orEmpty()) +
                it.path("joinphrase").asText("")
        }
        return credit.ifBlank { null }
    }

    /**
     * Artist relations on the recording itself (producer, mix, instrument, vocal, ...) plus
     * artist relations on works the recording performs (composer, lyricist, ...).
     * Needs inc=artist-rels+work-rels+work-level-rels in the request.
     */
    private fun contributors(relations: JsonNode): List<Contributor> {
        val found = mutableListOf<Contributor>()
        for (rel in relations) {
            when (text(rel, "target-type")) {
                "artist" -> contributor(rel, null)?.let { found += it }
                "work" -> {
                    val work = rel.path("work")
                    val workTitle = text(work, "title")
                    for (inner in work.path("relations")) {
                        if (text(inner, "target-type") == "artist") {
                            contributor(inner, workTitle)?.let { found += it }
                        }
                    }
                }
            }
        }
        return found.distinct()
    }

    private fun contributor(rel: JsonNode, viaWork: String?): Contributor? {
        val artist = rel.path("artist")
        val name = text(artist, "name") ?: return null
        val role = text(rel, "type") ?: return null
        return Contributor(
            name = name,
            musicBrainzId = text(artist, "id"),
            role = role,
            details = rel.path("attributes").mapNotNull { it.asText().ifBlank { null } },
            viaWork = viaWork
        )
    }

    private fun text(node: JsonNode, field: String): String? =
        node.path(field).takeIf { it.isTextual }?.asText()?.ifBlank { null }
}
