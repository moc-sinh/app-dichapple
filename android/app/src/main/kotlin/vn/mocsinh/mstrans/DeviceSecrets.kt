package vn.mocsinh.mstrans

import android.content.SharedPreferences
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import vn.mocsinh.mstrans.core.Access
import vn.mocsinh.mstrans.core.Settings
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** Only ciphertext in preferences. Neither AES key can be exported or transferred to another phone. */
class DeviceSecrets(private val prefs: SharedPreferences) {
    private val vault by lazy { KeyStore.getInstance("AndroidKeyStore").apply { load(null) } }
    private val protectedNames = setOf(
        Settings.Key.API_KEY, Settings.Key.SONIOX_KEY, Settings.Key.GOOGLE_KEY,
        Settings.Key.OWNER_API_KEY, Settings.Key.OWNER_SONIOX_KEY, Settings.Key.OWNER_GOOGLE_KEY,
        Access.Key.SECRET, "emails",
    )

    fun protects(name: String) = name in protectedNames

    @Suppress("DEPRECATION")
    private fun key(password: Boolean): SecretKey {
        val alias = if (password) "mstrans.accounts.v1" else "mstrans.settings.v1"
        (vault.getKey(alias, null) as? SecretKey)?.let { return it }
        val spec = KeyGenParameterSpec.Builder(alias, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
            .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
            .setKeySize(256)
        if (password) spec.setUserAuthenticationRequired(true).setUserAuthenticationValidityDurationSeconds(30)
        return KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore").run {
            init(spec.build())
            generateKey()
        }
    }

    private fun cipher(name: String, iv: ByteArray? = null): Cipher = Cipher.getInstance("AES/GCM/NoPadding").apply {
        val secret = key(name.startsWith("password."))
        if (iv == null) init(Cipher.ENCRYPT_MODE, secret)
        else init(Cipher.DECRYPT_MODE, secret, GCMParameterSpec(128, iv))
        updateAAD(name.toByteArray())
    }

    @Synchronized
    fun read(name: String): String? {
        val encoded = prefs.getString("sealed.$name", null)
        if (encoded == null) {
            val old = prefs.getString(name, null) ?: return null
            if (protects(name)) write(name, old) // remove the old plaintext only in the same edit
            return old
        }
        return runCatching {
            val bytes = Base64.decode(encoded, Base64.NO_WRAP)
            String(cipher(name, bytes.copyOfRange(0, 12)).doFinal(bytes, 12, bytes.size - 12), Charsets.UTF_8)
        }.getOrNull()
    }

    @Synchronized
    fun write(name: String, value: String?): Boolean = runCatching {
        val edit = prefs.edit().remove(name)
        if (value == null) edit.remove("sealed.$name") else {
            val crypt = cipher(name)
            val bytes = crypt.iv + crypt.doFinal(value.toByteArray())
            edit.putString("sealed.$name", Base64.encodeToString(bytes, Base64.NO_WRAP))
        }
        edit.commit()
    }.getOrDefault(false)

    fun migrate() { protectedNames.filter { prefs.contains(it) }.forEach { read(it) } }

    fun emails(): List<String> = read("emails")?.lines()?.filter { it.isNotBlank() }.orEmpty()

    private fun passwordName(email: String) = "password." + java.security.MessageDigest
        .getInstance("SHA-256").digest(email.toByteArray()).joinToString("") { "%02x".format(it) }

    fun password(email: String): String? = read(passwordName(email))
    fun hasPassword(email: String) = prefs.contains("sealed." + passwordName(email))

    fun save(email: String, password: String): Boolean {
        if (password.isNotEmpty() && !write(passwordName(email), password)) return false
        return write("emails", (listOf(email) + emails().filterNot { it == email }).joinToString("\n"))
    }

    fun remove(email: String) = write(passwordName(email), null) &&
        write("emails", (emails() - email).joinToString("\n"))
}
