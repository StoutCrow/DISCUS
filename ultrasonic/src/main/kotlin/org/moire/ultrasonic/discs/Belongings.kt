/*
 * Belongings.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.discs

import java.io.File
import java.io.IOException
import java.math.BigDecimal
import java.time.LocalDate
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.json.JSONObject
import org.moire.ultrasonic.service.HistoryFolder
import timber.log.Timber

/** One thing of a shelf: a loan or a price is about a copy, so the format counts. */
data class Thing(
    val kind: String,
    val format: String,
    /** The album of a disc. */
    val title: String,
    /** Only of a disc. */
    val artist: String? = null,
    val year: Int? = null
) {
    val key: String
        get() {
            val name = if (artist != null) Disc.keyOf(artist, title) else normed(title)
            return listOf(kind, normed(format), name, year ?: "").joinToString("|")
        }

    companion object {
        const val DISC = "disc"

        fun of(disc: Disc) = Thing(DISC, disc.format.word, disc.album, disc.artist)

        fun of(title: Title) = Thing(title.kind.word, title.format, title.name, year = title.year)
    }
}

/**
 * Who has borrowed a thing, or what was paid for it. Names and prices are private: they go only
 * in the files of this, and never in a log.
 */
data class Belonging(
    val thing: Thing,
    val what: What,
    val who: String? = null,
    /** The day it was lent or bought, as yyyy-MM-dd. */
    val date: String? = null,
    val due: String? = null,
    val amount: BigDecimal? = null,
    val currency: String? = null,
    override val changedAt: Long = 0,
    override val removed: Boolean = false,
    override val line: String? = null
) : SharedLine {
    enum class What(val word: String) { LOAN("loan"), PAID("paid") }

    override val key get() = "${thing.key}|${what.word}"

    /** The names and the price are not for a log. */
    override fun toString() = "Belonging(${what.word})"

    fun day(): LocalDate? = TitleText.day(date)

    companion object {
        val FILE = LineFile("belongings", ::of, ::written)

        private fun of(line: String): Belonging? {
            val json = parsed(line) ?: return null
            val what = What.entries.find { it.word == json.words("what") }
            val thing = thingOf(json)
            if (what == null || thing == null) return null
            val note = Belonging(
                thing,
                what,
                json.words("who"),
                json.words("date"),
                json.words("due"),
                json.words("amount")?.toBigDecimalOrNull()?.takeIf { it.signum() >= 0 },
                json.words("currency"),
                json.optLong("changedAt"),
                json.optBoolean("removed"),
                line
            )
            return note.takeIf { it.makesSense() }
        }

        private fun thingOf(json: JSONObject): Thing? {
            val isDisc = json.words("kind") == Thing.DISC
            return Thing(
                json.words("kind") ?: return null,
                json.words("format") ?: return null,
                json.words("title") ?: return null,
                json.optString("artist").takeIf { isDisc },
                json.number("year").takeIf { !isDisc }
            )
        }

        /** What is taken away needs no more. */
        private fun Belonging.makesSense() = removed ||
            if (what == What.LOAN) who != null else amount != null && currency != null

        private fun written(note: Belonging): String {
            val isThere = !note.removed
            return (note.line?.let(::parsed) ?: JSONObject()).put("what", note.what.word)
                .put("kind", note.thing.kind)
                .put("format", note.thing.format)
                .orWithout("artist", note.thing.artist)
                .put("title", note.thing.title)
                .orWithout("year", note.thing.year)
                .orWithout("who", note.who.takeIf { isThere })
                .orWithout("date", note.date.takeIf { isThere })
                .orWithout("due", note.due.takeIf { isThere })
                .orWithout("amount", note.amount?.toPlainString().takeIf { isThere })
                .orWithout("currency", note.currency.takeIf { isThere })
                .put("changedAt", note.changedAt)
                .orWithout("removed", true.takeIf { note.removed })
                .toString()
        }
    }
}

/** The loans and prices of every device (docs/owned-discs.md of Disctop, "Lending and prices"). */
class Belongings(
    folder: File,
    device: DiscDevice,
    private val shared: () -> HistoryFolder?,
    private val now: () -> Long = System::currentTimeMillis
) {
    /** By key; without what was taken away. */
    data class State(val all: Map<String, Belonging> = emptyMap()) {
        fun loan(thing: Thing) = all["${thing.key}|${Belonging.What.LOAN.word}"]
        fun paid(thing: Thing) = all["${thing.key}|${Belonging.What.PAID.word}"]

        /** Also of what is not on a shelf any more; those that are due first come first. */
        val loans
            get() = all.values.filter { it.what == Belonging.What.LOAN }
                .sortedWith(compareBy(nullsLast()) { it.due ?: it.date })
    }

    private val lines = SharedLines(Belonging.FILE, File(folder, "belongings.jsonl"), device)
    private val mutableState = MutableStateFlow(State())
    val state: StateFlow<State> = mutableState

    @Synchronized
    fun refresh() {
        try {
            val folder = shared()
            if (folder == null) lines.forgetOthers() else lines.exchange(folder, folder.files())
        } catch (e: IOException) {
            Timber.i(e, "The shared loans and prices could not be used")
        } catch (e: SecurityException) {
            Timber.w(e, "The shared folder may not be used any more")
        }
        show()
    }

    private fun show() {
        mutableState.value = State(lines.winners().filterValues { !it.removed })
    }

    @Synchronized
    @Throws(IOException::class)
    fun note(notes: List<Belonging>) {
        val before = lines.winners()
        lines.save(notes.map { changed(it, before[it.key]) }) { note, line ->
            note.copy(line = line)
        }
        show()
        refresh()
    }

    private fun changed(note: Belonging, last: Belonging?) = note.copy(
        changedAt = maxOf(now(), (last?.changedAt ?: 0) + 1),
        line = last?.line ?: note.line
    )

    @Throws(IOException::class)
    fun takeAway(note: Belonging) = note(listOf(note.copy(removed = true)))

    /** Things that got another name take their loan and price along. */
    @Synchronized
    @Throws(IOException::class)
    fun move(things: List<Pair<Thing, Thing>>) {
        val all = state.value.all
        val changes = things.filter { (old, new) -> old.key != new.key }.flatMap { (old, new) ->
            Belonging.What.entries.mapNotNull { all["${old.key}|${it.word}"] }.flatMap { note ->
                val moved = note.copy(thing = new)
                listOfNotNull(note.copy(removed = true), moved.takeIf { it.key !in all })
            }
        }
        if (changes.isNotEmpty()) note(changes)
    }
}
