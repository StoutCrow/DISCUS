/*
 * TitleShelf.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import java.io.File
import java.io.IOException
import java.time.LocalDate
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.moire.ultrasonic.service.HistoryFolder
import timber.log.Timber

/**
 * The movies and games the user owns on a disc and what they say about them, the same on all
 * their devices through a folder they share, and the Steam games that a PC lists there.
 * Everything here blocks but [state].
 */
class TitleShelf(
    folder: File,
    device: DiscDevice,
    private val shared: () -> HistoryFolder?,
    private val now: () -> Long = System::currentTimeMillis
) {
    /** [notes] has also the facts that were taken away. */
    data class State(
        val titles: List<Title> = emptyList(),
        val steam: List<SteamGame> = emptyList(),
        val notes: List<TitleNote> = emptyList()
    ) {
        val book by lazy { TitleBook(titles, steam, notes) }
    }

    private val titles = SharedLines(TitleFile.TITLES, File(folder, "titles.jsonl"), device)
    private val notes = SharedLines(TitleFile.NOTES, File(folder, "title-notes.jsonl"), device)
    private val steam = Theirs(TitleFile.STEAM, TitleFile::games)

    private val mutableState = MutableStateFlow(State())
    val state: StateFlow<State> = mutableState

    /** Brings this phone and the shared folder up to date with each other. */
    @Synchronized
    fun refresh() {
        try {
            val folder = shared()
            if (folder == null) {
                titles.forgetOthers()
                notes.forgetOthers()
                steam.forget()
            } else {
                val there = folder.files()
                titles.exchange(folder, there)
                notes.exchange(folder, there)
                steam.read(folder, there)
            }
        } catch (e: IOException) {
            // Not there yet, or away: what is known stays, and is written next time.
            Timber.i(e, "The shared titles could not be used")
        } catch (e: SecurityException) {
            Timber.w(e, "The shared folder may not be used any more")
        }
        mutableState.value = current()
    }

    private fun current() = State(
        titles.winners().values.filter { !it.removed }
            .sortedWith(compareBy({ it.name.lowercase() }, { it.year }, { it.format })),
        steam.all.values.flatten().groupBy { it.appId }
            .map { (_, same) -> same[0].copy(minutes = same.maxOf { it.minutes }) }
            .sortedBy { it.name.lowercase() },
        notes.winners().values.toList()
    )

    @Synchronized
    @Throws(IOException::class)
    fun own(title: Title) = put(listOf(changed(titles.winners(), title.copy(removed = false))))

    @Synchronized
    @Throws(IOException::class)
    fun disown(title: Title) = put(listOf(changed(titles.winners(), title.copy(removed = true))))

    /** Adds what a backup held, from when it was added then; facts that are here stay. */
    @Synchronized
    @Throws(IOException::class)
    fun bring(added: List<Title>, facts: List<TitleNote>) {
        val before = titles.winners()
        titles.save(
            added.map { title ->
                val line = changed(before, title.copy(removed = false))
                line.copy(addedAt = title.addedAt.takeIf { it > 0 } ?: line.addedAt)
            }
        ) { title, line -> title.copy(line = line) }
        val said = notes.winners()
        put(facts.filter { said[it.key]?.removed != false }.map { changed(it, said[it.key]) })
    }

    @Synchronized
    @Throws(IOException::class)
    fun forget(fact: TitleNote) =
        put(listOf(changed(fact.copy(removed = true), notes.winners()[fact.key])))

    /** Puts [new] in the place of [old]: with another name, year or format it is another one. */
    @Synchronized
    @Throws(IOException::class)
    fun correct(old: Title, new: Title) {
        move(old, new)
        share()
    }

    /** Gives a collection another name, with all that is in it. */
    @Synchronized
    @Throws(IOException::class)
    fun rename(collection: String, name: String) {
        state.value.titles
            .filter { it.kind == TitleKind.ITEM && normed(it.format) == normed(collection) }
            .forEach { move(it, it.copy(format = name)) }
        share()
    }

    private fun move(old: Title, new: Title) {
        val before = titles.winners()
        val said = current().book.notesOf(old.named)
        val same = old.named == new.named
        val line = new.copy(
            addedAt = old.addedAt,
            changedAt = maxOf(now(), (before[new.key]?.changedAt ?: 0) + 1),
            removed = false,
            cover = new.cover?.takeIf { same || it != old.cover },
            line = if (same) old.line else old.line?.let(::renamed)
        )
        val gone = changed(before, old.copy(removed = true)).takeIf { old.key != new.key }
        titles.save(listOfNotNull(gone, line)) { title, text -> title.copy(line = text) }
        if (!same) save(moved(said, old.named, new.named))
    }

    /** What was looked up belongs to the name it was looked up for; the rest goes along. */
    private fun renamed(line: String) = parsed(line)?.apply { remove("wikidata") }?.toString()

    /** What was said about a title goes along to its right name, unless it had its own there. */
    private fun moved(said: List<TitleNote>, old: Named, new: Named): List<TitleNote> {
        val after = current()
        val there = after.book.lastOf(new).filterValues { !it.removed }
        val year = after.book.yearOf(new)
        val last = TitleBook(emptyList(), emptyList(), said).lastOf(old)
        val known = notes.winners()
        val taken = last.values.filter { !it.removed && it.fact !in there }
            .map { it.copy(about = new.copy(year = year)) }
            .map { changed(it, known[it.key]) }
        val left = said.filter { !it.removed && !after.book.uses(it) }
            .map { changed(it.copy(removed = true), it) }
        return left.filter { gone -> taken.none { it.key == gone.key } } + taken
    }

    fun say(fact: TitleNote, isSaid: Boolean) = say(listOf(fact to isSaid))

    /** Says these facts about their titles; those with false are taken away. */
    @Synchronized
    @Throws(IOException::class)
    fun say(facts: List<Pair<TitleNote, Boolean>>) {
        val book = current().book
        put(facts.flatMap { (fact, isSaid) -> said(book, fact, isSaid) })
    }

    /** Says how far a book is; one that wasn't begun is now. */
    @Synchronized
    @Throws(IOException::class)
    fun reach(place: TitleNote, today: LocalDate = LocalDate.now()) {
        val status = current().book.factsOf(place.about).status
        val isNew = status == null || status == TitleStatus.PLANNED.word
        val begun = TitleNote(
            place.about,
            TitleNote.What.STATUS,
            TitleStatus.STARTED.word,
            today.toString()
        )
        say(listOfNotNull(place to true, (begun to true).takeIf { isNew }))
    }

    private fun said(book: TitleBook, fact: TitleNote, isSaid: Boolean): List<TitleNote> {
        val before = book.notesOf(fact.about).filter { it.fact == fact.fact }
        if (!isSaid) {
            return before.filter { !it.removed }.map { changed(it.copy(removed = true), it) }
        }
        val right = fact.copy(about = fact.about.copy(year = book.yearOf(fact.about)))
        return listOf(changed(right, before.maxByOrNull { it.changedAt }))
    }

    private fun changed(note: TitleNote, last: TitleNote?) = note.copy(
        changedAt = maxOf(now(), (last?.changedAt ?: 0) + 1),
        line = last?.line ?: note.line
    )

    private fun changed(before: Map<String, Title>, title: Title): Title {
        val last = before[title.key]
        return title.copy(
            barcode = title.barcode ?: last?.barcode,
            by = title.by ?: last?.by,
            isComic = title.isComic || last?.isComic == true,
            pages = title.pages ?: last?.pages,
            cover = title.cover ?: last?.cover,
            count = if (title.count > 1) title.count else last?.count ?: 1,
            details = last?.details.orEmpty() + title.details,
            photo = title.photo ?: last?.photo,
            addedAt = last?.takeIf { !it.removed }?.addedAt ?: now(),
            changedAt = maxOf(now(), (last?.changedAt ?: 0) + 1),
            line = last?.line ?: title.line
        )
    }

    @JvmName("putTitles")
    private fun put(changed: List<Title>) {
        titles.save(changed) { title, line -> title.copy(line = line) }
        share()
    }

    private fun put(changed: List<TitleNote>) {
        save(changed)
        share()
    }

    private fun save(changed: List<TitleNote>) =
        notes.save(changed) { note, line -> note.copy(line = line) }

    /** It is seen at once; the shared folder can take seconds. */
    private fun share() {
        mutableState.value = current()
        refresh()
    }
}
