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

/// Reads the whole field through the little it shows around the cursor, one step at a time: to the
/// end, back to the start a window at a time, and to the end again.
///
/// The way back is by the count: gone forward by as much as was read, and the field showing what it
/// showed at the end before the walk, the cursor is there. That saves the step past the end and the
/// wait (300 ms) to see the field not move, which every read used to end with. On that way the field
/// shows again, window by window, the text read on the way back: it is checked against it, and a
/// field that shows something else was not read for certain.
///
/// What a field shows differs by app. UIKit's own text view (measured in CI's simulator, see
/// ci/field-check.py) shows one sentence at a time, the line break itself before the cursor at the
/// start of a line, and nothing of a line break after the cursor. A field may also show nothing at
/// all on an empty line (the pretend field of Tests/Field), and so does one still catching up with
/// a move: the walk looks again for a moment before it takes nothing for an empty line. (1.19 took
/// nothing shown for a field it could not read, and refused a draft with an empty line in such an
/// app; in UIKit's text view it read them.) Two empty lines in a row look the same from either, in
/// every kind of field: such a draft is refused, never read short.
struct FieldWalk {
    enum Step: Equatable {
        /// Move the cursor by this many UTF-16 units (back when negative), then wait up to
        /// `wait` × 25 ms for the field to show other text around the cursor.
        case move(Int, wait: Int)
        /// Nothing shown: look again once the field shows something, or after `wait` × 25 ms.
        case settle(wait: Int)
        /// Over. The field's whole text, or nil when it cannot be told for certain. `atEnd`: the
        /// cursor is back at the end of the field (keys pressed meanwhile may go in there).
        case done(String?, atEnd: Bool)
    }

    private enum Phase { case toEnd, back, forward, search }
    private enum Last { case nothing, jump(Int), probe, settle }

    private var phase = Phase.toEnd
    private var last = Last.nothing
    private var reader = FieldRead()
    /// What the field showed before the cursor at its end, before the walk back.
    private var endBefore = ""
    /// Nothing is shown here and waiting did not change that: an empty line.
    private var emptyLine = false
    private var endSteps = 0
    /// The text read, and how far into it the cursor is on the way forward.
    private var units: [UInt16] = []
    private var offset = 0
    private var forwardSteps = 0
    /// The field showed other text on the way forward than was read on the way back.
    private var contradicted = false
    /// The way forward came to the end of what was read; the end of the field is then looked for.
    private var counted = false
    /// A step back from an empty line showed nothing new: the start of the field, or one more empty
    /// line (two in a row look the same). Where the cursor is can no longer be told.
    private var lost = false
    /// Waits that ran out (the field did not move, or stayed blank), for the log.
    private(set) var stalls = 0
    /// The field has shown some of its text around the cursor during this walk.
    private(set) var shownText = false
    /// The field said it holds text, and later in the same walk that it holds none.
    private(set) var unsteady = false
    private var hadText = false

    var text: String { reader.text }
    var windows: Int { reader.windows }

    /// `changed`: whether the field showed other text after the last step (true for the first call).
    mutating func next(before: String, after: String, hasText: Bool, changed: Bool) -> Step {
        if !changed { stalls += 1 }
        if !before.isEmpty || !after.isEmpty { shownText = true }
        if hasText {
            hadText = true
        } else if before.isEmpty, after.isEmpty, shownText || hadText {
            // It had text a moment ago and now says it has none: emptied meanwhile, or not to be
            // believed just now. Either way what was read is not what it holds.
            unsteady = true
            return .done(nil, atEnd: false)
        }
        switch phase {
        case .toEnd:
            switch seekEnd(before: before, after: after, hasText: hasText, changed: changed) {
            case let .step(step): return step
            case .failed: return .done(nil, atEnd: false)
            case .atEnd:
                endBefore = before
                phase = .back
                return walkBack(before: before, after: after, hasText: hasText, changed: true)
            }
        case .back:
            return walkBack(before: before, after: after, hasText: hasText, changed: changed)
        case .forward:
            return walkForward(before: before, after: after, hasText: hasText, changed: changed)
        case .search:
            return searchEnd(before: before, after: after, hasText: hasText, changed: changed)
        }
    }

    private enum End { case step(Step), atEnd, failed }

    /// To the end of the field for certain: forward by what is shown, then one step past it to see the
    /// field not move.
    private mutating func seekEnd(before: String, after: String, hasText: Bool, changed: Bool) -> End {
        let blank = before.isEmpty && after.isEmpty && hasText
        let previous = last
        last = .nothing
        switch previous {
        case .jump:
            guard changed else { return .failed }
            emptyLine = false
        case .probe:
            // It did not move: the end. On an empty line `emptyLine` stays, for the walk back.
            guard changed else { return after.isEmpty ? .atEnd : .failed }
            emptyLine = false
        case .settle: emptyLine = blank
        case .nothing: break
        }
        guard endSteps < FieldRead.maximumWindows else { return .failed }
        endSteps += 1
        if !after.isEmpty {
            emptyLine = false
            last = .jump(after.utf16.count)
            return .step(.move(after.utf16.count, wait: 40))
        }
        // An empty field: its end, and its start.
        guard hasText else { return .atEnd }
        if blank, !emptyLine {
            last = .settle
            return .step(.settle(wait: 12))
        }
        last = .probe
        return .step(.move(1, wait: 12))
    }

    private mutating func walkBack(before: String, after: String, hasText: Bool, changed: Bool) -> Step {
        let blank = before.isEmpty && after.isEmpty && hasText
        switch last {
        case .jump:
            emptyLine = false
            guard reader.moved(changed) else { return turnForward(before: before, after: after, hasText: hasText) }
        case .probe:
            guard changed else {
                // It did not move: the start of the field, when it shows the start of what was read.
                reader.foundStart(before: before, after: after, hasText: hasText)
                lost = blank
                return turnForward(before: before, after: after, hasText: hasText)
            }
            emptyLine = false
            reader.prepend("\n")
        case .settle:
            emptyLine = blank
        case .nothing:
            break
        }
        let settled = { if case .settle = $0 { return true } else { return false } }(last)
        last = .nothing
        // Looking again at the same place is not another window.
        if !settled, !reader.nextWindow() { return turnForward(before: before, after: after, hasText: hasText) }
        if !before.isEmpty {
            reader.prepend(before)
            last = .jump(-before.utf16.count)
            return .move(-before.utf16.count, wait: 40)
        }
        guard hasText else {
            reader.foundStart(before: before, after: after, hasText: hasText)
            return turnForward(before: before, after: after, hasText: hasText)
        }
        if blank, !emptyLine {
            last = .settle
            return .settle(wait: 12)
        }
        // Nothing before the cursor: the start of the field, or of a paragraph. One step back tells.
        last = .probe
        return .move(-1, wait: 12)
    }

    private mutating func turnForward(before: String, after: String, hasText: Bool) -> Step {
        // Not knowing where the cursor is, the count says nothing: the end is looked for.
        guard !lost else { return turnToSearch(before: before, after: after, hasText: hasText) }
        phase = .forward
        last = .nothing
        emptyLine = false
        units = Array(reader.text.utf16)
        offset = 0
        return walkForward(before: before, after: after, hasText: hasText, changed: true)
    }

    private mutating func walkForward(before: String, after: String, hasText: Bool, changed: Bool) -> Step {
        switch last {
        case let .jump(count):
            guard changed else { return unverified(before: before, after: after, hasText: hasText) }
            offset += count
        case .probe:
            // Over a line break the field shows other text, or it did not move. Only where it shows
            // nothing before and after the step can that not be told (an empty line looks like a
            // field still catching up): the step is taken as made, and what follows is checked.
            guard changed || (before.isEmpty && after.isEmpty && hasText) else {
                return unverified(before: before, after: after, hasText: hasText)
            }
            offset += 1
        case .settle, .nothing:
            break
        }
        let settled = { if case .settle = $0 { return true } else { return false } }(last)
        last = .nothing
        forwardSteps += 1
        guard forwardSteps <= FieldRead.maximumWindows * 3 else { return unverified(before: before, after: after, hasText: hasText) }
        if !after.isEmpty {
            let shown = Array(after.utf16)
            guard offset + shown.count <= units.count, units[offset..<offset + shown.count].elementsEqual(shown) else {
                contradicted = true
                return turnToSearch(before: before, after: after, hasText: hasText)
            }
            last = .jump(shown.count)
            return .move(shown.count, wait: 40)
        }
        if offset == units.count {
            // As far forward as was read, and the field shows what it showed at its end: there.
            if before == endBefore { return .done(result(atEnd: true), atEnd: !lost) }
            if before.isEmpty, hasText, !settled {
                last = .settle
                return .settle(wait: 12)
            }
            // The count is at its end and the field shows other text before the cursor than it did at
            // its end (some fields show more or less of a line by where the cursor came from): the
            // text stands if the field ends right here, and not if there is more of it.
            counted = true
            return turnToSearch(before: before, after: after, hasText: hasText)
        }
        if units[offset] == 10 {
            // The end of a paragraph, as read: over its line break.
            last = .probe
            return .move(1, wait: 12)
        }
        // More of this paragraph was read than the field shows here: still catching up, or other text.
        if before.isEmpty, hasText, !settled {
            last = .settle
            return .settle(wait: 12)
        }
        contradicted = true
        return turnToSearch(before: before, after: after, hasText: hasText)
    }

    /// The field would not move where text was read, or the way forward is longer than any field:
    /// what was read is not what the field holds.
    private mutating func unverified(before: String, after: String, hasText: Bool) -> Step {
        contradicted = true
        return turnToSearch(before: before, after: after, hasText: hasText)
    }

    private mutating func turnToSearch(before: String, after: String, hasText: Bool) -> Step {
        phase = .search
        last = .nothing
        emptyLine = false
        endSteps = 0
        return searchEnd(before: before, after: after, hasText: hasText, changed: true)
    }

    private mutating func searchEnd(before: String, after: String, hasText: Bool, changed: Bool) -> Step {
        // Past the end of what was read, the cursor went on: the field holds more than was read.
        if counted, changed {
            switch last {
            case .jump, .probe: contradicted = true
            case .settle, .nothing: break
            }
        }
        if counted, !after.isEmpty { contradicted = true }
        switch seekEnd(before: before, after: after, hasText: hasText, changed: changed) {
        case let .step(step): return step
        // Looked for from a place not known, on lines that look alike, this may not be the end.
        case .atEnd: return .done(result(atEnd: true), atEnd: !lost)
        case .failed: return .done(nil, atEnd: false)
        }
    }

    private func result(atEnd: Bool) -> String? {
        contradicted || lost ? nil : reader.result(returnedToEnd: atEnd)
    }
}

/// A walk over the field, and one more when the first could not vouch for what it read. A field now
/// and then shows a move of the cursor a moment late, or half of it, and the walk loses its place
/// (CI's simulator: one read in about sixty, a draft with empty lines read as 33 characters of 43).
/// The way forward catches it, and what was read is not used; read again a moment later, the same
/// field is read right. A field that never showed any text is not read again: it would only take
/// twice as long to say so.
struct FieldReading {
    private(set) var walk = FieldWalk()
    /// 1, or 2 once the field is being read again.
    private(set) var attempts = 1
    /// Between the two walks: a moment for the field to show what it holds.
    private var pausing = false

    mutating func next(before: String, after: String, hasText: Bool, changed: Bool) -> FieldWalk.Step {
        if pausing {
            pausing = false
            walk = FieldWalk()
            return walk.next(before: before, after: after, hasText: hasText, changed: true)
        }
        let step = walk.next(before: before, after: after, hasText: hasText, changed: changed)
        guard case .done(nil, _) = step, attempts == 1, walk.shownText || walk.unsteady else { return step }
        attempts = 2
        pausing = true
        return .settle(wait: 12)
    }
}

/// Dịch sends what the field shows around the cursor the moment it is tapped, while the cursor still
/// walks the field to read all of it. A message typed in one go is shown whole (iOS keeps adding
/// what is typed to what it shows, until the cursor is moved: then it shows one sentence): the walk
/// (0.7 s in CI's simulator, spent waiting to see the field not move at its two ends) then runs
/// beside the request instead of before it. The translation still goes in only once the walk has
/// read the very text that was sent.
///
/// 1.17 sent at the tap whatever the field showed; 1.19 stopped, because a field of several
/// paragraphs shows only its last one, which cost a second request, and could leave out a mention.
/// So: never with a mention in sight, and after one tap that sent less than the field held, the next
/// `pause` taps read first. At worst one request in `pause` + 1 is stopped a moment after it began.
struct EarlySend: Equatable {
    static let pause = 10
    /// Taps still to read the field before sending.
    private(set) var held: Int

    init(held: Int = 0) { self.held = max(0, min(held, Self.pause)) }

    /// The text to send at once, or nil: the field is read first.
    mutating func text(before: String, after: String, selected: String?, observedMention: String?) -> String? {
        guard after.isEmpty, selected?.isEmpty != false, observedMention?.isEmpty != false,
              !before.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
              // A tag is an object in the host's editor: only a full read says where it ends.
              !before.contains("@"), !before.contains("\u{fffc}") else { return nil }
        guard held == 0 else {
            held -= 1
            return nil
        }
        return before
    }

    /// The field held other text than was sent early.
    mutating func missed() { held = Self.pause }
}

/// What the field showed, the cursor at its end, when it was last read in full, and how many keys had
/// been pressed by then. While it shows the same and no key has been pressed, it holds the same text:
/// a translation can go in without the cursor walking the field a second time. Anything else (a key,
/// a paste, a tap elsewhere in the text, the app emptying the field) and it is read again.
struct FieldMark: Equatable {
    let before: String
    let keys: Int

    /// Nil when the field does not show the end of `text`: nothing to recognise it by later.
    init?(text: String, before: String, after: String, keys: Int) {
        guard after.isEmpty, !before.isEmpty, text.hasSuffix(before) else { return nil }
        self.before = before
        self.keys = keys
    }

    func holds(before: String, after: String, keys: Int) -> Bool {
        after.isEmpty && before == self.before && keys == self.keys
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
