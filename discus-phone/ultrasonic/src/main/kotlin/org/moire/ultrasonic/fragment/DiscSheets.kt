/*
 * DiscSheets.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.animation.ObjectAnimator
import android.animation.ValueAnimator
import android.annotation.SuppressLint
import android.content.Intent
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.text.TextUtils
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.view.animation.DecelerateInterpolator
import android.view.animation.LinearInterpolator
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import androidx.core.view.isVisible
import androidx.navigation.fragment.findNavController
import coil3.load
import com.google.android.material.bottomsheet.BottomSheetDialog
import com.google.android.material.button.MaterialButton
import com.google.android.material.button.MaterialButtonToggleGroup
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import org.moire.ultrasonic.NavigationGraphDirections
import org.moire.ultrasonic.R
import org.moire.ultrasonic.activity.DiscActivity
import org.moire.ultrasonic.adapters.ActionSheet
import org.moire.ultrasonic.adapters.DiscItem
import org.moire.ultrasonic.adapters.SheetAction
import org.moire.ultrasonic.adapters.SheetContent
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscDetail
import org.moire.ultrasonic.discs.DiscForm
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.PreservationManifest
import org.moire.ultrasonic.discs.Thing
import org.moire.ultrasonic.discs.TitleDetail
import org.moire.ultrasonic.discs.TitleText
import org.moire.ultrasonic.discs.normed
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.model.DiscListModel
import org.moire.ultrasonic.service.QueueInsertionMode
import org.moire.ultrasonic.util.LayoutType
import org.moire.ultrasonic.util.ReleaseLabels
import org.moire.ultrasonic.util.Settings
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.view.CoverView
import org.moire.ultrasonic.view.ShelfCase
import org.moire.ultrasonic.view.ShelfPicture

/** What can be done with the discs of the Discs page. */
class DiscSheets(private val page: DiscsFragment, private val model: DiscListModel) {
    /** What a tap does: marks it, or opens its album. */
    fun tap(item: DiscItem) = when {
        !model.choice.isMarking -> item.album?.let(::open) ?: show(item)
        model.choice.format == null -> show(item)
        else -> toggle(item, item.disc.format)
    }

    private fun open(album: Album) = page.findNavController().navigate(
        NavigationGraphDirections.toTrackCollection(
            id = album.id,
            isAlbum = album.isDirectory,
            name = album.title,
            parentId = album.parent
        )
    )

    private fun toggle(item: DiscItem, format: DiscFormat) = model.change {
        val disc = known(item, format)
        if (format in item.owned) disown(disc) else own(disc)
    }

    /** The barcode and dates of what is there are of its own format. */
    private fun known(item: DiscItem, format: DiscFormat) = if (format == item.disc.format) {
        item.disc
    } else {
        Disc(format, item.disc.artist, item.disc.album, item.disc.year)
    }

    private val belongings
        get() = BelongingSheets(page.requireContext(), model::belongings, model::changeBelongings)

    fun show(item: DiscItem) {
        val disc = item.disc
        val thing = Thing.of(disc)
        ActionSheet.show(
            page.requireContext(),
            SheetContent(
                title = disc.album,
                subtitle = SongText.line(SongText.artists(disc.artist), disc.year?.toString()),
                loadCover = { cover ->
                    if (item.photo == null) {
                        page.imageLoaderProvider.getImageLoader()
                            .loadImage(cover, item.album, false, 0)
                    } else {
                        cover.load(item.photo)
                    }
                },
                primary = playing(item) + tracks(item) + owning(item, disc.format) + editing(item) +
                    if (item.isOwned) belongings.actions(thing) else emptyList(),
                more = (DiscFormat.entries - disc.format).flatMap { owning(item, it) },
                loadDetails = {
                    it.isSingleLine = false
                    val known = item.detail?.let { TitleText.lines(page.resources, it) }.orEmpty()
                    it.text = (
                        listOf(item.copy(lentTo = null).note(page.resources)) + known +
                            belongings.details(thing)
                        ).filter(String::isNotEmpty).joinToString("\n")
                    it.isVisible = it.text.isNotEmpty()
                },
                loadExtra = { host -> bindInspectCard(host, item, thing) },
                badges = listOfNotNull(
                    item.lentTo?.let { page.getString(R.string.loan_to, it) }
                ) + (
                    ReleaseLabels.release(disc.album).labels + ReleaseLabels.release(
                        item.detail?.details?.get(TitleDetail.EDITION)?.let { "($it)" }
                    ).labels
                    ).distinct()
            )
        )
    }

    private enum class InspectFace(val label: String) {
        FRONT("Front"),
        BACK("Back"),
        DISC("Disc"),
        LINER("Liner Notes")
    }

    private fun bindInspectCard(host: FrameLayout, item: DiscItem, thing: Thing) {
        val context = host.context
        val density = context.resources.displayMetrics.density
        val container = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
        }
        val tabs = MaterialButtonToggleGroup(context).apply {
            isSingleSelection = true
            isSelectionRequired = true
        }
        val card = FrameLayout(context).apply {
            val pad = (12 * density).toInt()
            setPadding(pad, pad, pad, pad)
            background = GradientDrawable().apply {
                cornerRadius = 12f * density
                setColor(0x14888888)
                setStroke((1 * density).toInt().coerceAtLeast(1), 0x33888888)
            }
        }
        val buttonIds = InspectFace.entries.map { face ->
            val btn = MaterialButton(
                context,
                null,
                com.google.android.material.R.attr.materialButtonOutlinedStyle
            ).apply {
                id = View.generateViewId()
                text = face.label
                textSize = 11f
                setPadding((6 * density).toInt(), 0, (6 * density).toInt(), 0)
                minWidth = 0
                minimumWidth = 0
                minHeight = (34 * density).toInt()
                minimumHeight = (34 * density).toInt()
            }
            tabs.addView(
                btn,
                LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
            )
            btn.id to face
        }.toMap()

        var currentFace = InspectFace.FRONT
        fun renderFace(face: InspectFace, animate: Boolean) {
            val forward = face.ordinal >= currentFace.ordinal
            currentFace = face
            val swap = {
                card.removeAllViews()
                card.addView(buildFaceView(context, item, thing, face, density))
            }
            card.animate().cancel()
            if (!animate || !ValueAnimator.areAnimatorsEnabled()) {
                card.rotationY = 0f
                card.scaleX = 1f
                card.scaleY = 1f
                card.alpha = 1f
                card.setLayerType(View.LAYER_TYPE_NONE, null)
                swap()
                return
            }
            val outAngle = if (forward) 90f else -90f
            val inStartAngle = -outAngle
            card.setLayerType(View.LAYER_TYPE_HARDWARE, null)
            card.cameraDistance = 8000f * density
            card.animate()
                .rotationY(outAngle)
                .scaleX(0.94f)
                .scaleY(0.94f)
                .alpha(0.35f)
                .setDuration(140L)
                .setInterpolator(DecelerateInterpolator())
                .withEndAction {
                    swap()
                    card.rotationY = inStartAngle
                    card.animate()
                        .rotationY(0f)
                        .scaleX(1f)
                        .scaleY(1f)
                        .alpha(1f)
                        .setDuration(190L)
                        .setInterpolator(DecelerateInterpolator())
                        .withEndAction { card.setLayerType(View.LAYER_TYPE_NONE, null) }
                        .start()
                }
                .start()
        }

        val firstId = buttonIds.entries.first { it.value == InspectFace.FRONT }.key
        tabs.check(firstId)
        renderFace(InspectFace.FRONT, animate = false)
        tabs.addOnButtonCheckedListener { _, checkedId, isChecked ->
            if (isChecked) buttonIds[checkedId]?.let { renderFace(it, animate = true) }
        }

        container.addView(
            tabs,
            LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            ).apply { bottomMargin = (8 * density).toInt() }
        )
        container.addView(
            card,
            LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            )
        )
        host.addView(container)
    }

    private fun buildFaceView(
        context: android.content.Context,
        item: DiscItem,
        thing: Thing,
        face: InspectFace,
        density: Float
    ): View {
        val disc = item.disc
        return when (face) {
            InspectFace.FRONT -> LinearLayout(context).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                val caseView = ShelfPicture(context, null).apply {
                    show(
                        item.case,
                        item.name,
                        context.getString(disc.format.title),
                        isOwned = item.isOwned,
                        isWanted = item.isWanted,
                        isBurnedCdr = item.isBurnedCdr
                    )
                    if (item.photo != null) {
                        load(item.photo)
                    } else if (item.album != null) {
                        page.imageLoaderProvider.getImageLoader()
                            .loadImage(this, item.album, false, 0)
                    }
                }
                val size = (86 * density).toInt()
                attachInteractiveTilt(caseView, density)
                addView(
                    caseView,
                    LinearLayout.LayoutParams(size, LinearLayout.LayoutParams.WRAP_CONTENT)
                )
                val info = TextView(context).apply {
                    setPadding((12 * density).toInt(), 0, 0, 0)
                    text = listOfNotNull(
                        disc.album,
                        SongText.artists(disc.artist).takeIf { it.isNotBlank() },
                        listOfNotNull(
                            context.getString(disc.format.title),
                            disc.year?.toString()
                        ).joinToString(" · ")
                    ).joinToString("\n")
                }
                addView(
                    info,
                    LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
                )
            }

            InspectFace.BACK -> LinearLayout(context).apply {
                orientation = LinearLayout.VERTICAL
                val tracks = item.detail?.tracks.orEmpty()
                val trackLines = if (tracks.isNotEmpty()) {
                    tracks.take(8).mapIndexed { i, t -> "${i + 1}. $t" } +
                        if (tracks.size > 8) listOf("… +${tracks.size - 8} more") else emptyList()
                } else {
                    listOf("No tracklist cached for this pressing.")
                }
                addView(
                    TextView(context).apply {
                        text = trackLines.joinToString("\n")
                        textSize = 12.5f
                    }
                )
                buildHumanCreditsView(context, item, density)?.let { credits ->
                    addView(
                        credits,
                        LinearLayout.LayoutParams(
                            LinearLayout.LayoutParams.MATCH_PARENT,
                            LinearLayout.LayoutParams.WRAP_CONTENT
                        ).apply { topMargin = (10 * density).toInt() }
                    )
                }
                val meta = listOfNotNull(
                    disc.barcode?.let { "Barcode: $it" }
                )
                if (meta.isNotEmpty()) {
                    addView(
                        TextView(context).apply {
                            text = meta.joinToString("\n")
                            textSize = 12f
                            alpha = 0.8f
                            setPadding(0, (6 * density).toInt(), 0, 0)
                        }
                    )
                }
            }

            InspectFace.DISC -> FrameLayout(context).apply {
                val size = (108 * density).toInt()
                val view: View = if (item.isBurnedCdr) {
                    ShelfPicture(context, null).apply {
                        show(
                            ShelfCase.CD,
                            item.name,
                            null,
                            isOwned = item.isOwned,
                            isWanted = item.isWanted,
                            isBurnedCdr = true
                        )
                    }
                } else {
                    CoverView(context, null).apply {
                        this.disc = when (disc.format) {
                            DiscFormat.RECORD -> LayoutType.RECORD
                            DiscFormat.CD -> LayoutType.CD
                            DiscFormat.TAPE -> LayoutType.TAPE
                        }
                        if (item.photo != null) {
                            load(item.photo)
                        } else if (item.album != null) {
                            page.imageLoaderProvider.getImageLoader()
                                .loadImage(this, item.album, false, 0)
                        } else {
                            setFallbackCover(disc.album, disc.artist)
                        }
                    }
                }
                attachInteractiveSpin(view)
                addView(
                    view,
                    FrameLayout.LayoutParams(size, size, Gravity.CENTER)
                )
            }

            InspectFace.LINER -> buildBookletView(context, item, thing, density)
        }
    }

    private data class CreditRow(val label: String, val value: String, val clickable: Boolean)

    private fun buildHumanCreditsView(
        context: android.content.Context,
        item: DiscItem,
        density: Float
    ): View? {
        val disc = item.disc
        val detail = item.detail
        val mastering = detail?.mastering
            ?: detail?.details?.get(TitleDetail.EDITION)
            ?: if (Settings.artistIntent) "Original Master" else null
        val artwork = detail?.artwork
            ?: if (item.photo != null) "Personal shelf photo" else "Original sleeve art"
        val catalog = listOfNotNull(detail?.label, detail?.catalog ?: disc.releaseId)
            .joinToString(" · ")
            .takeIf { it.isNotBlank() }

        val rows = listOfNotNull(
            detail?.producer?.takeIf { it.isNotBlank() }?.let {
                CreditRow(context.getString(R.string.disc_credit_producer), it, true)
            },
            mastering?.takeIf { it.isNotBlank() }?.let {
                CreditRow(context.getString(R.string.disc_credit_mastering), it, true)
            },
            detail?.mixing?.takeIf { it.isNotBlank() }?.let {
                CreditRow(context.getString(R.string.disc_credit_mixing), it, true)
            },
            artwork.takeIf { it.isNotBlank() }?.let {
                CreditRow(
                    context.getString(R.string.disc_credit_artwork),
                    it,
                    detail?.artwork != null
                )
            },
            detail?.photographer?.takeIf { it.isNotBlank() }?.let {
                CreditRow(context.getString(R.string.disc_credit_photographer), it, true)
            },
            detail?.studio?.takeIf { it.isNotBlank() }?.let {
                CreditRow(context.getString(R.string.disc_credit_studio), it, true)
            },
            detail?.pressingPlant?.takeIf { it.isNotBlank() }?.let {
                CreditRow(context.getString(R.string.disc_credit_pressing_plant), it, true)
            },
            detail?.matrixRunout?.takeIf { it.isNotBlank() }?.let {
                CreditRow(context.getString(R.string.disc_credit_matrix_runout), it, true)
            },
            catalog?.let {
                CreditRow(context.getString(R.string.disc_credit_catalog), it, false)
            }
        )
        if (rows.isEmpty()) return null

        return LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            val pad = (10 * density).toInt()
            setPadding(pad, pad, pad, pad)
            background = GradientDrawable().apply {
                cornerRadius = 8f * density
                setColor(0x18D98A3C)
                setStroke((1 * density).toInt().coerceAtLeast(1), 0x44D98A3C)
            }
            addView(
                TextView(context).apply {
                    text = context.getString(R.string.disc_credits_title)
                    textSize = 11.5f
                    setTypeface(typeface, Typeface.BOLD)
                    alpha = 0.85f
                    setPadding(0, 0, 0, (4 * density).toInt())
                }
            )
            rows.forEach { (label, value, clickable) ->
                val row = LinearLayout(context).apply {
                    orientation = LinearLayout.HORIZONTAL
                    gravity = Gravity.CENTER_VERTICAL
                    setPadding(0, (3 * density).toInt(), 0, (3 * density).toInt())
                }
                row.addView(
                    TextView(context).apply {
                        text = label
                        textSize = 12f
                        setTypeface(typeface, Typeface.BOLD)
                        alpha = 0.78f
                    },
                    LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 0.38f)
                )
                if (!clickable) {
                    row.addView(
                        TextView(context).apply {
                            text = value
                            textSize = 12f
                        },
                        LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 0.62f)
                    )
                } else {
                    val chipsBox = LinearLayout(context).apply {
                        orientation = LinearLayout.VERTICAL
                    }
                    val tokens = value.split(',').map(String::trim).filter(String::isNotEmpty)
                        .ifEmpty { listOf(value) }
                    tokens.forEachIndexed { idx, token ->
                        val chip = TextView(context).apply {
                            text = "$token  ›"
                            textSize = 11.5f
                            setPadding(
                                (8 * density).toInt(),
                                (3 * density).toInt(),
                                (8 * density).toInt(),
                                (3 * density).toInt()
                            )
                            background = GradientDrawable().apply {
                                cornerRadius = 999f * density
                                setColor(0x28D98A3C)
                                setStroke((1 * density).toInt().coerceAtLeast(1), 0x66D98A3C)
                            }
                            setOnClickListener { showCreditGraphSheet(context, label, token) }
                        }
                        chipsBox.addView(
                            chip,
                            LinearLayout.LayoutParams(
                                LinearLayout.LayoutParams.WRAP_CONTENT,
                                LinearLayout.LayoutParams.WRAP_CONTENT
                            ).apply { if (idx > 0) topMargin = (4 * density).toInt() }
                        )
                    }
                    row.addView(
                        chipsBox,
                        LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 0.62f)
                    )
                }
                addView(row)
            }
        }
    }

    private fun showCreditGraphSheet(
        context: android.content.Context,
        roleLabel: String,
        creditValue: String
    ) {
        val density = context.resources.displayMetrics.density
        val pad = (16 * density).toInt()
        val matches = model.discsSharingCredit(creditValue)
        val dialog = BottomSheetDialog(context)

        val root = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(pad, pad, pad, pad)
        }
        root.addView(
            TextView(context).apply {
                text = creditValue
                textSize = 18f
                setTypeface(typeface, Typeface.BOLD)
            }
        )
        root.addView(
            TextView(context).apply {
                text =
                    context.getString(R.string.disc_credit_graph_subtitle, roleLabel, matches.size)
                textSize = 12.5f
                alpha = 0.75f
                setPadding(0, (2 * density).toInt(), 0, (12 * density).toInt())
            }
        )

        if (matches.isEmpty()) {
            root.addView(
                TextView(context).apply {
                    text = context.getString(R.string.disc_credit_graph_empty, creditValue)
                    textSize = 13f
                    alpha = 0.8f
                    setPadding(0, (8 * density).toInt(), 0, (8 * density).toInt())
                }
            )
        } else {
            val list = LinearLayout(context).apply { orientation = LinearLayout.VERTICAL }
            matches.forEach { matched ->
                val roles = matchingRoles(context, matched.detail, creditValue)
                val row = LinearLayout(context).apply {
                    orientation = LinearLayout.VERTICAL
                    val rPad = (10 * density).toInt()
                    setPadding(rPad, rPad, rPad, rPad)
                    background = GradientDrawable().apply {
                        cornerRadius = 10f * density
                        setColor(0x12888888)
                        setStroke((1 * density).toInt().coerceAtLeast(1), 0x26888888)
                    }
                    setOnClickListener {
                        dialog.dismiss()
                        show(matched)
                    }
                }
                row.addView(
                    TextView(context).apply {
                        text = matched.disc.album
                        textSize = 14.5f
                        setTypeface(typeface, Typeface.BOLD)
                    }
                )
                row.addView(
                    TextView(context).apply {
                        text = SongText.line(
                            SongText.artists(matched.disc.artist),
                            context.getString(matched.disc.format.title),
                            matched.disc.year?.toString()
                        )
                        textSize = 12.5f
                        alpha = 0.8f
                    }
                )
                if (roles.isNotEmpty()) {
                    row.addView(
                        TextView(context).apply {
                            text = roles.joinToString(" · ")
                            textSize = 11.5f
                            setTextColor(0xFFD98A3C.toInt())
                            setPadding(0, (2 * density).toInt(), 0, 0)
                        }
                    )
                }
                list.addView(
                    row,
                    LinearLayout.LayoutParams(
                        LinearLayout.LayoutParams.MATCH_PARENT,
                        LinearLayout.LayoutParams.WRAP_CONTENT
                    ).apply { bottomMargin = (8 * density).toInt() }
                )
            }
            root.addView(ScrollView(context).apply { addView(list) })
        }

        dialog.setContentView(root)
        dialog.show()
    }

    private fun matchingRoles(
        context: android.content.Context,
        detail: DiscDetail?,
        creditValue: String
    ): List<String> {
        if (detail == null) return emptyList()
        val target = normed(creditValue)
        fun matches(raw: String?): Boolean = raw != null && (
            normed(raw) == target ||
                raw.split(',', '/', '&', ';').any { normed(it) == target }
            )
        return listOfNotNull(
            R.string.disc_credit_producer.takeIf { matches(detail.producer) },
            R.string.disc_credit_mastering.takeIf { matches(detail.mastering) },
            R.string.disc_credit_mixing.takeIf { matches(detail.mixing) },
            R.string.disc_credit_artwork.takeIf { matches(detail.artwork) },
            R.string.disc_credit_photographer.takeIf { matches(detail.photographer) },
            R.string.disc_credit_studio.takeIf { matches(detail.studio) },
            R.string.disc_credit_pressing_plant.takeIf { matches(detail.pressingPlant) },
            R.string.disc_credit_matrix_runout.takeIf { matches(detail.matrixRunout) }
        ).map(context::getString)
    }

    private fun buildBookletView(
        context: android.content.Context,
        item: DiscItem,
        thing: Thing,
        density: Float
    ): View {
        val known = item.detail?.let { TitleText.lines(page.resources, it) }.orEmpty()
        val noteLines = (
            listOf(item.copy(lentTo = null).note(page.resources)) +
                known +
                belongings.details(thing)
            ).filter { it.isNotBlank() }

        val creditsView = buildHumanCreditsView(context, item, density)
        val tracks = item.detail?.tracks.orEmpty()
        val pageLabel = when (item.disc.format) {
            DiscFormat.RECORD -> "Gatefold"
            DiscFormat.CD -> "Booklet"
            DiscFormat.TAPE -> "J-Card"
        }
        val pages = listOf<() -> View>(
            {
                LinearLayout(context).apply {
                    orientation = LinearLayout.VERTICAL
                    creditsView?.let { addView(it) }
                    val pressingSummary = listOfNotNull(
                        context.getString(item.disc.format.title),
                        item.disc.year?.toString(),
                        item.detail?.label,
                        item.detail?.catalog ?: item.disc.releaseId,
                        item.detail?.details?.get(TitleDetail.CONDITION)
                    ).joinToString(" · ")
                    if (pressingSummary.isNotBlank()) {
                        addView(
                            TextView(context).apply {
                                text = pressingSummary
                                textSize = 12f
                                alpha = 0.8f
                                setPadding(0, (8 * density).toInt(), 0, 0)
                            }
                        )
                    }
                }
            },
            {
                if (tracks.isEmpty()) {
                    TextView(context).apply {
                        text = "No tracklist cached for this pressing."
                        textSize = 12.5f
                        alpha = 0.8f
                    }
                } else {
                    ScrollView(context).apply {
                        isNestedScrollingEnabled = true
                        addView(
                            TextView(context).apply {
                                text = tracks.mapIndexed { i, t -> "${i + 1}. $t" }
                                    .joinToString("\n")
                                textSize = 12.5f
                            }
                        )
                    }
                }
            },
            {
                TextView(context).apply {
                    text = if (noteLines.isNotEmpty()) {
                        noteLines.joinToString("\n")
                    } else {
                        "No liner notes, condition, or loan details recorded yet."
                    }
                    textSize = 12.5f
                }
            }
        )

        var pageIndex = 0
        val wrapper = LinearLayout(context).apply { orientation = LinearLayout.VERTICAL }
        val pageHost = FrameLayout(context)
        val footer = LinearLayout(context).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(0, (8 * density).toInt(), 0, 0)
        }
        val prevBtn = MaterialButton(
            context,
            null,
            com.google.android.material.R.attr.materialButtonOutlinedStyle
        ).apply {
            text = "‹"
            textSize = 13f
            minWidth = (36 * density).toInt()
            minimumWidth = (36 * density).toInt()
            minHeight = (30 * density).toInt()
            minimumHeight = (30 * density).toInt()
            setPadding(0, 0, 0, 0)
        }
        val indicator = TextView(context).apply {
            gravity = Gravity.CENTER
            textSize = 11.5f
            alpha = 0.78f
        }
        val nextBtn = MaterialButton(
            context,
            null,
            com.google.android.material.R.attr.materialButtonOutlinedStyle
        ).apply {
            text = "›"
            textSize = 13f
            minWidth = (36 * density).toInt()
            minimumWidth = (36 * density).toInt()
            minHeight = (30 * density).toInt()
            minimumHeight = (30 * density).toInt()
            setPadding(0, 0, 0, 0)
        }

        fun showPage(target: Int, animate: Boolean) {
            val forward = target >= pageIndex
            pageIndex = target.coerceIn(0, pages.lastIndex)
            prevBtn.isEnabled = pageIndex > 0
            nextBtn.isEnabled = pageIndex < pages.lastIndex
            indicator.text = "$pageLabel ${pageIndex + 1} / ${pages.size}"

            val swap = {
                pageHost.removeAllViews()
                pageHost.addView(pages[pageIndex]())
            }
            pageHost.animate().cancel()
            if (!animate || !ValueAnimator.areAnimatorsEnabled()) {
                pageHost.rotationY = 0f
                pageHost.translationX = 0f
                pageHost.alpha = 1f
                swap()
                return
            }
            pageHost.setLayerType(View.LAYER_TYPE_HARDWARE, null)
            pageHost.cameraDistance = 9000f * density
            pageHost.pivotX = if (forward) 0f else pageHost.width.toFloat().coerceAtLeast(1f)
            pageHost.pivotY = pageHost.height * 0.5f
            pageHost.animate()
                .rotationY(if (forward) -38f else 38f)
                .translationX(if (forward) -14f * density else 14f * density)
                .alpha(0f)
                .setDuration(130L)
                .setInterpolator(DecelerateInterpolator())
                .withEndAction {
                    swap()
                    pageHost.pivotX =
                        if (forward) 0f else pageHost.width.toFloat().coerceAtLeast(1f)
                    pageHost.rotationY = if (forward) 32f else -32f
                    pageHost.translationX = if (forward) 14f * density else -14f * density
                    pageHost.animate()
                        .rotationY(0f)
                        .translationX(0f)
                        .alpha(1f)
                        .setDuration(220L)
                        .setInterpolator(DecelerateInterpolator())
                        .withEndAction { pageHost.setLayerType(View.LAYER_TYPE_NONE, null) }
                        .start()
                }
                .start()
        }

        prevBtn.setOnClickListener { if (pageIndex > 0) showPage(pageIndex - 1, animate = true) }
        nextBtn.setOnClickListener {
            if (pageIndex < pages.lastIndex) showPage(pageIndex + 1, animate = true)
        }
        footer.addView(prevBtn)
        footer.addView(
            indicator,
            LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
        )
        footer.addView(nextBtn)

        val shareBtn = MaterialButton(
            context,
            null,
            com.google.android.material.R.attr.materialButtonOutlinedStyle
        ).apply {
            text = context.getString(R.string.disc_share_manifest)
            textSize = 12f
            setOnClickListener { sharePreservationManifest(context, item) }
        }

        showPage(0, animate = false)
        wrapper.addView(pageHost)
        wrapper.addView(footer)
        wrapper.addView(
            shareBtn,
            LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            ).apply { topMargin = (6 * density).toInt() }
        )
        return wrapper
    }

    private fun sharePreservationManifest(context: android.content.Context, item: DiscItem) {
        val subject = context.getString(
            R.string.disc_share_manifest_subject,
            item.disc.artist.ifBlank { item.disc.album },
            item.disc.album
        )
        val send = Intent(Intent.ACTION_SEND).apply {
            type = "text/plain"
            putExtra(Intent.EXTRA_SUBJECT, subject)
            putExtra(Intent.EXTRA_TEXT, PreservationManifest.shareText(item.disc, item.detail))
        }
        context.startActivity(Intent.createChooser(send, subject))
    }

    /** Those that were typed or looked up for the disc itself. */
    private fun tracks(item: DiscItem): List<SheetAction> {
        val tracks = item.detail?.tracks.orEmpty()
        val list = SheetAction(page.getString(R.string.kind_tracks), R.drawable.ic_menu_playlists) {
            MaterialAlertDialogBuilder(page.requireContext())
                .setTitle(item.disc.album)
                .setItems(tracks.toTypedArray(), null)
                .setPositiveButton(android.R.string.ok, null)
                .show()
        }
        return listOfNotNull(list.takeIf { tracks.isNotEmpty() })
    }

    private fun playing(item: DiscItem): List<SheetAction> {
        val album = item.album ?: return emptyList()
        val own = SheetAction(page.getString(R.string.disc_play), R.drawable.logo_record) {
            page.flyToStage(item) {
                DiscActivity.open(page.requireContext(), item.disc, album)
            }
        }
        return listOfNotNull(
            SheetAction(page.getString(R.string.shelf_play), R.drawable.ic_sheet_play) {
                page.flyToStage(item)
                page.contextMenuUtil.playTracksAndToast(
                    page,
                    QueueInsertionMode.CLEAR,
                    id = album.id,
                    name = album.title
                )
            },
            SheetAction(page.getString(R.string.disc_open), R.drawable.ic_sheet_album) {
                open(album)
            },
            own.takeIf { item.isOwned }
        )
    }

    @SuppressLint("ClickableViewAccessibility")
    private fun attachInteractiveTilt(target: View, density: Float) {
        if (!ValueAnimator.areAnimatorsEnabled()) return
        target.cameraDistance = 8000f * density
        target.setOnTouchListener { v, event ->
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE -> {
                    v.parent?.requestDisallowInterceptTouchEvent(true)
                    v.setLayerType(View.LAYER_TYPE_HARDWARE, null)
                    val nx = ((event.x / v.width.coerceAtLeast(1)) - 0.5f) * 2f
                    val ny = ((event.y / v.height.coerceAtLeast(1)) - 0.5f) * 2f
                    v.rotationY = (nx * 16f).coerceIn(-18f, 18f)
                    v.rotationX = (-ny * 14f).coerceIn(-16f, 16f)
                    v.scaleX = 1.05f
                    v.scaleY = 1.05f
                    true
                }

                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    v.animate()
                        .rotationX(0f)
                        .rotationY(0f)
                        .scaleX(1f)
                        .scaleY(1f)
                        .setDuration(220L)
                        .setInterpolator(DecelerateInterpolator())
                        .withEndAction { v.setLayerType(View.LAYER_TYPE_NONE, null) }
                        .start()
                    true
                }

                else -> false
            }
        }
    }

    @SuppressLint("ClickableViewAccessibility")
    private fun attachInteractiveSpin(target: View) {
        if (!ValueAnimator.areAnimatorsEnabled()) return
        var idleSpin: ObjectAnimator? = null
        fun startIdleSpin() {
            idleSpin?.cancel()
            val startAngle = target.rotation % 360f
            idleSpin =
                ObjectAnimator.ofFloat(target, View.ROTATION, startAngle, startAngle + 360f).apply {
                    duration = 9000L
                    repeatCount = ValueAnimator.INFINITE
                    interpolator = LinearInterpolator()
                    start()
                }
        }
        target.addOnAttachStateChangeListener(object : View.OnAttachStateChangeListener {
            override fun onViewAttachedToWindow(v: View) {
                v.setLayerType(View.LAYER_TYPE_HARDWARE, null)
                startIdleSpin()
            }

            override fun onViewDetachedFromWindow(v: View) {
                idleSpin?.cancel()
                idleSpin = null
                v.setLayerType(View.LAYER_TYPE_NONE, null)
            }
        })
        var lastX = 0f
        var lastDelta = 0f
        target.setOnTouchListener { v, event ->
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    v.parent?.requestDisallowInterceptTouchEvent(true)
                    idleSpin?.cancel()
                    v.animate().cancel()
                    lastX = event.x
                    lastDelta = 0f
                    true
                }

                MotionEvent.ACTION_MOVE -> {
                    val dx = event.x - lastX
                    lastX = event.x
                    lastDelta = dx * 0.9f
                    v.rotation = (v.rotation + lastDelta) % 360f
                    true
                }

                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    val glide = (lastDelta * 4f).coerceIn(-90f, 90f)
                    if (kotlin.math.abs(glide) > 1f) {
                        v.animate()
                            .rotationBy(glide)
                            .setDuration(260L)
                            .setInterpolator(DecelerateInterpolator())
                            .withEndAction { startIdleSpin() }
                            .start()
                    } else {
                        startIdleSpin()
                    }
                    true
                }

                else -> false
            }
        }
    }

    private fun owning(item: DiscItem, format: DiscFormat): List<SheetAction> {
        val words = WORDS.getValue(format)
        val isOwned = format in item.owned
        val isWanted = format in item.wanted
        val own = SheetAction(page.getString(if (isOwned) words.disown else words.own)) {
            toggle(item, format)
        }
        val want = SheetAction(
            page.getString(if (isWanted) R.string.disc_remove_wanted else words.want)
        ) {
            model.change { wish(known(item, format), wanted = !isWanted) }
        }
        return listOfNotNull(own, want.takeIf { !isOwned })
    }

    private fun editing(item: DiscItem): List<SheetAction> {
        if (!item.isOwned && !item.isWanted) return emptyList()
        return listOf(
            SheetAction(page.getString(R.string.disc_edit)) {
                DiscForm.show(
                    page.requireContext(),
                    item.disc,
                    model.albums,
                    R.string.common_save
                ) { new -> model.correct(item.disc, new, isWish = !item.isOwned) }
            }
        )
    }

    private class Words(val own: Int, val disown: Int, val want: Int)

    private companion object {
        val WORDS = mapOf(
            DiscFormat.RECORD to Words(
                R.string.shelf_own_record,
                R.string.shelf_disown_record,
                R.string.shelf_want_record
            ),
            DiscFormat.CD to Words(
                R.string.shelf_own_cd,
                R.string.shelf_disown_cd,
                R.string.shelf_want_cd
            ),
            DiscFormat.TAPE to Words(
                R.string.shelf_own_tape,
                R.string.shelf_disown_tape,
                R.string.shelf_want_tape
            )
        )
    }
}
