/*
 * ArtistAboutModel.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.model

import androidx.annotation.StringRes
import androidx.lifecycle.LiveData
import androidx.lifecycle.MutableLiveData
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import java.io.IOException
import java.time.LocalDate
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.runInterruptible
import org.json.JSONException
import org.moire.ultrasonic.R
import org.moire.ultrasonic.domain.ArtistOrIndex
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.metadata.ArtistAlbum
import org.moire.ultrasonic.metadata.ArtistAlbums
import org.moire.ultrasonic.metadata.ArtistBio
import org.moire.ultrasonic.metadata.ArtistDetails
import org.moire.ultrasonic.metadata.ArtistLookup
import org.moire.ultrasonic.metadata.LookupContact
import org.moire.ultrasonic.util.BooleanSetting
import timber.log.Timber

/** Settings > Library: whether artists are looked up online. Off until the listener wants it. */
object ArtistLookupSettings {
    const val KEY = "artist_lookup"
    private var wanted by BooleanSetting(KEY, false)

    /** Also needs an address to look things up with. */
    var isOn: Boolean
        get() = wanted && LookupContact.isSet
        set(value) {
            wanted = value
        }
}

/** What an artist's page says about them, as a part of its list. */
data class ArtistAbout(
    /** False: it only offers to look them up. */
    val isOn: Boolean = false,
    val who: String = "",
    val bio: ArtistBio? = null,
    /** Similar artists in the library, then the others by name. */
    val mine: List<ArtistOrIndex> = emptyList(),
    val others: List<String> = emptyList(),
    val missing: List<ArtistAlbum> = emptyList(),
    @StringRes val note: Int? = null,
    val failed: Boolean = false
) : Identifiable {
    override val id: String get() = "ABOUT"
    override val longId: Long get() = -2L
}

/** Looks the artist of the page up, but only when that is turned on. */
class ArtistAboutModel(
    private val lookup: ArtistLookup,
    private val library: () -> List<ArtistOrIndex>
) : ViewModel() {
    private val _about = MutableLiveData<ArtistAbout?>()

    /** Null for a page without an artist, such as "Various Artists". */
    val about: LiveData<ArtistAbout?> = _about

    private var name = ""
    private var owned = emptyList<String>()
    private var details: ArtistDetails? = null
    private var job: Job? = null

    /** The page shows [artist], who has the albums [titles] here. Asks once for each artist. */
    fun show(artist: String?, titles: List<String>) {
        if (artist == name && titles == owned) return
        val isNew = artist != name
        name = artist.orEmpty()
        owned = titles
        if (isNew) load() else withMissing()
    }

    fun turnOn() {
        ArtistLookupSettings.isOn = true
        load()
    }

    /** Looks again, for instance after a failure. */
    fun load() {
        job?.cancel()
        details = null
        if (ArtistAlbums.key(name) in NOBODY) {
            _about.value = null
            return
        }
        _about.value = ArtistAbout(
            isOn = ArtistLookupSettings.isOn,
            note = R.string.artist_looking.takeIf { ArtistLookupSettings.isOn }
        )
        if (ArtistLookupSettings.isOn) job = viewModelScope.launch { find() }
    }

    private suspend fun find() {
        val answer = part { lookup.artist(name, owned) }
        val found = answer.getOrNull()
        if (found == null) {
            val note = if (answer.isFailure) R.string.artist_failed else R.string.artist_unknown
            _about.value = ArtistAbout(isOn = true, note = note, failed = answer.isFailure)
            return
        }
        details = found
        // One site that is away leaves the rest standing.
        val bio = part { lookup.bio(found.artist.id) }
        val similar = part { lookup.similar(found.artist.id) }
        val here = part { library().associateBy { ArtistAlbums.key(it.name.orEmpty()) } }
            .getOrNull().orEmpty()
        val (mine, others) = similar.getOrNull().orEmpty()
            .partition { ArtistAlbums.key(it) in here }
        val refused = bio.exceptionOrNull() is ArtistLookup.RefusedException
        val failed = (bio.isFailure && !refused) || similar.isFailure
        _about.value = ArtistAbout(
            isOn = true,
            who = found.artist.about,
            bio = bio.getOrNull(),
            mine = mine.mapNotNull { here[ArtistAlbums.key(it)] },
            others = others,
            note = when {
                failed -> R.string.artist_part_failed
                refused -> R.string.artist_bio_refused
                else -> null
            },
            failed = failed
        )
        withMissing()
    }

    private fun withMissing() {
        val all = details?.albums ?: return
        val missing = ArtistAlbums.missing(all, owned, LocalDate.now().toString())
        _about.value = _about.value?.copy(missing = missing)
    }

    private suspend fun <T> part(ask: () -> T): Result<T> = try {
        Result.success(runInterruptible(Dispatchers.IO) { ask() })
    } catch (e: IOException) {
        Timber.i(e, "Artist lookup")
        Result.failure(e)
    } catch (e: JSONException) {
        Timber.i(e, "Artist lookup")
        Result.failure(e)
    }

    private companion object {
        val NOBODY = setOf("", "variousartists", "various", "unknownartist", "unknown")
    }
}
