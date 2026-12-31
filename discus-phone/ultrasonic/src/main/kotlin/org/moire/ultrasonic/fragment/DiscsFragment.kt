/*
 * DiscsFragment.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.animation.ValueAnimator
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.Bundle
import android.view.Menu
import android.view.MenuInflater
import android.view.MenuItem
import android.view.View
import android.view.ViewGroup
import android.view.animation.DecelerateInterpolator
import android.view.animation.PathInterpolator
import android.widget.FrameLayout
import android.widget.ImageView
import androidx.activity.result.contract.ActivityResultContracts.OpenDocumentTree
import androidx.core.os.bundleOf
import androidx.core.view.MenuHost
import androidx.core.view.MenuProvider
import androidx.core.view.isVisible
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LiveData
import androidx.lifecycle.lifecycleScope
import androidx.recyclerview.widget.GridLayoutManager
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlin.math.max
import org.koin.android.ext.android.inject
import org.koin.androidx.viewmodel.ext.android.viewModel
import org.moire.ultrasonic.R
import org.moire.ultrasonic.activity.ScanActivity
import org.moire.ultrasonic.activity.ScanCode
import org.moire.ultrasonic.adapters.DiscItem
import org.moire.ultrasonic.adapters.DiscRowBinder
import org.moire.ultrasonic.adapters.PosterRowBinder
import org.moire.ultrasonic.adapters.SectionBinder
import org.moire.ultrasonic.adapters.ShelfControlsBinder
import org.moire.ultrasonic.adapters.ShelfFront
import org.moire.ultrasonic.adapters.ShelfFrontBinder
import org.moire.ultrasonic.adapters.ShelfHeading
import org.moire.ultrasonic.adapters.ShelfHeadingBinder
import org.moire.ultrasonic.adapters.ShelfPictures
import org.moire.ultrasonic.adapters.ShelfSpine
import org.moire.ultrasonic.adapters.ShelfSpineBinder
import org.moire.ultrasonic.adapters.ShelfTaps
import org.moire.ultrasonic.adapters.ShelfThing
import org.moire.ultrasonic.adapters.SpineMaker
import org.moire.ultrasonic.adapters.TitleRow
import org.moire.ultrasonic.adapters.TitleRowBinder
import org.moire.ultrasonic.discs.ShelfShow
import org.moire.ultrasonic.discs.ShelfSort
import org.moire.ultrasonic.discs.TitleDetail
import org.moire.ultrasonic.discs.TitleKind
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.model.DiscListModel
import org.moire.ultrasonic.util.ContextMenuUtil
import org.moire.ultrasonic.util.SongText
import org.moire.ultrasonic.util.StageSettings
import org.moire.ultrasonic.util.UiUtil.toast
import org.moire.ultrasonic.view.ShelfCase
import org.moire.ultrasonic.view.ShelfPlanks

/** One shelf of the Collection: records, CDs and tapes; or movies, or games. */
class DiscsFragment : MultiListFragment<Identifiable>() {
    override val listModel: DiscListModel by viewModel()
    internal val contextMenuUtil: ContextMenuUtil by inject()
    private val titles by lazy { TitleSheets(this, listModel) }
    private val discs by lazy { DiscSheets(this, listModel) }
    private var onCode: (String) -> Unit = {}
    private var planks: ShelfPlanks? = null
    private var discRowBinder: DiscRowBinder? = null
    private var taps: ShelfTaps? = null

    /** The adapter has them only a moment later, and the page can get its width before that. */
    private var latest: List<Identifiable> = emptyList()
    private val scanner = registerForActivityResult(ScanCode()) { code -> code?.let(onCode) }

    private val audioFolder = registerForActivityResult(OpenDocumentTree()) { tree ->
        if (tree == null) return@registerForActivityResult
        requireContext().contentResolver
            .takePersistableUriPermission(tree, Intent.FLAG_GRANT_READ_URI_PERMISSION)
        listModel.useAudio(tree)
    }

    /** Gives [onCode] the barcode that is read. */
    internal fun scan(onCode: (String) -> Unit) {
        this.onCode = onCode
        scanner.launch(Unit)
    }

    override val defaultObserver: (List<Identifiable>) -> Unit = { rows ->
        val hasItems = rows.any {
            it is ShelfFront || it is ShelfSpine || it is DiscItem || it is TitleRow
        }
        val displayed = if (rows.isNotEmpty() && !hasItems && swipeRefresh?.isRefreshing != true) {
            rows + ShelfHeading(emptyHint())
        } else {
            rows
        }
        if (rows.isEmpty()) {
            if (view != null) emptyTextView.text = emptyHint()
            showEmpty(true)
        } else {
            showEmpty(false)
        }
        latest = displayed
        fit(displayed)
        viewAdapter.submitList(displayed)
    }

    private fun emptyHint(): String {
        val choice = listModel.choice
        return if (choice.kind == null) {
            when (choice.show) {
                ShelfShow.MINE ->
                    "Nothing marked as owned yet.\nTap \"Mark what I own\" above or scan a barcode to start building your shelf."

                ShelfShow.WISHES ->
                    "Your wantlist is empty.\nLong-press any album on the shelf to add a record, CD, or tape to your wantlist."

                ShelfShow.ALL ->
                    "No albums on this shelf yet.\nConnect a music library or scan a barcode to add your first disc."
            }
        } else {
            "Nothing on this shelf yet.\nTap the + button above to add your first item or scan a barcode."
        }
    }

    override fun getLiveData(refresh: Boolean, append: Boolean): LiveData<List<Identifiable>> =
        listModel.page

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        listModel.start(TitleKind.entries.find { it.name == arguments?.getString(KIND) })
        super.onViewCreated(view, savedInstanceState)
        StatsFragment.offer(this)
        if (listModel.choice.kind == null) {
            offerSpinTonight()
        }
        offerShelfLook()
        offerShelfMood()
        if (listModel.choice.kind == TitleKind.BOOK) {
            offerMenu(R.string.kind_audio_folder) { audioFolder.launch(null) }
        }
        register()
        viewManager = GridLayoutManager(requireContext(), 1).apply {
            spanSizeLookup = object : GridLayoutManager.SpanSizeLookup() {
                override fun getSpanSize(position: Int) =
                    when (viewAdapter.getCurrentList().getOrNull(position)) {
                        is ShelfFront, is ShelfSpine -> 1
                        else -> spanCount
                    }
            }
        }
        listView?.apply {
            layoutManager = viewManager
            // The whole shelf moves when it is put in another order.
            itemAnimator = null
            val decoration = ShelfPlanks(resources.displayMetrics.density).apply {
                mood = StageSettings.shelfMood
            }
            planks = decoration
            addItemDecoration(decoration)
            addOnLayoutChangeListener { list, left, _, right, _, oldLeft, _, oldRight, _ ->
                if (right - left != oldRight - oldLeft) {
                    list.post { fit(latest) }
                }
            }
        }
    }

    private fun register() {
        val taps = ShelfTaps(::tap, ::hold).also { this.taps = it }
        val pictures = ShelfPictures(imageLoaderProvider)
        viewAdapter.register(ShelfControlsBinder(listModel::pick))
        viewAdapter.register(
            SectionBinder {
                listModel.choice.kind?.let(titles::add)
                    ?: startActivity(Intent(requireContext(), ScanActivity::class.java))
            }
        )
        viewAdapter.register(
            PosterRowBinder { row ->
                PosterDialog(this, listModel.posters).show(row.isOn) { listModel.look() }
            }
        )
        viewAdapter.register(ShelfHeadingBinder())
        viewAdapter.register(ShelfFrontBinder(pictures, taps))
        viewAdapter.register(
            ShelfSpineBinder(
                SpineMaker(imageLoaderProvider, viewLifecycleOwner.lifecycleScope),
                taps
            )
        )
        val rowBinder = DiscRowBinder(imageLoaderProvider, taps).also { discRowBinder = it }
        viewAdapter.register(rowBinder)
        viewAdapter.register(TitleRow::class.java, TitleRowBinder(taps))
    }

    /** As many beside each other as there is room for. */
    private fun fit(rows: List<Identifiable>) {
        val grid = viewManager as? GridLayoutManager ?: return
        val width = (listView?.width ?: 0) / resources.displayMetrics.density
        if (width == 0f) return
        val first = rows.firstOrNull { it is ShelfFront || it is ShelfSpine }
        val columns = when {
            first is ShelfSpine -> (width / SPINE_DP).toInt()
            first is ShelfFront && first.thing.case == ShelfCase.BOX -> max(BOXES, width / BOX_DP)
            first is ShelfFront -> max(DISCS, width / DISC_DP)
            else -> 1
        }
        if (grid.spanCount != columns) grid.spanCount = columns
        if (first is ShelfSpine) {
            // A row is more than the few views that are kept otherwise.
            val type = viewAdapter.types.firstIndexOf(ShelfSpine::class.java)
            listView?.recycledViewPool?.setMaxRecycledViews(type, columns * ROWS_KEPT)
        }
    }

    private fun max(least: Int, fitting: Float) = max(least, fitting.toInt())

    override fun look() {
        listModel.look()
    }

    override fun letterName(item: Identifiable): String? {
        if (listModel.choice.order != ShelfSort.NAME) return null
        val thing = when (item) {
            is ShelfFront -> item.thing
            is ShelfSpine -> item.thing
            else -> item as? ShelfThing
        }
        return thing?.name
    }

    override fun onContextMenuItemSelected(menuItem: MenuItem, item: Identifiable) = false

    override fun onItemClick(item: Identifiable) {
        (item as? ShelfThing)?.let(::tap)
    }

    private fun tap(thing: ShelfThing) {
        when (thing) {
            is DiscItem -> discs.tap(thing)
            is TitleRow -> titles.show(thing)
        }
    }

    private fun hold(thing: ShelfThing) {
        when (thing) {
            is DiscItem -> discs.show(thing)
            is TitleRow -> titles.show(thing)
        }
    }

    private fun offerShelfLook() {
        (requireActivity() as MenuHost).addMenuProvider(
            object : MenuProvider {
                private var item: MenuItem? = null

                override fun onCreateMenu(menu: Menu, menuInflater: MenuInflater) {
                    item = menu.add(shelfLookLabel())
                }

                override fun onMenuItemSelected(menuItem: MenuItem): Boolean {
                    if (menuItem !== item) return false
                    toggleShelfLook(menuItem)
                    return true
                }
            },
            viewLifecycleOwner,
            Lifecycle.State.RESUMED
        )
    }

    private fun shelfLookLabel(): String =
        if (planks?.skeuomorphic != false) "Shelf look: Wood" else "Shelf look: Clean"

    private fun toggleShelfLook(menuItem: MenuItem) {
        val next = !(planks?.skeuomorphic ?: true)
        planks?.skeuomorphic = next
        discRowBinder?.skeuomorphic = next
        menuItem.title = shelfLookLabel()
        listView?.invalidateItemDecorations()
        viewAdapter.notifyDataSetChanged()
    }

    private fun offerShelfMood() {
        (requireActivity() as MenuHost).addMenuProvider(
            object : MenuProvider {
                private var item: MenuItem? = null

                override fun onCreateMenu(menu: Menu, menuInflater: MenuInflater) {
                    item = menu.add(shelfMoodLabel())
                }

                override fun onMenuItemSelected(menuItem: MenuItem): Boolean {
                    if (menuItem !== item) return false
                    val next = StageSettings.shelfMood.next()
                    StageSettings.shelfMood = next
                    planks?.mood = next
                    menuItem.title = shelfMoodLabel()
                    listView?.invalidateItemDecorations()
                    return true
                }
            },
            viewLifecycleOwner,
            Lifecycle.State.RESUMED
        )
    }

    private fun shelfMoodLabel(): String = "Lighting: ${StageSettings.shelfMood.label}"

    private fun offerSpinTonight() {
        (requireActivity() as MenuHost).addMenuProvider(
            object : MenuProvider {
                private var item: MenuItem? = null

                override fun onCreateMenu(menu: Menu, menuInflater: MenuInflater) {
                    item = menu.add("Spin tonight")
                }

                override fun onMenuItemSelected(menuItem: MenuItem): Boolean {
                    if (menuItem !== item) return false
                    spinTonight()
                    return true
                }
            },
            viewLifecycleOwner,
            Lifecycle.State.RESUMED
        )
    }

    private fun spinTonight() {
        val owned = latest.mapNotNull { row ->
            val thing = when (row) {
                is ShelfFront -> row.thing
                is ShelfSpine -> row.thing
                else -> row
            }
            (thing as? DiscItem)?.takeIf { it.isOwned }
        }.distinctBy { it.id }

        if (owned.isEmpty()) {
            toast("No owned discs on this shelf yet")
            return
        }

        val picks = owned.shuffled().take(SPIN_PICKS)
        val labels = picks.map { item ->
            val disc = item.disc
            val artist = SongText.artists(disc.artist)
            val header = listOfNotNull(
                disc.album,
                artist.takeIf { it.isNotBlank() }
            ).joinToString(" — ")
            val formatText = getString(disc.format.title)
            val condition = item.detail?.details?.get(TitleDetail.CONDITION)
                ?.takeIf { it.isNotBlank() }
            val note = item.detail?.details?.get(TitleDetail.NOTE)
                ?.takeIf { it.isNotBlank() }
            val meta = listOfNotNull(
                formatText,
                condition?.let { "${getString(R.string.kind_condition)}: $it" },
                note
            ).joinToString(" · ")
            "$header\n$meta"
        }.toTypedArray()

        MaterialAlertDialogBuilder(requireContext())
            .setTitle("Spin tonight")
            .setItems(labels) { _, which ->
                discs.tap(picks[which])
            }
            .setNeutralButton("Reshuffle") { _, _ -> spinTonight() }
            .setNegativeButton(R.string.common_cancel, null)
            .show()
    }

    /**
     * Lifts the case/disc for [item] off the shelf and flies it toward the bottom mini-player/stage.
     * [onLiftComplete] runs right after the initial lift so callers can launch playback or stage UI.
     */
    internal fun flyToStage(item: DiscItem, onLiftComplete: (() -> Unit)? = null) {
        val activity = activity ?: run {
            onLiftComplete?.invoke()
            return
        }
        val decor = activity.window?.decorView as? ViewGroup ?: run {
            onLiftComplete?.invoke()
            return
        }
        if (!ValueAnimator.areAnimatorsEnabled()) {
            onLiftComplete?.invoke()
            return
        }
        val density = resources.displayMetrics.density
        val anchor = taps?.anchorFor(item)?.takeIf { it.isLaidOut && it.width > 0 && it.height > 0 }
        val startLoc = IntArray(2)
        val startW: Int
        val startH: Int
        val floating = ImageView(requireContext()).apply {
            scaleType = ImageView.ScaleType.FIT_CENTER
        }
        if (anchor != null) {
            anchor.getLocationInWindow(startLoc)
            startW = anchor.width
            startH = anchor.height
            val snapshot = Bitmap.createBitmap(startW, startH, Bitmap.Config.ARGB_8888)
            anchor.draw(Canvas(snapshot))
            floating.setImageBitmap(snapshot)
            anchor.setLayerType(View.LAYER_TYPE_HARDWARE, null)
            anchor.alpha = 0.25f
        } else {
            val size = (FALLBACK_FLY_DP * density).toInt()
            startW = size
            startH = size
            startLoc[0] = (decor.width - size) / 2
            startLoc[1] = (decor.height - size) / 2
            if (item.album != null) {
                imageLoaderProvider.getImageLoader().loadImage(floating, item.album, false, 0)
            } else {
                floating.setImageResource(R.drawable.logo_record)
            }
        }

        floating.x = startLoc[0].toFloat()
        floating.y = startLoc[1].toFloat()
        floating.setLayerType(View.LAYER_TYPE_HARDWARE, null)
        decor.addView(floating, FrameLayout.LayoutParams(startW, startH))

        val miniTarget = activity.findViewById<View>(R.id.now_playing_image)
            ?.takeIf { it.isVisible && it.width > 0 && it.height > 0 }
            ?: activity.findViewById<View>(R.id.now_playing)
                ?.takeIf { it.isVisible && it.width > 0 && it.height > 0 }
        val targetCenterX: Float
        val targetCenterY: Float
        if (miniTarget != null) {
            val targetLoc = IntArray(2)
            miniTarget.getLocationInWindow(targetLoc)
            targetCenterX = targetLoc[0] + miniTarget.width / 2f
            targetCenterY = targetLoc[1] + miniTarget.height / 2f
        } else {
            targetCenterX = decor.width / 2f
            targetCenterY = decor.height - FALLBACK_TARGET_BOTTOM_DP * density
        }

        val deltaX = targetCenterX - (startLoc[0] + startW / 2f)
        val deltaY = targetCenterY - (startLoc[1] + startH / 2f)

        val cleanup = Runnable {
            floating.setLayerType(View.LAYER_TYPE_NONE, null)
            decor.removeView(floating)
            anchor?.let {
                it.animate()
                    .alpha(1f)
                    .setDuration(RESTORE_ALPHA_MS)
                    .withEndAction { it.setLayerType(View.LAYER_TYPE_NONE, null) }
                    .start()
            }
        }

        floating.animate()
            .translationY(-LIFT_DP * density)
            .scaleX(LIFT_SCALE)
            .scaleY(LIFT_SCALE)
            .rotation(LIFT_ROTATION)
            .setDuration(LIFT_MS)
            .setInterpolator(DecelerateInterpolator())
            .withEndAction {
                onLiftComplete?.invoke()
                floating.animate()
                    .translationX(deltaX)
                    .translationY(deltaY)
                    .scaleX(FLY_END_SCALE)
                    .scaleY(FLY_END_SCALE)
                    .rotation(FLY_ROTATION)
                    .alpha(0f)
                    .setDuration(FLY_MS)
                    .setInterpolator(PathInterpolator(0.22f, 1f, 0.36f, 1f))
                    .withEndAction(cleanup)
                    .start()
            }
            .start()
    }

    companion object {
        /** The shelf of [kind], or of music. */
        fun of(kind: TitleKind?) = DiscsFragment().apply {
            arguments = bundleOf(KIND to kind?.name)
        }

        private const val KIND = "kind"
        private const val SPIN_PICKS = 3
        private const val SPINE_DP = 38
        private const val ROWS_KEPT = 3
        private const val DISC_DP = 168
        private const val DISCS = 2
        private const val BOX_DP = 120
        private const val BOXES = 3
        private const val FALLBACK_FLY_DP = 112
        private const val FALLBACK_TARGET_BOTTOM_DP = 76
        private const val LIFT_DP = 18f
        private const val LIFT_SCALE = 1.08f
        private const val LIFT_ROTATION = -4f
        private const val LIFT_MS = 130L
        private const val FLY_END_SCALE = 0.28f
        private const val FLY_ROTATION = 10f
        private const val FLY_MS = 360L
        private const val RESTORE_ALPHA_MS = 160L
    }
}
