/*
 * PlaylistMerge.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.playlist

/** What a playlist sync does for one linked playlist. */
enum class PlaylistSyncAction {
    NONE,

    /** Only the device list changed: replace the server list with it. */
    PUSH,

    /** Only the server list changed: replace the device list with it. */
    PULL,

    /** Both changed: both end up holding [PlaylistMergeResult.merged]. */
    MERGE
}

/** The "+N -M moved K" line of a dry run, for the list that will be overwritten. */
data class DiffSummary(val added: Int, val removed: Int, val moved: Int) {
    val isEmpty: Boolean get() = added == 0 && removed == 0 && moved == 0
}

data class PlaylistMergeResult(
    val action: PlaylistSyncAction,
    /** The list both sides will hold afterwards (the changed side's list for PUSH and PULL). */
    val merged: List<String>,
    /** What changes on the side that is overwritten. */
    val summary: DiffSummary
)

/**
 * Three-way merge of two lists of track keys against the list both agreed on last time.
 * Duplicates are allowed: counts are merged per key, order comes from the server (remote)
 * list, and additions made on the device are appended after the server's. A song removed on
 * one side and moved on the other stays (the safer outcome).
 */
object PlaylistMerge {
    fun merge(base: List<String>, local: List<String>, remote: List<String>): PlaylistMergeResult {
        val localChanged = local != base
        val remoteChanged = remote != base
        return when {
            local == remote -> PlaylistMergeResult(
                PlaylistSyncAction.NONE,
                local,
                DiffSummary(0, 0, 0)
            )

            localChanged && !remoteChanged ->
                PlaylistMergeResult(PlaylistSyncAction.PUSH, local, summarize(remote, local))

            remoteChanged && !localChanged ->
                PlaylistMergeResult(PlaylistSyncAction.PULL, remote, summarize(local, remote))

            else -> {
                val merged = mergeBoth(base, local, remote)
                PlaylistMergeResult(PlaylistSyncAction.MERGE, merged, summarize(remote, merged))
            }
        }
    }

    @Suppress("CyclomaticComplexMethod") // one pass over both sides; splitting it hides the rules
    private fun mergeBoth(
        base: List<String>,
        local: List<String>,
        remote: List<String>
    ): List<String> {
        val baseN = counts(base)
        val localN = counts(local)
        val remoteN = counts(remote)
        val movedRemote = movedKeys(base, remote)
        val movedLocal = movedKeys(base, local)
        val target = HashMap<String, Int>()
        for (key in baseN.keys + localN.keys + remoteN.keys) {
            val b = baseN[key] ?: 0
            var dl = (localN[key] ?: 0) - b
            var dr = (remoteN[key] ?: 0) - b
            // A removal loses against a move of the same song on the other side.
            if (dl < 0 && key in movedRemote) dl = 0
            if (dr < 0 && key in movedLocal) dr = 0
            val delta = when {
                dl > 0 && dr > 0 -> maxOf(dl, dr)
                dl < 0 && dr < 0 -> minOf(dl, dr)
                else -> dl + dr
            }
            target[key] = maxOf(0, b + delta)
        }
        val result = ArrayList<String>(remote.size)
        val kept = HashMap<String, Int>()
        for (key in remote) {
            val n = kept.getOrDefault(key, 0)
            if (n < (target[key] ?: 0)) {
                result += key
                kept[key] = n + 1
            }
        }
        for (key in local) {
            val n = kept.getOrDefault(key, 0)
            if (n < (target[key] ?: 0)) {
                result += key
                kept[key] = n + 1
            }
        }
        return result
    }

    /** Added, removed and moved songs when [from] becomes [to]. */
    fun summarize(from: List<String>, to: List<String>): DiffSummary {
        val a = counts(from)
        val b = counts(to)
        var added = 0
        var removed = 0
        for (key in a.keys + b.keys) {
            val d = (b[key] ?: 0) - (a[key] ?: 0)
            if (d > 0) added += d else removed -= d
        }
        return DiffSummary(added, removed, movedKeys(from, to).size)
    }

    private fun counts(list: List<String>): Map<String, Int> {
        val map = HashMap<String, Int>()
        for (key in list) map[key] = (map[key] ?: 0) + 1
        return map
    }

    /**
     * Songs (listed once in both lists) whose place relative to the others changed: those not
     * on the longest run that keeps its order.
     */
    private fun movedKeys(from: List<String>, to: List<String>): Set<String> {
        val a = counts(from)
        val b = counts(to)
        val fromIndex = HashMap<String, Int>()
        from.forEachIndexed { i, k -> if (a[k] == 1 && b[k] == 1) fromIndex[k] = i }
        val sequence = to.filter { it in fromIndex }
        val positions = sequence.map { fromIndex.getValue(it) }
        val stay = longestIncreasing(positions)
        return sequence.filterIndexed { i, _ -> i !in stay }.toSet()
    }

    /** Indexes (into [values]) of one longest strictly increasing subsequence. */
    private fun longestIncreasing(values: List<Int>): Set<Int> {
        val tails = ArrayList<Int>() // index into values of the smallest tail per length
        val previous = IntArray(values.size) { -1 }
        for (i in values.indices) {
            var lo = 0
            var hi = tails.size
            while (lo < hi) {
                val mid = (lo + hi) / 2
                if (values[tails[mid]] < values[i]) lo = mid + 1 else hi = mid
            }
            if (lo > 0) previous[i] = tails[lo - 1]
            if (lo == tails.size) tails += i else tails[lo] = i
        }
        val result = HashSet<Int>()
        var at = tails.lastOrNull() ?: -1
        while (at >= 0) {
            result += at
            at = previous[at]
        }
        return result
    }
}
