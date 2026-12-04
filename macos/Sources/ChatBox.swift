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
    let text: String
    let origin: Origin
    /// Read through Accessibility (so it can be read again to check it); false when copied with ⌘C.
    let readable: Bool

    var canReplace: Bool { readable && element != nil }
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

/// Reads and writes the chat app's text the way a person would: Accessibility to read it where the app
/// allows, ⌘C to copy a selection where it does not, ⌘A ⌘V to put a translation in its box. Never sends.
@MainActor
enum ChatBox {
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

    /// Apps built on Electron (Zalo, Messenger…) show their text to Accessibility only when asked.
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
        if let element, let selected = string(element, kAXSelectedTextAttribute), !selected.isBlank {
            return ChatCapture(pid: pid, appName: app.localizedName ?? "", element: element, text: selected, origin: .selection, readable: true)
        }
        guard let copied = await copySelection(pid: pid, element: element, isCurrent: isCurrent), !copied.isBlank else { return nil }
        return ChatCapture(pid: pid, appName: app.localizedName ?? "", element: element, text: copied, origin: .selection, readable: false)
    }

    /// Soạn tin: the selection if there is one, else the whole message in the chat box being written in.
    static func captureDraft(isCurrent: () -> Bool = { true }) async -> ChatCapture? {
        guard !Task.isCancelled, isCurrent() else { return nil }
        guard let app = frontApp() else { return nil }
        let pid = app.processIdentifier
        let element = focusedElement(pid: pid)
        if let element {
            if let selected = string(element, kAXSelectedTextAttribute), !selected.isBlank {
                return ChatCapture(pid: pid, appName: app.localizedName ?? "", element: element, text: selected, origin: .selection, readable: true)
            }
            if isTextBox(element), let value = boxText(element), !value.isBlank {
                return ChatCapture(pid: pid, appName: app.localizedName ?? "", element: element, text: value, origin: .box, readable: true)
            }
        }
        // An app that hides its text from Accessibility: only what the user selected, copied. Never ⌘A
        // there: outside a chat box it would select (and translate) the whole conversation.
        guard let copied = await copySelection(pid: pid, element: element, isCurrent: isCurrent), !copied.isBlank else { return nil }
        return ChatCapture(pid: pid, appName: app.localizedName ?? "", element: element, text: copied, origin: .selection, readable: false)
    }

    /// The box can still take the translation: same app, same box, same text as when it was read.
    static func stillThere(_ capture: ChatCapture) -> ReplaceResult? {
        guard capture.canReplace else { return .focusChanged }
        guard let app = NSWorkspace.shared.frontmostApplication, app.processIdentifier == capture.pid else { return .focusChanged }
        guard let element = capture.element else { return .focusChanged }
        guard let now = focusedElement(pid: capture.pid), CFEqual(now, element) else { return .focusChanged }
        switch capture.origin {
        case .box:
            guard let value = boxText(element), value.comparable == capture.text.comparable else { return .changed }
        case .selection:
            guard let selected = string(element, kAXSelectedTextAttribute), selected.comparable == capture.text.comparable else { return .changed }
        }
        return nil
    }

    // MARK: Writing

    /// Puts `text` where `capture` was: over the selection, or in place of the whole box. The pasteboard
    /// keeps `text` afterwards (as after Sao chép), so ⌘V pastes it again if the app lost it.
    static func replace(_ capture: ChatCapture, with text: String, isCurrent: () -> Bool = { true }) async -> ReplaceResult {
        func allowed() -> Bool { !Task.isCancelled && isCurrent() && (!Access.shared.configured || Access.shared.active) }
        guard allowed() else { return .focusChanged }
        if let refused = stillThere(capture) { return refused }
        await waitForKeysUp()
        guard allowed() else { return .focusChanged }
        if let refused = stillThere(capture) { return refused }
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        pasteboard.setString(text, forType: .string)
        let translationChange = pasteboard.changeCount
        if capture.origin == .box {
            press(kVK_ANSI_A)
            try? await Task.sleep(nanoseconds: 80_000_000)
        }
        guard allowed() else { return .focusChanged }
        if let refused = stillThere(capture) { return refused }
        guard pasteboard.changeCount == translationChange else { return .changed }
        if capture.origin == .box {
            guard let element = capture.element, let selected = string(element, kAXSelectedTextAttribute),
                  selected.comparable == capture.text.comparable else { return .changed }
        }
        press(kVK_ANSI_V)
        guard capture.readable, let element = capture.element else { return .unverified }
        for _ in 0..<16 {
            try? await Task.sleep(nanoseconds: 60_000_000)
            let now = boxText(element) ?? ""
            if capture.origin == .box ? now.comparable == text.comparable : now.comparable.contains(text.comparable) {
                return .replaced
            }
        }
        return .unverified
    }

    static func copy(_ text: String) {
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        pasteboard.setString(text, forType: .string)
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

    /// A box text is typed in (not a password box).
    private static func isTextBox(_ element: AXUIElement) -> Bool {
        if string(element, kAXSubroleAttribute) == kAXSecureTextFieldSubrole { return false }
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
        for _ in 0..<40 {
            if Task.isCancelled { return }
            let flags = CGEventSource.flagsState(.combinedSessionState)
            if flags.intersection([.maskCommand, .maskControl, .maskAlternate, .maskShift]).isEmpty { return }
            try? await Task.sleep(nanoseconds: 25_000_000)
        }
    }

    /// ⌘ and a key, as typed.
    private static func press(_ key: Int) {
        let source = CGEventSource(stateID: .hidSystemState)
        for down in [true, false] {
            guard let event = CGEvent(keyboardEventSource: source, virtualKey: CGKeyCode(key), keyDown: down) else { continue }
            event.flags = .maskCommand
            event.post(tap: .cghidEventTap)
        }
    }

    /// ⌘C, then what it copied; the pasteboard is given back as it was.
    private static func copySelection(pid: pid_t, element: AXUIElement?, isCurrent: () -> Bool) async -> String? {
        func current() -> Bool {
            guard !Task.isCancelled, isCurrent(), !Access.shared.configured || Access.shared.active,
                  NSWorkspace.shared.frontmostApplication?.processIdentifier == pid,
                  let element, let focused = focusedElement(pid: pid) else { return false }
            return CFEqual(element, focused)
        }
        guard current() else { return nil }
        await waitForKeysUp()
        guard current() else { return nil }
        let pasteboard = NSPasteboard.general
        let saved = PasteboardSnapshot.take()
        let before = pasteboard.changeCount
        press(kVK_ANSI_C)
        for _ in 0..<30 {
            try? await Task.sleep(nanoseconds: 25_000_000)
            guard current() else { return nil }
            if pasteboard.changeCount != before {
                let ownedChange = pasteboard.changeCount
                guard ownedChange == before + 1 else { return nil }
                try? await Task.sleep(nanoseconds: 40_000_000)
                // A second copy or a changed selection cannot be attributed to this job.
                guard current(), pasteboard.changeCount == ownedChange else { return nil }
                let copied = pasteboard.string(forType: .string)
                saved.restore()
                return copied
            }
        }
        return nil
    }
}

/// Everything on the pasteboard (text, pictures, files), to put back after a ⌘C made to read a selection.
struct PasteboardSnapshot {
    let items: [[NSPasteboard.PasteboardType: Data]]

    @MainActor
    static func take() -> PasteboardSnapshot {
        let items = (NSPasteboard.general.pasteboardItems ?? []).map { item -> [NSPasteboard.PasteboardType: Data] in
            var data: [NSPasteboard.PasteboardType: Data] = [:]
            for type in item.types {
                if let value = item.data(forType: type) { data[type] = value }
            }
            return data
        }
        return PasteboardSnapshot(items: items)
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
    }
}

extension String {
    var isBlank: Bool { trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }

    /// For telling whether a box still holds a text: spacing and line ends as apps rewrite them.
    var comparable: String {
        replacingOccurrences(of: "\u{00A0}", with: " ")
            .replacingOccurrences(of: "\r\n", with: "\n")
            .replacingOccurrences(of: "\r", with: "\n")
            .trimmingCharacters(in: .whitespacesAndNewlines)
    }
}
