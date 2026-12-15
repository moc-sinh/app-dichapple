// The owner's approval (Shared/Access.swift) against a scripted server: asked, verified, approved,
// the days it holds without the server, revoked; what goes wrong, in Vietnamese; the keys the owner
// hands out; the keyboard taking the app's id where they share no data. Runs on Linux too.
import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

var failures = 0, checks = 0
func expect(_ ok: Bool, _ what: @autoclosure () -> String) {
    checks += 1
    if !ok { failures += 1; print("FAIL:", what()) }
}

final class Clock {
    var now = Date(timeIntervalSince1970: 1_800_000_000)
    func advance(days: Double = 0, minutes: Double = 0) { now = now.addingTimeInterval(days * Access.day + minutes * 60) }
}

/// The server: answers in turn, and the bodies it was sent.
final class Server {
    enum Reply { case json(Int, String), down }
    var replies: [Reply] = []
    var bodies: [[String: String]] = []
    var url: URL?

    func answer(_ json: String) { replies.append(.json(200, json)) }

    func send(_ request: URLRequest) async throws -> (Data, Int) {
        url = request.url
        if let body = request.httpBody, let json = (try? JSONSerialization.jsonObject(with: body)) as? [String: String] {
            bodies.append(json)
        }
        guard !replies.isEmpty else { throw URLError(.cannotConnectToHost) }
        switch replies.removeFirst() {
        case .down: throw URLError(.notConnectedToInternet)
        case .json(let status, let text): return (Data(text.utf8), status)
        }
    }
}

actor OverlappingInvites {
    private var pending: CheckedContinuation<(Data, Int), Never>?
    private var statusReleased = false
    private let revoked = Data(#"{"ok":true,"status":"revoked"}"#.utf8)

    func send(_ request: URLRequest) async -> (Data, Int) {
        let body = (try? JSONSerialization.jsonObject(with: request.httpBody ?? Data())) as? [String: String] ?? [:]
        if body["action"] == "status" {
            if statusReleased { return (revoked, 200) }
            return await withCheckedContinuation { pending = $0 }
        }
        return (Data(#"{"ok":true,"status":"approved","name":"Lan","keys":{"openai":"fake-key"}}"#.utf8), 200)
    }

    var hasPendingStatus: Bool { pending != nil }

    func finishStatus() {
        statusReleased = true
        pending?.resume(returning: (revoked, 200))
        pending = nil
    }
}

let address = "https://script.google.com/macros/s/TEST/exec"
var suites: [String] = []
func store() -> UserDefaults {
    let name = "mstrans-access-test-\(UUID().uuidString)"
    suites.append(name)
    return UserDefaults(suiteName: name)!
}

func make(_ defaults: UserDefaults, _ server: Server, _ clock: Clock, url: String = address) -> Access {
    Access(defaults: defaults, url: url, clock: { clock.now }, transport: { try await server.send($0) })
}

#if canImport(CommonCrypto)
do {
    let server = Server(), access = make(store(), server, Clock())
    _ = await access.admin(code: "123456", platform: "iOS", app: "1")
    expect(server.bodies.isEmpty, "short admin code stays local")
    server.answer(#"{"ok":false,"error":"admin_wrong"}"#)
    _ = await access.admin(code: "0123456", platform: "iOS", app: "1")
    expect(!access.active && server.bodies.last?["proof"] == "225a635120a4770a718c40d429e437f37e9c0366f37a73048f6d6c1567724a6a", "admin proof matches Android")
    server.answer(#"{"ok":true,"status":"approved"}"#)
    _ = await access.admin(code: "0123456", platform: "iOS", app: "1")
    expect(access.active && server.bodies.last?["action"] == "admin", "direct approval")
    server.answer(#"{"ok":true,"status":"revoked"}"#)
    _ = await access.refresh()
    expect(!access.active, "admin device still revocable")
}
#endif

expect(LocalEmail.suffix("Peter@gmail.com", before: "pe", after: "", selected: false) == "ter@gmail.com", "complete email prefix")
expect(LocalEmail.suffix("Peter@gmail.com", before: "x", after: "", selected: false) == nil, "no overwrite")
expect(LocalEmail.suffix("Peter@gmail.com", before: "", after: "text", selected: false) == nil, "no insertion mid-email")
expect(LocalEmail.suffix("Peter@gmail.com", before: "", after: "", selected: true) == nil, "no selection replacement")

// MARK: Without an address, nothing is asked

do {
    let server = Server(), clock = Clock()
    let access = make(store(), server, clock, url: "")
    expect(!access.configured && access.active && !access.expired && !access.due(60), "no address: the app works as before")
    expect(await access.refresh() == .ok(.none) && server.bodies.isEmpty, "no address: the server is not asked")
    if case .failed = await access.request(name: "A", email: "a@b.vn", platform: "iOS", app: "1") {} else {
        expect(false, "no address: a request fails")
    }
}

// MARK: Asked, verified, approved, held, revoked

do {
    let server = Server(), clock = Clock(), defaults = store()
    let access = make(defaults, server, clock)
    expect(access.configured && !access.active && access.state == .none && !access.asked, "an address: locked until approved")
    expect(await access.refresh() == .ok(.none) && server.bodies.isEmpty, "never asked: nothing to ask the server")
    expect(access.due(60), "never answered: due")

    server.answer(#"{"ok":true,"status":"verify","name":"Lan","email":"lan@gmail.com"}"#)
    let asked = await access.request(name: "  Lan ", email: " Lan@Gmail.com ", platform: "iOS 18.1 · iPhone16,2", app: "1.18.0 (5)")
    expect(asked == .ok(.verify), "asked: the code is on its way (\(asked))")
    let request = server.bodies.last ?? [:]
    expect(request["action"] == "request" && request["name"] == "Lan" && request["email"] == "Lan@Gmail.com"
           && request["platform"] == "iOS 18.1 · iPhone16,2" && request["app"] == "1.18.0 (5)", "the request's fields: \(request)")
    let device = request["device"] ?? "", secret = request["secret"] ?? ""
    expect(device.range(of: "^[A-Za-z0-9-]{16,64}$", options: .regularExpression) != nil, "the id the server accepts: \(device)")
    expect(secret.range(of: "^[A-Za-z0-9_-]{32,128}$", options: .regularExpression) != nil, "the secret the server accepts: \(secret)")
    expect(server.url?.absoluteString == address, "sent to the address built in")
    expect(access.state == .verify && access.name == "Lan" && access.email == "lan@gmail.com" && access.asked, "kept: who asked")
    expect(!access.active, "a code sent is not an approval")

    server.answer(#"{"ok":true,"status":"verify"}"#)
    _ = await access.request(name: "Lan", email: "lan@gmail.com", platform: "iOS", app: "1")
    expect(server.bodies.last?["device"] == device && server.bodies.last?["secret"] == secret, "asked again: the same id and secret")

    server.answer(#"{"ok":true,"status":"pending","name":"Lan","email":"lan@gmail.com"}"#)
    expect(await access.verify(code: " 12 34-56 ") == .ok(.pending), "the code: confirmed, waiting for the owner")
    expect(server.bodies.last?["action"] == "verify" && server.bodies.last?["code"] == "123456", "the code's digits only")
    expect(access.state == .pending && !access.active, "waiting: still locked")

    server.answer(#"{"ok":true,"status":"approved","name":"Lan","email":"lan@gmail.com","leaseDays":5,"keys":{"openai":" sk-owner ","soniox":"","google":"g-key"}}"#)
    expect(await access.refresh(app: "1.18.0 (5)") == .ok(.approved), "approved")
    expect(server.bodies.last?["action"] == "status" && server.bodies.last?["app"] == "1.18.0 (5)", "the status asked with the version")
    expect(access.active && !access.expired, "approved: MSTrans works")
    expect(defaults.string(forKey: SharedStore.Key.ownerApiKey) == "sk-owner", "the owner's OpenAI key kept, trimmed")
    expect(defaults.object(forKey: SharedStore.Key.ownerSonioxKey) == nil, "no Soniox key handed out: none kept")
    expect(defaults.string(forKey: SharedStore.Key.ownerGoogleKey) == "g-key", "the owner's Google key kept")
    expect(!access.due(60), "just answered: not due")
    clock.advance(minutes: 2)
    expect(access.due(60) && !access.due(30 * 60), "due after the time asked")

    clock.advance(days: 4.9)
    expect(access.active, "no answer for 4.9 of 5 days: still works")
    clock.advance(days: 0.2)
    expect(!access.active && access.expired, "past the owner's 5 days without an answer: locked")
    expect(access.lockedMessage.contains("Bật mạng"), "expired: told to go online")
    server.replies.append(.down)
    expect(await access.refresh() == .failed("Không kết nối được máy chủ cấp quyền. Kiểm tra mạng rồi thử lại."), "no network: said so")
    expect(access.state == .approved && !access.active, "no network: nothing changes")
    server.answer(#"{"ok":true,"status":"approved","leaseDays":5,"keys":{"openai":"sk-owner"}}"#)
    _ = await access.refresh()
    expect(access.active, "one answer: works again")
    expect(defaults.object(forKey: SharedStore.Key.ownerGoogleKey) == nil, "a key the owner took out of the Sheet: gone")

    clock.advance(minutes: -5)
    expect(access.active, "the clock corrected by a few minutes: still works")
    clock.advance(minutes: -60)
    expect(!access.active, "the clock set back an hour: does not stretch the days")
    clock.advance(minutes: 65)

    server.answer(#"{"ok":true,"status":"revoked","name":"Lan","email":"lan@gmail.com"}"#)
    expect(await access.refresh() == .ok(.revoked), "revoked")
    expect(!access.active && !access.expired, "revoked: locked at once")
    expect(defaults.object(forKey: SharedStore.Key.ownerApiKey) == nil && defaults.object(forKey: Access.Key.until) == nil,
           "revoked: the owner's keys and the days wiped")
    expect(access.lockedMessage.contains("thu hồi"), "revoked: the keyboard says so")

    server.answer(#"{"ok":true,"status":"approved","leaseDays":5}"#)
    _ = await access.refresh()
    expect(access.active, "approved again")
    server.answer(#"{"ok":true,"status":"unknown"}"#)
    expect(await access.refresh() == .ok(.none) && !access.active, "removed from the Sheet: locked, to ask anew")

    access.reset()
    expect(access.state == .none && access.asked, "reset: a new request, under the same id")
}

// MARK: The owner's days

do {
    for (json, days) in [(#""leaseDays":0"#, 1.0), (#""leaseDays":99"#, 30.0), (#""leaseDays":"7""#, 3.0), (#""x":1"#, 3.0)] {
        let server = Server(), clock = Clock()
        let access = make(store(), server, clock)
        server.answer(#"{"ok":true,"status":"verify"}"#)
        _ = await access.request(name: "A", email: "a@b.vn", platform: "iOS", app: "1")
        server.answer(#"{"ok":true,"status":"approved",\#(json)}"#)
        _ = await access.refresh()
        clock.advance(days: days - 0.01)
        let before = access.active
        clock.advance(days: 0.02)
        expect(before && !access.active, "\(json): \(days) days")
    }
}

// MARK: What goes wrong, in Vietnamese

do {
    let server = Server(), clock = Clock()
    let access = make(store(), server, clock)
    let cases: [(Server.Reply, String)] = [
        (.json(200, #"{"ok":false,"error":"wrong_code","left":3}"#), "Mã chưa đúng. Còn 3 lần nhập."),
        (.json(200, #"{"ok":false,"error":"wrong_code","left":0}"#), "Mã chưa đúng."),
        (.json(200, #"{"ok":false,"error":"code_expired"}"#), "Mã đã hết hạn. Bấm Gửi lại mã."),
        (.json(200, #"{"ok":false,"error":"too_many"}"#), "Đã xin quá nhiều lần. Thử lại sau một giờ."),
        (.json(200, #"{"ok":false,"error":"server"}"#), "Máy chủ cấp quyền đang lỗi. Thử lại sau."),
        (.json(200, "<!DOCTYPE html><html>Sign in</html>"), "Máy chủ cấp quyền chưa mở cho mọi người dùng. Báo chủ app kiểm tra."),
        (.json(403, "Forbidden"), "Máy chủ cấp quyền chưa mở cho mọi người dùng. Báo chủ app kiểm tra."),
        (.json(500, "oops"), "Máy chủ cấp quyền đang lỗi (500). Thử lại sau."),
        (.down, "Không kết nối được máy chủ cấp quyền. Kiểm tra mạng rồi thử lại."),
    ]
    for (reply, message) in cases {
        server.replies.append(reply)
        let answer = await access.request(name: "A", email: "a@b.vn", platform: "iOS", app: "1")
        expect(answer == .failed(message), "\(reply): \(answer)")
    }
    expect(access.state == .none && access.name.isEmpty, "a failed request keeps nothing")
}

// MARK: Invitations from the owner

do {
    let code = "MS-7K3P-Q9XD"
    for text in [code, "ms7k3pq9xd", "7k3p q9xd", "  ms - 7k3p q9xd.  ", "Chào Lan, đây là mã mở khoá: ms‑7k3p–q9xd.\nDán mã vào app."] {
        expect(Access.inviteCode(text) == code, "invite: normalizes \(text)")
    }
    for text in ["", "mã mời", "MS-0K3P-Q9XD", "MS-7K3P-Q9XI", "MS-7K3P-Q9XD5", "KMS-7K3P-Q9XD"] {
        expect(Access.inviteCode(text) == nil, "invite: rejects \(text)")
    }

    let server = Server(), clock = Clock(), defaults = store()
    let access = make(defaults, server, clock)
    expect(await access.redeem(code: "không có mã", platform: "macOS 15", app: "1") == .failed("Mã mời có dạng MS-7K3P-Q9XD. Kiểm tra lại."),
           "invite: malformed code is rejected before using the server")
    expect(server.bodies.isEmpty && !access.asked, "invite: invalid form does not transmit or allocate an identity")

    server.answer(#"{"ok":true,"status":"approved","name":"Lan","leaseDays":2,"keys":{"openai":" fake-openai ","soniox":"fake-soniox","google":"fake-google"}}"#)
    expect(await access.redeem(code: "Mã của bạn là ms7k3pq9xd", platform: "macOS 15", app: "1.14.0 (1)") == .ok(.approved),
           "invite: valid code unlocks immediately")
    let redeemed = server.bodies.last ?? [:]
    expect(Set(redeemed.keys) == ["action", "device", "secret", "code", "platform", "app"] && redeemed["action"] == "redeem"
            && redeemed["code"] == code && redeemed["platform"] == "macOS 15" && redeemed["app"] == "1.14.0 (1)" && access.asked,
           "invite: correct wire fields, no request email or name")
    expect(access.active && access.name == "Lan" && access.email.isEmpty, "invite: the owner's name is kept, no email required")
    expect(defaults.string(forKey: SharedStore.Key.ownerApiKey) == "fake-openai"
            && defaults.string(forKey: SharedStore.Key.ownerSonioxKey) == "fake-soniox"
            && defaults.string(forKey: SharedStore.Key.ownerGoogleKey) == "fake-google", "invite: all provider keys follow the normal approval path")
    clock.advance(days: 1)
    let errors = [
        ( #"{"ok":false,"error":"bad_code"}"#, "Mã mời có dạng MS-7K3P-Q9XD. Kiểm tra lại." ),
        ( #"{"ok":false,"error":"unknown_code"}"#, "Mã mời không đúng, hoặc chủ app đã huỷ. Kiểm tra lại từng chữ." ),
        ( #"{"ok":false,"error":"invite_expired"}"#, "Mã mời đã quá hạn. Nhờ chủ app tạo mã mới." ),
        ( #"{"ok":false,"error":"invite_used_up","devices":1}"#, "Mã này đã dùng đủ 1 máy. Nhờ chủ app tạo mã mới." ),
        ( #"{"ok":false,"error":"invite_used_up"}"#, "Mã này đã dùng đủ số máy. Nhờ chủ app tạo mã mới." ),
        ( #"{"ok":false,"error":"too_many_codes"}"#, "Nhập sai mã quá nhiều lần. Thử lại sau một giờ." ),
        ( #"{"ok":false,"error":"bad_request"}"#, "Máy chủ của chủ app chưa nhận mã mời. Nhờ chủ app cập nhật, hoặc bấm Xin quyền bằng email." ),
    ]
    for (reply, message) in errors {
        server.answer(reply)
        expect(await access.redeem(code: code, platform: "macOS 15", app: "1") == .failed(message), "invite: \(message)")
        expect(access.active && access.name == "Lan" && defaults.string(forKey: SharedStore.Key.ownerApiKey) == "fake-openai",
               "invite: an unsuccessful code keeps previous approval and keys")
    }
    clock.advance(days: 1)
    expect(access.expired && !access.active, "invite: expiration follows the same lease as email approval")

    server.answer(#"{"ok":true,"status":"revoked"}"#)
    expect(await access.refresh() == .ok(.revoked) && defaults.string(forKey: SharedStore.Key.ownerSonioxKey) == nil,
           "invite: revoked through ordinary status, with the keys wiped")
    server.answer(#"{"ok":true,"status":"approved","name":"Lan Mới","leaseDays":3}"#)
    expect(await access.redeem(code: "MS-99XX-ZYH8", platform: "macOS 15", app: "1") == .ok(.approved)
            && access.active && access.name == "Lan Mới" && access.email.isEmpty,
           "invite: a new code restores a revoked device")
    expect(server.bodies.last?["device"] == redeemed["device"] && server.bodies.last?["secret"] == redeemed["secret"],
           "invite: follow-up redemption uses the same device identity")
}

do {
    let server = OverlappingInvites(), defaults = store()
    defaults.set("01234567-89AB-CDEF-0123-456789ABCDEF", forKey: Access.Key.device)
    defaults.set(String(repeating: "A", count: 43), forKey: Access.Key.secret)
    let access = Access(defaults: defaults, url: address, transport: { await server.send($0) })
    let refresh = Task { await access.refresh() }
    for _ in 0..<100 {
        if await server.hasPendingStatus { break }
        try? await Task.sleep(nanoseconds: 10_000_000)
    }
    expect(await server.hasPendingStatus, "invite: delayed status reached the fake server")
    expect(await access.redeem(code: "MS-7K3P-Q9XD", platform: "macOS 15", app: "1") == .ok(.approved),
           "invite: redeem can finish while a status request is in flight")
    await server.finishStatus()
    expect(await refresh.value == .ok(.approved) && access.active && defaults.string(forKey: SharedStore.Key.ownerApiKey) == "fake-key",
           "invite: an older status reply does not overwrite successful redemption")
}

// MARK: Another phone's id

do {
    let server = Server(), clock = Clock(), defaults = store()
    let access = make(defaults, server, clock)
    server.answer(#"{"ok":true,"status":"approved","leaseDays":3,"keys":{"openai":"sk-owner"}}"#)
    _ = await access.request(name: "A", email: "a@b.vn", platform: "iOS", app: "1")
    let first = server.bodies.last?["device"]
    expect(access.active, "approved")
    server.answer(#"{"ok":false,"error":"not_yours"}"#)
    expect(await access.refresh() == .failed("Điện thoại này cần xin quyền lại từ đầu."), "not this phone's: said so")
    expect(!access.asked && access.state == .none && !access.active, "not this phone's: let go, locked")
    expect(defaults.object(forKey: SharedStore.Key.ownerApiKey) == nil, "not this phone's: the owner's keys wiped")
    server.answer(#"{"ok":true,"status":"verify"}"#)
    _ = await access.request(name: "A", email: "a@b.vn", platform: "iOS", app: "1")
    expect(server.bodies.last?["device"] != first, "asks anew under a new id")
}

// MARK: The keyboard without the App Group

do {
    let server = Server(), clock = Clock()
    let app = make(store(), server, clock)
    expect(app.handover == nil, "nothing to hand over before asking")
    server.answer(#"{"ok":true,"status":"approved","leaseDays":3,"keys":{"openai":"sk-owner"}}"#)
    _ = await app.request(name: "A", email: "a@b.vn", platform: "iOS", app: "1")
    let device = server.bodies.last?["device"], secret = server.bodies.last?["secret"]
    let line = app.handover ?? ""
    expect(Access.isHandover(line) && Access.isHandover("  " + line + "\n") && !Access.isHandover("xin chào"), "the line is recognised")

    let keyboardStore = store()
    let keyboard = make(keyboardStore, server, clock)
    expect(!keyboard.active && !keyboard.asked, "the keyboard alone: locked")
    for wrong in ["", "MSTRANS-ACCESS:", "MSTRANS-ACCESS:short:secret", "MSTRANS-ACCESS:\(device ?? ""):bad secret with spaces here 0123456789",
                  "MSTRANS-ACCESS:\(device ?? ""):\(secret ?? ""):more", "hello \(line)"] {
        expect(!keyboard.receive(wrong), "not taken: \(wrong)")
    }
    expect(!keyboard.asked, "nothing wrong kept")
    expect(keyboard.receive(" " + line + "\n"), "the app's line taken")
    server.answer(#"{"ok":true,"status":"approved","leaseDays":3,"keys":{"openai":"sk-owner"}}"#)
    expect(await keyboard.refresh() == .ok(.approved) && keyboard.active, "the keyboard asks the server itself: approved")
    expect(server.bodies.last?["device"] == device && server.bodies.last?["secret"] == secret, "under the app's id and secret")
    expect(keyboardStore.string(forKey: SharedStore.Key.ownerApiKey) == "sk-owner", "the keyboard gets the owner's key")
}

// MARK: The owner's keys stand behind the user's own

do {
    let defaults = SharedStore.defaults
    let names = [SharedStore.Key.apiKey, SharedStore.Key.sonioxKey, SharedStore.Key.googleKey, SharedStore.Key.ownerApiKey,
                 SharedStore.Key.ownerSonioxKey, SharedStore.Key.ownerGoogleKey, Access.Key.device, Access.Key.secret,
                 Access.Key.state, Access.Key.name, Access.Key.email, Access.Key.until, Access.Key.checked]
    let saved = names.map { defaults.object(forKey: $0) }
    names.forEach { defaults.removeObject(forKey: $0) }

    let server = Server(), clock = Clock()
    let access = make(defaults, server, clock)
    server.answer(#"{"ok":true,"status":"approved","leaseDays":3,"keys":{"openai":"sk-owner","soniox":"soniox-owner","google":""}}"#)
    _ = await access.request(name: "A", email: "a@b.vn", platform: "iOS", app: "1")
    expect(SharedStore.apiKey == "sk-owner" && SharedStore.sonioxKey == "soniox-owner" && SharedStore.googleKey == nil,
           "no key of the user's own: the owner's")
    expect(SharedStore.ownerGave(SharedStore.Key.ownerApiKey) && !SharedStore.ownerGave(SharedStore.Key.ownerGoogleKey), "which the owner gave")
    SharedStore.apiKey = "sk-mine"
    expect(SharedStore.apiKey == "sk-mine" && defaults.string(forKey: SharedStore.Key.ownerApiKey) == "sk-owner",
           "the user's own key first; setting it leaves the owner's")
    SharedStore.apiKey = "  "
    expect(SharedStore.apiKey == "sk-owner", "the user's key emptied: the owner's again")
    server.answer(#"{"ok":true,"status":"revoked"}"#)
    _ = await access.refresh()
    expect(SharedStore.apiKey == nil && SharedStore.sonioxKey == nil, "revoked: no key left but the user's own")

    for (name, value) in zip(names, saved) { defaults.set(value, forKey: name) }
}

for name in suites { UserDefaults.standard.removePersistentDomain(forName: name) }

if failures > 0 {
    print("Access: \(failures) of \(checks) checks failed")
    exit(1)
}
print("Access: \(checks) checks passed")
