/*
 * EditPack.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import com.fasterxml.jackson.databind.JsonNode
import com.fasterxml.jackson.databind.ObjectMapper
import com.fasterxml.jackson.databind.node.ObjectNode

/** Which song an edit is about. Any one field may be missing. */
data class EditMatch(
    val musicBrainzRecordingId: String?,
    val path: String?,
    val sha256: String? = null
)

data class EditCredit(val name: String, val role: String, val musicBrainzId: String?)

/** Only the fields the user accepted; a null or empty field was not accepted. */
data class EditValues(
    val releaseDate: String? = null,
    val firstReleaseDate: String? = null,
    val credits: List<EditCredit> = emptyList(),
    val coverUrl: String? = null
) {
    val isEmpty: Boolean
        get() = releaseDate == null && firstReleaseDate == null &&
            credits.isEmpty() && coverUrl == null
}

/** Where the accepted values came from. */
data class EditSource(val release: String?, val recording: String?)

data class SongEdit(val match: EditMatch, val set: EditValues, val source: EditSource) {
    /** One edit per song: a newer edit with the same key replaces the older one. */
    val key: String get() = match.musicBrainzRecordingId ?: match.path.orEmpty()
}

/**
 * The version 1 "edit pack" file read by Discus Desktop (see docs/song-info-handover.md).
 * The phone's private overlay uses the same format. Unknown fields are ignored on read.
 */
object EditPackJson {
    const val VERSION = 1
    private val mapper = ObjectMapper()

    fun write(edits: List<SongEdit>, createdAt: String, device: String = "phone"): String {
        val root = mapper.createObjectNode()
        root.put("version", VERSION)
        root.put("createdAt", createdAt)
        root.put("device", device)
        val array = root.putArray("edits")
        edits.forEach { array.add(editNode(it)) }
        return mapper.writerWithDefaultPrettyPrinter().writeValueAsString(root)
    }

    fun read(json: String): List<SongEdit> = mapper.readTree(json).path("edits").map { edit ->
        val match = edit.path("match")
        val set = edit.path("set")
        val source = edit.path("source")
        SongEdit(
            EditMatch(
                text(match, "musicBrainzRecordingId"),
                text(match, "path"),
                text(match, "sha256")
            ),
            EditValues(
                releaseDate = text(set, "releaseDate"),
                firstReleaseDate = text(set, "firstReleaseDate"),
                credits = set.path("credits").mapNotNull { credit(it) },
                coverUrl = text(set, "coverUrl")
            ),
            EditSource(text(source, "release"), text(source, "recording"))
        )
    }

    private fun credit(node: JsonNode): EditCredit? {
        val name = text(node, "name") ?: return null
        val role = text(node, "role") ?: return null
        return EditCredit(name, role, text(node, "musicBrainzId"))
    }

    private fun editNode(edit: SongEdit): ObjectNode {
        val node = mapper.createObjectNode()
        node.set<ObjectNode>(
            "match",
            obj(
                "musicBrainzRecordingId" to edit.match.musicBrainzRecordingId,
                "path" to edit.match.path,
                "sha256" to edit.match.sha256
            )
        )
        val set = obj(
            "releaseDate" to edit.set.releaseDate,
            "firstReleaseDate" to edit.set.firstReleaseDate,
            "coverUrl" to edit.set.coverUrl
        )
        if (edit.set.credits.isNotEmpty()) {
            val credits = set.putArray("credits")
            edit.set.credits.forEach {
                credits.add(
                    obj("name" to it.name, "role" to it.role, "musicBrainzId" to it.musicBrainzId)
                )
            }
        }
        node.set<ObjectNode>("set", set)
        node.set<ObjectNode>(
            "source",
            obj("release" to edit.source.release, "recording" to edit.source.recording)
        )
        return node
    }

    /** An object holding only the non-null values. */
    private fun obj(vararg fields: Pair<String, String?>): ObjectNode {
        val node = mapper.createObjectNode()
        fields.forEach { (name, value) -> if (value != null) node.put(name, value) }
        return node
    }

    private fun text(node: JsonNode, field: String): String? =
        node.path(field).takeIf { it.isTextual }?.asText()?.ifBlank { null }
}
