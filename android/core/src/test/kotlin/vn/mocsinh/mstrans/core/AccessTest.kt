package vn.mocsinh.mstrans.core

import kotlinx.coroutines.runBlocking
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** The owner's approval against a scripted Apps Script: each answer comes, as there, after a redirect. */
class AccessTest {
    private var now = 1_800_000_000_000L
    private val store = MemoryStore()
    private val settings = Settings(store)
    private val server = MockWebServer()

    /** As Apps Script answers a POST: a redirect, then the answer at the other address. */
    private fun answer(json: String) {
        server.enqueue(MockResponse().setResponseCode(302).setHeader("Location", server.url("/echo").toString()))
        server.enqueue(MockResponse().setHeader("Content-Type", "application/json").setBody(json))
    }

    private fun access() = Access(store, server.url("/macros/s/TEST/exec").toString(), { now })

    /** The JSON the app sent, and the redirect followed with a GET. */
    private fun sent(): kotlinx.serialization.json.JsonObject {
        val post = server.takeRequest()
        assertEquals("POST", post.method)
        assertEquals("GET", server.takeRequest().method)
        return parseObject(post.body.readUtf8())!!
    }

    @Test
    fun directApprovalIsServerVerifiedAndRevocable() = runBlocking {
        server.start()
        val access = access()
        assertTrue(access.admin("123456", "Android", "1") is Access.Answer.Failed)
        assertEquals(0, server.requestCount)
        answer("""{"ok":false,"error":"admin_wrong"}""")
        assertTrue(access.admin("0123456", "Android", "1") is Access.Answer.Failed)
        val body = sent()
        assertEquals("admin", body["action"]!!.jsonPrimitive.content)
        assertEquals("225a635120a4770a718c40d429e437f37e9c0366f37a73048f6d6c1567724a6a", body["proof"]!!.jsonPrimitive.content)
        assertFalse(body.toString().contains("0123456"))
        assertFalse(access.active)
        answer("""{"ok":true,"status":"approved","keys":{"soniox":"local-test"}}""")
        assertEquals(Access.Answer.Ok(Access.State.APPROVED), access.admin("0123456", "Android", "1"))
        assertTrue(access.active)
        assertEquals("local-test", settings.sonioxKey)
        answer("""{"ok":true,"status":"revoked"}""")
        access.refresh("1")
        assertFalse(access.active)
        assertNull(settings.sonioxKey)
        server.shutdown()
    }

    @Test
    fun emailCompletionOnlyExtendsTheCurrentPrefix() {
        assertEquals("ter@gmail.com", LocalEmail.suffix("Peter@gmail.com", "pe", "", false))
        assertEquals("Peter@gmail.com", LocalEmail.suffix("Peter@gmail.com", "", "", false))
        assertNull(LocalEmail.suffix("Peter@gmail.com", "other", "", false))
        assertNull(LocalEmail.suffix("Peter@gmail.com", "P", "r", false))
        assertNull(LocalEmail.suffix("Peter@gmail.com", "P", "", true))
        assertNull(LocalEmail.suffix("Peter@gmail.com", null, "", false))
        assertNull(LocalEmail.suffix("Peter@gmail.com", "P", null, false))
    }

    @Test
    fun withoutAnAddressNothingIsAsked() = runBlocking {
        val access = Access(store, "", { now })
        assertFalse(access.configured)
        assertTrue(access.active, "works as before")
        assertFalse(access.due(0))
        assertEquals(Access.Answer.Ok(Access.State.NONE), access.refresh("1.8.0"))
    }

    @Test
    fun askedVerifiedApprovedRevoked() = runBlocking {
        server.start()
        val access = access()
        assertTrue(access.configured)
        assertFalse(access.active, "not before the owner approves")
        assertEquals(Access.Answer.Ok(Access.State.NONE), access.refresh("1.8.0"), "never asked: nothing to ask the server")
        assertEquals(0, server.requestCount)

        answer("""{"ok":true,"status":"verify","email":"lan@gmail.com"}""")
        assertEquals(Access.Answer.Ok(Access.State.VERIFY), access.request(" Lan ", " Lan@Gmail.com ", "Android 15 · Pixel 8", "1.8.0"))
        val asked = sent()
        assertEquals("request", asked["action"].str())
        assertEquals("Lan", asked["name"].str())
        assertEquals("Lan@Gmail.com", asked["email"].str())
        assertEquals("Android 15 · Pixel 8", asked["platform"].str())
        val device = asked["device"].str()!!
        val secret = asked["secret"].str()!!
        assertTrue(Regex("[0-9a-f-]{36}").matches(device), device)
        assertTrue(Regex("[A-Za-z0-9_-]{43}").matches(secret), secret)
        assertEquals(Access.State.VERIFY, access.state)
        assertEquals("lan@gmail.com", access.email)

        answer("""{"ok":false,"error":"wrong_code","left":4}""")
        assertEquals(Access.Answer.Failed("Mã chưa đúng. Còn 4 lần nhập."), access.verify("123 456"))
        assertEquals("123456", sent()["code"].str(), "digits only")
        assertEquals(Access.State.VERIFY, access.state, "a wrong code changes nothing")

        answer("""{"ok":true,"status":"pending","name":"Lan","email":"lan@gmail.com"}""")
        assertEquals(Access.Answer.Ok(Access.State.PENDING), access.verify("654321"))
        val verified = sent()
        assertEquals(device, verified["device"].str(), "the same phone")
        assertEquals(secret, verified["secret"].str())
        assertFalse(access.active)

        answer("""{"ok":true,"status":"approved","name":"Lan Nguyễn","email":"lan@gmail.com","leaseDays":3,
            "keys":{"openai":" sk-owner ","soniox":"","google":"g-owner"}}""")
        assertEquals(Access.Answer.Ok(Access.State.APPROVED), access.refresh("1.8.0"))
        val status = sent()
        assertEquals("status", status["action"].str())
        assertEquals("1.8.0", status["app"].str())
        assertTrue(access.active)
        assertEquals("Lan Nguyễn", access.name)
        assertEquals("sk-owner", settings.apiKey, "the owner's key is used")
        assertNull(settings.ownApiKey, "but it is not the user's own")
        assertTrue(settings.hasOwnerApiKey && !settings.hasOwnerSonioxKey && settings.hasOwnerGoogleKey)
        assertNull(settings.sonioxKey)
        settings.apiKey = "sk-mine"
        assertEquals("sk-mine", settings.apiKey, "the user's own key comes first")
        settings.apiKey = null

        // Three days without an answer: locked until the server answers again.
        assertFalse(access.due(60_000))
        now += 2 * Access.DAY_MS
        assertTrue(access.active && access.due(60_000))
        now += Access.DAY_MS
        assertFalse(access.active, "three days without an answer")
        assertTrue(access.expired)
        server.enqueue(MockResponse().setResponseCode(500).setBody("oops"))
        assertTrue((access.refresh("1.8.0") as Access.Answer.Failed).message.contains("500"))
        server.takeRequest()
        assertFalse(access.active, "still locked")
        assertEquals("sk-owner", settings.apiKey, "kept until the server says otherwise")
        answer("""{"ok":true,"status":"approved","leaseDays":7,"keys":{"openai":"sk-owner"}}""")
        access.refresh("1.8.0")
        sent()
        assertTrue(access.active)
        now += 6 * Access.DAY_MS
        assertTrue(access.active, "the owner's seven days")
        // A clock set back before the last answer does not stretch them.
        now -= 7 * Access.DAY_MS
        assertFalse(access.active, "clock set back")
        now += 7 * Access.DAY_MS

        answer("""{"ok":true,"status":"revoked","name":"Lan Nguyễn","email":"lan@gmail.com"}""")
        assertEquals(Access.Answer.Ok(Access.State.REVOKED), access.refresh("1.8.0"))
        sent()
        assertFalse(access.active, "revoked")
        assertNull(settings.apiKey, "the owner's key is wiped")
        assertFalse(settings.hasOwnerGoogleKey)

        // Asked again: the same phone.
        answer("""{"ok":true,"status":"verify","email":"lan@gmail.com"}""")
        access.request("Lan", "lan@gmail.com", "Android", "1.8.0")
        assertEquals(device, sent()["device"].str())

        // The owner deleted the row: back to the start.
        answer("""{"ok":true,"status":"unknown"}""")
        assertEquals(Access.Answer.Ok(Access.State.NONE), access.refresh("1.8.0"))
        sent()
        assertEquals(Access.State.NONE, access.state)
        server.shutdown()
    }

    @Test
    fun anotherPhonesIdIsLetGo() = runBlocking {
        server.start()
        val access = access()
        answer("""{"ok":true,"status":"verify","email":"a@b.co"}""")
        access.request("A", "a@b.co", "Android", "1.8.0")
        val first = sent()["device"].str()
        answer("""{"ok":false,"error":"not_yours"}""")
        assertEquals(Access.Answer.Failed("Điện thoại này cần xin quyền lại từ đầu."), access.refresh("1.8.0"))
        sent()
        assertEquals(Access.State.NONE, access.state)
        answer("""{"ok":true,"status":"verify","email":"a@b.co"}""")
        access.request("A", "a@b.co", "Android", "1.8.0")
        assertNotEquals(first, sent()["device"].str(), "a new id")
        server.shutdown()
    }

    @Test
    fun whatGoesWrongIsSaidInVietnamese() = runBlocking {
        server.start()
        val access = access()
        // A web app not open to anyone answers with Google's sign-in page.
        server.enqueue(MockResponse().setBody("<!DOCTYPE html><html>Sign in</html>"))
        assertTrue((access.request("A", "a@b.co", "Android", "1.8.0") as Access.Answer.Failed).message.contains("chưa mở cho mọi người"))
        answer("""{"ok":false,"error":"bad_email"}""")
        assertEquals(Access.Answer.Failed("Email chưa đúng. Kiểm tra lại."), access.request("A", "a@", "Android", "1.8.0"))
        assertEquals(Access.State.NONE, access.state)
        answer("""{"ok":false,"error":"too_many_tries"}""")
        assertTrue((access.verify("1") as Access.Answer.Failed).message.contains("Gửi lại mã"))
        answer("""{"ok":false,"error":"server"}""")
        assertTrue((access.refresh("1.8.0") as Access.Answer.Failed).message.contains("đang lỗi"))
        server.shutdown()
        assertTrue((access.refresh("1.8.0") as Access.Answer.Failed).message.contains("Không kết nối được"))
        val json = parseObject("""{"leaseDays":null}""")!!
        assertEquals(null, json["leaseDays"]?.jsonPrimitive?.content?.toIntOrNull())
        assertTrue(json.jsonObject.isNotEmpty())
    }
}
