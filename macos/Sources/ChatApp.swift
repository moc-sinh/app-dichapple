import Foundation

/// The Mac chat apps MSTrans is made for, by what they tell Accessibility (measured 28/12/2026 at their sign-in windows).
/// Messenger has had no Mac app since 15/12/2025: it is a web page in Chrome or Safari.
enum ChatApp: Equatable {
    /// Electron, the core Chrome has: tells its box and its text once asked.
    case zalo
    /// Draws its own windows; WhatsApp is an iPad app on the Mac. Either may keep its box to itself: then the box is read and
    /// written with the keys a person would use (⌘A ⌘C, ⌘V), as MSTrans does on Windows.
    case weChat, whatsApp

    init?(bundle: String?) {
        switch bundle {
        case "com.vng.zalo": self = .zalo
        case "com.tencent.xinWeChat": self = .weChat
        case "net.whatsapp.WhatsApp": self = .whatsApp
        default: return nil
        }
    }

    /// Whether ⌘A may be pressed to read the box, when what has the focus told no text. Zalo says when the focus is not in
    /// a box, and ⌘A would then take the conversation.
    func mayUseKeys(focusedRole: String?) -> Bool {
        switch self {
        case .zalo: return focusedRole == nil || focusedRole == "AXWindow" || focusedRole == "AXApplication"
        case .weChat, .whatsApp: return focusedRole != "AXWebArea"
        }
    }

    /// How long its focused element is waited for: only Zalo needs asking first.
    var patience: TimeInterval { self == .zalo ? 1.5 : 0.3 }
}

extension String {
    /// Taller than a message being written: ⌘A took the conversation, not the box.
    var isTooTallForDraft: Bool { split(separator: "\n", omittingEmptySubsequences: false).count > 20 }

    /// Safari tells Accessibility an editor's paragraphs with an empty line after each; copied (`selected`), they have the one
    /// line break they are written with. A line the user left empty is in both.
    func doublesLineBreaks(of selected: String) -> Bool {
        func lines(_ text: String) -> [String] {
            text.trimmingCharacters(in: .whitespacesAndNewlines).components(separatedBy: "\n").map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
        }
        return lines(self) != lines(selected) && lines(replacingOccurrences(of: "\n\n", with: "\n")) == lines(selected)
    }

    /// "@Lan", or a name tag copied as an object: put back as plain text, the tag is gone and the person is not told.
    /// Not an e-mail address, and not a price ("10 tấn @ 2.500", "@2500").
    var mentionsSomeone: Bool {
        if contains("\u{FFFC}") { return true }
        return range(of: #"(?<![A-Za-z0-9._%+-])@\p{L}"#, options: .regularExpression) != nil
    }
}
