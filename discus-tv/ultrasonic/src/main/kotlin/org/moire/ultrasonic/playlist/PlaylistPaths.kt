/*
 * PlaylistPaths.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.playlist

import java.net.URLDecoder
import java.text.Normalizer

/** Path handling for playlist files written on other systems (Windows, Linux, phones). Pure. */
object PlaylistPaths {
    private val driveStart = Regex("^[A-Za-z]:([\\\\/]|$)")

    /** `http://` and the like. `file://` is a path, not a stream. */
    fun isStream(entry: String): Boolean {
        val trimmed = entry.trim()
        return "://" in trimmed && !trimmed.startsWith("file://", ignoreCase = true)
    }

    /** `/x`, `C:\x`, `C:/x` or a network share `\\host\share`. */
    fun isAbsolute(path: String): Boolean =
        path.startsWith("/") || path.startsWith("\\") || driveStart.containsMatchIn(path)

    /**
     * Turns one playlist line into a clean path: `file://` removed and percent-decoded, `\` become
     * `/`, Unicode in NFC. Relative entries are resolved against [baseDir] and `..` is folded.
     * `D:\Music\a.mp3` stays `D:/Music/a.mp3`; `\\host\share\a.mp3` becomes `//host/share/a.mp3`.
     */
    fun resolve(entry: String, baseDir: String): String {
        var raw = entry.trim()
        if (raw.startsWith("file://", ignoreCase = true)) {
            raw = URLDecoder.decode(raw.substring("file://".length).replace("+", "%2B"), "UTF-8")
            // file:///D:/x gives /D:/x
            if (raw.length > 2 && raw[0] == '/' && driveStart.containsMatchIn(raw.substring(1))) {
                raw = raw.substring(1)
            }
        }
        raw = Normalizer.normalize(raw.replace('\\', '/'), Normalizer.Form.NFC)
        val base = Normalizer.normalize(baseDir.replace('\\', '/'), Normalizer.Form.NFC)
        val joined = if (isAbsolute(raw)) raw else base.trimEnd('/') + "/" + raw
        return fold(joined)
    }

    private fun fold(joined: String): String {
        val unc = joined.startsWith("//")
        val drive = driveStart.find(joined)?.let { joined.substring(0, 2) }
        val rest = if (drive != null) joined.substring(2) else joined
        val parts = ArrayList<String>()
        for (part in rest.split('/')) {
            when (part) {
                "", "." -> Unit
                ".." -> if (parts.isNotEmpty()) parts.removeAt(parts.lastIndex)
                else -> parts += part
            }
        }
        val body = parts.joinToString("/")
        return when {
            drive != null -> "$drive/$body".trimEnd('/')
            unc -> "//$body"
            else -> "/$body"
        }
    }

    /** [path] relative to [baseDir] when it lies below it, else null. Case-sensitive, `/` only. */
    fun relativeTo(path: String, baseDir: String): String? {
        val base = baseDir.replace('\\', '/').trimEnd('/') + "/"
        return path.replace('\\', '/').takeIf { it.startsWith(base) }?.substring(base.length)
    }
}

/** One "this prefix on the other system is that prefix here" rule. */
data class PathRule(val from: String, val to: String) {
    fun encode(): String = "$from=>$to"

    companion object {
        fun decode(line: String): PathRule? = line.split("=>", limit = 2).takeIf {
            it.size == 2 && it[0].isNotBlank()
        }?.let { PathRule(it[0], it[1]) }

        fun decodeAll(text: String?): List<PathRule> =
            text.orEmpty().lines().mapNotNull { decode(it.trim()) }

        fun encodeAll(rules: List<PathRule>): String = rules.joinToString("\n") { it.encode() }
    }
}

/** Applies ordered [PathRule]s: the first rule whose `from` is a prefix wins; matching ignores case. */
object PathRules {
    fun apply(path: String, rules: List<PathRule>): String {
        for (rule in rules) {
            val from = rule.from.replace('\\', '/').trimEnd('/')
            if (path.equals(from, ignoreCase = true)) return rule.to.trimEnd('/')
            if (path.startsWith("$from/", ignoreCase = true)) {
                return rule.to.replace('\\', '/').trimEnd('/') + path.substring(from.length)
            }
        }
        return path
    }

    /**
     * Proposes rules for a playlist from another system: the longest folder shared by all
     * absolute [entryPaths] that is not already under one of [volumeMusicRoots] is mapped
     * to each root, in order. Returns nothing when the paths already fit.
     */
    fun suggest(entryPaths: List<String>, volumeMusicRoots: List<String>): List<PathRule> {
        val absolute = entryPaths.filter { PlaylistPaths.isAbsolute(it) }
        if (absolute.isEmpty() || volumeMusicRoots.isEmpty()) return emptyList()
        val roots = volumeMusicRoots.map { it.replace('\\', '/').trimEnd('/') }
        if (absolute.all { p ->
                roots.any { p.startsWith("$it/", ignoreCase = true) }
            }
        ) {
            return emptyList()
        }
        val common = commonFolder(absolute)
        if (common.isEmpty() || common == "/") return emptyList()
        return roots.map { PathRule(common, it) }
    }

    private fun commonFolder(paths: List<String>): String {
        val split = paths.map { it.substringBeforeLast('/', "").split('/') }
        var prefix = split.first()
        for (parts in split.drop(1)) {
            val n = prefix.zip(parts).takeWhile { (a, b) -> a.equals(b, ignoreCase = true) }.size
            prefix = prefix.take(n)
        }
        return prefix.joinToString("/")
    }
}
