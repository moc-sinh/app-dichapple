import CryptoKit
import Foundation

// The Mac's own rules that need no window and no network: the four models, the amounts, the languages, the shortcuts,
// the encrypted keys. Run by .github/workflows/macos.yml.

var passed = 0
var failed = 0
func expect(_ ok: Bool, _ name: String) {
    if ok { passed += 1 } else { failed += 1; print("FAIL \(name)") }
}

func freshDefaults() -> UserDefaults {
    let suite = "MSTrans.CoreTests." + UUID().uuidString
    return UserDefaults(suiteName: suite)!
}

// MARK: Amounts

func warns(_ source: String, _ translation: String) -> String? { NumberCheck.warning(source: source, translation: translation) }

expect(warns("Giá 2.500 USD một tấn", "每吨2500美元") == nil, "2.500 is 2500")
expect(warns("5万台", "50 nghìn cái") == nil, "5万 is 50 nghìn")
expect(warns("50 nghìn cái", "5万台") == nil, "50 nghìn is 5万")
expect(warns("2 triệu", "200万") == nil, "2 triệu is 200万")
expect(warns("12,5 USD/kg", "12.5美元/公斤") == nil, "12,5 is 12.5")
expect(warns("25 cân nhé", "25斤（12.5公斤）") == nil, "nor one in full-width brackets")
expect(warns("25 cân nhé", "25斤，12.5公斤") == "Kiểm tra lại số: bản dịch có thêm 12.5.", "one added without brackets is told")
expect(warns("25 cân nhé", "25 jin (12.5 kg)") == nil, "an amount explained in brackets is not")
expect(warns("Giá 2.500 USD", "价格2600美元") == "Kiểm tra lại số: tin gốc có 2.500 nhưng bản dịch không có; bản dịch có thêm 2600.", "a wrong price, both ways")
expect(warns("Cont CRSU6124767 đã tới", "集装箱已到") == nil, "a container's code is not an amount")
expect(warns("Anh cần 2 người", "你需要两个人") == nil, "a small number may be written as a word")
expect(warns("ราคา ๒๕๐๐ บาท", "Giá 2.500 baht") == nil, "Thai digits")
expect(warns("共２５００元", "Tổng 2.500 tệ") == nil, "full-width digits")
expect(warns("50 ngh\u{0069}\u{0300}n", "5万") == nil, "decomposed Vietnamese")
expect(warns("", "") == nil && warns("Chào anh", "你好") == nil, "no amounts")
expect(warns("30, 30, 40", "30, 40") == "Kiểm tra lại số: tin gốc có 30 nhưng bản dịch không có.", "the same amount twice is two amounts")

// MARK: The four models

expect(MacMode.allCases.map(\.label) == ["Luna XHigh", "Luna Max", "Terra 6.1 Medium", "Sol 6.2 Medium"], "Windows' names, in its order")
expect(MacMode.lunaMax.engine == TranslationEngine(model: "gpt-6-luna", effort: "max") && MacMode.lunaXHigh.engine.effort == "xhigh"
       && MacMode.terra.engine == TranslationEngine(model: "gpt-6.1-terra", effort: "medium")
       && MacMode.sol.engine == TranslationEngine(model: "gpt-6.2-sol", effort: "medium"), "what is sent")
do {
    let defaults = freshDefaults()
    expect(MacMode.current(in: defaults) == .sol, "nothing chosen: Sol 6.2")
    defaults.set("gpt-6.1-sol", forKey: SharedStore.Key.model)
    expect(MacMode.current(in: defaults) == .sol, "Sol 6.1 becomes Sol 6.2")
    defaults.set("gpt-6-luna", forKey: SharedStore.Key.model)
    expect(MacMode.current(in: defaults) == .lunaXHigh, "Luna stays Luna")
    for mode in MacMode.allCases {
        MacMode.choose(mode, in: defaults)
        expect(MacMode.current(in: defaults) == mode, "\(mode) kept")
        expect(TranslationModel(rawValue: defaults.string(forKey: SharedStore.Key.model) ?? "") == mode.spoken, "\(mode): Hội thoại keeps a model it knows")
    }
}
let usage = TokenUsage(input: 1_000, cachedInput: 200, output: 234)
// 800 fresh at 2, 200 cached at 0.1, 234 written at 10, in millionths of a dollar.
let solPrice: Double = 3_960.0 / 1_000_000.0
expect(abs(MacMode.sol.dollars(usage) - solPrice) < 1e-12, "Sol's price")

// MARK: Báo cáo

do {
    let defaults = freshDefaults()
    let noon = DateComponents(calendar: Calendar(identifier: .gregorian), year: 2026, month: 12, day: 28, hour: 12).date!
    func ago(_ days: Double) -> Date { noon.addingTimeInterval(-86_400 * days) }
    UsageReport.add(.sol, usage, at: noon, in: defaults)
    UsageReport.add(.lunaMax, nil, at: noon, in: defaults)
    UsageReport.add(.sol, usage, at: ago(6), in: defaults)
    UsageReport.add(.sol, usage, at: ago(8), in: defaults)
    UsageReport.add(.sol, usage, at: ago(40), in: defaults)
    let today = UsageReport.lines(.today, at: noon, in: defaults)
    expect(today[.sol] == UsageReport.Line(messages: 1, tokens: 1_234, dollars: MacMode.sol.dollars(usage)), "one message, its tokens and its price")
    expect(today[.lunaMax] == UsageReport.Line(messages: 1, tokens: 0, dollars: 0), "no usage told: counted, no price made up")
    expect(today[.terra] == nil, "a model not used is not listed")
    expect(UsageReport.total(.week, at: noon, in: defaults).messages == 3, "seven days, today included")
    expect(UsageReport.total(.month, at: noon, in: defaults).messages == 4, "this month, not the one before")
    expect(UsageReport.latest(in: defaults).count == 5 && UsageReport.latest(in: defaults).first?.date == ago(40), "the latest added is first")
    expect(UsageReport.latest(in: defaults)[3].tokens == nil, "tokens not told are not zero")
    for day in 0..<80 { UsageReport.add(.terra, usage, at: noon.addingTimeInterval(86_400 * Double(day)), in: defaults) }
    expect(UsageReport.latest(in: defaults).count == UsageReport.latestShown, "only the latest are listed")
    expect(UsageReport.total(.today, at: noon, in: defaults).messages == 0, "days long past are dropped")
    expect(UsageReport.dong(0.00396) == "103 đ" && UsageReport.dong(0.0001) == "2,6 đ" && UsageReport.dong(0) == "0 đ", "đồng: \(UsageReport.dong(0.00396)) \(UsageReport.dong(0.0001))")
    expect(UsageReport.number(1_234_567) == "1.234.567", "thousands with dots")
}

// MARK: Line breaks told twice (Safari)

expect("A\n\nB".doublesLineBreaks(of: "A\nB"), "paragraphs told with an empty line between them")
expect("A\n\n\n\nB\n".doublesLineBreaks(of: "A\n\nB"), "an empty line the user left, told twice as well")
expect(!"A\n\nB".doublesLineBreaks(of: "A\n\nB"), "an empty line that is there stays")
expect(!"A\nB".doublesLineBreaks(of: "A\nB") && !"A\nB".doublesLineBreaks(of: "A\n\nB") && !"A\n\nB".doublesLineBreaks(of: "A B"), "nothing else is taken for it")

// MARK: Languages

expect(Set(Language.forText.map(\.code)).count == Language.forText.count, "each language once")
// Windows 1.20.1's list, by its codes (zh-Hans is zh here); Vietnamese is what messages are translated from.
let windows = "en zh zh-Hant ar bn bg hr cs da nl et fi fr de el gu he hi hu id it ja kn km ko lo lt lv ms ml mr no fa pl pt-BR pt-PT ro ru sr sk sl es sv ta te th tr uk ur"
expect(Set(windows.split(separator: " ").map(String.init)) == Set(Language.forText.map(\.code)), "Windows' languages")
expect(Language.textTarget(code: "it", context: []).englishName == "Italian", "a language chosen from the longer list")
expect(Language.textTarget(code: "xx", context: []).code == Language.all[0].code, "a code unknown: Chinese, as before")
do {
    let last = SharedStore.lastPartnerCode
    defer {
        SharedStore.lastPartnerCode = last
        SharedStore.defaults.removeObject(forKey: "macLastTextCode")
    }
    Language.lastTextCode = "en"
    let italian = [ChatLine(side: .partner, text: "Buongiorno, quanto costa il trasporto fino al porto di Genova?", date: Date())]
    expect(Language.textTarget(code: Language.autoCode, context: italian).code == "it", "auto: an Italian partner")
    expect(Language.textTarget(code: Language.autoCode, context: []).code == "it", "auto: remembered")
    expect(SharedStore.lastPartnerCode == "en", "Hội thoại, which has no Italian, keeps English")
    let norwegian = [ChatLine(side: .partner, text: "Hei, når kan dere levere varene til havnen i Bergen? Vi trenger dem før fredag.", date: Date())]
    expect(Language.textTarget(code: Language.autoCode, context: norwegian).code == "no", "auto: Norwegian by the name it has here")
}

// MARK: Shortcuts

do {
    let defaults = freshDefaults()
    let keys = HotKeys(defaults: defaults)
    expect(HotKeys.Slot.allCases.map { keys.shortcut($0).label } == ["⌃⌥D", "⌃⌥S", "⌃⌥H"], "the standard keys")
    let new = Shortcut(keyCode: 17, flags: [.control, .option], characters: "t")!
    expect(new.label == "⌃⌥T" && keys.change(.read, to: new) == nil && keys.shortcut(.read) == new, "changed and kept")
    expect(HotKeys(defaults: defaults).shortcut(.read) == new, "kept for the next launch")
    expect(keys.change(.write, to: new)?.contains("Đọc tin") == true && keys.shortcut(.write).label == "⌃⌥S", "not two actions on the same keys")
    expect(Shortcut(keyCode: 8, flags: [.command], characters: "c")!.problem != nil, "⌘C stays every app's own")
    expect(Shortcut(keyCode: 2, flags: [.option], characters: "d")!.problem != nil, "⌥D types a letter")
    expect(Shortcut(keyCode: 21, flags: [.command, .shift], characters: "4")!.problem != nil, "⇧⌘4 is the screenshot")
    expect(Shortcut(keyCode: 126, flags: [.control, .option], characters: "\u{F700}") == nil, "an arrow writes nothing")
    defaults.set(Data("broken".utf8), forKey: HotKeys.Slot.read.storageKey)
    expect(keys.shortcut(.read).label == "⌃⌥D", "unreadable settings: the standard keys")
}

// MARK: The encrypted keys

do {
    let store = freshDefaults()
    let key = SymmetricKey(size: .bits256)
    var made = false
    let vault = MacVault { create in
        if create { made = true }
        return made ? .key(key) : .missing
    }
    let name = SharedStore.Key.apiKey
    expect(vault.read(name, from: store) == nil && !vault.locked, "no key yet: not locked")

    store.set("sk-fixture-old", forKey: name)
    expect(vault.read(name, from: store) == "sk-fixture-old", "a key from before 1.6.0 is read")
    expect(store.object(forKey: name) == nil && store.data(forKey: MacVault.sealedName(name)) != nil, "and encrypted")
    let sealed = store.data(forKey: MacVault.sealedName(name)) ?? Data()
    expect(sealed.range(of: Data("fixture".utf8)) == nil, "the key's letters are not in what is stored")
    expect(vault.read(name, from: store) == "sk-fixture-old", "read again")
    expect(vault.write("sk-fixture-new", for: name, in: store) && vault.read(name, from: store) == "sk-fixture-new", "changed")
    expect(vault.write(nil, for: name, in: store) && vault.read(name, from: store) == nil, "removed")

    // macOS does not let the new version read the master key.
    _ = vault.write("sk-fixture-new", for: name, in: store)
    var allowed = false
    var asked = 0
    let next = MacVault { _ in
        asked += 1
        return allowed ? .key(key) : .denied
    }
    expect(next.read(name, from: store) == nil && next.locked, "refused: locked, not empty")
    _ = next.read(name, from: store)
    expect(asked == 1, "macOS asks once, not at every read")
    expect(!next.write("other", for: name, in: store), "nothing is written over a key that cannot be read")
    expect(!next.write("", for: name, in: store) && next.holds(name, in: store), "a box emptied while locked does not delete the key")
    allowed = true
    next.retry()
    expect(next.read(name, from: store) == "sk-fixture-new" && !next.locked, "allowed after all: the key is still there")

    // 1.5.0 used again for a while wrote a plain key beside the encrypted one: the plain one is newer.
    store.set("sk-fixture-newest", forKey: name)
    expect(next.read(name, from: store) == "sk-fixture-newest" && store.object(forKey: name) == nil
           && next.read(name, from: store) == "sk-fixture-newest", "a key written by an older version wins")

    // The Keychain was reset: said so, nothing thrown away until the user says so.
    let reset = MacVault { create in create ? .key(SymmetricKey(size: .bits256)) : .missing }
    expect(reset.read(name, from: store) == nil && reset.trouble == .lost && reset.holds(name, in: store), "a master key gone: told, kept")
    reset.forget(in: store)
    expect(!reset.holds(name, in: store) && reset.trouble == nil, "given up when the user says so")

    // Refused before anything was ever encrypted: the plain key goes on working.
    let old = freshDefaults()
    old.set("sk-fixture-plain", forKey: name)
    let never = MacVault { _ in .denied }
    expect(never.read(name, from: old) == "sk-fixture-plain" && old.string(forKey: name) == "sk-fixture-plain", "a plain key is never lost")
}

// The approval survives a refused Keychain: no new secret, no question to the owner's server.
do {
    let store = freshDefaults()
    let key = SymmetricKey(size: .bits256)
    SharedStore.vault = MacVault { _ in .key(key) }
    SharedStore.writeSecret("fixture-secret", for: Access.Key.secret, in: store)
    store.set("fixture-device", forKey: Access.Key.device)
    store.set(Access.State.approved.rawValue, forKey: Access.Key.state)
    let before = store.data(forKey: MacVault.sealedName(Access.Key.secret))
    SharedStore.vault = MacVault { _ in .denied }
    var calls = 0
    let access = Access(defaults: store, url: "https://example.invalid/exec", transport: { _ in calls += 1; return (Data(), 500) })
    let answer = await access.refresh()
    if case .failed = answer {} else { expect(false, "locked: refresh says it failed") }
    expect(calls == 0 && access.state == .approved, "locked: the server is not asked and the approval stays")
    expect(store.data(forKey: MacVault.sealedName(Access.Key.secret)) == before && store.string(forKey: Access.Key.device) == "fixture-device",
           "locked: this Mac's secret is not replaced")

    // Refused, but this Mac's secret is still plain (from 1.5.0): the approval goes on being checked.
    let old = freshDefaults()
    old.set("fixture-secret", forKey: Access.Key.secret)
    old.set("fixture-device", forKey: Access.Key.device)
    old.set(Access.State.approved.rawValue, forKey: Access.Key.state)
    let plain = Access(defaults: old, url: "https://example.invalid/exec", transport: { _ in calls += 1; return (Data(), 500) })
    _ = await plain.refresh()
    expect(calls == 1 && old.string(forKey: Access.Key.secret) == "fixture-secret", "refused with a plain secret: still asked")
    SharedStore.vault = nil
}

// The chat apps, and what ⌘A may take in them.
do {
    expect(ChatApp(bundle: "com.vng.zalo") == .zalo && ChatApp(bundle: "com.tencent.xinWeChat") == .weChat
           && ChatApp(bundle: "net.whatsapp.WhatsApp") == .whatsApp && ChatApp(bundle: "com.google.Chrome") == nil && ChatApp(bundle: nil) == nil, "chat apps")
    expect(!ChatApp.zalo.mayUseKeys(focusedRole: "AXWebArea") && !ChatApp.zalo.mayUseKeys(focusedRole: "AXButton")
           && ChatApp.zalo.mayUseKeys(focusedRole: nil), "Zalo says when no box is written in")
    expect(ChatApp.weChat.mayUseKeys(focusedRole: nil) && ChatApp.weChat.mayUseKeys(focusedRole: "AXTextArea")
           && ChatApp.whatsApp.mayUseKeys(focusedRole: "AXGroup"), "WeChat and WhatsApp may not")
    for text in ["@Lan xem giúp anh", "Chào @Nguyễn Văn A", "nhờ\n@all", "a \u{FFFC} b"] { expect(text.mentionsSomeone, "mentions: \(text)") }
    for text in ["10 tấn @ 2.500 USD", "giá @2500", "gửi lan@example.com nhé", "không có gì"] { expect(!text.mentionsSomeone, "no mention: \(text)") }
    expect(!String(repeating: "a\n", count: 19).isTooTallForDraft && String(repeating: "a\n", count: 20).isTooTallForDraft, "a draft is at most 20 lines")
}

// The real Keychain, under a name of its own.
do {
    let service = "MSTrans.CoreTests." + UUID().uuidString
    defer { KeychainMasterKey.remove(service: service, account: "test") }
    if case .missing = KeychainMasterKey.read(service: service, account: "test", create: false) {} else { expect(false, "Keychain: none yet") }
    if case .key(let first) = KeychainMasterKey.read(service: service, account: "test", create: true),
       case .key(let again) = KeychainMasterKey.read(service: service, account: "test", create: true) {
        expect(first == again, "Keychain: the same master key every time")
    } else {
        expect(false, "Keychain: made and read back")
    }
}

print("Mac core: \(passed) passed, \(failed) failed")
exit(failed == 0 ? 0 : 1)
