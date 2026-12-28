import AppKit
import ApplicationServices
import Carbon.HIToolbox

/// The text taken from the chat app in front: a selection, or the whole message in its box.
struct ChatCapture {
    enum Origin { case selection, box }

    let pid: pid_t
    let appName: String
    /// The focused element it came from, when the app shows its text to Accessibility.
    let element: AXUIElement?
    var text: String
    var origin: Origin
    /// Read through Accessibility (so it can be read again to check it); false when copied with ⌘C.
    let readable: Bool
    /// The whole box of a chat app that hides it, taken with ⌘A ⌘C: checked and written the same way.
    var keyed = false
    /// The window it came from, for `keyed`.
    var window: AXUIElement?

    var canReplace: Bool { keyed || (readable && element != nil) }
}

enum ReplaceResult {
    /// In the box, and read back the same.
    case replaced
    /// Pasted, but the box could not be read back.
    case unverified
    /// The box no longer holds what was translated (edited or sent meanwhile).
    case changed
    /// Another app, window or box is in front now.
    case focusChanged
}

/// Reads and writes the chat app's text the way a person would, in an app or on a web page: Accessibility to read it
/// where the app allows, ⌘C to copy a selection where it does not, ⌘A ⌘V to put a translation in its box. Never sends.
@MainActor
enum ChatBox {
    /// Whether MSTrans may act now: the owner's approval. (`WebCheck`, on GitHub's Mac, asks nobody.)
    static var permitted: () -> Bool = { !Access.shared.configured || Access.shared.active }
    /// What the last captures met, for `WebCheck`'s report: roles and lengths, never words.
    static var trace: [String] = []
    /// `WebCheck` only: the app in front told as a chat app that keeps its box to itself (WeChat).
    static var blind = false
    /// The clipboard as it was when the app in front came there, or as MSTrans left it: newer is what the user copied since.
    private static var seenClipboard = NSPasteboard.general.changeCount

    static func clipboardSeen() { seenClipboard = NSPasteboard.general.changeCount }
    static var clipboardIsNew: Bool { NSPasteboard.general.changeCount != seenClipboard }

    static var trusted: Bool { AXIsProcessTrusted() }

    /// macOS's own question ("MSTrans would like to control this computer using accessibility features").
    static func askForTrust() {
        let key = kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String
        _ = AXIsProcessTrustedWithOptions([key: true] as CFDictionary)
    }

    static func openAccessibilitySettings() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility") {
            NSWorkspace.shared.open(url)
        }
    }

    /// Apps built on Electron (Zalo) show their text to Accessibility only when asked.
    static func wakeAccessibility(of app: NSRunningApplication) {
        guard trusted, app.processIdentifier != getpid() else { return }
        let element = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(element, 0.5)
        AXUIElementSetAttributeValue(element, "AXManualAccessibility" as CFString, kCFBooleanTrue)
    }

    // MARK: Reading

    /// Đọc tin: the text selected in the app in front.
    static func captureSelection(isCurrent: () -> Bool = { true }) async -> ChatCapture? {
        guard !Task.isCancelled, isCurrent() else { return nil }
        guard let app = frontApp() else { return nil }
        let pid = app.processIdentifier
        let element = focusedElement(pid: pid)
        if let element, isSecret(element) { return nil }
        if let element, let selected = string(element, kAXSelectedTextAttribute), !selected.isBlank {
            return ChatCapture(pid: pid, appName: app.localizedName ?? "", element: element, text: selected, origin: .selection, readable: true)
        }
        // A web page tells Accessibility nothing of what is selected on it, and Safari not even that it has the focus: ⌘C does.
        var copied = await copySelection(pid: pid, isCurrent: isCurrent)?.text
        // A chat app may not let part of a message be selected, only copied whole from its menu.
        if copied?.isBlank ?? true, chatApp(app) != nil, isCurrent() { copied = copiedByHand() }
        guard let copied, !copied.isBlank else { return nil }
        return ChatCapture(pid: pid, appName: app.localizedName ?? "", element: element, text: copied, origin: .selection, readable: false)
    }

    /// What the user copied since the chat app came to the front (a password from another app is older than that).
    private static func copiedByHand() -> String? {
        let pasteboard = NSPasteboard.general
        guard clipboardIsNew,
              !(pasteboard.types ?? []).contains(NSPasteboard.PasteboardType("org.nspasteboard.ConcealedType")) else { return nil }
        return pasteboard.string(forType: .string)
    }

    private static func chatApp(_ app: NSRunningApplication) -> ChatApp? { blind ? .weChat : ChatApp(bundle: app.bundleIdentifier) }

    /// Soạn tin: the selection if there is one, else the whole message in the chat box being written in.
    static func captureDraft(isCurrent: () -> Bool = { true }) async -> ChatCapture? {
        guard !Task.isCancelled, isCurrent() else { return nil }
        guard let app = frontApp() else { return nil }
        let pid = app.processIdentifier
        let chat = chatApp(app)
        let element = blind ? nil : await focusedBox(pid: pid, patience: chat?.patience ?? 1.5, isCurrent: isCurrent)
        guard !Task.isCancelled, isCurrent() else { return nil }
        if let element {
            if isSecret(element) { return nil }
            if let selected = string(element, kAXSelectedTextAttribute), !selected.isBlank {
                // Selected in what cannot be written in (a message on a page): translated, never pasted over.
                return ChatCapture(pid: pid, appName: app.localizedName ?? "", element: element, text: selected, origin: .selection,
                                   readable: isTextBox(element))
            }
            if isTextBox(element), let value = boxText(element), !value.isBlank {
                return ChatCapture(pid: pid, appName: app.localizedName ?? "", element: element, text: value, origin: .box, readable: true)
            }
        }
        // An app that hides its text from Accessibility: what the user selected, copied.
        if let copied = await copySelection(pid: pid, limit: chat == nil ? 1 : 0.6, isCurrent: isCurrent)?.text, !copied.isBlank {
            return ChatCapture(pid: pid, appName: app.localizedName ?? "", element: element, text: copied, origin: .selection, readable: false)
        }
        // Then the whole box, in the chat apps only: elsewhere ⌘A would take (and translate) the page or the document.
        guard let chat, chat.mayUseKeys(focusedRole: element.flatMap { string($0, kAXRoleAttribute) }) else { return nil }
        var window = focusedWindow(pid: pid)
        for _ in 0..<4 where window == nil {
            try? await Task.sleep(nanoseconds: 80_000_000)
            window = focusedWindow(pid: pid)
        }
        let draft = await copyBox(pid: pid, isCurrent: isCurrent)
        if isCurrent(), permitted(), frontApp()?.processIdentifier == pid { press(kVK_RightArrow, []) }
        guard let draft, !draft.text.isBlank, !draft.text.isTooTallForDraft else { return nil }
        // A picture among the words would be lost with ⌘V: translated, not put back.
        return ChatCapture(pid: pid, appName: app.localizedName ?? "", element: nil, text: draft.text, origin: draft.mixed ? .selection : .box,
                           readable: false, keyed: !draft.mixed, window: window)
    }

    /// ⌘A ⌘C in a chat app's box. The box stays selected: the caller pastes over it or moves the caret to its end.
    private static func copyBox(pid: pid_t, isCurrent: () -> Bool) async -> Copied? {
        await waitForKeysUp()
        guard !Task.isCancelled, isCurrent(), permitted(), NSWorkspace.shared.frontmostApplication?.processIdentifier == pid else { return nil }
        if let element = focusedElement(pid: pid), isSecret(element) { return nil }
        press(kVK_ANSI_A)
        try? await Task.sleep(nanoseconds: 80_000_000)
        return await copySelection(pid: pid, isCurrent: isCurrent)
    }

    /// The element being written in. A browser builds what a page shows other apps only once one asks, and answers
    /// "nothing" or its own window until then: asked, then waited for, at most about a second and a half.
    private static func focusedBox(pid: pid_t, patience: TimeInterval, isCurrent: () -> Bool) async -> AXUIElement? {
        let app = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(app, 0.8)
        // What makes Chrome start (Chromium's chrome_browser_application_mac.mm).
        _ = string(app, kAXRoleAttribute)
        var element = focusedElement(pid: pid)
        let deadline = Date().addingTimeInterval(patience)
        var settled = 0
        while Date() < deadline {
            let role = element.flatMap { string($0, kAXRoleAttribute) } ?? "none"
            note("focused: \(role)")
            if let element, isSecret(element) || isTextBox(element) { return element }
            // The page itself, five times: it is built, and nothing on it is being written in.
            settled = role == "AXWebArea" ? settled + 1 : 0
            if settled >= 5 { return element }
            // Not a browser: what it says at first is what it is.
            if !["none", "AXWebArea", kAXWindowRole, kAXGroupRole, kAXScrollAreaRole, kAXUnknownRole].contains(role) { return element }
            if let window = attribute(app, kAXFocusedWindowAttribute), CFGetTypeID(window) == AXUIElementGetTypeID() {
                var budget = 120
                ask(window as! AXUIElement, depth: 12, budget: &budget)
            }
            try? await Task.sleep(nanoseconds: 120_000_000)
            guard !Task.isCancelled, isCurrent(), frontApp()?.processIdentifier == pid else { return nil }
            element = focusedElement(pid: pid)
        }
        return element
    }

    /// Asks an element and what it holds for their roles, as any reader of the page does: the page starts answering.
    private static func ask(_ element: AXUIElement, depth: Int, budget: inout Int) {
        guard depth > 0, budget > 0 else { return }
        budget -= 1
        // The page is there; what is in it is not needed.
        if string(element, kAXRoleAttribute) == "AXWebArea" { return }
        guard let children = attribute(element, kAXChildrenAttribute) as? [AXUIElement] else { return }
        for child in children { ask(child, depth: depth - 1, budget: &budget) }
    }

    /// The box can still take the translation: same app, same box, same text as when it was read.
    static func stillThere(_ capture: ChatCapture) -> ReplaceResult? {
        guard capture.canReplace else { return .focusChanged }
        guard let app = NSWorkspace.shared.frontmostApplication, app.processIdentifier == capture.pid else { return .focusChanged }
        guard let element = capture.element else { return .focusChanged }
        guard let now = focusedElement(pid: capture.pid), CFEqual(now, element) else { return .focusChanged }
        switch capture.origin {
        case .box:
            guard let value = boxText(element), value.sameWords(as: capture.text) else { return .changed }
        case .selection:
            guard let selected = string(element, kAXSelectedTextAttribute), selected.sameWords(as: capture.text) else { return .changed }
        }
        return nil
    }

    /// `stillThere`, asked again for a moment before it is taken as a refusal: Safari's first answers about a page may come
    /// late or not at all. What it lets through was true just then.
    private static func refusal(_ capture: ChatCapture, _ allowed: () -> Bool) async -> ReplaceResult? {
        var last: ReplaceResult?
        for attempt in 0..<6 {
            if attempt > 0 { try? await Task.sleep(nanoseconds: 80_000_000) }
            guard allowed() else { return .focusChanged }
            last = stillThere(capture)
            if last == nil { return nil }
            note("refused: \(last!), box \(capture.element.flatMap(boxText)?.count ?? -1) of \(capture.text.count)")
            guard NSWorkspace.shared.frontmostApplication?.processIdentifier == capture.pid else { return last }
        }
        return last
    }

    // MARK: Writing

    /// Puts `text` where `capture` was: over the selection, or in place of the whole box. The pasteboard
    /// keeps `text` afterwards (as after Sao chép), so ⌘V pastes it again if the app lost it.
    static func replace(_ capture: ChatCapture, with text: String, isCurrent: () -> Bool = { true }) async -> ReplaceResult {
        func allowed() -> Bool { !Task.isCancelled && isCurrent() && permitted() }
        guard allowed() else { return .focusChanged }
        if capture.keyed { return await replaceByKeys(capture, with: text, allowed) }
        if let refused = await refusal(capture, allowed) { return refused }
        await waitForKeysUp()
        guard allowed() else { return .focusChanged }
        if let refused = await refusal(capture, allowed) { return refused }
        var written = text
        if capture.origin == .box {
            press(kVK_ANSI_A)
            guard let selected = await allSelected(capture, allowed) else {
                // The caret back at the end, as when the user was writing: nothing was changed.
                if allowed(), stillThere(capture) == nil { press(kVK_RightArrow, []) }
                return allowed() ? (stillThere(capture) ?? .changed) : .focusChanged
            }
            if capture.text.doublesLineBreaks(of: selected) { written = text.replacingOccurrences(of: "\n\n", with: "\n") }
        }
        copy(written)
        let translationChange = NSPasteboard.general.changeCount
        guard allowed() else { return .focusChanged }
        if let refused = await refusal(capture, allowed) { return refused }
        guard NSPasteboard.general.changeCount == translationChange else { return .changed }
        press(kVK_ANSI_V)
        guard capture.readable, let element = capture.element else { return .unverified }
        for _ in 0..<30 {
            try? await Task.sleep(nanoseconds: 60_000_000)
            let now = boxText(element) ?? ""
            if capture.origin == .box ? now.sameWords(as: written) : now.words.contains(written.words) { return .replaced }
        }
        note("not read back: \(boxText(element)?.count ?? -1) of \(written.count)")
        return .unverified
    }

    /// The box of a chat app that hides it: ⌘A ⌘C says it still holds the message, ⌘V goes over it, ⌘A ⌘C says it holds the
    /// translation. The user still typing, another window or another conversation's words in the box: nothing is pasted.
    private static func replaceByKeys(_ capture: ChatCapture, with text: String, _ allowed: () -> Bool) async -> ReplaceResult {
        func front() -> Bool { allowed() && NSWorkspace.shared.frontmostApplication?.processIdentifier == capture.pid }
        /// The same window, asked again for a moment: an app busy with its page answers late or not at all.
        func here() async -> Bool {
            for attempt in 0..<6 {
                if attempt > 0 { try? await Task.sleep(nanoseconds: 80_000_000) }
                guard front() else { return false }
                guard let window = capture.window else { return true }
                if let now = focusedWindow(pid: capture.pid), CFEqual(now, window) { return true }
            }
            note("by keys: another window, or none told")
            return false
        }
        let quiet = await waitForQuiet()
        guard await here() else { return .focusChanged }
        guard quiet else { return .changed }
        let held = await copyBox(pid: capture.pid, isCurrent: front)
        guard await here() else { return .focusChanged }
        guard let held, !held.mixed, held.text.sameWords(as: capture.text) else {
            note("by keys: \(held?.text.count ?? -1) of \(capture.text.count)")
            press(kVK_RightArrow, [])
            return .changed
        }
        copy(text)
        press(kVK_ANSI_V)
        try? await Task.sleep(nanoseconds: 350_000_000)
        guard await here() else { return .unverified }
        let now = await copyBox(pid: capture.pid, isCurrent: front)
        if await here() { press(kVK_RightArrow, []) }
        guard let now else { return .unverified }
        if now.text.sameWords(as: text) { return .replaced }
        note("by keys, pasted: \(now.text.count) of \(text.count)")
        // ⌘V went nowhere: the words were not in a box.
        return now.text.sameWords(as: capture.text) ? .focusChanged : .unverified
    }

    /// After ⌘A: what is selected, once it is the whole box and nothing but it; else nil. A browser says so a moment later
    /// than an app; where the box does not say what is selected, ⌘C does.
    private static func allSelected(_ capture: ChatCapture, _ allowed: () -> Bool) async -> String? {
        guard let element = capture.element else { return nil }
        var seen: String?
        var repeated = 0
        for _ in 0..<12 {
            try? await Task.sleep(nanoseconds: 60_000_000)
            guard allowed() else { return nil }
            guard stillThere(capture) == nil else { continue }
            let now = string(element, kAXSelectedTextAttribute)
            if let now, now.sameWords(as: capture.text) { return now }
            // The same again and again, and not the whole box: Safari cuts the end off an editor's paragraphs.
            repeated = now == seen && !(now?.isBlank ?? true) ? repeated + 1 : 0
            seen = now
            if repeated >= 2 { break }
        }
        note("selected after ⌘A: \(seen.map { String($0.count) } ?? "untold") of \(capture.text.count), its start: \(seen.map { capture.text.words.hasPrefix($0.words) } ?? false)")
        guard stillThere(capture) == nil, let copied = await copySelection(pid: capture.pid, isCurrent: allowed)?.text else { return nil }
        note("copied after ⌘A: \(copied.count)")
        return copied.sameWords(as: capture.text) ? copied : nil
    }

    static func copy(_ text: String) {
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        pasteboard.setString(text, forType: .string)
        clipboardSeen()
    }

    // MARK: Accessibility

    private static func frontApp() -> NSRunningApplication? {
        guard let app = NSWorkspace.shared.frontmostApplication, app.processIdentifier != getpid() else { return nil }
        return app
    }

    static func focusedElement(pid: pid_t) -> AXUIElement? {
        let app = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(app, 0.8)
        guard let value = attribute(app, kAXFocusedUIElementAttribute), CFGetTypeID(value) == AXUIElementGetTypeID() else {
            return nil
        }
        let element = value as! AXUIElement
        AXUIElementSetMessagingTimeout(element, 0.8)
        return element
    }

    private static func attribute(_ element: AXUIElement, _ name: String) -> CFTypeRef? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, name as CFString, &value) == .success else { return nil }
        return value
    }

    private static func string(_ element: AXUIElement, _ name: String) -> String? {
        attribute(element, name) as? String
    }

    /// A password box: never read, never copied from, never written in.
    private static func isSecret(_ element: AXUIElement) -> Bool {
        string(element, kAXSubroleAttribute) == kAXSecureTextFieldSubrole
    }

    private static func note(_ line: String) {
        guard WebCheck.arguments != nil else { return }
        trace.append(line)
    }

    /// A box text is typed in (not a password box).
    private static func isTextBox(_ element: AXUIElement) -> Bool {
        if isSecret(element) { return false }
        let role = string(element, kAXRoleAttribute) ?? ""
        if role == kAXTextAreaRole || role == kAXTextFieldRole || role == kAXComboBoxRole { return true }
        var settable: DarwinBoolean = false
        return AXUIElementIsAttributeSettable(element, kAXValueAttribute as CFString, &settable) == .success && settable.boolValue
    }

    /// The box's text; an empty box showing its hint ("Nhập tin nhắn…") is empty.
    private static func boxText(_ element: AXUIElement) -> String? {
        guard let value = string(element, kAXValueAttribute) else { return nil }
        if let hint = string(element, "AXPlaceholderValue"), !hint.isEmpty, value == hint { return "" }
        return value
    }

    // MARK: Keys

    /// The shortcut's ⌃⌥ may still be held: a ⌘C sent now would arrive as ⌃⌥⌘C.
    static func waitForKeysUp() async {
        let deadline = Date().addingTimeInterval(1)
        while !Task.isCancelled {
            let flags = CGEventSource.flagsState(.combinedSessionState)
            if flags.intersection([.maskCommand, .maskControl, .maskAlternate, .maskShift]).isEmpty { return }
            guard Date() < deadline else { return note("keys still held: \(flags.rawValue)") }
            try? await Task.sleep(nanoseconds: 20_000_000)
        }
    }

    /// No key pressed for a moment: what the user is typing must not land on a box selected with ⌘A. False: still typing.
    private static func waitForQuiet() async -> Bool {
        let deadline = Date().addingTimeInterval(1.5)
        while !Task.isCancelled, Date() < deadline {
            if CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType: .keyDown) > 0.35 { return true }
            try? await Task.sleep(nanoseconds: 40_000_000)
        }
        return false
    }

    /// A key as typed, with ⌘ unless told otherwise. ⌘ itself goes down and up as under a finger: without its release
    /// macOS goes on taking it as held, and the next `waitForKeysUp` waits for nothing.
    private static func press(_ key: Int, _ flags: CGEventFlags = .maskCommand) {
        let source = CGEventSource(stateID: .hidSystemState)
        func post(_ key: Int, _ down: Bool, _ flags: CGEventFlags) {
            guard let event = CGEvent(keyboardEventSource: source, virtualKey: CGKeyCode(key), keyDown: down) else { return }
            event.flags = flags
            event.post(tap: .cghidEventTap)
        }
        let command = flags.contains(.maskCommand)
        if command { post(kVK_Command, true, flags) }
        post(key, true, flags)
        post(key, false, flags)
        if command { post(kVK_Command, false, []) }
    }

    /// What ⌘C put on the clipboard; `mixed`: with a picture or a file.
    private struct Copied {
        let text: String
        let mixed: Bool
    }

    /// ⌘C, then what it copied; the pasteboard is given back as it was. Only the same app and window must stay in front:
    /// a browser may not say which element has the focus, or say it only from the second question on.
    private static func copySelection(pid: pid_t, limit: TimeInterval = 1, isCurrent: () -> Bool) async -> Copied? {
        let window = focusedWindow(pid: pid)
        func current() -> Bool {
            guard !Task.isCancelled, isCurrent(), permitted(), NSWorkspace.shared.frontmostApplication?.processIdentifier == pid else { return false }
            guard let window, let now = focusedWindow(pid: pid) else { return true }
            return CFEqual(window, now)
        }
        guard current() else { return nil }
        if let element = focusedElement(pid: pid), isSecret(element) { return nil }
        await waitForKeysUp()
        guard current() else { return nil }
        let pasteboard = NSPasteboard.general
        let saved = PasteboardSnapshot.take()
        let before = pasteboard.changeCount
        press(kVK_ANSI_C)
        let deadline = Date().addingTimeInterval(limit)
        while Date() < deadline {
            try? await Task.sleep(nanoseconds: 25_000_000)
            guard pasteboard.changeCount != before else {
                guard current() else {
                    giveBackLater(saved, before)
                    return nil
                }
                continue
            }
            // Some apps write in several steps: what is there once it stays the same.
            var count = pasteboard.changeCount
            for _ in 0..<8 {
                try? await Task.sleep(nanoseconds: 40_000_000)
                if pasteboard.changeCount == count { break }
                count = pasteboard.changeCount
            }
            let text = pasteboard.string(forType: .string)
            let mixed = !Set(pasteboard.types ?? []).isDisjoint(with: [.tiff, .png, .fileURL])
            saved.restore()
            return current() ? text.map { Copied(text: $0, mixed: mixed) } : nil
        }
        note("⌘C copied nothing")
        return nil
    }

    /// ⌘C was pressed and the user moved on before it answered: what still comes in a moment is not theirs. Not after a
    /// ⌘C that found nothing: the user may then copy by hand, and that copy is theirs.
    private static func giveBackLater(_ saved: PasteboardSnapshot, _ before: Int) {
        Task { @MainActor in
            for _ in 0..<12 {
                try? await Task.sleep(nanoseconds: 25_000_000)
                if NSPasteboard.general.changeCount != before { return saved.restore() }
            }
        }
    }

    private static func focusedWindow(pid: pid_t) -> AXUIElement? {
        let app = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(app, 0.8)
        guard let window = attribute(app, kAXFocusedWindowAttribute), CFGetTypeID(window) == AXUIElementGetTypeID() else { return nil }
        return (window as! AXUIElement)
    }
}

/// Everything on the pasteboard (text, pictures, files), to put back after a ⌘C made to read a selection.
struct PasteboardSnapshot {
    let items: [[NSPasteboard.PasteboardType: Data]]
    /// Copied by the user since the app in front came there: still so once given back.
    let isNew: Bool

    @MainActor
    static func take() -> PasteboardSnapshot {
        let items = (NSPasteboard.general.pasteboardItems ?? []).map { item -> [NSPasteboard.PasteboardType: Data] in
            var data: [NSPasteboard.PasteboardType: Data] = [:]
            for type in item.types {
                if let value = item.data(forType: type) { data[type] = value }
            }
            return data
        }
        return PasteboardSnapshot(items: items, isNew: ChatBox.clipboardIsNew)
    }

    @MainActor
    func restore() {
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        let restored = items.filter { !$0.isEmpty }.map { entry -> NSPasteboardItem in
            let item = NSPasteboardItem()
            for (type, data) in entry { item.setData(data, forType: type) }
            return item
        }
        if !restored.isEmpty { pasteboard.writeObjects(restored) }
        if !isNew { ChatBox.clipboardSeen() }
    }
}

extension String {
    var isBlank: Bool { trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }

    /// For telling whether a box still holds a text: only what is written, without spacing, line ends or the invisible
    /// marks web editors keep in an empty line. A page tells one message with one line break in its box, two when copied.
    var words: String {
        let invisible: Set<Unicode.Scalar> = ["\u{200B}", "\u{2060}", "\u{FEFF}"]
        var kept = String.UnicodeScalarView()
        for scalar in precomposedStringWithCanonicalMapping.unicodeScalars
        where !CharacterSet.whitespacesAndNewlines.contains(scalar) && !invisible.contains(scalar) { kept.append(scalar) }
        return String(kept)
    }

    func sameWords(as other: String) -> Bool { words == other.words }
}
