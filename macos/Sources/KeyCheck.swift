import Foundation

/// A key tried before a meeting depends on it. The answer is the service's own, over the connection Hội
/// thoại itself uses: Soniox is sent half a second of silence (next to nothing on the bill), Google is
/// asked for its list of voices (free). Nothing is kept, and the key is never written into a message.
enum KeyCheck {
    struct Verdict: Equatable {
        let works: Bool
        /// What the person reads under the key's box.
        let message: String
    }

    /// How long a service is waited for before the check gives up.
    static let patience: TimeInterval = 12

    /// Opens a Soniox session with `apiKey` as a meeting would, sends half a second of silence and asks
    /// for it to be settled. Any answer that is not a refusal means the key is taken. Called on the main
    /// queue, as the session is; `done` is called there, once.
    static func soniox(_ apiKey: String, patience: TimeInterval = KeyCheck.patience,
                       makeSocket: @escaping (URLRequest) -> ConversationSocket = ConversationSocketSession.makeSocket,
                       done: @escaping (Verdict) -> Void) {
        let key = apiKey.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !key.isEmpty else {
            done(Verdict(works: false, message: "Chưa có key Soniox để kiểm tra."))
            return
        }
        let session = SonioxSession(apiKey: key, target: Language.vietnamese.code, hints: ["en", "vi"], glossary: "",
                                    speakers: false, makeSocket: makeSocket)
        var answered = false
        // The session is kept until it has answered (or the wait is over), then dropped.
        let answer: (Verdict) -> Void = { result in
            guard !answered else { return }
            answered = true
            session.onEvent = nil
            session.cancel()
            done(result)
        }
        session.onEvent = { event in
            switch event {
            case .tokens, .processed, .finished:
                answer(Verdict(works: true, message: "Key Soniox dùng được."))
            case .failed(let code, let message):
                answer(sonioxFailure(code: code, said: message.replacingOccurrences(of: key, with: "…")))
            case .closed:
                answer(Verdict(works: false, message: "Soniox đóng kết nối mà không trả lời. Thử lại sau ít phút."))
            }
        }
        session.open()
        let silence = Data(count: PCM.rate / 10 * 2)
        for _ in 0..<5 { session.send(audio: silence) }
        session.finalize()
        DispatchQueue.main.asyncAfter(deadline: .now() + patience) {
            answer(Verdict(works: false, message: "Soniox không trả lời. Kiểm tra mạng rồi thử lại."))
        }
    }

    static func sonioxFailure(code: Int, said: String) -> Verdict {
        switch code {
        case 401:
            return Verdict(works: false, message: "Key Soniox không đúng. Chép lại key ở console.soniox.com rồi dán vào đây.")
        case 402, 429:
            return Verdict(works: false,
                          message: "Key đúng, nhưng tài khoản Soniox hết tiền hoặc đang bị giới hạn. Nạp thêm ở console.soniox.com.")
        case -1:
            return Verdict(works: false, message: "Không kết nối được Soniox. Kiểm tra mạng rồi thử lại.")
        default:
            return Verdict(works: false, message: said.isEmpty ? "Soniox gặp lỗi (\(code))." : "Soniox từ chối: \(said)")
        }
    }

    /// Asks Google for its Vietnamese voices with `apiKey`: the key, the API switched on, the quota.
    static func google(_ apiKey: String) async -> Verdict {
        let key = apiKey.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !key.isEmpty else { return Verdict(works: false, message: "Chưa có key Google để kiểm tra.") }
        guard let failure = await GoogleVoice(apiKey: key).check() else {
            return Verdict(works: true, message: "Key Google dùng được.")
        }
        if failure == .badKey {
            return Verdict(works: false, message: "Key Google không đúng. Chép lại key ở console.cloud.google.com rồi dán vào đây.")
        }
        return Verdict(works: false, message: MacInfo.onMac(failure.localizedDescription).replacingOccurrences(of: key, with: "…"))
    }
}
