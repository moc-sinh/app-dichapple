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
        check(outgoing.contains("How Vietnamese chat says things")
              && outgoing.contains(SharedStore.tone.instruction) && outgoing.contains("万"), "prompt: out of Vietnamese")
        check(Prompt.incoming().contains("Translate it into natural Vietnamese"), "prompt: into Vietnamese")
        let khmer = Prompt.outgoing(target: Language.named("km") ?? chinese)
        let lao = Prompt.outgoing(target: Language.named("lo") ?? chinese)
        check(khmer.contains("បង") && khmer.contains("ordinary digits") && lao.contains("ອ້າຍ"), "prompt: Lao and Khmer")
        check(Tone.allCases.map(\.label) == ["Lịch sự", "Trang trọng", "Thân mật"], "tones")
        check(TranslationModel.sol.reasoningEffort == "low" && TranslationModel.luna.reasoningEffort == "none"
              && TranslationModel.allCases.count == 2, "models: Sol (low), Luna (none)")

        // The answer's shape and its reading while it streams.
        // No back-translation on the Mac: it is neither asked for nor paid for.
        let schema = Prompt.schema(meaning: false, notes: true)
        let properties = Set((schema["properties"] as? [String: Any] ?? [:]).keys)
        check(properties == ["notes", "translation"], "answer: notes, translation, no back-translation")
        let half = Prompt.partialString("translation", in: #"{"translation":"好的"#)
        check(half?.value == "好的" && half?.complete == false, "stream: half a translation")
        let whole = Prompt.partialTranslation(#"{"notes":"x","translation":"好""#)
        check(whole?.text == "好" && whole?.complete == true, "stream: whole translation before the end of the answer")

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
        check("a\u{00A0}b\r\n\r\nc\u{200B}".sameWords(as: "a b\nc") && !"a b".sameWords(as: "a c") && " \n".isBlank, "chat box text compare")
        check(HotKeys.read.label == "⌃⌥D" && HotKeys.write.label == "⌃⌥S" && HotKeys.conversation.label == "⌃⌥H", "shortcuts")

        // The look: words readable on their backgrounds, light and dark (WCAG AA 4.5:1).
        for (ok, name) in checkLook() { check(ok, name) }

        // Hội thoại.
        for (ok, name) in checkConversation() { check(ok, name) }
        for (ok, name) in MacMeetingChecks.run() { check(ok, name) }
        for (ok, name) in await MacInteractionChecks.run() { check(ok, name) }
        for (ok, name) in await MacCompareChecks.run() { check(ok, name) }
        for (ok, name) in await MacMainWindowChecks.run() { check(ok, name) }
        if #available(macOS 14.0, *) {
            for (ok, name) in await MacConversationChecks.run() { check(ok, name) }
        }

        // The owner's approval against a stand-in server.
        for (ok, name) in await checkAccess() { check(ok, name) }

        let builtIn = !Access.builtInURL.isEmpty
        print("ACCESS_BUILT_IN=\(builtIn ? "yes" : "no")")
        print("\(passed) passed, \(failed) failed")
        return failed == 0
    }

    /// Text and its background, as `Theme.swift` pairs them.
    private static func checkLook() -> [(Bool, String)] {
        let pairs: [(String, (UInt32, UInt32), (UInt32, UInt32))] = [
            ("ink on the page", (0x18201C, 0xE7ECE9), (0xF6F8F7, 0x101412)),
            ("second ink on the quiet surface", (0x3A4640, 0xC3CBC6), (0xEEF2F0, 0x1D2320)),
            ("muted on the page", (0x5C6862, 0x96A29B), (0xF6F8F7, 0x101412)),
            ("muted on white", (0x5C6862, 0x96A29B), (0xFFFFFF, 0x171C19)),
            ("muted on the quiet surface", (0x5C6862, 0x96A29B), (0xEEF2F0, 0x1D2320)),
            ("white on emerald", (0xFFFFFF, 0xFFFFFF), (0x1F5A43, 0x2F7356)),
            ("white on terracotta (Tôi nói)", (0xFFFFFF, 0xFFFFFF), (0xB4532A, 0xB4532A)),
            ("emerald words on its chip", (0x1F5A43, 0x8FCDB0), (0xE4EFE9, 0x1A3027)),
            ("emerald words on the quiet surface", (0x1F5A43, 0x8FCDB0), (0xEEF2F0, 0x1D2320)),
            ("red words on their note", (0x9B3426, 0xF29A8A), (0xF8E7E3, 0x3A1F1B)),
            ("yellow words on their note", (0x7A5513, 0xE5C07A), (0xF7EFDC, 0x332A19)),
            ("indigo words on their note", (0x2D4C75, 0xA3C0E8), (0xE7EDF5, 0x182638)),
            ("terracotta words on white", (0x97421F, 0xF0A07C), (0xFFFFFF, 0x171C19)),
            ("terracotta words on its chip", (0x97421F, 0xF0A07C), (0xF8ECE4, 0x3A241A)),
            // The popup's sheer rose sheet at its hardest: a black chat under the light sheet, a white one under the dark, with
            // the blur between them taken to cover only 60%.
            ("ink on the popup's sheet at its hardest", (0x1D1216, 0xFBF1F4), (0xC5B7BC, 0x64545B)),
            ("second ink on the popup's sheet at its hardest", (0x43303A, 0xEDE0E5), (0xC5B7BC, 0x64545B)),
            ("words of the popup's rose button under the mouse, at its hardest", (0x651633, 0xFFEEF3), (0xC6A3AF, 0x836570)),
        ]
        var results: [(Bool, String)] = []
        // Each voice of Hội thoại on the card it is written on (white, or the page in the minutes).
        var all = pairs
        for (index, ink) in MS.voiceInks.enumerated() {
            all.append(("voice \(index + 1) on white", ink, (0xFFFFFF, 0x171C19)))
            all.append(("voice \(index + 1) on the page", ink, (0xF6F8F7, 0x101412)))
        }
        for (name, text, back) in all {
            let light = contrast(text.0, back.0)
            let dark = contrast(text.1, back.1)
            results.append((light >= 4.5 && dark >= 4.5,
                            String(format: "look: %@ %.1f:1 light, %.1f:1 dark", name, light, dark)))
        }
        // The tokens resolve per appearance.
        let brand = MS.nsColor(0x1F5A43, 0x2F7356)
        var resolved: [String] = []
        for name in [NSAppearance.Name.aqua, .darkAqua] {
            NSAppearance(named: name)?.performAsCurrentDrawingAppearance {
                let rgb = brand.usingColorSpace(.sRGB)
                resolved.append(String(format: "%02X%02X%02X", Int(round((rgb?.redComponent ?? 0) * 255)),
                                       Int(round((rgb?.greenComponent ?? 0) * 255)), Int(round((rgb?.blueComponent ?? 0) * 255))))
            }
        }
        results.append((resolved == ["1F5A43", "2F7356"], "look: emerald \(resolved.joined(separator: " / "))"))
        return results
    }

    private static func contrast(_ a: UInt32, _ b: UInt32) -> Double {
        func luminance(_ rgb: UInt32) -> Double {
            func channel(_ shift: UInt32) -> Double {
                let c = Double((rgb >> shift) & 0xFF) / 255
                return c <= 0.03928 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4)
            }
            return 0.2126 * channel(16) + 0.7152 * channel(8) + 0.0722 * channel(0)
        }
        let (x, y) = (luminance(a), luminance(b))
        return (max(x, y) + 0.05) / (min(x, y) + 0.05)
    }

    @MainActor
    private static func checkConversation() -> [(Bool, String)] {
        var results: [(Bool, String)] = []
        func check(_ ok: Bool, _ name: String) { results.append((ok, name)) }
        let asked = Bundle.main.object(forInfoDictionaryKey: "NSMicrophoneUsageDescription") as? String ?? ""
        check(!asked.isEmpty, "conversation: asks for the microphone")
        check(MacInfo.onMac("MSTrans chưa được dùng micro. Bật trong Cài đặt › MSTrans › Micro.")
                .hasSuffix("Cài đặt hệ thống › Quyền riêng tư & Bảo mật › Micro.")
              && MacInfo.onMac("Chưa có key Soniox. Dán key trong Cài đặt › Soniox.").contains("Cài đặt MSTrans › Hội thoại")
              && MacInfo.onMac("Giọng iPhone (miễn phí)") == "Giọng Mac (miễn phí)"
              && MacInfo.onMac("Chưa nghe rõ bạn nói. Thử lại, nói gần điện thoại hơn.").hasSuffix("nói gần máy Mac hơn."),
              "conversation: the Mac's wording")
        let meeting = Meeting(started: Date(timeIntervalSince1970: 1_796_000_000), lines: [
            Meeting.Line(at: Date(timeIntervalSince1970: 1_796_000_060), mine: false, language: "zh",
                         text: "价格还是每公斤四十二块。", translation: "Giá vẫn 42 tệ một kg.", target: "vi", speaker: "1"),
        ])
        let file = MinutesFile.fileName(meeting)
        check(file.hasPrefix("Biên bản ") && file.hasSuffix(".txt") && !file.contains("/") && !file.contains(":"),
              "conversation: minutes file name \(file)")
        check(meeting.transcript.contains("Người 1 · ") && meeting.transcript.contains("→ Giá vẫn 42 tệ một kg."),
              "conversation: minutes text")
        check(CostMeter.perHour(live: false, soniox: true, model: .luna, readAloud: false, openAIVoice: false) > 0, "conversation: cost per hour")
        if #available(macOS 14.0, *) {
            let blocks = ConversationModel.blocks(Screens.sampleMeeting())
            check(blocks.count == 4 && blocks.first?.count == 2, "conversation: one speaker's sentences in one block (\(blocks.map(\.count)))")
            check(MS.voiceIndex(of: "1") == 0 && MS.voiceIndex(of: "2") == 1 && MS.voiceIndex(of: "9") == 0
                  && MS.voiceIndex(of: "") == nil && MS.voiceIndex(of: "x") == nil,
                  "conversation: a colour for each voice told apart, none for the others")
            check(MS.voiceIndex(of: "4", names: ["2": "Chị Lý", "4": "Chị Lý"]) == 1 && MS.voiceIndex(of: "4", names: ["2": "Chị Lý"]) == 3,
                  "conversation: a person named again under a new number keeps their colour")
            check(Conversations.available, "conversation: available on macOS 14")
        } else {
            check(!Conversations.available, "conversation: not before macOS 14")
        }
        return results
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
            #"{"ok":false,"error":"bad_request"}"#,
            #"{"ok":true,"status":"approved","name":"Lan","leaseDays":3,"keys":{"openai":"fake-invite-key"}}"#,
        ])
        let access = Access(defaults: defaults, url: "https://script.google.com/macros/s/SELF-CHECK/exec", clock: { Date() }) { request in
            let body = (try? JSONSerialization.jsonObject(with: request.httpBody ?? Data())) as? [String: Any] ?? [:]
            server.bodies.append(body)
            guard !server.replies.isEmpty else { return (Data(), 500) }
            return (Data(server.replies.removeFirst().utf8), 200)
        }
        check(access.configured && !access.active, "access: nothing until asked")
        let model = AccessModel(access: access)
        check(model.screen == .invite && model.invitation.isEmpty, "access: starts on invite form")
        model.showEmail()
        check(model.screen == .ask, "access: email fallback remains available")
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
        model.goBack()
        check(model.screen == .blocked, "access: revoked screen can reopen the invite form")
        model.showInvitation()
        model.updateInvitation("Mã của bạn là ms‑7k3p–q9xd.")
        check(model.screen == .invite && model.invitation == "MS-7K3P-Q9XD", "access: pasted invitation normalizes in the field")
        let old = await access.redeem(code: model.invitation, platform: MacInfo.platform, app: MacInfo.appName)
        check(old == .failed("Máy chủ của chủ app chưa nhận mã mời. Nhờ chủ app cập nhật, hoặc bấm Xin quyền bằng email.") && access.state == .revoked,
              "access: older server leaves state intact and offers email fallback")
        var grants = 0
        model.granted = { grants += 1 }
        model.unlock()
        for _ in 0..<100 where grants == 0 { try? await Task.sleep(nanoseconds: 10_000_000) }
        let redeemed = server.bodies.last ?? [:]
        check(grants == 1 && access.active && access.name == "Lan" && defaults.string(forKey: SharedStore.Key.ownerApiKey) == "fake-invite-key"
              && redeemed["action"] as? String == "redeem" && redeemed["code"] as? String == "MS-7K3P-Q9XD"
              && redeemed["device"] as? String == asked["device"] as? String, "access: new invite unlocks the same Mac with the owner's key")
        return results
    }
}

/// `MSTrans --screens <folder>`: pictures of the popup, each page of Cài đặt, the main window's three tabs (Đọc tin đến,
/// Soạn tin đi, Hội thoại light and dark), Xin quyền dùng, with sample
/// text, to look at without a Mac. Nothing is translated or sent.
@MainActor
enum Screens {
    static func capture(to folder: String) -> Never {
        NSApplication.shared.finishLaunching()
        try? FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: true)

        // Soạn tin: the translation, under what the user typed.
        let outgoing = PopupModel()
        outgoing.heading = "Tin của bạn → Tiếng Trung"
        outgoing.original = "Sếp ơi, chiều nay trước 4 giờ bên em gửi anh bảng báo giá đã cập nhật nhé. Giá FOB giữ nguyên 12,5 USD/kg, đơn tối thiểu 2 container."
        outgoing.text = "老板，我们今天下午4点前把更新后的报价单发给您。FOB价格保持12.5美元/公斤，最小订单2个集装箱。"
        outgoing.canCopy = true
        outgoing.canUndo = true
        shoot(overChat(outgoing), "popup-1-outgoing", in: folder, width: PopupView.width)

        let pending = PopupModel()
        pending.heading = "Tin của bạn → Tiếng Thái"
        pending.text = "พี่ครับ ผมจะส่งใบเสนอราคาให้ก่อนบ่ายสี่โมงวันนี้นะครับ"
        pending.busy = true
        pending.status = "Đang thay vào ô chat…"
        pending.canCopy = true
        shoot(overChat(pending), "popup-2-replacing", in: folder, width: PopupView.width)

        let incoming = PopupModel()
        incoming.heading = "Tin đối tác → Tiếng Việt"
        incoming.text = "Anh ơi, bên em đã nhận được hàng rồi ạ. Thứ 6 này anh gửi giúp em hoá đơn nhé."
        incoming.canCopy = true
        shoot(overChat(incoming), "popup-3-incoming", in: folder, width: PopupView.width)

        // An amount that did not come across.
        let wrong = PopupModel()
        wrong.heading = "Tin đối tác → Tiếng Việt"
        wrong.text = "Giá lô này 2.600 USD một tấn, anh chốt sớm giúp em nhé."
        wrong.warning = NumberCheck.warning(source: "这批货2500美元一吨，请尽快确认。", translation: wrong.text)
        wrong.canCopy = true
        shoot(overChat(wrong), "popup-9-amount-warning", in: folder, width: PopupView.width)

        let blocked = PopupModel()
        blocked.heading = "Soạn tin"
        blocked.status = "MSTrans cần quyền Trợ năng để đọc tin đã bôi đen và thay bản dịch vào ô chat. Mở Cài đặt hệ thống → Quyền riêng tư & Bảo mật → Trợ năng, bật MSTrans, rồi bấm lại phím."
        blocked.failed = true
        blocked.showsAccessibility = true
        shoot(overChat(blocked), "popup-4-accessibility", in: folder, width: PopupView.width)

        shoot(overChat(outgoing, darkChat: true), "popup-5-outgoing-dark", in: folder, width: PopupView.width, dark: true)
        // The light sheet at its hardest: a dark-mode chat under it.
        shoot(overChat(outgoing, darkChat: true), "popup-8-over-dark-chat", in: folder, width: PopupView.width)

        // Thay vào ô chat by hand, a message with a name tag, and one no shortcut could read.
        let apply = PopupModel()
        apply.heading = "Tin của bạn → Tiếng Anh"
        apply.text = "Hi Mr. Wang, we will ship both containers this Friday. Please transfer the 30% deposit before Thursday."
        apply.status = "Đã chép bản dịch · bấm Thay vào ô chat, hoặc ⌘V để dán."
        apply.canApply = true
        apply.canCopy = true
        shoot(overChat(apply), "popup-6-apply", in: folder, width: PopupView.width)

        let tagged = PopupModel()
        tagged.heading = "Tin của bạn → Tiếng Trung"
        tagged.text = "@王经理 好的，明天上午发货。"
        tagged.status = "Câu có nhắc tên (@) nên chưa tự thay: thay vào sẽ mất thẻ nhắc tên. Đã chép bản dịch · bấm Thay vào ô chat nếu vẫn muốn."
        tagged.canApply = true
        tagged.canCopy = true
        shoot(overChat(tagged), "popup-7-name-tag", in: folder, width: PopupView.width)

        let unread = PopupModel()
        unread.heading = "Đọc tin"
        unread.status = "Bôi đen (hoặc chép) tin của đối tác rồi bấm ⌃⌥D: MSTrans dịch tin đó sang tiếng Việt. Vẫn không được thì chép tin rồi dán vào Cửa sổ dịch."
        unread.pasteTab = .read
        shoot(overChat(unread), "popup-10-paste-instead", in: folder, width: PopupView.width)

        // A long message: wider, and as tall as it is.
        let long = PopupModel()
        long.heading = "Tin đối tác → Tiếng Việt"
        long.text = """
        Chào anh, em xin tóm tắt lại những gì hai bên đã trao đổi hôm nay để anh xem trước khi ký.
        1. Hàng: sầu riêng Ri6 loại A, 2 container 40 feet lạnh, mỗi container khoảng 18 tấn, đóng thùng carton 6 quả.
        2. Giá: 42 tệ một kg giao tại cửa khẩu Bằng Tường, đã gồm phí bốc dỡ, chưa gồm thuế nhập khẩu và phí kiểm dịch.
        3. Thời gian: container thứ nhất tới thứ Tư tuần sau, container thứ hai cách bốn ngày. Nếu trễ quá 48 giờ thì bên bán báo trước và hai bên bàn lại giá.
        4. Thanh toán: đặt cọc 30% sau khi ký, 50% khi xe qua cửa khẩu, 20% còn lại trong vòng 5 ngày sau khi bên em nhận và kiểm hàng xong.
        5. Chất lượng: tỷ lệ chín đều từ 85% trở lên, quả hỏng trên 3% thì trừ tiền theo số cân thực tế, có ảnh và video lúc mở container.
        6. Giấy tờ: hoá đơn, phiếu đóng gói, giấy kiểm dịch thực vật, C/O form E. Anh gửi bản scan cho em trước khi xe chạy một ngày.
        Phần kho lạnh bên em đã giữ chỗ rồi, anh yên tâm. Anh xem có chỗ nào cần sửa thì nhắn em trước 10 giờ sáng mai, em làm hợp đồng rồi gửi anh ký luôn trong ngày.
        """
        long.wide = PopupModel.isLong(long.text)
        long.canCopy = true
        shoot(overChat(long), "popup-11-long", in: folder, width: long.width)

        photographs(of: [outgoing, incoming, long, tagged], in: folder)

        // Báo cáo with something to report; what was there is put back.
        let kept = [UsageReport.key, UsageReport.latestKey].map { ($0, SharedStore.defaults.data(forKey: $0)) }
        for (index, mode) in [MacMode.sol, .lunaXHigh, .sol, .lunaXHigh, .terra, .lunaXHigh, .sol].enumerated() {
            UsageReport.add(mode, TokenUsage(input: 1_900 + index * 140, cachedInput: 1_024, output: 180 + index * 45),
                            at: Date().addingTimeInterval(Double(index - 7) * 5_400))
        }

        for page in SettingsPage.allCases {
            shoot(SettingsView(navigation: SettingsNavigation(page: page)), "settings-\(page.rawValue)", in: folder, width: 840, height: 640)
        }
        shoot(SettingsView(navigation: SettingsNavigation(page: .translating)), "settings-translating-dark", in: folder,
              width: 840, height: 640, dark: true)
        for (key, data) in kept { SharedStore.defaults.set(data, forKey: key) }
        // The main window: Đọc tin đến, Soạn tin đi (and with Hội thoại listening: its red dot), Hội thoại.
        shoot(MainWindowView(state: MainWindowState(tab: .read)), "main-1-read", in: folder, width: 780, height: 700)
        shoot(MainWindowView(state: MainWindowState(tab: .write)), "main-2-write", in: folder, width: 780, height: 700)
        let listening = MainWindowState(tab: .write)
        listening.micShown = true
        shoot(MainWindowView(state: listening), "main-3-write-while-listening", in: folder, width: 780, height: 700)
        // Soạn tin đi with its result, light and dark.
        let written = TranslatorModel()
        written.outgoing = true
        written.source = "Sếp ơi, chiều nay trước 4 giờ bên em gửi anh bảng báo giá đã cập nhật nhé. Giá FOB giữ nguyên 12,5 USD/kg, đơn tối thiểu 2 container."
        written.targetName = "Tiếng Trung"
        written.result = outgoing.text
        shoot(TranslatorPane(model: written).background(MS.bg), "main-4-write-result", in: folder, width: 780, height: 560)
        shoot(TranslatorPane(model: written).background(MS.bg), "main-5-write-result-dark", in: folder, width: 780, height: 560, dark: true)
        let read = TranslatorModel()
        read.outgoing = false
        read.source = "老板，这批货周五能发吗？价格还是每公斤42块。"
        read.targetName = "Tiếng Việt"
        read.result = "Sếp ơi, lô hàng này thứ Sáu có giao được không? Giá vẫn 42 tệ một kg."
        shoot(TranslatorPane(model: read).background(MS.bg), "main-6-read-result", in: folder, width: 780, height: 560)
        captureAccess(in: folder)
        if #available(macOS 14.0, *) {
            let host = ConversationHost()
            let state = MainWindowState(tab: .conversation, makeHost: { host })
            shoot(MainWindowView(state: state, conversationDemo: [ConversationModel.Entry]()), "conversation-1-first-time", in: folder,
                  width: 780, height: 700)
            // The second voice was named by the user: each voice in its own colour.
            let names = ["2": "Chị Lý"]
            shoot(MainWindowView(state: state, conversationDemo: sampleMeeting(), conversationNames: names), "conversation-2-meeting", in: folder,
                  width: 780, height: 700)
            shoot(MainWindowView(state: state, conversationDemo: sampleMeeting(), conversationNames: names), "conversation-3-meeting-dark",
                  in: folder, width: 780, height: 700, dark: true)
            // The smallest the window goes.
            shoot(MainWindowView(state: state, conversationDemo: sampleMeeting(), conversationNames: names), "conversation-4-meeting-small",
                  in: folder, width: 600, height: 520)
            // Naming a voice (the popover's form), with a name already given to another voice.
            shoot(SpeakerNameForm(number: "3", name: .constant(""), current: nil, others: ["Chị Lý"], save: { _ in }).background(MS.bg),
                  "conversation-5-name-a-voice", in: folder, width: 280)
            shoot(SpeakerNameForm(number: "2", name: .constant("Chị Lý"), current: "Chị Lý", save: { _ in }).background(MS.bg),
                  "conversation-6-name-a-voice-dark", in: folder, width: 280, dark: true)
        }
        exit(0)
    }

    private static func captureAccess(in folder: String) {
        let suite = "mstrans-screen-access-\(UUID().uuidString)"
        guard let defaults = UserDefaults(suiteName: suite) else { return }
        defer { UserDefaults.standard.removePersistentDomain(forName: suite) }
        let access = Access(defaults: defaults, url: "https://script.google.com/macros/s/SCREEN-ONLY/exec") { _ in (Data(), 500) }
        let model = AccessModel(access: access)
        shoot(AccessView(model: model), "access", in: folder, width: 460, height: 420)
        model.invitation = "MS-7K3P-Q9XD"
        model.message = Access.message("invite_used_up", devices: 1)
        shoot(AccessView(model: model), "access-invite-error", in: folder, width: 460, height: 420)
        model.showEmail()
        shoot(AccessView(model: model), "access-email", in: folder, width: 460, height: 420)
        defaults.set(Access.State.revoked.rawValue, forKey: Access.Key.state)
        model.goBack()
        shoot(AccessView(model: model), "access-revoked", in: folder, width: 460, height: 420)
    }

    /// A short meeting with a Chinese supplier, for the pictures and the self-check: two speakers told apart,
    /// the user's turn, a colleague speaking Vietnamese, the last sentence still being translated.
    @available(macOS 14.0, *)
    static func sampleMeeting() -> [ConversationModel.Entry] {
        let start = Date(timeIntervalSince1970: 1_796_000_000)
        func at(_ seconds: Double) -> Date { start.addingTimeInterval(seconds) }
        return [
            .init(id: UUID(), at: at(0), mine: false, language: "zh", text: "这批榴莲下周三能到凭祥吗？",
                  translation: "Lô sầu riêng này thứ Tư tuần sau có về tới Bằng Tường không?", target: "vi", state: .done, speaker: "1"),
            .init(id: UUID(), at: at(6), mine: false, language: "zh", text: "价格还是按上次的，每公斤四十二块。",
                  translation: "Giá vẫn như lần trước, 42 tệ một kg.", target: "vi", state: .done, speaker: "1"),
            .init(id: UUID(), at: at(20), mine: true, language: "vi", text: "Thứ Tư bên em giao được, nhưng anh giữ giá 40 tệ giúp em nhé.",
                  translation: "周三我们可以交货，不过麻烦您把价格保持在每公斤40块。", target: "zh", state: .done),
            .init(id: UUID(), at: at(31), mine: false, language: "zh", text: "四十块的话，数量要到两个柜。",
                  translation: "Nếu 40 tệ thì số lượng phải đủ hai container.", target: "vi", state: .done, speaker: "2"),
            .init(id: UUID(), at: at(44), mine: false, language: "vi", text: "Để chị báo lại anh Minh rồi chốt nhé.",
                  translation: "", target: "zh", state: .done, speaker: "3"),
        ]
    }

    /// The popup over a chat. Drawn away from the screen macOS blurs nothing, so the chat is blurred here instead: how it
    /// truly looks is in `photograph`'s pictures.
    private static func overChat(_ model: PopupModel, darkChat: Bool = false) -> some View {
        PopupView(model: model).background(MockChat(dark: darkChat).blur(radius: 14).clipped())
    }

    /// `MSTrans --look <folder>`: only these.
    static func look(in folder: String) -> Never {
        NSApplication.shared.finishLaunching()
        try? FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: true)
        let outgoing = PopupModel()
        outgoing.heading = "Tin của bạn → Tiếng Trung"
        outgoing.original = "Sếp ơi, chiều nay trước 4 giờ bên em gửi anh bảng báo giá đã cập nhật nhé."
        outgoing.text = "老板，我们今天下午4点前把更新后的报价单发给您。FOB价格保持12.5美元/公斤，最小订单2个集装箱。"
        outgoing.canCopy = true
        outgoing.canUndo = true
        print("transparency reduced: \(NSWorkspace.shared.accessibilityDisplayShouldReduceTransparency)")
        let materials: [(String, NSVisualEffectView.Material)] = [("popover", .popover), ("menu", .menu), ("hud", .hudWindow), ("fullscreen", .fullScreenUI), ("under", .underWindowBackground), ("sidebar", .sidebar)]
        for (name, material) in materials {
            PopupBlur.material = material
            for sheet in [1.0, 0.55] {
                PopupBlur.sheet = sheet
                let part = "\(name)-\(Int(sheet * 100))"
                photograph(outgoing, "\(part)-a", in: folder)
                photograph(outgoing, "\(part)-b", in: folder, darkChat: true)
                photograph(outgoing, "\(part)-c", in: folder, darkChat: true, dark: true)
                photograph(outgoing, "\(part)-d", in: folder, dark: true)
            }
        }
        exit(0)
    }

    private static func photographs(of models: [PopupModel], in folder: String) {
        for (index, model) in models.enumerated() {
            photograph(model, "real-\(index + 1)", in: folder)
            photograph(model, "real-\(index + 1)-dark", in: folder, darkChat: true, dark: true)
        }
        photograph(models[0], "real-1-over-dark-chat", in: folder, darkChat: true)
        photograph(models[0], "real-1-dark-over-light-chat", in: folder, dark: true)
    }

    /// The popup on the screen, over a chat's window, taken with macOS's own screenshot: its blur is macOS's.
    private static func photograph(_ model: PopupModel, _ name: String, in folder: String, darkChat: Bool = false, dark: Bool = false) {
        func window<Content: View>(_ view: Content, _ size: NSSize?) -> NSWindow {
            let hosting = NSHostingView(rootView: view)
            let window = NSWindow(contentRect: NSRect(origin: .zero, size: size ?? NSSize(width: 100, height: 100)), styleMask: [.borderless],
                                  backing: .buffered, defer: false)
            window.isReleasedWhenClosed = false
            window.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
            window.isOpaque = false
            window.backgroundColor = .clear
            window.hasShadow = false
            window.contentView = hosting
            hosting.layoutSubtreeIfNeeded()
            window.setContentSize(size ?? hosting.fittingSize)
            return window
        }
        guard let screen = NSScreen.main else { return }
        let popup = window(PopupView(model: model), nil)
        let chat = window(MockChat(dark: darkChat), NSSize(width: popup.frame.width + 100, height: max(popup.frame.height + 100, 420)))
        let area = screen.visibleFrame
        chat.setFrameOrigin(NSPoint(x: area.minX + 20, y: area.maxY - 20 - chat.frame.height))
        popup.setFrameOrigin(NSPoint(x: chat.frame.minX + 50, y: chat.frame.maxY - 50 - popup.frame.height))
        chat.level = .floating
        popup.level = .statusBar
        chat.orderFrontRegardless()
        popup.orderFrontRegardless()
        RunLoop.current.run(until: Date().addingTimeInterval(0.7))
        let picture = Process()
        picture.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
        let frame = chat.frame
        picture.arguments = ["-x", "-R\(Int(frame.minX)),\(Int(screen.frame.maxY - frame.maxY)),\(Int(frame.width)),\(Int(frame.height))",
                             URL(fileURLWithPath: folder).appendingPathComponent(name + ".png").path]
        do {
            try picture.run()
            picture.waitUntilExit()
            print("photographed \(name) \(picture.terminationStatus)")
        } catch {
            print("not photographed \(name): \(error.localizedDescription)")
        }
        popup.orderOut(nil)
        chat.orderOut(nil)
    }

    private static func shoot<Content: View>(_ view: Content, _ name: String, in folder: String, width: CGFloat, height: CGFloat? = nil,
                                             dark: Bool = false) {
        let hosting = NSHostingView(rootView: view)
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: width, height: height ?? 300),
                              styleMask: [.borderless], backing: .buffered, defer: false)
        window.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
        window.backgroundColor = MS.nsBg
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

/// Another app's chat window, for the pictures of the popup only (not MSTrans's own look): the popup's sheer sheet
/// is judged as it is used, with messages showing through it.
private struct MockChat: View {
    let dark: Bool

    private static let lines = [
        "老板，这批榴莲下周三能到凭祥吗？",
        "价格还是按上次的，每公斤四十二块。",
        "Thứ Tư bên em giao được, nhưng anh giữ giá 40 tệ giúp em nhé.",
        "四十块的话，数量要到两个柜。",
        "船期确认后我们再安排。",
        "Để em báo lại sếp rồi chốt với anh trong chiều nay.",
        "好的，等您消息。",
        "明天上午十点前给我答复可以吗？",
        "Dạ được anh, sáng mai em báo.",
    ]

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            ForEach(0..<MockChat.lines.count, id: \.self) { index in
                MockBubble(text: MockChat.lines[index], mine: index % 3 == 2, dark: dark)
            }
        }
        .padding(10)
        .fixedSize(horizontal: false, vertical: true)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(dark ? Color(red: 0.118, green: 0.122, blue: 0.133) : Color.white)
        .clipped()
    }
}

private struct MockBubble: View {
    let text: String
    let mine: Bool
    let dark: Bool

    var body: some View {
        HStack(spacing: 0) {
            if mine { Spacer(minLength: 80) }
            Text(text)
                .font(.system(size: 13))
                .foregroundColor(dark ? Color(white: 0.91) : Color(white: 0.11))
                .padding(.horizontal, 11)
                .padding(.vertical, 7)
                .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(fill))
            if !mine { Spacer(minLength: 80) }
        }
    }

    private var fill: Color {
        if mine { return dark ? Color(red: 0.114, green: 0.306, blue: 0.537) : Color(red: 0.851, green: 0.925, blue: 1) }
        return dark ? Color(red: 0.173, green: 0.18, blue: 0.2) : Color(red: 0.933, green: 0.941, blue: 0.953)
    }
}
