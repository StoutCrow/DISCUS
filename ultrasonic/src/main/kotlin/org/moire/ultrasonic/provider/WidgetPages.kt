/*
 * WidgetPages.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.provider

import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.Context
import android.content.res.Configuration
import android.os.Bundle
import android.util.Size
import android.widget.RemoteViews
import java.util.concurrent.ConcurrentHashMap
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import timber.log.Timber

/** All that is known when a widget is drawn. */
class WidgetFrame(
    val context: Context,
    val id: Int,
    val state: WidgetState,
    val choices: WidgetChoices,
    /** In dp. */
    val size: Size
) {
    val painter = WidgetPainter(context, state)
    val colours = painter.coloursOf(choices.background)
    val links = WidgetLinks(context)

    fun pixels(dp: Int) = (dp * context.resources.displayMetrics.density).toInt()

    /** The one value picked for [option]. */
    fun picked(option: WidgetOption): String = option.picked(choices.more).first()

    fun shows(option: WidgetOption) = picked(option) == WidgetSwitch.SHOW.name

    /** A widget with this layout inside, on the background that was chosen. */
    fun views(layout: Int) = RemoteViews(context.packageName, layout).also {
        painter.paintGround(it, choices, colours)
        it.setOnClickPendingIntent(R.id.widget_content, links.opensApp(state.track != null))
    }
}

/** How one kind of widget is drawn. May read files and the database. */
interface WidgetPage {
    /** What the drawing depends on besides the choices: while it is the same, nothing is done. */
    suspend fun content(frame: WidgetFrame): Any?

    suspend fun paint(frame: WidgetFrame): RemoteViews
}

/** Draws all widgets but the player, in the background, and only those that would change. */
object WidgetPages {
    // One at a time: two drawings of the same widget could arrive in the wrong order.
    @OptIn(ExperimentalCoroutinesApi::class)
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO.limitedParallelism(1))
    private val drawn = ConcurrentHashMap<Int, List<Any?>>()

    val all = WidgetKind.entries.toSet() - WidgetKind.PLAYER

    fun pageOf(kind: WidgetKind): WidgetPage? = when (kind) {
        WidgetKind.PLAYER -> null
        WidgetKind.ALBUMS -> AlbumsPage
        WidgetKind.QUEUE -> QueuePage
        WidgetKind.ANALOG -> AnalogPage
        WidgetKind.BUTTONS -> ButtonsPage
        WidgetKind.LYRICS -> LyricsPage
        WidgetKind.LISTENING -> ListeningPage
    }

    /** [anew]: also those that show the right thing already, as after a change of theme. */
    fun repaint(context: Context, kinds: Set<WidgetKind> = all, anew: Boolean = false) {
        val placed = kinds.flatMap { kind -> kind.ids(context).map { kind to it } }
        if (placed.isEmpty()) return
        scope.launch {
            placed.forEach { (kind, id) ->
                if (anew) drawn.remove(id)
                draw(context, kind, id)
            }
        }
    }

    fun forget(ids: IntArray) = ids.forEach(drawn::remove)

    @Suppress("TooGenericExceptionCaught") // one broken widget must not stop the others
    private suspend fun draw(context: Context, kind: WidgetKind, id: Int) {
        val page = pageOf(kind) ?: return
        try {
            val manager = AppWidgetManager.getInstance(context) ?: return
            val size = sizeOf(context, manager.getAppWidgetOptions(id))
            val frame = frameOf(context, id, size)
            val cover = frame.state.track?.coverArt
                .takeIf { frame.choices.background == WidgetBackground.COVER }
            val wanted = listOf(size, frame.choices, frame.colours, cover, page.content(frame))
            if (drawn[id] == wanted) return
            manager.updateAppWidget(id, page.paint(frame))
            drawn[id] = wanted
        } catch (error: Exception) {
            Timber.w(error, "Widget: could not draw %s", kind)
        }
    }

    fun frameOf(context: Context, id: Int, size: Size) = WidgetFrame(
        context,
        id,
        UltrasonicAppWidgetProvider.now,
        WidgetStore.of(context, id),
        size
    )

    /** As the phone is held now; turned, the home screen tells the new size. */
    private fun sizeOf(context: Context, options: Bundle): Size {
        val (upright, wide) = WidgetPainter.sizesOf(options)
        val lies =
            context.resources.configuration.orientation == Configuration.ORIENTATION_LANDSCAPE
        return if (lies) wide else upright
    }
}

/** What the home screen talks to; one for each kind, or it could not tell them apart. */
abstract class PageWidget(private val kind: () -> WidgetKind) : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) =
        begin(context)

    override fun onAppWidgetOptionsChanged(
        context: Context,
        manager: AppWidgetManager,
        id: Int,
        options: Bundle?
    ) = WidgetPages.repaint(context, setOf(kind()))

    override fun onDeleted(context: Context, ids: IntArray) {
        WidgetStore.forget(context, ids)
        WidgetPages.forget(ids)
    }

    private fun begin(context: Context) {
        UltrasonicAppWidgetProvider.restoreTrack(context)
        WidgetStore.touch() // the player starts to tell what this widget needs
        WidgetPages.repaint(context, setOf(kind()), anew = true)
    }
}

class AlbumsWidget : PageWidget({ WidgetKind.ALBUMS })

class QueueWidget : PageWidget({ WidgetKind.QUEUE })

class AnalogWidget : PageWidget({ WidgetKind.ANALOG })

class ButtonsWidget : PageWidget({ WidgetKind.BUTTONS })

class LyricsWidget : PageWidget({ WidgetKind.LYRICS })

class ListeningWidget : PageWidget({ WidgetKind.LISTENING })
