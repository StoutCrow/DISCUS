/*
 * ShortcutUtil.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import android.app.Activity
import android.content.Intent
import android.content.pm.ShortcutInfo
import android.content.pm.ShortcutManager
import android.graphics.drawable.Icon
import org.moire.ultrasonic.R
import org.moire.ultrasonic.activity.QuickActivity
import org.moire.ultrasonic.service.QuickAction

/** What holding the app's icon offers. */
object ShortcutUtil {
    private val ACTIONS = listOf(
        QuickAction.SHUFFLE_ALL to R.drawable.shortcut_shuffle,
        QuickAction.FAVOURITES to R.drawable.shortcut_star,
        QuickAction.ON_REPEAT to R.drawable.shortcut_repeat,
        QuickAction.FROM_PC to R.drawable.shortcut_pc
    )

    fun registerShortcuts(activity: Activity) {
        val shortcuts = ACTIONS.map { (action, icon) ->
            val name = activity.getString(action.title)
            ShortcutInfo.Builder(activity, "quick_${action.name}")
                .setShortLabel(name)
                .setLongLabel(name)
                .setIcon(Icon.createWithResource(activity, icon))
                .setIntent(
                    Intent(activity, QuickActivity::class.java)
                        .setAction(Intent.ACTION_VIEW)
                        .putExtra(QuickActivity.ACTION, action.name)
                )
                .build()
        }
        activity.getSystemService(ShortcutManager::class.java)?.dynamicShortcuts = shortcuts
    }
}
