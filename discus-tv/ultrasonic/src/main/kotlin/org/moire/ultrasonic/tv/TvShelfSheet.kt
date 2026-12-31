/*
 * TvShelfSheet.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.graphics.BitmapFactory
import android.view.View
import android.view.animation.AccelerateInterpolator
import android.view.animation.DecelerateInterpolator
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import androidx.core.view.isVisible
import java.io.File
import java.net.URL
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R

private const val SHEET_FLIP_HALF_MS = 160L

private enum class SheetFace {
    FRONT,
    BACK,
    INSIDE;

    fun next(): SheetFace = entries[(ordinal + 1) % entries.size]
}

/**
 * TV title sheet for a non-music shelf item: surfaces physical media / hardware case & photo
 * inspection (Front / Back / Inside or Photo / Specs), full shelf-specific details, lending
 * badge, and a 3-state D-pad quick-status selector.
 */
class TvShelfSheet(
    host: TvActivity,
    private val initialItem: TvShelfItem,
    private val store: TvShelfStore,
    private val onUpdated: () -> Unit
) : TvScreen(host) {
    override val view = inflate(R.layout.tv_shelf_sheet)

    private var item: TvShelfItem = initialItem
    private var face = SheetFace.FRONT
    private var flipping = false

    private val stage: View = view.findViewById(R.id.tv_sheet_stage)
    private val frontFace: View = view.findViewById(R.id.tv_sheet_face_front)
    private val frontBadge: TextView = view.findViewById(R.id.tv_sheet_face_front_badge)
    private val frontTitle: TextView = view.findViewById(R.id.tv_sheet_face_front_title)
    private val frontFormat: TextView = view.findViewById(R.id.tv_sheet_face_front_format)
    private val photoView: ImageView = view.findViewById(R.id.tv_sheet_photo)
    private val backFace: View = view.findViewById(R.id.tv_sheet_face_back)
    private val backHeading: TextView = view.findViewById(R.id.tv_sheet_face_back_heading)
    private val backBody: TextView = view.findViewById(R.id.tv_sheet_face_back_body)
    private val insideFace: View = view.findViewById(R.id.tv_sheet_face_inside)
    private val insideHeading: TextView = view.findViewById(R.id.tv_sheet_face_inside_heading)
    private val insideBody: TextView = view.findViewById(R.id.tv_sheet_face_inside_body)

    private val kindLabel: TextView = view.findViewById(R.id.tv_sheet_kind)
    private val titleView: TextView = view.findViewById(R.id.tv_sheet_title)
    private val subtitleView: TextView = view.findViewById(R.id.tv_sheet_subtitle)
    private val lendingBadge: TextView = view.findViewById(R.id.tv_sheet_lending)
    private val detailsContainer: LinearLayout = view.findViewById(R.id.tv_sheet_details)
    private val statusSection: View = view.findViewById(R.id.tv_sheet_status_section)
    private val notStartedBtn: TextView = view.findViewById(R.id.tv_status_not_started)
    private val inProgressBtn: TextView = view.findViewById(R.id.tv_status_in_progress)
    private val finishedBtn: TextView = view.findViewById(R.id.tv_status_finished)
    private val flipBtn: TextView = view.findViewById(R.id.tv_sheet_flip)
    private val closeBtn: TextView = view.findViewById(R.id.tv_sheet_close)

    override fun start() {
        stage.cameraDistance = 8000f * host.resources.displayMetrics.density
        stage.setOnClickListener { cycleFace() }
        flipBtn.setOnClickListener { cycleFace() }
        stage.setOnFocusChangeListener { v, hasFocus ->
            if (flipping) return@setOnFocusChangeListener
            v.animate().cancel()
            v.animate()
                .rotationY(if (hasFocus) -6f else 0f)
                .scaleX(if (hasFocus) 1.04f else 1f)
                .scaleY(if (hasFocus) 1.04f else 1f)
                .setDuration(200L)
                .setInterpolator(DecelerateInterpolator(2f))
                .start()
        }
        render()
        updateFaceUi(animate = false)
        if (item.kind.supportsProgress) {
            notStartedBtn.setOnClickListener { selectProgress(ShelfProgress.NOT_STARTED) }
            inProgressBtn.setOnClickListener { selectProgress(ShelfProgress.IN_PROGRESS) }
            finishedBtn.setOnClickListener { selectProgress(ShelfProgress.FINISHED) }
            val focused = when (item.progress) {
                ShelfProgress.NOT_STARTED -> notStartedBtn
                ShelfProgress.IN_PROGRESS -> inProgressBtn
                ShelfProgress.FINISHED -> finishedBtn
            }
            focusOn(focused)
        } else {
            focusOn(stage)
        }
        closeBtn.setOnClickListener { host.pop() }
    }

    private fun cycleFace() {
        face = face.next()
        updateFaceUi(animate = true)
    }

    private fun faceLabelRes(target: SheetFace): Int = when (item.kind) {
        TvShelfKind.DEVICES -> when (target) {
            SheetFace.FRONT -> R.string.tv_sheet_photo
            SheetFace.BACK -> R.string.tv_sheet_specs
            SheetFace.INSIDE -> R.string.tv_disc_inside
        }

        TvShelfKind.GAMES -> when (target) {
            SheetFace.FRONT -> R.string.tv_sheet_case_front
            SheetFace.BACK -> R.string.tv_sheet_case_back
            SheetFace.INSIDE -> R.string.tv_sheet_cartridge
        }

        else -> when (target) {
            SheetFace.FRONT -> R.string.tv_disc_front
            SheetFace.BACK -> R.string.tv_disc_back
            SheetFace.INSIDE -> R.string.tv_disc_inside
        }
    }

    private fun updateFaceUi(animate: Boolean) {
        flipBtn.text = host.getString(R.string.tv_disc_flip, text(faceLabelRes(face)))
        val hasPhoto = !item.photoUrl.isNullOrBlank()
        val applyFaces = {
            photoView.isVisible = face == SheetFace.FRONT && hasPhoto
            frontFace.isVisible = face == SheetFace.FRONT && !hasPhoto
            backFace.isVisible = face == SheetFace.BACK
            insideFace.isVisible = face == SheetFace.INSIDE
        }
        val restTilt = if (stage.isFocused) -6f else 0f
        val restScale = if (stage.isFocused) 1.04f else 1f
        if (!animate) {
            applyFaces()
            stage.rotationY = restTilt
            stage.scaleX = restScale
            stage.scaleY = restScale
            return
        }
        flipping = true
        stage.animate().cancel()
        stage.setLayerType(View.LAYER_TYPE_HARDWARE, null)
        stage.animate()
            .rotationY(90f)
            .scaleX(0.92f)
            .scaleY(0.92f)
            .setDuration(SHEET_FLIP_HALF_MS)
            .setInterpolator(AccelerateInterpolator(1.5f))
            .withEndAction {
                applyFaces()
                stage.rotationY = -90f
                stage.animate()
                    .rotationY(restTilt)
                    .scaleX(restScale)
                    .scaleY(restScale)
                    .setDuration(SHEET_FLIP_HALF_MS)
                    .setInterpolator(DecelerateInterpolator(1.5f))
                    .withEndAction {
                        flipping = false
                        stage.setLayerType(View.LAYER_TYPE_NONE, null)
                    }
                    .start()
            }
            .start()
    }

    private fun selectProgress(progress: ShelfProgress) {
        store.setProgress(item.id, progress)
        item = item.copy(progress = progress)
        render()
        onUpdated()
    }

    private fun render() {
        kindLabel.setText(item.kind.labelRes)
        titleView.text = item.title
        subtitleView.text = item.cardSubtitle()
        val lent = item.lendingBadge()
        lendingBadge.text = lent
        lendingBadge.isVisible = lent != null

        frontBadge.setText(item.kind.labelRes)
        frontTitle.text = item.title
        frontFormat.text = listOfNotNull(item.format, item.year?.toString()).joinToString(" · ")
        item.photoUrl?.takeIf { it.isNotBlank() }?.let { url ->
            if (url.startsWith(
                    "http://"
                ) || url.startsWith("https://") || url.startsWith("file://") ||
                url.startsWith("/")
            ) {
                scope.launch {
                    val bmp = withContext(Dispatchers.IO) {
                        runCatching {
                            if (url.startsWith("/")) {
                                BitmapFactory.decodeFile(File(url).absolutePath)
                            } else {
                                URL(url).openStream().use { BitmapFactory.decodeStream(it) }
                            }
                        }.getOrNull()
                    }
                    if (bmp != null) {
                        photoView.setImageBitmap(bmp)
                    } else {
                        photoView.isVisible = false
                        frontFace.isVisible = face == SheetFace.FRONT
                    }
                }
            } else {
                host.images.getImageLoader().loadImage(
                    photoView,
                    url,
                    item.id,
                    large = true,
                    size = 0
                )
            }
        }
        backHeading.setText(faceLabelRes(SheetFace.BACK))
        backBody.text = item.detailLines().joinToString("\n")
        insideHeading.setText(faceLabelRes(SheetFace.INSIDE))
        insideBody.text = listOfNotNull(
            "Format: ${item.format}",
            item.model?.let { "Model: $it" },
            item.notes?.takeIf { it.isNotBlank() },
            item.lendingBadge()
        ).joinToString("\n")

        detailsContainer.removeAllViews()
        item.detailLines().forEach { line ->
            val tv = TextView(host).apply {
                text = line
                setTextAppearance(R.style.Tv_Text)
                setPadding(0, 4, 0, 4)
            }
            detailsContainer.addView(tv)
        }

        statusSection.isVisible = item.kind.supportsProgress
        if (item.kind.supportsProgress) {
            notStartedBtn.isActivated = item.progress == ShelfProgress.NOT_STARTED
            inProgressBtn.isActivated = item.progress == ShelfProgress.IN_PROGRESS
            finishedBtn.isActivated = item.progress == ShelfProgress.FINISHED
        }
    }
}
