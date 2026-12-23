// A translation streamed from OpenAI (Translator with `progress`): the server-sent events read as
// they come (`ResponseStream`), and the translation read out of its JSON while it is being written
// (`Prompt.partialTranslation`), so it can go in the chat before the meaning check after it.
import Foundation

var failures = 0, checks = 0
func expect(_ ok: Bool, _ what: @autoclosure () -> String) {
    checks += 1
    if !ok { failures += 1; print("FAIL:", what()) }
}

func json(_ object: Any) -> String {
    String(data: try! JSONSerialization.data(withJSONObject: object, options: .sortedKeys), encoding: .utf8)!
}

// MARK: The translation read while its JSON is written

let answers: [(String, String?)] = [
    ("您好，我把本月冷冻榴莲的报价再发给您。\n海防FOB价格为每公斤3.2美元。", "Chào anh, em gửi lại báo giá sầu riêng đông lạnh tháng này."),
    ("He said \"OK\" — 50% off \\ C:\\path\t tab", nil),
    ("Emoji 😊👍🏽 and 𠜎 (beyond the first plane)", "Biểu tượng 😊"),
    ("", "trống"),
    ("  spaces around  ", nil),
]
for (translation, meaning) in answers {
    var object: [String: Any] = ["translation": translation]
    if let meaning { object[Prompt.meaningKey] = meaning }
    // As the model writes it: one key after the other, in the schema's order.
    var written = json(object)
    // And with the escapes OpenAI uses for anything beyond ASCII now and then.
    let escaped = written.unicodeScalars.map { $0.isASCII || $0.value > 0xFFFF ? String($0) : String(format: "\\u%04x", $0.value) }.joined()
    let utf16Escaped: String = {
        var out = ""
        for unit in written.utf16 {
            out += unit < 0x80 ? String(UnicodeScalar(UInt8(unit))) : String(format: "\\u%04x", unit)
        }
        return out
    }()
    for variant in [written, escaped, utf16Escaped, written.replacingOccurrences(of: "\":\"", with: "\" : \"")] {
        written = variant
        var completeAt: Int?
        var last = ""
        var characters: [Character] = []
        for character in written {
            characters.append(character)
            let soFar = String(characters)
            guard let partial = Prompt.partialTranslation(soFar) else {
                expect(last.isEmpty, "the translation went away: \(soFar.debugDescription)")
                continue
            }
            if !partial.complete {
                // Never more than what the final translation starts with (a character may be cut in two:
                // 👍 of 👍🏽).
                expect(translation.unicodeScalars.starts(with: partial.text.unicodeScalars), "partial \(partial.text.debugDescription) of \(translation.debugDescription)")
                last = partial.text
            } else if completeAt == nil {
                completeAt = characters.count
                expect(partial.text == translation.trimmingCharacters(in: .whitespacesAndNewlines),
                       "whole: \(partial.text.debugDescription) vs \(translation.debugDescription)")
            }
        }
        // Whole before the meaning check began (which is what saves the wait).
        let before = written.range(of: "\"\(Prompt.meaningKey)\"").map { written.distance(from: written.startIndex, to: $0.lowerBound) }
        expect(completeAt != nil, "never whole: \(written)")
        if let before, let completeAt { expect(completeAt <= before + 1, "whole only after the meaning began") }
    }
}
expect(Prompt.partialTranslation("") == nil, "empty")
expect(Prompt.partialTranslation("{") == nil, "brace only")
expect(Prompt.partialTranslation("{\"transla") == nil, "key not whole")
expect(Prompt.partialTranslation("{\"translation\":") == nil, "no value yet")
expect(Prompt.partialTranslation("{\"translation\":\"") ?? ("x", true) == ("", false), "value begun")
expect(Prompt.partialTranslation("{\"translation\":\"ab\\") ?? ("x", true) == ("ab", false), "escape not whole")
expect(Prompt.partialTranslation("{\"translation\":\"ab\\u00") ?? ("x", true) == ("ab", false), "unicode escape not whole")
expect(Prompt.partialTranslation("{\"translation\":\"\\ud83d\\ude0a\"") ?? ("x", false) == ("😊", true), "surrogate pair")
expect(Prompt.partialTranslation("{\"translation\":\"\\ud83d") ?? ("x", true) == ("", false), "surrogate pair not whole")
expect(Prompt.partialTranslation("Xin chào") == nil, "not JSON (a model without the format)")
// The meaning check's key starts like the translation's: never taken for it.
expect(Prompt.partialTranslation("{\"translation_back_vi\":\"Chào\"") == nil, "meaning first is not the translation")
expect(Prompt.partialTranslation("{\"translation\":\"Hi\",\"translation_back_vi\":\"Chào\"}") ?? ("x", false) == ("Hi", true), "both")

// MARK: Legacy notes remain readable; new Luna text requests use native reasoning instead

// Sorted keys put the notes first: while they are written nothing is shown, then the translation as before.
let notes = "User = em (I), partner = anh (you). \"2tr5\" = 2,500,000 VND; thứ 6 = Friday; chưa = not yet \\ {braces}"
let withNotes = json([Prompt.notesKey: notes, "translation": "Hi, we have not received the 2,500,000 VND yet.",
                      Prompt.meaningKey: "Chào anh, bên em chưa nhận được 2.500.000 đồng."])
expect(withNotes.hasPrefix("{\"\(Prompt.notesKey)\""), "the notes come first: \(withNotes)")
var shownBeforeTranslation = false
var wholeTranslation: String?
for end in withNotes.indices {
    let soFar = String(withNotes[...end])
    guard let partial = Prompt.partialTranslation(soFar) else { continue }
    if soFar.range(of: "\"translation\"") == nil { shownBeforeTranslation = true }
    if partial.complete, wholeTranslation == nil { wholeTranslation = partial.text }
}
expect(!shownBeforeTranslation, "nothing of the notes is taken for the translation")
expect(wholeTranslation == "Hi, we have not received the 2,500,000 VND yet.", "the translation after the notes: \(wholeTranslation ?? "nil")")

let notesSchema = Prompt.schema(meaning: true, notes: true)
expect(notesSchema["required"] as? [String] == [Prompt.notesKey, "translation", Prompt.meaningKey], "notes, translation, meaning")
let notesSchemaText = json(notesSchema)
expect(notesSchemaText.range(of: "\"\(Prompt.notesKey)\"")!.lowerBound < notesSchemaText.range(of: "\"translation\"")!.lowerBound,
       "the notes before the translation in the schema sent")
expect(Prompt.notesKey < "translation", "the notes key sorts first")
expect(!(Prompt.schema(meaning: true)["properties"] as! [String: Any]).keys.contains(Prompt.notesKey), "no notes unless asked")
expect(Prompt.schema(meaning: false, notes: true)["required"] as? [String] == [Prompt.notesKey, "translation"], "notes without meaning")

// MARK: What the model is told about Vietnamese chat, and Lao and Khmer

let english = Prompt.outgoing(target: Language.named("en")!)
for rule in ["thứ Sáu (thứ 6, T6) = Friday", "\"2tr5\" = 2,500,000", "chưa is \"not yet\"", "Anh gửi em báo giá nhé",
             "15/12 = 15 December", "lít or xị = 100,000", "\"chưa chốt\" is not a refusal"] {
    expect(english.contains(rule), "outgoing prompt has: \(rule)")
}
expect(!english.contains("fill it first") && english.contains("no analysis or explanation"),
       "written translation relies on native reasoning without synthetic working notes")
expect(TranslationModel.luna.textReasoningEffort == "high" && TranslationModel.luna.reasoningEffort == "none",
       "high effort for text leaves realtime speech effort unchanged")
// Close to the words typed, each in the exactly right word (the owner's standard, 12/2026), both ways and in speech;
// the back-translation mirrors the translation, never the user's own message.
for prompt in [english, Prompt.incoming(), Prompt.meeting()] {
    expect(prompt.contains("Translate what was written, not what could have been written")
           && prompt.contains("the standard IELTS calls band 9") && prompt.contains("Exact does not mean elaborate")
           && !prompt.contains("word for word"), "close to the source wording, exact word choice")
}
expect(english.contains("Follow the user's own wording") && english.contains("Register: \(SharedStore.tone.instruction)"),
       "outgoing: the user's own wording, the tone as a register")
expect(english.contains("Work only from your translation") && english.contains("must show that difference as it is"),
       "the back-translation shows what the partner will read")
expect(Prompt.incoming().contains("Stay close to what the partner wrote") && Prompt.meeting().contains("Stay close to what the speaker said"),
       "into Vietnamese: close to what was written or said")
expect(Prompt.spoken(into: "English").contains("as close to their own words as speech allows"), "speech: the speaker's own words")
let lao = Prompt.outgoing(target: Language.named("lo")!)
expect(lao.contains("into Lao.") && lao.contains("ອ້າຍ/ເອື້ອຍ/ນ້ອງ") && lao.contains("ordinary digits"), "Lao guidance")
let khmer = Prompt.outgoing(target: Language.named("km")!)
expect(khmer.contains("into Khmer (Cambodian).") && khmer.contains("បង") && khmer.contains("ចាស"), "Khmer guidance")
expect(Prompt.incoming().contains("kíp") && Prompt.incoming().contains("Phnôm Pênh"), "Lao and Khmer money and places into Vietnamese")
expect(Language.named("lo")?.name == "tiếng Lào" && Language.named("km")?.label == "ខ្មែរ", "Lao and Khmer in the list")

// MARK: The events

let created = json(["type": "response.created", "sequence_number": 0, "response": ["status": "in_progress"]])
func delta(_ text: String, _ n: Int) -> String {
    json(["type": "response.output_text.delta", "delta": text, "item_id": "msg_1", "output_index": 1, "content_index": 0,
          "logprobs": [Any](), "sequence_number": n])
}
let finalOutput = "{\"translation\":\"Hello\",\"translation_back_vi\":\"Xin chào\"}"
let completed = json(["type": "response.completed", "sequence_number": 9, "response": [
    "status": "completed",
    "output": [["type": "reasoning", "summary": [Any]()],
               ["type": "message", "content": [["type": "output_text", "text": finalOutput]]]],
    "usage": ["input_tokens": 120, "input_tokens_details": ["cached_tokens": 0], "output_tokens": 30],
]])
var stream = ResponseStream()
var grown: [String] = []
let lines = ["event: response.created", "data: " + created, "",
             "event: response.output_text.delta", "data: " + delta("{\"translation\":\"Hel", 1), "",
             ": a comment line", "data: " + delta("lo\",\"translation_back_vi\":\"Xin", 2), "",
             "data:" + delta(" chào\"}", 3), "", "event: response.completed", "data: " + completed, ""]
for line in lines where stream.feed(line) { grown.append(stream.text) }
expect(grown == ["{\"translation\":\"Hel", "{\"translation\":\"Hello\",\"translation_back_vi\":\"Xin", finalOutput],
       "text as it grows: \(grown)")
expect(stream.response?["status"] as? String == "completed", "the whole response")
expect(TokenUsage.from(stream.response ?? [:]) == TokenUsage(input: 120, cachedInput: 0, output: 30), "usage")
expect(stream.failure == nil, "no failure")

var failed = ResponseStream()
_ = failed.feed("data: " + json(["type": "response.failed", "response": ["status": "failed", "error": ["code": "server_error", "message": "x"]]]))
expect(failed.failure?["code"] as? String == "server_error", "failed response")
var errored = ResponseStream()
_ = errored.feed("data: " + json(["type": "error", "code": "rate_limit_exceeded", "message": "slow down", "param": NSNull()]))
expect(errored.failure?["code"] as? String == "rate_limit_exceeded", "error event")
var incomplete = ResponseStream()
_ = incomplete.feed("data: " + json(["type": "response.incomplete", "response": ["status": "incomplete"]]))
expect(incomplete.response?["status"] as? String == "incomplete", "incomplete response kept")
var junk = ResponseStream()
expect(!junk.feed("data: [DONE]") && !junk.feed("data: {not json") && junk.response == nil, "junk ignored")

print("Stream: \(checks - failures)/\(checks) checks passed")
exit(failures == 0 ? 0 : 1)
