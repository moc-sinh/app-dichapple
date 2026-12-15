package vn.mocsinh.mstrans.core

import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.put
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import javax.crypto.SecretKeyFactory
import javax.crypto.spec.PBEKeySpec
import java.io.IOException
import java.security.SecureRandom
import java.util.Base64
import java.util.UUID

/**
 * The owner's approval (server/MSTransAccess.gs, in the owner's Google Sheet). With its address
 * built in, MSTrans works on a phone only once the owner has approved it, and stops when he takes
 * it back. Without one (`url` empty), nothing is asked: the app works as before.
 *
 * The phone asks with a name and an email; a 6-digit code sent to that email proves it is the
 * asker's own; then the owner approves or refuses from his email or the Sheet. The answer is asked
 * for again whenever the app opens (and now and then from the keyboard): approved, MSTrans works
 * on for the days the owner set without asking (no network, the server out of reach); revoked,
 * refused or removed from the Sheet, it stops at once and the keys the owner handed out are wiped.
 *
 * The phone is known by a random id and a secret made here, never shown: the server keeps only the
 * secret's hash, so its address alone is not enough to pass for an approved phone.
 */
class Access(
    private val store: KeyValueStore,
    val url: String,
    private val clock: () -> Long = System::currentTimeMillis,
    private val client: OkHttpClient = Http.client,
) {
    enum class State(val wire: String) {
        /** Never asked, or forgotten by the server (the owner deleted the row). */
        NONE("none"),
        /** The code is on its way to the email. */
        VERIFY("verify"),
        /** The email is confirmed; the owner has not decided yet. */
        PENDING("pending"),
        APPROVED("approved"),
        REJECTED("rejected"),
        REVOKED("revoked"),
    }

    object Key {
        const val DEVICE = "accessDevice"
        const val SECRET = "accessSecret"
        const val STATE = "accessState"
        const val NAME = "accessName"
        const val EMAIL = "accessEmail"
        /** Until when an approval holds without asking again (milliseconds). */
        const val UNTIL = "accessUntil"
        /** When the server last answered. */
        const val CHECKED = "accessChecked"
    }

    /** What the server answered: the phone's state, or why there is no answer. */
    sealed interface Answer {
        data class Ok(val state: State) : Answer
        data class Failed(val message: String) : Answer
    }

    val configured: Boolean get() = url.isNotBlank()

    val state: State get() = State.entries.firstOrNull { it.wire == store.get(Key.STATE) } ?: State.NONE
    val name: String get() = store.get(Key.NAME).orEmpty()
    val email: String get() = store.get(Key.EMAIL).orEmpty()
    private val until: Long get() = store.get(Key.UNTIL)?.toLongOrNull() ?: 0L
    private val checked: Long get() = store.get(Key.CHECKED)?.toLongOrNull() ?: 0L

    /**
     * MSTrans may be used: no access address built in, or approved and confirmed within its days. A
     * clock set back before the last answer does not stretch them (a few minutes are let through: a
     * clock corrected by the network).
     */
    val active: Boolean get() = !configured || (state == State.APPROVED && clock() in (checked - CLOCK_SLACK_MS)..<until)

    /** Approved, but not confirmed for too long (no network): one answer from the server is enough. */
    val expired: Boolean get() = configured && state == State.APPROVED && !active

    /** The last answer is older than `maxAgeMs` (or there is none): time to ask again. */
    fun due(maxAgeMs: Long): Boolean = configured && clock() - checked !in 0..<maxAgeMs

    suspend fun admin(code: String, platform: String, app: String): Answer {
        if (!Regex("[0-9]{7}").matches(code)) return Answer.Failed("Nhập đủ 7 số.")
        val proof = withContext(Dispatchers.Default) {
            val spec = PBEKeySpec(code.toCharArray(), "MSTrans.admin.v1".toByteArray(), 210_000, 256)
            try {
                SecretKeyFactory.getInstance("PBKDF2WithHmacSHA256").generateSecret(spec).encoded
                    .joinToString("") { "%02x".format(it) }
            } finally { spec.clearPassword() }
        }
        val (device, secret) = identity()
        return call(buildJsonObject {
            put("action", "admin")
            put("device", device)
            put("secret", secret)
            put("proof", proof)
            put("platform", platform)
            put("app", app)
        })
    }

    /** Asks for access: a code goes to `email`. Asked again, a new code goes. */
    suspend fun request(name: String, email: String, platform: String, app: String): Answer {
        val (device, secret) = identity()
        val answer = call(buildJsonObject {
            put("action", "request")
            put("device", device)
            put("secret", secret)
            put("name", name.trim())
            put("email", email.trim())
            put("platform", platform)
            put("app", app)
        })
        if (answer is Answer.Ok) {
            store.set(Key.NAME, name.trim())
            store.set(Key.EMAIL, email.trim().lowercase())
        }
        return answer
    }

    /** The code from the email. */
    suspend fun verify(code: String): Answer {
        if (store.get(Key.DEVICE) == null) return Answer.Ok(State.NONE)
        val (device, secret) = identity()
        return call(buildJsonObject {
            put("action", "verify")
            put("device", device)
            put("secret", secret)
            put("code", code.filter { it.isDigit() })
        })
    }

    /** Asks whether this phone may still be used. Without an answer, what was known stays. */
    suspend fun refresh(app: String): Answer {
        if (!configured || store.get(Key.DEVICE) == null) return Answer.Ok(state)
        val (device, secret) = identity()
        return call(buildJsonObject {
            put("action", "status")
            put("device", device)
            put("secret", secret)
            put("app", app)
        })
    }

    /** Back to the start: a new request (another email), the approval and the owner's keys gone. */
    fun reset() {
        set(State.NONE)
        store.set(Key.UNTIL, null)
    }

    private fun identity(): Pair<String, String> {
        val device = store.get(Key.DEVICE) ?: UUID.randomUUID().toString().also { store.set(Key.DEVICE, it) }
        val secret = store.get(Key.SECRET) ?: ByteArray(32).also { SecureRandom().nextBytes(it) }
            .let { Base64.getUrlEncoder().withoutPadding().encodeToString(it) }
            .also { store.set(Key.SECRET, it) }
        return device to secret
    }

    private suspend fun call(body: JsonObject): Answer {
        if (!configured) return Answer.Failed("Bản MSTrans này chưa có máy chủ cấp quyền.")
        val request = Request.Builder()
            .url(url)
            .post(body.toString().toRequestBody("application/json".toMediaType()))
            .build()
        val generation = synchronized(store) { approvalGeneration }
        // Apps Script answers a POST by sending the app to the answer's address (a redirect, followed).
        val (status, text) = try {
            client.newCall(request).text()
        } catch (e: IOException) {
            return Answer.Failed("Không kết nối được máy chủ cấp quyền. Kiểm tra mạng rồi thử lại.")
        }
        val json = parseObject(text)
        if (status != 200 || json == null) {
            // A sign-in page instead of the answer: the web app is not open to anyone.
            return Answer.Failed(
                if (status == 200 || status == 401 || status == 403) "Máy chủ cấp quyền chưa mở cho mọi người dùng. Báo chủ app kiểm tra."
                else "Máy chủ cấp quyền đang lỗi ($status). Thử lại sau.",
            )
        }
        synchronized(store) {
            if (body["action"].str() == "status" && generation != approvalGeneration) return Answer.Ok(state)
            if (body["action"].str() == "admin" && json["ok"].bool() == true && json["status"].str() == "approved") {
                approvalGeneration++
            }
            return applyReply(json)
        }
    }

    private fun applyReply(json: JsonObject): Answer {
        if (json["ok"].bool() != true) {
            val error = json["error"].str().orEmpty()
            if (error == "not_yours") {
                // Another phone's id (a copy of this one's data): this one asks anew under its own.
                store.set(Key.DEVICE, null)
                store.set(Key.SECRET, null)
                reset()
            }
            val left = (json["left"] as? JsonPrimitive)?.intOrNull
            return Answer.Failed(message(error, left))
        }
        val state = State.entries.firstOrNull { it.wire == json["status"].str() } ?: State.NONE
        set(state, json)
        return Answer.Ok(state)
    }

    private fun set(state: State, json: JsonObject? = null) {
        store.set(Key.STATE, state.wire)
        json?.get("name").str()?.takeIf { it.isNotEmpty() }?.let { store.set(Key.NAME, it) }
        json?.get("email").str()?.takeIf { it.isNotEmpty() }?.let { store.set(Key.EMAIL, it) }
        val now = clock()
        if (json != null) store.set(Key.CHECKED, now.toString())
        if (state == State.APPROVED && json != null) {
            val days = ((json["leaseDays"] as? JsonPrimitive)?.intOrNull ?: 3).coerceIn(1, 30)
            store.set(Key.UNTIL, (now + days * DAY_MS).toString())
            val keys = json["keys"].obj()
            store.set(Settings.Key.OWNER_API_KEY, keys?.get("openai").str()?.trim()?.ifEmpty { null })
            store.set(Settings.Key.OWNER_SONIOX_KEY, keys?.get("soniox").str()?.trim()?.ifEmpty { null })
            store.set(Settings.Key.OWNER_GOOGLE_KEY, keys?.get("google").str()?.trim()?.ifEmpty { null })
        } else if (state != State.APPROVED) {
            store.set(Key.UNTIL, null)
            store.set(Settings.Key.OWNER_API_KEY, null)
            store.set(Settings.Key.OWNER_SONIOX_KEY, null)
            store.set(Settings.Key.OWNER_GOOGLE_KEY, null)
        }
    }

    companion object {
        // Every access check in the app and keyboard shares the same store.
        private var approvalGeneration = 0L
        const val DAY_MS = 24L * 60 * 60 * 1000
        private const val CLOCK_SLACK_MS = 10L * 60 * 1000

        fun message(error: String, left: Int? = null): String = when (error) {
            "admin_wrong" -> "Mã quản trị chưa đúng."
            "admin_wait" -> "Đã thử quá nhiều lần. Thử lại sau 15 phút đến một giờ."
            "admin_disabled" -> "Chưa bật mã quản trị."
            "admin_revoked" -> "Máy này đã bị từ chối hoặc thu hồi quyền."
            "bad_email" -> "Email chưa đúng. Kiểm tra lại."
            "bad_name" -> "Nhập tên của bạn."
            "too_many" -> "Đã xin quá nhiều lần. Thử lại sau một giờ."
            "busy" -> "Hôm nay máy chủ đã gửi quá nhiều email. Thử lại ngày mai."
            "wrong_code" -> if (left != null && left > 0) "Mã chưa đúng. Còn $left lần nhập." else "Mã chưa đúng."
            "too_many_tries" -> "Nhập sai mã quá nhiều lần. Bấm Gửi lại mã."
            "code_expired" -> "Mã đã hết hạn. Bấm Gửi lại mã."
            "not_yours" -> "Điện thoại này cần xin quyền lại từ đầu."
            "bad_request" -> "App gửi yêu cầu chưa đúng. Cập nhật MSTrans rồi thử lại."
            else -> "Máy chủ cấp quyền đang lỗi. Thử lại sau."
        }
    }
}
