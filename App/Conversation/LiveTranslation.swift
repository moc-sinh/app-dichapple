import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

/// What OpenAI's live speech translation (`gpt-realtime-translate`) sends back while people talk.
enum LiveEvent: Equatable {
    case ready
    /// More of what was said, as recognised.
    case source(String)
    /// More of its translation.
    case target(String)
    /// More of the translation spoken: 24 kHz mono PCM16.
    case audio(Data)
    case failed(code: String, message: String)
    case closed

    static func parse(_ text: String) -> LiveEvent? {
        guard let data = text.data(using: .utf8),
              let object = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any],
              let type = object["type"] as? String else { return nil }
        switch type {
        case "session.updated":
            return .ready
        case "session.closed":
            return .closed
        case "session.input_transcript.delta":
            return (object["delta"] as? String).map(LiveEvent.source)
        case "session.output_transcript.delta":
            return (object["delta"] as? String).map(LiveEvent.target)
        case "session.output_audio.delta":
            guard (object["sample_rate"] as? Int ?? PCM.rate) == PCM.rate,
                  (object["channels"] as? Int ?? 1) == 1,
                  (object["format"] as? String ?? "pcm16") == "pcm16",
                  let delta = object["delta"] as? String, let audio = Data(base64Encoded: delta),
                  !audio.isEmpty, audio.count.isMultiple(of: 2) else { return nil }
            return .audio(audio)
        case "error":
            let error = object["error"] as? [String: Any] ?? object
            return .failed(code: error["code"] as? String ?? "error", message: error["message"] as? String ?? "")
        default:
            return nil
        }
    }

    /// Sound for the session (24 kHz mono PCM16). Base64 needs no escaping in JSON, and this goes
    /// ten times a second.
    static func appendMessage(_ pcm: Data) -> String {
        #"{"type":"session.input_audio_buffer.append","audio":""# + pcm.base64EncodedString() + #""}"#
    }

    static func languageMessage(_ code: String) -> String {
        #"{"type":"session.update","session":{"audio":{"input":{"transcription":{"model":"gpt-realtime-whisper"}},"output":{"language":""# + code + #""}}}}"#
    }

    static let closeMessage = #"{"type":"session.close"}"#
}

/// One live translation session: sound goes in, and its translation into one language comes back
/// as text and voice while the speaker is still talking. Two-way talk needs one per direction.
/// Used on the main queue only: what the socket says is handled there too.
final class LiveSession {
    /// The languages OpenAI's live translation can speak (any of 70 can be heard).
    static let outputLanguages: Set<String> = ["vi", "en", "zh", "ja", "ko", "es", "pt", "fr", "de", "ru", "it", "hi", "id"]

    static func outputCode(for language: Language) -> String? {
        let code = language.code == "zh-Hant" ? "zh" : language.code
        return outputLanguages.contains(code) ? code : nil
    }

    let language: String
    /// Called on the main queue.
    var onEvent: ((LiveEvent) -> Void)?
    var isOpen: Bool { wire.isOpen }
    private let apiKey: String
    private let wire: ConversationSocketSession

    init(apiKey: String, language: String,
         makeSocket: @escaping (URLRequest) -> ConversationSocket = ConversationSocketSession.makeSocket) {
        self.apiKey = apiKey
        self.language = language
        self.wire = ConversationSocketSession(maxPendingFrames: 32, maxPendingBytes: 256 * 1024,
                                              waitsForConfiguration: true, makeSocket: makeSocket)
        wire.onText = { [weak self] text in self?.received(text) }
        wire.onFailure = { [weak self] status, error in
            let event: LiveEvent
            switch status {
            case 401: event = .failed(code: "invalid_api_key", message: "")
            case 403, 404: event = .failed(code: "model_not_available", message: "")
            default: event = .failed(code: "network", message: error.localizedDescription)
            }
            self?.onEvent?(event)
        }
        wire.onClosed = { [weak self] in self?.onEvent?(.closed) }
    }

    func open() {
        guard let url = URL(string: "wss://api.openai.com/v1/realtime/translations?model=gpt-realtime-translate") else { return }
        wire.open(url: url, apiKey: apiKey, configuration: LiveEvent.languageMessage(language))
    }

    /// 24 kHz mono PCM16, about 100 ms at a time.
    func send(audio pcm: Data) {
        guard wire.acceptsAudio(pcm) else { return }
        wire.send(.string(LiveEvent.appendMessage(pcm)))
    }

    /// Asks for what is still on its way, then ends the session.
    func close() {
        wire.close(after: LiveEvent.closeMessage)
    }

    /// Stops without releasing any later captions from this session, e.g. after access is revoked.
    func cancel() { wire.cancel() }

    private func received(_ text: String) {
        guard let event = LiveEvent.parse(text) else { return }
        switch event {
        case .ready:
            if wire.configured() { onEvent?(event) }
        case .closed:
            wire.finish()
        case .failed where !wire.isConfigured:
            wire.finish(reporting: { [weak self] in self?.onEvent?(event) })
        default:
            onEvent?(event)
        }
    }
}

/// The socket boundary lets tests deliver real protocol messages without an API key or network.
protocol ConversationSocket: AnyObject {
    var maximumMessageSize: Int { get set }
    var statusCode: Int { get }
    func resume()
    func cancel(with closeCode: URLSessionWebSocketTask.CloseCode, reason: Data?)
    func sendMessage(_ message: URLSessionWebSocketTask.Message, completion: @escaping (Error?) -> Void)
    func receiveMessage(_ completion: @escaping (Result<URLSessionWebSocketTask.Message, Error>) -> Void)
}

extension URLSessionWebSocketTask: ConversationSocket {
    var statusCode: Int { (response as? HTTPURLResponse)?.statusCode ?? 0 }
    func sendMessage(_ message: Message, completion: @escaping (Error?) -> Void) { send(message) { completion($0) } }
    func receiveMessage(_ completion: @escaping (Result<Message, Error>) -> Void) { receive { completion($0) } }
}

/// Main-queue driver shared by the two conversation protocols. Only one message is in flight in
/// each direction. A slow send cannot grow URLSession's queue indefinitely.
final class ConversationSocketSession {
    private typealias Message = URLSessionWebSocketTask.Message
    private static let session: URLSession = {
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 30
        return URLSession(configuration: config)
    }()
    private static let maxMessageBytes = 1024 * 1024
    private static let maxAudioBytes = PCM.rate * 2

    static func makeSocket(_ request: URLRequest) -> ConversationSocket {
        session.webSocketTask(with: request)
    }

    var onText: ((String) -> Void)?
    var onFailure: ((Int, Error) -> Void)?
    var onClosed: (() -> Void)?
    var isOpen: Bool { socket != nil && endMessage == nil }
    private(set) var isConfigured = false
    private let maxPendingBytes: Int
    private let waitsForConfiguration: Bool
    private let makeSocket: (URLRequest) -> ConversationSocket
    private var socket: ConversationSocket?
    private var pending: [(Message, Int)?]
    private var head = 0
    private var pendingCount = 0
    private var pendingBytes = 0
    private var writing = false
    private var endMessage: String?
    private var endSent = false
    private var timeout: DispatchWorkItem?
    private var generation = 0
    private var lastWrite: TimeInterval = 0

    init(maxPendingFrames: Int, maxPendingBytes: Int, waitsForConfiguration: Bool,
         makeSocket: @escaping (URLRequest) -> ConversationSocket) {
        self.maxPendingBytes = maxPendingBytes
        self.waitsForConfiguration = waitsForConfiguration
        self.makeSocket = makeSocket
        self.pending = Array(repeating: nil, count: maxPendingFrames)
    }

    deinit {
        timeout?.cancel()
        socket?.cancel(with: .goingAway, reason: nil)
    }

    func open(url: URL, apiKey: String, configuration: String) {
        guard socket == nil else { return }
        generation += 1
        var request = URLRequest(url: url)
        request.setValue("Bearer \(apiKey)", forHTTPHeaderField: "Authorization")
        let socket = makeSocket(request)
        self.socket = socket
        isConfigured = !waitsForConfiguration
        socket.maximumMessageSize = Self.maxMessageBytes
        socket.resume()
        startTimeout(seconds: 10)
        write(.string(configuration), on: socket)
        receive(from: socket)
    }

    func acceptsAudio(_ pcm: Data) -> Bool {
        isOpen && !pcm.isEmpty && pcm.count <= Self.maxAudioBytes && pcm.count.isMultiple(of: 2)
    }

    func send(_ message: URLSessionWebSocketTask.Message) {
        guard isOpen else { return }
        let size: Int
        switch message {
        case .data(let data): size = data.count
        case .string(let text): size = text.utf8.count
        @unknown default: return
        }
        guard pendingCount < pending.count, size <= maxPendingBytes - pendingBytes else {
            failed(URLError(.networkConnectionLost))
            return
        }
        pending[(head + pendingCount) % pending.count] = (message, size)
        pendingCount += 1
        pendingBytes += size
        sendNext()
    }

    func keepAlive(_ text: String, afterIdleSeconds seconds: TimeInterval) {
        guard !writing, pendingCount == 0, ProcessInfo.processInfo.systemUptime - lastWrite >= seconds else { return }
        send(.string(text))
    }

    func configured() -> Bool {
        guard socket != nil, !isConfigured else { return false }
        isConfigured = true
        if endMessage == nil { stopTimeout() }
        sendNext()
        return true
    }

    func close(after finalMessage: String) {
        guard isOpen else { return }
        endMessage = finalMessage
        startTimeout(seconds: 15)
        sendNext()
    }

    func finish(reporting report: (() -> Void)? = nil) {
        end(with: .normalClosure, reporting: report, notify: true)
    }

    func cancel() {
        // Also invalidate notifications already queued by the previous socket.
        generation += 1
        end(with: .goingAway, reporting: nil, notify: false)
    }

    private func failed(_ error: Error) {
        guard let socket else { return }
        let status = socket.statusCode
        let report: (() -> Void)? = endMessage == nil ? { [weak self] in self?.onFailure?(status, error) } : nil
        end(with: .goingAway, reporting: report, notify: true)
    }

    private func end(with code: URLSessionWebSocketTask.CloseCode, reporting report: (() -> Void)?, notify: Bool) {
        guard let socket else { return }
        self.socket = nil
        pending = Array(repeating: nil, count: pending.count)
        head = 0
        pendingCount = 0
        pendingBytes = 0
        writing = false
        endMessage = nil
        endSent = false
        isConfigured = false
        stopTimeout()
        socket.cancel(with: code, reason: nil)
        if notify {
            let ended = generation
            DispatchQueue.main.async { [weak self] in
                guard let self, self.generation == ended else { return }
                report?()
                if self.generation == ended { self.onClosed?() }
            }
        }
    }

    private func startTimeout(seconds: TimeInterval) {
        stopTimeout()
        let current = generation
        let timeout = DispatchWorkItem { [weak self] in
            guard let self, self.generation == current else { return }
            self.failed(URLError(.timedOut))
        }
        self.timeout = timeout
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds, execute: timeout)
    }

    private func stopTimeout() {
        timeout?.cancel()
        timeout = nil
    }

    private func sendNext() {
        guard let socket, !writing, isConfigured else { return }
        if let (message, size) = pending[head] {
            pending[head] = nil
            head = (head + 1) % pending.count
            pendingCount -= 1
            pendingBytes -= size
            write(message, on: socket)
        } else if let endMessage, !endSent {
            endSent = true
            write(.string(endMessage), on: socket)
        }
    }

    private func write(_ message: Message, on socket: ConversationSocket) {
        writing = true
        lastWrite = ProcessInfo.processInfo.systemUptime
        socket.sendMessage(message) { [weak self, weak socket] error in
            DispatchQueue.main.async { [weak self, weak socket] in
                guard let self, let socket, socket === self.socket else { return }
                self.writing = false
                if let error { self.failed(error) }
                else {
                    if self.isConfigured, self.endMessage == nil { self.stopTimeout() }
                    self.sendNext()
                }
            }
        }
    }

    private func receive(from socket: ConversationSocket) {
        socket.receiveMessage { [weak self, weak socket] result in
            DispatchQueue.main.async { [weak self, weak socket] in
                guard let self, let socket, socket === self.socket else { return }
                switch result {
                case .failure(let error): self.failed(error)
                case .success(let message):
                    switch message {
                    case .string(let text): self.onText?(text)
                    case .data(let data):
                        if let text = String(data: data, encoding: .utf8) { self.onText?(text) }
                    @unknown default: break
                    }
                }
                if socket === self.socket { self.receive(from: socket) }
            }
        }
    }
}

/// Dịch liền is paid by the minute of sound sent, so a quiet room is not sent: sound goes to a
/// session while someone speaks, with the half second before (the first syllable) and the three
/// seconds after (so it finishes the sentence), and nothing while nobody speaks.
struct LiveGate {
    /// In samples (24 kHz PCM16): half a second, and three.
    static let preroll = PCM.rate / 2
    static let hold = PCM.rate * 3

    private var buffered: [Data] = []
    private var left = 0

    /// The sound just heard (any length), and whether someone is speaking in it; returns what to send now.
    mutating func feed(_ chunk: Data, speech: Bool) -> [Data] {
        if speech {
            left = Self.hold
            let out = buffered + [chunk]
            buffered = []
            return out
        }
        if left > 0 {
            left -= chunk.count / 2
            return [chunk]
        }
        buffered.append(chunk)
        // The last piece, and those before it that fit in the half second.
        var kept = buffered[buffered.count - 1].count / 2
        var first = buffered.count - 1
        while first > 0, kept + buffered[first - 1].count / 2 <= Self.preroll {
            first -= 1
            kept += buffered[first].count / 2
        }
        buffered.removeFirst(first)
        return []
    }

    mutating func reset() {
        buffered = []
        left = 0
    }
}

/// Dịch liền's captions, cut into sentences. OpenAI's live translation sends what it heard and its
/// translation as two streams of pieces, saying neither where a sentence ends nor which sentence a
/// piece of translation belongs to; and a room that talks on never goes quiet for long, so one
/// caption ran on for minutes, several people in it. A caption is cut after a full stop once it is
/// a few seconds long (after a comma once it is long, anywhere once it is very long), and the
/// translation still coming for it goes to it (`awaiting`) until it has as many sentence ends as
/// what was said, or none has come for a while.
struct LiveCaptions {
    struct Caption: Equatable {
        let number: Int
        var text = ""
        var translation = ""
        /// When its first piece came (seconds, any clock).
        let started: Double
    }

    /// Nothing heard this long: the caption ends; after a full stop, sooner (it waited 2.5 s for GPT).
    static let quiet = 2.5
    static let quietAfterFullStop = 0.8
    /// A caption is cut after a full stop once it is this long; after a comma, and anywhere.
    static let shortest = 3.0
    static let long = 10.0
    static let longest = 20.0
    /// No piece of its translation this long: an ended caption's translation is done.
    static let translationQuiet = 3.0

    /// The caption being heard.
    private(set) var current: Caption?
    /// Ended captions whose translation may still be coming, oldest first.
    private(set) var awaiting: [Caption] = []
    private var released: [Caption] = []
    private var last: Double = 0
    private var lastPiece: [Int: Double] = [:]
    private var nextNumber = 1

    /// More of what was said; returns the caption it ended, if any.
    mutating func heard(_ delta: String, now: Double) -> Caption? {
        var ended: Caption?
        if let caption = current, cuts(caption, before: delta, now: now) { ended = finishCurrent(now: now) }
        begin(now: now)
        current?.text += delta
        last = now
        return ended
    }

    /// More of the translation; returns the number of the caption it went to.
    mutating func translated(_ delta: String, now: Double) -> Int {
        while let first = awaiting.first {
            if Self.isComplete(first) || now - (lastPiece[first.number] ?? now) > Self.translationQuiet {
                release(first.number)
                continue
            }
            awaiting[0].translation += delta
            lastPiece[first.number] = now
            return first.number
        }
        begin(now: now)
        current?.translation += delta
        last = now
        return current?.number ?? 0
    }

    /// Time passing: the caption being heard ends after a quiet moment; returns it.
    mutating func tick(now: Double) -> Caption? {
        for caption in awaiting where now - (lastPiece[caption.number] ?? now) > Self.translationQuiet {
            release(caption.number)
        }
        guard let caption = current else { return nil }
        let ended = caption.text.trimmingCharacters(in: .whitespacesAndNewlines).last.map(Self.sentenceEnds.contains) == true
        guard now - last >= (ended ? Self.quietAfterFullStop : Self.quiet) else { return nil }
        return finishCurrent(now: now)
    }

    /// Listening stops, or the session is gone: everything ends as it is; returns the caption heard.
    mutating func finishAll(now: Double) -> Caption? {
        let ended = current == nil ? nil : finishCurrent(now: now)
        while let first = awaiting.first { release(first.number) }
        return ended
    }

    /// Captions whose translation is in (or stopped coming), since this was last asked.
    mutating func takeReleased() -> [Caption] {
        defer { released = [] }
        return released
    }

    private mutating func begin(now: Double) {
        guard current == nil else { return }
        current = Caption(number: nextNumber, started: now)
        nextNumber += 1
    }

    private mutating func finishCurrent(now: Double) -> Caption? {
        guard let caption = current else { return nil }
        current = nil
        if caption.text.contains(where: { $0.isLetter || $0.isNumber }), !Self.isComplete(caption) {
            awaiting.append(caption)
            lastPiece[caption.number] = now
            while awaiting.count > 2 { release(awaiting[0].number) }
        } else {
            released.append(caption)
        }
        return caption
    }

    private mutating func release(_ number: Int) {
        guard let index = awaiting.firstIndex(where: { $0.number == number }) else { return }
        released.append(awaiting.remove(at: index))
        lastPiece[number] = nil
    }

    /// A piece of speech after the caption's end of sentence (or clause, or anything, as it grows).
    private func cuts(_ caption: Caption, before delta: String, now: Double) -> Bool {
        guard delta.contains(where: { $0.isLetter || $0.isNumber }),
              let end = caption.text.trimmingCharacters(in: .whitespacesAndNewlines).last else { return false }
        let age = now - caption.started
        if Self.sentenceEnds.contains(end) { return age >= Self.shortest }
        if ",，、;；:：".contains(end) { return age >= Self.long }
        return age >= Self.longest
    }

    private static let sentenceEnds = ".?!。？！…"

    /// Sentence ends in `text` ("..." is one).
    static func ends(_ text: String) -> Int {
        var count = 0
        var previous = false
        for character in text {
            let end = sentenceEnds.contains(character)
            if end, !previous { count += 1 }
            previous = end
        }
        return count
    }

    /// Its translation has as many sentence ends as what was said.
    static func isComplete(_ caption: Caption) -> Bool {
        let said = ends(caption.text)
        return said > 0 && ends(caption.translation) >= said
    }
}
