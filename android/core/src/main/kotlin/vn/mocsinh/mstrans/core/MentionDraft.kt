package vn.mocsinh.mstrans.core

/**
 * An editor edit plan, in UTF-16 offsets (the units used by Android's InputConnection). Everything
 * through the last mention stays in the editor; only [suffix] may be sent for translation or replaced.
 * Keeping the existing prefix is essential: copying its visible text would lose a chat app's tag ID.
 */
data class MentionDraft(val source: String, val prefix: String, val suffix: String, val canReplace: Boolean = true) {
    val start: Int get() = prefix.length
    val hasMention: Boolean get() = prefix.isNotEmpty() || !canReplace
    fun translated(text: String): String = prefix + text
    fun stillMatches(current: String): Boolean = current == source

    companion object {
        /** Native span ranges, when supplied by the editor, take precedence over display-name guesses. */
        fun read(text: String, nativeMentions: List<IntRange> = emptyList()): MentionDraft {
            val native = nativeMentions.filter { it.first >= 0 && it.last >= it.first && it.last < text.length }
            var boundary = native.maxOfOrNull { it.last + 1 } ?: 0
            var ambiguous = false
            var at = 0
            while (at < text.length) {
                val ch = text[at]
                if (ch == '\uFFFC') {
                    // Some editors expose a mention chip as an object replacement character.
                    boundary = maxOf(boundary, at + 1)
                } else if (ch == '@' && (at == 0 || text[at - 1].isWhitespace() || text[at - 1] in "([{,;:><")) {
                    val exact = native.filter { at in it || it.first == at + 1 }.maxOfOrNull { it.last + 1 }
                    val end = exact ?: plainMentionEnd(text, at)
                    if (end < 0) ambiguous = true
                    else if (end > at + 1) boundary = maxOf(boundary, end)
                }
                at++
            }
            // A surname cannot be guessed from spaces/capitalisation ("@张 三 明天…",
            // "@Olga Kashparova Anh gửi…"). Leave the editor untouched and offer the copy panel.
            if (ambiguous) return MentionDraft(text, "", text, canReplace = false)
            if (boundary > 0) {
                // Delimiters belong to the protected prefix too; translation cannot consume the
                // non-breaking space some chat apps use to keep the tag separate from typed text.
                while (boundary < text.length && (text[boundary].isWhitespace() || text[boundary] == '\u00A0' ||
                        text[boundary] in ",:;，：、")) boundary++
            }
            return MentionDraft(text, text.substring(0, boundary), text.substring(boundary))
        }

        private fun plainMentionEnd(text: String, at: Int): Int {
            // Discord's rendered and raw IDs are both kept. Ordinary e-mail @ signs never get here.
            if (at > 0 && text[at - 1] == '<') {
                val close = text.indexOf('>', at + 1)
                if (close >= 0) return close + 1
            }
            if (at + 1 >= text.length) return at + 1
            if (text[at + 1].isWhitespace()) return at + 1
            // Display names may begin with emoji or symbols. Without a native span their only
            // safe automatic boundary is an explicit delimiter, just as for a multiword name.
            var end = at + 1
            while (end < text.length) {
                val c = text[end]
                if (c in "\u00A0\u2005\n\t,:;，：、") return end
                if (c == '@') return -1
                end++
            }
            // A bare single handle contains no prose. With spaces, its boundary is unknown.
            return if (text.substring(at + 1).none { it.isWhitespace() }) text.length else -1
        }

    }
}
