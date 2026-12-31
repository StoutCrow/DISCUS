package org.moire.ultrasonic.service

import android.os.Handler
import android.os.Looper
import androidx.media3.common.C
import androidx.media3.common.ForwardingPlayer
import androidx.media3.common.MediaItem
import androidx.media3.common.Player
import androidx.media3.common.Timeline
import androidx.media3.common.util.UnstableApi
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.source.ShuffleOrder
import java.util.Random
import kotlin.random.asKotlinRandom
import org.moire.ultrasonic.util.toTrack

internal object ShuffleOrderCoordinator {
    fun shuffled(length: Int, random: Random): IntArray {
        val order = IntArray(length) { it }
        for (i in order.lastIndex downTo 1) {
            val swapIndex = random.nextInt(i + 1)
            val item = order[i]
            order[i] = order[swapIndex]
            order[swapIndex] = item
        }
        return order
    }

    fun anchored(currentIndex: Int, length: Int, random: Random): IntArray {
        if (length <= 0) return IntArray(0)
        val anchor = currentIndex.coerceIn(0, length - 1)
        val order = IntArray(length) { it }
        for (i in anchor + 1 until length) {
            val swapIndex = anchor + 1 + random.nextInt(i - anchor)
            val item = order[i]
            order[i] = order[swapIndex]
            order[swapIndex] = item
        }
        return order
    }

    /**
     * [order] with the places after [from] drawn again, so that heavier songs come rather early
     * and those of weight 0 last. Nothing changes when all weigh the same.
     */
    fun weighted(order: IntArray, from: Int, random: Random, weight: (Int) -> Int): IntArray {
        val luck = random.asKotlinRandom()
        val rest = order.drop(from)
        val weights = rest.associateWith(weight)
        if (weights.values.all { it == TasteBook.PLAIN }) return order
        val keys = weights.mapValues { (_, value) -> TasteBook.shuffleKey(value, luck) }
        return order.copyOf(from) + rest.sortedByDescending(keys::getValue)
    }

    /**
     * [order] with the songs after [from] moved so that each key of [links] is followed by its
     * value. A song that already played, or plays now, stays where it is.
     */
    fun paired(order: IntArray, from: Int, links: Map<Int, Int>): IntArray {
        if (links.isEmpty()) return order
        val result = order.take(from).toMutableList()
        val waiting = order.drop(from).toMutableSet()
        val first = links.entries.associate { (song, next) -> next to song }
        fun addNext() {
            var next = result.lastOrNull()?.let(links::get)
            while (next != null && waiting.remove(next)) {
                result += next
                next = links[next]
            }
        }
        fun add(song: Int) {
            if (!waiting.remove(song)) return
            result += song
            addNext()
        }
        addNext()
        order.drop(from).filter { first[it] !in waiting }.forEach(::add)
        // Only pairs that go in a circle are left.
        order.drop(from).forEach(::add)
        return result.toIntArray()
    }

    fun insertNext(
        assignedOrder: IntArray,
        currentMediaItemIndex: Int,
        insertedRange: IntRange
    ): IntArray {
        val existing = assignedOrder.filter { it !in insertedRange }
        val currentPosition = existing.indexOf(currentMediaItemIndex)
        if (currentPosition == C.INDEX_UNSET) return assignedOrder
        return buildList(assignedOrder.size) {
            addAll(existing.take(currentPosition + 1))
            addAll(insertedRange)
            addAll(existing.drop(currentPosition + 1))
        }.toIntArray()
    }

    fun move(order: IntArray, from: Int, to: Int): IntArray {
        if (from !in order.indices || to !in order.indices || from == to) return order
        val result = order.toMutableList()
        val item = result.removeAt(from)
        result.add(to, item)
        return result.toIntArray()
    }
}

/** Applies Ultrasonic's queue-order semantics while exposing the regular Media3 Player API. */
@androidx.annotation.OptIn(UnstableApi::class)
internal class QueueAwarePlayer(
    player: Player,
    private val taste: () -> TasteBook = { TasteBook() },
    private val disctop: FromDisctop? = null
) : ForwardingPlayer(player) {
    private val mainHandler = Handler(Looper.getMainLooper())

    private val exoPlayer: ExoPlayer?
        get() = wrappedPlayer as? ExoPlayer

    private var steady: SteadyTimeline? = null

    override fun getCurrentTimeline(): Timeline {
        val timeline = super.getCurrentTimeline()
        // The jukebox's own timeline is new each time it is asked for.
        if (exoPlayer == null || timeline.isEmpty) return timeline
        return (steady?.follow(timeline) ?: SteadyTimeline.of(timeline)).also { steady = it }
    }

    private val quiet = HashMap<Player.Listener, Player.Listener>()

    override fun addListener(listener: Player.Listener) = super.addListener(
        quiet.getOrPut(listener) {
            QuietQueueListener.of(listener, player = this)
        }
    )

    override fun removeListener(listener: Player.Listener) =
        super.removeListener(quiet.remove(listener) ?: listener)

    override fun setShuffleModeEnabled(shuffleModeEnabled: Boolean) {
        exoPlayer?.let { exo ->
            val length = exo.mediaItemCount
            exo.shuffleOrder = if (shuffleModeEnabled) {
                val seed = System.currentTimeMillis()
                val current = exo.currentMediaItemIndex
                val order = ShuffleOrderCoordinator.anchored(current, length, Random(seed))
                val next = (current + 1).coerceIn(0, length)
                ShuffleOrder.DefaultShuffleOrder(exo.byTaste(order, next, seed), seed)
            } else {
                ShuffleOrder.UnshuffledShuffleOrder(length)
            }
        }
        super.setShuffleModeEnabled(shuffleModeEnabled)
    }

    override fun addMediaItems(index: Int, mediaItems: List<MediaItem>) {
        val shouldInsertNext = shuffleModeEnabled && index == currentMediaItemIndex + 1
        super.addMediaItems(index, mediaItems)
        if (!shouldInsertNext || mediaItems.isEmpty()) return
        mainHandler.post {
            val exo = exoPlayer ?: return@post
            val assignedOrder = exo.currentTimeline.playOrder()
            val desiredOrder = ShuffleOrderCoordinator.insertNext(
                assignedOrder,
                exo.currentMediaItemIndex,
                index until index + mediaItems.size
            )
            exo.shuffleOrder = ShuffleOrder.DefaultShuffleOrder(
                desiredOrder,
                System.currentTimeMillis()
            )
        }
    }

    private fun ExoPlayer.byTaste(order: IntArray, from: Int, seed: Long): IntArray {
        val book = taste()
        val mixed = ShuffleOrderCoordinator.weighted(order, from, Random(seed)) {
            book.weight(getMediaItemAt(it))
        }
        if (disctop == null || disctop.transitions.none { it.always }) return mixed
        val songs = List(mediaItemCount) { getMediaItemAt(it).toTrack(false) }
        return ShuffleOrderCoordinator.paired(mixed, from, disctop.links(songs))
    }

    fun shuffleFromStart() {
        val exo = exoPlayer ?: return
        val seed = System.currentTimeMillis()
        val mixed = ShuffleOrderCoordinator.shuffled(exo.mediaItemCount, Random(seed))
        val order = exo.byTaste(mixed, 0, seed)
        exo.shuffleOrder = ShuffleOrder.DefaultShuffleOrder(order, seed)
        super.setShuffleModeEnabled(true)
        order.firstOrNull()?.let { seekTo(it, 0) }
    }

    fun moveInPlayOrder(from: Int, to: Int) {
        val exo = exoPlayer
        if (!shuffleModeEnabled || exo == null) {
            moveMediaItem(from, to)
            return
        }
        val desiredOrder = ShuffleOrderCoordinator.move(exo.currentTimeline.playOrder(), from, to)
        exo.shuffleOrder = ShuffleOrder.DefaultShuffleOrder(
            desiredOrder,
            System.currentTimeMillis()
        )
    }

    fun currentShuffleOrder(): IntArray? = exoPlayer
        ?.takeIf { it.shuffleModeEnabled }
        ?.currentTimeline
        ?.playOrder()

    fun restoreShuffleOrder(order: IntArray?) {
        val exo = exoPlayer ?: return
        if (order == null || order.size != exo.mediaItemCount) return
        exo.shuffleOrder = ShuffleOrder.DefaultShuffleOrder(order, System.currentTimeMillis())
    }

    fun setWakeMode(wakeMode: Int) {
        exoPlayer?.setWakeMode(wakeMode)
    }

    private fun Timeline.playOrder(): IntArray {
        val order = IntArray(windowCount)
        var position = 0
        var index = getFirstWindowIndex(true)
        while (index != C.INDEX_UNSET && position < order.size) {
            order[position++] = index
            index = getNextWindowIndex(index, Player.REPEAT_MODE_OFF, true)
        }
        return if (position == order.size) order else order.copyOf(position)
    }
}
