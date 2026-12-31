/*
 * QuickActivity.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.app.Activity
import android.os.Bundle
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.service.QuickAction
import org.moire.ultrasonic.service.QuickActions

/** A shortcut can only open an activity: this one starts the music and is gone. */
class QuickActivity : Activity() {
    private val actions: QuickActions by inject()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        QuickAction.named(intent.getStringExtra(ACTION))?.let(actions::start)
        finish()
    }

    companion object {
        const val ACTION = "quick.action"
    }
}
