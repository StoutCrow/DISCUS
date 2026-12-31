/*
 * PairedDevices.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import org.moire.ultrasonic.data.PasswordCipher
import org.moire.ultrasonic.util.StringSetting

/** A PC this phone may talk to. [host] and [port] are where it answered last. */
data class PairedDevice(
    val id: String,
    val name: String,
    val fingerprint: String,
    val token: String,
    val host: String,
    val port: Int
) {
    override fun toString() = "PairedDevice($name)"
}

object PairedStore {
    var text by StringSetting("paired_devices")
}

/** The paired PCs. Their tokens are kept encrypted with a key that never leaves the phone. */
class PairedDevices(
    private val cipher: PasswordCipher = PasswordCipher(),
    private val load: () -> String = PairedStore::text,
    private val save: (String) -> Unit = { PairedStore.text = it }
) {
    private val mutableAll = MutableStateFlow(read())
    val all: StateFlow<List<PairedDevice>> = mutableAll

    /** False when the phone can't keep the token safe; then it is not kept at all. */
    fun add(device: PairedDevice): Boolean {
        if (!cipher.isEncrypted(cipher.encrypt(device.token))) return false
        change { list -> list.filter { it.id != device.id } + device }
        return true
    }

    fun remove(id: String) = change { list -> list.filter { it.id != id } }

    fun moved(id: String, host: String, port: Int) {
        val known = all.value.find { it.id == id } ?: return
        if (known.host == host && known.port == port) return
        change { list -> list.map { if (it.id == id) it.copy(host = host, port = port) else it } }
    }

    @Synchronized
    private fun change(edit: (List<PairedDevice>) -> List<PairedDevice>) {
        mutableAll.update(edit)
        save(JSONArray(all.value.map(::toJson)).toString())
    }

    private fun toJson(device: PairedDevice) = JSONObject()
        .put("id", device.id).put("name", device.name).put("fp", device.fingerprint)
        .put("token", cipher.encrypt(device.token))
        .put("host", device.host).put("port", device.port)

    private fun read(): List<PairedDevice> = try {
        val list = JSONArray(load().ifEmpty { "[]" })
        List(list.length()) { fromJson(list.getJSONObject(it)) }.filterNotNull()
    } catch (@Suppress("SwallowedException") e: JSONException) {
        emptyList()
    }

    // Copied from another phone, the token can't be read: that phone has to pair by itself.
    private fun fromJson(json: JSONObject): PairedDevice? {
        val token = cipher.decryptOrNull(json.getString("token")) ?: return null
        return PairedDevice(
            json.getString("id"),
            json.getString("name"),
            json.getString("fp"),
            token,
            json.getString("host"),
            json.getInt("port")
        )
    }
}
