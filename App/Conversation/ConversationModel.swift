import Foundation
import Observation
#if canImport(UIKit)
import UIKit
#endif

/// Runs on the audio queue: cuts what the others say into sentences, keeps what the user says
/// while the Tôi nói button is down, and in live mode passes the sound on as it comes. Everything it
/// reports goes to the main queue. Sendable because it is only ever used on that one queue (its
/// callbacks are set before listening starts).
final class Listener: @unchecked Sendable {
    private var segmenter: SpeechSegmenter
    /// The last moments of sound, so the user's first syllable is kept even when the button goes
    /// down as they start speaking.
    private var recent: [Int16] = []
    private var mine: [Int16]?
    /// Pieces of the user's turn already given (a long turn goes piece by piece).
    private var minePieces = 0
    private var chunk: [Int16] = []
    private var sinceLevel = 0
    /// Live mode: the sound itself is wanted.
    let streams: Bool
    var onUtterance: ((SpeechSegmenter.Utterance) -> Void)?
    /// What the user said while holding the button: the whole turn, or a long turn piece by piece
    /// (`first` and `last` piece of the turn).
    var onMine: ((_ samples: [Int16], _ first: Bool, _ last: Bool) -> Void)?
    var onLevel: ((Double, Bool) -> Void)?
    /// The sound just heard (about a tenth of a second, as the microphone gives it), whether someone is
    /// speaking in it, and whether a sound some way above the room's noise is (a far or quiet voice, or
    /// what echo cancelling left of the phone's).
    var onChunk: ((Data, Bool, Bool) -> Void)?

    private static let recentSamples = PCM.rate * 3 / 10
    /// Live mode sends the sound as soon as there is this much of it (a fiftieth of a second).
    private static let smallestChunk = PCM.rate / 50
    /// A turn longer than this goes on as it is said, a piece at a time (cut at a breath), so
    /// its translation is ready soon after the button goes up.
    private static let longestPiece = PCM.rate * 20

    init(silence: Double, streams: Bool) {
        // Ten seconds at most: a room that talks on is translated as it goes, not 15 s late.
        segmenter = SpeechSegmenter(silence: silence, maxLength: 10)
        self.streams = streams
    }

    func take(_ samples: [Int16]) {
        if mine != nil {
            mine?.append(contentsOf: samples)
            if (mine?.count ?? 0) >= Self.longestPiece { giveMine(last: false) }
        } else {
            for utterance in segmenter.push(samples) { deliver(utterance) }
        }
        recent.append(contentsOf: samples)
        if recent.count > Self.recentSamples { recent.removeFirst(recent.count - Self.recentSamples) }
        if streams {
            chunk.append(contentsOf: samples)
            // All of it at once. It went in even tenths of a second, and the end of each of the
            // microphone's pieces waited a tenth of a second for the next.
            if chunk.count >= Self.smallestChunk {
                let data = PCM.data(chunk[...])
                chunk = []
                let speech = mine != nil || segmenter.speaking
                let audible = segmenter.audible
                DispatchQueue.main.async { [weak self] in self?.onChunk?(data, speech, audible) }
            }
        }
        sinceLevel += samples.count
        if sinceLevel >= PCM.rate / 10 {
            sinceLevel = 0
            let level = PCM.dbfs(samples.suffix(PCM.rate / 10))
            let speaking = mine != nil || segmenter.speaking
            DispatchQueue.main.async { [weak self] in self?.onLevel?(level, speaking) }
        }
    }

    /// The button went down: what the others were saying goes out, and from now on (and the
    /// moment before, unless that was the phone's own voice) the sound is the user's.
    func beginMine() {
        guard mine == nil else { return }
        let phoneSpoke = segmenter.muted
        if let utterance = segmenter.flush() { deliver(utterance) }
        mine = phoneSpoke ? [] : recent
        minePieces = 0
    }

    func endMine() {
        giveMine(last: true)
    }

    /// The turn so far: all of it at the end, otherwise up to its last breath (the rest stays
    /// for the next piece).
    private func giveMine(last: Bool) {
        guard let held = mine else { return }
        let split = last ? held.count : SpeechSegmenter.split(held)
        let piece = Array(held[..<split])
        mine = last ? nil : Array(held[split...])
        let first = minePieces == 0
        minePieces += 1
        DispatchQueue.main.async { [weak self] in self?.onMine?(piece, first, last) }
    }

    func mute() {
        if let utterance = segmenter.mute() { deliver(utterance) }
    }

    func unmute() { segmenter.unmute() }

    func setSilence(_ seconds: Double) { segmenter.silence = seconds }

    func flush() {
        endMine()
        if let utterance = segmenter.flush() { deliver(utterance) }
        // The last moment of sound goes too: it may end the last word.
        if streams, !chunk.isEmpty {
            let data = PCM.data(chunk[...])
            DispatchQueue.main.async { [weak self] in self?.onChunk?(data, false, false) }
        }
        chunk = []
    }

    private func deliver(_ utterance: SpeechSegmenter.Utterance) {
        DispatchQueue.main.async { [weak self] in self?.onUtterance?(utterance) }
    }

    /// Made outside the main actor: the audio queue calls it.
    nonisolated static func sink(_ listener: Listener) -> ([Int16]) -> Void {
        { samples in listener.take(samples) }
    }
}

/// The calls to OpenAI (and the iPhone's and Google's voices), replaceable in a test.
@available(macOS 14.0, *)
struct ConversationServices {
    var transcribe: (_ apiKey: String, _ wav: Data, _ prompt: String) async throws -> SpeechServices.Transcript
    /// `spare`: asked again while the first request hangs, on a connection of its own.
    var translate: (_ apiKey: String, _ text: String, _ target: Language, _ context: SpokenContext,
                    _ model: TranslationModel, _ spare: Bool) async throws -> Translation
    /// 24 kHz mono PCM16 of `text`, in `language`. `heard` gets it as it is made (OpenAI's and the
    /// iPhone's voices; Google's comes whole), so reading begins before the end is made.
    var speak: (_ apiKey: String, _ text: String, _ voice: String, _ language: Language,
                _ heard: @escaping @Sendable (Data) -> Void) async throws -> Data
    /// Opens the connection to OpenAI before a sentence needs it (every 45 s at most), so no
    /// translation waits for the network's handshakes.
    var warmUp: () -> Void = { Translator.warmUp() }

    static let openAI = ConversationServices(
        transcribe: { try await SpeechServices(apiKey: $0).transcribe(wav: $1, prompt: $2) },
        translate: { try await Translator(apiKey: $0, model: $4, spare: $5).translateSpoken($1, to: $2, context: $3) },
        speak: { apiKey, text, voice, language, heard in
            if let google = GoogleVoice.name(of: voice), let googleKey = SharedStore.googleKey {
                do {
                    return try await GoogleVoice(apiKey: googleKey).speak(text, voice: google, language: language.code)
                } catch GoogleVoice.Failure.unsupported {
                    return try await AppleVoice.pcm(text, language: language.code, heard: heard)
                }
            }
            // A Google voice without its key reads with the iPhone's until the key is there.
            if !ConversationModel.isOpenAIVoice(voice) { return try await AppleVoice.pcm(text, language: language.code, heard: heard) }
            return try await SpeechServices(apiKey: apiKey).speak(text, voice: voice, language: language, heard: heard)
        })
}

/// The Hội thoại tab, for a meeting or a conversation with foreign partners.
///
/// While it runs, everything the others say comes up as Vietnamese text (Vietnamese speakers as
/// they spoke), and with Đọc to it is also read aloud through the speaker; Chỉ chữ only shows it.
/// When the user wants to speak, they hold the Tôi nói button (or tap it, and tap again at the
/// end): what they say is translated into the partners' language and read aloud in the voice chosen.
///
/// How it translates (Cách dịch):
/// - Chính xác: each sentence is recognised and translated once it ends (2–3 s), with the
///   glossary and the meeting's context; several at once, shown in the order they were said.
/// - Dịch liền: OpenAI's live speech translation, text (and voice) as the others speak, cut into
///   sentences, each translated again by GPT for the text; the user's words come out in the
///   partners' language while they speak.
/// - Soniox: Soniox's live recognition and translation, text word by word as people speak (a
///   fraction of Dịch liền's price). With an OpenAI key, sentences are cut speaker by speaker and
///   each is translated again by GPT with the meeting's context before it is read aloud.
///
/// A room that talks on is not let to run ahead of the voice: it reads faster while behind, and an
/// old sentence with newer ones waiting is left on the screen unread. The speed log (menu ⋯) says
/// how long each step of each sentence took, for a real meeting that felt slow.
@available(macOS 14.0, *)
@MainActor @Observable
final class ConversationModel {
    enum Engine: String, CaseIterable, Identifiable {
        case accurate, live, soniox
        var id: String { rawValue }
        var title: String {
            switch self {
            case .accurate: return "Chính xác (sau mỗi câu)"
            case .live: return "Dịch liền (ngay khi nói)"
            case .soniox: return "Soniox: dịch liền, rẻ nhất"
            }
        }

        /// The sound goes to a live session as it is heard (not sentence by sentence).
        var streams: Bool { self != .accurate }
    }

    /// How the others' words are translated (the user's own always use the app's translation model).
    enum Quality: String, CaseIterable, Identifiable {
        case economy, best
        var id: String { rawValue }
        var title: String { self == .economy ? "Tiết kiệm · GPT-6 Luna" : "Chuẩn nhất · GPT-6.1 Sol" }
        var model: TranslationModel { self == .economy ? .luna : .sol }
    }

    /// How large the translations are written, for a phone lying on the table. Kept by number:
    /// `small` came after the others.
    enum TextSize: Int, CaseIterable, Identifiable {
        case small = 3, medium = 0, large = 1, extraLarge = 2
        var id: Int { rawValue }
        var title: String {
            switch self {
            case .small: return "Nhỏ"
            case .medium: return "Vừa"
            case .large: return "Lớn"
            case .extraLarge: return "Rất lớn"
            }
        }
    }

    struct Entry: Identifiable, Equatable {
        enum State: Equatable {
            /// Live captions still coming in.
            case hearing
            case recognizing
            case translating
            case done
            case failed(String)
        }

        let id: UUID
        let at: Date
        /// Said by the user with the Tôi nói button (translated and read aloud).
        let mine: Bool
        /// What it was spoken in ("vi", "zh"…), empty until known.
        var language: String
        var text: String
        var translation: String
        /// What it is translated into.
        var target: String
        var state: State
        /// Who said it, as Soniox tells the room's speakers apart ("1", "2"…); empty when not told.
        var speaker = ""

        var isVietnamese: Bool { language == Language.vietnamese.code }
    }

    /// The transcript as it is shown: sentences one person said one after another (the user's turn
    /// cut in pieces, a speaker Soniox told apart talking on) in one block, under their name once.
    /// The others' sentences with no speaker told (Chính xác, Dịch liền) each stand alone: two in a
    /// row may be two people.
    static func blocks(_ entries: [Entry]) -> [[Entry]] {
        var blocks: [[Entry]] = []
        for entry in entries {
            if let block = blocks.last, let last = block.last, block.count < blockSize,
               last.mine == entry.mine, last.speaker == entry.speaker, entry.mine || !entry.speaker.isEmpty,
               last.target == entry.target, last.language.isEmpty || entry.language.isEmpty || last.language == entry.language,
               entry.at.timeIntervalSince(last.at) < blockGap {
                blocks[blocks.count - 1].append(entry)
            } else {
                blocks.append([entry])
            }
        }
        return blocks
    }

    /// A block holds this many sentences at most, each said within this long of the one before (seconds).
    static let blockSize = 6
    static let blockGap = 60.0

    private enum Keys {
        /// A new key: the others' words are no longer read aloud unless chosen again (most meetings
        /// want the text, and their voice held up the user's).
        static let readAloud = "conversation.readOthersAloud"
        static let showsOriginal = "conversation.showsOriginal"
        static let trade = "conversation.trade"
        static let engine = "conversation.engine"
        static let partner = "conversation.partner"
        static let silence = "conversation.silence"
        static let voice = "conversation.voice"
        static let quality = "conversation.quality"
        static let textSize = "conversation.textSize"
        static let topic = "conversation.topic"
    }

    // MARK: Settings, kept between launches (this app's own defaults: the keyboard never needs them)

    /// Đọc to: the others' words are read aloud in Vietnamese too. Chỉ chữ: only shown.
    var readAloud: Bool {
        didSet {
            defaults.set(readAloud, forKey: Keys.readAloud)
            if running, readAloud != oldValue { cancelEchoIfNeeded() }
        }
    }
    var engine: Engine { didSet { defaults.set(engine.rawValue, forKey: Keys.engine) } }
    /// `Language.autoCode`: the language the others spoke last.
    var partnerCode: String { didSet { defaults.set(partnerCode, forKey: Keys.partner) } }
    /// The pause that ends someone's sentence.
    var silence: Double {
        didSet {
            defaults.set(silence, forKey: Keys.silence)
            let seconds = silence
            if let listener { audio.queue.async { listener.setSilence(seconds) } }
        }
    }
    var voice: String { didSet { defaults.set(voice, forKey: Keys.voice) } }
    var quality: Quality { didSet { defaults.set(quality.rawValue, forKey: Keys.quality) } }
    var textSize: TextSize { didSet { defaults.set(textSize.rawValue, forKey: Keys.textSize) } }
    /// The words as said, under their translation.
    var showsOriginal: Bool { didSet { defaults.set(showsOriginal, forKey: Keys.showsOriginal) } }
    /// The user's trade (frozen seafood, meat and fruit, `Trade`): its terms go to GPT at once, to
    /// Soniox from the next time listening starts.
    var trade: Bool { didSet { defaults.set(trade, forKey: Keys.trade) } }
    /// What the meeting is about, in the user's words ("báo giá máy CNC với nhà cung cấp Thâm Quyến"):
    /// GPT is told with every sentence, Soniox when listening starts, and it goes in the minutes.
    private(set) var topic: String

    func setTopic(_ text: String) {
        let topic = String(text.trimmingCharacters(in: .whitespacesAndNewlines).prefix(Self.longestTopic))
        self.topic = topic
        defaults.set(topic, forKey: Keys.topic)
        meeting.topic = topic.isEmpty ? nil : topic
        log(nil, topic.isEmpty ? "Bỏ chủ đề cuộc họp" : "Chủ đề cuộc họp: \(TranscriptFilter.syllableCount(topic)) âm tiết")
    }

    static let longestTopic = 200

    static let silenceChoices: [Double] = [0.4, 0.6, 0.8, 1.0, 1.2, 1.4]
    /// The iPhone's own voice: free, made on the phone, less natural than OpenAI's.
    nonisolated static let iPhoneVoice = "iphone"
    static let voices: [(id: String, name: String)] = [
        ("marin", "Marin (nữ, OpenAI)"), ("cedar", "Cedar (nam, OpenAI)"),
        (GoogleVoice.id(GoogleVoice.female), "Aoede (nữ, Google)"), (GoogleVoice.id(GoogleVoice.male), "Charon (nam, Google)"),
        (iPhoneVoice, "Giọng iPhone (miễn phí)"),
    ]

    /// Made by OpenAI with the OpenAI key, and paid by the minute (the iPhone's and Google's are not).
    nonisolated static func isOpenAIVoice(_ voice: String) -> Bool { voice != iPhoneVoice && GoogleVoice.name(of: voice) == nil }

    // MARK: State

    private(set) var entries: [Entry] = []
    private(set) var running = false
    private(set) var starting = false
    /// 0…1, for the meter.
    private(set) var level: Double = 0
    private(set) var hearsSpeech = false
    private(set) var startedAt: Date?
    var problem: String?
    private(set) var micDenied = false
    /// The Tôi nói button is down: what the microphone hears is the user.
    private(set) var talking = false
    /// The phone is reading a translation aloud; `speakingMine`: the user's.
    private(set) var speaking = false
    private(set) var speakingMine = false
    private(set) var interrupted = false
    private(set) var summarizing = false
    /// The language the others spoke last (for "Tự động").
    private(set) var detectedPartner: Language?
    private(set) var meeting = Meeting()

    @ObservationIgnored var services = ConversationServices.openAI
    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private let hasAccess: @MainActor () -> Bool
    @ObservationIgnored private let permission: @MainActor () async -> Bool
    @ObservationIgnored private let personalKey: @MainActor () -> String?
    @ObservationIgnored private let openAudio: @MainActor (AudioIO, Bool) throws -> Void
    @ObservationIgnored private let liveSession: @MainActor (String, String) -> LiveSession
    @ObservationIgnored private let saveMeeting: @MainActor (Meeting) -> Void
    @ObservationIgnored private var startGeneration = 0
    @ObservationIgnored private var workGeneration = 0
    @ObservationIgnored private var summaryJob: Task<(text: String, usage: TokenUsage?, model: TranslationModel), Error>?
    @ObservationIgnored private var jobs: [UUID: Task<Void, Never>] = [:]
    private(set) var closingCapture = false
    var finishingCapture: Bool { closingCapture || draining }
    @ObservationIgnored private let audio = AudioIO()
    @ObservationIgnored private var listener: Listener?
    @ObservationIgnored private var apiKey: String?
    @ObservationIgnored private var wantsToTalk = false
    /// Something loud enough was said in the user's current turn.
    @ObservationIgnored private var heardThisTurn = false
    @ObservationIgnored private var waiting: [(id: UUID, samples: [Int16], mine: Bool)] = []
    @ObservationIgnored private var inFlight = 0
    /// Sound of sentences that could not be recognised (no network), to try again.
    @ObservationIgnored private var unrecognised: [UUID: [Int16]] = [:]
    @ObservationIgnored private var echo = EchoGuard()
    @ObservationIgnored private var speechChain: Task<Void, Never>?
    @ObservationIgnored private var speechGeneration = 0
    @ObservationIgnored private var playingAloud = 0
    @ObservationIgnored private var playingMine = 0
    @ObservationIgnored private var liveToVietnamese: LiveSession?
    @ObservationIgnored private var liveToPartner: LiveSession?
    /// The entry being heard live, per side (true: the others'), and when it last grew.
    @ObservationIgnored private var captions: [Bool: (id: UUID, last: Date)] = [:]
    /// Dịch liền's captions cut into sentences (true: the others'), and each caption's entry.
    @ObservationIgnored private var liveCaptions: [Bool: LiveCaptions] = [:]
    @ObservationIgnored private var liveEntries: [Bool: [Int: UUID]] = [:]
    @ObservationIgnored private var partnerTailUntil = Date.distantPast
    /// The button just went up: the sound said just before is still on its way, and goes to the
    /// user's session until then (it went to the room's, and the user's last syllable was lost:
    /// "…được không" read as "…được", a question as a yes).
    @ObservationIgnored private var mineTailUntil = Date.distantPast
    /// The user's voice taken out of what the room's Soniox session hears in their turns.
    @ObservationIgnored private var myVoice = MyVoiceFilter()
    /// The meeting's own numbers for the room's voices, kept over every Soniox session of it.
    @ObservationIgnored private var roster = SpeakerRoster()
    @ObservationIgnored private var liveRetries = 0
    @ObservationIgnored private var sonioxToVietnamese: SonioxSession?
    @ObservationIgnored private var sonioxToPartner: SonioxSession?
    /// The sound lately sent to each side's Soniox session (true: the others'), and where in it each
    /// session's sound begins: a session that drops is followed by one sent again what the first had
    /// not settled, and what was said meanwhile (it was lost).
    @ObservationIgnored private var trails: [Bool: SoundTrail] = [:]
    @ObservationIgnored private var origins: [Bool: Double] = [:]
    @ObservationIgnored private var replayFrom: [Bool: Double] = [:]
    /// Listening stopped with Soniox: its sessions settle what they heard, and their last words and
    /// translations still come in, two seconds at most (they were lost when the sessions closed at
    /// once). The sides whose sessions have answered.
    private var draining = false
    @ObservationIgnored private var drained: Set<Bool> = []
    @ObservationIgnored private var drainTask: Task<Void, Never>?
    /// What each Soniox session has heard (true: the others'), cut into sentences.
    @ObservationIgnored private var transcripts: [Bool: SonioxTranscript] = [:]
    /// Dịch liền: the others' sound is sent while someone speaks, not while the room is quiet.
    @ObservationIgnored private var othersGate = LiveGate()
    /// Seconds sent to Dịch liền and not yet in the meeting's cost (added a sentence at a time,
    /// not ten times a second).
    @ObservationIgnored private var unbilledLive = 0.0
    /// Voices already made: Đọc lại plays them at once, without paying again.
    @ObservationIgnored private var voiceCache = VoiceCache()
    @ObservationIgnored private var aloneTask: Task<Void, Never>?
    /// Soniox sentences GPT is translating, by their number in the transcript (true: the others').
    @ObservationIgnored private var sonioxEntries: [Bool: [Int: UUID]] = [:]
    /// Seconds of sound sent to each Soniox session (true: the others'), for how far it lags.
    @ObservationIgnored private var sonioxSent: [Bool: Double] = [:]
    /// When the last of it was sent (`Self.now`'s clock).
    @ObservationIgnored private var sonioxSentAt: [Bool: Double] = [:]
    /// Entries already read aloud: one read from Soniox's translation is not read again for GPT's.
    @ObservationIgnored private var voiced: Set<UUID> = []
    /// Counts the others' sentences queued to be read, so one can tell how many wait behind it.
    @ObservationIgnored private var theirsQueued = 0
    /// Counts the user's sentences given to be read: an older sentence of the others' is not read
    /// before them.
    @ObservationIgnored private var mineQueued = 0
    @ObservationIgnored private var lastDropNote = Date.distantPast
    @ObservationIgnored private var speedLog = SpeedLog()
    /// Soniox sentences being said or translated: when they were said, and how soon their words and
    /// their first translation showed, for the speed log.
    @ObservationIgnored private var heardTimes: [UUID: HeardTime] = [:]
    /// GPT's translation of the room's sentence while it is still being said (dịch trước). Soniox's own
    /// translation follows the words it has settled, which in a noisy room of several people can be
    /// seconds after they were said: the text fell behind the speaker. When words have waited on the
    /// screen a moment for their translation, or the speaker pauses, GPT translates the sentence so far
    /// (guessed words too); whichever translation has come further shows, and when the sentence ends as
    /// GPT was asked it, that answer is its final translation at once.
    @ObservationIgnored private var ahead: [UUID: Ahead] = [:]
    /// How far behind the sound sent Soniox's room session has heard, and settled, lately (seconds), for
    /// the speed log every half minute.
    @ObservationIgnored private var sonioxLags = SonioxLags()
    /// A gap in token delivery is not a pause while the microphone still hears someone speaking.
    @ObservationIgnored private var roomSpeechAt = Date.distantPast

    /// The sound sent to one side's Soniox sessions lately, a tenth of a second at a time, each with
    /// where it begins in all the sound that side was sent.
    private struct SoundTrail {
        private(set) var chunks: [(at: Double, data: Data)] = []
        /// Seconds of sound that side was sent, all its sessions together.
        private(set) var end = 0.0
        /// Long enough for a session to be opened again a few times.
        static let kept = 15.0

        mutating func add(_ data: Data) {
            chunks.append((end, data))
            end += PCM.seconds(data)
            while let first = chunks.first, end - first.at > Self.kept { chunks.removeFirst() }
        }

        /// The sound from `position` on, from the tenth of a second it falls in.
        func since(_ position: Double) -> [(at: Double, data: Data)] {
            chunks.filter { $0.at + PCM.seconds($0.data) > position }
        }
    }

    /// Seconds into a Soniox session's sound: where a sentence's words begin and end, and how much
    /// had been sent when its words, then its first translation, showed. And how late its words, and
    /// Soniox's and GPT's translations of them, came at worst: the sound sent after a word when it, or
    /// a translation reaching it, showed.
    private struct HeardTime {
        var start: Double?
        var end: Double?
        var shown: Double?
        var translated: Double?
        var covered: Double?
        var newest: Double?
        var wordsLate = 0.0
        var sonioxLate = 0.0
        var gptLate: Double?
    }

    /// GPT's translation of a room sentence still being said, by its entry.
    private struct Ahead {
        /// The words asked, while GPT translates them.
        var asked: String?
        var task: Task<Void, Never>?
        /// GPT's latest translation, of which words, and where they end in the session's sound (ms).
        var answer: (translation: String, text: String, endMs: Int)?
        /// Soniox's translation of the sentence as last told, and where the words it reaches end.
        var soniox: (translation: String, coveredMs: Int?)?
        /// GPT's is the translation shown: the next is asked as soon as this one is in.
        var showing = false
        var asks = 0
        /// When the sentence's words came, by where they end (ms): how long the first word without a
        /// translation has been on the screen.
        var seen: [(endMs: Int, at: Double)] = []
    }

    /// The room's Soniox session, over the last half minute: how far behind the sound sent it has
    /// heard (the network, and Soniox keeping up) and settled (its guesses waiting to be sure).
    private struct SonioxLags {
        var since = 0.0
        var count = 0
        var heard = 0.0
        var heardMost = 0.0
        var settled = 0.0
        var settledMost = 0.0
        /// GPT asked to translate ahead, and how long its answers took.
        var asks = 0
        var answers = 0
        var answering = 0.0
    }

    /// Sentences recognised and translated at once: a busy meeting does not fall behind.
    private static let parallel = 4
    /// The others' sentence whose voice is this late (seconds after its translation), with newer
    /// ones waiting, is left on the screen unread: the voice keeps up with the room.
    private static let stale = 6.0
    /// GPT this slow to answer is asked again alongside (a phone network can stall one connection
    /// for many seconds): the first answer is taken. Luna answers a sentence in about a second.
    private static let lunaPatience = 2.5
    private static let solPatience = 5.0
    /// The meeting's latest sentences GPT gets with each one: enough for a meeting of four people
    /// and more to still hold each one's last words (who "he" and "that price" are).
    private static let contextLines = 12
    /// How long the sound after the button goes up is still the user's turn.
    private static let mineTail = 0.35
    /// A Soniox sentence paused without a full stop ends once its speaker has said nothing more for
    /// this long: a thought said in two breaths ("if you order five hundred, … we give five percent")
    /// is translated as one.
    private static let pauseEnds = 1.2
    /// Seconds before each try to open a dropped Soniox session again.
    private static let reconnectDelays: [Double] = [0, 0.5, 1, 2, 3, 5, 5, 5]
    /// The room's words wait this long on the screen for Soniox's translation before GPT is asked to
    /// translate ahead. GPT gets this long to answer, and is asked at most this many times a sentence.
    private static let aheadWait = 1.2
    private static let aheadPatience = 4.0
    private static let aheadAsks = 12
    /// Soniox's translation shows again instead of GPT's once it reaches this far past it (ms).
    private static let aheadMargin = 1_500

    init(defaults: UserDefaults = .standard, hasAccess: @escaping @MainActor () -> Bool = { true },
         permission: @escaping @MainActor () async -> Bool = { await AudioIO.requestPermission() },
         personalKey: @escaping @MainActor () -> String? = { SharedStore.apiKey },
         liveSession: @escaping @MainActor (String, String) -> LiveSession = { LiveSession(apiKey: $0, language: $1) },
         saveMeeting: @escaping @MainActor (Meeting) -> Void = { MeetingStore.save($0) },
         openAudio: @escaping @MainActor (AudioIO, Bool) throws -> Void = { try $0.start(echoCancelling: $1) }) {
        self.defaults = defaults
        self.hasAccess = hasAccess
        self.permission = permission
        self.personalKey = personalKey
        self.openAudio = openAudio
        self.liveSession = liveSession
        self.saveMeeting = saveMeeting
        readAloud = defaults.object(forKey: Keys.readAloud) as? Bool ?? false
        engine = Engine(rawValue: defaults.string(forKey: Keys.engine) ?? "") ?? .accurate
        partnerCode = defaults.string(forKey: Keys.partner) ?? Language.autoCode
        let savedSilence = defaults.double(forKey: Keys.silence)
        silence = Self.silenceChoices.contains(savedSilence) ? savedSilence : 0.8
        let savedVoice = defaults.string(forKey: Keys.voice) ?? ""
        voice = Self.voices.contains { $0.id == savedVoice } ? savedVoice : "marin"
        quality = Quality(rawValue: defaults.string(forKey: Keys.quality) ?? "") ?? .economy
        textSize = TextSize(rawValue: defaults.integer(forKey: Keys.textSize)) ?? .medium
        showsOriginal = defaults.object(forKey: Keys.showsOriginal) as? Bool ?? true
        trade = defaults.object(forKey: Keys.trade) as? Bool ?? true
        topic = defaults.string(forKey: Keys.topic) ?? ""
        if !topic.isEmpty { meeting.topic = topic }
        audio.onInterruption = { [weak self] began in
            guard let self, self.running else { return }
            self.interrupted = began
        }
        if defaults.bool(forKey: "conversationDemo") { fillDemo() }
    }

    /// The language the user's words are translated into: the one chosen, or with "Tự động" the
    /// one the others spoke last.
    var partnerLanguage: Language {
        if partnerCode != Language.autoCode, let chosen = Language.named(partnerCode) { return chosen }
        return detectedPartner ?? Language.named(SharedStore.lastPartnerCode) ?? Language.all[0]
    }

    /// OpenAI's live translation speaks 13 languages; Thai, Lao, Khmer, Malay and Arabic are not among them.
    var liveSpeaksPartner: Bool { LiveSession.outputCode(for: partnerLanguage) != nil }

    /// Soniox hears and translates neither Lao nor Khmer: a meeting in them goes through Chính xác.
    var sonioxHearsPartner: Bool { SonioxEvent.hears(partnerLanguage) }

    private var sonioxCannotHear: String {
        "Soniox chưa nghe được \(partnerLanguage.name). Đổi Cách dịch sang Chính xác, hoặc chọn ngôn ngữ khác (menu ⋯)."
    }

    // MARK: Start and stop

    func start() async {
        guard !running, !starting, !closingCapture, !draining, hasAccess(), !Task.isCancelled else { return }
        startGeneration += 1
        let attempt = startGeneration
        let generation = workGeneration
        problem = nil
        // Soniox hears and translates by itself: the OpenAI key is only for its voices and summaries.
        let key: String
        if engine == .soniox {
            guard SharedStore.sonioxKey != nil else {
                problem = "Chưa có key Soniox. Dán key trong Cài đặt › Soniox, hoặc đổi Cách dịch (menu ⋯)."
                return
            }
            guard sonioxHearsPartner else {
                problem = sonioxCannotHear
                return
            }
            key = personalKey() ?? ""
            if key.isEmpty, Self.isOpenAIVoice(voice) { voice = Self.iPhoneVoice }
        } else {
            guard let openAIKey = personalKey() else {
                problem = TranslateError.noKey.errorDescription
                return
            }
            key = openAIKey
        }
        starting = true
        defer { if attempt == startGeneration { starting = false } }
        let granted = await permission()
        guard attempt == startGeneration, valid(generation), !Task.isCancelled else { return }
        guard granted else {
            micDenied = true
            problem = "MSTrans chưa được dùng micro. Bật trong Cài đặt › MSTrans › Micro."
            return
        }
        micDenied = false
        apiKey = key
        if !key.isEmpty { services.warmUp() }
        let listener = Listener(silence: silence, streams: engine.streams)
        listener.onUtterance = { [weak self] utterance in
            guard let self, self.acceptsAudio(generation: generation, attempt: attempt) else { return }
            self.heard(utterance)
        }
        listener.onMine = { [weak self] samples, first, last in
            guard let self, self.acceptsAudio(generation: generation, attempt: attempt) else { return }
            self.said(samples, first: first, last: last)
        }
        listener.onLevel = { [weak self] level, speaking in
            guard let self, self.acceptsAudio(generation: generation, attempt: attempt) else { return }
            self.heard(level: level, speaking: speaking)
        }
        listener.onChunk = { [weak self] data, speech, audible in
            guard let self, self.acceptsAudio(generation: generation, attempt: attempt) else { return }
            self.stream(data, speech: speech, audible: audible)
        }
        self.listener = listener
        audio.onSamples = Listener.sink(listener)
        do {
            try openAudio(audio, echoCancelling)
        } catch {
            problem = error.localizedDescription
            self.listener = nil
            return
        }
        running = true
        interrupted = false
        startedAt = Date()
        if meeting.lines.isEmpty { meeting.started = Date() }
        Self.keepAwake(true)
        if engine == .live { openLive() }
        if engine == .soniox { openSoniox() }
        if wantsToTalk { talk(true) }
        warmUpGoogle()
        log(nil, "Bắt đầu · \(engine.rawValue) · \(readAloud ? "đọc to" : "chỉ chữ") · dịch đối phương \(Self.name(of: quality.model))"
            + " · lời tôi \(Self.name(of: SharedStore.model)) · giọng \(voice)" + (trade ? " · thuật ngữ đông lạnh, hoa quả" : ""))
    }

    /// With a Google voice, the connection is opened before the first sentence needs it, and a key
    /// that does not work is told at once rather than at the first sentence.
    private func warmUpGoogle() {
        guard GoogleVoice.name(of: voice) != nil, let googleKey = SharedStore.googleKey else { return }
        let generation = workGeneration
        perform { [weak self] in
            guard let failure = await GoogleVoice(apiKey: googleKey).warmUp(), self?.valid(generation) == true else { return }
            self?.problem = failure.errorDescription
        }
    }

    /// A queued button action is invalid once the window closes, even before its task first runs.
    func requestStart() {
        let attempt = startGeneration
        Task { if attempt == startGeneration { await start() } }
    }

    private func acceptsAudio(generation: Int, attempt: Int) -> Bool {
        guard generation == workGeneration, attempt == startGeneration else { return false }
        if !hasAccess() { abort(); return false }
        return true
    }

    private func valid(_ generation: Int) -> Bool {
        guard generation == workGeneration else { return false }
        guard hasAccess() else { abort(); return false }
        return !Task.isCancelled
    }

    private func perform(_ action: @escaping @MainActor () async -> Void) {
        let id = UUID()
        let generation = workGeneration
        jobs[id] = Task {
            defer { jobs[id] = nil }
            guard valid(generation) else { return }
            await action()
        }
    }

    func stop() {
        aloneTask?.cancel()
        audio.stopAlone()
        if !running {
            if !closingCapture && !draining { startGeneration += 1 }
            starting = false
            wantsToTalk = false
            return
        }
        if talking { talk(false) }
        wantsToTalk = false
        running = false
        level = 0
        hearsSpeech = false
        stopSpeaking()
        if audio.running { audio.stop() }
        // Keep the listener and sessions through their last queued frames on the main actor.
        closingCapture = true
        let generation = workGeneration
        let stoppedEngine = engine
        draining = stoppedEngine == .soniox && (sonioxToVietnamese != nil || sonioxToPartner != nil)
        if let listener {
            audio.queue.async {
                listener.flush()
                DispatchQueue.main.async { [weak self] in
                    guard let self, self.valid(generation) else { return }
                    self.finishCapture(stoppedEngine)
                }
            }
        } else { finishCapture(stoppedEngine) }
        billLive()
        Self.keepAwake(false)
        saveMeeting(meeting)
        log(nil, "Dừng")
    }

    private func finishCapture(_ stoppedEngine: Engine) {
        listener = nil
        if stoppedEngine == .live, liveToVietnamese != nil || liveToPartner != nil {
            liveToVietnamese?.close()
            liveToPartner?.close()
            // The adapters bound their graceful close and deliver .closed on timeout too.
            return
        }
        closingCapture = false
        if draining { drainSoniox() }
    }

    /// Access was revoked or the app is quitting. Delayed provider and permission replies are discarded.
    func abort() {
        startGeneration += 1
        workGeneration += 1
        starting = false
        wantsToTalk = false
        talking = false
        running = false
        closingCapture = false
        draining = false
        drainTask?.cancel()
        drainTask = nil
        summaryJob?.cancel()
        summaryJob = nil
        for job in jobs.values { job.cancel() }
        jobs.removeAll()
        for state in ahead.values { state.task?.cancel() }
        ahead.removeAll()
        waiting.removeAll()
        inFlight = 0
        unrecognised.removeAll()
        heardTimes.removeAll()
        aloneTask?.cancel()
        audio.stopAlone()
        stopSpeaking()
        if audio.running { audio.stop() }
        listener = nil
        liveToVietnamese?.cancel()
        liveToPartner?.cancel()
        sonioxToVietnamese?.cancel()
        sonioxToPartner?.cancel()
        liveToVietnamese = nil
        liveToPartner = nil
        sonioxToVietnamese = nil
        sonioxToPartner = nil
        liveCaptions.removeAll()
        liveEntries.removeAll()
        transcripts.removeAll()
        trails.removeAll()
        captions.removeAll()
        entries.removeAll { $0.state == .hearing || $0.state == .recognizing || $0.state == .translating }
        level = 0
        hearsSpeech = false
        summarizing = false
        apiKey = nil
        Self.keepAwake(false)
        billLive()
    }

    /// The screen stays on while listening (the phone lies on the table); the Mac neither sleeps nor
    /// dims its screen in a meeting either.
    private static func keepAwake(_ on: Bool) {
        #if os(iOS)
        UIApplication.shared.isIdleTimerDisabled = on
        #else
        if on, awake == nil {
            awake = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .idleSystemSleepDisabled, .idleDisplaySleepDisabled],
                                                          reason: "Hội thoại đang nghe")
        } else if !on, let activity = awake {
            ProcessInfo.processInfo.endActivity(activity)
            awake = nil
        }
        #endif
    }

    #if !os(iOS)
    private static var awake: NSObjectProtocol?
    #endif

    /// Sentences still being recognised or translated.
    private var settling: Bool { entries.contains { $0.state == .recognizing || $0.state == .translating } }

    /// A new meeting can start once listening has stopped and the last sentences (and a summary
    /// being written) are in this one.
    var canStartNewMeeting: Bool { !running && !starting && !closingCapture && !draining && !summarizing && !settling && !entries.isEmpty }

    /// The meeting so far goes to the saved ones; the next starts empty.
    func newMeeting() {
        guard !running, !starting, !closingCapture, !draining, !summarizing, !settling else { return }
        billLive()
        saveMeeting(meeting)
        meeting = Meeting()
        meeting.topic = topic.isEmpty ? nil : topic
        roster = SpeakerRoster()
        entries = []
        heardTimes = [:]
        for state in ahead.values { state.task?.cancel() }
        ahead = [:]
        unrecognised = [:]
        detectedPartner = nil
        problem = nil
    }

    private func heard(level: Double, speaking: Bool) {
        guard running else { return }
        // -60 dBFS (a quiet room) to -15 (a voice close by).
        self.level = max(0, min(1, (level + 60) / 45))
        hearsSpeech = speaking
        if engine == .live { endLiveCaptions(all: false) }
        if engine == .soniox {
            expireSentences()
            translateAhead()
        }
    }

    // MARK: The Tôi nói button

    /// The button went down (true) or up. Pressed before listening started, listening starts.
    func talk(_ down: Bool) {
        guard !down || (hasAccess() && !finishingCapture && (engine != .live || liveSpeaksPartner)) else { return }
        wantsToTalk = down
        guard running else {
            if down { requestStart() }
            return
        }
        guard talking != down else { return }
        if down {
            // The user speaks now: the phone stops reading what it was reading.
            stopSpeaking()
            if engine == .live {
                openPartnerSession()
                guard liveToPartner != nil else {
                    problem = "Dịch liền chưa nói được \(partnerLanguage.name). Đổi Cách dịch sang Chính xác (menu ⋯)."
                    wantsToTalk = false
                    return
                }
            }
            if engine == .soniox {
                // The partners' language was changed to one Soniox does not hear while it listened.
                guard sonioxHearsPartner else {
                    problem = sonioxCannotHear
                    wantsToTalk = false
                    return
                }
                openSonioxPartner()
                myVoice.began(at: trails[true]?.end ?? 0)
                // Whoever spoke in the room has stopped: their sentence ends now, as at Soniox's end of a
                // sentence, which it does not send while the user talks on.
                if sonioxUsesGPT, var room = transcripts[true] {
                    let finished = room.endHere()
                    transcripts[true] = room
                    for sentence in finished { finishSentence(sentence, fromOthers: true) }
                }
            }
        } else if engine == .live {
            // The sound said just before the button went up, then a moment of silence lets the last
            // words through.
            mineTailUntil = Date().addingTimeInterval(Self.mineTail)
            partnerTailUntil = Date().addingTimeInterval(1.5)
        } else if engine == .soniox {
            // The sound said just before the button went up, then the user's last words are settled
            // and translated at once, not after a pause.
            mineTailUntil = Date().addingTimeInterval(Self.mineTail)
            let session = sonioxToPartner
            Task {
                try? await Task.sleep(nanoseconds: UInt64((Self.mineTail + 0.05) * 1_000_000_000))
                guard self.running, !self.talking else { return }
                self.myVoice.ended(at: self.trails[true]?.end ?? 0)
                if self.sonioxToPartner === session, (self.sonioxSent[false] ?? 0) > 0 { session?.finalize() }
            }
        }
        talking = down
        if engine == .accurate, let listener {
            audio.queue.async { down ? listener.beginMine() : listener.endMine() }
        }
    }

    // MARK: Chính xác: sentence by sentence

    /// Someone else finished a sentence.
    private func heard(_ utterance: SpeechSegmenter.Utterance) {
        guard engine == .accurate, apiKey != nil else { return }
        enqueue(utterance.samples, mine: false, at: Date().addingTimeInterval(-utterance.duration))
    }

    /// The user let go of the button (`last`), or a long turn goes on piece by piece.
    private func said(_ samples: [Int16], first: Bool, last: Bool) {
        guard apiKey != nil else { return }
        if first { heardThisTurn = false }
        let seconds = Double(samples.count) / Double(PCM.rate)
        // Nothing louder than the room: the button was tapped, nobody spoke (or not in this piece).
        let loudest = stride(from: 0, to: samples.count - SpeechSegmenter.frame, by: SpeechSegmenter.frame)
            .map { PCM.dbfs(samples[$0..<$0 + SpeechSegmenter.frame]) }.max() ?? -100
        guard seconds >= 0.5, loudest > -50 else {
            if last, !heardThisTurn { problem = "Chưa nghe thấy bạn nói. Giữ nút Tôi nói trong lúc nói nhé." }
            return
        }
        heardThisTurn = true
        enqueue(samples, mine: true, at: Date().addingTimeInterval(-seconds))
    }

    private func enqueue(_ samples: [Int16], mine: Bool, at: Date) {
        let entry = Entry(id: UUID(), at: at, mine: mine, language: mine ? Language.vietnamese.code : "", text: "",
                          translation: "", target: mine ? partnerLanguage.code : Language.vietnamese.code,
                          state: .recognizing)
        entries.append(entry)
        services.warmUp()
        // The user's own words go first (in the order said): the room is waiting for them.
        let place = mine ? (waiting.firstIndex(where: { !$0.mine }) ?? waiting.count) : waiting.count
        waiting.insert((entry.id, samples, mine), at: place)
        pump()
    }

    private func pump() {
        while inFlight < Self.parallel, !waiting.isEmpty {
            let next = waiting.removeFirst()
            inFlight += 1
            let generation = workGeneration
            perform {
                await self.recognise(next.id, next.samples)
                guard self.valid(generation) else { return }
                self.inFlight -= 1
                self.pump()
            }
        }
    }

    private func recognise(_ id: UUID, _ samples: [Int16]) async {
        let generation = workGeneration
        guard valid(generation), let apiKey else { return }
        let seconds = Double(samples.count) / Double(PCM.rate)
        let wav = await Task.detached(priority: .userInitiated) { PCM.wav(samples) }.value
        guard valid(generation) else { return }
        let transcript: SpeechServices.Transcript
        let began = Date()
        do {
            transcript = try await services.transcribe(apiKey, wav, recognitionPrompt())
            guard valid(generation) else { return }
            log(id, "nhận \(SpeedLog.seconds(Date().timeIntervalSince(began))) · câu dài \(SpeedLog.seconds(seconds))")
        } catch is CancellationError {
            return remove(id)
        } catch {
            guard valid(generation) else { return }
            unrecognised[id] = samples
            return update(id) { $0.state = .failed(error.localizedDescription) }
        }
        unrecognised[id] = nil
        charge { $0.transcribed(seconds: seconds) }
        guard let entry = entries.first(where: { $0.id == id }) else { return }
        let text = transcript.text
        // Noise the recognizer wrote words for, or the phone's own voice heard again.
        let said = entry.at.timeIntervalSinceReferenceDate
        if TranscriptFilter.isNoise(text, seconds: seconds)
            || (!entry.mine && echo.isEcho(text, from: said, to: said + seconds)) {
            if entry.mine { problem = "Chưa nghe rõ bạn nói. Thử lại, nói gần điện thoại hơn." }
            return remove(id)
        }
        let language = Self.language(of: text, heard: transcript.language)
        update(id) {
            $0.text = text
            $0.language = language
        }
        await translate(id)
    }

    private func translate(_ id: UUID) async {
        let generation = workGeneration
        guard valid(generation), let apiKey, let entry = entries.first(where: { $0.id == id }) else { return }
        // A Vietnamese speaker in the room: shown as they said it.
        if !entry.mine, entry.isVietnamese {
            update(id) {
                $0.target = Language.vietnamese.code
                $0.state = .done
            }
            return record(id)
        }
        if !entry.mine { noteSpoken(entry.language, text: entry.text) }
        let target = entry.mine ? partnerLanguage : Language.vietnamese
        update(id) {
            $0.target = target.code
            $0.state = .translating
        }
        // What the partners hear is the user's own words: the app's translation model. The others'
        // words are only read by the user: the cheaper model by default.
        let model = entry.mine ? SharedStore.model : quality.model
        let began = Date()
        do {
            let result = try await gptTranslation(of: entry, into: target, model: model, key: apiKey)
            guard valid(generation) else { return }
            charge { $0.used(result.usage, by: model) }
            log(id, "GPT \(Self.name(of: model)) \(SpeedLog.seconds(Date().timeIntervalSince(began)))")
            let translation = result.text
            update(id) {
                $0.translation = translation
                $0.state = .done
            }
            record(id)
            if entry.mine || readAloud { say(translation, mine: entry.mine, language: target, entry: id) }
        } catch is CancellationError {
        } catch {
            update(id) { $0.state = .failed(error.localizedDescription) }
        }
    }

    func retry(_ id: UUID) {
        guard hasAccess(), let entry = entries.first(where: { $0.id == id }), case .failed = entry.state else { return }
        if apiKey == nil { apiKey = personalKey() }
        if let samples = unrecognised[id] {
            update(id) { $0.state = .recognizing }
            perform { await self.recognise(id, samples) }
        } else if !entry.text.isEmpty {
            perform { await self.translate(id) }
        }
    }

    /// Reads a translation aloud again: at once, in Chỉ chữ too, and after listening has stopped.
    func repeatAloud(_ id: UUID) {
        guard hasAccess(), let entry = entries.first(where: { $0.id == id }), !entry.translation.isEmpty else { return }
        if apiKey == nil { apiKey = personalKey() }
        let language = Self.language(code: entry.target)
        if running {
            say(entry.translation, mine: entry.mine, language: language, requested: true)
        } else {
            sayAlone(entry.translation, language: language)
        }
    }

    static func language(code: String) -> Language {
        code == Language.vietnamese.code ? .vietnamese : Language.named(code) ?? .vietnamese
    }

    /// The language a sentence was spoken in: what the recognizer heard, checked against the text
    /// (Vietnamese written with its marks is Vietnamese, whatever was heard).
    static func language(of text: String, heard: String?) -> String {
        if LanguageDetector.isVietnamese(text) { return Language.vietnamese.code }
        if let heard, !heard.isEmpty {
            if heard == "zh", LanguageDetector.language(of: text)?.code == "zh-Hant" { return "zh-Hant" }
            return heard
        }
        return LanguageDetector.language(of: text)?.code ?? "en"
    }

    /// A foreign sentence long enough to tell: "Tự động" now means its language. A word of English
    /// in a meeting held in Chinese ("OK") does not change it.
    private func noteSpoken(_ code: String, text: String) {
        guard code != Language.vietnamese.code, TranscriptFilter.syllableCount(text) >= 4 else { return }
        guard let language = Language.named(code) ?? LanguageDetector.language(of: text) else { return }
        detectedPartner = language
        if Language.named(language.code) != nil { SharedStore.lastPartnerCode = language.code }
    }

    /// What `entry` is translated with: who said it, the meeting's latest sentences before it (those
    /// still being translated too: several are at once) with who said them and their translations
    /// once done (names and terms stay the same from one sentence to the next), and the topic.
    private func spokenContext(for entry: Entry) -> SpokenContext {
        func who(_ entry: Entry) -> String {
            SpokenContext.speaker(mine: entry.mine, number: entry.speaker, name: meeting.name(ofSpeaker: entry.speaker) ?? "")
        }
        let lines = entries.filter { $0.at < entry.at && !$0.text.isEmpty }.suffix(Self.contextLines).map {
            SpokenContext.Line(speaker: who($0), text: $0.text, translation: $0.state == .done ? $0.translation : "")
        }
        return SpokenContext(speaker: who(entry), lines: Array(lines), topic: topic, domain: trade ? Trade.prompt : "")
    }

    /// The user says who a voice is ("Người 2" is anh Vương), for the screen, the minutes and GPT's
    /// forms of address; an empty name takes it back. The same name on two numbers: one person.
    func nameSpeaker(_ number: String, as name: String) {
        guard !number.isEmpty else { return }
        let name = Meeting.cleanName(name)
        var names = meeting.speakerNames ?? [:]
        names[number] = name.isEmpty ? nil : name
        meeting.speakerNames = names.isEmpty ? nil : names
        if !meeting.lines.isEmpty { saveMeeting(meeting) }
    }

    /// The names given so far, to pick one again for a voice heard under a new number.
    var speakerNames: [String] { Array(Set((meeting.speakerNames ?? [:]).values)).sorted() }

    private enum GPTAnswer {
        case translated(Translation)
        case failed(Error)
        case slow
    }

    /// GPT's translation of `entry`, asked a second time alongside when the first answer is slow:
    /// whichever comes first is taken and the other cancelled. It fails only once both have.
    private func gptTranslation(of entry: Entry, into target: Language, model: TranslationModel, key: String) async throws -> Translation {
        guard !Task.isCancelled, hasAccess() else { throw CancellationError() }
        let translate = services.translate
        let text = entry.text
        let context = spokenContext(for: entry)
        let patience = model == .luna ? Self.lunaPatience : Self.solPatience
        let generation = workGeneration
        let (answers, sink) = AsyncStream.makeStream(of: GPTAnswer.self)
        var asks: [Task<Void, Never>] = []
        func ask() {
            // The second on a connection of its own: a stalled one would hold it too.
            let spare = !asks.isEmpty
            asks.append(Task {
                do {
                    guard valid(generation) else { throw CancellationError() }
                    sink.yield(.translated(try await translate(key, text, target, context, model, spare)))
                } catch {
                    sink.yield(.failed(error))
                }
            })
        }
        ask()
        let timer = Task {
            try? await Task.sleep(nanoseconds: UInt64(patience * 1_000_000_000))
            sink.yield(.slow)
        }
        defer {
            timer.cancel()
            asks.forEach { $0.cancel() }
            sink.finish()
        }
        var failures = 0
        for await answer in answers {
            try Task.checkCancellation()
            guard hasAccess() else { throw CancellationError() }
            switch answer {
            case .slow:
                guard asks.count == 1 else { continue }
                log(entry.id, "GPT chưa xong sau \(SpeedLog.seconds(patience)): hỏi thêm lần nữa")
                ask()
            case .translated(let translation):
                return translation
            case .failed(let error):
                failures += 1
                if failures == asks.count { throw error }
            }
        }
        throw CancellationError()
    }

    /// Names and terms the recognizer should spell right: the glossary only. The last sentences
    /// went with it once, and a prompt in Chinese had a Vietnamese sentence written in Chinese.
    private func recognitionPrompt() -> String {
        var terms: [String] = []
        for line in SharedStore.glossary.split(whereSeparator: \.isNewline) {
            for side in line.split(separator: "=") {
                let term = side.trimmingCharacters(in: .whitespaces)
                if !term.isEmpty, term.count <= 40 { terms.append(term) }
            }
        }
        return terms.isEmpty ? "" : "Thuật ngữ / Terms: " + terms.prefix(40).joined(separator: ", ")
    }

    /// Into the minutes, in the order things were said (sentences are translated several at once).
    private func record(_ id: UUID) {
        guard let entry = entries.first(where: { $0.id == id }), !entry.text.isEmpty else { return }
        let line = Meeting.Line(at: entry.at, mine: entry.mine, language: entry.language, text: entry.text,
                                translation: entry.translation, target: entry.target,
                                speaker: entry.speaker.isEmpty ? nil : entry.speaker)
        if let index = meeting.lines.firstIndex(where: { $0.at == line.at && $0.mine == line.mine }) {
            // A delayed Soniox translation updates this turn, rather than adding another copy of
            // the same utterance to the saved meeting (including provisional retractions).
            meeting.lines[index] = line
        } else {
            let index = meeting.lines.lastIndex { $0.at <= line.at }.map { $0 + 1 } ?? 0
            meeting.lines.insert(line, at: index)
        }
        billLive()
        saveMeeting(meeting)
    }

    /// Into the meeting's cost (kept with it).
    private func charge(_ change: (inout CostMeter) -> Void) {
        var cost = meeting.cost ?? CostMeter()
        change(&cost)
        meeting.cost = cost
    }

    private func billLive() {
        guard unbilledLive > 0 else { return }
        let seconds = unbilledLive
        let soniox = engine == .soniox
        unbilledLive = 0
        charge { $0.streamed(seconds: seconds, soniox: soniox) }
    }

    /// What this meeting has cost so far, estimated.
    var spent: Double {
        let rate = engine == .soniox ? CostMeter.Rate.sonioxPerMinute : CostMeter.Rate.livePerMinute
        return (meeting.cost?.dollars ?? 0) + unbilledLive / 60 * rate
    }

    /// Only a change is written: Soniox sends its guesses again with every message, mostly the same, and
    /// each write draws the transcript again.
    private func update(_ id: UUID, _ change: (inout Entry) -> Void) {
        guard let index = entries.firstIndex(where: { $0.id == id }) else { return }
        var entry = entries[index]
        change(&entry)
        if entry != entries[index] { entries[index] = entry }
    }

    private func remove(_ id: UUID) {
        entries.removeAll { $0.id == id }
        unrecognised[id] = nil
        ahead.removeValue(forKey: id)?.task?.cancel()
    }

    private static var now: Double { Date.timeIntervalSinceReferenceDate }

    // MARK: Reading aloud

    /// Each translation is fetched as soon as it is ready and read after the one before, in the
    /// order the sentences were said (`entry`: one translated sooner waits a little for those said
    /// before it on the same side). `mine`: the user's words, in the partners' language; otherwise
    /// the others', in Vietnamese. `requested`: Đọc lại, read at once (after what is being read),
    /// even in Chỉ chữ and without waiting for the room to pause.
    private func say(_ text: String, mine: Bool, language: Language, requested: Bool = false, entry id: UUID? = nil) {
        guard hasAccess(), let apiKey, running else { return }
        // Counted at once, not once queued: the others' sentence that waits for it must not go first meanwhile.
        if mine, !requested { mineQueued += 1 }
        let generation = speechGeneration
        let ready = Date()
        let sound = voiceTask(text, voice: voice, language: language, apiKey: apiKey)
        guard let id else {
            return queueSpeech(sound, text: text, mine: mine, requested: requested, generation: generation, ready: ready, entry: nil)
        }
        Task {
            await waitForEarlier(than: id)
            queueSpeech(sound, text: text, mine: mine, requested: requested, generation: generation, ready: ready, entry: id)
        }
    }

    /// Read aloud once: a sentence read from Soniox's translation is not read again when GPT's comes.
    private func sayOnce(_ entry: Entry) {
        guard voiced.insert(entry.id).inserted else { return }
        say(entry.translation, mine: entry.mine, language: Self.language(code: entry.target), entry: entry.id)
    }

    /// Read after what is already queued (unless the queue was dropped meanwhile).
    private func queueSpeech(_ sound: VoiceStream, text: String, mine: Bool, requested: Bool, generation: Int, ready: Date,
                             entry id: UUID?) {
        guard generation == speechGeneration else { return }
        var serial = 0
        let mineBefore = mineQueued
        if !mine, !requested {
            theirsQueued += 1
            serial = theirsQueued
        }
        let previous = speechChain
        speechChain = Task { [weak self] in
            await previous?.value
            guard let self, generation == self.speechGeneration else { return }
            await self.play(sound, text: text, generation: generation, mine: mine, requested: requested, ready: ready,
                            serial: serial, mineBefore: mineBefore, entry: id)
        }
    }

    /// The user's words still being heard, recognised or translated: they are read before anything
    /// of the others' that waits.
    private var mineSettling: Bool {
        entries.contains { $0.mine && ($0.state == .hearing || $0.state == .recognizing || $0.state == .translating) }
    }

    /// Until the sentences said shortly before `id` on its side (the user's, or the others') are
    /// recognised and translated, eight seconds at most.
    private func waitForEarlier(than id: UUID) async {
        for _ in 0..<80 {
            guard let index = entries.firstIndex(where: { $0.id == id }) else { return }
            let entry = entries[index]
            let earlierBusy = entries[..<index].contains {
                $0.mine == entry.mine && entry.at.timeIntervalSince($0.at) < 60
                    && ($0.state == .recognizing || $0.state == .translating)
            }
            guard earlierBusy else { return }
            try? await Task.sleep(nanoseconds: 100_000_000)
        }
    }

    /// Read again after listening stopped: the speaker only.
    private func sayAlone(_ text: String, language: Language) {
        let voice = voice
        guard !Self.isOpenAIVoice(voice) || apiKey != nil else {
            problem = TranslateError.noKey.errorDescription
            return
        }
        aloneTask?.cancel()
        audio.stopAlone()
        let sound = voiceTask(text, voice: voice, language: language, apiKey: apiKey ?? "")
        aloneTask = Task { [weak self] in
            let result = await sound.whole()
            guard let self, !Task.isCancelled, self.hasAccess(), !self.running else { return }
            switch result {
            case .success(let pcm):
                self.audio.playAlone(pcm) {}
            case .failure(let error):
                if !(error is CancellationError), self.hasAccess() { self.problem = Self.voiceProblem(error) }
            }
            self.saveMeeting(self.meeting)
        }
    }

    /// The voice for `text`: the one made before, or a new one (paid for, if OpenAI's), its sound
    /// coming in as it is made.
    private func voiceTask(_ text: String, voice: String, language: Language, apiKey: String) -> VoiceStream {
        let key = VoiceCache.key(text: text, voice: voice, language: language.code)
        if let cached = voiceCache.get(key) { return VoiceStream(made: cached) }
        let sound = VoiceStream()
        let speak = services.speak
        let generation = workGeneration
        perform { [weak self] in
            do {
                let pcm = try await speak(apiKey, text, voice, language) { sound.append($0) }
                guard let self, self.valid(generation) else { return sound.finish(nil, failure: CancellationError()) }
                sound.finish(pcm)
                self.voiceCache.put(key, pcm)
                if Self.isOpenAIVoice(voice) { self.charge { $0.voiced(seconds: PCM.seconds(pcm)) } }
            } catch {
                sound.finish(nil, failure: error)
            }
        }
        return sound
    }

    private static func voiceProblem(_ error: Error) -> String {
        if let apple = error as? AppleVoice.Failure, let text = apple.errorDescription { return text }
        return "Không đọc to được: \(error.localizedDescription) Bản dịch vẫn hiện trên màn hình."
    }

    /// Sound enough to begin reading without running dry while the rest is made: 0.4 s.
    private static let startingSound = Int(Double(PCM.rate * 2) * 0.4)

    /// `serial`: the others' sentence's place in the queue (0 for the user's and Đọc lại).
    /// `mineBefore`: how many of the user's sentences had been queued before it.
    private func play(_ sound: VoiceStream, text: String, generation: Int, mine: Bool, requested: Bool, ready: Date,
                      serial: Int, mineBefore: Int, entry id: UUID?) async {
        // Never over the user: a translation ready while they speak waits until they let go.
        while talking, running, generation == speechGeneration { try? await Task.sleep(nanoseconds: 100_000_000) }
        // The user's words go first (the partners wait for them): the others' sentence waits while the
        // user's are still being translated, and stays on the screen unread once one of them is queued.
        if serial > 0 {
            while talking || mineSettling, running, generation == speechGeneration {
                try? await Task.sleep(nanoseconds: 100_000_000)
            }
            if mineQueued != mineBefore, generation == speechGeneration {
                log(id, "bỏ đọc: câu của bạn đọc trước")
                return
            }
        }
        // Like an interpreter, the others' words are read once the room pauses: read over someone
        // still talking, Chính xác would stop listening to them. A sentence that finds no pause
        // within ten seconds of being translated gets the text only (so the voice never falls
        // far behind a room that talks on).
        if !mine, !requested, engine == .accurate {
            let latest = ready.addingTimeInterval(10)
            while hearsSpeech, running, Date() < latest, generation == speechGeneration {
                try? await Task.sleep(nanoseconds: 100_000_000)
            }
            if hearsSpeech { return }
        }
        guard running, generation == speechGeneration, mine || requested || readAloud else { return }
        // Read as soon as there is enough to go on with (OpenAI's and the iPhone's voices come as they
        // are made), not once all of it is made: the rest is played on as it comes.
        var next = sound.sound(after: 0)
        while !next.finished, next.pcm.count < Self.startingSound, running, generation == speechGeneration {
            try? await Task.sleep(nanoseconds: 20_000_000)
            next = sound.sound(after: 0)
        }
        guard running, generation == speechGeneration else { return }
        guard next.pcm.count > 1 else {
            if let error = next.failure, !(error is CancellationError) { problem = Self.voiceProblem(error) }
            return
        }
        // A room that talks on: an old sentence is left on the screen while newer ones wait to be
        // read, and the voice reads faster while it is behind (the pitch stays).
        let behind = Date().timeIntervalSince(ready)
        let newer = serial > 0 ? theirsQueued - serial : 0
        if newer > 0, behind > Self.stale {
            log(id, "bỏ đọc: chậm \(SpeedLog.seconds(behind)), \(newer) câu mới hơn đang chờ")
            return
        }
        let rate: Float = serial == 0 ? 1 : newer >= 2 || behind > 5 ? 1.35 : newer >= 1 || behind > 2.5 ? 1.2 : 1
        audio.setRate(rate)
        if serial > 0 {
            let faster = String(format: " · nhanh %.2f×", rate).replacingOccurrences(of: ".", with: ",")
            log(id, "đọc sau \(SpeedLog.seconds(behind))" + (rate > 1 ? faster : "")
                + (newer > 0 ? " · \(newer) câu chờ" : ""))
        }
        beginAloud(mine: mine)
        // What the room's recognizer can hear of it: with Soniox, the room is sent silence while the
        // user's words are read, and while anything is read without echo cancelling.
        let heard = engine != .soniox || (!mine && echoCancelling)
        if heard { echo.spoke(text, at: Self.now) }
        var played = 0
        var playing = 0
        while running, generation == speechGeneration {
            // Whole samples only: the odd byte goes with the next part.
            let whole = next.pcm.count / 2 * 2
            if whole > 0 {
                played += whole
                playing += 1
                audio.play(next.pcm.prefix(whole)) { playing -= 1 }
            }
            if next.finished { break }
            try? await Task.sleep(nanoseconds: 20_000_000)
            next = sound.sound(after: played)
        }
        // Until the last part has been heard (or playback was stopped).
        let heardBy = Date().addingTimeInterval(Double(played) / Double(PCM.rate * 2) + 2)
        while playing > 0, Date() < heardBy { try? await Task.sleep(nanoseconds: 20_000_000) }
        guard generation == speechGeneration else { return }
        if heard { echo.stopped(at: Self.now) }
        endAloud(mine: mine)
        if let error = next.failure, !(error is CancellationError), generation == speechGeneration {
            problem = Self.voiceProblem(error)
        }
    }

    /// The button went down, or listening stopped: what is being read, or waiting to be, stops.
    private func stopSpeaking() {
        speechGeneration += 1
        speechChain = nil
        audio.stopPlayback()
        playingMine = 0
        playingAloud = 0
        speaking = false
        speakingMine = false
        echo.stopped(at: Self.now)
        if engine == .accurate, let listener { audio.queue.async { listener.unmute() } }
    }

    /// The microphone hears the phone's speaker. Chính xác listens to nobody meanwhile (it would
    /// translate its own voice); Dịch liền cancels the echo and only stops sending the others' sound
    /// while the user's words are spoken.
    private func beginAloud(mine: Bool) {
        playingAloud += 1
        if mine { playingMine += 1 }
        speaking = true
        speakingMine = playingMine > 0
        if engine == .accurate, playingAloud == 1, let listener { audio.queue.async { listener.mute() } }
    }

    private func endAloud(mine: Bool) {
        // The room's echo dies down a moment after the voice.
        let generation = speechGeneration
        Task {
            try? await Task.sleep(nanoseconds: 400_000_000)
            guard generation == speechGeneration else { return }
            playingAloud = max(0, playingAloud - 1)
            if mine { playingMine = max(0, playingMine - 1) }
            speakingMine = playingMine > 0
            if playingAloud == 0 {
                speaking = false
                if let listener { audio.queue.async { listener.unmute() } }
            }
        }
    }

    // MARK: Dịch liền

    private func openLive() {
        liveRetries = 0
        othersGate.reset()
        liveCaptions = [:]
        liveEntries = [:]
        liveToVietnamese = makeSession(Language.vietnamese.code)
        openPartnerSession()
    }

    private func makeSession(_ code: String) -> LiveSession? {
        guard let apiKey else { return nil }
        let session = liveSession(apiKey, code)
        let generation = workGeneration
        session.onEvent = { [weak self, weak session] event in
            guard let self, self.valid(generation), let session else { return }
            self.live(event, from: session)
        }
        session.open()
        return session
    }

    /// The session that speaks the partners' language, opened again when that language changes.
    private func openPartnerSession() {
        guard let code = LiveSession.outputCode(for: partnerLanguage) else {
            liveToPartner?.close()
            liveToPartner = nil
            return
        }
        if let current = liveToPartner, current.language == code, current.isOpen { return }
        liveToPartner?.close()
        liveToPartner = makeSession(code)
    }

    private func closeSoniox() {
        sonioxToVietnamese?.close()
        sonioxToPartner?.close()
        sonioxToVietnamese = nil
        sonioxToPartner = nil
        transcripts = [:]
        trails = [:]
        origins = [:]
        replayFrom = [:]
    }

    /// Listening stopped: an empty text frame follows queued audio. Receive through `finished`,
    /// including delayed translations; the socket's bounded close timeout covers a lost network.
    private func drainSoniox() {
        guard draining else { return }
        drained = []
        for (fromOthers, session) in [(true, sonioxToVietnamese), (false, sonioxToPartner)] {
            // End-of-audio on a stream with no PCM is rejected by Soniox.
            if let session, session.isOpen, (sonioxSent[fromOthers] ?? 0) > 0 {
                session.close()
            } else {
                session?.cancel()
                drained.insert(fromOthers)
            }
        }
        drainTask?.cancel()
        drainTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 15_000_000_000)
            guard !Task.isCancelled else { return }
            self?.endDrain()
        }
        if drained.count == 2 { endDrain() }
    }

    /// What is left is finished as it is known, and the sessions closed.
    private func endDrain() {
        guard draining else { return }
        draining = false
        drainTask?.cancel()
        drainTask = nil
        for fromOthers in [true, false] {
            if let sentence = transcripts[fromOthers]?.finish() { finishSentence(sentence, fromOthers: fromOthers) }
        }
        for current in captions.values { finishCaption(current.id) }
        captions = [:]
        closeSoniox()
        billLive()
        saveMeeting(meeting)
    }

    /// Apple's echo cancelling, which keeps the phone's voice out of what the microphone hears, but
    /// also favours a voice close to the phone: far voices in a meeting room come through weaker, and
    /// are missed or misheard. Only when the phone speaks while it listens: Dịch liền (it speaks the
    /// user's words as they talk), and Soniox reading the others' words aloud. Soniox in Chỉ chữ
    /// speaks only the user's words, while the room's sound is held back; Chính xác does not
    /// listen while the phone speaks.
    private var echoCancelling: Bool { engine == .live || (engine == .soniox && readAloud) }

    /// Đọc to or Chỉ chữ chosen while listening: the microphone is opened again with or without it.
    private func cancelEchoIfNeeded() {
        do {
            try audio.setEchoCancelling(echoCancelling)
            log(nil, echoCancelling ? "Bật khử tiếng vọng (đọc to)" : "Tắt khử tiếng vọng: micro nghe xa hơn")
        } catch {
            problem = error.localizedDescription
        }
    }

    /// The microphone's sound goes to the session for whoever speaks: the user's while the button is
    /// down (and a moment after, for the sound still on its way), everyone else's otherwise. Dịch
    /// liền's room session gets silence meanwhile, so it finishes what it was saying, and is not sent
    /// a quiet room (it is paid by the minute sent, 2 USD an hour). Soniox's room session hears
    /// everything (0.18 USD an hour), with GPT the user's turns too, without the user's voice
    /// (`myVoice`): a quiet or far voice the level meter took for the room, the first syllable after a
    /// pause, a partner answering while the user speaks, are never lost, and Soniox hears for itself
    /// where a sentence ends.
    private func stream(_ data: Data, speech: Bool, audible: Bool) {
        guard running || draining || closingCapture, engine.streams else { return }
        let silent = Data(count: data.count)
        let mine = talking || Date() < mineTailUntil
        if mine {
            sendMine(data)
        } else if engine == .live, Date() < partnerTailUntil {
            sendMine(silent)
        }
        // The phone speaking the partners' language is not someone in the room to translate; nor
        // is its Vietnamese (Đọc lại) when no echo cancelling takes it out.
        let phoneSpeaks = playingMine > 0 || (playingAloud > 0 && !echoCancelling)
        if engine == .soniox {
            if !mine, !phoneSpeaks, speech || audible { roomSpeechAt = Date() }
            // Without GPT, Soniox's own translation of a sentence comes after its end, which Soniox sends
            // only after a quiet moment: the room is sent silence during the user's turn, as before.
            sendOthers(phoneSpeaks || (mine && !sonioxUsesGPT) ? silent : data)
        } else {
            // A sound only some way above the room's noise may be what echo cancelling left of the
            // phone's own voice: sent on only while the phone is silent.
            let quiet = mine || phoneSpeaks
            let voice = speech || (audible && playingAloud == 0)
            for chunk in othersGate.feed(quiet ? silent : data, speech: voice && !quiet) { sendOthers(chunk) }
        }
    }

    private func sendOthers(_ chunk: Data) {
        if engine == .soniox {
            trails[true, default: SoundTrail()].add(chunk)
            // While it is opened again, the sound waits in the trail.
            guard let session = sonioxToVietnamese else { return }
            session.send(audio: chunk)
            sonioxSent[true, default: 0] += PCM.seconds(chunk)
            sonioxSentAt[true] = Self.now
        } else {
            guard let session = liveToVietnamese else { return }
            session.send(audio: chunk)
        }
        unbilledLive += PCM.seconds(chunk)
    }

    private func sendMine(_ chunk: Data) {
        if engine == .soniox {
            trails[false, default: SoundTrail()].add(chunk)
            guard let session = sonioxToPartner else { return }
            session.send(audio: chunk)
            sonioxSent[false, default: 0] += PCM.seconds(chunk)
            sonioxSentAt[false] = Self.now
        } else {
            guard let session = liveToPartner else { return }
            session.send(audio: chunk)
        }
        unbilledLive += PCM.seconds(chunk)
    }

    private func live(_ event: LiveEvent, from session: LiveSession) {
        guard session === liveToVietnamese || session === liveToPartner else { return }
        let fromOthers = session === liveToVietnamese
        switch event {
        case .ready:
            liveRetries = 0
            if problem?.hasPrefix("Mất kết nối") == true { problem = nil }
        case .source(let delta):
            liveSource(delta, fromOthers: fromOthers)
        case .target(let delta):
            liveTarget(delta, fromOthers: fromOthers)
        case .audio(let pcm):
            guard running else { return }
            if fromOthers {
                // Đọc to only, never over the user, and not a Vietnamese speaker's words again.
                guard readAloud, !talking, !othersSpeakVietnamese else { return }
                // Behind a room that talks on: read faster, and past six seconds behind the sound
                // is let go (the text stays), so the voice is never far after the speaker.
                let backlog = audio.backlog
                if backlog > 6 {
                    if Date().timeIntervalSince(lastDropNote) > 5 {
                        lastDropNote = Date()
                        log(nil, "Dịch liền: chậm \(SpeedLog.seconds(backlog)), bỏ bớt tiếng đọc")
                    }
                    return
                }
                audio.setRate(backlog > 4 ? 1.35 : backlog > 2 ? 1.2 : 1)
                beginAloud(mine: false)
                let generation = speechGeneration
                audio.play(pcm) { [weak self] in
                    guard let self, self.speechGeneration == generation else { return }
                    self.endAloud(mine: false)
                }
            } else {
                audio.setRate(1)
                beginAloud(mine: true)
                let generation = speechGeneration
                audio.play(pcm) { [weak self] in
                    guard let self, self.speechGeneration == generation else { return }
                    self.endAloud(mine: true)
                }
            }
        case .failed(let code, let message):
            guard running else { return }
            if code.contains("api_key") || code.contains("auth") || message.localizedCaseInsensitiveContains("api key") {
                problem = "API key không dùng được cho Dịch liền. Kiểm tra lại trong Cài đặt."
                stop()
            } else if code == "model_not_available" || code == "model_not_found" {
                problem = "Key này chưa dùng được Dịch liền (gpt-realtime-translate). Dùng chế độ Chính xác."
                stop()
            } else if code == "network" {
                problem = "Mất kết nối. Đang nối lại…"
            } else {
                problem = message.isEmpty ? "Dịch liền gặp lỗi (\(code))." : message
            }
        case .closed:
            if closingCapture && !running {
                if fromOthers { liveToVietnamese = nil } else { liveToPartner = nil }
                endLiveCaptions(all: true, sides: [fromOthers])
                if liveToVietnamese == nil && liveToPartner == nil { closingCapture = false }
                return
            }
            guard running, engine == .live else { return }
            // Dropped (network, a time limit): opened again, a few times. Let go of at once, so
            // a second word of it closing (the server's, then the socket's) opens nothing more.
            session.close()
            if fromOthers { liveToVietnamese = nil } else { liveToPartner = nil }
            // What the dropped session was still translating will not come.
            endLiveCaptions(all: true, sides: [fromOthers])
            log(nil, "Dịch liền mất kết nối, nối lại")
            liveRetries += 1
            guard liveRetries <= 5 else {
                problem = "Không nối lại được Dịch liền. Kiểm tra mạng rồi bấm nút tròn để nghe lại."
                return stop()
            }
            let attempt = startGeneration
            perform {
                try? await Task.sleep(nanoseconds: 1_000_000_000)
                guard !Task.isCancelled, self.startGeneration == attempt, self.running, self.engine == .live else { return }
                if fromOthers {
                    if self.liveToVietnamese == nil { self.liveToVietnamese = self.makeSession(Language.vietnamese.code) }
                } else {
                    self.openPartnerSession()
                }
            }
        }
    }

    /// The sentence being heard live is Vietnamese (a Vietnamese speaker in the room).
    private var othersSpeakVietnamese: Bool {
        guard let text = liveCaptions[true]?.current?.text, text.count >= 12 else { return false }
        return LanguageDetector.isVietnamese(text)
    }

    /// More of what was said, live: into its caption, which may end the one before.
    private func liveSource(_ delta: String, fromOthers: Bool) {
        var router = liveCaptions[fromOthers] ?? LiveCaptions()
        let ended = router.heard(delta, now: Self.now)
        liveCaptions[fromOthers] = router
        if let ended { endLiveCaption(ended, fromOthers: fromOthers) }
        if let current = router.current { showLiveCaption(current, fromOthers: fromOthers) }
        settleLiveCaptions(fromOthers)
    }

    /// More of the live translation: to the caption it belongs to (one already ended, while its
    /// translation is still coming), not always to the one being heard.
    private func liveTarget(_ delta: String, fromOthers: Bool) {
        var router = liveCaptions[fromOthers] ?? LiveCaptions()
        let number = router.translated(delta, now: Self.now)
        liveCaptions[fromOthers] = router
        if let current = router.current, current.number == number {
            showLiveCaption(current, fromOthers: fromOthers)
        } else if let caption = router.awaiting.first(where: { $0.number == number }),
                  let id = liveEntries[fromOthers]?[number], let entry = entries.first(where: { $0.id == id }),
                  entry.state == .hearing || entry.state == .translating {
            update(id) { $0.translation = caption.translation.trimmingCharacters(in: .whitespacesAndNewlines) }
        }
        settleLiveCaptions(fromOthers)
    }

    /// Dịch liền: the captions being heard end after a quiet moment (`all`: everything ends now).
    private func endLiveCaptions(all: Bool, sides: [Bool] = [true, false]) {
        for fromOthers in sides {
            guard var router = liveCaptions[fromOthers] else { continue }
            let ended = all ? router.finishAll(now: Self.now) : router.tick(now: Self.now)
            liveCaptions[fromOthers] = router
            if let ended { endLiveCaption(ended, fromOthers: fromOthers) }
            settleLiveCaptions(fromOthers)
        }
    }

    private func showLiveCaption(_ caption: LiveCaptions.Caption, fromOthers: Bool) {
        let text = caption.text.trimmingCharacters(in: .whitespacesAndNewlines)
        let translation = caption.translation.trimmingCharacters(in: .whitespacesAndNewlines)
        if let id = liveEntries[fromOthers]?[caption.number], entries.contains(where: { $0.id == id }) {
            update(id) {
                $0.text = text
                $0.translation = translation
            }
            captions[fromOthers] = (id, Date())
            return
        }
        let entry = Entry(id: UUID(), at: Date(), mine: !fromOthers, language: fromOthers ? "" : Language.vietnamese.code,
                          text: text, translation: translation,
                          target: fromOthers ? Language.vietnamese.code : partnerLanguage.code, state: .hearing)
        entries.append(entry)
        services.warmUp()
        liveEntries[fromOthers, default: [:]][caption.number] = entry.id
        captions[fromOthers] = (entry.id, Date())
    }

    /// A caption's words are all in (its translation may still be coming). The others' are
    /// translated again by GPT, with the meeting's latest sentences and the glossary, for the text
    /// (the live voice has already read them); the user's are kept as the partners heard them.
    private func endLiveCaption(_ caption: LiveCaptions.Caption, fromOthers: Bool) {
        guard let id = liveEntries[fromOthers]?[caption.number], let entry = entries.first(where: { $0.id == id }) else { return }
        if captions[fromOthers]?.id == id { captions[fromOthers] = nil }
        let text = caption.text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard fromOthers else { return update(id) { $0.text = text } }
        // A piece of translation of nothing heard: the end of a sentence already translated.
        guard !text.isEmpty else { return remove(id) }
        let language = entry.language.isEmpty ? Self.language(of: text, heard: nil) : entry.language
        log(id, "Dịch liền · \(language) · \(TranscriptFilter.syllableCount(text)) âm tiết · câu dài \(SpeedLog.seconds(Self.now - caption.started))")
        update(id) {
            $0.text = text
            $0.language = language
        }
        // A Vietnamese speaker in the room: shown as they said it.
        if language == Language.vietnamese.code { return finishCaption(id) }
        update(id) { $0.state = .translating }
        noteSpoken(language, text: text)
        perform { await self.translateAgain(id, target: .vietnamese, speaks: false) }
    }

    /// Captions whose live translation is all in: the user's are kept now.
    private func settleLiveCaptions(_ fromOthers: Bool) {
        guard var router = liveCaptions[fromOthers] else { return }
        let released = router.takeReleased()
        liveCaptions[fromOthers] = router
        for caption in released {
            guard let id = liveEntries[fromOthers]?.removeValue(forKey: caption.number), !fromOthers else { continue }
            update(id) {
                $0.text = caption.text.trimmingCharacters(in: .whitespacesAndNewlines)
                $0.translation = caption.translation.trimmingCharacters(in: .whitespacesAndNewlines)
            }
            finishCaption(id)
        }
    }

    private func finishCaption(_ id: UUID) {
        ahead.removeValue(forKey: id)?.task?.cancel()
        guard let entry = entries.first(where: { $0.id == id }), entry.state == .hearing else { return }
        let text = entry.text.trimmingCharacters(in: .whitespacesAndNewlines)
        var translation = entry.translation.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty || !translation.isEmpty else { return remove(id) }
        let language = entry.language.isEmpty ? Self.language(of: text, heard: nil) : entry.language
        // A Vietnamese speaker in the room: the "translation" is the same sentence again.
        if !entry.mine, language == Language.vietnamese.code { translation = "" }
        update(id) {
            $0.text = text
            $0.translation = translation
            $0.language = language
            $0.state = .done
        }
        if !entry.mine { noteSpoken(language, text: text) }
        record(id)
    }

    // MARK: Soniox

    private func openSoniox() {
        liveRetries = 0
        othersGate.reset()
        transcripts = [:]
        sonioxEntries = [:]
        trails = [:]
        origins = [:]
        replayFrom = [:]
        myVoice = MyVoiceFilter()
        // Listening again in the same meeting: its people keep their numbers, new voices get the next.
        let numbered = (meeting.lines.compactMap(\.speaker) + entries.map(\.speaker)).compactMap { Int($0) }.max() ?? 0
        roster = SpeakerRoster(count: max(roster.count, numbered))
        sonioxLags = SonioxLags(since: Self.now)
        roomSpeechAt = .distantPast
        sonioxToVietnamese = makeSoniox(target: Language.vietnamese.code)
        // Start the other stream only on the first push-to-talk turn.
    }

    /// Everything the others say is translated into Vietnamese; the user's words into the partners'
    /// language. Soniox hears any language, so it is told which to expect only as a hint. The room's
    /// session tells its speakers apart.
    private func makeSoniox(target: String) -> SonioxSession? {
        guard let key = SharedStore.sonioxKey else { return nil }
        let room = target == Language.vietnamese.code
        let partner = SonioxEvent.code(for: partnerLanguage)
        let hints = room ? [partner, Language.vietnamese.code] : [Language.vietnamese.code]
        // The trade's terms in the partners' language: theirs to hear in the room, the user's Vietnamese in theirs.
        let session = SonioxSession(apiKey: key, target: target, hints: hints, glossary: SharedStore.glossary,
                                    extra: trade ? Trade.pairs(for: room ? partner : target) : [], speakers: room,
                                    about: sonioxAbout)
        let generation = workGeneration
        session.onEvent = { [weak self, weak session] event in
            guard let self, self.valid(generation), let session else { return }
            self.soniox(event, from: session)
        }
        sonioxSent[room] = 0
        sonioxSentAt[room] = nil
        // Soniox numbers a new session's speakers anew: the meeting's own numbers go on from the last.
        if room {
            myVoice.newSession()
            roster.newSession()
        }
        session.open()
        // Opened again after a drop: sent at once what the one before had not settled, and what was
        // said meanwhile.
        let trail = trails[room] ?? SoundTrail()
        if let from = replayFrom.removeValue(forKey: room) {
            let missed = trail.since(from)
            origins[room] = missed.first?.at ?? trail.end
            for chunk in missed {
                session.send(audio: chunk.data)
                sonioxSent[room, default: 0] += PCM.seconds(chunk.data)
                unbilledLive += PCM.seconds(chunk.data)
            }
            if !missed.isEmpty {
                sonioxSentAt[room] = Self.now
                log(nil, "Soniox nối lại: gửi lại \(SpeedLog.seconds(trail.end - (origins[room] ?? 0))) tiếng chưa chốt")
            }
        } else {
            origins[room] = trail.end
        }
        return session
    }

    /// What Soniox is told about the talk, so it hears and translates its words right: the setting,
    /// the meeting's topic and who the user is (Cài đặt › Về bạn).
    private var sonioxAbout: [(key: String, value: String)] {
        var about = [(key: "setting", value: "Business meeting or talk between a Vietnamese professional and foreign partners")]
        if trade { about.append(Trade.about) }
        if !topic.isEmpty { about.append((key: "topic", value: topic)) }
        let profile = SharedStore.profile.trimmingCharacters(in: .whitespacesAndNewlines)
        if !profile.isEmpty { about.append((key: "user", value: String(profile.prefix(300)))) }
        return about
    }

    /// The session for the user's words, opened again when the partners' language changes.
    private func openSonioxPartner() {
        let code = SonioxEvent.code(for: partnerLanguage)
        if let current = sonioxToPartner, current.target == code, current.isOpen { return }
        sonioxToPartner?.close()
        transcripts[false] = nil
        sonioxEntries[false] = nil
        sonioxToPartner = makeSoniox(target: code)
    }

    /// Each sentence Soniox finishes is translated again by GPT when an OpenAI key is present.
    private var sonioxUsesGPT: Bool { !(apiKey ?? "").isEmpty }

    private func newTranscript(target: String) -> SonioxTranscript {
        var transcript = SonioxTranscript(target: target)
        transcript.splits = sonioxUsesGPT || target == Language.vietnamese.code
        transcript.diarized = target == Language.vietnamese.code
        return transcript
    }

    private func soniox(_ event: SonioxEvent, from session: SonioxSession) {
        guard session === sonioxToVietnamese || session === sonioxToPartner else { return }
        let fromOthers = session === sonioxToVietnamese
        switch event {
        case .tokens(let tokens):
            liveRetries = 0
            if problem?.hasPrefix("Mất kết nối") == true { problem = nil }
            // Nothing new, nothing guessed to take back.
            if tokens.isEmpty, transcripts[fromOthers]?.showsGuess != true { return }
            var transcript = transcripts[fromOthers] ?? newTranscript(target: session.target)
            // The user's own words out first, so only the others' voices are numbered.
            let heard = fromOthers ? roster.number(myVoice.filter(tokens, origin: origins[true] ?? 0)) : tokens
            let finished = transcript.take(heard)
            transcripts[fromOthers] = transcript
            // How far the words Soniox settled are behind the sound sent to it.
            let lag = transcript.settledEnd.map { (sonioxSent[fromOthers] ?? 0) - $0 }
            for sentence in finished { finishSentence(sentence, fromOthers: fromOthers, lag: lag) }
            showPreviews(transcript.previews, fromOthers: fromOthers)
            let current = transcript.current
            // Cut by GPT's sentences, a piece of translation no sentence took is not shown on its own.
            if transcript.splits ? !current.text.isEmpty : !current.isEmpty {
                showSentence(current, fromOthers: fromOthers)
            } else if let caption = captions[fromOthers],
                      entries.first(where: { $0.id == caption.id })?.state == .hearing {
                // Words guessed, then taken back (or taken out as the user's): nothing of them is kept.
                captions[fromOthers] = nil
                heardTimes[caption.id] = nil
                remove(caption.id)
            }
            if fromOthers { translateAhead() }
        case .processed(let finalMs, let totalMs):
            if fromOthers { noteProcessed(finalMs: finalMs, totalMs: totalMs) }
        case .finished:
            if let sentence = transcripts[fromOthers]?.finish() { finishSentence(sentence, fromOthers: fromOthers) }
            if draining {
                drained.insert(fromOthers)
                if drained.count == 2 { endDrain() }
            }
        case .failed(let code, let message):
            switch code {
            case 401:
                problem = "Key Soniox không dùng được. Kiểm tra lại trong Cài đặt › Soniox."
                stop()
            case 402, 429:
                problem = "Tài khoản Soniox hết tiền hoặc đang bị giới hạn. Nạp thêm ở console.soniox.com."
                stop()
            case -1:
                // Stopped, its last words still coming in: nothing is opened again.
                if running { problem = "Mất kết nối. Đang nối lại…" }
            default:
                problem = message.isEmpty ? "Soniox gặp lỗi (\(code))." : "Soniox: \(message)"
            }
        case .closed:
            if draining {
                drained.insert(fromOthers)
                if drained.count == 2 { endDrain() }
                return
            }
            guard running, engine == .soniox else { return }
            // Dropped (network, a time limit): what it settled stays, and it is opened again at once
            // (then a few more times, waiting longer), sent again what it had not settled. Let go of
            // at once, so a second word of it closing opens nothing more.
            session.close()
            replayFrom[fromOthers] = (origins[fromOthers] ?? 0) + (transcripts[fromOthers]?.settledEnd ?? 0)
            if let sentence = transcripts[fromOthers]?.finishSettled() { finishSentence(sentence, fromOthers: fromOthers) }
            transcripts[fromOthers] = nil
            sonioxEntries[fromOthers] = nil
            if fromOthers { sonioxToVietnamese = nil } else { sonioxToPartner = nil }
            log(nil, "Soniox mất kết nối, nối lại")
            liveRetries += 1
            guard liveRetries <= Self.reconnectDelays.count else {
                problem = "Không nối lại được Soniox. Kiểm tra mạng rồi bấm nút tròn để nghe lại."
                return stop()
            }
            let delay = Self.reconnectDelays[liveRetries - 1]
            let attempt = startGeneration
            perform {
                if delay > 0 { try? await Task.sleep(nanoseconds: UInt64(delay * 1_000_000_000)) }
                guard !Task.isCancelled, self.startGeneration == attempt, self.running, self.engine == .soniox else { return }
                if fromOthers {
                    if self.sonioxToVietnamese == nil { self.sonioxToVietnamese = self.makeSoniox(target: Language.vietnamese.code) }
                } else {
                    self.openSonioxPartner()
                }
            }
        }
    }

    /// The sentence being said, word by word as Soniox hears and translates it.
    @discardableResult
    private func showSentence(_ sentence: SonioxTranscript.Sentence, fromOthers: Bool) -> UUID {
        let now = Date()
        let speaker = fromOthers ? sentence.speaker : ""
        if let current = captions[fromOthers], let shown = entries.first(where: { $0.id == current.id }) {
            let translation = fromOthers ? shownTranslation(current.id, of: sentence) : sentence.translation
            update(current.id) {
                $0.text = sentence.text
                $0.translation = translation
                if !sentence.language.isEmpty { $0.language = sentence.language }
                $0.speaker = speaker
            }
            // When its words last changed: how long the speaker has said nothing more.
            captions[fromOthers] = (current.id, shown.text == sentence.text ? current.last : now)
            if fromOthers { noteSeen(current.id, sentence) }
            noteHeard(current.id, sentence, fromOthers: fromOthers)
            return current.id
        }
        let entry = Entry(id: UUID(), at: now, mine: !fromOthers,
                          language: sentence.language.isEmpty && !fromOthers ? Language.vietnamese.code : sentence.language,
                          text: sentence.text, translation: sentence.translation,
                          target: fromOthers ? Language.vietnamese.code : partnerLanguage.code, state: .hearing,
                          speaker: speaker)
        entries.append(entry)
        // Someone started a sentence: by its end, GPT's connection is open.
        if sonioxUsesGPT { services.warmUp() }
        captions[fromOthers] = (entry.id, now)
        if fromOthers { noteSeen(entry.id, sentence) }
        noteHeard(entry.id, sentence, fromOthers: fromOthers)
        return entry.id
    }

    /// When the room sentence's newest words came: how long a word has waited for its translation.
    private func noteSeen(_ id: UUID, _ sentence: SonioxTranscript.Sentence) {
        guard sonioxUsesGPT, let end = sentence.endMs else { return }
        var state = ahead[id] ?? Ahead()
        if end > (state.seen.last?.endMs ?? Int.min) { state.seen.append((end, Self.now)) }
        ahead[id] = state
    }

    /// What a room sentence shows of its translation: Soniox's, or GPT's asked ahead once it has come
    /// further, and then until Soniox's has come well past it (the text does not jump between the two
    /// as each comes a little further).
    private func shownTranslation(_ id: UUID, of sentence: SonioxTranscript.Sentence) -> String {
        guard var state = ahead[id] else { return sentence.translation }
        state.soniox = (sentence.translation, sentence.coveredMs)
        let shown = Self.shown(&state)
        ahead[id] = state
        return shown
    }

    private static func shown(_ state: inout Ahead) -> String {
        let soniox = state.soniox ?? (translation: "", coveredMs: nil)
        guard let answer = state.answer else { return soniox.translation }
        let reached = soniox.coveredMs ?? Int.min
        if state.showing {
            if reached > answer.endMs + aheadMargin { state.showing = false }
        } else if soniox.translation.isEmpty || answer.endMs > reached {
            state.showing = true
        }
        return state.showing ? answer.translation : soniox.translation
    }

    /// The room's sentence being said is given to GPT to translate (see `ahead`): once its first word
    /// without a translation has waited `aheadWait` on the screen, as soon as more is said while GPT's
    /// translation is the one shown, or when the speaker pauses (its translation is then ready if the
    /// sentence ends there). One question at a time; Luna, the quick one, whatever the final's model.
    private func translateAhead() {
        guard running, engine == .soniox, sonioxUsesGPT, let apiKey, let caption = captions[true], var state = ahead[caption.id],
              state.asked == nil, state.asks < Self.aheadAsks, let transcript = transcripts[true], !transcript.hasMixedSpeakers,
              let entry = entries.first(where: { $0.id == caption.id }), entry.state == .hearing else { return }
        let sentence = transcript.current
        let text = sentence.text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty, text != state.answer?.text, let end = sentence.endMs,
              sentence.language != Language.vietnamese.code else { return }
        let reached = max(sentence.coveredMs ?? Int.min, state.answer?.endMs ?? Int.min)
        let waited = state.seen.first { $0.endMs > reached }.map { Self.now - $0.at } ?? 0
        // At a pause the answer is asked for the sentence's final translation (when made with Luna too).
        let paused = transcript.ended && !transcript.hasGuess && (quality.model == .luna || reached < end)
        guard paused || waited >= Self.aheadWait || (state.showing && end > reached) else { return }
        state.asked = text
        state.asks += 1
        sonioxLags.asks += 1
        let asks = state.asks
        let id = caption.id
        let context = spokenContext(for: entry)
        let translate = services.translate
        let began = Self.now
        state.task = Task {
            let translation = try? await translate(apiKey, text, .vietnamese, context, .luna, false)
            self.answeredAhead(id, text: text, endMs: end, translation: translation, after: Self.now - began)
        }
        ahead[id] = state
        // A connection that hangs does not hold it up: the question is given up, and asked again.
        Task {
            try? await Task.sleep(nanoseconds: UInt64(Self.aheadPatience * 1_000_000_000))
            guard let state = self.ahead[id], state.asks == asks, state.asked != nil else { return }
            state.task?.cancel()
        }
    }

    private func answeredAhead(_ id: UUID, text: String, endMs: Int, translation: Translation?, after seconds: Double) {
        guard var state = ahead[id] else { return }
        state.asked = nil
        state.task = nil
        guard let translation, !translation.text.isEmpty else {
            ahead[id] = state
            return
        }
        charge { $0.used(translation.usage, by: .luna) }
        sonioxLags.answers += 1
        sonioxLags.answering += seconds
        // Asked for fewer words than an answer already in: not kept.
        if endMs >= (state.answer?.endMs ?? Int.min) { state.answer = (translation.text, text, endMs) }
        let shown = Self.shown(&state)
        ahead[id] = state
        if let entry = entries.first(where: { $0.id == id }), entry.state == .hearing || entry.state == .translating,
           entry.translation != shown {
            update(id) { $0.translation = shown }
            if state.showing { noteAhead(id, endMs: endMs) }
        }
        translateAhead()
    }

    /// GPT's translation asked while the sentence was being said, when it is of exactly its words, and
    /// by the model its translation is made with: waited for when still coming.
    private func aheadTranslation(of entry: Entry, model: TranslationModel) async -> String? {
        guard !entry.mine, model == .luna, let state = ahead[entry.id] else { return nil }
        if state.answer?.text != entry.text, state.asked == entry.text, let task = state.task { await task.value }
        guard let answer = ahead[entry.id]?.answer, answer.text == entry.text else { return nil }
        return answer.translation
    }

    /// When a Soniox sentence was said (`Self.now`'s clock), from where its words are in the sound
    /// sent: the sound goes as it is heard, so the end of what was sent was said when it was sent
    /// (after Stop, nothing more is).
    private func saidTime(_ sentence: SonioxTranscript.Sentence, fromOthers: Bool) -> (from: Double, to: Double) {
        let now = sonioxSentAt[fromOthers] ?? Self.now
        let sent = sonioxSent[fromOthers] ?? 0
        let to = sentence.endMs.map { now - (sent - Double($0) / 1000) } ?? now
        let from = sentence.startMs.map { now - (sent - Double($0) / 1000) } ?? to - 3
        return (min(from, to), to)
    }

    /// When a Soniox sentence was said, and how soon after its first word its words and its first
    /// translation showed (in the session's sound: Soniox's lag and the app's together).
    private func noteHeard(_ id: UUID, _ sentence: SonioxTranscript.Sentence, fromOthers: Bool) {
        let sent = sonioxSent[fromOthers] ?? 0
        var times = heardTimes[id] ?? HeardTime()
        if times.start == nil, let start = sentence.startMs { times.start = Double(start) / 1000 }
        if let end = sentence.endMs.map({ Double($0) / 1000 }) {
            // A word said after all those shown before: how late it came.
            if end > (times.newest ?? -1) {
                times.wordsLate = max(times.wordsLate, sent - end)
                times.newest = end
            }
            times.end = end
        }
        if let covered = sentence.coveredMs.map({ Double($0) / 1000 }), covered > (times.covered ?? -1) {
            times.sonioxLate = max(times.sonioxLate, sent - covered)
            times.covered = covered
        }
        if let start = times.start {
            if times.shown == nil, !sentence.text.isEmpty { times.shown = sent - start }
            if times.translated == nil, !sentence.translation.isEmpty { times.translated = sent - start }
        }
        heardTimes[id] = times
    }

    /// GPT's translation ahead shows: how late after the words it reaches.
    private func noteAhead(_ id: UUID, endMs: Int) {
        guard var times = heardTimes[id] else { return }
        let sent = sonioxSent[true] ?? 0
        times.gptLate = max(times.gptLate ?? 0, sent - Double(endMs) / 1000)
        if times.translated == nil, let start = times.start { times.translated = sent - start }
        heardTimes[id] = times
    }

    /// The room's session told how far it has heard and settled: every half minute, how far behind it
    /// was, in the speed log.
    private func noteProcessed(finalMs: Int, totalMs: Int) {
        let heard = (sonioxSent[true] ?? 0) - Double(totalMs) / 1000
        let settled = Double(totalMs - finalMs) / 1000
        sonioxLags.count += 1
        sonioxLags.heard += heard
        sonioxLags.heardMost = max(sonioxLags.heardMost, heard)
        sonioxLags.settled += settled
        sonioxLags.settledMost = max(sonioxLags.settledMost, settled)
        guard Self.now - sonioxLags.since >= 30 else { return }
        let count = Double(sonioxLags.count)
        var note = "Soniox nửa phút: nghe chậm TB \(SpeedLog.seconds(sonioxLags.heard / count)), tối đa "
            + "\(SpeedLog.seconds(sonioxLags.heardMost)) · chốt chậm TB \(SpeedLog.seconds(sonioxLags.settled / count)), tối đa "
            + "\(SpeedLog.seconds(sonioxLags.settledMost)) · GPT dịch trước \(sonioxLags.asks) lần"
        if sonioxLags.answers > 0 { note += ", trả lời TB \(SpeedLog.seconds(sonioxLags.answering / Double(sonioxLags.answers)))" }
        log(nil, note)
        sonioxLags = SonioxLags(since: Self.now)
    }

    /// A sentence ended. With an OpenAI key it is translated again by GPT, with the meeting's
    /// latest sentences and the glossary (Soniox's own translation shows meanwhile), then kept and
    /// read aloud (the user's always, the others' with Đọc to). Without one, Soniox's is kept.
    private func finishSentence(_ sentence: SonioxTranscript.Sentence, fromOthers: Bool, lag: Double? = nil) {
        let id = showSentence(sentence, fromOthers: fromOthers)
        sonioxEntries[fromOthers, default: [:]][sentence.number] = id
        captions[fromOthers] = nil
        // The phone's Vietnamese voice heard again through the microphone.
        let said = saidTime(sentence, fromOthers: fromOthers)
        if fromOthers, echo.isEcho(sentence.text, from: said.from, to: said.to) {
            log(id, "Soniox: tiếng của máy nghe lại, bỏ")
            heardTimes[id] = nil
            return remove(id)
        }
        var note = "Soniox"
        if fromOthers, !sentence.speaker.isEmpty { note += " · Người \(sentence.speaker)" }
        note += " · \(sentence.language.isEmpty ? "?" : sentence.language) · \(TranscriptFilter.syllableCount(sentence.text)) âm tiết"
        if let lag { note += " · nhận chậm \(SpeedLog.seconds(lag))" }
        if let times = heardTimes[id] {
            if let shown = times.shown { note += " · chữ hiện sau \(SpeedLog.seconds(shown))" }
            // How late after they were said the words, and the translations reaching them, came at worst.
            note += " · chữ chậm tối đa \(SpeedLog.seconds(times.wordsLate))"
            if times.covered != nil { note += " · bản dịch Soniox chậm tối đa \(SpeedLog.seconds(times.sonioxLate))" }
            if let gpt = times.gptLate { note += " · GPT dịch trước chậm tối đa \(SpeedLog.seconds(gpt))" }
        }
        if let asks = ahead[id]?.asks, asks > 0 { note += " · hỏi GPT dịch trước \(asks) lần" }
        log(id, note)
        let language = sentence.text.isEmpty ? sentence.language : Self.language(of: sentence.text, heard: sentence.language)
        // A Vietnamese speaker in the room is shown as they said it.
        guard sonioxUsesGPT, !sentence.text.isEmpty, !fromOthers || language != Language.vietnamese.code else {
            heardTimes[id] = nil
            ahead.removeValue(forKey: id)?.task?.cancel()
            if !language.isEmpty { update(id) { $0.language = language } }
            finishCaption(id)
            guard let entry = entries.first(where: { $0.id == id }), entry.state == .done, !entry.translation.isEmpty else { return }
            if entry.mine || readAloud { sayOnce(entry) }
            return
        }
        let target = fromOthers ? Language.vietnamese : partnerLanguage
        let translation = fromOthers ? shownTranslation(id, of: sentence) : sentence.translation
        update(id) {
            $0.text = sentence.text
            $0.translation = translation
            $0.language = language
            $0.target = target.code
            $0.state = .translating
        }
        if fromOthers { noteSpoken(language, text: sentence.text) }
        sonioxEntries[fromOthers, default: [:]][sentence.number] = id
        perform {
            await self.translateAgain(id, target: target, speaks: true)
            // Soniox's pieces still coming for it go on to it (not to the next sentence), unseen.
            if self.sonioxEntries[fromOthers]?[sentence.number] == id { self.sonioxEntries[fromOthers]?[sentence.number] = nil }
        }
        // GPT that does not answer soon (a slow network): Soniox's translation is read meanwhile.
        guard !fromOthers || readAloud else { return }
        Task {
            try? await Task.sleep(nanoseconds: 5_000_000_000)
            guard let entry = self.entries.first(where: { $0.id == id }), entry.state == .translating,
                  !entry.translation.isEmpty, !self.voiced.contains(id) else { return }
            self.log(id, "GPT chưa xong sau 5 s: đọc bản dịch của Soniox")
            self.sayOnce(entry)
        }
    }

    /// GPT's translation of a sentence heard live (Soniox's, or a Dịch liền caption), with the
    /// meeting's latest sentences: what is shown and kept, and read aloud when `speaks` (the user's
    /// always, the others' with Đọc to). When it fails, the live translation stays.
    private func translateAgain(_ id: UUID, target: Language, speaks: Bool) async {
        let generation = workGeneration
        guard valid(generation), let apiKey, let entry = entries.first(where: { $0.id == id }) else { return }
        // What the partners hear is the user's own words: the app's translation model.
        let model = entry.mine ? SharedStore.model : quality.model
        let began = Date()
        if let early = await aheadTranslation(of: entry, model: model) {
            guard valid(generation) else { return }
            // GPT translated exactly these words while they were being said.
            update(id) {
                $0.translation = early
                $0.state = .done
            }
            log(id, "GPT \(Self.name(of: model)) đã dịch trước, dùng ngay" + heardNote(id, mine: entry.mine))
        } else {
            for attempt in 1...2 {
                do {
                    guard valid(generation) else { return }
                    let result = try await gptTranslation(of: entry, into: target, model: model, key: apiKey)
                    guard valid(generation) else { return }
                    charge { $0.used(result.usage, by: model) }
                    let translation = result.text
                    update(id) {
                        $0.translation = translation
                        $0.state = .done
                    }
                    log(id, "GPT \(Self.name(of: model)) \(SpeedLog.seconds(Date().timeIntervalSince(began)))" + heardNote(id, mine: entry.mine))
                    break
                } catch {
                    // Asked once more a moment later (a busy server, a network that blinked). Meanwhile the
                    // live translation goes on coming in: it was kept as it was when GPT failed, cut short.
                    if attempt == 1, !(error is CancellationError) {
                        log(id, "GPT lỗi sau \(SpeedLog.seconds(Date().timeIntervalSince(began))): hỏi lại sau 1,5 s")
                        try? await Task.sleep(nanoseconds: 1_500_000_000)
                        continue
                    }
                    // The live translation that has come furthest: Soniox's once all of it is in.
                    let kept = keptTranslation(id)
                    update(id) {
                        if let kept { $0.translation = kept }
                        $0.state = $0.translation.isEmpty ? .failed(error.localizedDescription) : .done
                    }
                    log(id, "GPT lỗi sau \(SpeedLog.seconds(Date().timeIntervalSince(began))): giữ bản dịch trực tiếp")
                    heardTimes[id] = nil
                }
            }
        }
        ahead.removeValue(forKey: id)?.task?.cancel()
        guard let done = entries.first(where: { $0.id == id }), done.state == .done else { return }
        record(id)
        if speaks, !done.translation.isEmpty, done.mine || readAloud { sayOnce(done) }
    }

    /// Soniox's translation of the sentences GPT is still translating, as it comes (or GPT's asked ahead,
    /// while it has come further).
    private func showPreviews(_ previews: [SonioxTranscript.Sentence], fromOthers: Bool) {
        for preview in previews {
            guard let id = sonioxEntries[fromOthers]?[preview.number],
                  let entry = entries.first(where: { $0.id == id }),
                  entry.state == .translating || (!sonioxUsesGPT && entry.state == .done) else { continue }
            let translation = fromOthers ? shownTranslation(id, of: preview) : preview.translation
            guard entry.translation != translation else { continue }
            update(id) { $0.translation = translation }
            if !sonioxUsesGPT { record(id) }
            noteHeard(id, preview, fromOthers: fromOthers)
        }
    }

    /// When GPT's translation of a finished sentence failed: of the live translations, the one reaching
    /// furthest into it (Soniox's, once all its pieces are in), or nil to keep what shows.
    private func keptTranslation(_ id: UUID) -> String? {
        guard let state = ahead[id], let soniox = state.soniox else { return nil }
        if let answer = state.answer, soniox.translation.isEmpty || answer.endMs > (soniox.coveredMs ?? Int.min) {
            return answer.translation
        }
        return soniox.translation.isEmpty ? nil : soniox.translation
    }

    /// For the speed log, once GPT's translation of a Soniox sentence shows: how soon after its first
    /// word a translation (Soniox's, or else GPT's) first showed, and GPT's after its last word.
    private func heardNote(_ id: UUID, mine: Bool) -> String {
        guard let times = heardTimes.removeValue(forKey: id), let start = times.start else { return "" }
        let sent = sonioxSent[!mine] ?? 0
        var note = " · bản dịch đầu tiên sau \(SpeedLog.seconds(times.translated ?? sent - start))"
        if let end = times.end { note += " · bản GPT sau \(SpeedLog.seconds(sent - end)) từ lúc ngừng nói" }
        return note
    }

    /// A sentence Soniox ended but whose translation never came, one paused without a full stop (or
    /// said before the user began to speak) whose speaker says nothing more, or one Soniox stopped
    /// sending words for (the connection hung): finished with what is known, after a moment.
    private func expireSentences() {
        let turn = talking || Date() < mineTailUntil
        let roomIsQuiet = Date().timeIntervalSince(roomSpeechAt) >= Self.pauseEnds
        for (fromOthers, current) in captions {
            let quiet = Date().timeIntervalSince(current.last)
            let transcript = transcripts[fromOthers]
            let splits = transcript?.splits == true
            // While the user speaks, the room's Soniox hears their turn and sends no end of sentence:
            // the room's sentence ends after the quiet moment that ends a pause. Not while its words are
            // still guessed (they settle first).
            let paused = transcript?.ended == true
                || (fromOthers && splits && (turn || (roomIsQuiet && transcript?.hasGuess == false)))
            let wait: Double = !paused || transcript?.hasGuess == true ? 8 : splits ? Self.pauseEnds : 2
            guard quiet >= wait else { continue }
            if let sentence = transcripts[fromOthers]?.finish() {
                finishSentence(sentence, fromOthers: fromOthers)
            } else {
                finishCaption(current.id)
                captions[fromOthers] = nil
            }
        }
    }

    // MARK: Speed log

    /// A line of the speed log (`id`: the sentence it is about, by the start of its id).
    private func log(_ id: UUID?, _ text: String) {
        speedLog.add(id.map { "\($0.uuidString.prefix(4)) \(text)" } ?? text)
    }

    /// For the user to send when Hội thoại feels slow: timings, languages and lengths, never words.
    var speedLogText: String {
        let version = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "?"
        return "MSTrans \(version) · nhật ký tốc độ Hội thoại\n" + speedLog.text
    }

    static func name(of model: TranslationModel) -> String { model == .luna ? "Luna" : "Sol" }

    // MARK: Summary

    /// Minutes of the meeting in Vietnamese (what was discussed, agreed and left to do), with
    /// what writing them cost.
    static func summarize(_ meeting: Meeting) async throws -> (text: String, usage: TokenUsage?, model: TranslationModel) {
        guard let apiKey = SharedStore.apiKey else { throw TranslateError.noKey }
        let model = SharedStore.model
        let result = try await Translator(apiKey: apiKey, model: model).write(instructions: summaryInstructions,
                                                                             input: meeting.transcript)
        return (result.text, result.usage, model)
    }

    func summarizeCurrent() async {
        let generation = workGeneration
        guard valid(generation), !meeting.lines.isEmpty, !summarizing else { return }
        summarizing = true
        let snapshot = meeting
        let request = Task { try await Self.summarize(snapshot) }
        summaryJob = request
        defer {
            if generation == workGeneration { summarizing = false; summaryJob = nil }
        }
        do {
            let summary = try await request.value
            guard valid(generation), meeting.id == snapshot.id, meeting.lines.count == snapshot.lines.count, meeting.topic == snapshot.topic else { return }
            meeting.summary = summary.text
            charge { $0.used(summary.usage, by: summary.model) }
            saveMeeting(meeting)
        } catch {
            guard valid(generation) else { return }
            problem = error.localizedDescription
        }
    }

    private static let summaryInstructions = """
    You write the minutes of a business meeting for a Vietnamese professional. The input is its transcript: each \
    sentence with its time, who spoke ("Tôi" is the user, otherwise the language spoken, after "Người 1", "Người 2"… \
    or the name the user gave that person, when the speakers were told apart, which may now and then be wrong), \
    what was said (recognised \
    automatically, so it may hold recognition mistakes) and its translation. Write in Vietnamese, short and plain, \
    under these headings: "Nội dung chính" (bullets), "Đã thống nhất" (decisions; numbers, prices, quantities and \
    dates exactly as said), "Việc cần làm" (who does what, by when, when said), "Còn bỏ ngỏ" (open questions). \
    Leave out a heading with nothing under it. Never add anything the transcript does not say.
    """

    // MARK: Demo (CI screenshots)

    private func fillDemo() {
        let lines: [(Bool, String, String, String, String)] = [
            (false, "zh", "这个型号的价格是多少？如果订五百台，可以便宜一点吗？", "Mẫu này giá bao nhiêu? Nếu đặt 500 chiếc thì có bớt được không?", "vi"),
            (true, "vi", "Nếu anh đặt năm trăm chiếc, bên em giảm năm phần trăm và giao trong hai tuần.",
             "如果您订五百台，我们可以优惠百分之五，两周内交货。", "zh"),
            (false, "zh", "好的，那我们下周一确认订单。", "Được, vậy thứ Hai tuần sau chúng tôi xác nhận đơn hàng.", "vi"),
        ]
        var at = Date().addingTimeInterval(-90)
        // Two partners told apart, the second one named by the user: each in their own colour.
        var voice = 0
        for (mine, language, text, translation, target) in lines {
            if !mine { voice += 1 }
            let speaker = mine ? "" : String(voice)
            entries.append(Entry(id: UUID(), at: at, mine: mine, language: language, text: text, translation: translation,
                                 target: target, state: .done, speaker: speaker))
            meeting.lines.append(Meeting.Line(at: at, mine: mine, language: language, text: text, translation: translation,
                                              target: target, speaker: mine ? nil : speaker))
            at.addTimeInterval(25)
        }
        meeting.speakerNames = ["2": "Chị Lý"]
        entries.append(Entry(id: UUID(), at: at, mine: false, language: "", text: "", translation: "", target: "vi",
                             state: .recognizing))
        detectedPartner = Language.named("zh")
    }
}
