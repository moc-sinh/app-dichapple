import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

typealias Message = URLSessionWebSocketTask.Message

final class ScriptSocket: ConversationSocket {
    var statusCode = 0
    var maximumMessageSize = 0
    var autoWrite = true
    var request: URLRequest?
    var writes: [Message] = []
    var cancellations: [URLSessionWebSocketTask.CloseCode] = []
    var finishWrite: ((Error?) -> Void)?
    var finishRead: ((Result<Message, Error>) -> Void)?

    func resume() {}
    func cancel(with code: URLSessionWebSocketTask.CloseCode, reason: Data?) { cancellations.append(code) }

    func sendMessage(_ message: Message, completion: @escaping (Error?) -> Void) {
        expect(finishWrite == nil, "Concurrent socket writes")
        writes.append(message)
        if autoWrite { completion(nil) } else { finishWrite = completion }
    }

    func receiveMessage(_ completion: @escaping (Result<Message, Error>) -> Void) {
        expect(finishRead == nil, "Concurrent socket reads")
        finishRead = completion
    }

    func sent(_ index: Int) -> String? {
        guard index < writes.count, case .string(let text) = writes[index] else { return nil }
        return text
    }

    func completeWrite(_ error: Error? = nil) {
        let callback = finishWrite
        finishWrite = nil
        expect(callback != nil, "Expected a pending socket write")
        callback?(error)
    }

    func receive(_ result: Result<Message, Error>) {
        let callback = finishRead
        finishRead = nil
        expect(callback != nil, "Expected a pending socket read")
        callback?(result)
    }

    func receive(_ text: String) { receive(.success(.string(text))) }
}

func expect(_ condition: @autoclosure () -> Bool, _ name: String) {
    guard condition() else {
        FileHandle.standardError.write(Data("FAIL \(name)\n".utf8))
        exit(1)
    }
}

func until(_ name: String, _ condition: () -> Bool) {
    let deadline = Date().addingTimeInterval(2)
    while !condition(), Date() < deadline {
        RunLoop.current.run(until: Date().addingTimeInterval(0.005))
    }
    expect(condition(), name)
}

func object(_ text: String?) -> [String: Any] {
    guard let text, let value = try? JSONSerialization.jsonObject(with: Data(text.utf8)),
          let parsed = value as? [String: Any] else { return [:] }
    return parsed
}

func points(_ text: String) { print("PASS \(text)") }

do {
    let wire = ScriptSocket()
    wire.autoWrite = false
    let session = LiveSession(apiKey: "test-value", language: "zh", makeSocket: { request in
        wire.request = request
        return wire
    })
    var events: [LiveEvent] = []
    session.onEvent = { events.append($0) }
    session.open()
    session.send(audio: Data([0x02, 0x00]))
    let config = object(wire.sent(0))
    let audio = (config["session"] as? [String: Any])?["audio"] as? [String: Any]
    let input = audio?["input"] as? [String: Any]
    let transcription = input?["transcription"] as? [String: String]
    expect(transcription?["model"] == "gpt-realtime-whisper", "OpenAI input transcript should be enabled")
    expect(wire.request?.value(forHTTPHeaderField: "Authorization") == "Bearer test-value", "OpenAI Bearer header")
    expect(wire.maximumMessageSize == 1_048_576, "Incoming WebSocket messages should be bounded")
    wire.completeWrite()
    wire.receive(#"{"type":"session.created"}"#)
    until("Read resumed after session.created") { wire.finishRead != nil }
    expect(wire.writes.count == 1 && events.isEmpty, "Audio and ready event must wait for target configuration acknowledgement")
    wire.receive(#"{"type":"session.updated"}"#)
    until("Audio after acknowledging config") { wire.writes.count == 2 }
    expect(events == [.ready], "Single ready event")
    session.close()
    expect(!session.isOpen && wire.writes.count == 2 && wire.cancellations.isEmpty, "Graceful close should wait behind pending audio")
    wire.completeWrite()
    until("Close control sent") { wire.sent(2) == LiveEvent.closeMessage }
    wire.completeWrite()
    until("Read ready for final translation") { wire.finishRead != nil }
    wire.receive(.success(.data(Data(#"{"type":"session.output_transcript.delta","delta":"你好"}"#.utf8))))
    until("Final translation while draining") { events.count == 2 && wire.finishRead != nil }
    expect(wire.cancellations.isEmpty, "Socket should stay open until session.closed")
    wire.receive(#"{"type":"session.closed"}"#)
    until("Close published") { events.count == 3 }
    expect(events == [.ready, .target("你好"), .closed] && wire.cancellations == [.normalClosure], "OpenAI drain and single transport close")
    points("OpenAI source captions, configuration readiness and final translation drain")
}

do {
    let wire = ScriptSocket()
    let session = SonioxSession(apiKey: "test-soniox-value", target: "vi", hints: ["zh", "vi"],
                                glossary: "báo giá = 报价", speakers: true, makeSocket: { request in
        wire.request = request
        return wire
    })
    var events: [SonioxEvent] = []
    session.onEvent = { events.append($0) }
    session.open()
    let config = object(wire.sent(0))
    expect(config["model"] as? String == "stt-rt-v6" && config["api_key"] == nil, "Use current Soniox model and omit key from JSON")
    expect(wire.request?.value(forHTTPHeaderField: "Authorization") == "Bearer test-soniox-value", "Soniox Bearer header")
    expect(wire.request?.url?.host == "stt-rt.soniox.com", "Soniox WebSocket host")
    session.send(audio: Data([0x02, 0x00]))
    session.finalize()
    session.close()
    until("Soniox close control is fourth frame") { wire.writes.count == 4 }
    if case .data(let data) = wire.writes[1] {
        expect(data == Data([0x02, 0x00]), "Soniox PCM preserved")
    } else { expect(false, "Soniox PCM should be binary") }
    expect(object(wire.sent(2))["type"] as? String == "finalize", "Soniox manual finalization")
    expect(wire.sent(3) == "", "Soniox shutdown requires an empty text frame")
    wire.receive(#"{"tokens":[{"text":"báo giá","is_final":true,"translation_status":"translation","language":"vi"}]}"#)
    until("Soniox final tokens delivered") { events.count == 1 && wire.finishRead != nil }
    wire.receive(#"{"tokens":[],"finished":true}"#)
    until("Soniox finished and closed") { events.count == 3 }
    expect(events[1] == .finished && events[2] == .closed && wire.cancellations == [.normalClosure], "Soniox drain and single transport close")
    points("Soniox v6, Bearer header, binary PCM, finalization and graceful drain")
}

do {
    let old = ScriptSocket()
    old.autoWrite = false
    let current = ScriptSocket()
    var sockets = [old, current]
    let session = LiveSession(apiKey: "test-value", language: "vi", makeSocket: { _ in sockets.removeFirst() })
    var events: [LiveEvent] = []
    session.onEvent = { events.append($0) }
    session.open()
    session.cancel()
    session.cancel()
    session.open()
    old.completeWrite(URLError(.cancelled))
    old.receive(#"{"type":"session.closed"}"#)
    current.receive(#"{"type":"session.updated"}"#)
    until("Replacement socket ready") { events.contains(.ready) }
    expect(events == [.ready] && session.isOpen, "Cancelled connection leaked a stale callback into its replacement")
    expect(old.cancellations == [.goingAway] && current.cancellations.isEmpty, "Hard cancellation should affect only the stopped socket once")
    session.cancel()
    points("Hard cancellation rejects callbacks from a prior session")
}

do {
    let wire = ScriptSocket()
    wire.autoWrite = false
    let session = LiveSession(apiKey: "test-value", language: "vi", makeSocket: { _ in wire })
    var events: [LiveEvent] = []
    session.onEvent = { events.append($0) }
    session.open()
    for _ in 0..<256 { session.send(audio: Data(repeating: 0, count: 4_800)) }
    until("Full buffer publishes one failure and one close") { events.count >= 2 }
    expect(wire.writes.count == 1 && wire.cancellations.count == 1 && !session.isOpen, "Slow socket caused unbounded writes")
    if case .failed(code: "network", message: _) = events[0] {} else { expect(false, "Overflow should surface as a reconnectable failure") }
    expect(events.count == 2 && events[1] == .closed, "Queue overflow fired duplicate close/error notifications")
    points("Slow sends are bounded and report a single error")
}

do {
    let wire = ScriptSocket()
    wire.autoWrite = false
    let session = SonioxSession(apiKey: "test-soniox-value", target: "vi", hints: ["zh"],
                                glossary: "", speakers: true, makeSocket: { _ in wire })
    session.open()
    for _ in 0..<150 { session.send(audio: Data(repeating: 0, count: 4_800)) }
    expect(session.isOpen && wire.writes.count == 1 && wire.cancellations.isEmpty, "Queue should fit the full 15-second reconnect trail")
    session.cancel()
    points("Soniox keeps capacity for its 15-second reconnect trail")
}

print("Mac streaming checks passed (5).")
