package vn.mocsinh.mstrans.core

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import vn.mocsinh.mstrans.core.conversation.AudioPort
import vn.mocsinh.mstrans.core.conversation.ConversationModel
import vn.mocsinh.mstrans.core.conversation.ConversationModel.State
import vn.mocsinh.mstrans.core.conversation.ConversationServices
import vn.mocsinh.mstrans.core.conversation.LiveEvent
import vn.mocsinh.mstrans.core.conversation.LiveSession
import vn.mocsinh.mstrans.core.conversation.MeetingStore
import vn.mocsinh.mstrans.core.conversation.SonioxEvent
import vn.mocsinh.mstrans.core.conversation.SonioxSession
import vn.mocsinh.mstrans.core.conversation.SpeechServices
import java.nio.file.Files
import java.util.Collections
import java.util.concurrent.TimeUnit
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

/**
 * The models the conversation asks for, against stand-ins for Soniox's and OpenAI's servers (no network, no key):
 * Soniox's stt-rt-v6 first and stt-rt-v5 when v6 is refused (Soniox retires v5 on 15/12/2026), and Dịch liền
 * asking for what was said written down too (gpt-realtime-whisper), so GPT translates each caption again.
 */
class ConversationModelsTest {
    /** Soniox's side: answers a model it knows with a word, refuses the others as Soniox does (400, then closed). */
    private class SonioxStand(private val refused: Set<String>) : WebSocketListener() {
        val asked: MutableList<String> = Collections.synchronizedList(ArrayList())

        override fun onMessage(webSocket: WebSocket, text: String) {
            if (text.isEmpty()) return
            val model = Json.parseToJsonElement(text).jsonObject["model"]?.jsonPrimitive?.content ?: return
            asked.add(model)
            if (model in refused) {
                webSocket.send("""{"error_code":400,"error_message":"Invalid model: '$model' is not a supported model."}""")
                webSocket.close(1000, null)
            } else {
                webSocket.send("""{"tokens":[{"text":"你好","is_final":true,"language":"zh","translation_status":"original"}]}""")
            }
        }
    }

    /** What a Soniox session told the app, as it talks to `stand`. */
    private fun soniox(refused: Set<String>, check: suspend (SonioxStand, List<SonioxEvent>, SonioxSession) -> Unit) = runBlocking {
        val server = MockWebServer()
        val stand = SonioxStand(refused)
        repeat(3) { server.enqueue(MockResponse().withWebSocketUpgrade(stand)) }
        server.start()
        // The session's own work (its keepalive, its late close) ends with the test.
        val scope = CoroutineScope(coroutineContext + Job())
        val events = Collections.synchronizedList(ArrayList<SonioxEvent>())
        val session = SonioxSession("soniox-test", "vi", listOf("zh", "vi"), "báo giá = 报价", scope,
            url = server.url("/").toString().replaceFirst("http", "ws"))
        session.onEvent = { events.add(it) }
        try {
            session.open()
            check(stand, events, session)
        } finally {
            scope.cancel()
            server.shutdown()
        }
    }

    private suspend fun waitFor(what: String, timeout: Long = 5_000, ok: () -> Boolean) {
        try {
            withTimeout(timeout) { while (!ok()) delay(10) }
        } catch (e: Exception) {
            throw AssertionError("waited for: $what", e)
        }
    }

    @Test
    fun sonioxAsksForV6() = soniox(refused = emptySet()) { stand, events, session ->
        waitFor("Soniox's words") { events.any { it is SonioxEvent.Tokens } }
        assertEquals(listOf("stt-rt-v6"), stand.asked.toList(), "v6, once")
        assertTrue(session.isOpen && events.none { it is SonioxEvent.Failed }, "no error: $events")
    }

    @Test
    fun sonioxFallsBackToV5WhenV6IsRefused() = soniox(refused = setOf("stt-rt-v6")) { stand, events, session ->
        waitFor("Soniox's words, from v5") { events.any { it is SonioxEvent.Tokens } }
        assertEquals(listOf("stt-rt-v6", "stt-rt-v5"), stand.asked.toList(), "v6 refused, then v5")
        assertTrue(session.isOpen, "still listening")
        assertTrue(events.none { it is SonioxEvent.Failed || it == SonioxEvent.Closed }, "the user sees nothing of it: $events")
    }

    @Test
    fun sonioxRefusingBothIsTold() = soniox(refused = setOf("stt-rt-v6", "stt-rt-v5")) { stand, events, session ->
        waitFor("the refusal told") { events.any { it is SonioxEvent.Failed } && events.contains(SonioxEvent.Closed) }
        assertEquals(listOf("stt-rt-v6", "stt-rt-v5"), stand.asked.toList(), "no third try")
        val failed = events.filterIsInstance<SonioxEvent.Failed>().first()
        assertTrue(failed.code == 400 && failed.message.contains("stt-rt-v5"), "Soniox's own words: $failed")
        assertTrue(!session.isOpen, "closed")
    }

    /** OpenAI's live translation: says it is ready once the session is updated, then what was said and its translation. */
    private class LiveStand(private val said: String, private val translation: String) : WebSocketListener() {
        val updates: MutableList<JsonObject> = Collections.synchronizedList(ArrayList())
        /** The type of each message the app sent, in order. */
        val sent: MutableList<String> = Collections.synchronizedList(ArrayList())

        override fun onOpen(webSocket: WebSocket, response: Response) {
            webSocket.send("""{"type":"session.created","session":{}}""")
        }

        override fun onMessage(webSocket: WebSocket, text: String) {
            val o = Json.parseToJsonElement(text).jsonObject
            val type = o["type"]?.jsonPrimitive?.content ?: return
            sent.add(type)
            if (type != "session.update") return
            updates.add(o)
            // The language asked for decides which side this is: only the room's (into Vietnamese) is spoken to.
            val language = o["session"]!!.jsonObject["audio"]!!.jsonObject["output"]!!.jsonObject["language"]!!.jsonPrimitive.content
            webSocket.send("""{"type":"session.updated","session":{}}""")
            if (language != "vi") return
            webSocket.send(Json.encodeToString(JsonObject.serializer(), delta("session.input_transcript.delta", said)))
            webSocket.send(Json.encodeToString(JsonObject.serializer(), delta("session.output_transcript.delta", translation)))
        }

        private fun delta(type: String, text: String) = JsonObject(mapOf(
            "type" to kotlinx.serialization.json.JsonPrimitive(type), "delta" to kotlinx.serialization.json.JsonPrimitive(text)))
    }

    @Test
    fun liveSessionAsksForWhisper() = runBlocking {
        val server = MockWebServer()
        val stand = LiveStand("你好。", "Xin chào.")
        server.enqueue(MockResponse().withWebSocketUpgrade(stand))
        server.start()
        val scope = CoroutineScope(coroutineContext + Job())
        val events = Collections.synchronizedList(ArrayList<LiveEvent>())
        val session = LiveSession("sk-test", "vi", scope, server.url("/").toString().replaceFirst("http", "ws"))
        session.onEvent = { events.add(it) }
        try {
            session.open()
            waitFor("what was said and its translation") { events.size >= 3 }
            val request = server.takeRequest(1, TimeUnit.SECONDS)!!
            assertEquals("Bearer sk-test", request.getHeader("Authorization"), "the key in the header")
            assertEquals("session.update", stand.sent.first(), "the session is set up first")
            val input = stand.updates.single()["session"]!!.jsonObject["audio"]!!.jsonObject["input"]!!.jsonObject
            assertEquals("gpt-realtime-whisper", input["transcription"]!!.jsonObject["model"]!!.jsonPrimitive.content, "whisper asked for")
            assertEquals(listOf(LiveEvent.Ready, LiveEvent.Source("你好。"), LiveEvent.Target("Xin chào.")), events.toList(),
                "ready once updated (session.created is not), then the words said and their translation")
        } finally {
            scope.cancel()
            server.shutdown()
        }
    }

    private class QuietAudio : AudioPort {
        override var onSamples: ((ShortArray) -> Unit)? = null
        override var onInterruption: ((Boolean) -> Unit)? = null
        override fun start(echoCancelling: Boolean) = Unit
        override fun setEchoCancelling(on: Boolean) = Unit
        override fun stop() = Unit
        override fun onAudioThread(block: () -> Unit) = block()
        override fun play(pcm: ByteArray, done: () -> Unit) = done()
        override val backlog: Double = 0.0
        override fun setRate(rate: Float) = Unit
        override fun stopPlayback() = Unit
        override fun playAlone(pcm: ByteArray, done: () -> Unit) = done()
        override fun stopAlone() = Unit
    }

    /** The bug the Windows app found: a Dịch liền caption had no words of its own, so GPT never translated it again. */
    @Test
    fun liveCaptionIsTranslatedAgainByGpt() = runBlocking {
        val server = MockWebServer()
        val stand = LiveStand("这个价格可以吗？", "Giá này được không?")
        repeat(4) { server.enqueue(MockResponse().withWebSocketUpgrade(stand)) }
        server.start()
        val settings = Settings(MemoryStore()).apply { apiKey = "sk-test" }
        val audio = QuietAudio()
        val asked = Collections.synchronizedList(ArrayList<String>())
        val services = ConversationServices(
            transcribe = { _, _, _ -> SpeechServices.Transcript("", null) },
            translate = { _, text, target, _, _, _ ->
                asked.add(text)
                Translation("[${target.code}] $text", null, target)
            },
            speak = { _, _, _, _, _ -> ByteArray(4_800) },
            warmUp = {},
        )
        val model = ConversationModel(settings, MemoryStore(), audio, MeetingStore(Files.createTempDirectory("meetings").toFile()), this, services)
        model.engine = ConversationModel.Engine.LIVE
        model.readAloud = false
        model.partnerCode = "zh"
        model.liveUrl = server.url("/").toString().replaceFirst("http", "ws")
        try {
            model.start()
            assertTrue(model.running, "listening")
            waitFor("both sessions set up") { stand.updates.size == 2 }
            assertTrue(stand.updates.all {
                it["session"]!!.jsonObject["audio"]!!.jsonObject["input"]!!.jsonObject["transcription"]!!.jsonObject["model"]!!
                    .jsonPrimitive.content == "gpt-realtime-whisper"
            }, "both directions ask for whisper")
            waitFor("the caption with its own words") { model.entries.any { it.text == "这个价格可以吗？" } }
            // A quiet room after the full stop: the caption ends (checked as each piece of sound comes).
            waitFor("GPT's translation of the caption", timeout = 8_000) {
                audio.onSamples?.invoke(ShortArray(2_400))
                model.entries.any { it.state == State.Done && it.translation == "[vi] 这个价格可以吗？" }
            }
            assertEquals(listOf("这个价格可以吗？"), asked.toList(), "the words heard went to GPT")
        } finally {
            model.stop()
            server.shutdown()
        }
    }
}
