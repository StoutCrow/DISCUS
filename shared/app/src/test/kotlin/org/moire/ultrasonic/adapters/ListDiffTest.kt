/*
 * ListDiffTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.adapters

import androidx.recyclerview.widget.DiffUtil
import androidx.recyclerview.widget.ListUpdateCallback
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.moire.ultrasonic.domain.Identifiable

/**
 * Guards the list updates: a refresh that changes nothing must not rebind a single row, and an
 * edit must only touch the rows it changed (this is what keeps scrolling smooth after a refresh).
 */
class ListDiffTest {
    private data class Row(override val id: String, val title: String = "t$id") : Identifiable

    private val callback = BaseAdapter.GenericDiffCallback<Row>()

    private class Counter : ListUpdateCallback {
        var inserted = 0
        var removed = 0
        var changed = 0
        var moved = 0
        override fun onInserted(position: Int, count: Int) {
            inserted += count
        }
        override fun onRemoved(position: Int, count: Int) {
            removed += count
        }
        override fun onMoved(fromPosition: Int, toPosition: Int) {
            moved++
        }
        override fun onChanged(position: Int, count: Int, payload: Any?) {
            changed += count
        }
    }

    private fun diff(old: List<Row>, new: List<Row>): Counter {
        val result = DiffUtil.calculateDiff(object : DiffUtil.Callback() {
            override fun getOldListSize() = old.size
            override fun getNewListSize() = new.size
            override fun areItemsTheSame(o: Int, n: Int) = callback.areItemsTheSame(old[o], new[n])
            override fun areContentsTheSame(o: Int, n: Int) =
                callback.areContentsTheSame(old[o], new[n])
        })
        return Counter().also(result::dispatchUpdatesTo)
    }

    @Test
    fun `same id is the same item, different id is not`() {
        callback.areItemsTheSame(Row("1"), Row("1", "renamed")).shouldBeTrue()
        callback.areItemsTheSame(Row("1"), Row("2")).shouldBeFalse()
    }

    @Test
    fun `content changes are detected by equality`() {
        callback.areContentsTheSame(Row("1"), Row("1")).shouldBeTrue()
        callback.areContentsTheSame(Row("1"), Row("1", "renamed")).shouldBeFalse()
    }

    @Test
    fun `an unchanged refresh of a large list dispatches nothing`() {
        val rows = (1..5000).map { Row(it.toString()) }
        val counter = diff(rows, rows.map { it.copy() })
        listOf(counter.inserted, counter.removed, counter.changed, counter.moved)
            .sum() shouldBeEqualTo 0
    }

    @Test
    fun `one edit and one append only touch those rows`() {
        val old = (1..1000).map { Row(it.toString()) }
        val new = old.map { if (it.id == "10") it.copy(title = "edited") else it } +
            Row("1001")
        val counter = diff(old, new)
        counter.changed shouldBeEqualTo 1
        counter.inserted shouldBeEqualTo 1
        counter.removed shouldBeEqualTo 0
        counter.moved shouldBeEqualTo 0
    }

    @Test
    fun `row ids stay stable for the same id so stable ids keep their rows`() {
        Row("abc").longId shouldBeEqualTo Row("abc", "other title").longId
    }
}
