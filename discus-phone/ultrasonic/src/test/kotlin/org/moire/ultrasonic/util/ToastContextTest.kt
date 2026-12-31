package org.moire.ultrasonic.util

import android.app.Activity
import android.content.Context
import androidx.test.core.app.ApplicationProvider
import org.junit.Assert.assertSame
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class ToastContextTest {
    private val app: Context = ApplicationProvider.getApplicationContext()

    @Test
    fun `a service context borrows the visible activity`() {
        val activity: Activity = Robolectric.buildActivity(Activity::class.java).get()
        assertSame(activity, UiUtil.toastContext(app, activity))
    }

    @Test
    fun `an activity is used as it is, and without one the given context stays`() {
        val activity: Activity = Robolectric.buildActivity(Activity::class.java).get()
        assertSame(activity, UiUtil.toastContext(activity, null))
        assertSame(app, UiUtil.toastContext(app, null))
    }
}
