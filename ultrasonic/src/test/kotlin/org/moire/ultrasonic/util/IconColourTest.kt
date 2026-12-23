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
import android.content.ComponentName
import android.content.pm.PackageManager
import android.os.PowerManager
import androidx.core.content.getSystemService
import java.io.File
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

    /** The entries for the phone's app list, as the manifest has them. */
    private val doors = Regex("<activity-alias\\s+android:name=\"[^\"]*\\.(\\w+)\"")
        .findAll(File("src/main/AndroidManifest.xml").readText())
        .map { it.groupValues[1] }.toList()

    /** Those that were switched on: none until the first change, as copper starts out on. */
    private fun icons() = doors.filter {
        activity.packageManager.getComponentEnabledSetting(
            ComponentName(activity, "org.moire.ultrasonic.activity.$it")
        ) == PackageManager.COMPONENT_ENABLED_STATE_ENABLED
    }
    private fun pagesInTask(count: Int) {
        val task = ShadowAppTask.newInstance()
        shadowOf(task).setTaskInfo(RecentTaskInfo().apply { numActivities = count })
        shadowOf(activity.getSystemService<ActivityManager>()).setAppTasks(listOf(task))
    }

    @Test
    fun `every colour has its own icon and only that one is on`() {
        val seen = IconColour.entries.reversed().map {
            IconColour.chosen = it
            IconColour.apply(activity)
            icons().single()
        }

        seen.toSet() shouldBeEqualTo doors.toSet()
        seen.size shouldBeEqualTo doors.size
        seen.last() shouldBeEqualTo "NavigationActivity"
    }

    @Test
    fun `the icon waits while a file picker lies on top`() {
        IconColour.chosen = IconColour.PINK

        pagesInTask(2)
        IconColour.apply(activity)
        icons() shouldBeEqualTo emptyList()

        pagesInTask(1)
        IconColour.apply(activity)
        icons() shouldBeEqualTo listOf("IconPink")
    }

    @Test
    fun `the icon waits while only the screen is off`() {
        IconColour.chosen = IconColour.PINK

        shadowOf(activity.getSystemService<PowerManager>()).turnScreenOn(false)
        IconColour.apply(activity)

        icons() shouldBeEqualTo emptyList()
    }
}
