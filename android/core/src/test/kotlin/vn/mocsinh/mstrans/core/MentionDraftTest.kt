package vn.mocsinh.mstrans.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class MentionDraftTest {
    @Test fun fullTranslatedNameKeepsTheOriginalTag() {
        val original = "@Elena Smith tôi muốn hỏi cái này"
        val plan = MentionDraft.read(original).resolved("@Elena Smith I'd like to ask about this.")
        assertTrue(plan.canReplace)
        assertEquals("@Elena Smith ", plan.prefix)
        assertEquals("tôi muốn hỏi cái này", plan.suffix)
        assertFalse(plan.stillMatches(original + "!"))
        for ((out, expected) in listOf("@Elena Smith, Hello" to "Hello", "@Elena Smith，你好" to "你好")) {
            val parsed = MentionDraft.read(original).resolved(out)
            assertEquals("@Elena Smith ", parsed.prefix)
            assertEquals(expected, parsed.translatedBody(out))
        }
        assertFalse(MentionDraft.read(original).resolved("@Elena Smith, ").canReplace)
        assertFalse(MentionDraft.read(original).resolved("@Elena, hi").canReplace)
        val spaced = MentionDraft.read("@Elena Smith\u00a0Tôi muốn hỏi").resolved("@Elena Smith I want to ask")
        assertEquals("@Elena Smith\u00a0", spaced.prefix)
        assertEquals("Tôi muốn hỏi", spaced.suffix)
        for (bad in listOf("@Elena I would like to ask", "@Another Smith hello", "@Elena Smith @Sam hi", "@Elena Smith ")) {
            assertFalse(MentionDraft.read(original).resolved(bad).canReplace, bad)
        }
        assertFalse(MentionDraft.read("@Elena Smith tôi hỏi @Thu").resolved("@Elena Smith ask @Thu").canReplace)
    }

    @Test fun nativeDisplayNameAndItsSeparatorStayInPlace() {
        val source = "@nguyễn văn minh\u00A0anh gửi giúp em báo giá nhé"
        val nameEnd = source.indexOf('\u00A0')
        val plan = MentionDraft.read(source, listOf(0 until nameEnd))
        assertEquals("@nguyễn văn minh\u00A0", plan.prefix)
        assertEquals("anh gửi giúp em báo giá nhé", plan.suffix)
        assertEquals("@nguyễn văn minh\u00A0Please send me the quote.", plan.translated("Please send me the quote."))
        assertEquals(nameEnd + 1, plan.start)
    }

    @Test fun hostSeparatorsAndValidatedRawIdsKeepTheEntireMention() {
        for ((source, prefix) in listOf(
            "@john.doe\u2005gửi em báo giá" to "@john.doe\u2005",
            "@Nguyễn Văn An\u2005gửi em báo giá" to "@Nguyễn Văn An\u2005",
            "@王总\u2005请确认价格" to "@王总\u2005",
            "@👩‍💼 Alice\u2005chào" to "@👩‍💼 Alice\u2005",
            "@A\u2005@B\u2005gửi em báo giá" to "@A\u2005@B\u2005",
            "@Smith, John\u2005gửi em giá" to "@Smith, John\u2005",
            "@Trần\u00A0Văn\u00A0Minh\u2005gửi em giá" to "@Trần\u00A0Văn\u00A0Minh\u2005",
            "<@80351110224678912> gửi em giá" to "<@80351110224678912> ",
            "<@!80351110224678912> gửi em giá" to "<@!80351110224678912> ",
            "<@&165511591545143296> gửi em giá" to "<@&165511591545143296> ",
        )) assertEquals(prefix, MentionDraft.read(source).prefix, source)
        assertEquals("", MentionDraft.read("Gửi tới sales@example.com nhé").prefix)
        assertEquals("", MentionDraft.read("Giá @ chưa rõ").prefix)
    }

    @Test fun punctuationInProseOrANameCannotHidePartOfTheMessage() {
        for (source in listOf(
            "@Nam anh báo giá giúp tôi, trước chiều",
            "@Nam anh báo giá giúp tôi: trước chiều",
            "@Nam anh báo giá giúp tôi\ntrước chiều",
            "@Smith, John please send the quote",
            "@Nguyễn Văn An: gửi em báo giá",
            "@王总，请确认价格",
            "@Trần\u00A0Văn Minh anh báo giá giúp tôi",
            "@A\u00A0@B gửi em giá",
            "@ Nam anh báo giá giúp tôi, trước chiều",
            "@\u00A0Smith\u00A0John gửi em báo giá",
            "\uFFFC\u00A0gửi em giá",
        )) {
            val plan = MentionDraft.read(source)
            assertFalse(plan.canReplace, source)
            assertEquals("", plan.prefix, "an uncertain name must not swallow message prose")
            assertEquals(source, plan.suffix, "the full original message reaches the copy-panel translation")
        }
        // Native ranges remain authoritative even for commas and NBSP inside a display name.
        val source = "@Smith, John anh báo giá giúp tôi, trước chiều"
        val end = source.indexOf(" anh")
        val native = MentionDraft.read(source, listOf(0 until end))
        assertTrue(native.canReplace)
        assertEquals("@Smith, John ", native.prefix)
        assertEquals("anh báo giá giúp tôi, trước chiều", native.suffix)
        val objectTag = MentionDraft.read("\uFFFC\u00A0gửi em giá", listOf(0..0))
        assertTrue(objectTag.canReplace)
        assertEquals("gửi em giá", objectTag.suffix)
    }

    @Test fun mentionsNextToProseAreProtectedButGenuineEmailsStayOrdinaryText() {
        for ((source, prefix) in listOf(
            "你好@王总\u2005请确认" to "你好@王总\u2005",
            "cảm ơn@Nam\u2005gửi lại" to "cảm ơn@Nam\u2005",
            "Thanks@John\u2005please confirm" to "Thanks@John\u2005",
        )) {
            val plan = MentionDraft.read(source)
            assertTrue(plan.canReplace, source)
            assertEquals(prefix, plan.prefix, source)
            assertEquals(source.removePrefix(prefix), plan.suffix, source)
        }
        for (source in listOf("你好@王总请确认", "cảm ơn@Nam gửi lại", "Thanks@John please confirm",
            "note@John..Doe gửi lại", "note@John.-Doe gửi lại")) {
            val plan = MentionDraft.read(source)
            assertFalse(plan.canReplace, source)
            assertEquals(source, plan.suffix, source)
        }
        for (source in listOf("Gửi tới sales@example.com nhé", "sales@example.com",
            "Contact (first.last+quote@partner-company.co.uk), please.", "Email <billing@example.com> nhé")) {
            val plan = MentionDraft.read(source)
            assertTrue(plan.canReplace, source)
            assertFalse(plan.hasMention, source)
            assertEquals("", plan.prefix, source)
            assertEquals(source, plan.suffix, source)
        }
        // Exact native metadata remains authoritative even when visible text resembles an email.
        val source = "Hello@John.Doe gửi lại"
        val native = MentionDraft.read(source, listOf(source.indexOf('@') until source.indexOf(" gửi")))
        assertEquals("Hello@John.Doe ", native.prefix)
        assertEquals("gửi lại", native.suffix)
    }

    @Test fun rawDiscordMentionsRequireValidNumericIds() {
        for (raw in listOf("<@not-a-user>", "<@123abc>", "<@>", "<@!>", "<@-123>",
            "<@0>", "<@0123>", "<@123 456>", "<@18446744073709551616>", "<@80351110224678912")) {
            val source = "$raw gửi em báo giá, trước chiều"
            val plan = MentionDraft.read(source)
            assertFalse(plan.canReplace, raw)
            assertEquals(source, plan.suffix, raw)
        }
    }

    @Test fun utf16OffsetsPreserveEmojiAndStaleDraftsAreRejected() {
        val source = "👋 @Ana García gửi em giá"
        val end = source.indexOf(" gửi")
        val plan = MentionDraft.read(source, listOf(source.indexOf('@') until end))
        assertEquals(end + 1, plan.start)
        assertEquals("gửi em giá", plan.suffix)
        assertTrue(plan.stillMatches(source))
        assertFalse(plan.stillMatches(source + " mới"))
        assertFalse(MentionDraft.read("@john").canReplace)
        for (draft in listOf("@John Doe gửi em báo giá", "@Olga Kashparova Anh gửi em giá", "@张 三 明天发货", "@john send it", "@🌸 Lan text")) {
            val unknown = MentionDraft.read(draft)
            assertFalse(unknown.canReplace, draft)
            assertEquals(draft, unknown.suffix, "ambiguous names never get partly translated into the editor")
        }
    }
}
