import AppKit
import SwiftUI

/// `MSTrans --self-check`: the translating rules, language detection, "Tự động theo đối tác", the streamed
/// answer's reading and the owner's approval (against a stand-in server), checked inside the built app.
/// No OpenAI request and no request to the owner's server; the user's settings are left as they were.
enum SelfCheck {
    @MainActor
    static func runAndExit() -> Never {
        Task { @MainActor in
            let ok = await run()
            exit(ok ? 0 : 1)
        }
        dispatchMain()
    }

    @MainActor
    static func run() async -> Bool {
        var passed = 0
        var failed = 0
        func check(_ ok: Bool, _ name: String) {
            if ok { passed += 1 } else { failed += 1 }
            print((ok ? "PASS " : "FAIL ") + name)
        }

        check(MacInfo.version != "?" && MacInfo.build != "?", "version \(MacInfo.version) (\(MacInfo.build))")
        check(MacInfo.platform.hasPrefix("macOS ") && MacInfo.appName.hasPrefix("macOS "), "platform: \(MacInfo.platform)")

        // The iPhone's rules, as sent to OpenAI.
        let chinese = Language.named("zh") ?? Language.all[0]
        let outgoing = Prompt.outgoing(target: chinese)
        check(outgoing.contains("How Vietnamese chat says things") && outgoing.contains(Prompt.meaningKey)
              && outgoing.contains(SharedStore.tone.instruction) && outgoing.contains("万"), "prompt: out of Vietnamese")
        check(Prompt.incoming().contains("Translate it into natural Vietnamese"), "prompt: into Vietnamese")
        let khmer = Prompt.outgoing(target: Language.named("km") ?? chinese)
        let lao = Prompt.outgoing(target: Language.named("lo") ?? chinese)
        check(khmer.contains("បង") && khmer.contains("ordinary digits") && lao.contains("ອ້າຍ"), "prompt: Lao and Khmer")
        check(Tone.allCases.map(\.label) == ["Lịch sự", "Trang trọng", "Thân mật"], "tones")
        check(TranslationModel.sol.reasoningEffort == "low" && TranslationModel.luna.reasoningEffort == "none"
              && TranslationModel.allCases.count == 2, "models: Sol (low), Luna (none)")

        // The answer's shape and its reading while it streams.
        let schema = Prompt.schema(meaning: true, notes: true)
        let properties = Set((schema["properties"] as? [String: Any] ?? [:]).keys)
        check(properties == ["notes", "translation", Prompt.meaningKey], "answer: notes, translation, meaning")
        let half = Prompt.partialString("translation", in: #"{"translation":"好的"#)
        check(half?.value == "好的" && half?.complete == false, "stream: half a translation")
        let whole = Prompt.partialTranslation(#"{"notes":"x","translation":"好","translation_back_vi":"Tố"#)
        check(whole?.text == "好" && whole?.complete == true, "stream: whole translation before its meaning")

        // Languages and "Tự động theo đối tác".
        check(Language.named("lo") != nil && Language.named("km") != nil, "languages: Lao, Khmer")
        check(LanguageDetector.language(of: "ສະບາຍດີ ລາຄາເທົ່າໃດ")?.code == "lo", "detect: Lao")
        check(LanguageDetector.language(of: "សួស្តី តម្លៃប៉ុន្មាន")?.code == "km", "detect: Khmer")
        check(LanguageDetector.language(of: "你好，请问这个价格多少？")?.code == "zh", "detect: Chinese")
        check(LanguageDetector.language(of: "Anh ơi, bên em đã nhận được hàng rồi ạ, cảm ơn anh nhiều nhé") == nil,
              "detect: Vietnamese is never the partner's")
        let lastSeen = SharedStore.lastPartnerCode
        let thai = [ChatLine(side: .partner, text: "สวัสดีครับ ราคาเท่าไหร่ครับ", date: Date())]
        check(Language.target(code: Language.autoCode, context: thai).code == "th", "auto: the partner's language")
        check(Language.target(code: "en", context: thai).code == "en", "auto: a language chosen wins")
        check(Language.target(code: Language.autoCode, context: []).code == "th", "auto: the language seen last")
        SharedStore.lastPartnerCode = lastSeen

        // The Mac's wording and text checks.
        check(MacInfo.onMac("Điện thoại này cần xin quyền lại từ đầu.") == "Máy Mac này cần xin quyền lại từ đầu.", "wording: this Mac")
        check("a\u{00A0}b\r\n".comparable == "a b" && " \n".isBlank, "chat box text compare")
        check(HotKeys.read.label == "⌃⌥D" && HotKeys.write.label == "⌃⌥S", "shortcuts")

        // The owner's approval against a stand-in server.
        for (ok, name) in await checkAccess() { check(ok, name) }

        let builtIn = !Access.builtInURL.isEmpty
        print("ACCESS_BUILT_IN=\(builtIn ? "yes" : "no")")
        print("\(passed) passed, \(failed) failed")
        return failed == 0
    }

    private final class StandIn {
        var replies: [String]
        var bodies: [[String: Any]] = []
        init(_ replies: [String]) { self.replies = replies }
    }

    @MainActor
    private static func checkAccess() async -> [(Bool, String)] {
        var results: [(Bool, String)] = []
        func check(_ ok: Bool, _ name: String) { results.append((ok, name)) }
        let suite = "mstrans-self-check-\(UUID().uuidString)"
        guard let defaults = UserDefaults(suiteName: suite) else { return [(false, "access: test storage")] }
        defer { UserDefaults.standard.removePersistentDomain(forName: suite) }
        let server = StandIn([
            #"{"ok":true,"status":"verify"}"#,
            #"{"ok":true,"status":"pending"}"#,
            #"{"ok":true,"status":"approved","leaseDays":3,"keys":{"openai":" sk-self-check "}}"#,
            #"{"ok":true,"status":"revoked"}"#,
        ])
        let access = Access(defaults: defaults, url: "https://script.google.com/macros/s/SELF-CHECK/exec", clock: { Date() }) { request in
            let body = (try? JSONSerialization.jsonObject(with: request.httpBody ?? Data())) as? [String: Any] ?? [:]
            server.bodies.append(body)
            guard !server.replies.isEmpty else { return (Data(), 500) }
            return (Data(server.replies.removeFirst().utf8), 200)
        }
        check(access.configured && !access.active, "access: nothing until asked")
        _ = await access.request(name: "Lan", email: "Lan@Example.com", platform: MacInfo.platform, app: MacInfo.appName)
        let asked = server.bodies.first ?? [:]
        check(access.state == .verify && access.email == "lan@example.com" && (asked["platform"] as? String)?.hasPrefix("macOS ") == true
              && (asked["app"] as? String)?.hasPrefix("macOS ") == true, "access: asked from this Mac")
        _ = await access.verify(code: "12 34 56")
        check(access.state == .pending && !access.active && (server.bodies.last?["code"] as? String) == "123456", "access: code checked, waiting")
        _ = await access.refresh(app: MacInfo.appName)
        check(access.active && defaults.string(forKey: SharedStore.Key.ownerApiKey) == "sk-self-check", "access: approved with the owner's key")
        _ = await access.refresh(app: MacInfo.appName)
        check(!access.active && access.state == .revoked && defaults.string(forKey: SharedStore.Key.ownerApiKey) == nil,
              "access: revoked stops at once and wipes the key")
        return results
    }
}

/// `MSTrans --screens <folder>`: pictures of the popup, Cài đặt, Cửa sổ dịch and Xin quyền dùng with sample
/// text, to look at without a Mac. Nothing is translated or sent.
@MainActor
enum Screens {
    static func capture(to folder: String) -> Never {
        NSApplication.shared.finishLaunching()
        try? FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: true)

        let outgoing = PopupModel()
        outgoing.heading = "Tin của bạn → Tiếng Trung"
        outgoing.text = "老板，我们今天下午4点前把更新后的报价单发给您。FOB价格保持12.5美元/公斤，最小订单2个集装箱。"
        outgoing.meaning = "Sếp ơi, chiều nay trước 4 giờ bên em gửi anh bảng báo giá đã cập nhật. Giá FOB giữ 12,5 USD/kg, đơn tối thiểu 2 container."
        outgoing.status = "Đã thay bản dịch vào ô chat · chưa gửi."
        outgoing.canCopy = true
        outgoing.canUndo = true
        shoot(PopupView(model: outgoing), "popup-1-outgoing", in: folder, width: 440)

        let pending = PopupModel()
        pending.heading = "Tin của bạn → Tiếng Thái"
        pending.text = "พี่ครับ ผมจะส่งใบเสนอราคาให้ก่อนบ่ายสี่โมงวันนี้นะครับ"
        pending.meaning = ""
        pending.busy = true
        pending.status = "Đang thay vào ô chat…"
        pending.canCopy = true
        shoot(PopupView(model: pending), "popup-2-meaning-coming", in: folder, width: 440)

        let incoming = PopupModel()
        incoming.heading = "Tin đối tác → Tiếng Việt"
        incoming.text = "Anh ơi, bên em đã nhận được hàng rồi ạ. Thứ 6 này anh gửi giúp em hoá đơn nhé."
        incoming.status = "Bấm Sao chép nếu cần dán bản dịch."
        incoming.canCopy = true
        shoot(PopupView(model: incoming), "popup-3-incoming", in: folder, width: 440)

        let blocked = PopupModel()
        blocked.heading = "Soạn tin"
        blocked.status = "MSTrans cần quyền Trợ năng để đọc tin đã bôi đen và thay bản dịch vào ô chat. Mở Cài đặt hệ thống → Quyền riêng tư & Bảo mật → Trợ năng, bật MSTrans, rồi bấm lại phím."
        blocked.failed = true
        blocked.showsAccessibility = true
        shoot(PopupView(model: blocked), "popup-4-accessibility", in: folder, width: 440)

        shoot(SettingsView(), "settings", in: folder, width: 600, height: 1700)
        shoot(TranslatorView(), "translator", in: folder, width: 560, height: 520)
        shoot(AccessView(model: AccessModel()), "access", in: folder, width: 460, height: 420)
        exit(0)
    }

    private static func shoot<Content: View>(_ view: Content, _ name: String, in folder: String, width: CGFloat, height: CGFloat? = nil) {
        let hosting = NSHostingView(rootView: view)
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: width, height: height ?? 300),
                              styleMask: [.borderless], backing: .buffered, defer: false)
        window.backgroundColor = .windowBackgroundColor
        window.contentView = hosting
        if height == nil {
            hosting.layoutSubtreeIfNeeded()
            window.setContentSize(NSSize(width: width, height: hosting.fittingSize.height))
        }
        window.setFrameOrigin(NSPoint(x: -10_000, y: -10_000))
        window.orderFrontRegardless()
        RunLoop.current.run(until: Date().addingTimeInterval(0.6))
        hosting.layoutSubtreeIfNeeded()
        hosting.display()
        guard let picture = hosting.bitmapImageRepForCachingDisplay(in: hosting.bounds) else { return }
        hosting.cacheDisplay(in: hosting.bounds, to: picture)
        if let png = picture.representation(using: .png, properties: [:]) {
            try? png.write(to: URL(fileURLWithPath: folder).appendingPathComponent(name + ".png"))
            print("saved \(name) \(Int(hosting.bounds.width))x\(Int(hosting.bounds.height))")
        }
        window.orderOut(nil)
    }
}
