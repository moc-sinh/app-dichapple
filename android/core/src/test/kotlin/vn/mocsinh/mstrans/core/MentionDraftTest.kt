package vn.mocsinh.mstrans.core

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class MentionDraftTest {
    @Test fun nativeDisplayNameAndItsSeparatorStayInPlace() {
        val source = "@nguyễn văn minh\u00A0anh gửi giúp em báo giá nhé"
        val nameEnd = source.indexOf('\u00A0')
        val plan = MentionDraft.read(source, listOf(0 until nameEnd))
        assertEquals("@nguyễn văn minh\u00A0", plan.prefix)
        assertEquals("anh gửi giúp em báo giá nhé", plan.suffix)
        assertEquals("@nguyễn văn minh\u00A0Please send me the quote.", plan.translated("Please send me the quote."))
        assertEquals(nameEnd + 1, plan.start)
    }

    @Test fun plainHandlesNamesChineseAndMultipleTags() {
        for ((source, prefix) in listOf(
            "@john.doe\u2005gửi em báo giá" to "@john.doe\u2005",
            "@Nguyễn Văn An: gửi em báo giá" to "@Nguyễn Văn An: ",
            "@王总，请确认价格" to "@王总，",
            "@👩‍💼 Alice\u2005chào" to "@👩‍💼 Alice\u2005",
            "@A\u00A0@B: gửi em báo giá" to "@A\u00A0@B: ",
            "Chào @John, gửi em giá" to "Chào @John, ",
            "\uFFFC\u00A0gửi em giá" to "\uFFFC\u00A0",
            "<@12345> gửi em giá" to "<@12345> ",
        )) assertEquals(prefix, MentionDraft.read(source).prefix, source)
        assertEquals("", MentionDraft.read("Gửi tới sales@example.com nhé").prefix)
        assertEquals("", MentionDraft.read("Giá @ chưa rõ").prefix)
    }

    @Test fun utf16OffsetsPreserveEmojiAndStaleDraftsAreRejected() {
        val source = "👋 @Ana García gửi em giá"
        val end = source.indexOf(" gửi")
        val plan = MentionDraft.read(source, listOf(source.indexOf('@') until end))
        assertEquals(end + 1, plan.start)
        assertEquals("gửi em giá", plan.suffix)
        assertTrue(plan.stillMatches(source))
        assertFalse(plan.stillMatches(source + " mới"))
        assertTrue(MentionDraft.read("@john").suffix.isBlank())
        for (draft in listOf("@John Doe gửi em báo giá", "@Olga Kashparova Anh gửi em giá", "@张 三 明天发货", "@john send it", "@🌸 Lan text")) {
            val unknown = MentionDraft.read(draft)
            assertFalse(unknown.canReplace, draft)
            assertEquals(draft, unknown.suffix, "ambiguous names never get partly translated into the editor")
        }
    }
}
