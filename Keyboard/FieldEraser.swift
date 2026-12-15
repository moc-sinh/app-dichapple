import Foundation

/// UITextDocumentProxy gives an extension plain text, not the host editor's attributed mention
/// ranges. Only a boundary observed when the host completed a mention, a native attachment, or
/// an explicit mention separator gives a boundary before translation. When those are
/// unavailable, resolved(with:) checks the copied leading name against the returned text.
struct MentionDraft: Equatable {
    let prefix: String
    let body: String
    let requiresManualInsertion: Bool

    init(_ text: String, observedPrefix: String? = nil) {
        if let known = observedPrefix, !known.isEmpty, text.hasPrefix(known), Self.hasMention(known) {
            prefix = known
            body = String(text.dropFirst(known.count))
            requiresManualInsertion = Self.hasMention(body)
            return
        }
        var index = text.startIndex
        while index < text.endIndex, text[index].isWhitespace { index = text.index(after: index) }
        var boundary: String.Index?
        while index < text.endIndex {
            if text[index] == "\u{fffc}" {
                index = text.index(after: index)
            } else if text[index...].hasPrefix("<@"),
                      let end = text[index...].firstIndex(of: ">"), text.distance(from: index, to: end) <= 32 {
                let inside = text[text.index(index, offsetBy: 2)..<end]
                let id = inside.drop(while: { $0 == "!" || $0 == "&" })
                guard !id.isEmpty, id.allSatisfy(\.isNumber) else { break }
                index = text.index(after: end)
            } else if text[index] == "@",
                      let separator = text[index...].firstIndex(of: "\u{2005}"),
                      text.distance(from: index, to: separator) <= 128 {
                // WeChat's explicit mention terminator keeps multiword/CJK/emoji display names.
                let name = text[text.index(after: index)..<separator]
                guard !name.isEmpty, !name.contains("@"), !name.contains(where: \.isNewline) else { break }
                index = text.index(after: separator)
            } else { break }
            while index < text.endIndex, text[index].isWhitespace { index = text.index(after: index) }
            boundary = index
        }
        if let boundary {
            prefix = String(text[..<boundary])
            body = String(text[boundary...])
            requiresManualInsertion = Self.hasMention(body)
        } else {
            prefix = ""
            body = text
            requiresManualInsertion = Self.hasMention(text)
        }
    }

    /// An unmarked chat tag is sent as part of the message. Compare whole words and keep
    /// the original separator in the field, even if the translator normalized a NBSP.
    func resolved(with translation: String) -> MentionDraft {
        guard requiresManualInsertion, prefix.isEmpty, body.first == "@",
              body.dropFirst().first?.isWhitespace == false,
              !body.contains("\u{fffc}"), !translation.contains("\u{fffc}") else { return self }
        let source = body.replacingOccurrences(of: "\u{00a0}", with: " ")
        let output = translation.replacingOccurrences(of: "\u{00a0}", with: " ")
        let common = source.commonPrefix(with: output)
        guard !common.contains(where: \.isNewline) else { return self }
        let count: Int
        if source.dropFirst(common.count).first == " ", let next = output.dropFirst(common.count).first,
           ",，:：".contains(next) {
            // A translator may add a vocative comma. Leave the host's own space intact.
            count = common.count + 1
        } else if let space = common.lastIndex(of: " ") {
            count = common[...space].count
        } else { return self }
        guard (3...130).contains(count) else { return self }
        let rest = body.dropFirst(count)
        let translated = translation.dropFirst(count).drop(while: { $0.isWhitespace })
        // A changed surname is not a safe boundary. Allow ordinary prose or a capitalized pronoun.
        guard rest.first?.isLowercase == true || rest.hasPrefix("Tôi ") ||
              rest.hasPrefix("Chúng tôi ") || rest.hasPrefix("Mình "),
              translated.contains(where: { !$0.isWhitespace }),
              !rest.contains("@"), !translated.contains("@") else { return self }
        return MentionDraft(body, observedPrefix: String(body.prefix(count)))
    }

    func translatedBody(_ translation: String) -> String {
        let suffix = translation.dropFirst(prefix.count)
        return prefix.last?.isWhitespace == true ? String(suffix.drop(while: { $0.isWhitespace })) : String(suffix)
    }

    /// An @ inside an email is not a chat mention. A native attachment anywhere in an otherwise
    /// unknown range must never be deleted/recreated as a plain character.
    static func hasMention(_ text: String) -> Bool {
        if text.contains("\u{fffc}") { return true }
        for index in text.indices where text[index] == "@" {
            guard index > text.startIndex else { return true }
            let previous = text[text.index(before: index)]
            let next = text.index(after: index)
            guard previous.isASCII, previous.isLetter || previous.isNumber || "._%+-".contains(previous),
                  next < text.endIndex, text[next].isASCII, text[next].isLetter || text[next].isNumber else { return true }
            let delimiters = "<>()[]{}:,;!?\""
            let left = text[..<index].split(whereSeparator: { $0.isWhitespace || delimiters.contains($0) }).last ?? ""
            let right = text[text.index(after: index)...].split(whereSeparator: { $0.isWhitespace || delimiters.contains($0) }).first ?? ""
            let local = !left.isEmpty && left.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || "._%+-".contains($0)) }
            let domain = right.contains(".") && !right.hasPrefix(".") && !right.hasSuffix(".")
                && right.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || ".-".contains($0)) }
            if !(local && domain) { return true }
        }
        return false
    }

    /// A host suggestion replaced the @query at the cursor and ended it with whitespace. The
    /// whole observed prefix stays in the host; no attempt is made to split a display name.
    static func completedPrefix(previous: String, before: String, after: String) -> String? {
        guard after.isEmpty, before.last?.isWhitespace == true, before.count > previous.count,
              let at = previous.lastIndex(of: "@"),
              !previous[previous.index(after: at)...].contains(where: \.isWhitespace) else { return nil }
        let stem = String(previous[..<at])
        guard before.hasPrefix(stem + "@"), before.count - stem.count <= 130 else { return nil }
        return before
    }

    /// An edit is bounded by the translatable suffix. Unlike FieldEraser it never retries by
    /// deleting toward the beginning of the field, where native mention attachments live.
    func deletionCount(current: String) -> Int? {
        guard !requiresManualInsertion, current == prefix + body else { return nil }
        return body.count
    }
}

/// A bounded context walk is not a full document merely because it stopped. Only a verified start
/// and a return to the end produce text eligible for replacement; caps and refused moves fail.
struct FieldRead {
    static let maximumWindows = 80
    private(set) var text = ""
    private(set) var windows = 0
    private var failed = false
    private var atStart = false

    mutating func nextWindow() -> Bool {
        guard !failed, windows < Self.maximumWindows else { failed = true; return false }
        windows += 1
        return true
    }

    mutating func prepend(_ window: String) { text = window + text }

    mutating func moved(_ didMove: Bool) -> Bool {
        if !didMove { failed = true }
        return didMove
    }

    /// Called after a backwards boundary probe cannot move. Missing context on both sides of a
    /// nonempty field is opaque, not evidence of the beginning of the document.
    mutating func foundStart(before: String, after: String, hasText: Bool) {
        atStart = before.isEmpty && (hasText ? !after.isEmpty && text.hasPrefix(after) : text.isEmpty)
        if !atStart { failed = true }
    }

    func result(returnedToEnd: Bool) -> String? {
        atStart && !failed && returnedToEnd ? text : nil
    }
}

/// Works out, one step at a time, how to empty a text field that the keyboard sees only near the
/// cursor (usually the current paragraph) and that reports its changes a moment late.
///
/// Up to 1.16.2 the field counted as empty after three looks 25 ms apart that saw no text around
/// the cursor. A long message of several paragraphs in Zalo or WeChat could show nothing for that
/// long while the app was still catching up with a deletion, or at a blank line: the translation
/// then went in after the paragraphs not yet deleted, and the Vietnamese stayed with it.
/// Now the text the keyboard read from the field is all deleted however little the field shows,
/// and the field counts as empty only once it says so.
struct FieldEraser {
    enum Step: Equatable {
        /// Delete this many characters before the cursor, then wait up to `wait` × 25 ms for the
        /// field to report the change.
        case delete(Int, wait: Int)
        /// There is text after the cursor: go to the end of the field first.
        case toEnd
        /// Nothing around the cursor though the field may still hold text: look again in a moment.
        case wait
        /// The field is empty.
        case done
    }

    /// Characters of the text read from the field not yet deleted.
    private(set) var remaining: Int
    private var quiet = 0
    private var toEnds = 0
    private(set) var steps = 0

    /// `expected`: the field's text as last read (or as the keyboard put it there).
    init(expected: String) {
        remaining = expected.count
    }

    mutating func next(before: String, after: String, hasText: Bool) -> Step {
        steps += 1
        guard steps <= 300 else { return .done }
        if !after.isEmpty, toEnds < 3 {
            toEnds += 1
            quiet = 0
            return .toEnd
        }
        if !before.isEmpty {
            quiet = 0
            // All that was read goes at once: what the field shows may be only its last paragraph.
            // Deleting past the start of the field does nothing.
            let count = max(before.count, remaining)
            remaining = 0
            return .delete(count, wait: 40)
        }
        if remaining > 0 {
            if hasText {
                let count = remaining
                remaining = 0
                return .delete(count, wait: 8)
            }
            quiet += 1
            return quiet < 4 ? .wait : .done
        }
        // Everything read is gone. A field showing nothing but not empty is at the start of a
        // paragraph (a line break the context leaves out), or more text than was read.
        guard hasText else { return .done }
        quiet += 1
        return quiet <= 4 ? .delete(1, wait: 8) : .done
    }

    /// Whether the field had better be read again after the new text goes in: a long text, or one
    /// of several paragraphs, is where a field showing only part of itself could leave some behind.
    static func worthChecking(_ old: String, _ new: String) -> Bool {
        old.count > 150 || new.count > 150 || old.contains("\n") || new.contains("\n")
    }

    /// The field as read after the new text went in, when it still holds more than that text:
    /// the text left over, to be erased again. Nil when the field is right (or is something this
    /// cannot tell apart, such as text the app changed).
    static func leftover(found: String, inserted: String) -> String? {
        let found = found.trimmingCharacters(in: .whitespacesAndNewlines)
        let inserted = inserted.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !inserted.isEmpty, found != inserted, found.count > inserted.count, found.contains(inserted) else { return nil }
        return found
    }
}
