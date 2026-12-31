/*
 * LinerLookup.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.metadata

import java.io.IOException
import kotlin.math.abs
import okhttp3.HttpUrl.Companion.toHttpUrl
import org.json.JSONObject

/**
 * An album's liner notes, the way Disctop finds them: MusicBrainz (the release, its label and
 * credits), the Cover Art Archive (back cover and booklet) and Wikipedia by way of Wikidata (the
 * story). Only the names of the artist and the album go out, then the public ids that came back.
 */
class LinerLookup(private val sites: ArtistLookup, val store: LinerStore) {
    /**
     * What is kept, or what the sites say now. [songs] and [year] only choose between editions.
     * Kept only when every site answered, so that half an answer is never taken for the whole.
     */
    @Throws(IOException::class)
    fun notes(artist: String, album: String, songs: Int, year: Int): LinerNotes {
        store.kept(artist, album)?.let { return it }
        val found = find(artist, album, songs, year) ?: LinerNotes(found = false)
        return store.keep(artist, album, found, sites::bytes)
    }

    private fun find(artist: String, album: String, songs: Int, year: Int): LinerNotes? {
        val best = releaseOf(artist, album, songs, year)?.text("id") ?: return null
        val url = musicBrainz("release/$best")
            .addQueryParameter(
                "inc",
                "recordings artist-credits labels release-groups artist-rels " +
                    "recording-level-rels work-rels work-level-rels"
            ).build()
        val release = sites.musicBrainz(url) ?: return null
        val group = release.optJSONObject("release-group")
        val groupId = group?.text("id")
        val (story, storyUrl) = groupId?.let(::story) ?: (emptyList<LinerStory>() to "")
        return LinerNotes(
            url = "https://musicbrainz.org/release/$best",
            firstReleased = group?.text("first-release-date").orEmpty(),
            edition = listOfNotNull(
                release.text("date"),
                country(release.text("country")),
                release.optJSONArray("media").items().firstNotNullOfOrNull { it.text("format") },
                release.text("disambiguation")
            ).joinToString(),
            labels = release.optJSONArray("label-info").items().map {
                val name = it.optJSONObject("label")?.text("name")
                listOfNotNull(name, it.text("catalog-number")).joinToString(" ")
            }.filter { it.isNotEmpty() }.distinct(),
            credits = LinerCredits.group(creditsOf(release), tracksOf(release).size),
            story = story,
            storyUrl = storyUrl,
            images = images(best, release, groupId)
        )
    }

    private fun musicBrainz(path: String) = "https://musicbrainz.org/ws/2/".toHttpUrl().newBuilder()
        .addPathSegments(path).addQueryParameter("fmt", "json")

    private fun releaseOf(artist: String, album: String, songs: Int, year: Int): JSONObject? {
        val first = ArtistAlbums.firstArtist(artist)
        val bare = ArtistAlbums.bareTitle(album)
        val url = musicBrainz("release").addQueryParameter("limit", "50")
            .addQueryParameter("query", "release:${quoted(bare)} AND artist:${quoted(first)}")
            .build()
        val title = ArtistAlbums.titleKey(album)
        val names = setOf(ArtistAlbums.key(artist), ArtistAlbums.key(first))
        return sites.musicBrainz(url)?.optJSONArray("releases").items().filter { release ->
            val credit = release.optJSONArray("artist-credit").items()
            val whole = credit.joinToString("") {
                it.text("name").orEmpty() +
                    (if (it.isNull("joinphrase")) "" else it.optString("joinphrase"))
            }
            release.text("id") != null &&
                ArtistAlbums.titleKey(release.text("title").orEmpty()) == title &&
                (
                    credit.mapNotNull {
                        it.text("name")
                    } + whole
                    ).any { ArtistAlbums.key(it) in names }
        }.minWithOrNull(
            compareBy<JSONObject>(
                { it.optJSONObject("release-group")?.text("primary-type") != "Album" },
                {
                    (
                        it.optJSONObject(
                            "release-group"
                        )?.optJSONArray("secondary-types")?.length() ?: 0
                        ) >
                        0
                },
                { it.text("status") != "Official" },
                { it.optInt("track-count") < songs },
                { abs(it.optInt("track-count") - songs) },
                { year <= 0 || it.text("date")?.startsWith("$year") != true },
                { it.text("date") ?: LATE }
            )
        )
    }

    private fun quoted(text: String) =
        "\"" + text.replace("\\", "\\\\").replace("\"", "\\\"") + "\""

    private fun tracksOf(release: JSONObject) =
        release.optJSONArray("media").items().flatMap { it.optJSONArray("tracks").items() }

    /** Everyone on the release, its recordings and their works. */
    private fun creditsOf(release: JSONObject): List<RawCredit> {
        val all = ArrayList<RawCredit>()
        fun add(of: JSONObject?, track: Int) =
            of?.optJSONArray("relations").items().forEach { rel ->
                val name = rel.optJSONObject("artist")?.text("name")
                val role = roleOf(rel)
                if (name != null && role != null) all += RawCredit(role, name, track)
            }
        add(release, 0)
        tracksOf(release).forEachIndexed { index, track ->
            val recording = track.optJSONObject("recording")
            add(recording, index + 1)
            recording?.optJSONArray("relations").items()
                .forEach { add(it.optJSONObject("work"), index + 1) }
        }
        return all
    }

    private fun roleOf(rel: JSONObject): String? = when (val type = rel.text("type")) {
        "instrument" -> rel.optJSONArray("attributes")
            ?.let { all -> List(all.length(), all::optString).joinToString() }
            ?.takeIf { it.isNotEmpty() }?.replaceFirstChar(Char::uppercaseChar) ?: "Instruments"

        else -> ROLES[type]
    }

    /** The back and the inside of this release, or else the back of another edition. */
    private fun images(id: String, release: JSONObject, groupId: String?): List<LinerImage> {
        fun JSONObject.hasArt(what: String) =
            optJSONObject("cover-art-archive")?.optBoolean(what) == true
        val other = if (release.hasArt("back") || groupId == null) {
            null
        } else {
            val url = musicBrainz("release").addQueryParameter("release-group", groupId)
                .addQueryParameter("status", "official").addQueryParameter("limit", "100").build()
            sites.musicBrainz(url)?.optJSONArray("releases").items()
                .filter { it.hasArt("back") }.minByOrNull { it.text("date") ?: LATE }
        }
        if (other == null && !release.hasArt("artwork")) return emptyList()
        val from = other?.text("id") ?: id
        val art = sites.get("https://coverartarchive.org/release/$from".toHttpUrl())
            ?.let(::JSONObject)?.optJSONArray("images").items()
        val back = art.filter { "Back" in it.kinds() }.map { image ->
            val edition = listOfNotNull(
                other?.text("date")?.take(YEAR),
                country(other?.text("country"))
            ).joinToString()
            image to if (edition.isEmpty()) "Back cover" else "Back cover ($edition edition)"
        }
        // The inside of another edition would pass for this one's.
        val inner = if (other != null) {
            emptyList()
        } else {
            art.filter { "Back" !in it.kinds() }.mapNotNull { image ->
                INSIDE.entries.firstOrNull { it.key in image.kinds() }?.let { image to it.value }
            }.take(MOST_INNER)
        }
        return (back + inner).mapNotNull { (image, caption) ->
            val small = image.optJSONObject("thumbnails")
            val link = small?.text("500") ?: small?.text("large") ?: return@mapNotNull null
            LinerImage(caption, link.replaceFirst("http://", "https://"))
        }
    }

    private fun JSONObject.kinds() =
        optJSONArray("types")?.let { all -> List(all.length(), all::optString) }.orEmpty()

    private fun story(groupId: String): Pair<List<LinerStory>, String>? {
        val url = musicBrainz("release-group/$groupId").addQueryParameter("inc", "url-rels").build()
        val link = sites.musicBrainz(url)?.optJSONArray("relations").items()
            .firstOrNull { it.text("type") == "wikidata" }?.optJSONObject("url")?.text("resource")
        val article = sites.articleOn(link, introOnly = false) ?: return null
        return partsOf(article.text) to article.url
    }

    companion object {
        private const val LATE = "9999"
        private const val YEAR = 4
        private const val MOST_INNER = 3
        private const val MOST_PARTS = 4
        private const val INTRO = 4
        private const val PART = 3
        private val INSIDE = mapOf("Booklet" to "Booklet", "Medium" to "Disc")
        private val TELLING = listOf(
            "background",
            "recording",
            "production",
            "composition",
            "artwork",
            "packaging",
            "title"
        )
        private val ROLES = mapOf(
            "composer" to "Written by", "writer" to "Written by", "lyricist" to "Lyrics",
            "arranger" to "Arranged by", "instrument arranger" to "Arranged by",
            "vocal arranger" to "Arranged by", "orchestrator" to "Arranged by",
            "producer" to "Produced by", "engineer" to "Recorded by", "recording" to "Recorded by",
            "audio" to "Recorded by", "sound" to "Recorded by", "mix" to "Mixed by",
            "mastering" to "Mastered by", "vocal" to "Vocals", "performer" to "Performed by",
            "performing orchestra" to "Performed by", "orchestra" to "Performed by",
            "conductor" to "Conducted by", "programming" to "Programming",
            "design/illustration" to "Design and illustration",
            "design" to "Design and illustration", "graphic design" to "Design and illustration",
            "illustration" to "Design and illustration", "art direction" to "Art direction",
            "photography" to "Photography", "liner notes" to "Sleeve notes"
        )

        private fun country(code: String?) = when (code) {
            "XW" -> "worldwide"
            "XE" -> "Europe"
            else -> code
        }

        /** The intro, then the parts that tell how the record came to be. */
        internal fun partsOf(article: String): List<LinerStory> {
            val parts = ArrayList<LinerStory>()
            var heading = ""
            var lines = ArrayList<String>()
            fun close() {
                val most = if (heading.isEmpty()) INTRO else PART
                val tells = heading.isEmpty() || TELLING.any { heading.contains(it, true) }
                if (lines.isNotEmpty() && tells) {
                    parts += LinerStory(heading, lines.take(most).joinToString("\n\n"))
                }
                lines = ArrayList()
            }
            article.lines().map(String::trim).filter(String::isNotEmpty).forEach { line ->
                if (line.startsWith("=")) {
                    close()
                    heading = line.trim('=', ' ')
                } else {
                    lines += line
                }
            }
            close()
            return parts.take(MOST_PARTS)
        }
    }
}
