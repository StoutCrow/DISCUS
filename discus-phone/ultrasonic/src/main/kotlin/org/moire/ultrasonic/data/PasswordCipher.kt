/*
 * PasswordCipher.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */
package org.moire.ultrasonic.data

import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import androidx.lifecycle.LiveData
import androidx.lifecycle.map
import androidx.sqlite.db.SupportSQLiteDatabase
import java.security.GeneralSecurityException
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import timber.log.Timber

private const val PREFIX = "ks1:"
private const val TRANSFORMATION = "AES/GCM/NoPadding"
private const val IV_BYTES = 12
private const val TAG_BITS = 128
private const val KEY_BITS = 256
private const val KEYSTORE = "AndroidKeyStore"
private const val KEY_ALIAS = "discus-server-passwords"

/**
 * Encrypts server passwords before they reach the database. Stored form: "ks1:" plus base64 of
 * IV and AES-GCM ciphertext. A value without the prefix is a password saved before encryption
 * existed and is read as it is. The key lives in the Android Keystore and never leaves the
 * device, so a database copied elsewhere (backup, device transfer) can't be read.
 */
class PasswordCipher(private val key: () -> SecretKey = ::keystoreKey) {

    fun isEncrypted(stored: String): Boolean = stored.startsWith(PREFIX)

    /** Encrypts [plain]; empty stays empty. If the Keystore fails, the text is kept as it is. */
    fun encrypt(plain: String): String {
        if (plain.isEmpty() || isEncrypted(plain)) return plain
        return try {
            val cipher = Cipher.getInstance(TRANSFORMATION)
            cipher.init(Cipher.ENCRYPT_MODE, key())
            val out = cipher.iv + cipher.doFinal(plain.toByteArray(Charsets.UTF_8))
            PREFIX + Base64.encodeToString(out, Base64.NO_WRAP)
        } catch (e: GeneralSecurityException) {
            Timber.w("Password encryption failed (%s); kept unencrypted", e.javaClass.simpleName)
            plain
        }
    }

    /** Decrypts [stored]. A value that can't be decrypted (key gone) reads as empty. */
    fun decrypt(stored: String): String = decryptOrNull(stored) ?: ""

    /** Like [decrypt], but null when the value can't be decrypted: the user must sign in again. */
    fun decryptOrNull(stored: String): String? {
        if (!isEncrypted(stored)) return stored
        return try {
            val bytes = Base64.decode(stored.removePrefix(PREFIX), Base64.NO_WRAP)
            val cipher = Cipher.getInstance(TRANSFORMATION)
            cipher.init(
                Cipher.DECRYPT_MODE,
                key(),
                GCMParameterSpec(TAG_BITS, bytes, 0, IV_BYTES)
            )
            String(cipher.doFinal(bytes, IV_BYTES, bytes.size - IV_BYTES), Charsets.UTF_8)
        } catch (e: GeneralSecurityException) {
            Timber.w("Password decryption failed (%s)", e.javaClass.simpleName)
            null
        } catch (e: IllegalArgumentException) {
            Timber.w("Stored password is malformed (%s)", e.javaClass.simpleName)
            null
        }
    }

    /**
     * Encrypts every password still stored as plain text. Safe to run on every start: values
     * that are already encrypted are skipped.
     */
    fun encryptLegacyRows(db: SupportSQLiteDatabase) {
        val plain = mutableListOf<Pair<Int, String>>()
        db.query("SELECT id, password FROM ServerSetting").use { cursor ->
            while (cursor.moveToNext()) {
                val password = cursor.getString(1).orEmpty()
                if (password.isNotEmpty() && !isEncrypted(password)) {
                    plain += cursor.getInt(0) to password
                }
            }
        }
        plain.forEach { (id, password) ->
            val encrypted = encrypt(password)
            if (encrypted != password) {
                db.execSQL(
                    "UPDATE ServerSetting SET password = ? WHERE id = ?",
                    arrayOf<Any>(encrypted, id)
                )
            }
        }
    }
}

private fun keystoreKey(): SecretKey {
    val store = KeyStore.getInstance(KEYSTORE).apply { load(null) }
    (store.getKey(KEY_ALIAS, null) as? SecretKey)?.let { return it }
    val generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, KEYSTORE)
    generator.init(
        KeyGenParameterSpec.Builder(
            KEY_ALIAS,
            KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT
        )
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
            .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
            .setKeySize(KEY_BITS)
            .build()
    )
    return generator.generateKey()
}

/**
 * The [ServerSettingDao] the app uses: passwords are encrypted on the way in and decrypted on
 * the way out, so the rest of the app only ever sees plain passwords and never the stored form.
 */
class EncryptingServerSettingDao(
    private val raw: ServerSettingDao,
    private val cipher: PasswordCipher
) : ServerSettingDao by raw {

    // Copies, so the caller's object (often the active server) keeps its plain password.
    private fun ServerSetting.sealed() = copy(password = cipher.encrypt(password))

    // A password that can't be decrypted (key lost) is flagged, so the UI asks to sign in again.
    private fun ServerSetting.opened(): ServerSetting {
        val plain = cipher.decryptOrNull(password)
        return copy(password = plain.orEmpty()).also { it.signInRequired = plain == null }
    }

    // The DAO's vararg signature needs the spread; lists here hold a handful of servers.
    @Suppress("SpreadOperator")
    override suspend fun insert(vararg serverSetting: ServerSetting) =
        raw.insert(*serverSetting.map { it.sealed() }.toTypedArray())

    @Suppress("SpreadOperator")
    override suspend fun update(vararg serverSetting: ServerSetting) =
        raw.update(*serverSetting.map { it.sealed() }.toTypedArray())

    override fun loadAllServerSettings(): LiveData<List<ServerSetting>> =
        raw.loadAllServerSettings().map { list -> list.map { it.opened() } }

    override suspend fun findById(id: Int): ServerSetting? = raw.findById(id)?.opened()

    override suspend fun findByIndex(index: Int): ServerSetting? = raw.findByIndex(index)?.opened()

    override fun getLiveServerSettingByIndex(index: Int): LiveData<ServerSetting?> =
        raw.getLiveServerSettingByIndex(index).map { it?.opened() }
}
