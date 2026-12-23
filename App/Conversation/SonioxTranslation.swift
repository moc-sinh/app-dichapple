import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

/// One piece of what Soniox heard: a word (or part of one) as it was said, or of its translation.
struct SonioxToken: Equatable {
    var text: String
    /// Settled: it will not change. Otherwise Soniox's guess so far, sent again (perhaps changed)
    /// with its next message.
    var isFinal: Bool
    /// Part of the translation, not of what was said.
    var isTranslation: Bool
    /// The language it is in ("vi", "zh"…), empty when not told.
    var language: String
    /// Who said it (Soniox's speaker number, "1", "2"…), empty when not told.
    var speaker = ""
    /// Where it begins and ends in the sound sent, in milliseconds (words said, not their translation).
    var startMs: Int?
    var endMs: Int?

    /// `<end>`: the speaker finished a sentence. `<fin>`: what was asked to be settled now is.
    var endsSentence: Bool { text == "<end>" || text == "<fin>" }
    /// `<fin>`: the turn was ended on purpose (the button let go, listening stopped).
    var isFin: Bool { text == "<fin>" }

    static func == (a: SonioxToken, b: SonioxToken) -> Bool {
        a.text == b.text && a.isFinal == b.isFinal && a.isTranslation == b.isTranslation && a.language == b.language
            && a.speaker == b.speaker
    }
}

/// What a Soniox session sends back, and what it is sent.
enum SonioxEvent: Equatable {
    case tokens([SonioxToken])
    /// How much of the sound sent Soniox has turned into settled words, and into words at all (settled
    /// or guessed), in milliseconds: told with each message, before its tokens.
    case processed(finalMs: Int, totalMs: Int)
    /// Everything sent has been answered; the session ends.
    case finished
    /// 401 a wrong key, 402 or 429 no credit left, 400 a request it does not take; -1 the network.
    case failed(code: Int, message: String)
    case closed

    static func parse(_ text: String) -> [SonioxEvent] {
        guard let data = text.data(using: .utf8),
              let object = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else { return [] }
        if object["error_code"] != nil || object["error_message"] != nil {
            let code = object["error_code"] as? Int ?? Int(object["error_code"] as? String ?? "") ?? 0
            return [.failed(code: code, message: object["error_message"] as? String ?? "")]
        }
        var events: [SonioxEvent] = []
        if let final = (object["final_audio_proc_ms"] as? NSNumber)?.intValue,
           let total = (object["total_audio_proc_ms"] as? NSNumber)?.intValue {
            events.append(.processed(finalMs: final, totalMs: total))
        }
        let list = object["tokens"] as? [Any]
        let tokens = (list ?? []).compactMap { element -> SonioxToken? in
            guard let token = element as? [String: Any],
                  let text = token["text"] as? String, !text.isEmpty else { return nil }
            let speaker = token["speaker"] as? String ?? (token["speaker"] as? Int).map(String.init) ?? ""
            return SonioxToken(text: text, isFinal: token["is_final"] as? Bool ?? false,
                               isTranslation: token["translation_status"] as? String == "translation",
                               language: token["language"] as? String ?? "", speaker: speaker,
                               startMs: token["start_ms"] as? Int, endMs: token["end_ms"] as? Int)
        }
        // An empty list too: Soniox's guesses, sent again whole in every message, are gone (taken back).
        if list != nil, !(tokens.isEmpty && object["finished"] as? Bool == true) { events.append(.tokens(tokens)) }
        if object["finished"] as? Bool == true { events.append(.finished) }
        return events
    }

    /// The session's first message: how the sound comes (24 kHz mono PCM16), the languages expected,
    /// the words to hear right, and what everything heard is translated into. Continuous rooms keep
    /// speaker history across pauses; explicit single-person turns retain endpoint detection.
    /// `speakers`: each word says who said it, so a room of several people is cut sentence by
    /// sentence, speaker by speaker (one sentence of two people translated together read as nonsense).
    /// `about`: what the talk is (its setting, domain, topic), for Soniox's `general` context: a few short
    /// labels, as its guide asks. `background`: what is too long for a label (who the user is, a long topic),
    /// for its `text` context.
    static func configMessage(target: String, hints: [String],
                              terms: [String], pairs: [(source: String, target: String)], speakers: Bool,
                              about: [(key: String, value: String)] = [], background: String = "") -> String {
        let expected = (hints + (speakers ? ["vi", "en", "zh", target] : [])).reduce(into: [String]()) {
            if !$1.isEmpty, !$0.contains($1) { $0.append($1) }
        }
        var config: [String: Any] = [
            "model": "stt-rt-v6",
            "audio_format": "pcm_s16le",
            "sample_rate": PCM.rate,
            "num_channels": 1,
            "language_hints": expected,
            "language_hints_strict": false,
            "enable_language_identification": true,
            "enable_endpoint_detection": !speakers,
            "translation": ["type": "one_way", "target_language": target],
        ]
        if speakers { config["enable_speaker_diarization"] = true }
        else { config["max_endpoint_delay_ms"] = 500 }
        var context: [String: Any] = [:]
        if !about.isEmpty { context["general"] = about.map { ["key": $0.key, "value": $0.value] } }
        if !background.isEmpty { context["text"] = background }
        if !terms.isEmpty { context["terms"] = terms }
        if !pairs.isEmpty { context["translation_terms"] = pairs.map { ["source": $0.source, "target": $0.target] } }
        if !context.isEmpty { config["context"] = context }
        let data = (try? JSONSerialization.data(withJSONObject: config, options: [.sortedKeys])) ?? Data()
        return String(decoding: data, as: UTF8.self)
    }

    static let keepaliveMessage = #"{"type":"keepalive"}"#
    /// Settles what is still guessed now, without waiting for more sound.
    static let finalizeMessage = #"{"type":"finalize"}"#
    /// Soniox ends the stream only for an empty text frame.
    static let endMessage = ""

    /// Soniox's code for a language (it writes Chinese one way).
    static func code(for language: Language) -> String {
        language.code == "zh-Hant" ? "zh" : language.code
    }

    /// Lao and Khmer are not among the languages Soniox hears and translates.
    static func hears(_ language: Language) -> Bool {
        !["lo", "km"].contains(language.code)
    }

    /// A topic up to this long is a label of the `general` context; a longer one is background (`text`).
    static let topicLabel = 80

    /// What Soniox is told about the talk (docs.soniox.com, "Context"): in `general`, two to eight short labels,
    /// the domain and the topic first of all; in `text`, the longer background, in the user's own words: a topic
    /// too long for a label, and who the user is (Cài đặt › Về bạn), which names their company and goods.
    static func about(trade: Bool, topic: String, profile: String) -> (general: [(key: String, value: String)], text: String) {
        func oneLine(_ text: String) -> String {
            text.split(whereSeparator: \.isNewline).map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }.joined(separator: " ")
        }
        var general = [(key: "setting", value: "Business meeting or talk between a Vietnamese professional and foreign partners")]
        if trade { general.append(Trade.about) }
        var background: [String] = []
        let topic = oneLine(topic)
        if topic.count > topicLabel {
            background.append("Chủ đề cuộc họp: " + String(topic.prefix(500)))
        } else if !topic.isEmpty {
            general.append((key: "topic", value: topic))
        }
        let profile = oneLine(profile)
        if !profile.isEmpty { background.append("Người dùng: " + String(profile.prefix(300))) }
        return (general, background.joined(separator: "\n"))
    }

    /// A glossary term as people say it. "cấp đông rời (IQF)" is said "cấp đông rời" or "IQF", never with its
    /// brackets: listed whole, Soniox waits for words that never come, and a translation told for them is never
    /// used. The name before the brackets, then what is inside when it is another name for it (one or two
    /// words: "IQF", "chanh dây"), not a remark ("đối diện Tân Thanh"). A bare syllable or pair of letters
    /// ("na", "PD") is left out: too common a sound to listen for.
    static func spokenForms(_ term: String) -> [String] {
        let text = term.replacingOccurrences(of: "（", with: "(").replacingOccurrences(of: "）", with: ")")
        var names = [text]
        if let open = text.firstIndex(of: "("), let close = text[open...].firstIndex(of: ")") {
            names = [String(text[..<open]) + " " + String(text[text.index(after: close)...]),
                     String(text[text.index(after: open)..<close])]
        }
        var forms: [String] = []
        for (index, name) in names.enumerated() {
            let words = name.split(separator: " ")
            let form = words.joined(separator: " ")
            guard !form.isEmpty, index == 0 || words.count <= 2, !forms.contains(form) else { continue }
            // Latin letters only: two of them are no word to listen for. Two Chinese characters are.
            if form.count < 3, form.unicodeScalars.allSatisfy({ $0.value < 0x2E80 }) { continue }
            forms.append(form)
        }
        return forms
    }

    /// How much of Soniox's context the glossary takes at most (characters, with the JSON around each):
    /// Soniox refuses a context over about 10,000 (8,000 tokens), and the setting, the topic and who
    /// the user is go in it too.
    static let termsRoom = 2_000
    static let pairsRoom = 4_500

    /// The glossary's lines ("báo giá = 报价"): every term is a word to hear right, and each pair with
    /// one Vietnamese side says how it is translated, from Vietnamese (`intoVietnamese` false) or into it.
    /// Then `extra` (the trade's terms) while there is room: the partners' word to hear for the room's
    /// session (into Vietnamese), the Vietnamese for the user's.
    static func glossary(_ text: String, intoVietnamese: Bool, extra: [(vietnamese: String, other: String)] = [])
        -> (terms: [String], pairs: [(source: String, target: String)]) {
        var terms: [String] = []
        var pairs: [(source: String, target: String)] = []
        var termsLeft = termsRoom
        var pairsLeft = pairsRoom
        // A word to hear: as it is said, and with a letter in it (Soniox's guide: no numbers, codes or prices).
        func term(_ written: String) {
            for word in spokenForms(written) {
                let cost = word.count + 3
                guard word.count <= 40, cost <= termsLeft, !terms.contains(word),
                      word.unicodeScalars.contains(where: { CharacterSet.letters.contains($0) }) else { continue }
                terms.append(word)
                termsLeft -= cost
            }
        }
        // Each way the source is said gets the translation. The partners read theirs without brackets; the
        // user's Vietnamese keeps them ("Pò Chài (đối diện Tân Thanh)" says where it is).
        func pair(vietnamese: String, other: String) {
            let target = intoVietnamese ? vietnamese : spokenForms(other).first ?? other
            for source in spokenForms(intoVietnamese ? other : vietnamese) {
                let cost = source.count + target.count + 25
                guard cost <= pairsLeft, !pairs.contains(where: { $0.source == source }) else { continue }
                pairs.append((source: source, target: target))
                pairsLeft -= cost
            }
        }
        for line in text.split(whereSeparator: \.isNewline) {
            let sides = line.split(separator: "=").map { $0.trimmingCharacters(in: .whitespaces) }
            sides.forEach(term)
            guard sides.count == 2, !sides[0].isEmpty, !sides[1].isEmpty else { continue }
            let marked = sides.map(LanguageDetector.hasVietnameseMarks)
            guard marked[0] != marked[1] else { continue }
            let (vietnamese, other) = marked[0] ? (sides[0], sides[1]) : (sides[1], sides[0])
            pair(vietnamese: vietnamese, other: other)
        }
        for (vietnamese, other) in extra {
            term(intoVietnamese ? other : vietnamese)
            pair(vietnamese: vietnamese, other: other)
        }
        return (terms, pairs)
    }
}

/// What one Soniox session has heard, cut into sentences: the one being said (its settled words,
/// then Soniox's guess at the rest, shown as they come) and those finished.
///
/// With `splits` (the app makes each sentence's translation itself, with GPT), a sentence also ends
/// where another person starts speaking, where the language changes, and after a long speech's full
/// stop, without waiting for Soniox's end of sentence: in a room where people talk on without
/// pausing, Soniox's sentences ran into one another, several speakers and languages in one. Soniox's
/// end of sentence ends one only after a full stop (or a question mark…): one in the middle of a
/// thought ("如果你们订五百台，… 我们可以给百分之五") is a pause, and what follows is the same
/// sentence; the model ends it after a quiet moment. A word or two of another speaker in the middle
/// of a sentence (a word Soniox gave to the wrong person, or "对" said over the speaker) cuts it only
/// once that speaker has said three syllables; when the first speaker goes on, they stay in it.
///
/// Continuous rooms set `diarized`: every finalized speaker change starts its own turn, including
/// short interjections. Translation chunks can arrive later and have no source timestamps, so the
/// speaker and an unambiguous source turn anchor their destination (`awaiting`). An ambiguous
/// delayed chunk stays unassigned; it must not become another person's statement. Individual
/// streams without diarization retain their sequential source/translation handling.
///
/// A sentence's language is the one most of its syllables were said in, not its first word's: "Dạ,
/// 王总，我们下周一确认订单" is Chinese, and "OK，那我们下周一确认" too.
struct SonioxTranscript {
    struct Sentence: Equatable {
        var text = ""
        var translation = ""
        /// The language most of it was said in, empty when not told.
        var language = ""
        /// Who said it (Soniox's speaker number), empty when not told.
        var speaker = ""
        /// Counts the session's sentences, so a finished one can be found again.
        var number = 0
        /// Where its words begin and end in the session's sound (milliseconds), when told.
        var startMs: Int?
        var endMs: Int?
        /// Where the words its translation has come for so far end (each piece of translation follows
        /// the words it translates): the words after it are still untranslated.
        var coveredMs: Int?
        /// Syllables said in each language.
        var syllables: [String: Int] = [:]

        var isEmpty: Bool { text.isEmpty && translation.isEmpty }

        static func == (a: Sentence, b: Sentence) -> Bool {
            a.text == b.text && a.translation == b.translation && a.language == b.language && a.speaker == b.speaker
        }
    }

    /// What it is translated into.
    let target: String
    /// Cut by speaker, language and sentence as it is said (see above).
    var splits = false
    /// A continuous room has trustworthy finalized speaker IDs. Keep every speaker's turn, even
    /// a brief interjection, and use translation speaker metadata instead of guessing its owner.
    var diarized = false
    private var settled = Sentence()
    private var guess = Sentence()
    /// `splits`: settled words of another speaker in the middle of a sentence, not yet three
    /// syllables, and the settled translation that came after them (theirs, wherever they go).
    private var switching: [SonioxToken] = []
    private var switchingTranslation = ""
    private var switchingCovered: Int?
    /// The speaker finished the sentence (without `splits`), or paused in the middle of one (with
    /// `splits`: no full stop yet); its translation may still be on its way.
    private(set) var ended = false
    /// `splits`: finished sentences whose translation may still be coming (the one whose words
    /// settled last), and those whose translation came in full with the last message.
    private var awaiting: [Sentence] = []
    private var released: [Sentence] = []
    /// Soniox's guess at the translation of a finished sentence, and which one.
    private var awaitingGuess = ""
    private var awaitingGuessNumber = 0
    private var awaitingGuessCovered: Int?
    private var speakerGuesses: [Int: (text: String, covered: Int?)] = [:]
    private var guessedSpeakers: Set<String> = []
    /// Once a translation has an unambiguous source turn, later chunks of that speaker can follow
    /// it across response frames. A new source turn by that speaker invalidates the association.
    private var sourceBySpeaker: [String: Int] = [:]
    private var translationBySpeaker: [String: Int] = [:]
    /// The sentence of the words settled last (0: none yet): the next settled piece of translation is its.
    private var owner = 0
    private var nextNumber = 1
    /// Where the words settled last end in the sound sent (seconds), for how far Soniox lags.
    private(set) var settledEnd: Double?

    init(target: String) {
        self.target = target
        settled.number = nextNumber
    }

    /// The sentence being said, as far as it is known.
    var current: Sentence {
        var sentence = settled
        for word in switching { Self.add(word, to: &sentence) }
        sentence.translation += switchingTranslation
        Self.cover(&sentence, to: switchingCovered)
        sentence.text += guess.text
        sentence.translation += guess.translation
        Self.cover(&sentence, to: guess.coveredMs)
        for (language, count) in guess.syllables { sentence.syllables[language, default: 0] += count }
        sentence.language = Self.majority(sentence.syllables, first: sentence.language.isEmpty ? guess.language : sentence.language)
        if sentence.speaker.isEmpty { sentence.speaker = guess.speaker }
        if hasMixedSpeakers { sentence.speaker = "" }
        if sentence.startMs == nil { sentence.startMs = guess.startMs }
        if let end = guess.endMs { sentence.endMs = end }
        return sentence
    }

    /// One message's tokens; returns the sentences it finished.
    mutating func take(_ tokens: [SonioxToken]) -> [Sentence] {
        var finished: [Sentence] = []
        // The guesses come again whole in every message.
        guess = Sentence()
        awaitingGuess = ""
        awaitingGuessCovered = nil
        speakerGuesses = [:]
        guessedSpeakers = []
        released = []
        /// A guessed word came in this message: guessed translation after it is of the words being said.
        var guessing = false
        /// Where the last word of this message ends: a piece of translation after it has come for it.
        var saidEnd: Int?
        var messageSources: Set<Int> = []
        for token in tokens {
            if token.endsSentence {
                guard token.isFinal else { continue }
                if splits { endSpoken(fin: token.isFin, into: &finished) } else { ended = true }
                continue
            }
            if token.isTranslation {
                if diarized { addSpeakerTranslation(token, sources: messageSources, after: saidEnd) }
                else { addTranslation(token, guessing: guessing, after: saidEnd) }
                continue
            }
            if let end = token.endMs { saidEnd = end }
            if token.isFinal, let end = token.endMs { settledEnd = max(settledEnd ?? 0, Double(end) / 1000) }
            if splits {
                if token.isFinal {
                    settleSplit(token, into: &finished)
                    messageSources.insert(owner)
                } else {
                    Self.add(token, to: &guess)
                    if !token.speaker.isEmpty { guessedSpeakers.insert(token.speaker) }
                    guessing = true
                }
                continue
            }
            // Words said after the end begin the next sentence.
            if ended, let sentence = finish() { finished.append(sentence) }
            if token.isFinal {
                settle(token)
            } else {
                Self.add(token, to: &guess)
                guessing = true
            }
        }
        // Without `splits`, an ended sentence is done once nothing of it is guessed and its
        // translation is in (or it needs none: said in the language it is translated into).
        if !splits {
            let translated = !settled.translation.isEmpty || settled.language == target
                || settled.text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            if ended, guess.isEmpty, translated, let sentence = finish() { finished.append(sentence) }
        }
        return finished
    }

    /// The finished sentences still getting Soniox's translation, and those whose last piece came
    /// with the last message, with what has come of it.
    var previews: [Sentence] {
        (released + awaiting).map { sentence in
            var preview = sentence
            if sentence.number == awaitingGuessNumber {
                preview.translation += awaitingGuess
                Self.cover(&preview, to: awaitingGuessCovered)
            }
            if let pending = speakerGuesses[sentence.number] {
                preview.translation += pending.text
                Self.cover(&preview, to: pending.covered)
            }
            preview.translation = preview.translation.trimmingCharacters(in: .whitespacesAndNewlines)
            return preview
        }
    }

    /// Something shown is Soniox's guess (words or translation): a message without it takes it back.
    var showsGuess: Bool { !guess.isEmpty || !awaitingGuess.isEmpty || !speakerGuesses.isEmpty }

    /// Guessed speaker labels can change. A provisional caption spanning several people is shown
    /// without a speaker label and is never handed to GPT as one person's sentence.
    var hasMixedSpeakers: Bool {
        guard diarized else { return false }
        var speakers = guessedSpeakers
        if !settled.text.isEmpty, !settled.speaker.isEmpty { speakers.insert(settled.speaker) }
        return speakers.count > 1
    }

    /// Words of the sentence being said are still Soniox's guess: its speaker goes on (or someone else
    /// begins). A pause is not ended until they settle: ended with them, the words came again as the
    /// next sentence once settled.
    var hasGuess: Bool { !guess.text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }

    /// The user began to speak (Tôi nói): the room's speaker has stopped, as at Soniox's end of a
    /// sentence, which Soniox does not send while the user talks on (it hears their turn too). Not while
    /// words of it are still guessed: they settle first.
    mutating func endHere() -> [Sentence] {
        guard splits, !hasGuess else { return [] }
        var finished: [Sentence] = []
        endSpoken(fin: false, into: &finished)
        return finished
    }

    /// Ends the sentence being said, with what is known of it (nil when nothing is).
    mutating func finish() -> Sentence? {
        // A word or two of another speaker at its very end stay in it.
        keepSwitching()
        var sentence = current
        let settledTranslation = settled.translation
        let settledCovered = settled.coveredMs
        settled = Sentence()
        guess = Sentence()
        ended = false
        nextNumber += 1
        settled.number = nextNumber
        sentence.text = sentence.text.trimmingCharacters(in: .whitespacesAndNewlines)
        sentence.translation = sentence.translation.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !sentence.isEmpty else { return nil }
        // The translation of its last words may still come (unless none is needed). Only what Soniox
        // settled is kept: its guess at the rest comes again in its next message, settled or guessed.
        if splits, owner == sentence.number, !sentence.text.isEmpty, sentence.language != target {
            var kept = sentence
            kept.translation = settledTranslation.trimmingCharacters(in: .whitespacesAndNewlines)
            kept.coveredMs = settledCovered
            awaiting.append(kept)
            while awaiting.count > (diarized ? 16 : 2) { awaiting.removeFirst() }
        }
        return sentence
    }

    /// Ends the sentence with its settled words only, Soniox's guesses at the rest left out: the
    /// session is gone, and the sound of those words is sent again to the next one.
    mutating func finishSettled() -> Sentence? {
        guess = Sentence()
        guessedSpeakers = []
        return finish()
    }

    /// A settled word, with `splits`: it may end the sentence before it (another speaker, another
    /// language, a long speech's full stop), or wait to tell a word or two of another speaker.
    private mutating func settleSplit(_ token: SonioxToken, into finished: inout [Sentence]) {
        let wordless = !token.text.contains(where: { $0.isLetter || $0.isNumber })
        if diarized {
            let changedSpeaker = !wordless && !settled.text.isEmpty && !settled.speaker.isEmpty
                && !token.speaker.isEmpty && token.speaker != settled.speaker
            if changedSpeaker || startsAnotherLanguage(token) {
                if let sentence = finish() { finished.append(sentence) }
            }
            ended = false
            settle(token)
            if endsLongSpeech(token), let sentence = finish() { finished.append(sentence) }
            return
        }
        if !switching.isEmpty {
            if token.speaker == switching[0].speaker || wordless { return hold(token, into: &finished) }
            if token.speaker.isEmpty || token.speaker == settled.speaker {
                // The speaker goes on: the few words were theirs, or said over them; they stay in it.
                keepSwitching()
            } else {
                confirmSwitch(into: &finished)
            }
        }
        let said = settled.text.trimmingCharacters(in: .whitespacesAndNewlines)
        if !said.isEmpty, !wordless {
            if !token.speaker.isEmpty, !settled.speaker.isEmpty, token.speaker != settled.speaker {
                // Someone else, after a sentence or a clause (or after Soniox's end of one): now.
                // In the middle of one: once they have said a few syllables.
                guard ended || said.last.map({ Self.clauseEnds.contains($0) }) == true else {
                    return hold(token, into: &finished)
                }
                if let sentence = finish() { finished.append(sentence) }
            } else if startsAnotherLanguage(token), let sentence = finish() {
                finished.append(sentence)
            }
        }
        ended = false
        settle(token)
        if endsLongSpeech(token), let sentence = finish() { finished.append(sentence) }
    }

    /// A settled word of another speaker in the middle of a sentence: held until they have said a
    /// few syllables, then theirs.
    private mutating func hold(_ token: SonioxToken, into finished: inout [Sentence]) {
        switching.append(token)
        let said = switching.reduce(0) { $0 + TranscriptFilter.syllableCount($1.text) }
        guard said >= Self.switchSyllables else { return }
        confirmSwitch(into: &finished)
        if endsLongSpeech(token), let sentence = finish() { finished.append(sentence) }
    }

    /// The words held were the speaker's own, or said over them: they stay in the sentence.
    private mutating func keepSwitching() {
        for word in switching { settle(word) }
        settled.translation += switchingTranslation
        Self.cover(&settled, to: switchingCovered)
        switching = []
        switchingTranslation = ""
        switchingCovered = nil
    }

    /// The few words of another speaker were theirs: the sentence before ends without them, and they
    /// begin the next, with the translation that came after them.
    private mutating func confirmSwitch(into finished: inout [Sentence]) {
        let words = switching
        let translation = switchingTranslation
        let covered = switchingCovered
        switching = []
        switchingTranslation = ""
        switchingCovered = nil
        guard !words.isEmpty else { return }
        if let sentence = finish() { finished.append(sentence) }
        for word in words { settle(word) }
        settled.translation += translation
        Self.cover(&settled, to: covered)
    }

    /// Soniox's end of sentence, with `splits`: after a full stop, or a turn ended on purpose
    /// (`<fin>`), the sentence is done; in the middle of a thought, it is a pause.
    private mutating func endSpoken(fin: Bool, into finished: inout [Sentence]) {
        if !switching.isEmpty { confirmSwitch(into: &finished) }
        let said = settled.text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !said.isEmpty else { return }
        if fin || Self.endsSentence(said) {
            if let sentence = finish() { finished.append(sentence) }
        } else {
            ended = true
        }
    }

    private mutating func settle(_ token: SonioxToken) {
        Self.add(token, to: &settled)
        // Settled words of this sentence: what came before them, translations too, is settled.
        owner = settled.number
        if diarized, !token.speaker.isEmpty, sourceBySpeaker[token.speaker] != settled.number {
            sourceBySpeaker[token.speaker] = settled.number
            translationBySpeaker[token.speaker] = nil
        }
        if !diarized {
            released += awaiting
            awaiting = []
        }
    }

    /// Another language after a sentence or a clause of some length. A foreign word inside a
    /// sentence ("好 OK 的", "gửi em cái quotation nhé") stays in it: no full stop or comma before it.
    private func startsAnotherLanguage(_ token: SonioxToken) -> Bool {
        let said = settled.text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !token.language.isEmpty, !settled.language.isEmpty, token.language != settled.language,
              let last = said.last, Self.clauseEnds.contains(last) else { return false }
        return TranscriptFilter.syllableCount(said) >= 4
    }

    /// A full stop ending a long speech, or a comma in a very long one (someone talking on for ten
    /// seconds and more without a full stop): it is translated now, the rest goes on as a new sentence.
    private func endsLongSpeech(_ token: SonioxToken) -> Bool {
        let syllables = TranscriptFilter.syllableCount(settled.text)
        if Self.endsSentence(token.text) { return syllables >= 12 }
        guard let last = token.text.trimmingCharacters(in: .whitespacesAndNewlines).last else { return false }
        return ",，、;；".contains(last) && syllables >= 40
    }

    static func endsSentence(_ text: String) -> Bool {
        guard let last = text.trimmingCharacters(in: .whitespacesAndNewlines).last else { return false }
        return ".?!。？！…".contains(last)
    }

    private static let clauseEnds = ".?!。？！…,，、;；:："
    /// Syllables another speaker says in the middle of a sentence before it is theirs.
    private static let switchSyllables = 3

    /// Translated tokens have no source timestamps, and chunks need not align one for one. A
    /// delayed translation may belong to an earlier speaker. Only use an unambiguous speaker or
    /// one source turn in this message; otherwise keep the original caption without guessing.
    private mutating func addSpeakerTranslation(_ token: SonioxToken, sources: Set<Int>, after saidEnd: Int?) {
        var candidates = awaiting
        if !current.text.isEmpty { candidates.append(current) }
        if !token.speaker.isEmpty {
            candidates = candidates.filter { $0.speaker == token.speaker }
        }
        let inMessage = candidates.filter { sources.contains($0.number) }
        if inMessage.count == 1 {
            candidates = inMessage
        } else if !token.speaker.isEmpty, let anchored = translationBySpeaker[token.speaker],
                  sourceBySpeaker[token.speaker] == anchored {
            candidates = candidates.filter { $0.number == anchored }
        }
        guard candidates.count == 1, let sentence = candidates.first else { return }
        if !sentence.speaker.isEmpty { translationBySpeaker[sentence.speaker] = sentence.number }
        // Source timestamps belong to their own turn, never to the last other speaker in this
        // response. A final translation cannot claim to cover source words still provisional.
        let covered = sentence.number == settled.number
            ? (token.isFinal ? settled.endMs : guess.endMs ?? settled.endMs) : sentence.endMs
        if sentence.number == settled.number {
            if token.isFinal {
                guard !settled.text.isEmpty else { return }
                settled.translation += token.text
                Self.cover(&settled, to: covered)
            } else {
                guess.translation += token.text
                Self.cover(&guess, to: covered)
            }
        } else if let index = awaiting.firstIndex(where: { $0.number == sentence.number }) {
            if token.isFinal {
                awaiting[index].translation += token.text
                Self.cover(&awaiting[index], to: covered)
            } else {
                let old = speakerGuesses[sentence.number]?.text ?? ""
                speakerGuesses[sentence.number] = (old + token.text, covered)
            }
        }
    }

    /// A piece of translation: of the words just before it. A settled piece follows the words settled
    /// last (`owner`), which may be a sentence already cut; a guessed one, the words guessed before it
    /// in this message, or else the settled ones. Without `splits`, the sentence being said.
    /// `saidEnd`: where the last word before it in this message ends (none: the words it translates
    /// came in an earlier message, and end where its sentence's settled words do).
    private mutating func addTranslation(_ token: SonioxToken, guessing: Bool, after saidEnd: Int?) {
        // After words held (another speaker's few, the last settled): theirs, wherever they go.
        if !switching.isEmpty {
            if token.isFinal {
                switchingTranslation += token.text
                switchingCovered = saidEnd ?? switching.last?.endMs
            } else {
                Self.add(token, to: &guess)
                Self.cover(&guess, to: saidEnd ?? switching.last?.endMs)
            }
            return
        }
        let number = !splits || guessing || owner == 0 ? settled.number : owner
        if number != settled.number {
            // A cut sentence's: the one waiting for it (one let go of is gone, and the piece with it).
            guard let index = awaiting.firstIndex(where: { $0.number == number }) else { return }
            let covered = saidEnd ?? awaiting[index].endMs
            if token.isFinal {
                awaiting[index].translation += token.text
                Self.cover(&awaiting[index], to: covered)
            } else {
                awaitingGuess += token.text
                awaitingGuessNumber = number
                awaitingGuessCovered = covered
            }
            return
        }
        if token.isFinal {
            Self.add(token, to: &settled)
            Self.cover(&settled, to: saidEnd ?? settled.endMs)
        } else {
            Self.add(token, to: &guess)
            Self.cover(&guess, to: saidEnd ?? guess.endMs ?? settled.endMs)
        }
    }

    /// The translation has come for the words up to `end`.
    private static func cover(_ sentence: inout Sentence, to end: Int?) {
        guard let end else { return }
        sentence.coveredMs = max(sentence.coveredMs ?? end, end)
    }

    private static func add(_ token: SonioxToken, to sentence: inout Sentence) {
        if token.isTranslation {
            sentence.translation += token.text
            return
        }
        sentence.text += token.text
        let syllables = TranscriptFilter.syllableCount(token.text)
        if syllables > 0, !token.language.isEmpty { sentence.syllables[token.language, default: 0] += syllables }
        sentence.language = majority(sentence.syllables, first: sentence.language.isEmpty ? token.language : sentence.language)
        if sentence.speaker.isEmpty { sentence.speaker = token.speaker }
        if sentence.startMs == nil { sentence.startMs = token.startMs }
        if let end = token.endMs { sentence.endMs = end }
    }

    /// The language most syllables were said in; on a tie, the one it had.
    static func majority(_ syllables: [String: Int], first: String) -> String {
        var best = first
        var most = syllables[first] ?? 0
        for (language, count) in syllables.sorted(by: { $0.key < $1.key }) where count > most {
            best = language
            most = count
        }
        return best
    }
}

/// The user's own voice in what the room's Soniox session hears. The room is listened to during the
/// user's turns (Tôi nói) too, so a partner who answers meanwhile, or finishes a sentence as the
/// button goes down, is not lost; the user's words, which their own session translates, are taken
/// out. In a turn only a voice known to be a partner's passes: one heard saying a few syllables in
/// another language than Vietnamese outside the user's turns, more than it said in Vietnamese in
/// them (a partner's "vâng", or the user's first word given a partner's number, no longer made that
/// partner the user for the rest of the meeting).
struct MyVoiceFilter {
    /// The user's turns, in seconds of the room's sound (the last one open while it lasts).
    private(set) var turns: [(from: Double, to: Double)] = []
    /// Syllables each of the room's voices (Soniox's speaker numbers) said in Vietnamese in the user's
    /// turns, and in another language outside them.
    private var mine: [String: Int] = [:]
    private var theirs: [String: Int] = [:]
    /// The last settled word was taken out: the settled translation after it goes too.
    private var droppingSettled = false
    private var droppingSpeaker: [String: Bool] = [:]
    /// Sound around a turn that is still the user's: the button pressed a moment after they began,
    /// and how far Soniox's times are off.
    static let margin = 0.3
    /// Syllables a voice says in another language outside the user's turns before it is a partner's.
    static let known = 3

    mutating func began(at: Double) {
        guard turns.last?.to != .infinity else { return }
        turns.append((at, .infinity))
        if turns.count > 20 { turns.removeFirst() }
    }

    mutating func ended(at: Double) {
        for index in turns.indices where turns[index].to == .infinity { turns[index].to = at }
    }

    /// The room's session was opened again: Soniox numbers its speakers anew.
    mutating func newSession() {
        mine = [:]
        theirs = [:]
        droppingSettled = false
        droppingSpeaker = [:]
    }

    /// The room's tokens without the user's words said in their turns, and the translation of those
    /// words (`origin`: where this session's sound begins in the turns' seconds).
    mutating func filter(_ tokens: [SonioxToken], origin: Double) -> [SonioxToken] {
        guard !turns.isEmpty else {
            for token in tokens { learn(token) }
            return tokens
        }
        var kept: [SonioxToken] = []
        var dropping = droppingSettled
        for token in tokens {
            if token.endsSentence {
                kept.append(token)
            } else if token.isTranslation {
                let own = token.speaker.isEmpty ? dropping : droppingSpeaker[token.speaker] ?? dropping
                if !own { kept.append(token) }
            } else {
                dropping = isMine(token, origin: origin)
                if token.isFinal {
                    droppingSettled = dropping
                    if !token.speaker.isEmpty { droppingSpeaker[token.speaker] = dropping }
                }
                if !dropping { kept.append(token) }
            }
        }
        return kept
    }

    private mutating func isMine(_ token: SonioxToken, origin: Double) -> Bool {
        guard let start = token.startMs else {
            learn(token)
            return false
        }
        let at = origin + Double(start) / 1000
        guard turns.contains(where: { at >= $0.from - Self.margin && at <= $0.to + Self.margin }) else {
            learn(token)
            return false
        }
        if token.language == Language.vietnamese.code {
            if token.isFinal, !token.speaker.isEmpty {
                mine[token.speaker, default: 0] += TranscriptFilter.syllableCount(token.text)
            }
            return true
        }
        let said = theirs[token.speaker] ?? 0
        return token.speaker.isEmpty || said < Self.known || said <= mine[token.speaker] ?? 0
    }

    /// A word outside the user's turns: a voice heard in another language is a partner's.
    private mutating func learn(_ token: SonioxToken) {
        guard token.isFinal, !token.isTranslation, !token.speaker.isEmpty, !token.language.isEmpty,
              token.language != Language.vietnamese.code else { return }
        theirs[token.speaker, default: 0] += TranscriptFilter.syllableCount(token.text)
    }
}

/// Who is who in a meeting, over all of its Soniox sessions. Soniox numbers the voices of each
/// session from 1 again, so after a dropped connection or a pause its "1" may be someone else, and
/// two people came out under one number. The meeting keeps numbers of its own instead: a voice
/// keeps its number for as long as its session lasts, and a voice of a new session gets the next
/// number nobody has had, never one already given (the same person heard again after a pause may
/// get a second number, which the user can give the first one's name; two people never share one).
struct SpeakerRoster: Equatable {
    /// Soniox's number in the session now open → the meeting's.
    private var session: [String: String] = [:]
    /// How many voices the meeting has numbered so far.
    private(set) var count: Int

    /// `count`: the voices a meeting taken up again already has.
    init(count: Int = 0) { self.count = count }

    /// The room's session was opened again: Soniox numbers its speakers anew.
    mutating func newSession() { session = [:] }

    /// One message's tokens, with the meeting's numbers in place of the session's. Only a settled
    /// word gives a new voice its number: a guess Soniox takes back (it now and then gives a word to
    /// a voice that was never there) leaves no gap, and shows under the number it would get.
    mutating func number(_ tokens: [SonioxToken]) -> [SonioxToken] {
        for token in tokens where token.isFinal && !token.speaker.isEmpty && session[token.speaker] == nil {
            count += 1
            session[token.speaker] = String(count)
        }
        var guessed: [String: String] = [:]
        return tokens.map { token in
            guard !token.speaker.isEmpty else { return token }
            var token = token
            if let known = session[token.speaker] {
                token.speaker = known
            } else {
                let number = guessed[token.speaker] ?? String(count + guessed.count + 1)
                guessed[token.speaker] = number
                token.speaker = number
            }
            return token
        }
    }
}

/// One Soniox session: sound goes in, and what was said comes back as text with its translation
/// into one language, word by word while the speaker is still talking. Two-way talk needs one per
/// direction. Used on the main queue only: what the socket says is handled there too.
final class SonioxSession {
    /// The language it translates into (Soniox's code).
    let target: String
    /// Called on the main queue.
    var onEvent: ((SonioxEvent) -> Void)?
    var isOpen: Bool { wire.isOpen }
    private let apiKey: String
    private let hints: [String]
    private let glossary: (terms: [String], pairs: [(source: String, target: String)])
    /// Tells who said each word (the room's session; the user's turn is one person).
    private let speakers: Bool
    private let about: [(key: String, value: String)]
    private let background: String
    private let wire: ConversationSocketSession
    private var keepalive: Timer?

    /// `extra`: the trade's terms, after the glossary's (see `SonioxEvent.glossary`).
    init(apiKey: String, target: String, hints: [String], glossary: String, extra: [(vietnamese: String, other: String)] = [],
         speakers: Bool, about: [(key: String, value: String)] = [], background: String = "",
         makeSocket: @escaping (URLRequest) -> ConversationSocket = ConversationSocketSession.makeSocket) {
        self.apiKey = apiKey
        self.target = target
        self.hints = hints
        self.speakers = speakers
        self.about = about
        self.background = background
        self.glossary = SonioxEvent.glossary(glossary, intoVietnamese: target == Language.vietnamese.code, extra: extra)
        // ConversationModel can queue up to 15 seconds of already captured PCM on reconnect.
        self.wire = ConversationSocketSession(maxPendingFrames: 192, maxPendingBytes: 1024 * 1024,
                                              waitsForConfiguration: false, makeSocket: makeSocket)
        wire.onText = { [weak self] text in self?.received(text) }
        wire.onFailure = { [weak self] status, error in
            if [401, 402, 403, 429].contains(status) {
                self?.onEvent?(.failed(code: status == 403 ? 401 : status, message: ""))
            } else {
                self?.onEvent?(.failed(code: -1, message: error.localizedDescription))
            }
        }
        wire.onClosed = { [weak self] in
            self?.stopKeepalive()
            self?.onEvent?(.closed)
        }
    }

    func open() {
        guard !wire.isOpen, let url = URL(string: "wss://stt-rt.soniox.com/transcribe-websocket") else { return }
        wire.open(url: url, apiKey: apiKey, configuration: SonioxEvent.configMessage(target: target, hints: hints,
                                                terms: glossary.terms, pairs: glossary.pairs, speakers: speakers,
                                                about: about, background: background))
        guard wire.isOpen else { return }
        stopKeepalive()
        // Common run loop modes also keep the stream alive while the user scrolls the transcript.
        let timer = Timer(timeInterval: 2, repeats: true) { [weak self] _ in
            self?.wire.keepAlive(SonioxEvent.keepaliveMessage, afterIdleSeconds: 8)
        }
        RunLoop.main.add(timer, forMode: .common)
        keepalive = timer
    }

    deinit {
        keepalive?.invalidate()
    }

    /// 24 kHz mono PCM16, about 100 ms at a time.
    func send(audio pcm: Data) {
        guard wire.acceptsAudio(pcm) else { return }
        wire.send(.data(pcm))
    }

    /// The speaker stopped: what is still guessed is settled and translated now.
    func finalize() {
        wire.send(.string(SonioxEvent.finalizeMessage))
    }

    /// Asks for what is still on its way (an empty message), then ends the session.
    func close() {
        stopKeepalive()
        wire.close(after: SonioxEvent.endMessage)
    }

    /// Stops immediately without reusing incomplete results.
    func cancel() {
        stopKeepalive()
        wire.cancel()
    }

    private func stopKeepalive() {
        keepalive?.invalidate()
        keepalive = nil
    }

    private func received(_ text: String) {
        for event in SonioxEvent.parse(text) {
            guard wire.isConfigured else { return }
            switch event {
            case .failed(let code, let message):
                let failure = SonioxEvent.failed(code: code == 403 ? 401 : code, message: message)
                wire.finish(reporting: { [weak self] in self?.onEvent?(failure) })
                return
            case .finished:
                onEvent?(event)
                wire.finish()
                return
            default:
                onEvent?(event)
            }
        }
    }
}
