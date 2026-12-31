/*
 * WidgetCopies.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.backup

import android.content.Context
import org.moire.ultrasonic.provider.WidgetChoices
import org.moire.ultrasonic.provider.WidgetKind
import org.moire.ultrasonic.provider.WidgetStore

/**
 * What the widgets on the home screen are set to, by their kind and in their order. Android lets
 * no app put a widget there, so what is restored for one that is missing waits until it is added.
 */
interface WidgetCopies {
    fun now(): Map<String, List<String>>

    /** What waits for widgets of this [kind]. */
    fun waiting(kind: String): List<String>

    /** Sets those that are there, and lets [waiting] wait. */
    fun set(kind: String, choices: List<String>, waiting: List<String> = choices)

    /** [choices] as this version writes them, or null for a kind it doesn't have. */
    fun checked(kind: String, choices: List<String>): List<String>?

    class OnHomeScreen(private val context: Context) : WidgetCopies {
        private fun kindOf(name: String) = WidgetKind.entries.find { it.name == name }

        override fun now() = WidgetKind.all(context)
            .groupBy({ it.first.name }, { WidgetStore.of(context, it.second).encode() })

        override fun waiting(kind: String) =
            kindOf(kind)?.let { WidgetStore.kept(context, it) }.orEmpty()

        override fun set(kind: String, choices: List<String>, waiting: List<String>) {
            val widgets = kindOf(kind) ?: return
            widgets.ids(context).zip(choices).forEach { (id, text) ->
                WidgetStore.set(context, id, WidgetChoices.parse(text))
            }
            WidgetStore.keep(context, widgets, waiting)
        }

        override fun checked(kind: String, choices: List<String>) =
            choices.takeIf { kindOf(kind) != null && it.isNotEmpty() }
                ?.map { WidgetChoices.parse(it).encode() }
    }
}
