/*
 * TvSignIn.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import android.view.View
import android.view.inputmethod.EditorInfo
import android.widget.EditText
import android.widget.TextView
import androidx.core.net.toUri
import androidx.core.view.isVisible
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.flowOn
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.moire.ultrasonic.R
import org.moire.ultrasonic.data.ServerSetting
import org.moire.ultrasonic.service.UltrasonicBus
import timber.log.Timber

/**
 * The server, typed with the remote. [first] is a television that has none yet; otherwise the
 * current server is shown to be changed.
 */
class TvSignIn(host: TvActivity, private val first: Boolean) : TvScreen(host) {
    override val view = inflate(R.layout.tv_sign_in)
    private val address: EditText = view.findViewById(R.id.tv_address)
    private val user: EditText = view.findViewById(R.id.tv_user)
    private val password: EditText = view.findViewById(R.id.tv_password)
    private val note: TextView = view.findViewById(R.id.tv_note)
    private val button: View = view.findViewById(R.id.tv_sign_in)
    private var current: ServerSetting? = null

    override fun start() {
        button.setOnClickListener { signIn() }
        password.setOnEditorActionListener { _, action, _ ->
            if (action == EditorInfo.IME_ACTION_DONE) signIn()
            false
        }
        if (!first) {
            scope.launch {
                current = host.servers.findById(host.activeServer.getSelectedServerId())?.also {
                    address.setText(it.url)
                    user.setText(it.userName)
                    password.setText(it.password)
                }
            }
        }
        focusOn(address)
    }

    @Suppress("TooGenericExceptionCaught") // whatever is wrong is said on the screen
    private fun signIn() {
        val url = address.text.toString().trim().trimEnd('/')
        val server = url.toUri().host
        if (server.isNullOrBlank() || !url.startsWith("http", ignoreCase = true)) {
            return tell(text(R.string.tv_bad_address))
        }
        if (user.text.isBlank()) return tell(text(R.string.tv_no_user))
        val setting = (current?.copy() ?: ServerSetting()).apply {
            name = server
            this.url = url
            userName = user.text.toString().trim()
            this.password = this@TvSignIn.password.text.toString()
            minimumApiVersion = null
        }
        button.isEnabled = false
        tell(text(R.string.tv_signing_in))
        scope.launch {
            try {
                withContext(Dispatchers.IO) { save(setting) }
                host.showHome()
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (e: Exception) {
                Timber.w(e, "Signing in failed")
                tell(host.errors.getErrorMessage(e))
                button.isEnabled = true
            }
        }
    }

    /** Asks the server first: nothing is saved that does not let us in. */
    private suspend fun save(setting: ServerSetting) {
        host.serverTest.queryFeatureSupport(setting).flowOn(Dispatchers.IO)
            .collect { host.serverTest.storeFeatureSupport(setting, it) }
        val id = if (current == null) {
            setting.index = (host.servers.count() ?: 0) + 1
            host.servers.insert(setting)
            checkNotNull(host.servers.findByIndex(setting.index)).id
        } else {
            host.servers.update(setting)
            setting.id
        }
        host.activeServer.invalidateCache()
        if (host.activeServer.getSelectedServerId() == id) {
            host.services.resetMusicService()
            UltrasonicBus.publishActiveServerChanged(setting)
        } else {
            host.activeServer.setActiveServerById(id)
            host.activeServer.accessState.first { it.selectedServerId == id }
        }
    }

    private fun tell(message: CharSequence) {
        note.text = message
        note.isVisible = true
    }
}
