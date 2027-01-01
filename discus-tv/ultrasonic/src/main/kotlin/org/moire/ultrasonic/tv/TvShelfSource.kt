package org.moire.ultrasonic.tv

import android.content.Context
import java.security.MessageDigest
import java.util.UUID
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.OkHttpClient
import okhttp3.Request
import org.json.JSONObject
import org.moire.ultrasonic.api.subsonic.allowSelfSignedCertificates
import org.moire.ultrasonic.data.ServerSetting
import timber.log.Timber

/**
 * What Disctop, the phone and the web player have on their shelves, asked of the web player's shelf service
 * (discus-web/shelves/server.mjs) beside the music server, and only read. The last answer is kept, so the
 * shelves also show without it.
 */
class TvShelfSource(context: Context) {
    private val prefs = context.getSharedPreferences("tv_shelf_files", Context.MODE_PRIVATE)

    fun items(): List<TvShelfItem> = prefs.getString(KEY, null)?.let(::parseShelves).orEmpty()

    /** Blocks. True when what is on the shelves changed. */
    fun refresh(server: ServerSetting): Boolean = try {
        val salt = UUID.randomUUID().toString().replace("-", "")
        val address = shelvesAddress(server.url)?.toHttpUrlOrNull()?.newBuilder()
            ?.addQueryParameter("u", server.userName)
            ?.addQueryParameter("t", md5(server.password + salt))
            ?.addQueryParameter("s", salt)
            ?.build()
        val client = OkHttpClient.Builder().apply {
            if (server.allowSelfSignedCertificate) allowSelfSignedCertificates()
        }.build()
        address?.let { client.newCall(Request.Builder().url(it).build()).execute() }.use {
            val text = if (it?.code == HTTP_OK) it.body.string() else null
            val changed = text != null && text != prefs.getString(KEY, null)
            if (changed) prefs.edit().putString(KEY, text).apply()
            changed
        }
    } catch (e: java.io.IOException) {
        Timber.d("The shelves could not be asked for: %s", e.javaClass.simpleName)
        false
    }

    private fun md5(text: String) = MessageDigest.getInstance("MD5")
        .digest(text.toByteArray())
        .joinToString("") { "%02x".format(it) }

    private companion object {
        const val KEY = "files"
        const val HTTP_OK = 200
    }
}

/** The web player answers under /discus beside the server's /music. */
fun shelvesAddress(server: String): String? = server.trimEnd('/')
    .takeIf { it.isNotBlank() }
    ?.let { it.removeSuffix("/music") + "/discus/shelves" }

private val KINDS = mapOf(
    "movie" to TvShelfKind.MOVIES_TV,
    "game" to TvShelfKind.GAMES,
    "book" to TvShelfKind.BOOKS_COMICS,
    "boardgame" to TvShelfKind.BOARD_GAMES,
    "console" to TvShelfKind.DEVICES,
    "tech" to TvShelfKind.DEVICES
)

private val FORMAT_NAMES = mapOf(
    "dvd" to "DVD", "bluray" to "Blu-ray", "4k" to "4K Blu-ray", "vhs" to "VHS",
    "laserdisc" to "LaserDisc", "ebook" to "E-book", "issue" to "Single issue"
)

/** Letters and digits only, lowercased, as every Discus tells names apart. */
private fun plain(text: String) =
    text.lowercase().filter(Char::isLetterOrDigit).ifEmpty { text.trim() }

/** The lines of every file of one [kind], in no order. A file this version does not read is left out. */
private fun lines(files: JSONObject, kind: String): List<JSONObject> {
    val all = files.optJSONArray(kind) ?: return emptyList()
    return (0 until all.length()).flatMap { i ->
        val rows = all.optString(i).split('\n')
        val header = rows.firstOrNull()?.let { runCatching { JSONObject(it) }.getOrNull() }
        if (header?.optInt("version") != 1) {
            emptyList()
        } else {
            rows.drop(1).mapNotNull { runCatching { JSONObject(it) }.getOrNull() }
        }
    }
}

/** The line that counts for each key: the last changed, and on a tie one that keeps it. */
private fun winners(all: List<JSONObject>, key: (JSONObject) -> String): List<JSONObject> =
    all.groupBy(key).values.map { same ->
        same.maxWith(
            compareBy<JSONObject> { it.optLong("changedAt") }
                .thenBy { !it.optBoolean("removed") }
        )
    }.filterNot { it.optBoolean("removed") }

private const val YEAR_DIGITS = 4

/** The music discs: one line for each album on each format. */
private fun discs(files: JSONObject): List<TvShelfItem> = winners(lines(files, "discs")) {
    "${it.optString("format")}|${plain(it.optString("artist"))}|${plain(it.optString("album"))}"
}.mapNotNull { line ->
    val album = text(line, "album") ?: return@mapNotNull null
    val artist = text(line, "artist")
    val format = line.optString("format")
    TvShelfItem(
        id = "disc|${plain(format)}|${plain(artist.orEmpty())}|${plain(album)}",
        kind = TvShelfKind.MUSIC_DISCS,
        title = album,
        format = if (format == "cd") "CD" else format.replaceFirstChar(Char::uppercase),
        author = artist
    )
}

private fun year(line: JSONObject) = line.optInt("year").takeIf { it > 0 }

private fun text(line: JSONObject, name: String) =
    line.optString(name).takeIf { it.isNotBlank() }

/** The shelves out of the service's answer; empty when it is not one. */
fun parseShelves(answer: String): List<TvShelfItem> {
    val files = runCatching { JSONObject(answer) }.getOrNull() ?: return emptyList()
    fun name(l: JSONObject) = "${l.optString("kind")}|${plain(l.optString("title"))}"
    val statuses = winners(lines(files, "notes").filter { it.optString("what") == "status" }) {
        "${name(it)}|${year(it)}"
    }.groupBy(::name)
    val loans = winners(lines(files, "belongings").filter { it.optString("what") == "loan" }) {
        "${name(it)}|${plain(it.optString("format"))}|${year(it)}"
    }.groupBy { "${name(it)}|${plain(it.optString("format"))}" }

    return discs(files) + winners(lines(files, "titles")) {
        "${name(it)}|${plain(it.optString("format"))}|${year(it)}"
    }.mapNotNull { line ->
        val kind = KINDS[line.optString("kind")] ?: return@mapNotNull null
        val title = text(line, "title") ?: return@mapNotNull null
        val format = line.optString("format")
        fun sameYear(other: JSONObject) =
            year(other) == null || year(line) == null || year(other) == year(line)
        val status = statuses[name(line)]?.firstOrNull(::sameYear)
        val progress = ShelfProgress.parse(status?.optString("value"))
        TvShelfItem(
            id = "${name(line)}|${plain(format)}|${year(line)}",
            kind = kind,
            title = title,
            format = FORMAT_NAMES[format] ?: format.replaceFirstChar(Char::uppercase),
            year = year(line),
            progress = progress,
            // 0 when it is not known when: not counted as finished this year
            finishedYear = status?.takeIf { progress == ShelfProgress.FINISHED }
                ?.optString("date")?.take(YEAR_DIGITS)?.toIntOrNull() ?: 0,
            lentTo = loans["${name(line)}|${plain(format)}"]?.firstOrNull(::sameYear)
                ?.let { text(it, "who") },
            director = text(line, "director"),
            author = text(line, "by").takeIf { kind == TvShelfKind.BOOKS_COMICS },
            totalPages = line.optInt("pages").takeIf { it > 0 },
            notes = text(line, "notes")
        )
    }.sortedBy { it.title.lowercase() }
}
