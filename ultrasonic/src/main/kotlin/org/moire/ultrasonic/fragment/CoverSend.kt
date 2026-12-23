/*
 * CoverSend.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.view.Menu
import android.view.MotionEvent
import android.view.View
import com.google.android.material.snackbar.Snackbar
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import org.moire.ultrasonic.R
import org.moire.ultrasonic.link.DeviceLink
import org.moire.ultrasonic.link.QueueSender
import org.moire.ultrasonic.link.QueueSender.Outcome
import org.moire.ultrasonic.util.PowerProfiles
import org.moire.ultrasonic.view.CoverLift
import org.moire.ultrasonic.view.DropTarget
import org.moire.ultrasonic.view.RoundedCoverView

/** Sends what plays to a paired PC: by dragging the cover up, or from the player's menu. */
class CoverSend(
    private val page: View,
    private val scope: CoroutineScope,
    private val link: DeviceLink,
    private val sender: QueueSender,
    cover: () -> RoundedCoverView?
) {
    private val lift = CoverLift(
        page,
        cover,
        ::targets,
        animates = { PowerProfiles.resolution().profile.budget.animations },
        onDropped = ::send
    )
    private var sending: Job? = null

    fun onTouch(event: MotionEvent): Boolean = lift.onTouch(event)

    fun release() = lift.release()

    private fun targets() = link.linked.value.map { DropTarget(it.id, it.name) }

    /** The same without a drag, for who can't make one. */
    fun addTo(menu: Menu) = targets().forEach { target ->
        menu.add(page.context.getString(R.string.link_send, target.name))
            .setOnMenuItemClickListener {
                send(target)
                true
            }
    }

    private fun send(target: DropTarget) {
        if (sending?.isActive == true) return
        val bar = say(R.string.link_sending, target, Snackbar.LENGTH_INDEFINITE)
        sending = scope.launch {
            val outcome = try {
                sender.send(target.id)
            } finally {
                bar.dismiss()
            }
            say(textOf(outcome), target, Snackbar.LENGTH_LONG)
        }
    }

    private fun say(text: Int, target: DropTarget, length: Int) =
        Snackbar.make(page, page.context.getString(text, target.name), length)
            .apply { show() }

    private fun textOf(outcome: Outcome) = when (outcome) {
        Outcome.SENT -> R.string.link_sent
        Outcome.SENT_SOME -> R.string.link_sent_some
        Outcome.NOTHING -> R.string.link_nothing
        Outcome.NOT_FOUND -> R.string.link_not_found
        Outcome.FAILED -> R.string.link_failed
        Outcome.NO_ANSWER -> R.string.link_no_answer
    }
}
