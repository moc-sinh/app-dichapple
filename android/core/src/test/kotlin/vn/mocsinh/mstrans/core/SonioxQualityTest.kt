package vn.mocsinh.mstrans.core

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonObject
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import vn.mocsinh.mstrans.core.conversation.MyVoiceFilter
import vn.mocsinh.mstrans.core.conversation.SonioxEvent
import vn.mocsinh.mstrans.core.conversation.SonioxSession
import vn.mocsinh.mstrans.core.conversation.SonioxToken
import vn.mocsinh.mstrans.core.conversation.SonioxTranscript
import java.util.Collections
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class SonioxQualityTest {
    private fun original(text: String, speaker: String, language: String, end: Int) =
        SonioxToken(text, true, false, language, speaker, end - 500, end)
    private fun translated(text: String, speaker: String, language: String, final: Boolean = true) =
        SonioxToken(text, final, true, "vi", speaker, sourceLanguage = language)

    @Test fun fourSpeakersKeepSeparateTurnsAndLateTranslationsFollowTheirMetadata() {
        val transcript = SonioxTranscript("vi").apply { splits = true }
        val done = ArrayList<SonioxTranscript.Sentence>()
        val speakers = listOf("1", "2", "3", "4")
        val languages = listOf("en", "zh", "en", "zh")
        val originals = listOf("We can ship on Friday.", "这个价格还没有确定。", "Please confirm the quantity.", "我们下周一再确认。")
        for (i in speakers.indices) done += transcript.take(listOf(original(originals[i], speakers[i], languages[i], (i + 1) * 1000)))
        assertEquals(listOf("1", "2", "3"), done.map { it.speaker })
        assertEquals("4", transcript.current.speaker)
        // Speaker one's translation is late: speaker four must never receive it.
        transcript.take(listOf(translated("Chúng tôi có thể gửi vào thứ Sáu.", "1", "en")))
        assertEquals("", transcript.current.translation)
        assertEquals("Chúng tôi có thể gửi vào thứ Sáu.", transcript.previews.single { it.speaker == "1" }.translation)
        transcript.take(listOf(translated("Chúng tôi sẽ xác nhận lại vào thứ Hai tuần sau.", "4", "zh")))
        assertEquals("Chúng tôi sẽ xác nhận lại vào thứ Hai tuần sau.", transcript.current.translation)
        assertEquals(originals, done.map { it.text } + transcript.current.text)
    }

    @Test fun currentOriginalWinsOverOlderTurnsByTheSameSpeaker() {
        val transcript = SonioxTranscript("vi").apply { splits = true }
        for (i in 0 until 28) {
            val speaker = (i % 4 + 1).toString()
            val language = if (i % 2 == 0) "en" else "zh"
            val source = if (language == "en") "Please confirm number $i." else "请确认第${i}个。"
            transcript.take(listOf(original(source, speaker, language, (i + 1) * 1000),
                translated("Bản dịch lượt $i.", speaker, language)))
            assertEquals("Bản dịch lượt $i.", transcript.current.translation, "turn $i speaker $speaker")
            assertTrue(transcript.previews.size <= 16)
        }
    }

    @Test fun provisionalTranslationsRetractAndPongDoesNotRetractThem() {
        val transcript = SonioxTranscript("vi").apply { splits = true }
        transcript.take(listOf(original("The price is not final.", "1", "en", 1000)))
        transcript.take(listOf(translated("Giá đã chốt", "1", "en", final = false)))
        assertEquals("Giá đã chốt", transcript.current.translation)
        val events = SonioxEvent.parse("""{"type":"pong","id":7}""")
        assertTrue(events.isEmpty())
        assertEquals("Giá đã chốt", transcript.current.translation)
        transcript.take(emptyList())
        assertEquals("", transcript.current.translation)
        transcript.take(listOf(translated("Giá chưa chốt.", "1", "en")))
        assertEquals("Giá chưa chốt.", transcript.current.translation)
    }

    @Test fun aLateProvisionalChunkOnAnOlderSpeakerRetractsCleanly() {
        val transcript = SonioxTranscript("vi").apply { splits = true }
        transcript.take(listOf(original("This is not final.", "1", "en", 1000)))
        transcript.take(listOf(original("请再确认。", "2", "zh", 2000)))
        transcript.take(listOf(translated("Đã chốt", "1", "en", final = false)))
        assertEquals("Đã chốt", transcript.previews.single { it.speaker == "1" }.translation)
        transcript.take(emptyList())
        assertEquals("", transcript.previews.single { it.speaker == "1" }.translation)
        assertEquals("", transcript.current.translation)
    }

    @Test fun conflictingTranslationWithMultiplePossibleTurnsIsNotAssignedToCurrentSpeaker() {
        val transcript = SonioxTranscript("vi").apply { splits = true }
        for ((i, speaker) in listOf("1", "2", "1", "3").withIndex()) {
            transcript.take(listOf(original("This is turn number ${i + 1}.", speaker, "en", (i + 1) * 1000)))
        }
        transcript.take(listOf(translated("Chưa rõ thuộc lượt nào.", "1", "en")))
        assertEquals("", transcript.current.translation)
        assertTrue(transcript.previews.all { it.translation.isEmpty() })
    }

    @Test fun delayedTranslationsUseTheirSpeakersOwnVoiceDecision() {
        val filter = MyVoiceFilter()
        filter.filter(listOf(original("We can confirm the price.", "1", "en", 1000)), 0.0)
        filter.began(10.0)
        val own = original("Anh gửi giúp em báo giá nhé", "2", "vi", 11000)
        val partnersLate = translated("Chúng tôi có thể xác nhận giá.", "1", "en")
        assertEquals(listOf(partnersLate), filter.filter(listOf(own, partnersLate), 0.0))
        val partner = original("Please wait a moment.", "1", "en", 12000)
        val ownLate = translated("Please send me the quote.", "2", "vi")
        assertEquals(listOf(partner), filter.filter(listOf(partner, ownLate), 0.0))
        filter.newSession()
        assertEquals(listOf(partnersLate), filter.filter(listOf(partnersLate), 0.0), "old speaker decisions cannot cross sessions")
    }

    @Test fun gracefulStopUsesEmptyTextAndWaitsForLateFinalTokens() = runBlocking {
        val server = MockWebServer()
        val scope = CoroutineScope(coroutineContext + Job())
        val received = Collections.synchronizedList(ArrayList<String>())
        val events = Collections.synchronizedList(ArrayList<SonioxEvent>())
        val stand = object : WebSocketListener() {
            override fun onMessage(webSocket: WebSocket, text: String) {
                received.add(text)
                if (text.isNotEmpty()) return
                scope.launch {
                    delay(2200) // The old two-second drain discarded these words.
                    webSocket.send("""{"tokens":[{"text":"最后确认。","is_final":true,"language":"zh","speaker":"4","translation_status":"original"},{"text":"Xác nhận lần cuối.","is_final":true,"language":"vi","source_language":"zh","speaker":"4","translation_status":"translation"}],"finished":true}""")
                }
            }
            override fun onClosing(webSocket: WebSocket, code: Int, reason: String) { webSocket.close(code, reason) }
        }
        server.enqueue(MockResponse().withWebSocketUpgrade(stand))
        server.start()
        val session = SonioxSession("test-key", "vi", listOf("vi", "en", "zh"), "", scope, speakers = true,
            url = server.url("/").toString().replaceFirst("http", "ws"))
        session.onEvent = { events.add(it) }
        try {
            session.open()
            withTimeout(5000) { while (received.isEmpty()) delay(10) }
            assertEquals("Bearer test-key", server.takeRequest().getHeader("Authorization"))
            assertFalse(Json.parseToJsonElement(received.first()).jsonObject.containsKey("api_key"))
            session.finish()
            withTimeout(6000) { while (SonioxEvent.Finished !in events) delay(10) }
            assertEquals(1, received.count { it.isEmpty() })
            val tokens = events.filterIsInstance<SonioxEvent.Tokens>().flatMap { it.tokens }
            assertEquals(listOf("最后确认。", "Xác nhận lần cuối."), tokens.map { it.text })
            assertEquals("zh", tokens.last().sourceLanguage)
            assertFalse(events.any { it is SonioxEvent.Failed })
        } finally {
            session.close()
            scope.cancel()
            server.shutdown()
        }
    }
}
