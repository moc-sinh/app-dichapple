package vn.mocsinh.mstrans.core.conversation

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import kotlinx.serialization.json.putJsonObject
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okio.ByteString
import okio.ByteString.Companion.toByteString
import vn.mocsinh.mstrans.core.Http
import vn.mocsinh.mstrans.core.Language
import vn.mocsinh.mstrans.core.LanguageDetector
import vn.mocsinh.mstrans.core.arr
import vn.mocsinh.mstrans.core.bool
import vn.mocsinh.mstrans.core.int
import vn.mocsinh.mstrans.core.obj
import vn.mocsinh.mstrans.core.parseObject
import vn.mocsinh.mstrans.core.str

/** One piece of what Soniox heard: a word (or part of one) as it was said, or of its translation. */
data class SonioxToken(
    val text: String,
    /** Settled: it will not change. Otherwise Soniox's guess so far, sent again with its next message. */
    val isFinal: Boolean,
    /** Part of the translation, not of what was said. */
    val isTranslation: Boolean,
    /** The language it is in ("vi", "zh"…), empty when not told. */
    val language: String,
    /** Who said it (Soniox's speaker number, "1", "2"…), empty when not told. */
    val speaker: String = "",
    /** Where it begins and ends in the sound sent, in milliseconds (words said, not their translation). */
    val startMs: Int? = null,
    val endMs: Int? = null,
    /** Original language of a translated token, when supplied; translations have no audio timestamp. */
    val sourceLanguage: String = "",
) {
    /** `<end>`: the speaker finished a sentence. `<fin>`: what was asked to be settled now is. */
    val endsSentence: Boolean get() = text == "<end>" || text == "<fin>"
    /** `<fin>`: the turn was ended on purpose (the button let go, listening stopped). */
    val isFin: Boolean get() = text == "<fin>"
}

/** What a Soniox session sends back, and what it is sent. */
sealed class SonioxEvent {
    data class Tokens(val tokens: List<SonioxToken>) : SonioxEvent()
    /**
     * How much of the sound sent Soniox has turned into settled words, and into words at all (settled or
     * guessed), in milliseconds: told with each message, before its tokens.
     */
    data class Processed(val finalMs: Int, val totalMs: Int) : SonioxEvent()
    /** Everything sent has been answered; the session ends. */
    data object Finished : SonioxEvent()
    /** 401 a wrong key, 402 or 429 no credit left, 400 a request it does not take; -1 the network. */
    data class Failed(val code: Int, val message: String) : SonioxEvent()
    data object Closed : SonioxEvent()

    companion object {
        fun parse(text: String): List<SonioxEvent> {
            val o = parseObject(text) ?: return emptyList()
            if (o.containsKey("error_code") || o.containsKey("error_message")) {
                return listOf(Failed(o["error_code"].int() ?: 0, o["error_message"].str() ?: ""))
            }
            val events = ArrayList<SonioxEvent>()
            val final = o["final_audio_proc_ms"].int()
            val total = o["total_audio_proc_ms"].int()
            if (final != null && total != null) events.add(Processed(final, total))
            val list = o["tokens"].arr()
            val tokens = (list ?: emptyList()).mapNotNull { element ->
                val token = element.obj() ?: return@mapNotNull null
                val t = token["text"].str()
                if (t.isNullOrEmpty()) return@mapNotNull null
                SonioxToken(
                    t, token["is_final"].bool() ?: false,
                    token["translation_status"].str() == "translation", token["language"].str() ?: "",
                    speaker = token["speaker"].str() ?: token["speaker"].int()?.toString() ?: "",
                    startMs = token["start_ms"].int(), endMs = token["end_ms"].int(),
                    sourceLanguage = token["source_language"].str() ?: "",
                )
            }
            // An empty list too: Soniox's guesses, sent again whole in every message, are gone (taken back).
            val finished = o["finished"].bool() == true
            if (list != null && !(tokens.isEmpty() && finished)) events.add(Tokens(tokens))
            if (finished) events.add(Finished)
            return events
        }

        /**
         * The session's first message: how the sound comes (24 kHz mono PCM16), the languages
         * expected, the words to hear right, and what everything heard is translated into. A sentence
         * uses semantic endpointing for a single speaker. In a room, endpointing is disabled as
         * Soniox recommends for accurate diarization; provisional text still appears immediately.
         * `speakers`: each word says who said it, so the room is cut sentence by sentence, speaker by
         * speaker. `about`: what the talk is (its setting, domain, topic), for Soniox's `general`
         * context: a few short labels, as its guide asks. `background`: what is too long for a label
         * (who the user is, a long topic), for its `text` context.
         */
        fun configMessage(
            model: String, target: String, hints: List<String>,
            terms: List<String>, pairs: List<Pair<String, String>>, speakers: Boolean = false,
            about: List<Pair<String, String>> = emptyList(), background: String = "",
        ): String = buildJsonObject {
            put("audio_format", "pcm_s16le")
            if (about.isNotEmpty() || background.isNotEmpty() || terms.isNotEmpty() || pairs.isNotEmpty()) {
                putJsonObject("context") {
                    if (about.isNotEmpty()) put("general", buildJsonArray {
                        for ((key, value) in about) add(buildJsonObject {
                            put("key", key)
                            put("value", value)
                        })
                    })
                    if (background.isNotEmpty()) put("text", background)
                    if (terms.isNotEmpty()) put("terms", buildJsonArray { terms.forEach { add(JsonPrimitive(it)) } })
                    if (pairs.isNotEmpty()) put("translation_terms", buildJsonArray {
                        for ((source, targetTerm) in pairs) add(buildJsonObject {
                            put("source", source)
                            put("target", targetTerm)
                        })
                    })
                }
            }
            put("enable_endpoint_detection", !speakers)
            put("enable_language_identification", true)
            if (speakers) put("enable_speaker_diarization", true)
            put("language_hints", buildJsonArray { hints.distinct().forEach { add(JsonPrimitive(it)) } })
            if (!speakers) {
                put("max_endpoint_delay_ms", 500)
            }
            put("model", model)
            put("num_channels", 1)
            put("sample_rate", PCM.RATE)
            putJsonObject("translation") {
                put("target_language", target)
                put("type", "one_way")
            }
        }.toString()

        fun pingMessage(id: Long): String = "{\"type\":\"ping\",\"id\":$id}"
        /** Settles what is still guessed now, without waiting for more sound. */
        const val FINALIZE_MESSAGE = "{\"type\":\"finalize\"}"

        /** Soniox's code for a language (it writes Chinese one way). */
        fun code(language: Language): String = if (language.code == "zh-Hant") "zh" else language.code

        /** Lao and Khmer are not among the languages Soniox hears and translates. */
        fun hears(language: Language): Boolean = language.code !in listOf("lo", "km")

        /** A topic up to this long is a label of the `general` context; a longer one is background (`text`). */
        const val TOPIC_LABEL = 80

        /**
         * What Soniox is told about the talk (docs.soniox.com, "Context"): in `general`, two to eight short
         * labels, the domain and the topic first of all; in `text`, the longer background, in the user's own
         * words: a topic too long for a label, and who the user is (Cài đặt › Về bạn), which names their
         * company and goods. The labels first, the background second.
         */
        fun about(trade: Boolean, topic: String, profile: String): Pair<List<Pair<String, String>>, String> {
            fun oneLine(text: String) = text.lines().map { it.trim() }.filter { it.isNotEmpty() }.joinToString(" ")
            val general = arrayListOf("setting" to "Business meeting or talk between a Vietnamese professional and foreign partners")
            if (trade) general.add(Trade.about)
            val background = ArrayList<String>()
            val subject = oneLine(topic)
            if (subject.length > TOPIC_LABEL) background.add("Chủ đề cuộc họp: " + subject.take(500))
            else if (subject.isNotEmpty()) general.add("topic" to subject)
            val user = oneLine(profile)
            if (user.isNotEmpty()) background.add("Người dùng: " + user.take(300))
            return general to background.joinToString("\n")
        }

        /**
         * A glossary term as people say it. "cấp đông rời (IQF)" is said "cấp đông rời" or "IQF", never with
         * its brackets: listed whole, Soniox waits for words that never come, and a translation told for them
         * is never used. The name before the brackets, then what is inside when it is another name for it
         * (one or two words: "IQF", "chanh dây"), not a remark ("đối diện Tân Thanh"). A bare syllable or
         * pair of letters ("na", "PD") is left out: too common a sound to listen for.
         */
        fun spokenForms(term: String): List<String> {
            val text = term.replace('（', '(').replace('）', ')')
            var names = listOf(text)
            val open = text.indexOf('(')
            val close = if (open >= 0) text.indexOf(')', open) else -1
            if (close >= 0) names = listOf(text.substring(0, open) + " " + text.substring(close + 1), text.substring(open + 1, close))
            val forms = ArrayList<String>()
            names.forEachIndexed { index, name ->
                val words = name.split(' ').filter { it.isNotEmpty() }
                val form = words.joinToString(" ")
                if (form.isEmpty() || (index > 0 && words.size > 2) || form in forms) return@forEachIndexed
                // Latin letters only: two of them are no word to listen for. Two Chinese characters are.
                if (form.length < 3 && form.all { it.code < 0x2E80 }) return@forEachIndexed
                forms.add(form)
            }
            return forms
        }

        /**
         * How much of Soniox's context the glossary takes at most (characters, with the JSON around each): Soniox
         * refuses a context over about 10,000 (8,000 tokens), and the setting, the topic and who the user is go in it too.
         */
        const val TERMS_ROOM = 2_000
        const val PAIRS_ROOM = 4_500

        /**
         * The glossary's lines ("báo giá = 报价"): every term is a word to hear right, and each pair
         * with one Vietnamese side says how it is translated, from Vietnamese or into it. Then `extra`
         * (the trade's terms, Vietnamese first) while there is room: the partners' word to hear for the
         * room's session (into Vietnamese), the Vietnamese for the user's.
         */
        fun glossary(
            text: String, intoVietnamese: Boolean, extra: List<Pair<String, String>> = emptyList(),
        ): Pair<List<String>, List<Pair<String, String>>> {
            val terms = ArrayList<String>()
            val pairs = ArrayList<Pair<String, String>>()
            var termsLeft = TERMS_ROOM
            var pairsLeft = PAIRS_ROOM
            // A word to hear: as it is said, and with a letter in it (Soniox's guide: no numbers, codes or prices).
            fun term(written: String) {
                for (word in spokenForms(written)) {
                    val cost = word.length + 3
                    if (word.length > 40 || cost > termsLeft || word in terms || word.none { it.isLetter() }) continue
                    terms.add(word)
                    termsLeft -= cost
                }
            }
            // Each way the source is said gets the translation. The partners read theirs without brackets; the
            // user's Vietnamese keeps them ("Pò Chài (đối diện Tân Thanh)" says where it is).
            fun pair(vietnamese: String, other: String) {
                val target = if (intoVietnamese) vietnamese else spokenForms(other).firstOrNull() ?: other
                for (source in spokenForms(if (intoVietnamese) other else vietnamese)) {
                    val cost = source.length + target.length + 25
                    if (cost > pairsLeft || pairs.any { it.first == source }) continue
                    pairs.add(source to target)
                    pairsLeft -= cost
                }
            }
            for (line in text.lines()) {
                if (line.isBlank()) continue
                val sides = line.split("=").map { it.trim() }
                sides.forEach { term(it) }
                if (sides.size != 2 || sides[0].isEmpty() || sides[1].isEmpty()) continue
                val marked = sides.map { LanguageDetector.hasVietnameseMarks(it) }
                if (marked[0] == marked[1]) continue
                val (vietnamese, other) = if (marked[0]) sides[0] to sides[1] else sides[1] to sides[0]
                pair(vietnamese, other)
            }
            for ((vietnamese, other) in extra) {
                term(if (intoVietnamese) other else vietnamese)
                pair(vietnamese, other)
            }
            return terms to pairs
        }
    }
}

/**
 * What one Soniox session has heard, cut into sentences: the one being said (its settled words, then
 * Soniox's guess at the rest, shown as they come) and those finished.
 *
 * With `splits` (the app makes each sentence's translation itself, with GPT), a sentence also ends
 * where another person starts speaking, where the language changes, and after a long speech's full
 * stop, without waiting for Soniox's end of sentence: in a room where people talk on without pausing,
 * Soniox's sentences ran into one another, several speakers and languages in one. Soniox's end of
 * sentence ends one only after a full stop (or a question mark…): one in the middle of a thought
 * ("如果你们订五百台，… 我们可以给百分之五") is a pause, and what follows is the same sentence; the model
 * ends it after a quiet moment. A word or two of another speaker in the middle of a sentence (a word
 * Soniox gave to the wrong person, or "对" said over the speaker) cuts it only once that speaker has
 * said three syllables; when the first speaker goes on, they stay in it.
 *
 * Soniox sends what was said and its translation as one stream, each piece of translation right after
 * the words it translates (its docs; its own SDK prints a piece under the words before it), and settles
 * the stream from its start. So a piece of translation belongs to the sentence of the words just
 * before it in the stream: a sentence cut at its full stop still gets the translation of its last words
 * (`awaiting`, shown as a preview), and the next sentence's words settling mean that translation is all in.
 *
 * A sentence's language is the one most of its syllables were said in, not its first word's: "Dạ,
 * 王总，我们下周一确认订单" is Chinese, and "OK，那我们下周一确认" too.
 */
class SonioxTranscript(
    /** What it is translated into. */
    val target: String,
) {
    class Sentence(
        val text: String = "",
        val translation: String = "",
        /** The language most of it was said in, empty when not told. */
        val language: String = "",
        /** Who said it (Soniox's speaker number), empty when not told. */
        val speaker: String = "",
        /** Counts the session's sentences, so a finished one can be found again. */
        val number: Int = 0,
        /** Where its words begin and end in the session's sound (milliseconds), when told. */
        val startMs: Int? = null,
        val endMs: Int? = null,
        /**
         * Where the words its translation has come for so far end (each piece of translation follows the
         * words it translates): the words after it are still untranslated.
         */
        val coveredMs: Int? = null,
    ) {
        val isEmpty: Boolean get() = text.isEmpty() && translation.isEmpty()

        fun copy(text: String = this.text, translation: String = this.translation, coveredMs: Int? = this.coveredMs) =
            Sentence(text, translation, language, speaker, number, startMs, endMs, coveredMs)

        /** The same words, translation, language and speaker (its number and times aside). */
        override fun equals(other: Any?): Boolean = other is Sentence && text == other.text &&
            translation == other.translation && language == other.language && speaker == other.speaker

        override fun hashCode(): Int = listOf(text, translation, language, speaker).hashCode()

        override fun toString(): String = "Sentence(text=$text, translation=$translation, language=$language, speaker=$speaker, number=$number)"
    }

    private class Builder {
        val text = StringBuilder()
        val translation = StringBuilder()
        var language = ""
        var speaker = ""
        var number = 0
        var startMs: Int? = null
        var endMs: Int? = null
        var coveredMs: Int? = null
        /** Syllables said in each language. */
        val syllables = HashMap<String, Int>()
        val isEmpty get() = text.isEmpty() && translation.isEmpty()

        fun clear() {
            text.setLength(0)
            translation.setLength(0)
            language = ""
            speaker = ""
            startMs = null
            endMs = null
            coveredMs = null
            syllables.clear()
        }

        /** The translation has come for the words up to `end`. */
        fun cover(end: Int?) {
            if (end != null) coveredMs = maxOf(coveredMs ?: end, end)
        }

        fun copy() = Builder().also {
            it.text.append(text)
            it.translation.append(translation)
            it.language = language
            it.speaker = speaker
            it.number = number
            it.startMs = startMs
            it.endMs = endMs
            it.coveredMs = coveredMs
            it.syllables.putAll(syllables)
        }

        fun sentence() = Sentence(text.toString(), translation.toString(), language, speaker, number, startMs, endMs, coveredMs)
    }

    /** Cut by speaker, language and sentence as it is said (see above). */
    var splits = false
    private val settled = Builder()
    private val guess = Builder()
    /**
     * `splits`: settled words of another speaker in the middle of a sentence, not yet three syllables,
     * and the settled translation that came after them (theirs, wherever they go).
     */
    private val switching = ArrayList<SonioxToken>()
    private val switchingTranslation = StringBuilder()
    private var switchingCovered: Int? = null
    /**
     * The speaker finished the sentence (without `splits`), or paused in the middle of one (with
     * `splits`: no full stop yet); its translation may still be on its way.
     */
    var ended = false
        private set
    /** `splits`: finished sentences whose translation may still be coming, and those whose last came now. */
    private val awaiting = ArrayList<Sentence>()
    private val released = ArrayList<Sentence>()
    /** Completed turns retained only for unambiguous late metadata matches, not repeated UI previews. */
    private val recent = ArrayList<Sentence>()
    /** Soniox's guess at the translation of a finished sentence, and which one. */
    private val awaitingGuess = StringBuilder()
    private var awaitingGuessNumber = 0
    private var awaitingGuessCovered: Int? = null
    /** The sentence of the words settled last (0: none yet): the next settled piece of translation is its. */
    private var owner = 0
    private var nextNumber = 1
    /** Where the words settled last end in the sound sent (seconds), for how far Soniox lags. */
    var settledEnd: Double? = null
        private set

    init {
        settled.number = nextNumber
    }

    /** The sentence being said, as far as it is known. */
    val current: Sentence
        get() {
            val sentence = settled.copy()
            for (word in switching) add(word, sentence)
            sentence.translation.append(switchingTranslation)
            sentence.cover(switchingCovered)
            sentence.text.append(guess.text)
            sentence.translation.append(guess.translation)
            sentence.cover(guess.coveredMs)
            for ((language, count) in guess.syllables) sentence.syllables.merge(language, count, Int::plus)
            sentence.language = majority(sentence.syllables, sentence.language.ifEmpty { guess.language })
            if (sentence.speaker.isEmpty()) sentence.speaker = guess.speaker
            if (sentence.startMs == null) sentence.startMs = guess.startMs
            guess.endMs?.let { sentence.endMs = it }
            return sentence.sentence()
        }

    /** One message's tokens; returns the sentences it finished. */
    fun take(tokens: List<SonioxToken>): List<Sentence> {
        val finished = ArrayList<Sentence>()
        // The guesses come again whole in every transcription message. A late provisional chunk
        // on an older turn also needs a clearing preview when that guess is retracted.
        val retracted = if (awaitingGuess.isNotEmpty()) recent.firstOrNull { it.number == awaitingGuessNumber } else null
        guess.clear()
        awaitingGuess.setLength(0)
        awaitingGuessNumber = 0
        awaitingGuessCovered = null
        released.clear()
        if (retracted != null && awaiting.none { it.number == retracted.number }) released.add(retracted)
        // A guessed word came in this message: guessed translation after it is of the words being said.
        var guessing = false
        // Where the last word of this message ends: a piece of translation after it has come for it.
        var saidEnd: Int? = null
        for (token in tokens) {
            if (token.endsSentence) {
                if (splits) endSpoken(token.isFin, finished) else ended = true
                continue
            }
            if (token.isTranslation) {
                addTranslation(token, guessing, saidEnd)
                continue
            }
            token.endMs?.let { saidEnd = it }
            if (token.isFinal) token.endMs?.let { settledEnd = it / 1000.0 }
            if (splits) {
                if (token.isFinal) {
                    settleSplit(token, finished)
                } else {
                    add(token, guess)
                    guessing = true
                }
                continue
            }
            // Words said after the end begin the next sentence.
            if (ended) finish()?.let { finished.add(it) }
            if (token.isFinal) {
                settle(token)
            } else {
                add(token, guess)
                guessing = true
            }
        }
        // Without `splits`, an ended sentence is done once nothing of it is guessed and its translation
        // is in (or it needs none: said in the language it is translated into).
        if (!splits) {
            val translated = settled.translation.isNotEmpty() || settled.language == target || settled.text.isBlank()
            if (ended && guess.isEmpty && translated) finish()?.let { finished.add(it) }
        }
        return finished
    }

    /** The finished sentences still getting Soniox's translation, and those whose last piece just came. */
    val previews: List<Sentence>
        get() = (released + awaiting).map { sentence ->
            if (sentence.number != awaitingGuessNumber) return@map sentence.copy(translation = sentence.translation.trim())
            val covered = awaitingGuessCovered?.let { maxOf(sentence.coveredMs ?: it, it) } ?: sentence.coveredMs
            sentence.copy(translation = (sentence.translation + awaitingGuess).trim(), coveredMs = covered)
        }

    /** Something shown is Soniox's guess (words or translation): a message without it takes it back. */
    val showsGuess: Boolean get() = !guess.isEmpty || awaitingGuess.isNotEmpty()

    /**
     * Words of the sentence being said are still Soniox's guess: its speaker goes on (or someone else
     * begins). A pause is not ended until they settle: ended with them, the words came again as the next
     * sentence once settled.
     */
    val hasGuess: Boolean get() = guess.text.isNotBlank()

    /**
     * The user began to speak (Tôi nói): the room's speaker has stopped, as at Soniox's end of a sentence,
     * which Soniox does not send while the user talks on (it hears their turn too). Not while words of it
     * are still guessed: they settle first.
     */
    fun endHere(): List<Sentence> {
        if (!splits || hasGuess) return emptyList()
        val finished = ArrayList<Sentence>()
        endSpoken(false, finished)
        return finished
    }

    /** Ends the sentence being said, with what is known of it (null when nothing is). */
    fun finish(): Sentence? {
        // A word or two of another speaker at its very end stay in it.
        keepSwitching()
        val sentence = current
        val settledTranslation = settled.translation.toString()
        val settledCovered = settled.coveredMs
        settled.clear()
        guess.clear()
        ended = false
        nextNumber += 1
        settled.number = nextNumber
        val trimmed = sentence.copy(text = sentence.text.trim(), translation = sentence.translation.trim())
        if (trimmed.isEmpty) return null
        // The translation of its last words may still come (unless none is needed). Only what Soniox
        // settled is kept: its guess at the rest comes again in its next message, settled or guessed.
        if (splits && owner == trimmed.number && trimmed.text.isNotEmpty() && trimmed.language != target) {
            val pending = trimmed.copy(translation = settledTranslation.trim(), coveredMs = settledCovered)
            awaiting.add(pending)
            recent.removeAll { it.number == pending.number }
            recent.add(pending)
            while (awaiting.size > 2) awaiting.removeAt(0)
            while (recent.size > 16) recent.removeAt(0)
        }
        return trimmed
    }

    /**
     * Ends the sentence with its settled words only, Soniox's guesses at the rest left out: the session
     * is gone, and the sound of those words is sent again to the next one.
     */
    fun finishSettled(): Sentence? {
        if (awaitingGuess.isNotEmpty()) recent.firstOrNull { it.number == awaitingGuessNumber }?.let { previous ->
            if (awaiting.none { it.number == previous.number }) {
                released.removeAll { it.number == previous.number }
                released.add(previous)
            }
        }
        guess.clear()
        awaitingGuess.setLength(0)
        awaitingGuessCovered = null
        return finish()
    }

    /**
     * A settled word, with `splits`: it may end the sentence before it (another speaker, another
     * language, a long speech's full stop), or wait to tell a word or two of another speaker.
     */
    private fun settleSplit(token: SonioxToken, finished: MutableList<Sentence>) {
        val wordless = token.text.none { it.isLetterOrDigit() }
        if (switching.isNotEmpty()) {
            if (token.speaker == switching[0].speaker || wordless) return hold(token, finished)
            if (token.speaker.isEmpty() || token.speaker == settled.speaker) {
                // The speaker goes on: the few words were theirs, or said over them; they stay in it.
                keepSwitching()
            } else {
                confirmSwitch(finished)
            }
        }
        val said = settled.text.toString().trim()
        if (said.isNotEmpty() && !wordless) {
            if (token.speaker.isNotEmpty() && settled.speaker.isNotEmpty() && token.speaker != settled.speaker) {
                // Someone else, after a sentence or a clause (or after Soniox's end of one): now. In the
                // middle of one: once they have said a few syllables.
                if (!ended && said.last() !in CLAUSE_ENDS) return hold(token, finished)
                finish()?.let { finished.add(it) }
            } else if (startsAnotherLanguage(token)) {
                finish()?.let { finished.add(it) }
            }
        }
        ended = false
        settle(token)
        if (endsLongSpeech(token)) finish()?.let { finished.add(it) }
    }

    /** A settled word of another speaker in the middle of a sentence: held until they have said a few syllables, then theirs. */
    private fun hold(token: SonioxToken, finished: MutableList<Sentence>) {
        switching.add(token)
        if (switching.sumOf { TranscriptFilter.syllableCount(it.text) } < SWITCH_SYLLABLES) return
        confirmSwitch(finished)
        if (endsLongSpeech(token)) finish()?.let { finished.add(it) }
    }

    /** The words held were the speaker's own, or said over them: they stay in the sentence. */
    private fun keepSwitching() {
        for (word in switching) settle(word)
        settled.translation.append(switchingTranslation)
        settled.cover(switchingCovered)
        switching.clear()
        switchingTranslation.setLength(0)
        switchingCovered = null
    }

    /**
     * The few words of another speaker were theirs: the sentence before ends without them, and they begin
     * the next, with the translation that came after them.
     */
    private fun confirmSwitch(finished: MutableList<Sentence>) {
        val words = ArrayList(switching)
        val translation = switchingTranslation.toString()
        val covered = switchingCovered
        switching.clear()
        switchingTranslation.setLength(0)
        switchingCovered = null
        if (words.isEmpty()) return
        finish()?.let { finished.add(it) }
        for (word in words) settle(word)
        settled.translation.append(translation)
        settled.cover(covered)
    }

    /**
     * Soniox's end of sentence, with `splits`: after a full stop, or a turn ended on purpose (`<fin>`),
     * the sentence is done; in the middle of a thought, it is a pause.
     */
    private fun endSpoken(fin: Boolean, finished: MutableList<Sentence>) {
        if (switching.isNotEmpty()) confirmSwitch(finished)
        val said = settled.text.toString().trim()
        if (said.isEmpty()) return
        if (fin || endsSentence(said)) finish()?.let { finished.add(it) } else ended = true
    }

    private fun settle(token: SonioxToken) {
        add(token, settled)
        // Settled words of this sentence: what came before them, translations too, is settled.
        owner = settled.number
        // Normal sequential chunks finish the preceding preview. Metadata-only late chunks can
        // still find their completed turn in the separate bounded recent window.
        released.addAll(awaiting)
        awaiting.clear()
    }

    /**
     * Another language after a sentence or a clause of some length. A foreign word inside a sentence
     * ("好 OK 的", "gửi em cái quotation nhé") stays in it: no full stop or comma before it.
     */
    private fun startsAnotherLanguage(token: SonioxToken): Boolean {
        val said = settled.text.toString().trim()
        if (token.language.isEmpty() || settled.language.isEmpty() || token.language == settled.language) return false
        val last = said.lastOrNull() ?: return false
        return last in CLAUSE_ENDS && TranscriptFilter.syllableCount(said) >= 4
    }

    /**
     * A full stop ending a long speech, or a comma in a very long one (someone talking on for ten seconds
     * and more without a full stop): it is translated now, the rest goes on as a new sentence.
     */
    private fun endsLongSpeech(token: SonioxToken): Boolean {
        val syllables = TranscriptFilter.syllableCount(settled.text.toString())
        if (endsSentence(token.text)) return syllables >= 12
        val last = token.text.trim().lastOrNull() ?: return false
        return last in ",，、;；" && syllables >= 40
    }

    /**
     * A piece of translation: of the words just before it. After words held (another speaker's few, the
     * last settled): theirs, wherever they go. A settled piece follows the words settled last (`owner`),
     * which may be a sentence already cut; a guessed one, the words guessed before it in this message, or
     * else the settled ones. Without `splits`, the sentence being said. `saidEnd`: where the last word
     * before it in this message ends (none: the words it translates came in an earlier message, and end
     * where its sentence's settled words do).
     */
    private fun addTranslation(token: SonioxToken, guessing: Boolean, saidEnd: Int?) {
        fun matches(speaker: String, language: String): Boolean =
            (token.speaker.isEmpty() || speaker.isEmpty() || token.speaker == speaker) &&
                (token.sourceLanguage.isEmpty() || language.isEmpty() || token.sourceLanguage == language)
        if (switching.isNotEmpty() && matches(switching[0].speaker, switching[0].language)) {
            if (token.isFinal) {
                switchingTranslation.append(token.text)
                switchingCovered = saidEnd ?: switching.last().endMs
            } else {
                add(token, guess)
                guess.cover(saidEnd ?: switching.last().endMs)
            }
            return
        }
        var number = if (!splits || guessing || owner == 0) settled.number else owner
        val expected = if (number == settled.number) settled.sentence() else recent.firstOrNull { it.number == number }
        val activeSpeaker = if (guessing && guess.speaker.isNotEmpty()) guess.speaker else expected?.speaker ?: ""
        val activeLanguage = if (guessing && guess.language.isNotEmpty()) guess.language else expected?.language ?: ""
        if (!matches(activeSpeaker, activeLanguage)) {
            // Never attach another speaker's late translation to the currently visible speaker.
            // Only an unambiguous metadata match may override the stream-order association.
            val candidates = recent.filter { matches(it.speaker, it.language) }
            if (candidates.size != 1) return
            number = candidates.single().number
        }
        if (number != settled.number) {
            val index = awaiting.indexOfFirst { it.number == number }
            val recentIndex = recent.indexOfFirst { it.number == number }
            val waiting = if (index >= 0) awaiting[index] else recent.getOrNull(recentIndex) ?: return
            val covered = waiting.endMs
            if (token.isFinal) {
                val reached = covered?.let { maxOf(waiting.coveredMs ?: it, it) } ?: waiting.coveredMs
                val updated = waiting.copy(translation = waiting.translation + token.text, coveredMs = reached)
                if (index >= 0) awaiting[index] = updated
                if (recentIndex >= 0) recent[recentIndex] = updated
                if (index < 0) {
                    released.removeAll { it.number == number }
                    released.add(updated)
                }
            } else {
                if (index < 0 && released.none { it.number == number }) released.add(waiting)
                if (awaitingGuessNumber != number) awaitingGuess.setLength(0)
                awaitingGuess.append(token.text)
                awaitingGuessNumber = number
                awaitingGuessCovered = covered
            }
            return
        }
        if (token.isFinal) {
            add(token, settled)
            settled.cover(saidEnd ?: settled.endMs)
        } else {
            add(token, guess)
            guess.cover(saidEnd ?: guess.endMs ?: settled.endMs)
        }
    }

    private fun add(token: SonioxToken, sentence: Builder) {
        if (token.isTranslation) {
            sentence.translation.append(token.text)
            return
        }
        sentence.text.append(token.text)
        val syllables = TranscriptFilter.syllableCount(token.text)
        if (syllables > 0 && token.language.isNotEmpty()) sentence.syllables.merge(token.language, syllables, Int::plus)
        sentence.language = majority(sentence.syllables, sentence.language.ifEmpty { token.language })
        if (sentence.speaker.isEmpty()) sentence.speaker = token.speaker
        if (sentence.startMs == null) sentence.startMs = token.startMs
        token.endMs?.let { sentence.endMs = it }
    }

    companion object {
        private const val CLAUSE_ENDS = ".?!。？！…,，、;；:："
        /** Syllables another speaker says in the middle of a sentence before it is theirs. */
        private const val SWITCH_SYLLABLES = 3

        fun endsSentence(text: String): Boolean {
            val last = text.trim().lastOrNull() ?: return false
            return last in ".?!。？！…"
        }

        /** The language most syllables were said in; on a tie, the one it had. */
        fun majority(syllables: Map<String, Int>, first: String): String {
            var best = first
            var most = syllables[first] ?: 0
            for ((language, count) in syllables.toSortedMap()) {
                if (count > most) {
                    best = language
                    most = count
                }
            }
            return best
        }
    }
}

/**
 * Who is who in a meeting, over all of its Soniox sessions. Soniox numbers the voices of each session
 * from 1 again, so after a dropped connection or a pause its "1" may be someone else, and two people
 * came out under one number. The meeting keeps numbers of its own instead: a voice keeps its number for
 * as long as its session lasts, and a voice of a new session gets the next number nobody has had, never
 * one already given (the same person heard again after a pause may get a second number, which the user
 * can give the first one's name; two people never share one).
 *
 * `count`: how many voices the meeting has numbered so far (a meeting taken up again goes on from it).
 */
class SpeakerRoster(count: Int = 0) {
    /** Soniox's number in the session now open → the meeting's. */
    private val session = HashMap<String, String>()
    var count = count
        private set

    /** The room's session was opened again: Soniox numbers its speakers anew. */
    fun newSession() = session.clear()

    /**
     * One message's tokens, with the meeting's numbers in place of the session's. Only a settled word
     * gives a new voice its number: a guess Soniox takes back (it now and then gives a word to a voice
     * that was never there) leaves no gap, and shows under the number it would get.
     */
    fun number(tokens: List<SonioxToken>): List<SonioxToken> {
        for (token in tokens) {
            if (token.isFinal && token.speaker.isNotEmpty() && token.speaker !in session) {
                count += 1
                session[token.speaker] = count.toString()
            }
        }
        val guessed = LinkedHashMap<String, String>()
        return tokens.map { token ->
            if (token.speaker.isEmpty()) return@map token
            val number = session[token.speaker] ?: guessed.getOrPut(token.speaker) { (count + guessed.size + 1).toString() }
            if (number == token.speaker) token else token.copy(speaker = number)
        }
    }
}

/**
 * The user's own voice in what the room's Soniox session hears. The room is listened to during the
 * user's turns (Tôi nói) too, so a partner who answers meanwhile, or finishes a sentence as the button
 * goes down, is not lost; the user's words, which their own session translates, are taken out. In a turn
 * only a voice known to be a partner's passes: one heard saying a few syllables in another language than
 * Vietnamese outside the user's turns, more than it said in Vietnamese in them (a partner's "vâng", or the
 * user's first word given a partner's number, no longer made that partner the user for the rest of the
 * meeting).
 */
class MyVoiceFilter {
    private class Turn(val from: Double, var to: Double = Double.POSITIVE_INFINITY)

    /** The user's turns, in seconds of the room's sound (the last one open while it lasts). */
    private val turns = ArrayList<Turn>()
    /**
     * Syllables each of the room's voices (Soniox's speaker numbers) said in Vietnamese in the user's
     * turns, and in another language outside them.
     */
    private val mine = HashMap<String, Int>()
    private val theirs = HashMap<String, Int>()
    /** The last settled word was taken out: the settled translation after it goes too. */
    private var droppingSettled = false
    /** Translation chunks have no timestamps; explicit speaker identity outranks stream adjacency. */
    private val droppingBySpeaker = HashMap<String, Boolean>()

    fun began(at: Double) {
        if (turns.lastOrNull()?.to == Double.POSITIVE_INFINITY) return
        turns.add(Turn(at))
        if (turns.size > 20) turns.removeAt(0)
    }

    fun ended(at: Double) {
        for (turn in turns) if (turn.to == Double.POSITIVE_INFINITY) turn.to = at
    }

    /** The room's session was opened again: Soniox numbers its speakers anew. */
    fun newSession() {
        mine.clear()
        theirs.clear()
        droppingSettled = false
        droppingBySpeaker.clear()
    }

    /**
     * The room's tokens without the user's words said in their turns, and the translation of those words
     * (`origin`: where this session's sound begins in the turns' seconds).
     */
    fun filter(tokens: List<SonioxToken>, origin: Double): List<SonioxToken> {
        if (turns.isEmpty()) {
            for (token in tokens) {
                learn(token)
                if (token.isFinal && !token.isTranslation && token.speaker.isNotEmpty()) droppingBySpeaker[token.speaker] = false
            }
            return tokens
        }
        val kept = ArrayList<SonioxToken>()
        val currentSpeakers = HashMap(droppingBySpeaker)
        var dropping = droppingSettled
        for (token in tokens) {
            when {
                token.endsSentence -> kept.add(token)
                token.isTranslation -> {
                    val own = if (token.speaker.isEmpty()) dropping else currentSpeakers[token.speaker] ?: false
                    if (!own) kept.add(token)
                }
                else -> {
                    dropping = isMine(token, origin)
                    if (token.speaker.isNotEmpty()) {
                        currentSpeakers[token.speaker] = dropping
                        if (token.isFinal) droppingBySpeaker[token.speaker] = dropping
                    }
                    if (token.isFinal) droppingSettled = dropping
                    if (!dropping) kept.add(token)
                }
            }
        }
        return kept
    }

    private fun isMine(token: SonioxToken, origin: Double): Boolean {
        val start = token.startMs ?: run {
            learn(token)
            return false
        }
        val at = origin + start / 1000.0
        if (turns.none { at >= it.from - MARGIN && at <= it.to + MARGIN }) {
            learn(token)
            return false
        }
        if (token.language == Language.vietnamese.code) {
            if (token.isFinal && token.speaker.isNotEmpty()) mine.merge(token.speaker, TranscriptFilter.syllableCount(token.text), Int::plus)
            return true
        }
        val said = theirs[token.speaker] ?: 0
        return token.speaker.isEmpty() || said < KNOWN || said <= (mine[token.speaker] ?: 0)
    }

    /** A word outside the user's turns: a voice heard in another language is a partner's. */
    private fun learn(token: SonioxToken) {
        if (!token.isFinal || token.isTranslation || token.speaker.isEmpty() || token.language.isEmpty() ||
            token.language == Language.vietnamese.code
        ) return
        theirs.merge(token.speaker, TranscriptFilter.syllableCount(token.text), Int::plus)
    }

    companion object {
        /** Sound around a turn that is still the user's: the button pressed a moment after they began, and how far Soniox's times are off. */
        const val MARGIN = 0.3
        /** Syllables a voice says in another language outside the user's turns before it is a partner's. */
        const val KNOWN = 3
    }
}

/**
 * One Soniox session: sound goes in, and what was said comes back as text with its translation into
 * one language, word by word while the speaker is still talking. Used on `scope`'s thread only.
 */
class SonioxSession(
    private val apiKey: String,
    /** The language it translates into (Soniox's code). */
    val target: String,
    private val hints: List<String>,
    glossary: String,
    private val scope: CoroutineScope,
    /** Tells who said each word (the room's session; the user's turn is one person). */
    private val speakers: Boolean = false,
    /** What the talk is about, for Soniox's `general` context. */
    private val about: List<Pair<String, String>> = emptyList(),
    /** What is too long for a label (who the user is, a long topic), for Soniox's `text` context. */
    private val background: String = "",
    private val url: String = URL,
    /** The trade's terms, after the glossary's (see `SonioxEvent.glossary`). */
    extra: List<Pair<String, String>> = emptyList(),
) {
    companion object {
        const val URL = "wss://stt-rt.soniox.com/transcribe-websocket"

        /** Current supported realtime model. Do not retry a retired model on configuration errors. */
        val models = listOf("stt-rt-v6")
    }

    var onEvent: ((SonioxEvent) -> Unit)? = null
    var isOpen = false
        private set
    private val terms: Pair<List<String>, List<Pair<String, String>>> =
        SonioxEvent.glossary(glossary, intoVietnamese = target == Language.vietnamese.code, extra = extra)
    private var socket: WebSocket? = null
    private var closing = false
    @Volatile private var lastSent = 0L
    private var keepalive: Job? = null
    private var finishTimeout: Job? = null
    private var pingId = 0L

    fun open() {
        if (socket != null) return
        val request = Request.Builder().url(url).header("Authorization", "Bearer $apiKey").build()
        closing = false
        isOpen = true
        val ws = Http.sockets.newWebSocket(request, Listener())
        socket = ws
        sendText(SonioxEvent.configMessage(models.first(), target, hints, terms.first, terms.second, speakers, about, background))
        // Soniox ends a session that hears nothing for a while: a session not spoken to is kept open.
        keepalive?.cancel()
        keepalive = scope.launch {
            while (isActive) {
                delay(2000)
                if (System.currentTimeMillis() - lastSent >= 4000) sendText(SonioxEvent.pingMessage(++pingId))
            }
        }
    }

    /** 24 kHz mono PCM16, about 100 ms at a time. */
    fun send(pcm: ByteArray) {
        if (closing) return
        val ws = socket ?: return
        lastSent = System.currentTimeMillis()
        ws.send(pcm.toByteString())
    }

    /** The speaker stopped: what is still guessed is settled and translated now. */
    fun finalize() = sendText(SonioxEvent.FINALIZE_MESSAGE)

    /** End-of-audio is an empty TEXT frame. Keep receiving until finished:true, with a bounded drain. */
    fun finish() {
        val ws = socket ?: return
        if (closing) return
        closing = true
        isOpen = false
        keepalive?.cancel()
        keepalive = null
        ws.send("")
        finishTimeout?.cancel()
        finishTimeout = scope.launch {
            delay(10_000)
            if (socket === ws) {
                close()
                onEvent?.invoke(SonioxEvent.Closed)
            }
        }
    }

    /** Abandon this session (switching mode, replacing it, or after its graceful drain). */
    fun close() {
        keepalive?.cancel()
        keepalive = null
        finishTimeout?.cancel()
        finishTimeout = null
        val ws = socket
        socket = null
        closing = true
        isOpen = false
        ws?.close(1000, null)
    }

    private fun sendText(message: String) {
        if (closing) return
        val ws = socket ?: return
        lastSent = System.currentTimeMillis()
        ws.send(message)
    }

    private inner class Listener : WebSocketListener() {
        override fun onMessage(webSocket: WebSocket, text: String) {
            val events = SonioxEvent.parse(text)
            if (events.isEmpty()) return
            scope.launch {
                if (webSocket !== socket) return@launch
                for (event in events) {
                    onEvent?.invoke(event)
                    if (event == SonioxEvent.Finished && webSocket === socket) {
                        close()
                        onEvent?.invoke(SonioxEvent.Closed)
                        return@launch
                    }
                }
            }
        }

        override fun onMessage(webSocket: WebSocket, bytes: ByteString) = onMessage(webSocket, bytes.utf8())

        override fun onClosing(webSocket: WebSocket, code: Int, reason: String) {
            webSocket.close(1000, null)
            ended(webSocket, null, reason)
        }

        override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
            ended(webSocket, response?.code ?: 0, t.message ?: "")
        }

        private fun ended(webSocket: WebSocket, status: Int?, message: String) {
            scope.launch {
                if (webSocket !== socket) return@launch
                val wasClosing = closing
                finishTimeout?.cancel()
                finishTimeout = null
                socket = null
                isOpen = false
                keepalive?.cancel()
                keepalive = null
                if (!wasClosing) {
                    // Refused at the start: a wrong key, or no credit.
                    if (status in listOf(401, 402, 403, 429)) {
                        onEvent?.invoke(SonioxEvent.Failed(if (status == 403) 401 else status!!, ""))
                    } else {
                        onEvent?.invoke(SonioxEvent.Failed(-1, message))
                    }
                }
                onEvent?.invoke(SonioxEvent.Closed)
            }
        }
    }
}
