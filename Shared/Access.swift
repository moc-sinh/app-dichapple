import Foundation
#if canImport(CommonCrypto)
import CommonCrypto
#endif
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

/// The owner's approval (server/MSTransAccess.gs, in the owner's Google Sheet). With its address
/// built in (`MSTransAccessURL` in Info.plist, from the MSTRANS_ACCESS_URL secret in CI), MSTrans
/// works on an iPhone only once the owner has approved it, and stops when he takes it back. Without
/// one, nothing is asked: the app works as before.
///
/// The phone asks with a name and an email; a 6-digit code sent to that email proves it is the
/// asker's own; then the owner approves or refuses from his email or the Sheet. The answer is asked
/// for again whenever the app comes to the front (and now and then from the keyboard): approved,
/// MSTrans works on for the days the owner set without asking (no network, the server out of reach);
/// revoked, refused or removed from the Sheet, it stops at once and the keys the owner handed out
/// are wiped.
///
/// The phone is known by a random id and a secret made here, never shown: the server keeps only the
/// secret's hash, so its address alone is not enough to pass for an approved phone. Kept in the App
/// Group, so the keyboard reads what the app was answered (where an installer left the App Group
/// out, the app hands both to the keyboard: `handover`). Android: core/Access.kt, the same.
final class Access: @unchecked Sendable {
    enum State: String {
        /// Never asked, or forgotten by the server (the owner deleted the row).
        case none
        /// The code is on its way to the email.
        case verify
        /// The email is confirmed; the owner has not decided yet.
        case pending
        case approved, rejected, revoked
    }

    enum Key {
        static let device = "accessDevice"
        static let secret = "accessSecret"
        static let state = "accessState"
        static let name = "accessName"
        static let email = "accessEmail"
        /// Until when an approval holds without asking again.
        static let until = "accessUntil"
        /// When the server last answered.
        static let checked = "accessChecked"
    }

    /// What the server answered: the phone's state, or why there is no answer.
    enum Answer: Equatable {
        case ok(State)
        case failed(String)
    }

    /// Sends a request; the answer's body and HTTP status, redirects followed.
    typealias Transport = (URLRequest) async throws -> (Data, Int)

    static let shared = Access()

    let url: String
    private let defaults: UserDefaults
    private let clock: () -> Date
    private let transport: Transport
    private let answerLock = NSLock()
    private var lastDirectApproval = UUID()

    init(defaults: UserDefaults = SharedStore.defaults, url: String = Access.builtInURL,
         clock: @escaping () -> Date = { Date() }, transport: @escaping Transport = Access.send) {
        self.defaults = defaults
        self.url = url
        self.clock = clock
        self.transport = transport
    }

    /// The address given at build time, if it is one of Apps Script's.
    static var builtInURL: String {
        let url = (Bundle.main.object(forInfoDictionaryKey: "MSTransAccessURL") as? String ?? "")
            .trimmingCharacters(in: .whitespacesAndNewlines)
        return url.hasPrefix("https://script.google.com/") ? url : ""
    }

    /// The version sent with each request, so the owner sees which one a phone runs.
    static var appVersion: String {
        let info = Bundle.main.infoDictionary
        return "\(info?["CFBundleShortVersionString"] as? String ?? "?") (\(info?["CFBundleVersion"] as? String ?? "?"))"
    }

    var configured: Bool { !url.isEmpty }
    var state: State { State(rawValue: defaults.string(forKey: Key.state) ?? "") ?? .none }
    var name: String { defaults.string(forKey: Key.name) ?? "" }
    var email: String { defaults.string(forKey: Key.email) ?? "" }
    /// This phone has asked before (it has an id), so the server can be asked what became of it.
    var asked: Bool { defaults.string(forKey: Key.device) != nil }
    private var until: Date { defaults.object(forKey: Key.until) as? Date ?? .distantPast }
    private var checked: Date { defaults.object(forKey: Key.checked) as? Date ?? .distantPast }

    /// MSTrans may be used: no access address built in, or approved and confirmed within its days. A
    /// clock set back before the last answer does not stretch them (a few minutes are let through: a
    /// clock corrected by the network).
    var active: Bool {
        guard configured else { return true }
        let now = clock()
        return state == .approved && now >= checked.addingTimeInterval(-Self.clockSlack) && now < until
    }

    /// Approved, but not confirmed for too long (no network): one answer from the server is enough.
    var expired: Bool { configured && state == .approved && !active }

    /// The last answer is older than `maxAge` seconds (or there is none): time to ask again.
    func due(_ maxAge: TimeInterval) -> Bool {
        guard configured else { return false }
        let age = clock().timeIntervalSince(checked)
        return !(age >= 0 && age < maxAge)
    }

    #if canImport(CommonCrypto)
    func admin(code: String, platform: String, app: String) async -> Answer {
        guard code.count == 7, code.allSatisfy({ $0.isASCII && $0.isNumber }) else { return .failed("Nhập đủ 7 số.") }
        let salt = Array("MSTrans.admin.v1".utf8)
        var bytes = [UInt8](repeating: 0, count: 32)
        let result = CCKeyDerivationPBKDF(CCPBKDFAlgorithm(kCCPBKDF2), code, 7, salt, salt.count,
                                         CCPseudoRandomAlgorithm(kCCPRFHmacAlgSHA256), 210_000, &bytes, 32)
        guard result == kCCSuccess else { return .failed("Không kiểm tra được mã.") }
        let (device, secret) = identity()
        return await call(["action": "admin", "device": device, "secret": secret,
                           "proof": bytes.map { String(format: "%02x", $0) }.joined(),
                           "platform": platform, "app": app])
    }
    #endif

    /// Asks for access: a code goes to `email`. Asked again, a new code goes.
    func request(name: String, email: String, platform: String, app: String) async -> Answer {
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let email = email.trimmingCharacters(in: .whitespacesAndNewlines)
        let (device, secret) = identity()
        let answer = await call(["action": "request", "device": device, "secret": secret, "name": name,
                                 "email": email, "platform": platform, "app": app])
        if case .ok = answer {
            defaults.set(name, forKey: Key.name)
            defaults.set(email.lowercased(), forKey: Key.email)
        }
        return answer
    }

    /// The code from the email.
    func verify(code: String) async -> Answer {
        guard asked else { return .ok(.none) }
        let (device, secret) = identity()
        return await call(["action": "verify", "device": device, "secret": secret,
                           "code": String(code.filter { $0.isASCII && $0.isNumber })])
    }

    private static let inviteAlphabet = "2-9A-HJ-NP-Z"
    private static let inviteInText = try! NSRegularExpression(
        pattern: "(?<![A-Z0-9])MS[\\s\\p{Pd}]*([\(inviteAlphabet)]{4})[\\s\\p{Pd}]*([\(inviteAlphabet)]{4})(?![A-Z0-9])")
    private static let inviteLetters = Set("23456789ABCDEFGHJKLMNPQRSTUVWXYZ")

    /// Pulls out a code from a pasted invitation, or cleans a code typed on its own.
    static func inviteCode(_ text: String) -> String? {
        let upper = text.uppercased()
        let range = NSRange(upper.startIndex..<upper.endIndex, in: upper)
        if let match = inviteInText.firstMatch(in: upper, range: range),
           let first = Range(match.range(at: 1), in: upper), let second = Range(match.range(at: 2), in: upper) {
            return "MS-\(upper[first])-\(upper[second])"
        }
        var letters = upper.filter { $0.isASCII && ($0.isLetter || $0.isNumber) }
        if letters.count == 10 && letters.hasPrefix("MS") { letters.removeFirst(2) }
        guard letters.count == 8, letters.allSatisfy({ inviteLetters.contains($0) }) else { return nil }
        return "MS-\(letters.prefix(4))-\(letters.suffix(4))"
    }

    /// An owner's invitation approves the existing device immediately, using the ordinary lease and keys.
    func redeem(code: String, platform: String, app: String) async -> Answer {
        guard let code = Self.inviteCode(code) else { return .failed(Self.message("bad_code")) }
        let (device, secret) = identity()
        return await call(["action": "redeem", "device": device, "secret": secret, "code": code,
                           "platform": platform, "app": app])
    }

    /// Asks whether this phone may still be used. Without an answer, what was known stays.
    func refresh(app: String = Access.appVersion) async -> Answer {
        guard configured, asked else { return .ok(state) }
        let (device, secret) = identity()
        return await call(["action": "status", "device": device, "secret": secret, "app": app])
    }

    /// Back to the start: a new request (another email), the approval and the owner's keys gone.
    func reset() {
        set(.none, nil)
        defaults.removeObject(forKey: Key.until)
    }

    // MARK: The keyboard without the App Group

    private static let handoverPrefix = "MSTRANS-ACCESS:"

    /// This phone's id and secret as one line, for the keyboard where it does not share the app's
    /// data (some installers leave the App Group out): copied in the app, pasted in the keyboard,
    /// which then asks the server itself.
    var handover: String? {
        guard let device = defaults.string(forKey: Key.device), let secret = SharedStore.readSecret(Key.secret, from: defaults) else { return nil }
        return Self.handoverPrefix + device + ":" + secret
    }

    static func isHandover(_ text: String) -> Bool {
        text.trimmingCharacters(in: .whitespacesAndNewlines).hasPrefix(handoverPrefix)
    }

    /// Takes the line `handover` made (in the keyboard). False when `text` is not one.
    func receive(_ text: String) -> Bool {
        let line = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard line.hasPrefix(Self.handoverPrefix) else { return false }
        let parts = line.dropFirst(Self.handoverPrefix.count).split(separator: ":", omittingEmptySubsequences: false)
        let allowed = Set("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_")
        guard parts.count == 2, (16...64).contains(parts[0].count), (32...128).contains(parts[1].count),
              parts.allSatisfy({ $0.allSatisfy { allowed.contains($0) } }) else { return false }
        if defaults.string(forKey: Key.device) != String(parts[0]) { reset() }
        defaults.set(String(parts[0]), forKey: Key.device)
        guard SharedStore.writeSecret(String(parts[1]), for: Key.secret, in: defaults) else { return false }
        return true
    }

    // MARK: Words

    /// What the keyboard and the shortcut say while MSTrans may not be used.
    var lockedMessage: String {
        switch state {
        case .approved: return "Lâu rồi MSTrans chưa kiểm tra được quyền dùng. Bật mạng rồi mở app MSTrans một lần."
        case .revoked: return "Chủ app đã thu hồi quyền dùng MSTrans trên iPhone này."
        case .rejected: return "Chủ app chưa đồng ý cho dùng MSTrans trên iPhone này."
        case .pending: return "Đang chờ chủ app duyệt. Mở app MSTrans để xem."
        default: return "Mở app MSTrans để xin quyền dùng, rồi quay lại đây."
        }
    }

    static func message(_ error: String, left: Int? = nil, devices: Int? = nil) -> String {
        switch error {
        case "admin_wrong": return "Mã quản trị chưa đúng."
        case "admin_wait": return "Đã thử quá nhiều lần. Thử lại sau 15 phút đến một giờ."
        case "admin_disabled": return "Chưa bật mã quản trị."
        case "admin_revoked": return "Máy này đã bị từ chối hoặc thu hồi quyền."
        case "bad_email": return "Email chưa đúng. Kiểm tra lại."
        case "bad_name": return "Nhập tên của bạn."
        case "too_many": return "Đã xin quá nhiều lần. Thử lại sau một giờ."
        case "busy": return "Hôm nay máy chủ đã gửi quá nhiều email. Thử lại ngày mai."
        case "wrong_code": return left.map { $0 > 0 ? "Mã chưa đúng. Còn \($0) lần nhập." : "Mã chưa đúng." } ?? "Mã chưa đúng."
        case "too_many_tries": return "Nhập sai mã quá nhiều lần. Bấm Gửi lại mã."
        case "code_expired": return "Mã đã hết hạn. Bấm Gửi lại mã."
        case "bad_code": return "Mã mời có dạng MS-7K3P-Q9XD. Kiểm tra lại."
        case "unknown_code": return "Mã mời không đúng, hoặc chủ app đã huỷ. Kiểm tra lại từng chữ."
        case "invite_expired": return "Mã mời đã quá hạn. Nhờ chủ app tạo mã mới."
        case "invite_used_up": return "Mã này đã dùng đủ \(devices.map { "\($0) máy" } ?? "số máy"). Nhờ chủ app tạo mã mới."
        case "too_many_codes": return "Nhập sai mã quá nhiều lần. Thử lại sau một giờ."
        case "not_yours": return "Điện thoại này cần xin quyền lại từ đầu."
        case "bad_request": return "App gửi yêu cầu chưa đúng. Cập nhật MSTrans rồi thử lại."
        default: return "Máy chủ cấp quyền đang lỗi. Thử lại sau."
        }
    }

    // MARK: The server

    static let day: TimeInterval = 24 * 60 * 60
    private static let clockSlack: TimeInterval = 10 * 60

    /// No cache and no cookies: each answer is the server's own, now.
    private static let session = URLSession(configuration: .ephemeral)

    static let send: Transport = { request in
        let (data, response) = try await session.data(for: request)
        return (data, (response as? HTTPURLResponse)?.statusCode ?? 0)
    }

    private func identity() -> (device: String, secret: String) {
        let device = defaults.string(forKey: Key.device) ?? {
            let made = UUID().uuidString
            defaults.set(made, forKey: Key.device)
            return made
        }()
        let stored = SharedStore.readSecret(Key.secret, from: defaults)
        // There but unreadable now: a new one would make this a stranger to the owner's server (`call` stops at "").
        if stored == nil, SharedStore.isUnreadable(Key.secret, in: defaults) { return (device, "") }
        let secret = stored ?? {
            var random = SystemRandomNumberGenerator()
            let bytes = (0..<32).map { _ in UInt8.random(in: .min ... .max, using: &random) }
            let made = Data(bytes).base64EncodedString()
                .replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
            SharedStore.writeSecret(made, for: Key.secret, in: defaults)
            return made
        }()
        return (device, secret)
    }

    private func call(_ body: [String: String]) async -> Answer {
        guard configured, let endpoint = URL(string: url) else { return .failed("Bản MSTrans này chưa có máy chủ cấp quyền.") }
        if body["secret"]?.isEmpty == true { return .failed("macOS chưa cho MSTrans mở key đã lưu. Mở Cài đặt › Kết nối AI › Mở lại key.") }
        var request = URLRequest(url: endpoint, timeoutInterval: 20)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try? JSONSerialization.data(withJSONObject: body)
        // Apps Script answers a POST by sending the app to the answer's address (a redirect, followed).
        let data: Data, status: Int
        let isInvite = body["action"] == "redeem"
        let approvalAtSend = answerLock.withLock { lastDirectApproval }
        do {
            (data, status) = try await transport(request)
        } catch {
            return .failed("Không kết nối được máy chủ cấp quyền. Kiểm tra mạng rồi thử lại.")
        }
        guard status == 200, let json = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else {
            // A sign-in page instead of the answer: the web app is not open to anyone.
            return .failed([200, 401, 403].contains(status)
                ? "Máy chủ cấp quyền chưa mở cho mọi người dùng. Báo chủ app kiểm tra."
                : "Máy chủ cấp quyền đang lỗi (\(status)). Thử lại sau.")
        }
        return answerLock.withLock {
            // A status check that overlapped an invitation must not overwrite the new approval.
            if body["action"] == "status" && approvalAtSend != lastDirectApproval { return .ok(state) }
            guard Self.bool(json["ok"]) == true else {
                let error = json["error"] as? String ?? ""
                if error == "not_yours" {
                    // Another phone's id (a copy of this one's data): this one asks anew under its own.
                    defaults.removeObject(forKey: Key.device)
                    SharedStore.writeSecret(nil, for: Key.secret, in: defaults)
                    reset()
                }
                if isInvite && error == "bad_request" {
                    return .failed("Máy chủ của chủ app chưa nhận mã mời. Nhờ chủ app cập nhật, hoặc bấm Xin quyền bằng email.")
                }
                return .failed(Self.message(error, left: Self.int(json["left"]), devices: Self.int(json["devices"])))
            }
            let state = State(rawValue: json["status"] as? String ?? "") ?? .none
            if (isInvite || body["action"] == "admin") && state == .approved { lastDirectApproval = UUID() }
            set(state, json)
            return .ok(state)
        }
    }

    private func set(_ state: State, _ json: [String: Any]?) {
        defaults.set(state.rawValue, forKey: Key.state)
        if let name = json?["name"] as? String, !name.isEmpty { defaults.set(name, forKey: Key.name) }
        if let email = json?["email"] as? String, !email.isEmpty { defaults.set(email, forKey: Key.email) }
        let now = clock()
        if json != nil { defaults.set(now, forKey: Key.checked) }
        if state == .approved, let json {
            let days = min(max(Self.int(json["leaseDays"]) ?? 3, 1), 30)
            defaults.set(now.addingTimeInterval(Double(days) * Self.day), forKey: Key.until)
            let keys = json["keys"] as? [String: Any]
            for (name, key) in [("openai", SharedStore.Key.ownerApiKey), ("soniox", SharedStore.Key.ownerSonioxKey),
                                ("google", SharedStore.Key.ownerGoogleKey)] {
                let value = (keys?[name] as? String)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
                SharedStore.writeSecret(value.isEmpty ? nil : value, for: key, in: defaults)
            }
        } else if state != .approved {
            defaults.removeObject(forKey: Key.until)
            for key in [SharedStore.Key.ownerApiKey, SharedStore.Key.ownerSonioxKey, SharedStore.Key.ownerGoogleKey] {
                SharedStore.writeSecret(nil, for: key, in: defaults)
            }
        }
    }

    /// JSON's numbers and booleans, as Foundation reads them on each platform.
    private static func int(_ value: Any?) -> Int? {
        if let number = value as? Int { return number }
        if let number = value as? Double { return Int(number) }
        return (value as? NSNumber)?.intValue
    }

    private static func bool(_ value: Any?) -> Bool? {
        if let flag = value as? Bool { return flag }
        return (value as? NSNumber)?.boolValue
    }
}
