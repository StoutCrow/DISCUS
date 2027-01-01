/*
 * DownloadListModel.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.model

import android.content.Context
import androidx.lifecycle.LiveData
import androidx.lifecycle.asFlow
import androidx.lifecycle.asLiveData
import java.io.File
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.conflate
import kotlinx.coroutines.flow.flowOn
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.onEach
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.PageHeader
import org.moire.ultrasonic.adapters.SectionBinder.Section
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.LocalMediaCatalogEntry
import org.moire.ultrasonic.data.toTrack
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.DownloadLists
import org.moire.ultrasonic.service.DownloadManager
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.util.CommunicationError
import org.moire.ultrasonic.util.FormatUtil
import org.moire.ultrasonic.util.Util

/** The Downloads page: what is on its way, what failed, and what is saved on this phone. */
class DownloadListModel(
    private val applicationContext: Context,
    activeServerProvider: ActiveServerProvider,
    musicServiceFactory: MusicServiceFactory,
    communicationError: CommunicationError,
    private val downloadManager: DownloadManager
) : GenericListModel(
    applicationContext,
    activeServerProvider,
    musicServiceFactory,
    communicationError
) {
    /** The songs saved on this phone, the newest first, and how much room they take. */
    class Saved(val tracks: List<Track>, val bytes: Long)

    var saved = Saved(emptyList(), 0)
        private set

    val page: LiveData<List<Identifiable>> by lazy {
        combine(downloadManager.observableDownloads.asFlow(), savedSongs()) { lists, songs ->
            saved = songs
            rows(lists, songs)
        }.flowOn(Dispatchers.Default).asLiveData()
    }

    private fun savedSongs(): Flow<Saved> {
        val database = activeServerProvider.offlineMetaDatabase
        return database.localMediaCatalogDao().newestFirst()
            .conflate()
            .map { entries -> read(entries, database.trackDao().get()) }
            // While an album downloads its songs come in one by one: not a new list for each.
            .onEach { delay(PAUSE_MS) }
            .flowOn(Dispatchers.IO)
    }

    private fun read(entries: List<LocalMediaCatalogEntry>, known: List<Track>): Saved {
        val details = known.associateBy { it.serverId to it.id }
        var bytes = 0L
        val tracks = entries.mapNotNull { entry ->
            val size = File(entry.localPath).length()
            bytes += size
            // A file removed outside the app is not on this phone any more.
            if (size == 0L) return@mapNotNull null
            details[entry.sourceServerId to entry.remoteTrackId] ?: entry.toTrack(path = null)
        }
        return Saved(tracks, bytes)
    }

    private fun rows(lists: DownloadLists, saved: Saved): List<Identifiable> = buildList {
        val pending = lists.active + lists.waiting
        section(
            R.string.downloads_pending,
            pending,
            R.string.downloads_stop_all,
            R.string.downloads_no_network
                .takeIf { pending.isNotEmpty() && !Util.hasUsableNetwork() }
        )
        section(R.string.downloads_failed, lists.failed, R.string.downloads_retry)
        val shown = (pending + lists.failed).mapTo(HashSet()) { it.id }
        val rest = saved.tracks.filter { it.id !in shown }
        if (rest.isNotEmpty()) {
            val room = FormatUtil.formatBytes(saved.bytes)
            val details = songs(rest.size) + PageHeader.SEPARATOR + room
            add(Section(R.string.downloads_saved, details, R.string.downloads_shuffle))
            addAll(rest)
        }
    }

    private fun MutableList<Identifiable>.section(
        title: Int,
        tracks: List<Track>,
        action: Int,
        note: Int? = null
    ) {
        if (tracks.isEmpty()) return
        val details = listOfNotNull(songs(tracks.size), note?.let(applicationContext::getString))
        add(Section(title, details.joinToString(PageHeader.SEPARATOR), action))
        addAll(tracks)
    }

    private fun songs(count: Int) =
        applicationContext.resources.getQuantityString(R.plurals.n_songs, count, count)

    private companion object {
        const val PAUSE_MS = 500L
    }
}
