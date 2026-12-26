package vn.mocsinh.mstrans.core

import kotlinx.coroutines.runBlocking
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonObject
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue
import kotlin.test.fail

class TranslatorTest {
    private fun answer(output: String, status: String = "completed") = """
        {"status":"$status","output":[{"type":"reasoning"},{"type":"message","content":[{"type":"output_text","text":${Json.encodeToString(kotlinx.serialization.json.JsonPrimitive.serializer(), kotlinx.serialization.json.JsonPrimitive(output))}}]}],
         "usage":{"input_tokens":100,"input_tokens_details":{"cached_tokens":20},"output_tokens":30}}
    """.trimIndent()

    private fun settings() = Settings(MemoryStore()).apply {
        glossary = "báo giá = 报价"
        profile = "Sales at Mộc Sinh"
        gender = 1
    }

    @Test
    fun presetsSendRealModelIdsAndKeepSeparateTotals() = runBlocking {
        val server = MockWebServer()
        val prefs = settings()
        assertEquals(TranslationModel.LUNA, prefs.model)
        server.start()
        try {
            val cases = listOf("gpt-6-luna/xhigh", "gpt-6-luna/max", "gpt-6.1-terra/medium", "gpt-6.2-sol/medium")
            for ((i, preset) in TranslationModel.entries.withIndex()) {
                prefs.model = preset
                assertEquals(preset, Settings(prefs.store).model)
                server.enqueue(MockResponse().setBody(answer("""{"translation":"我打你"}""")))
                Translator("mock", prefs.model, prefs, server.url("/v1/responses").toString())
                    .translate("Tôi đánh bạn", Language.named("zh")!!)
                val json = Json.parseToJsonElement(server.takeRequest().body.readUtf8()).jsonObject
                assertEquals(cases[i], json["model"].str() + "/" + json["reasoning"].obj()!!["effort"].str())
                assertEquals(130L, ApiTotals.read(prefs.store, preset.name).tokens)
            }
            assertEquals(4, server.requestCount)
        } finally { server.shutdown() }
    }

    @Test
    fun pricingAndContext() {
        val usage = TokenUsage.from(Json.parseToJsonElement("""{"usage":{"input_tokens":10000,"input_tokens_details":{"cached_tokens":2000,"cache_write_tokens":5000,"cache_write_tokens_details":{"ttl_30m_tokens":4000,"ttl_12h_tokens":1000}},"output_tokens":500,"output_tokens_details":{"reasoning_tokens":300}}}""").jsonObject)!!
        assertEquals(0.00132, usage.dollars(TranslationModel.LUNA), 1e-12)
        val prefs = settings()
        prefs.cacheIncoming("OK", "Được")
        assertEquals("Được", prefs.cachedIncoming("OK"))
        prefs.model = TranslationModel.MAX
        assertEquals(null, prefs.cachedIncoming("OK"))
        prefs.model = TranslationModel.LUNA
        prefs.remember(ChatLine(ChatLine.Side.ME, "Giá mới?", System.currentTimeMillis()))
        assertEquals(null, prefs.cachedIncoming("OK"))
    }

    @Test
    fun outgoingWithMeaning() = runBlocking {
        val server = MockWebServer()
        server.enqueue(MockResponse().setBody(answer("""{"translation":"您好","translation_back_vi":"Xin chào anh"}""")))
        server.start()
        val translator = Translator("sk-test", TranslationModel.SOL, settings(), server.url("/v1/responses").toString())
        val result = translator.translate("Chào anh", Language.named("zh")!!, checkMeaning = true)
        assertEquals("您好", result.text)
        assertEquals("Xin chào anh", result.meaning)
        assertEquals(TokenUsage(100, 20, 30), result.usage)

        val request = server.takeRequest()
        assertEquals("Bearer sk-test", request.getHeader("Authorization"))
        val body = request.body.readUtf8()
        // Keys sorted: the translation comes before its meaning check in the schema.
        assertTrue(body.indexOf("\"input\"") < body.indexOf("\"instructions\"") && body.indexOf("\"model\"") < body.indexOf("\"text\""), body)
        assertTrue(body.indexOf("\"translation\":") < body.indexOf("\"translation_back_vi\":"), body)
        val json = Json.parseToJsonElement(body).jsonObject
        assertEquals("\"gpt-6.2-sol\"", json["model"].toString())
        assertTrue(json["instructions"].toString().contains("Simplified Chinese"))
        assertTrue(json["instructions"].toString().contains("The user is male."))
        assertTrue(json["instructions"].toString().contains("báo giá = 报价"))
        assertTrue(json["input"].toString().contains("<message>\\nChào anh\\n</message>"))
        server.shutdown()
    }

    @Test
    fun lunaUsesHighReasoningForTextWithoutVisibleWorkingNotes() = runBlocking {
        val server = MockWebServer()
        server.enqueue(MockResponse().setBody(answer("""{"notes":"em = I; T6 = Friday","translation":"See you Friday","translation_back_vi":"Hẹn anh thứ Sáu"}""")))
        server.enqueue(MockResponse().setBody(answer("""{"translation":"Hẹn gặp anh thứ Sáu"}""")))
        server.enqueue(MockResponse().setBody(answer("""{"translation":"See you Friday","translation_back_vi":"Hẹn anh thứ Sáu"}""")))
        server.start()
        val url = server.url("/v1/responses").toString()
        val luna = Translator("k", TranslationModel.LUNA, settings(), url)
        val english = Language.named("en")!!

        val mine = luna.translate("Hẹn anh T6 nhé", english, checkMeaning = true)
        assertEquals("See you Friday", mine.text, "the notes are never the translation")
        assertEquals("Hẹn anh thứ Sáu", mine.meaning)
        val body = server.takeRequest().body.readUtf8()
        val schema = Json.parseToJsonElement(body).jsonObject["text"]!!.jsonObject["format"]!!.jsonObject["schema"]!!.jsonObject
        assertEquals("""["translation","translation_back_vi"]""", schema["required"].toString())
        assertEquals("\"xhigh\"", Json.parseToJsonElement(body).jsonObject["reasoning"]!!.jsonObject["effort"].toString())
        assertTrue(!body.contains("\"notes\""), "working notes are no longer requested")
        assertTrue(body.contains("16000"), "reasoning and translation share a sufficient output budget")

        // The partner's message into Vietnamese, and Sol: no notes.
        luna.translate("See you Friday", Language.vietnamese)
        assertTrue(!server.takeRequest().body.readUtf8().contains("\"notes\""), "no notes into Vietnamese")
        Translator("k", TranslationModel.SOL, settings(), url).translate("Hẹn anh T6 nhé", english, checkMeaning = true)
        assertTrue(!server.takeRequest().body.readUtf8().contains("\"notes\""), "no notes for Sol")
        server.shutdown()
    }

    @Test
    fun speechUsesSelectedPreset() = runBlocking {
        val server = MockWebServer()
        server.enqueue(MockResponse().setBody(answer("""{"translation":"Please send the quote."}""")))
        server.start()
        try {
            val translator = Translator("k", TranslationModel.LUNA, settings(), server.url("/v1/responses").toString())
            translator.translateSpoken("Anh gửi em báo giá nhé", Language.named("en")!!, SpokenContext())
            val body = Json.parseToJsonElement(server.takeRequest().body.readUtf8()).jsonObject
            assertEquals("\"xhigh\"", body["reasoning"]!!.jsonObject["effort"].toString())
        } finally { server.shutdown() }
    }

    @Test
    fun promptsForVietnameseChatLaoAndKhmer() {
        val english = Prompt.outgoing(Language.named("en")!!, settings())
        for (rule in listOf("thứ Sáu (thứ 6, T6) = Friday", "\"2tr5\" = 2,500,000", "chưa is \"not yet\"", "Anh gửi em báo giá nhé",
                "15/12 = 15 December", "lít or xị = 100,000", "\"chưa chốt\" is not a refusal",
                "Stay as close as possible to what the user typed", "Preserve unspecified time", "never a calque",
                "Work only from your translation", "must show that difference as it is")) {
            assertTrue(english.contains(rule), "outgoing prompt has: $rule")
        }
        val lao = Prompt.outgoing(Language.named("lo")!!, settings())
        assertTrue(lao.contains("into Lao.") && lao.contains("ອ້າຍ/ເອື້ອຍ/ນ້ອງ") && lao.contains("ordinary digits"), "Lao guidance")
        val khmer = Prompt.outgoing(Language.named("km")!!, settings())
        assertTrue(khmer.contains("into Khmer (Cambodian).") && khmer.contains("បង") && khmer.contains("ចាស"), "Khmer guidance")
        assertTrue(Prompt.outgoing(Language.named("th")!!, settings()).contains("not Thai, Lao or Khmer digits"), "Thai digits")
        assertTrue(!english.contains("Never translate word for word") && !english.contains("naturally write"),
            "close to the user's words, not a free rewrite")
        val incoming = Prompt.incoming(settings())
        assertTrue(incoming.contains("Stay as close as possible to what the partner wrote") && incoming.contains("opaque text"),
            "the partner's message: close, precise, and checked the same way")
        assertTrue(Prompt.meeting(settings()).contains("Stay as close as possible to what the speaker said"), "speech as well")
        assertTrue(incoming.contains("kíp") && incoming.contains("Phnôm Pênh"), "Lao and Khmer money and places into Vietnamese")
        assertTrue(Prompt.meeting(settings()).contains("riel"), "and in meetings")
    }

    @Test
    fun errorsInVietnamese() = runBlocking {
        val server = MockWebServer()
        server.enqueue(MockResponse().setResponseCode(429).setBody("""{"error":{"code":"insufficient_quota","message":"You exceeded"}}"""))
        server.enqueue(MockResponse().setResponseCode(401).setBody("""{"error":{"code":"invalid_api_key","message":"bad"}}"""))
        server.enqueue(MockResponse().setBody(answer("half", status = "incomplete")))
        server.enqueue(MockResponse().setBody(answer("not json")))
        server.start()
        val translator = Translator("k", TranslationModel.LUNA, settings(), server.url("/v1/responses").toString())
        suspend fun message(): String = try {
            translator.translate("x", Language.vietnamese)
            fail("no error")
        } catch (e: TranslateError) {
            e.message ?: ""
        }
        assertTrue(message().contains("hết tiền"))
        assertTrue(message().contains("API key không đúng"))
        assertTrue(message().contains("bị cắt"))
        assertTrue(message().contains("Không nhận được bản dịch"))
        server.shutdown()
    }

    @Test
    fun busyIsTriedAgain() = runBlocking {
        val server = MockWebServer()
        server.enqueue(MockResponse().setResponseCode(503))
        server.enqueue(MockResponse().setBody(answer("""{"translation":"Xin chào"}""")))
        server.start()
        val translator = Translator("k", TranslationModel.LUNA, settings(), server.url("/v1/responses").toString())
        assertEquals("Xin chào", translator.translate("Hello", Language.vietnamese).text)
        assertEquals(2, server.requestCount)
        server.shutdown()
    }

    @Test
    fun formatUnsupportedFallsBack() = runBlocking {
        val server = MockWebServer()
        server.enqueue(MockResponse().setResponseCode(400).setBody("""{"error":{"message":"Invalid text.format for this model"}}"""))
        server.enqueue(MockResponse().setBody(answer("Xin chào")))
        server.start()
        val translator = Translator("k", TranslationModel.LUNA, settings(), server.url("/v1/responses").toString())
        assertEquals("Xin chào", translator.translate("Hello", Language.vietnamese).text)
        server.takeRequest()
        assertTrue(!server.takeRequest().body.readUtf8().contains("json_schema"))
        server.shutdown()
    }

    @Test
    fun settingsContextAndHistory() {
        var clock = 1_000_000L
        val settings = Settings(MemoryStore()) { clock }
        settings.remember(ChatLine(ChatLine.Side.PARTNER, "你好", clock))
        settings.remember(ChatLine(ChatLine.Side.PARTNER, "你好", clock))
        settings.remember(ChatLine(ChatLine.Side.ME, "x".repeat(3000), clock))
        val context = settings.context()
        assertEquals(1, context.size, "a long line keeps its end within the budget")
        assertTrue(context[0].text.startsWith("…") && context[0].text.length == 2501)
        settings.forgetLast("x".repeat(3000))
        assertEquals(listOf("你好"), settings.context().map { it.text })
        clock += Config.MEMORY_MAX_AGE_MS + 1
        assertTrue(settings.context().isEmpty(), "old lines expire")

        settings.cacheIncoming("Hello  World", "Xin chào")
        assertEquals("Xin chào", settings.cachedIncoming("Hello World"))

        repeat(305) { settings.addHistory(HistoryItem(side = ChatLine.Side.ME, source = "s$it", translation = "t$it", languageCode = "en")) }
        val history = settings.history()
        assertEquals(300, history.size)
        assertEquals("s304", history.first().source)
        settings.updateHistory(history.last().copy(starred = true))
        settings.addHistory(HistoryItem(side = ChatLine.Side.ME, source = "new", translation = "new", languageCode = "en"))
        assertTrue(settings.history().any { it.starred }, "starred items stay")
        settings.removeHistory(settings.history().first().id)
        assertEquals("s304", settings.history().first().source)
    }

    @Test
    fun historyIsReadAgainOnlyWhenItChanges() {
        val store = MemoryStore()
        val settings = Settings(store)
        settings.addHistory(HistoryItem(side = ChatLine.Side.ME, source = "a", translation = "A", languageCode = "en"))
        val first = settings.history()
        assertTrue(first === settings.history(), "the same JSON is not read again")
        // Written by another reader of the same store: read anew.
        Settings(store).addHistory(HistoryItem(side = ChatLine.Side.PARTNER, source = "b", translation = "B", languageCode = "zh"))
        assertEquals(listOf("b", "a"), settings.history().map { it.source })
        settings.updateHistory(settings.history().last().copy(meaning = "nghĩa"))
        assertEquals("nghĩa", Settings(store).history().last().meaning)
        // Unreadable: nothing is written over it.
        store.set("history", "[{")
        assertTrue(settings.history().isEmpty())
        settings.addHistory(HistoryItem(side = ChatLine.Side.ME, source = "c", translation = "C", languageCode = "en"))
        assertEquals("[{", store.get("history"))
    }

    @Test
    fun languages() {
        fun code(text: String) = LanguageDetector.language(text)?.code
        assertEquals("zh", code("这个型号的价格是多少？"))
        assertEquals("zh-Hant", code("這個型號的價格是多少？請問"))
        assertEquals("ja", code("この価格でお願いします"))
        assertEquals("ko", code("가격이 얼마예요?"))
        assertEquals("th", code("ราคาเท่าไหร่ครับ"))
        assertEquals("lo", code("ສະບາຍດີ, ລາຄາທຸລຽນເທົ່າໃດຕໍ່ກິໂລ?"))
        assertEquals("lo", code("ຂອບໃຈ"))
        assertEquals("km", code("សួស្តី តម្លៃធុរេនប៉ុន្មានក្នុងមួយគីឡូ?"))
        assertEquals("km", code("អរគុណ"))
        assertEquals("tiếng Lào", LanguageDetector.language("ສະບາຍດີ")?.name)
        assertEquals("ru", code("Сколько это стоит?"))
        assertEquals("en", code("Can you send me the price list?"))
        assertEquals("id", code("Apakah barang ini bisa dikirim sekarang?"))
        assertEquals("fr", code("Bonjour, pouvez-vous envoyer le prix?"))
        assertEquals("de", code("Können Sie mir bitte den Preis schicken?"))
        assertEquals("es", code("¿Cuánto cuesta el envío a España?"))
        assertEquals(null, code("Bên em gửi báo giá trước thứ Sáu nhé"))
        assertEquals(null, code("anh oi gia bao nhieu"), "Vietnamese without marks")
        assertEquals(null, code("Chào anh"))
        assertEquals("fr", code("Merci, à demain"))
        assertEquals("en", code("@Đào Ngọc Minh we cannot use this address for the delivery"))
        assertTrue(LanguageDetector.isVietnamese("Cảm ơn anh, mai bên em gửi hàng"))
        assertTrue(!LanguageDetector.isVietnamese("Thank you Minh"))
        // Thai, Lao and Khmer letters are not Vietnamese ones with marks: "sầu riêng = ທຸລຽນ" has one Vietnamese side.
        for (word in listOf("ທຸລຽນ", "ทุเรียน", "ធុរេន", "Привет")) {
            assertTrue(!LanguageDetector.hasVietnameseMarks(word), word)
        }
        assertTrue(LanguageDetector.hasVietnameseMarks("sầu riêng"))
        val settings = Settings(MemoryStore())
        val target = settings.target(Language.AUTO, listOf(ChatLine(ChatLine.Side.PARTNER, "가격이 얼마예요?", 0)))
        assertEquals("ko", target.code)
        assertEquals("ko", settings.lastPartnerCode)
    }

    @Test
    fun glossaryKeepsTermsAsTheyAre() {
        val entries = Glossary.parse("CNC\nspindle = trục chính\n = bỏ qua\n\nMộc Sinh =")
        assertEquals(listOf(Glossary.Entry("CNC"), Glossary.Entry("spindle", "trục chính"), Glossary.Entry("Mộc Sinh")), entries)
        assertEquals("CNC\nspindle = trục chính\nMộc Sinh", Glossary.format(entries))
    }
}
