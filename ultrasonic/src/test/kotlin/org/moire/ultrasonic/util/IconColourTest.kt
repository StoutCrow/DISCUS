/*
 * IconColourTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.util

import android.app.Activity
import android.app.ActivityManager
import android.app.ActivityManager.RecentTaskInfo
import android.content.Intent
import android.os.PowerManager
import androidx.core.content.getSystemService
import org.amshove.kluent.shouldBeEqualTo
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.moire.ultrasonic.app.UApp
import org.moire.ultrasonic.service.bootstrapTestUApp
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.shadows.ShadowAppTask

/** Android closes the app when its icon changes, so that may only happen once it was left. */
@RunWith(RobolectricTestRunner::class)
class IconColourTest {
    private lateinit var activity: Activity

    @Before
    fun setUp() {
        bootstrapTestUApp()
        activity = Robolectric.buildActivity(Activity::class.java).setup().get()
        pagesInTask(1)
    }

    @After
    fun tearDown() {
        UApp.instance = null
    }

    /** The app's entries in the phone's app list; two would show two icons, none no icon. */
    private fun icons(): List<String> = activity.packageManager.queryIntentActivities(
        Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
            .setPackage(activity.packageName),
        0
    ).map { it.activityInfo.name.substringAfterLast('.') }

    private fun pagesInTask(count: Int) {
        val task = ShadowAppTask.newInstance()
        shadowOf(task).setTaskInfo(RecentTaskInfo().apply { numActivities = count })
        shadowOf(activity.getSystemService<ActivityManager>()).setAppTasks(listOf(task))
    }

    @Test
    fun `there is always exactly one icon`() {
        icons() shouldBeEqualTo listOf("NavigationActivity")

        IconColour.entries.reversed().forEach {
            IconColour.chosen = it
            IconColour.apply(activity)
            icons().size shouldBeEqualTo 1
        }

        icons() shouldBeEqualTo listOf("NavigationActivity")
    }

    @Test
    fun `the icon waits while a file picker lies on top`() {
        IconColour.chosen = IconColour.PINK

        pagesInTask(2)
        IconColour.apply(activity)
        icons() shouldBeEqualTo listOf("NavigationActivity")

        pagesInTask(1)
        IconColour.apply(activity)
        icons() shouldBeEqualTo listOf("IconPink")
    }

    @Test
    fun `the icon waits while only the screen is off`() {
        IconColour.chosen = IconColour.PINK

        shadowOf(activity.getSystemService<PowerManager>()).turnScreenOn(false)
        IconColour.apply(activity)

        icons() shouldBeEqualTo listOf("NavigationActivity")
    }
}
