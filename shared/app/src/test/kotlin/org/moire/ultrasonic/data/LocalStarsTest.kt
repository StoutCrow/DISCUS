/*
 * LocalStarsTest.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.data

import android.content.Context
import androidx.test.core.app.ApplicationProvider
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class LocalStarsTest {
    private val stars = LocalStars {
        ApplicationProvider.getApplicationContext<Context>()
            .getSharedPreferences("local-stars-test", Context.MODE_PRIVATE)
    }

    @Test
    fun `stars are kept and removed per track id`() {
        stars.isStarred("local-sd:v:1").shouldBeFalse()

        stars.set("local-sd:v:1", true)
        stars.set("local-sd:v:2", true)
        stars.isStarred("local-sd:v:1").shouldBeTrue()

        stars.set("local-sd:v:1", false)
        stars.isStarred("local-sd:v:1").shouldBeFalse()
        stars.ids() shouldBeEqualTo setOf("local-sd:v:2")
        stars.ids().mapNotNull(::sdMediaStoreId) shouldBeEqualTo listOf(2L)
    }
}
