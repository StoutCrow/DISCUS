/*
 * IconColour.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import android.app.Activity
import android.app.ActivityManager
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.os.PowerManager
import androidx.annotation.ColorRes
import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import androidx.annotation.StyleRes
import androidx.core.content.getSystemService
import org.moire.ultrasonic.R

/**
 * The colours of the app's icon. Android can't recolour an icon, so each one is an entry of its
 * own in the manifest ([door]) and exactly one of them is switched on.
 */
enum class IconColour(
    private val door: String,
    @StringRes val label: Int,
    @DrawableRes val icon: Int,
    @ColorRes val colour: Int,
    @StyleRes private val opening: Int
) {
    // Keeps the name that the main screen had, or icons on home screens would vanish.
    COPPER(
        "NavigationActivity",
        R.string.icon_colour_copper,
        R.mipmap.ic_launcher,
        R.color.icon_copper_letter,
        R.style.Opening
    ),
    BLUE(
        "IconBlue",
        R.string.settings_accent_blue,
        R.mipmap.ic_launcher_blue,
        R.color.icon_blue_letter,
        R.style.Opening_Blue
    ),
    RED(
        "IconRed",
        R.string.icon_colour_red,
        R.mipmap.ic_launcher_red,
        R.color.icon_red_letter,
        R.style.Opening_Red
    ),
    GOLD(
        "IconGold",
        R.string.icon_colour_gold,
        R.mipmap.ic_launcher_gold,
        R.color.icon_gold_letter,
        R.style.Opening_Gold
    ),
    PINK(
        "IconPink",
        R.string.settings_accent_pink,
        R.mipmap.ic_launcher_pink,
        R.color.icon_pink_letter,
        R.style.Opening_Pink
    ),
    GREEN(
        "IconGreen",
        R.string.settings_accent_green,
        R.mipmap.ic_launcher_green,
        R.color.icon_green_letter,
        R.style.Opening_Green
    ),
    GRAY(
        "IconGray",
        R.string.icon_colour_gray,
        R.mipmap.ic_launcher_gray,
        R.color.icon_gray_letter,
        R.style.Opening_Gray
    ),
    ORANGE(
        "IconOrange",
        R.string.settings_accent_orange,
        R.mipmap.ic_launcher_orange,
        R.color.icon_orange_letter,
        R.style.Opening_Orange
    );

    private fun component(context: Context) =
        ComponentName(context.packageName, "org.moire.ultrasonic.activity.$door")

    private fun use(activity: Activity) {
        // The new one first: without any, the app would be gone from the phone's app list.
        switch(activity, true)
        entries.filter { it != this }.forEach { it.switch(activity, false) }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            activity.splashScreen.setSplashScreenTheme(opening)
        }
    }

    private fun switch(context: Context, on: Boolean) =
        context.packageManager.setComponentEnabledSetting(
            component(context),
            if (on) {
                PackageManager.COMPONENT_ENABLED_STATE_ENABLED
            } else {
                PackageManager.COMPONENT_ENABLED_STATE_DISABLED
            },
            PackageManager.DONT_KILL_APP
        )

    companion object {
        private var chosenName by StringSetting("icon_colour", "")

        /** The choice, also while the home screen still has to follow. */
        var chosen: IconColour
            get() = entries.firstOrNull { it.name == chosenName } ?: COPPER
            set(value) {
                chosenName = value.name
            }

        /**
         * Changes the icon on the home screen and what Android shows while the app opens. For
         * when the app's page has stopped: Android closes the app with the old icon, so this
         * waits until the app was [left]. The music plays on, see [closed].
         */
        fun apply(activity: Activity) {
            if (chosen != onHomeScreen(activity) && left(activity)) chosen.use(activity)
        }

        /** Not when just the screen went off, or a file picker or the like lies over the page. */
        private fun left(activity: Activity): Boolean {
            val awake = activity.getSystemService<PowerManager>()?.isInteractive != false
            val pages = activity.getSystemService<ActivityManager>()?.appTasks.orEmpty()
                .maxOfOrNull { it.taskInfo?.numActivities ?: 0 } ?: 0
            return awake && (activity.isFinishing || pages <= 1)
        }

        /** Whether Android closed the app's [task] for a new icon, and nobody swiped it away. */
        fun closed(context: Context, task: Intent?): Boolean {
            val opener = task?.component ?: return false
            val now = onHomeScreen(context)
            return entries.any { it != now && it.component(context) == opener }
        }

        private fun onHomeScreen(context: Context): IconColour = entries.firstOrNull {
            context.packageManager.getComponentEnabledSetting(it.component(context)) ==
                PackageManager.COMPONENT_ENABLED_STATE_ENABLED
        } ?: COPPER
    }
}
