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
    fun translatedBody(text: String): String = text.drop(start).trimStart()
    fun stillMatches(current: String): Boolean = current == source

    /** If the host gave no range, compare whole words with the returned translation.
     * Keep the actual separator in the editor, even when the model normalizes a NBSP. */
    fun resolved(translation: String): MentionDraft {
        if (canReplace || !source.startsWith('@') || source.contains('\uFFFC') ||
            translation.contains('\uFFFC')) return this
        val common = source.replace('\u00A0', ' ').commonPrefixWith(translation.replace('\u00A0', ' '))
        val comma = source.getOrNull(common.length)?.isWhitespace() == true &&
            translation.getOrNull(common.length)?.let { it in ",，:：" } == true
        val end = if (comma) common.length + 1 else common.lastIndexOf(' ') + 1
        if (end !in 3..130 || source[1].isWhitespace() || common.contains('\n')) return this
        val rest = source.drop(end)
        val translated = translation.drop(end)
        if (rest.isBlank() || translated.isBlank() || '@' in rest || '@' in translated) return this
        // A changed surname is not a safe boundary. Allow ordinary prose or a capitalized pronoun.
        if (!rest.first().isLowerCase() && !rest.startsWith("Tôi ") &&
            !rest.startsWith("Chúng tôi ") && !rest.startsWith("Mình ")) return this
        return MentionDraft(source, source.take(end), rest)
    }

    companion object {
        /** Native span ranges, when supplied by the editor, provide the exact display-name boundary. */
        fun read(text: String, nativeMentions: List<IntRange> = emptyList()): MentionDraft {
            val native = nativeMentions.filter { it.first >= 0 && it.last >= it.first && it.last < text.length }
            var boundary = native.maxOfOrNull { it.last + 1 } ?: 0
            var ambiguous = false
            var at = 0
            while (at < text.length) {
                val ch = text[at]
                if (ch == '\uFFFC') {
                    // An opaque editor object may be a mention, attachment or emoji. Without its
                    // native range, do not guess that everything before it is an address prefix.
                    if (native.none { at in it }) ambiguous = true
                } else if (ch == '@') {
                    val exact = native.filter { at in it || it.first == at + 1 }.maxOfOrNull { it.last + 1 }
                    // Chat hosts may join a native tag directly to preceding CJK/Vietnamese
                    // prose. Only a complete ASCII email token can bypass mention protection.
                    if (exact != null || !isEmailAt(text, at)) {
                        val end = exact ?: plainMentionEnd(text, at)
                        if (end < 0) ambiguous = true
                        else if (end > at + 1) boundary = maxOf(boundary, end)
                    }
                }
                at++
            }
            // Ordinary spaces, punctuation and NBSP can be inside a name or in message prose.
            // An uncertain boundary must preserve the entire message for the existing copy panel.
            if (ambiguous) return MentionDraft(text, "", text, canReplace = false)
            if (boundary > 0) {
                // Delimiters belong to the protected prefix too; translation cannot consume the
                // non-breaking space some chat apps use to keep the tag separate from typed text.
                while (boundary < text.length && (text[boundary].isWhitespace() || text[boundary] == '\u00A0' ||
                        text[boundary] in ",:;，：、")) boundary++
            }
            return MentionDraft(text, text.substring(0, boundary), text.substring(boundary))
        }

        private fun isEmailAt(text: String, at: Int): Boolean {
            fun asciiAlphanumeric(c: Char) = c in 'a'..'z' || c in 'A'..'Z' || c in '0'..'9'
            fun delimiter(c: Char) = c.isWhitespace() || c == '\u00A0' || c in "<>()[]{}:,;!?\""
            var start = at
            var end = at + 1
            while (start > 0 && !delimiter(text[start - 1])) start--
            while (end < text.length && !delimiter(text[end])) end++
            val local = text.substring(start, at)
            if (local.isEmpty() || local.startsWith('.') || local.endsWith('.') || local.contains("..") ||
                local.any { !asciiAlphanumeric(it) && it !in "._%+-" }) return false
            val labels = text.substring(at + 1, end).split('.')
            return labels.size > 1 && labels.all { label ->
                label.isNotEmpty() && label.length <= 63 && asciiAlphanumeric(label.first()) &&
                    asciiAlphanumeric(label.last()) && label.all { asciiAlphanumeric(it) || it == '-' }
            }
        }

        private fun plainMentionEnd(text: String, at: Int): Int {
            if (at > 0 && text[at - 1] == '<') {
                val close = text.indexOf('>', at + 1)
                if (close < 0) return -1
                // Discord user/legacy-user/role mentions contain an unsigned 64-bit decimal ID.
                // A generic <@anything> string is not an authoritative mention boundary.
                val marked = text.substring(at + 1, close)
                val id = if (marked.firstOrNull() in listOf('!', '&')) marked.drop(1) else marked
                if (id.isEmpty() || id.first() !in '1'..'9' || id.length > 20 ||
                    id.any { it !in '0'..'9' } || id.toULongOrNull() == null) return -1
                return close + 1
            }
            if (at + 1 >= text.length) return -1
            if (text[at + 1].isWhitespace()) return -1
            // U+2005 is a host-inserted separator in chat mention text. In particular, neither
            // the first NBSP nor a later comma/colon/newline proves where a display name ends.
            for (end in at + 1 until text.length) {
                when (text[end]) {
                    '\u2005' -> return end
                    '@', '\n', '\r' -> return -1
                }
            }
            return -1
        }
    }
}
