import Foundation

/// Lifecycle checks inside the packaged app with a synthetic microphone and delayed service replies.
@available(macOS 14.0, *)
@MainActor
enum MacConversationChecks {
    /// Intentionally ignores task cancellation, like a permission sheet or network reply already on its way.
    private actor Reply<Value: Sendable> {
        var waiting: Bool { continuation != nil }
        private var continuation: CheckedContinuation<Value, Never>?
        private var released: Value?

        func wait() async -> Value {
            if let released { return released }
            return await withCheckedContinuation { continuation = $0 }
        }

        func release(_ value: Value) {
            released = value
            continuation?.resume(returning: value)
            continuation = nil
        }
    }

    static func run() async -> [(Bool, String)] {
        let suite = "MSTrans.ConversationChecks." + UUID().uuidString
        guard let defaults = UserDefaults(suiteName: suite) else { return [(false, "conversation: isolated preferences")] }
        defer { defaults.removePersistentDomain(forName: suite) }
        var results: [(Bool, String)] = []
        for revoke in [false, true] {
            let permit = Reply<Bool>()
            var allowed = true
            var openings = 0
            let model = ConversationModel(defaults: defaults, hasAccess: { allowed }, permission: { await permit.wait() },
                                          personalKey: { "fixture" }, openAudio: { _, _ in openings += 1 })
            model.engine = .accurate
            model.services.warmUp = {}
            let launch = Task { await model.start() }
            let waiting = await until { await permit.waiting }
            if revoke { allowed = false } else { model.stop() }
            await permit.release(true)
            await launch.value
            results.append((waiting && openings == 0 && !model.running && !model.starting,
                            revoke ? "conversation: revoked access during permission never opens audio"
                                   : "conversation: closing during permission never opens audio"))
            model.abort()
        }

        let recognition = Reply<String>()
        var stream: AudioIO?
        var allowed = true
        let model = ConversationModel(defaults: defaults, hasAccess: { allowed }, permission: { true },
                                      personalKey: { "fixture" }, openAudio: { audio, _ in stream = audio })
        model.engine = .accurate
        model.services = ConversationServices(transcribe: { _, _, _ in
            SpeechServices.Transcript(text: await recognition.wait(), language: "vi")
        }, translate: { _, _, _, _, _, _ in throw CancellationError() },
           speak: { _, _, _, _, _ in throw CancellationError() }, warmUp: {})
        await model.start()
        model.talk(true)
        if let stream, let sink = stream.onSamples {
            stream.queue.async { sink(Array(repeating: 4_000, count: PCM.rate)) }
        }
        model.talk(false)
        let pending = await until { await recognition.waiting }
        allowed = false
        model.abort()
        await recognition.release("Mai tôi sẽ gửi báo giá cho anh.")
        try? await Task.sleep(nanoseconds: 60_000_000)
        results.append((pending && !model.running && model.entries.isEmpty && model.meeting.lines.isEmpty && model.spent == 0,
                        "conversation: revocation discards a late recognition and charge"))
        results.append((await savesLiveTail(defaults: defaults), "conversation: final live translation after Stop is saved in the minutes"))
        return results
    }

    private final class Socket: ConversationSocket {
        typealias Message = URLSessionWebSocketTask.Message
        var maximumMessageSize = 0
        var statusCode: Int { 101 }
        var read: ((Result<Message, Error>) -> Void)?
        var closeRequested = false
        func resume() {}
        func cancel(with closeCode: URLSessionWebSocketTask.CloseCode, reason: Data?) { read = nil }
        func sendMessage(_ message: Message, completion: @escaping (Error?) -> Void) {
            if case .string(let json) = message, json == LiveEvent.closeMessage { closeRequested = true }
            completion(nil)
        }
        func receiveMessage(_ completion: @escaping (Result<Message, Error>) -> Void) { read = completion }
        func receive(_ json: String) {
            let deliver = read
            read = nil
            deliver?(.success(.string(json)))
        }
    }

    private static func savesLiveTail(defaults: UserDefaults) async -> Bool {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("MSTrans-live-" + UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: directory) }
        var sockets: [String: Socket] = [:]
        let model = ConversationModel(defaults: defaults, permission: { true }, personalKey: { "fixture" },
            liveSession: { key, language in
                let socket = Socket()
                sockets[language] = socket
                return LiveSession(apiKey: key, language: language, makeSocket: { _ in socket })
            }, saveMeeting: { meeting in
                if !meeting.lines.isEmpty { try? MeetingStore.write(meeting, to: directory) }
            }, openAudio: { _, _ in })
        defer { model.abort() }
        model.engine = .live
        model.partnerCode = "en"
        model.services = ConversationServices(transcribe: { _, _, _ in throw CancellationError() },
            translate: { _, _, _, _, _, _ in throw CancellationError() },
            speak: { _, _, _, _, _ in throw CancellationError() }, warmUp: {})
        await model.start()
        guard let mine = sockets["en"], let room = sockets["vi"] else { return false }
        guard await until({ mine.read != nil && room.read != nil }) else { return false }
        mine.receive(#"{"type":"session.updated"}"#)
        room.receive(#"{"type":"session.updated"}"#)
        guard await until({ mine.read != nil && room.read != nil }) else { return false }
        mine.receive(#"{"type":"session.input_transcript.delta","delta":"Mai giao hàng."}"#)
        guard await until({ mine.read != nil && model.entries.last?.text == "Mai giao hàng." }) else { return false }
        mine.receive(#"{"type":"session.output_transcript.delta","delta":"Deliver"}"#)
        guard await until({ mine.read != nil && model.entries.last?.translation == "Deliver" }) else { return false }
        model.stop()
        guard await until({ mine.closeRequested && room.closeRequested }) else { return false }
        room.receive(#"{"type":"session.closed"}"#)
        mine.receive(#"{"type":"session.output_transcript.delta","delta":" tomorrow."}"#)
        guard await until({ mine.read != nil && model.entries.last?.translation == "Deliver tomorrow." }) else { return false }
        mine.receive(#"{"type":"session.closed"}"#)
        guard await until({ !model.finishingCapture && model.meeting.lines.count == 1 }),
              let saved = try? MeetingStore.read(from: directory), saved.count == 1,
              let minutes = saved.first, minutes.lines.count == 1, let line = minutes.lines.first else { return false }
        return line.mine && line.text == "Mai giao hàng." && line.translation == "Deliver tomorrow."
    }

    private static func until(_ condition: () async -> Bool) async -> Bool {
        let deadline = Date().addingTimeInterval(2)
        while Date() < deadline {
            if await condition() { return true }
            try? await Task.sleep(nanoseconds: 10_000_000)
        }
        return false
    }
}
