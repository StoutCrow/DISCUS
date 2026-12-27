/*
 * AirStore.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.air

import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.time.LocalDate
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.metadata.items
import org.moire.ultrasonic.metadata.text
import timber.log.Timber

/** How far an episode is heard; [seconds] is 0 when it starts at the beginning. */
data class EpisodePlace(val seconds: Int, val isPlayed: Boolean)

/** The saved stations, the podcasts and how far each episode is heard, on this phone alone. */
class AirStore(private val folder: File) {
    data class State(
        val stations: List<Station> = emptyList(),
        val shows: List<Show> = emptyList(),
        val places: Map<String, EpisodePlace> = emptyMap()
    ) {
        fun isSaved(station: Station) = stations.any { it.url == station.url }
        fun show(feed: String) = shows.find { it.feed == feed }
        fun place(feed: String, episode: Episode) = places[key(feed, episode)]
    }

    private val mutableState by lazy { MutableStateFlow(read()) }

    /** Reads the files the first time it is asked. */
    val state: StateFlow<State> get() = mutableState

    @Synchronized
    fun keep(station: Station, isKept: Boolean) {
        val others = state.value.stations.filter { it.url != station.url }
        val all = (if (isKept) others + station else others).sortedBy { it.name.lowercase() }
        save(STATIONS, JSONArray(all.map(::written)))
        mutableState.value = state.value.copy(stations = all)
    }

    /** Adds [show], or brings it up to date; the speed that was chosen stays. */
    @Synchronized
    fun subscribe(show: Show): Show {
        val old = state.value.show(show.feed)
        val new = show.copy(speed = old?.speed ?: show.speed)
        saveShows(state.value.shows.filter { it.feed != show.feed } + new)
        return new
    }

    @Synchronized
    fun unsubscribe(feed: String) = saveShows(state.value.shows.filter { it.feed != feed })

    @Synchronized
    fun setSpeed(feed: String, speed: Float) =
        saveShows(state.value.shows.map { if (it.feed == feed) it.copy(speed = speed) else it })

    private fun saveShows(shows: List<Show>) {
        val all = shows.sortedBy { it.title.lowercase() }
        save(SHOWS, JSONArray(all.map(::written)))
        mutableState.value = state.value.copy(shows = all)
    }

    /** The last half minute, less of a short one, counts as heard: next time it starts over. */
    fun remember(feed: String, episode: Episode, seconds: Int, length: Int) {
        val isDone = length > 0 && length - seconds < minOf(END_S, length / END_PART)
        if (seconds < START_S && !isDone) return
        val wasPlayed = state.value.place(feed, episode)?.isPlayed == true
        setPlace(feed, episode, EpisodePlace(if (isDone) 0 else seconds, isDone || wasPlayed))
    }

    fun setPlayed(feed: String, episode: Episode, isPlayed: Boolean) =
        setPlace(feed, episode, EpisodePlace(0, isPlayed))

    @Synchronized
    private fun setPlace(feed: String, episode: Episode, place: EpisodePlace) {
        if (state.value.place(feed, episode) == place) return
        val all = state.value.places + (key(feed, episode) to place)
        val json = JSONObject()
        all.forEach { (key, it) ->
            json.put(key, JSONObject().put("seconds", it.seconds).put("played", it.isPlayed))
        }
        save(PLACES, json)
        mutableState.value = state.value.copy(places = all)
    }

    private fun read(): State {
        val places = load(PLACES) { text ->
            val json = JSONObject(text)
            json.keys().asSequence().associateWith {
                val place = json.getJSONObject(it)
                EpisodePlace(place.optInt("seconds"), place.optBoolean("played"))
            }
        }
        return State(
            load(STATIONS) { JSONArray(it).items().mapNotNull(::station) }.orEmpty(),
            load(SHOWS) { JSONArray(it).items().mapNotNull(::show) }.orEmpty(),
            places.orEmpty()
        )
    }

    private fun <A> load(name: String, make: (String) -> A): A? = try {
        File(folder, name).takeIf { it.isFile }?.readText()?.let(make)
    } catch (e: JSONException) {
        Timber.w(e, "%s makes no sense", name)
        null
    } catch (e: IOException) {
        Timber.w(e, "%s could not be read", name)
        null
    }

    private fun save(name: String, json: Any) {
        try {
            folder.mkdirs()
            val part = File(folder, "$name.part")
            part.writeText(json.toString())
            val target = File(folder, name).toPath()
            Files.move(part.toPath(), target, StandardCopyOption.REPLACE_EXISTING)
        } catch (e: IOException) {
            Timber.w(e, "%s could not be saved", name)
        }
    }

    private fun written(station: Station) = JSONObject().put("name", station.name)
        .put("url", station.url).putOpt("art", station.art).put("about", station.about)

    private fun station(json: JSONObject): Station? {
        val url = json.text("url") ?: return null
        return Station(json.text("name") ?: url, url, json.text("art"), json.optString("about"))
    }

    private fun written(show: Show) = JSONObject().put("feed", show.feed).put("title", show.title)
        .put("author", show.author).putOpt("art", show.art).put("speed", show.speed.toDouble())
        .put(
            "episodes",
            JSONArray(
                show.episodes.map {
                    JSONObject().put("id", it.id).put("title", it.title).put("url", it.url)
                        .putOpt("published", it.published?.toString()).put("seconds", it.seconds)
                        .putOpt("art", it.art)
                }
            )
        )

    private fun show(json: JSONObject): Show? {
        val feed = json.text("feed") ?: return null
        val episodes = json.optJSONArray("episodes").items().mapNotNull {
            val url = it.text("url") ?: return@mapNotNull null
            val day = it.text("published")?.let(LocalDate::parse)
            val title = it.text("title") ?: url
            Episode(it.text("id") ?: url, title, url, day, it.optInt("seconds"), it.text("art"))
        }
        val speed = json.optDouble("speed", 1.0).toFloat()
        val author = json.optString("author")
        return Show(feed, json.text("title") ?: feed, author, json.text("art"), episodes, speed)
    }

    private companion object {
        const val STATIONS = "radio.json"
        const val SHOWS = "podcasts.json"
        const val PLACES = "podcast-places.json"
        const val START_S = 5
        const val END_S = 30
        const val END_PART = 20

        fun key(feed: String, episode: Episode) = feed + "\n" + episode.id
    }
}
