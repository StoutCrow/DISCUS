/*
 * TvAlbum.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup
import android.view.animation.AccelerateInterpolator
import android.view.animation.DecelerateInterpolator
import android.widget.ImageView
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.recyclerview.widget.ConcatAdapter
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import java.util.Locale
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.PageHeader
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.domain.MusicDirectory
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.view.analog.AnalogLook

private const val SECONDS = 60
private const val FLIP_HALF_MS = 180L

private enum class DiscFace(val label: Int) {
    FRONT(R.string.tv_disc_front),
    BACK(R.string.tv_disc_back),
    DISC(R.string.tv_disc_disc),
    INSIDE(R.string.tv_disc_inside);

    fun next(): DiscFace = entries[(ordinal + 1) % entries.size]
}

/** One album: its cover and facts, what to do with it, its songs, and more by the same artist. */
class TvAlbum(host: TvActivity, private val album: MusicDirectory.Child) : TvScreen(host) {
    override val view = inflate(R.layout.tv_album)
    private val items: RecyclerView = view.findViewById(R.id.tv_items)
    private val note: TextView = view.findViewById(R.id.tv_note)

    /** The big cover, which grows out of the one that was chosen. */
    val art: ImageView = view.findViewById(R.id.tv_cover)
    private val coverStage: View = view.findViewById(R.id.tv_cover_stage)
    private val backView: View = view.findViewById(R.id.tv_album_back)
    private val backTitle: TextView = view.findViewById(R.id.tv_album_back_title)
    private val backTracks: TextView = view.findViewById(R.id.tv_album_back_tracks)
    private val backCredits: TextView = view.findViewById(R.id.tv_album_back_credits)
    private val releaseBadge: TextView = view.findViewById(R.id.tv_release_badge)
    private val editionBadge: TextView = view.findViewById(R.id.tv_edition_badge)
    private val discView: TvDisc = view.findViewById(R.id.tv_album_disc)
    private val discCover: ImageView = view.findViewById(R.id.tv_album_disc_cover)
    private val linerView: View = view.findViewById(R.id.tv_album_liner)
    private val linerHeading: TextView = view.findViewById(R.id.tv_album_liner_heading)
    private val linerBody: TextView = view.findViewById(R.id.tv_album_liner_body)
    private val flipButton: TextView = view.findViewById(R.id.tv_flip)
    private val burnedButton: TextView = view.findViewById(R.id.tv_burned)
    private val bookletPrevButton: TextView = view.findViewById(R.id.tv_booklet_prev)
    private val bookletNextButton: TextView = view.findViewById(R.id.tv_booklet_next)
    private val creditsBar: View = view.findViewById(R.id.tv_credits_bar)
    private val creditChips: ViewGroup = view.findViewById(R.id.tv_credit_chips)

    private var face = DiscFace.FRONT
    private var flipping = false
    private var flying = false
    private var burnedCdr = (album as? Album)?.let(AlbumsView::isMixtape) == true
    private var songs: List<Track> = emptyList()
    private var discDetail: DiscDetail? = null
    private var bookletPageIndex = 0

    override fun start() {
        val name = album.title ?: album.album ?: album.name.orEmpty()
        view.findViewById<TextView>(R.id.tv_title).text = name
        if (AlbumsView.chosen == AlbumsView.DISCS) {
            view.setBackgroundColor(AlbumsView.mood.backdropColor)
        }
        coverStage.cameraDistance = 8000f * host.resources.displayMetrics.density
        discView.kind = if (TvStyleSettings.isComplex && TvStyleSettings.eraAnalog) {
            TvStyleSettings.eraLookForYear(album.year, AlbumsView.kind)
        } else {
            AlbumsView.kind
        }
        discView.burnedLabel = name
        discView.burned = burnedCdr && discView.kind == AnalogLook.CD
        showFacts()
        cover(album)(art)
        cover(album)(discCover)
        updateFaceUi(animate = false)
        coverStage.setOnClickListener { cycleFace() }
        coverStage.setOnFocusChangeListener { v, hasFocus ->
            if (flipping || flying) return@setOnFocusChangeListener
            val density = host.resources.displayMetrics.density
            v.animate().cancel()
            v.animate()
                .rotationY(if (hasFocus) -6f else 0f)
                .scaleX(if (hasFocus) 1.04f else 1f)
                .scaleY(if (hasFocus) 1.04f else 1f)
                .translationZ(if (hasFocus) 8f * density else 0f)
                .setDuration(220L)
                .setInterpolator(DecelerateInterpolator(2f))
                .start()
        }
        flipButton.setOnClickListener { cycleFace() }
        bookletPrevButton.setOnClickListener { turnBookletPage(-1) }
        bookletNextButton.setOnClickListener { turnBookletPage(1) }
        burnedButton.setOnClickListener {
            burnedCdr = !burnedCdr
            discView.kind = AnalogLook.CD
            discView.burned = burnedCdr
            burnedButton.isActivated = burnedCdr
            showFacts()
        }
        view.findViewById<View>(R.id.tv_play_all).setOnClickListener { flyAndPlay() }
        view.findViewById<View>(R.id.tv_shuffle).setOnClickListener { play(songs, shuffle = true) }
        view.findViewById<View>(R.id.tv_add).setOnClickListener {
            queueSongs(songs, QueueInsertionMode.APPEND)
        }
        view.findViewById<View>(R.id.tv_more).setOnClickListener { albumMenu(album, songs) }
        focusOn(view.findViewById(R.id.tv_play_all))
        load(note) {
            songs = host.library.contentsOf(album)
                .filterIsInstance<Track>()
                .filterNot { it.isDirectory }
            showFacts()
            showSongs()
            if (songs.isEmpty()) note.setText(R.string.tv_empty_list)
        }
    }

    /** "artist · year", then how many songs, how long, and in what quality. */
    private fun showFacts() {
        val year = album.year?.takeIf { it > 0 } ?: songs.firstNotNullOfOrNull { it.year }
        view.findViewById<TextView>(R.id.tv_artist).text =
            listOfNotNull(SongText.artists(album.artist), SongText.year(year)?.toString())
                .filter { it.isNotBlank() }
                .joinToString(PageHeader.SEPARATOR)
        val release = ReleaseKind.of(album, songs).badgeLabel
        releaseBadge.text = release
        releaseBadge.isVisible = release != null
        val badge = TvEditionTags.badgeText(
            TvStyleSettings.isComplex,
            TvStyleSettings.artistIntent,
            album.title,
            album.album,
            album.name,
            songs.firstOrNull()?.album
        )
        editionBadge.text = badge
        editionBadge.isVisible = badge != null
        val quality = view.findViewById<TextView>(R.id.tv_album)
        if (songs.isEmpty()) {
            quality.text = ""
            return
        }
        val minutes = songs.sumOf { it.duration ?: 0 } / SECONDS
        val formats = songs.mapNotNull { it.suffix?.uppercase(Locale.ROOT) }.distinct()
        val rates = songs.mapNotNull { it.bitRate?.takeIf { rate -> rate > 0 } }
        quality.text = listOfNotNull(
            host.resources.getQuantityString(R.plurals.n_songs, songs.size, songs.size),
            host.getString(R.string.tv_minutes, minutes),
            formats.joinToString(" ").ifBlank { null },
            rates.takeIf { it.isNotEmpty() }
                ?.let { host.getString(R.string.song_details_kbps, it.average().toInt()) }
        ).joinToString(PageHeader.SEPARATOR)
        populateCardFaces(year, minutes, formats, rates)
    }

    private fun populateCardFaces(
        year: Int?,
        minutes: Int,
        formats: List<String>,
        rates: List<Int>
    ) {
        val name = album.title ?: album.album ?: album.name.orEmpty()
        backTitle.text = listOfNotNull(name, SongText.year(year)?.toString())
            .filter { it.isNotBlank() }
            .joinToString(PageHeader.SEPARATOR)
        backTracks.text = if (songs.isEmpty()) {
            text(R.string.tv_loading)
        } else {
            songs.take(8).mapIndexed { i, track ->
                val dur = track.duration?.let { clock(it * 1000L) }.orEmpty()
                "${i + 1}. ${track.title.orEmpty()} $dur".trim()
            }.joinToString("\n")
        }
        val detail = DiscDetails.build(
            album = album,
            songs = songs,
            artistIntent = TvStyleSettings.artistIntent,
            analogLook = discView.kind,
            burnedCdr = burnedCdr
        )
        discDetail = detail
        backCredits.text = detail.backCreditsSummary
        backCredits.isVisible = detail.backCreditsSummary.isNotBlank()
        populateCreditChips(detail.credits)
        if (bookletPageIndex >= detail.bookletPages.size) {
            bookletPageIndex = 0
        }
        showBookletPage()
    }

    private fun populateCreditChips(credits: List<CreditEntry>) {
        creditChips.removeAllViews()
        creditsBar.isVisible = credits.isNotEmpty()
        credits.forEach { entry ->
            val chip = host.layoutInflater.inflate(R.layout.tv_tab, creditChips, false) as TextView
            chip.text = entry.chipText
            chip.setOnClickListener { openCredit(entry) }
            creditChips.addView(chip)
        }
    }

    private fun turnBookletPage(delta: Int) {
        val pages = discDetail?.bookletPages.orEmpty()
        if (pages.size <= 1) return
        bookletPageIndex = (bookletPageIndex + delta + pages.size) % pages.size
        showBookletPage()
    }

    private fun showBookletPage() {
        val pages = discDetail?.bookletPages.orEmpty()
        if (pages.isEmpty()) {
            linerHeading.text = text(R.string.tv_disc_inside)
            linerBody.text = ""
            updateBookletButtons(0)
            return
        }
        val page = pages[bookletPageIndex.coerceIn(0, pages.lastIndex)]
        linerHeading.text = host.getString(
            R.string.tv_booklet_page,
            page.title,
            page.pageNumber,
            page.totalPages
        )
        linerBody.text = page.body
        updateBookletButtons(pages.size)
    }

    private fun updateBookletButtons(totalPages: Int) {
        val showPaging = face == DiscFace.INSIDE && totalPages > 1
        bookletPrevButton.isVisible = showPaging
        bookletNextButton.isVisible = showPaging
    }

    override fun onKey(keyCode: Int): Boolean {
        if (keyCode == KeyEvent.KEYCODE_MEDIA_PLAY || keyCode == KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE) {
            flyAndPlay()
            return true
        }
        if (face == DiscFace.INSIDE && coverStage.isFocused) {
            when (keyCode) {
                KeyEvent.KEYCODE_DPAD_LEFT, KeyEvent.KEYCODE_PAGE_UP -> {
                    turnBookletPage(-1)
                    return true
                }
                KeyEvent.KEYCODE_DPAD_RIGHT, KeyEvent.KEYCODE_PAGE_DOWN -> {
                    turnBookletPage(1)
                    return true
                }
            }
        }
        return super.onKey(keyCode)
    }

    private fun flyAndPlay() {
        if (songs.isEmpty()) return play(songs, at = 0)
        if (flying) return
        flying = true
        if (face == DiscFace.DISC) discView.peek = true
        TvMotion.flyOff(coverStage) {
            flying = false
            play(songs, at = 0)
        }
    }

    private fun cycleFace() {
        face = face.next()
        updateFaceUi(animate = true)
    }

    private fun updateFaceUi(animate: Boolean) {
        flipButton.text = host.getString(R.string.tv_disc_flip, text(face.label))
        burnedButton.isVisible = face == DiscFace.DISC
        burnedButton.isActivated = burnedCdr
        updateBookletButtons(discDetail?.bookletPages?.size ?: 0)
        val showDisc = face == DiscFace.DISC
        discView.peek = showDisc
        discView.setSheenActive(
            showDisc && discView.kind == AnalogLook.CD,
            TvStyleSettings.isComplex
        )
        val applyFaces = {
            art.isVisible = face == DiscFace.FRONT
            backView.isVisible = face == DiscFace.BACK
            discView.isVisible = showDisc
            linerView.isVisible = face == DiscFace.INSIDE
        }
        val restTilt = if (coverStage.isFocused) -6f else 0f
        val restScale = if (coverStage.isFocused) 1.04f else 1f
        if (!animate) {
            applyFaces()
            linerView.translationX = 0f
            linerView.alpha = 1f
            coverStage.rotationY = restTilt
            coverStage.scaleX = restScale
            coverStage.scaleY = restScale
            return
        }
        flipping = true
        coverStage.animate().cancel()
        linerView.animate().cancel()
        if (face == DiscFace.INSIDE) {
            val slideDist = (coverStage.width.takeIf { it > 0 } ?: 180) * 0.28f
            applyFaces()
            coverStage.rotationY = restTilt
            coverStage.scaleX = restScale
            coverStage.scaleY = restScale
            linerView.translationX = -slideDist
            linerView.alpha = 0f
            linerView.animate()
                .translationX(0f)
                .alpha(1f)
                .setDuration(260L)
                .setInterpolator(DecelerateInterpolator(2f))
                .withEndAction { flipping = false }
                .start()
            return
        }
        if (linerView.isVisible) {
            val slideDist = (coverStage.width.takeIf { it > 0 } ?: 180) * 0.28f
            linerView.animate()
                .translationX(-slideDist)
                .alpha(0f)
                .setDuration(200L)
                .setInterpolator(AccelerateInterpolator(1.5f))
                .withEndAction {
                    applyFaces()
                    linerView.translationX = 0f
                    linerView.alpha = 1f
                    flipping = false
                }
                .start()
            return
        }
        coverStage.setLayerType(View.LAYER_TYPE_HARDWARE, null)
        coverStage.animate()
            .rotationY(90f)
            .scaleX(0.92f)
            .scaleY(0.92f)
            .setDuration(FLIP_HALF_MS)
            .setInterpolator(AccelerateInterpolator(1.5f))
            .withEndAction {
                applyFaces()
                coverStage.rotationY = -90f
                coverStage.animate()
                    .rotationY(restTilt)
                    .scaleX(restScale)
                    .scaleY(restScale)
                    .setDuration(FLIP_HALF_MS)
                    .setInterpolator(DecelerateInterpolator(1.5f))
                    .withEndAction {
                        flipping = false
                        coverStage.setLayerType(View.LAYER_TYPE_NONE, null)
                    }
                    .start()
            }
            .start()
    }

    private fun showSongs() {
        val list = songList(art = false) { songs }
        val more = ArrayList<Album>()
        val shelf = TvList<Unit>(R.layout.tv_shelf) { row, _, _ ->
            row.findViewById<TextView>(R.id.tv_shelf_title).text =
                host.getString(R.string.tv_more_by, SongText.artists(album.artist))
            row.findViewById<RecyclerView>(R.id.tv_shelf_list).apply {
                layoutManager = LinearLayoutManager(context, LinearLayoutManager.HORIZONTAL, false)
                adapter = TvList<Album>(R.layout.tv_card) { card, other, _ ->
                    albumCard(card, other)
                }.also { it.show(more) }
            }
        }
        items.layoutManager = LinearLayoutManager(host)
        items.adapter = ConcatAdapter(list, shelf)
        list.show(songs)
        val artist = album.artistId ?: songs.firstNotNullOfOrNull { it.artistId } ?: return
        scope.launch {
            val found = runCatching { host.library.moreBy(artist, album.artist) }.getOrNull()
            more += found.orEmpty().filter { it.id != album.id }
            if (more.isNotEmpty()) shelf.show(listOf(Unit))
        }
    }
}

/** What can be done with a whole album: held OK, the Menu key, or "More" on its page. */
fun TvScreen.albumMenu(album: MusicDirectory.Child, known: List<Track> = emptyList()) {
    fun with(act: (List<Track>) -> Unit) {
        if (known.isNotEmpty()) return act(known)
        host.fetch({ host.library.contentsOf(album) }) { found ->
            act(found.filterIsInstance<Track>().filterNot { it.isDirectory })
        }
    }
    val actions = listOf<Pair<Int, () -> Unit>>(
        R.string.tv_play to { with { play(it, at = 0) } },
        R.string.tv_shuffle to { with { play(it, shuffle = true) } },
        R.string.tv_play_next to { with { queueSongs(it, QueueInsertionMode.AFTER_CURRENT) } },
        R.string.tv_add_to_queue to { with { queueSongs(it, QueueInsertionMode.APPEND) } },
        R.string.tv_download to { with { download(it) } }
    )
    menu(album.title ?: album.album ?: album.name, actions.map { text(it.first) to it.second })
}
