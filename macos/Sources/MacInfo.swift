import AppKit
import ServiceManagement

/// This Mac and this build, as the owner's access server and the settings show them.
enum MacInfo {
    static var version: String { Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "?" }
    static var build: String { Bundle.main.infoDictionary?["CFBundleVersion"] as? String ?? "?" }

    /// Sent with each access request, so the owner sees which app asks.
    static var appName: String { "macOS \(Access.appVersion)" }

    /// "macOS 15.1.0 · Mac14,2", like the phones' "iOS 18.1 · iPhone16,2".
    static var platform: String {
        let v = ProcessInfo.processInfo.operatingSystemVersion
        return "macOS \(v.majorVersion).\(v.minorVersion).\(v.patchVersion) · \(hardwareModel)"
    }

    static var hardwareModel: String {
        var size = 0
        guard sysctlbyname("hw.model", nil, &size, nil, 0) == 0, size > 0 else { return "Mac" }
        var bytes = [CChar](repeating: 0, count: size)
        guard sysctlbyname("hw.model", &bytes, &size, nil, 0) == 0 else { return "Mac" }
        let name = String(decoding: bytes.prefix { $0 != 0 }.map { UInt8(bitPattern: $0) }, as: UTF8.self)
        return name.isEmpty ? "Mac" : name
    }

    /// The shared core speaks of a phone; on the Mac it is this Mac.
    static func onMac(_ text: String) -> String {
        text.replacingOccurrences(of: "Điện thoại này", with: "Máy Mac này")
            .replacingOccurrences(of: "điện thoại này", with: "máy Mac này")
            .replacingOccurrences(of: "iPhone này", with: "máy Mac này")
            .replacingOccurrences(of: "trong app MSTrans", with: "trong Cài đặt MSTrans")
            .replacingOccurrences(of: "Mở app MSTrans để dán key.", with: "Mở Cài đặt MSTrans để dán key.")
            // Hội thoại: the iPhone's settings and voice, the Mac's.
            .replacingOccurrences(of: "Cài đặt › MSTrans › Micro", with: "Cài đặt hệ thống › Quyền riêng tư & Bảo mật › Micro")
            .replacingOccurrences(of: "Cài đặt › Soniox", with: "Cài đặt MSTrans › Hội thoại")
            .replacingOccurrences(of: "Cài đặt › Giọng Google", with: "Cài đặt MSTrans › Hội thoại")
            .replacingOccurrences(of: "Cài đặt › Trợ năng › Nội dung được đọc › Giọng nói",
                                  with: "Cài đặt hệ thống › Trợ năng › Nội dung được đọc › Giọng hệ thống")
            .replacingOccurrences(of: "iPhone chưa có giọng", with: "Máy Mac chưa có giọng")
            .replacingOccurrences(of: "Giọng iPhone", with: "Giọng Mac")
            .replacingOccurrences(of: "giọng iPhone", with: "giọng Mac")
            .replacingOccurrences(of: "nói gần điện thoại hơn", with: "nói gần máy Mac hơn")
            .replacingOccurrences(of: "đặt iPhone giữa bàn", with: "đặt máy Mac gần người nói")
            // Cách dịch and Tiếng đối tác are in the Hội thoại tab's row of choices, not behind a ⋯ menu.
            .replacingOccurrences(of: "(menu ⋯)", with: "(hàng chọn phía trên)")
            // The iPhone's round button is the Mac's button named Nghe.
            .replacingOccurrences(of: "bấm nút tròn để nghe lại", with: "bấm Nghe để nghe lại")
    }

    /// System Settings › Privacy & Security › Microphone.
    static func openMicrophoneSettings() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Microphone") {
            NSWorkspace.shared.open(url)
        }
    }

    /// Why MSTrans may not translate now (the owner's approval).
    static var lockedMessage: String {
        switch Access.shared.state {
        case .approved: return "Lâu rồi MSTrans chưa kiểm tra được quyền dùng. Bật mạng rồi bấm Kiểm tra lại."
        case .revoked: return "Chủ app đã thu hồi quyền dùng MSTrans trên máy Mac này."
        case .rejected: return "Chủ app chưa đồng ý cho dùng MSTrans trên máy Mac này."
        case .pending: return "Đang chờ chủ app duyệt. Khi được duyệt, MSTrans tự mở khoá."
        default: return "MSTrans chỉ chạy khi chủ app đồng ý. Gửi yêu cầu xin quyền dùng trước."
        }
    }

    /// "tiếng Trung" → "Tiếng Trung".
    static func title(_ name: String) -> String {
        guard let first = name.first else { return name }
        return first.uppercased() + name.dropFirst()
    }
}

/// Settings only the Mac has (the rest are the iPhone's, `SharedStore`).
enum MacStore {
    enum Key {
        static let autoReplace = "macAutoReplace"
        static let launchedBefore = "macLaunchedBefore"
        static let numberCheck = "macNumberCheck"
        static let slowToTell = "macSlowToTell"
    }

    /// Soạn tin puts the translation in the chat box by itself (never sends it).
    static var autoReplace: Bool { SharedStore.defaults.object(forKey: Key.autoReplace) as? Bool ?? true }

    /// Apps (browsers) that said which box is being written in only after being asked, met by Soạn tin: asked again as
    /// soon as they come to the front, so the next press finds the answer ready. The others are left alone.
    static func isSlowToTell(_ bundle: String) -> Bool { SharedStore.defaults.stringArray(forKey: Key.slowToTell)?.contains(bundle) ?? false }
    static func rememberSlowToTell(_ bundle: String) {
        let known = SharedStore.defaults.stringArray(forKey: Key.slowToTell) ?? []
        if !known.contains(bundle) { SharedStore.defaults.set(Array((known + [bundle]).suffix(20)), forKey: Key.slowToTell) }
    }

    /// Warns when an amount in the message is not in its translation (`NumberCheck`).
    static var numberCheck: Bool { SharedStore.defaults.object(forKey: Key.numberCheck) as? Bool ?? true }

    static func numberWarning(source: String, translation: String) -> String? {
        numberCheck ? NumberCheck.warning(source: source, translation: translation) : nil
    }

    static var launchedBefore: Bool {
        get { SharedStore.defaults.bool(forKey: Key.launchedBefore) }
        set { SharedStore.defaults.set(newValue, forKey: Key.launchedBefore) }
    }

    /// The user's own key (not the one the owner handed out).
    static var hasOwnKey: Bool {
        !(SharedStore.readSecret(SharedStore.Key.apiKey)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? "").isEmpty
    }

    static var hasOwnerKey: Bool { SharedStore.ownerGave(SharedStore.Key.ownerApiKey) }
}

/// "Mở MSTrans khi đăng nhập" (macOS 13 and later).
enum LoginItem {
    static var available: Bool {
        if #available(macOS 13.0, *) { return true }
        return false
    }

    static var enabled: Bool {
        if #available(macOS 13.0, *) { return SMAppService.mainApp.status == .enabled }
        return false
    }

    /// nil when done, else why not.
    static func set(_ on: Bool) -> String? {
        guard #available(macOS 13.0, *) else { return "Cần macOS 13 trở lên." }
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
            return nil
        } catch {
            return "Chưa đổi được: \(error.localizedDescription)"
        }
    }
}
