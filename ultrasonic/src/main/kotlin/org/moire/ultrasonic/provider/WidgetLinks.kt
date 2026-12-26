/*
 * WidgetLinks.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.provider

import android.app.PendingIntent
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.view.KeyEvent
import android.widget.RemoteViews
import org.moire.ultrasonic.R
import org.moire.ultrasonic.activity.MainActivity
import org.moire.ultrasonic.receiver.UltrasonicIntentReceiver
import org.moire.ultrasonic.util.Constants

/** What a tap on the parts of a widget does. */
class WidgetLinks(private val context: Context) {

    fun set(views: RemoteViews, playerActive: Boolean) {
        val open = opensApp(playerActive)
        listOf(R.id.appwidget_coverart, R.id.appwidget_top, R.id.widget_cover)
            .forEach { views.setOnClickPendingIntent(it, open) }
        setButtons(views)
    }

    fun setButtons(views: RemoteViews) {
        KEYS.forEach { (id, key) -> views.setOnClickPendingIntent(id, presses(key)) }
        views.setOnClickPendingIntent(R.id.control_shuffle, shuffles())
    }

    /** [tap] is done by [WidgetTaps], or by the app if it [opens] a page there. */
    fun tap(tap: Intent, opens: Boolean = false): PendingIntent {
        // Two intents that differ in their extras alone would be taken for the same.
        val facts = listOf(WidgetTaps.ID, WidgetTaps.NAME).map { tap.getStringExtra(it) }
        val one = Uri.fromParts(
            "widget",
            "${tap.action}/$facts",
            "${tap.extras?.getInt(WidgetTaps.INDEX)}"
        )
        val intent = target(opens).putExtras(tap).setData(one)
        if (!opens) intent.action = tap.action
        val flags = PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        return pending(intent, opens, flags)
    }

    /** For all rows of a list, which only add what differs. */
    fun template(opens: Boolean): PendingIntent {
        val intent = target(opens).setData(Uri.fromParts("widget", "list", null))
        return pending(intent, opens, PendingIntent.FLAG_UPDATE_CURRENT or MUTABLE)
    }

    private fun target(opens: Boolean) = if (opens) {
        Intent(context, MainActivity::class.java)
            .setAction(Constants.INTENT_OPEN_PAGE)
            .addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP)
    } else {
        Intent(context, WidgetTaps::class.java)
    }

    private fun pending(intent: Intent, opens: Boolean, flags: Int) = if (opens) {
        PendingIntent.getActivity(context, REQUEST_PAGE, intent, flags)
    } else {
        PendingIntent.getBroadcast(context, REQUEST_PAGE, intent, flags)
    }

    fun opensApp(playerActive: Boolean): PendingIntent {
        val intent = Intent(context, MainActivity::class.java)
            .addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP)
        if (playerActive) intent.putExtra(Constants.INTENT_SHOW_PLAYER, true)
        intent.action = Intent.ACTION_MAIN
        intent.addCategory(Intent.CATEGORY_LAUNCHER)
        return PendingIntent.getActivity(
            context,
            REQUEST_OPEN,
            intent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
    }

    /** As if that media button was pressed. */
    private fun presses(key: Int) = broadcast(
        key,
        receiver(Constants.CMD_PROCESS_KEYCODE)
            .putExtra(Intent.EXTRA_KEY_EVENT, KeyEvent(KeyEvent.ACTION_DOWN, key))
    )

    private fun shuffles() = broadcast(REQUEST_SHUFFLE, receiver(Constants.CMD_SHUFFLE))

    private fun receiver(action: String) = Intent(action)
        .setComponent(ComponentName(context, UltrasonicIntentReceiver::class.java))

    private fun broadcast(request: Int, intent: Intent) =
        PendingIntent.getBroadcast(context, request, intent, PendingIntent.FLAG_IMMUTABLE)

    private companion object {
        // Below and above all key codes used here.
        const val REQUEST_OPEN = 10
        const val REQUEST_SHUFFLE = 1000
        const val REQUEST_PAGE = 1001

        // Needed for lists since Android 12, before that everything was.
        val MUTABLE =
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) PendingIntent.FLAG_MUTABLE else 0

        val KEYS = mapOf(
            R.id.control_play to KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE,
            R.id.control_previous to KeyEvent.KEYCODE_MEDIA_PREVIOUS,
            R.id.control_next to KeyEvent.KEYCODE_MEDIA_NEXT,
            R.id.control_back to KeyEvent.KEYCODE_MEDIA_REWIND,
            R.id.control_forward to KeyEvent.KEYCODE_MEDIA_FAST_FORWARD,
            R.id.control_heart to KeyEvent.KEYCODE_STAR
        )
    }
}
