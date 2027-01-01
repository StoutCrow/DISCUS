/*
 * CoverArt.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import com.fasterxml.jackson.databind.JsonNode
import com.fasterxml.jackson.databind.ObjectMapper

/** One picture of a release on the Cover Art Archive. All urls are https. */
data class CoverImage(
    val id: String,
    val types: List<String>,
    val comment: String?,
    val thumb250: String?,
    val thumb500: String?,
    val fullUrl: String?
) {
    val isFront: Boolean get() = types.any { it.equals("Front", ignoreCase = true) }
}

/** Turns a Cover Art Archive listing (coverartarchive.org/release/{id}) into [CoverImage]s. */
object CoverArtParser {
    private val mapper = ObjectMapper()

    /** Front covers first, otherwise the archive's order. */
    fun parse(json: String): List<CoverImage> = mapper.readTree(json).path("images")
        .map { image(it) }
        .filter { it.thumb250 != null || it.thumb500 != null || it.fullUrl != null }
        .sortedByDescending { it.isFront }

    private fun image(node: JsonNode): CoverImage {
        val thumbs = node.path("thumbnails")
        return CoverImage(
            id = node.path("id").asText(""),
            types = node.path("types").map { it.asText() },
            comment = text(node, "comment"),
            thumb250 = https(text(thumbs, "250") ?: text(thumbs, "small")),
            thumb500 = https(text(thumbs, "500") ?: text(thumbs, "large")),
            fullUrl = https(text(node, "image"))
        )
    }

    /** The archive still lists some old addresses as http, which Android blocks. */
    internal fun https(url: String?): String? =
        url?.let { if (it.startsWith("http://")) "https://" + it.removePrefix("http://") else it }

    private fun text(node: JsonNode, field: String): String? =
        node.path(field).takeIf { it.isTextual }?.asText()?.ifBlank { null }
}
