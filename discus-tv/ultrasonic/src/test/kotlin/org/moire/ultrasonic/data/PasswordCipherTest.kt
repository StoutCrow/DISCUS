package org.moire.ultrasonic.data

import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import java.security.KeyStoreException
import javax.crypto.spec.SecretKeySpec
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class PasswordCipherTest {
    // Robolectric has no Android Keystore; a fixed test key stands in for it.
    private val cipher = PasswordCipher { SecretKeySpec(ByteArray(32) { it.toByte() }, "AES") }
    private lateinit var database: AppDatabase

    @Before
    fun setUp() {
        database = Room.inMemoryDatabaseBuilder(
            ApplicationProvider.getApplicationContext(),
            AppDatabase::class.java
        ).allowMainThreadQueries().build()
    }

    @After
    fun tearDown() = database.close()

    private fun server(password: String) = ServerSetting().apply {
        name = "Test"
        url = "http://127.0.0.1"
        userName = "user"
        this.password = password
    }

    private fun storedPasswords(): List<String> =
        database.openHelper.readableDatabase.query("SELECT password FROM ServerSetting").use {
            buildList { while (it.moveToNext()) add(it.getString(0)) }
        }

    @Test
    fun `round trip and plain text passthrough`() {
        val sealed = cipher.encrypt("secret")
        assertTrue(cipher.isEncrypted(sealed))
        assertNotEquals("secret", sealed)
        assertEquals("secret", cipher.decrypt(sealed))
        // Saved before encryption existed: read as is.
        assertEquals("legacy", cipher.decrypt("legacy"))
        assertEquals("", cipher.encrypt(""))
    }

    @Test
    fun `a value that cannot be decrypted reads as empty`() {
        assertEquals("", cipher.decrypt("ks1:not-base64!!"))
        val otherKey = PasswordCipher { SecretKeySpec(ByteArray(32), "AES") }
        assertEquals("", otherKey.decrypt(cipher.encrypt("secret")))
    }

    @Test
    fun `migration encrypts plain rows once`() = runBlocking {
        database.serverSettingDao().insert(server("plain"), server(""))
        val db = database.openHelper.writableDatabase

        cipher.encryptLegacyRows(db)
        val first = storedPasswords()
        assertTrue(first.contains(""))
        val sealed = first.single { it.isNotEmpty() }
        assertTrue(cipher.isEncrypted(sealed))
        assertEquals("plain", cipher.decrypt(sealed))

        cipher.encryptLegacyRows(db)
        assertEquals(first, storedPasswords())
    }

    @Test
    fun `the app dao stores ciphertext and hands back plain text`() = runBlocking {
        val dao = EncryptingServerSettingDao(database.serverSettingDao(), cipher)
        val setting = server("secret")
        dao.insert(setting)

        assertEquals("secret", setting.password) // the caller's object is untouched
        assertTrue(cipher.isEncrypted(storedPasswords().single()))
        val loaded = dao.findByIndex(0)!!
        assertEquals("secret", loaded.password)

        dao.update(loaded.copy(password = "changed"))
        assertEquals("changed", dao.findById(loaded.id)!!.password)
        assertTrue(cipher.isEncrypted(storedPasswords().single()))
    }

    @Test
    fun `a lost key asks the user to sign in again instead of using an empty password`() =
        runBlocking {
            val dao = EncryptingServerSettingDao(database.serverSettingDao(), cipher)
            dao.insert(server("secret"))
            val id = dao.findByIndex(0)!!.id

            // The Keystore key is gone or unreadable: every decrypt fails.
            val lostKey = PasswordCipher { throw KeyStoreException("key lost") }
            val broken = EncryptingServerSettingDao(database.serverSettingDao(), lostKey)
            val loaded = broken.findById(id)!!
            assertTrue(loaded.signInRequired)
            assertEquals("", loaded.password)

            // A working key reads it normally, and a new password clears the flag.
            assertFalse(dao.findById(id)!!.signInRequired)
            dao.update(loaded.copy(password = "fresh"))
            val signedIn = dao.findById(id)!!
            assertEquals("fresh", signedIn.password)
            assertFalse(signedIn.signInRequired)
        }
}
