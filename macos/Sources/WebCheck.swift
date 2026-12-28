import AppKit
import ApplicationServices
import Carbon.HIToolbox

/// `MSTrans --web-check <address of Tests/Web/page.html> <browser>`: the two shortcuts pressed on a real page in a real
/// browser, on GitHub's Mac. The app as the user runs it (shortcuts, popup, clipboard, chat box); only OpenAI is a
/// stand-in, and nothing is asked of the owner's server. What the page holds is read from its window's title, which the
/// page writes itself, so the app's own reading is not what proves it.
@MainActor
enum WebCheck {
    /// Only on GitHub's machines (they set CI): it changes the settings of whoever runs it.
    static var arguments: (address: String, browser: String)? {
        let all = CommandLine.arguments
        guard ProcessInfo.processInfo.environment["CI"] == "true", let index = all.firstIndex(of: "--web-check"), index + 2 < all.count else { return nil }
        return (all[index + 1], all[index + 2])
    }

    private static let kept = "Chữ chủ máy đã chép trước đó"
    private static let message = "你好，这批货下周三可以到港吗？"
    private static let line = "Bên em gửi báo giá chiều nay nhé."
    private static let lines = "Bên em gửi báo giá chiều nay nhé.\nGiá 2.500 USD một tấn."

    private static var passed = 0
    private static var failed = 0
    private static var sent: [String] = []
    private static var delay: UInt64 = 200_000_000
    private static var address = ""
    private static var browser = ""
    private static var opened = 0
    /// What the user does while the translation is being made.
    private static var meanwhile: (@MainActor () -> Void)?

    static func prepare() {
        ChatBox.permitted = { true }
        Translate.standIn = { source, _ in
            sent.append(source)
            let act = meanwhile
            meanwhile = nil
            try? await Task.sleep(nanoseconds: delay)
            if let act {
                act()
                try? await Task.sleep(nanoseconds: 600_000_000)
            }
            return translated(source)
        }
    }

    private static func translated(_ text: String) -> String {
        text.components(separatedBy: "\n").map { $0.isEmpty ? "" : "OK " + $0 }.joined(separator: "\n")
    }

    static func run() async -> Never {
        guard let arguments else { exit(2) }
        (address, browser) = arguments
        setvbuf(stdout, nil, _IONBF, 0)
        SharedStore.targetCode = "en"
        SharedStore.clearIncomingCache()
        print("== \(browser), MSTrans \(MacInfo.version), trusted=\(AXIsProcessTrusted())")
        let popup = Translate.shared.popup.model

        // The very first press after the browser started: nothing has asked it for its text before.
        await page("message", launch: true)
        await press(.read)
        check("Đọc tin: the text selected on the page", popup.text == translated(message), popup)
        check("Đọc tin: the clipboard is given back", NSPasteboard.general.string(forType: .string) == kept, popup)

        await page("message")
        var before = held()
        await press(.write)
        check("Soạn tin on the page's own text: translated, the page left alone", popup.text == translated(message) && held() == before, popup)

        for (part, original) in [("textarea", lines), ("edit", lines), ("messenger", lines), ("plainedit", line), ("input", line)] {
            await page(part)
            before = held()
            await press(.write)
            await settle { held()[part] == translated(original) }
            var expected = before
            expected[part] = translated(original)
            check("Soạn tin in \(part): replaced, the other boxes untouched, nothing sent", held() == expected && enters() == "0", popup)
            check("Soạn tin in \(part): known to be there", popup.outcome == .replaced, popup)
            guard part == "textarea" || part == "edit" || part == "messenger" else { continue }
            await undo(part, before, popup)
        }

        for part in ["empty", "password"] {
            await page(part)
            before = held()
            let count = sent.count
            await press(.write)
            check("Soạn tin in \(part): nothing read, nothing sent to OpenAI, nothing written", held() == before && sent.count == count, popup)
        }

        // A chat app that tells Accessibility nothing of its box (WeChat): by the keys alone, on the same page.
        ChatBox.blind = true
        for part in ["textarea", "messenger"] {
            await page(part)
            before = held()
            await press(.write)
            // Copied from an editor of paragraphs, the message has an empty line between its two.
            func replaced() -> Bool { (held()[part] ?? "").sameWords(as: translated(sent.last ?? "")) }
            await settle(3, replaced)
            var others = held()
            others[part] = before[part]
            check("By keys in \(part): replaced, the other boxes untouched, nothing sent",
                  replaced() && (sent.last ?? "").sameWords(as: lines) && others == before && enters() == "0", popup)
            check("By keys in \(part): known to be there", popup.outcome == .replaced, popup)
            await undo(part, before, popup)
        }
        for part in ["empty", "password"] {
            await page(part)
            before = held()
            let count = sent.count
            await press(.write)
            check("By keys in \(part): nothing read, nothing sent to OpenAI, nothing written", held() == before && sent.count == count, popup)
        }
        await page("textarea")
        before = held()
        meanwhile = previousBox
        await press(.write)
        check("By keys, then another box: neither is changed", elsewhere() && held() == before && popup.outcome != .replaced, popup)
        // A message copied from its menu, where the app does not let it be selected; not what was copied before that.
        await page("empty")
        var count = sent.count
        await press(.read)
        check("Đọc tin, nothing selected or copied in the app: nothing translated", sent.count == count && popup.text.isEmpty, popup)
        SharedStore.clearIncomingCache()
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(message, forType: .string)
        count = sent.count
        await press(.read)
        check("Đọc tin: the message copied in the app", popup.text == translated(message) && sent.count == count + 1, popup)
        ChatBox.blind = false

        // The user goes to another box while the translation is being made.
        await page("textarea")
        before = held()
        meanwhile = previousBox
        await press(.write)
        check("Soạn tin, then another box: neither is changed", elsewhere() && held() == before && popup.outcome != .replaced, popup)

        check("Never pressed Enter", enters() == "0", popup)
        print("\(browser): \(passed) passed, \(failed) failed")
        exit(failed == 0 ? 0 : 1)
    }

    private static func undo(_ part: String, _ before: [String: String], _ popup: PopupModel) async {
        let started = Date()
        popup.undo()
        await settle(5) { !popup.busy }
        await settle { held() == before }
        print("     Hoàn tác: \(Int(Date().timeIntervalSince(started) * 1000)) ms · \(popup.heading) \(popup.status)")
        check("Hoàn tác in \(part): the user's own words are back", held() == before, popup)
    }

    private static func check(_ name: String, _ ok: Bool, _ popup: PopupModel) {
        if ok { passed += 1 } else { failed += 1 }
        print((ok ? "PASS " : "FAIL ") + browser + ": " + name)
        guard !ok else { return }
        print("     popup: \(popup.heading) | \(popup.text) | \(popup.status) | \(popup.outcome.map { "\($0)" } ?? "-")")
        print("     page: \(title())")
        print("     sent: \(sent.last ?? "nothing"); front: \(NSWorkspace.shared.frontmostApplication?.localizedName ?? "?")")
        for line in ChatBox.trace.suffix(12) { print("     \(line)") }
    }

    // MARK: The browser

    private static func page(_ part: String, launch: Bool = false) async {
        opened += 1
        let url = "\(address)?part=\(part)&n=\(opened)"
        let mark = "⟦\(part)#\(opened)@"
        let profile = NSTemporaryDirectory() + "web-check-\(browser.filter(\.isLetter))"
        var arguments = ["-a", browser, url]
        if launch, browser != "Safari" {
            // A clean profile, and no question about the Mac's Keychain.
            arguments = ["--no-first-run", "--no-default-browser-check", "--use-mock-keychain", "--user-data-dir=\(profile)", url]
        }
        let open = Process()
        let program = "/Applications/\(browser).app/Contents/MacOS/\(browser)"
        open.executableURL = URL(fileURLWithPath: launch && browser != "Safari" ? program : "/usr/bin/open")
        open.arguments = arguments
        open.standardOutput = FileHandle.nullDevice
        open.standardError = FileHandle.nullDevice
        do { try open.run() } catch { print("     cannot start \(browser): \(error.localizedDescription)") }
        await settle(30) {
            running()?.activate(options: [.activateIgnoringOtherApps])
            return NSWorkspace.shared.frontmostApplication?.localizedName == browser && title().contains(mark)
        }
        // The page focuses its box just before it writes its title.
        try? await Task.sleep(nanoseconds: 700_000_000)
        if !title().contains(mark) { print("     (\(part): the page did not come up: \(title()))") }
        Translate.shared.cancel()
        Translate.shared.popup.model.reset()
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(kept, forType: .string)
        ChatBox.clipboardSeen()
        ChatBox.trace = []
    }

    private static func running() -> NSRunningApplication? { NSWorkspace.shared.runningApplications.first { $0.localizedName == browser } }

    /// ⟦part#page@box with the focus|Enter keys|box=text¦…⟧ in the window's title.
    private static func title() -> String {
        guard let pid = running()?.processIdentifier else { return "" }
        let app = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(app, 1)
        var window: CFTypeRef?
        guard AXUIElementCopyAttributeValue(app, kAXFocusedWindowAttribute as CFString, &window) == .success, let window,
              CFGetTypeID(window) == AXUIElementGetTypeID() else { return "" }
        var title: CFTypeRef?
        AXUIElementCopyAttributeValue(window as! AXUIElement, kAXTitleAttribute as CFString, &title)
        return title as? String ?? ""
    }

    private static func fields() -> [String] {
        let text = title()
        guard let start = text.firstIndex(of: "⟦"), let end = text.lastIndex(of: "⟧"), start < end else { return [] }
        return text[text.index(after: start)..<end].split(separator: "|", maxSplits: 2, omittingEmptySubsequences: false).map(String.init)
    }

    private static func elsewhere() -> Bool { fields().first?.hasSuffix("@input") ?? false }

    private static func enters() -> String { fields().dropFirst().first ?? "?" }

    private static func held() -> [String: String] {
        var boxes: [String: String] = [:]
        for box in (fields().last ?? "").split(separator: "¦") {
            let pair = box.split(separator: "=", maxSplits: 1, omittingEmptySubsequences: false).map(String.init)
            if pair.count == 2 { boxes[pair[0]] = pair[1].replacingOccurrences(of: "⏎", with: "\n") }
        }
        return boxes
    }

    // MARK: The keyboard

    private static let source = CGEventSource(stateID: .hidSystemState)

    private static func post(_ key: Int, _ down: Bool, _ flags: CGEventFlags) {
        let event = CGEvent(keyboardEventSource: source, virtualKey: CGKeyCode(key), keyDown: down)
        event?.flags = flags
        event?.post(tap: .cghidEventTap)
    }

    /// ⇧⇥: from the page's textarea to the box before it.
    private static func previousBox() {
        post(kVK_Shift, true, .maskShift)
        post(kVK_Tab, true, .maskShift)
        post(kVK_Tab, false, .maskShift)
        post(kVK_Shift, false, [])
    }

    /// The shortcut as fingers press it, then until the popup has its answer.
    private static func press(_ slot: HotKeys.Slot) async {
        let keys = HotKeys.shared.shortcut(slot)
        let popup = Translate.shared.popup.model
        // Nothing left of the answer before.
        popup.reset()
        let started = Date()
        post(kVK_Control, true, .maskControl)
        post(kVK_Option, true, [.maskControl, .maskAlternate])
        post(Int(keys.keyCode), true, [.maskControl, .maskAlternate])
        post(Int(keys.keyCode), false, [.maskControl, .maskAlternate])
        try? await Task.sleep(nanoseconds: 120_000_000)
        post(kVK_Option, false, .maskControl)
        post(kVK_Control, false, [])
        await settle(10) { !popup.busy && !popup.status.hasPrefix("Đang") && !(popup.status.isEmpty && popup.text.isEmpty) }
        print("     \(HotKeys.shared.shortcut(slot).label): \(Int(Date().timeIntervalSince(started) * 1000)) ms · \(popup.outcome.map { "\($0)" } ?? "-") \(popup.status)")
    }

    private static func settle(_ seconds: Double = 3, _ done: () -> Bool) async {
        let deadline = Date().addingTimeInterval(seconds)
        while !done(), Date() < deadline { try? await Task.sleep(nanoseconds: 60_000_000) }
    }
}
