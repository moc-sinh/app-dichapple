// Replacing the whole text field after Dịch (FieldEraser), against a pretend field that shows the
// keyboard only the paragraph at the cursor and reports changes late, as Zalo and WeChat do.
import Foundation

final class Field {
    var text: [Character]
    var cursor: Int
    /// Looks at the field that still see it as it was before the last change.
    let lag: Int
    /// While catching up, the field shows nothing around the cursor (instead of the old text).
    let blankWhileBusy: Bool
    /// Most characters shown on each side of the cursor (apps cut long paragraphs).
    let limit: Int
    /// As UIKit's own text view (CI's simulator): at the start of a line the field shows the line
    /// break itself before the cursor, not nothing.
    var showsLineBreak = false
    var protectedPrefix = 0
    var touchedProtected = false
    /// A field that for a moment shows something untrue: from this look on (counted from 0), for
    /// `glitchLength` looks. Kind 0: nothing before the cursor; 1: nothing at all; 2: what it showed
    /// before the cursor last moved; 3: what it showed before, with nothing before the cursor; 4: as
    /// if it were empty.
    var glitchAt: Int?
    var glitchKind = 0
    var glitchLength = 1
    private(set) var looks = 0
    private var previous: (String, String, Bool) = ("", "", false)
    private var pending = 0
    private var shown: (String, String, Bool) = ("", "", false)

    init(_ s: String, cursor: Int? = nil, lag: Int = 0, blankWhileBusy: Bool = false, limit: Int = 100_000) {
        text = Array(s)
        self.cursor = cursor ?? text.count
        self.lag = lag
        self.blankWhileBusy = blankWhileBusy
        self.limit = limit
        shown = truth()
        previous = shown
    }

    private func truth() -> (String, String, Bool) {
        var before = String(text[..<cursor])
        if let nl = before.lastIndex(of: "\n") { before = String(before[before.index(after: nl)...]) }
        if showsLineBreak, before.isEmpty, cursor > 0 { before = "\n" }
        var after = String(text[cursor...])
        if let nl = after.firstIndex(of: "\n") { after = String(after[..<nl]) }
        return (String(before.suffix(limit)), String(after.prefix(limit)), !text.isEmpty)
    }

    func read() -> (before: String, after: String, hasText: Bool) {
        let look = looks
        looks += 1
        let seen = honest()
        guard let glitchAt, look >= glitchAt, look < glitchAt + glitchLength else { return seen }
        switch glitchKind {
        case 0: return ("", seen.after, seen.hasText)
        case 1: return ("", "", true)
        case 2: return previous
        case 3: return ("", previous.1, previous.2)
        default: return ("", "", false)
        }
    }

    private func honest() -> (before: String, after: String, hasText: Bool) {
        if pending > 0 {
            pending -= 1
            return blankWhileBusy ? ("", "", true) : shown
        }
        let now = truth()
        if now != shown { previous = shown }
        shown = now
        return shown
    }

    private func changed() { pending = lag }
    func deleteBackward() {
        if cursor > 0 {
            if cursor <= protectedPrefix { touchedProtected = true }
            text.remove(at: cursor - 1); cursor -= 1
        }
        changed()
    }
    func insert(_ s: String) { text.insert(contentsOf: Array(s), at: cursor); cursor += s.count; changed() }
    func moveToEnd() { cursor = text.count; changed() }
    /// `adjustTextPosition(byCharacterOffset:)`: in UTF-16 units, stopping at the ends of the field.
    func move(utf16 offset: Int) {
        var left = abs(offset)
        let start = cursor
        while left > 0 {
            if offset > 0 {
                guard cursor < text.count else { break }
                left -= text[cursor].utf16.count; cursor += 1
            } else {
                guard cursor > 0 else { break }
                left -= text[cursor - 1].utf16.count; cursor -= 1
            }
        }
        if cursor != start { changed() }
    }
    var whole: String { String(text) }
}

/// The keyboard's side, as `replaceDocument` drives it.
func replace(_ field: Field, with new: String, current: String, checked: Bool = false) {
    var eraser = FieldEraser(expected: current)
    // At the end of the text read already: no step past the end first.
    let start = field.read()
    if !(start.after.isEmpty && !start.before.isEmpty && current.hasSuffix(start.before)) { field.moveToEnd() }
    func waitMove(_ before: String, _ after: String, _ ticks: Int) {
        for _ in 0..<ticks {
            let r = field.read()
            if r.before != before || r.after != after { return }
        }
    }
    while true {
        let r = field.read()
        switch eraser.next(before: r.before, after: r.after, hasText: r.hasText) {
        case .toEnd: field.moveToEnd()
        case let .delete(n, wait):
            for _ in 0..<n { field.deleteBackward() }
            waitMove(r.before, r.after, wait)
        case .wait: waitMove(r.before, r.after, 4)
        case .done:
            field.insert(new)
            guard !checked, FieldEraser.worthChecking(current, new) else { return }
            // readDocument reads the whole field (it walks over every paragraph).
            if let left = FieldEraser.leftover(found: field.whole, inserted: new) {
                replace(field, with: new, current: left, checked: true)
            }
            return
        }
    }
}

/// Up to 1.16.2: empty after three looks with nothing around the cursor.
func replaceOld(_ field: Field, with new: String) {
    var steps = 0, emptyRounds = 0
    field.moveToEnd()
    while true {
        steps += 1
        let r = field.read()
        emptyRounds = r.before.isEmpty && r.after.isEmpty ? emptyRounds + 1 : 0
        guard r.hasText, emptyRounds < 3, steps < 80 else { field.insert(new); return }
        for _ in 0..<max(1, r.before.count) { field.deleteBackward() }
    }
}

var failures = 0, checks = 0
func expect(_ ok: Bool, _ what: @autoclosure () -> String) {
    checks += 1
    if !ok { failures += 1; print("FAIL:", what()) }
}

let vi = [
    "Chào anh, em gửi lại báo giá sầu riêng đông lạnh tháng này.",
    "Giá FOB Hải Phòng là 3,2 đô một ký, hàng giao trong 15 ngày sau khi nhận cọc.",
    "",
    "Nếu anh lấy từ hai container trở lên thì bên em giảm thêm 5%.",
    "Anh xem rồi báo em sớm nhé 😊👍🏽",
]
let translation = "您好，我把本月冷冻榴莲的报价再发给您。\n海防FOB价格为每公斤3.2美元。\n\n如果您订两个以上的集装箱，我们再优惠5%。"

var oldFailed = 0
var cases = 0
for paragraphs in 1...vi.count {
    for blanks in [false, true] {
        let source = vi.prefix(paragraphs).joined(separator: blanks ? "\n\n" : "\n")
        for lag in 0...8 {
            for blank in [false, true] {
                for limit in [100_000, 40] {
                    cases += 1
                    let f = Field(source, lag: lag, blankWhileBusy: blank, limit: limit)
                    replace(f, with: translation, current: source)
                    expect(f.whole == translation, "\(paragraphs) đoạn, lag \(lag), blank \(blank), limit \(limit): \(f.whole.debugDescription)")
                    let old = Field(source, lag: lag, blankWhileBusy: blank, limit: limit)
                    replaceOld(old, with: translation)
                    if old.whole != translation { oldFailed += 1 }
                    // Hoàn tác: the translation back to the Vietnamese.
                    let back = Field(translation, lag: lag, blankWhileBusy: blank, limit: limit)
                    replace(back, with: source, current: translation)
                    expect(back.whole == source, "hoàn tác, lag \(lag), blank \(blank), limit \(limit)")
                }
            }
        }
    }
}
// The old way does leave Vietnamese behind in these fields (the bug), the new way never.
expect(oldFailed > 0, "the pretend fields should reproduce the 1.16.2 bug")
print("old replace left text behind in \(oldFailed)/\(cases) fields")

// Cursor in the middle; the user typed more after the text was read; the read missed a paragraph.
for lag in [0, 3, 8] {
    let s = vi.joined(separator: "\n")
    let mid = Field(s, cursor: 20, lag: lag, blankWhileBusy: true)
    replace(mid, with: translation, current: s)
    expect(mid.whole == translation, "cursor in the middle, lag \(lag): \(mid.whole.debugDescription)")
    let more = Field(s + "\nThêm một dòng gõ sau.", lag: lag, blankWhileBusy: true)
    replace(more, with: translation, current: s)
    expect(more.whole == translation, "text typed after reading, lag \(lag): \(more.whole.debugDescription)")
    let empty = Field("", lag: lag)
    replace(empty, with: "xin chào", current: "")
    expect(empty.whole == "xin chào", "empty field")
}

// The cursor was put at the end of a paragraph just like the last one: taken for the end, the
// text after it stays, and the read afterwards finds it and erases it again.
for lag in [0, 3] {
    let twice = "Giá 3,2 đô.\nGiá 3,2 đô."
    let f = Field(twice, cursor: 11, lag: lag)
    replace(f, with: translation, current: twice)
    expect(f.whole == translation, "cursor at a paragraph like the last, lag \(lag): \(f.whole.debugDescription)")
}

// leftover: only when the field holds the new text and more.
expect(FieldEraser.leftover(found: "abc\nxyz", inserted: "xyz") == "abc\nxyz", "leftover found")
expect(FieldEraser.leftover(found: "xyz\n", inserted: "xyz") == nil, "same text with a line break")
expect(FieldEraser.leftover(found: "Xyz", inserted: "xyz") == nil, "changed by the app")

let taggedSource = "@Elena Smith tôi muốn hỏi cái này"
let tagged = MentionDraft(taggedSource).resolved(with: "@Elena Smith I'd like to ask about this.")
expect(tagged.prefix == "@Elena Smith " && tagged.body == "tôi muốn hỏi cái này", "only edit after the copied name")
expect(tagged.deletionCount(current: taggedSource) == tagged.body.count &&
       tagged.deletionCount(current: taggedSource + "!") == nil, "recheck draft before deleting suffix")
for out in ["@Elena Smith, I’d like to ask you something.", "@Elena Smith，想问你一件事。", "@Elena Smith: Hello"] {
    let resolved = MentionDraft(taggedSource).resolved(with: out)
    expect(resolved.prefix == "@Elena Smith " && !resolved.requiresManualInsertion, "allow punctuation after intact name")
    let inserted = resolved.prefix + resolved.translatedBody(out)
    expect(["@Elena Smith I’d like to ask you something.", "@Elena Smith 想问你一件事。", "@Elena Smith Hello"].contains(inserted), "no duplicated space, no lost initial")
}
expect(MentionDraft(taggedSource).resolved(with: "@Elena Smith, ").requiresManualInsertion, "no empty replacement")
expect(MentionDraft(taggedSource).resolved(with: "@Elena, hi").requiresManualInsertion, "do not remove surname")
let spacedTag = MentionDraft("@Elena Smith\u{00a0}Tôi muốn hỏi").resolved(with: "@Elena Smith I want to ask")
expect(spacedTag.prefix == "@Elena Smith\u{00a0}" && spacedTag.body == "Tôi muốn hỏi", "keep the host separator")
for bad in ["@Elena I would like to ask", "@Another Smith hello", "@Elena Smith @Sam hi", "@Elena Smith "] {
    expect(MentionDraft(taggedSource).resolved(with: bad).requiresManualInsertion, "keep ambiguous names")
}
expect(MentionDraft("@Elena Smith tôi hỏi @Thu").resolved(with: "@Elena Smith ask @Thu").requiresManualInsertion,
       "do not delete another tag")

// Native mentions must stay attached to the host field: only the suffix is deleted, including on
// undo. The fake field flags any deletion that reaches its protected rich-text prefix.
for prefix in ["@Nguyễn Văn An\u{2005}", "@王总\u{2005} ", "@Alice 👩🏽‍💻\u{2005}@Bình\u{2005} ",
               "\u{fffc}\u{00a0}", "<@123456789> "] {
    let source = prefix + "Giá này bên em chưa chốt. 👨‍👩‍👧‍👦\nGửi lại thứ Sáu nhé."
    let draft = MentionDraft(source)
    expect(draft.prefix == prefix && !draft.requiresManualInsertion, "explicit mention boundary: \(prefix.debugDescription)")
    let field = Field(source, lag: 8, blankWhileBusy: true)
    field.protectedPrefix = prefix.count
    if let count = draft.deletionCount(current: source) {
        for _ in 0..<count { field.deleteBackward() }
        field.insert("We have not finalized this price yet. Please send it again on Friday.")
    }
    expect(!field.touchedProtected && field.whole.hasPrefix(prefix), "native prefix is never deleted")
    let undo = MentionDraft(field.whole, observedPrefix: prefix)
    if let count = undo.deletionCount(current: field.whole) {
        for _ in 0..<count { field.deleteBackward() }
        field.insert(draft.body)
    }
    expect(field.whole == source && !field.touchedProtected, "undo preserves the same native tag")
    expect(draft.deletionCount(current: source + " mới") == nil, "a changed draft is not replaced")
}
for text in ["@Nguyễn Văn An gửi lại nhé", "Nhờ @Bình xem giúp", "你好@王总 请确认", "Hi @john.smith, please confirm",
             "send to @minh.nguyen", "@Alice\u{2005} hỏi @Bob giúp", "Nội dung \u{fffc} còn lại"] {
    expect(MentionDraft(text).requiresManualInsertion, "ambiguous/inline mention uses manual insertion: \(text)")
}
expect(!MentionDraft("Gửi đến sales@example.com nhé").requiresManualInsertion, "email is not a chat tag")
expect(MentionDraft.completedPrefix(previous: "@Ngu", before: "@Nguyễn Văn An ", after: "") == "@Nguyễn Văn An ",
       "the host's completed display name is kept whole")
expect(MentionDraft.completedPrefix(previous: "xin chào", before: "@Nguyễn Văn An ", after: "") == nil,
       "a pasted draft is not guessed to be a completed name")
let observed = MentionDraft("@Nguyễn Văn An gửi hàng nhé", observedPrefix: "@Nguyễn Văn An ")
expect(observed.body == "gửi hàng nhé" && observed.prefix == "@Nguyễn Văn An " && !observed.requiresManualInsertion,
       "ordinary spaces work after an observed host completion")
expect(MentionDraft("@Nguyễn Văn An\u{2005}").body.isEmpty, "a mention alone has no text to translate")

// A bounded read never promotes a trailing portion of a long field to a complete document. In
// particular, a hidden leading native tag cannot be erased by translating the visible suffix.
func readWindows(_ windows: [String], stallsAt: Int? = nil, returnsToEnd: Bool = true) -> String? {
    var read = FieldRead()
    for (index, window) in windows.reversed().enumerated() {
        guard read.nextWindow() else { return read.result(returnedToEnd: returnsToEnd) }
        read.prepend(window)
        guard read.moved(index != stallsAt) else { return read.result(returnedToEnd: returnsToEnd) }
    }
    guard read.nextWindow() else { return read.result(returnedToEnd: returnsToEnd) }
    read.foundStart(before: "", after: windows.first ?? "", hasText: !windows.isEmpty)
    return read.result(returnedToEnd: returnsToEnd)
}
let longWindows = ["@Nguyễn Văn An\u{2005}"] + (1...100).map { "đoạn \($0)\n" }
let protected = Field(longWindows.joined())
protected.protectedPrefix = longWindows[0].count
let capped = readWindows(longWindows)
if let text = capped, let count = MentionDraft(text).deletionCount(current: text) {
    for _ in 0..<count { protected.deleteBackward() }
    protected.insert("Translated")
}
expect(capped == nil && protected.whole == longWindows.joined() && !protected.touchedProtected,
       "more than 79 context windows leaves the hidden leading native mention and draft untouched")
expect(readWindows(Array(repeating: "x", count: 79)) == String(repeating: "x", count: 79), "79 windows plus proven start completes")
expect(readWindows(Array(repeating: "x", count: 80)) == nil, "a cap without a proven start is incomplete")
expect(readWindows(["@Name\u{2005}", "hello"], stallsAt: 0) == nil, "a refused cursor move is an incomplete read")
expect(readWindows(["hello"], returnsToEnd: false) == nil, "a failed return to the end prevents mutation")
var opaque = FieldRead()
_ = opaque.nextWindow()
opaque.foundStart(before: "", after: "", hasText: true)
expect(opaque.result(returnedToEnd: true) == nil, "missing proxy context is not a proven empty field")

// A full read of the field, as `readDocument` drives FieldWalk: move, wait for the field to show
// other text, ask again. Returns the text read, how many waits ran out, and where the cursor ended.
func readWhole(_ field: Field) -> (text: String?, stalls: Int, atEnd: Bool) {
    var walk = FieldWalk()
    func waitMove(_ before: String, _ after: String, _ ticks: Int) -> Bool {
        for _ in 0..<ticks {
            let r = field.read()
            if r.before != before || r.after != after { return true }
        }
        return false
    }
    var changed = true
    for _ in 0..<2_000 {
        let r = field.read()
        switch walk.next(before: r.before, after: r.after, hasText: r.hasText, changed: changed) {
        case let .move(count, wait):
            field.move(utf16: count)
            changed = waitMove(r.before, r.after, wait)
        case let .settle(wait):
            changed = waitMove(r.before, r.after, wait)
        case let .done(text, atEnd):
            return (text, walk.stalls, atEnd)
        }
    }
    return (nil, walk.stalls, false)
}

/// The read as the keyboard now does it: once more when the first walk lost its place.
func readTwice(_ field: Field) -> (text: String?, atEnd: Bool, attempts: Int) {
    var reading = FieldReading()
    func waitMove(_ before: String, _ after: String, _ ticks: Int) -> Bool {
        for _ in 0..<ticks {
            let r = field.read()
            if r.before != before || r.after != after { return true }
        }
        return false
    }
    var changed = true
    for _ in 0..<4_000 {
        let r = field.read()
        switch reading.next(before: r.before, after: r.after, hasText: r.hasText, changed: changed) {
        case let .move(count, wait):
            field.move(utf16: count)
            changed = waitMove(r.before, r.after, wait)
        case let .settle(wait):
            changed = waitMove(r.before, r.after, wait)
        case let .done(text, atEnd):
            return (text, atEnd, reading.attempts)
        }
    }
    return (nil, false, reading.attempts)
}

// The read as 1.19 did it (the keyboard's own closures then, copied here): three waits of 300 ms for
// one paragraph, and nothing shown around the cursor taken for a field that cannot be read.
func readAs119(_ field: Field) -> (text: String?, stalls: Int) {
    var stalls = 0
    func waitMove(_ before: String, _ after: String, _ ticks: Int) -> Bool {
        for _ in 0..<ticks {
            let r = field.read()
            if r.before != before || r.after != after { return true }
        }
        stalls += 1
        return false
    }
    func toEnd() -> Bool {
        var steps = 0
        while true {
            guard steps < FieldRead.maximumWindows else { return false }
            steps += 1
            let r = field.read()
            if !r.after.isEmpty {
                field.move(utf16: r.after.utf16.count)
                guard waitMove(r.before, r.after, 40) else { return false }
                continue
            }
            guard !r.hasText || !r.before.isEmpty else { return false }
            field.move(utf16: 1)
            if waitMove(r.before, r.after, 12) { continue }
            return field.read().after.isEmpty
        }
    }
    guard toEnd() else { return (nil, stalls) }
    var reader = FieldRead()
    while true {
        guard reader.nextWindow() else { break }
        let r = field.read()
        if !r.before.isEmpty {
            reader.prepend(r.before)
            field.move(utf16: -r.before.utf16.count)
            guard reader.moved(waitMove(r.before, r.after, 40)) else { break }
            continue
        }
        guard !r.hasText || !r.after.isEmpty else { break }
        field.move(utf16: -1)
        if waitMove(r.before, r.after, 12) {
            reader.prepend("\n")
            continue
        }
        let now = field.read()
        reader.foundStart(before: now.before, after: now.after, hasText: now.hasText)
        break
    }
    return (reader.result(returnedToEnd: toEnd()), stalls)
}

do {
    var refusedBefore = 0, refusedNow = 0, fields = 0, savedWaits = 0, comparable = 0
    for paragraphs in 1...vi.count {
        for blanks in [false, true] {
            let source = vi.prefix(paragraphs).joined(separator: blanks ? "\n\n" : "\n")
            for lag in 0...8 {
                for blank in [false, true] {
                    for limit in [100_000, 40] {
                        let name = "read \(paragraphs) đoạn, dòng trống \(blanks), lag \(lag), blank \(blank), limit \(limit)"
                        fields += 1
                        let field = Field(source, lag: lag, blankWhileBusy: blank, limit: limit)
                        let read = readWhole(field)
                        // Two empty lines in a row look the same from either: such a draft is refused, never
                        // read short, and the keyboard does not claim to know where the cursor is.
                        let lines = source.split(separator: "\n", omittingEmptySubsequences: false)
                        let old = readAs119(Field(source, lag: lag, blankWhileBusy: blank, limit: limit))
                        if old.text == nil { refusedBefore += 1 }
                        guard !zip(lines, lines.dropFirst()).contains(where: { $0.isEmpty && $1.isEmpty }) else {
                            refusedNow += 1
                            expect(read.text == nil, "\(name): two empty lines in a row are refused, not guessed (\(read.text?.debugDescription ?? "nil"))")
                            expect(!read.atEnd || field.cursor == field.text.count, "\(name): the cursor is not said to be at the end when it is not")
                            continue
                        }
                        expect(read.text == source, "\(name): the whole text (\(read.text?.debugDescription ?? "nil"))")
                        expect(read.atEnd && field.cursor == field.text.count, "\(name): the cursor is back at the end")
                        if old.text != nil, !blank {
                            comparable += 1
                            savedWaits += old.stalls - read.stalls
                            expect(read.stalls < old.stalls, "\(name): fewer waits than 1.19 (\(read.stalls) vs \(old.stalls))")
                        }
                    }
                }
            }
        }
    }
    print("fields that show nothing on an empty line: of \(fields), 1.19 refused \(refusedBefore), the new walk \(refusedNow); where 1.19 read, the new walk waits \(savedWaits) × 300 ms less over \(comparable) fields")
    expect(refusedBefore > fields / 2 && refusedNow < refusedBefore,
           "in a field that shows nothing on an empty line, 1.19 refused a draft with one (\(refusedBefore)/\(fields), now \(refusedNow))")

    // A field like UIKit's own text view, which shows the line break before the cursor: both read
    // every draft but one with two empty lines in a row, and the new walk waits less.
    var uikitFields = 0, uikitSaved = 0
    for paragraphs in 1...vi.count {
        for blanks in [false, true] {
            let source = vi.prefix(paragraphs).joined(separator: blanks ? "\n\n" : "\n")
            let lines = source.split(separator: "\n", omittingEmptySubsequences: false)
            let twoEmpty = zip(lines, lines.dropFirst()).contains(where: { $0.isEmpty && $1.isEmpty })
            for lag in [0, 2, 5] {
                for limit in [100_000, 40] {
                    let name = "UIKit-like, \(paragraphs) đoạn, dòng trống \(blanks), lag \(lag), limit \(limit)"
                    let field = Field(source, lag: lag, limit: limit)
                    field.showsLineBreak = true
                    let read = readWhole(field)
                    let oldField = Field(source, lag: lag, limit: limit)
                    oldField.showsLineBreak = true
                    let old = readAs119(oldField)
                    if twoEmpty {
                        expect(read.text == nil && old.text == nil, "\(name): two empty lines in a row are refused, as before")
                        expect(!read.atEnd || field.cursor == field.text.count, "\(name): the cursor is not said to be at the end when it is not")
                        continue
                    }
                    uikitFields += 1
                    uikitSaved += old.stalls - read.stalls
                    expect(read.text == source && old.text == source, "\(name): read whole, as 1.19 did (\(read.text?.debugDescription ?? "nil"))")
                    expect(read.atEnd && field.cursor == field.text.count, "\(name): the cursor is back at the end")
                    expect(read.stalls < old.stalls, "\(name): fewer waits than 1.19 (\(read.stalls) vs \(old.stalls))")
                }
            }
        }
    }
    print("UIKit-like fields: the new walk waits \(uikitSaved) × 300 ms less than 1.19 over \(uikitFields) fields")

    // A field that for a moment shows something untrue (CI's simulator once did, and Dịch refused a
    // draft with empty lines): whenever in the walk it happens, and whatever it shows meanwhile, the
    // draft is never read wrong; and read once more, it is read right.
    var glitches = 0, caught = 0, harmless = 0, wrong = 0, refused = 0, misplaced = 0
    for source in ["Chào anh.\n\nEm gửi báo giá nhé.\n\nCảm ơn anh.", "Chào anh, em gửi báo giá nhé.", "Chào anh.\nEm gửi báo giá nhé.",
                   "Chào anh.\n"] {
        for uikit in [true, false] {
            let clean = Field(source)
            clean.showsLineBreak = uikit
            _ = readWhole(clean)
            for kind in 0...4 {
                for length in [1, 2, 13] {
                    for at in 0..<clean.looks {
                        func glitching() -> Field {
                            let field = Field(source)
                            field.showsLineBreak = uikit
                            field.glitchAt = at
                            field.glitchKind = kind
                            field.glitchLength = length
                            return field
                        }
                        let name = "glitch \(kind) × \(length) at look \(at) of \(clean.looks), UIKit-like \(uikit), \(source.debugDescription)"
                        glitches += 1
                        let once = glitching()
                        let first = readWhole(once)
                        // An empty read is refused by the keyboard ("nothing to translate"), not used.
                        if first.text == nil || first.text == "" { caught += 1 } else if first.text == source { harmless += 1 } else {
                            wrong += 1
                            print("WRONG \(name): \(first.text!.debugDescription)")
                        }
                        if first.atEnd, once.cursor != once.text.count { misplaced += 1 }
                        let twice = glitching()
                        let read = readTwice(twice)
                        if let text = read.text, !text.isEmpty, text != source {
                            wrong += 1
                            print("WRONG, read twice, \(name): \(text.debugDescription)")
                        }
                        if read.atEnd, twice.cursor != twice.text.count { misplaced += 1 }
                        // A field that says it is empty at the first look cannot be told from an empty one.
                        if read.text != source, !(kind == 4 && at == 0) {
                            refused += 1
                            print("REFUSED after \(read.attempts) walks, \(name): \(read.text?.debugDescription ?? "nil")")
                        }
                    }
                }
            }
        }
    }
    print("a field that glitches once: \(glitches) walks, \(harmless) read right all the same, \(caught) caught; read once more, \(refused) still refused")
    expect(wrong == 0, "a glitch never has a draft read wrong (\(wrong) of \(glitches))")
    expect(misplaced == 0, "the cursor is never said to be at the end when it is not (\(misplaced))")
    expect(caught > 0, "some glitches do lose the walk its place: \(caught)")
    expect(refused == 0, "read once more, the draft is read right (\(refused) still refused)")
    // A field that shows nothing at all is not read twice.
    let opaqueAgain = Field("Chào anh.", blankWhileBusy: true)
    opaqueAgain.glitchAt = 0
    opaqueAgain.glitchKind = 1
    opaqueAgain.glitchLength = 100_000
    let opaqueRead = readTwice(opaqueAgain)
    expect(opaqueRead.text == nil && opaqueRead.attempts == 1, "a field that shows nothing is refused after one walk")

    let one = readWhole(Field("Chào anh, em gửi báo giá nhé."))
    expect(one.text == "Chào anh, em gửi báo giá nhé." && one.stalls == 2, "one paragraph: two waits, not three (\(one.stalls))")
    let empty = readWhole(Field(""))
    expect(empty.text == "" && empty.stalls == 0 && empty.atEnd, "an empty field is known empty at once (\(empty.stalls) waits)")
    let middle = Field("Dòng một.\nDòng hai.\n\nDòng bốn 😊👍🏽", cursor: 4)
    expect(readWhole(middle).text == middle.whole && middle.cursor == middle.text.count, "a cursor in the middle: read from the end all the same")
    let closing = Field("Chào anh.\n")
    expect(readWhole(closing).text == "Chào anh.\n" && closing.cursor == closing.text.count, "a draft ending in a line break is read")

    // Refused, not guessed: the field never shows where it starts or what it holds.
    final class Opaque { }
    var opaque = FieldWalk()
    var step = opaque.next(before: "", after: "", hasText: true, changed: true)
    var guesses = 0
    while guesses < 50, step != .done(nil, atEnd: false), step != .done(nil, atEnd: true) {
        if case .done = step { break }
        step = opaque.next(before: "", after: "", hasText: true, changed: false)
        guesses += 1
    }
    expect({ if case .done(nil, _) = step { return true } else { return false } }(), "a field that shows nothing is not read (\(step))")
    let twoEmpty = readWhole(Field("Một.\n\n\nHai."))
    expect(twoEmpty.text == nil, "known limit: two empty lines in a row look like the start of the field, so the draft is refused, not cut")
    let leading = readWhole(Field("\nMột."))
    expect(leading.text == nil, "known limit: a first line that is empty is refused, not dropped")

    // The way forward checks the text read on the way back: a field that changed meanwhile is refused.
    var walk = FieldWalk()
    expect(walk.next(before: "abc", after: "", hasText: true, changed: true) == .move(1, wait: 12), "at the end: one step past it")
    expect(walk.next(before: "abc", after: "", hasText: true, changed: false) == .move(-3, wait: 40), "it did not move: the end; back over what is shown")
    expect(walk.next(before: "", after: "abc", hasText: true, changed: true) == .move(-1, wait: 12), "nothing before: one step back")
    expect(walk.next(before: "", after: "abX", hasText: true, changed: false) == .move(3, wait: 40),
           "the field shows other text than was read: the end is looked for the slow way")
    expect(walk.next(before: "abX", after: "", hasText: true, changed: true) == .move(1, wait: 12)
           && walk.next(before: "abX", after: "", hasText: true, changed: false) == .done(nil, atEnd: true),
           "and the read is refused, the cursor at the end")
    // The same on the way forward only: the start was right, a later window is not.
    walk = FieldWalk()
    _ = walk.next(before: "def", after: "", hasText: true, changed: true)
    _ = walk.next(before: "def", after: "", hasText: true, changed: false)
    _ = walk.next(before: "", after: "def", hasText: true, changed: true)
    expect(walk.next(before: "abc", after: "", hasText: true, changed: true) == .move(-3, wait: 40), "a line above: back over it")
    _ = walk.next(before: "", after: "abc", hasText: true, changed: true)
    expect(walk.next(before: "", after: "abc", hasText: true, changed: false) == .move(3, wait: 40), "the start: forward by the count")
    expect(walk.next(before: "abc", after: "", hasText: true, changed: true) == .move(1, wait: 12), "over the line break read")
    expect(walk.next(before: "", after: "dXf", hasText: true, changed: true) == .move(3, wait: 40), "a line that changed meanwhile: the end the slow way")
    _ = walk.next(before: "dXf", after: "", hasText: true, changed: true)
    expect(walk.next(before: "dXf", after: "", hasText: true, changed: false) == .done(nil, atEnd: true), "and the read is refused")
}

// Dịch sends at the tap what the field shows, when that can be the whole message (EarlySend), and
// puts the translation in without a second walk while the field is as it was read (FieldMark).
do {
    func shows(_ field: Field) -> (before: String, after: String) { let r = field.read(); return (r.before, r.after) }
    var send = EarlySend()
    let one = Field("Chào anh, em gửi báo giá nhé.")
    expect(send.text(before: shows(one).before, after: shows(one).after, selected: nil, observedMention: nil) == one.whole,
           "one paragraph, cursor at its end: sent at the tap, and it is the whole field")
    let two = Field("Chào anh.\nEm gửi báo giá nhé.")
    let early = send.text(before: shows(two).before, after: shows(two).after, selected: nil, observedMention: nil)
    expect(early == "Em gửi báo giá nhé." && early != two.whole, "two paragraphs show only the last: the full read finds more")
    send.missed()
    expect(send.held == EarlySend.pause, "a tap that sent less than the field held makes the next ones read first")
    var waited = 0
    while send.text(before: "Xin chào", after: "", selected: nil, observedMention: nil) == nil, waited < 100 { waited += 1 }
    expect(waited == EarlySend.pause && send.held == 0, "after \(EarlySend.pause) taps that read first, Dịch sends at the tap again (\(waited))")
    var tags = EarlySend(held: 3)
    for (before, after, selected, mention, why) in [
        ("@Anh Vương\u{2005}em gửi báo giá", "", nil, nil, "a tag in sight"),
        ("\u{fffc} em gửi báo giá", "", nil, nil, "a native attachment"),
        ("em gửi báo giá", "", nil, "@Anh Vương ", "a tag the host completed earlier"),
        ("em gửi", " báo giá", nil, nil, "text after the cursor"),
        ("em gửi", "", "báo giá", nil, "a selection"),
        ("  \n ", "", nil, nil, "nothing but blanks"),
        ("", "", nil, nil, "nothing shown"),
    ] as [(String, String, String?, String?, String)] {
        expect(tags.text(before: before, after: after, selected: selected, observedMention: mention) == nil && tags.held == 3,
               "\(why): read first, and not counted as a tap that waited")
    }
    expect(EarlySend(held: 999).held == EarlySend.pause && EarlySend(held: -4).held == 0, "a stored count out of range is brought back in")

    // The mark: taken when the full read ends with the cursor at the end of the field.
    for lag in [0, 3] {
        let field = Field("Dòng một.\nDòng hai dài hơn.", lag: lag)
        let text = field.whole
        for _ in 0...lag { _ = field.read() }
        guard let mark = FieldMark(text: text, before: shows(field).before, after: shows(field).after, keys: 7) else {
            expect(false, "a field read to its end gives a mark (lag \(lag))")
            continue
        }
        expect(mark.holds(before: shows(field).before, after: shows(field).after, keys: 7), "untouched: the translation goes in at once (lag \(lag))")
        expect(!mark.holds(before: shows(field).before, after: shows(field).after, keys: 8), "a key pressed since: read again (lag \(lag))")
        field.insert(" Thêm")
        for _ in 0...lag { _ = field.read() }
        expect(!mark.holds(before: shows(field).before, after: shows(field).after, keys: 7), "text pasted at the cursor: read again (lag \(lag))")
        let emptied = Field("", lag: lag)
        expect(!mark.holds(before: shows(emptied).before, after: shows(emptied).after, keys: 7), "the app sent the message and emptied the field: read again")
        let moved = Field(text, cursor: 4, lag: lag)
        expect(!mark.holds(before: shows(moved).before, after: shows(moved).after, keys: 7), "the cursor moved into the text: read again")
    }
    expect(FieldMark(text: "Chào anh", before: "", after: "", keys: 0) == nil, "a field showing nothing gives no mark")
    expect(FieldMark(text: "Chào anh", before: "Chào", after: " anh", keys: 0) == nil, "a cursor not at the end gives no mark")
    expect(FieldMark(text: "Chào anh", before: "Chào anh nhé", after: "", keys: 0) == nil, "a field that already differs from the text read gives no mark")
}

print("\(checks - failures)/\(checks) checks passed")
exit(failures == 0 ? 0 : 1)
