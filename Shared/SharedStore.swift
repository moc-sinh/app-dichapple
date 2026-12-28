import Foundation
#if os(iOS)
import Security
#endif

enum LocalEmail {
    static func suffix(_ email: String, before: String?, after: String?, selected: Bool) -> String? {
        guard !selected, let before, after == "", email.lowercased().hasPrefix(before.lowercased()),
              email.count > before.count else { return nil }
        return String(email.dropFirst(before.count))
    }
}

/// One chat message used as translation context.
struct ChatLine: Codable, Equatable {
    enum Side: String, Codable { case partner, me }
    var side: Side
    var text: String
    var date: Date
}

/// Keeps secrets encrypted in the preferences.
protocol SecretVault: AnyObject {
    var locked: Bool { get }
    func holds(_ name: String, in store: UserDefaults) -> Bool
    func read(_ name: String, from store: UserDefaults) -> String?
    func write(_ value: String?, for name: String, in store: UserDefaults) -> Bool
}

/// Settings and context shared by the app and the keyboard (App Group).
enum SharedStore {
    #if os(macOS)
    /// The Mac app has no keyboard to share with: its own preferences (an App Group outside the
    /// sandbox would make macOS ask the user about "data from other apps").
    static let defaults = UserDefaults.standard
    #else
    static let defaults = UserDefaults(suiteName: Config.appGroup) ?? .standard
    #endif

    enum Key {
        static let apiKey = "apiKey"
        static let sonioxKey = "sonioxKey"
        static let googleKey = "googleKey"
        /// The keys the owner hands to the phones he approves (see `Access`), apart from the user's own.
        static let ownerApiKey = "ownerApiKey"
        static let ownerSonioxKey = "ownerSonioxKey"
        static let ownerGoogleKey = "ownerGoogleKey"
        static let model = "model"
        static let targetCode = "targetCode"
        static let lastPartnerCode = "lastPartnerCode"
        static let tone = "tone"
        static let profile = "profile"
        static let addressing = "addressing"
        static let gender = "gender"
        static let glossary = "glossary"
        static let checkMeaning = "checkMeaning"
        /// A new key: a copied message is translated by itself unless turned off (the user wants it on).
        static let instantIncoming = "autoTranslateCopied"
        static let haptics = "haptics"
        static let memory = "memory"
        static let incomingCache = "incomingCache"
        static let keyboardHasFullAccess = "keyboardHasFullAccess"
        static let handledPasteboard = "handledPasteboard"
        static let keyboardStage = "keyboardStage"
        static let keyboardStageAt = "keyboardStageAt"
        static let contextClearedAt = "contextClearedAt"
        static let typingLog = "typingLog"
        static let typesOnTouchDown = "typesOnTouchDown"
        static let keySounds = "keySounds"
        static let keyPopups = "keyPopups"
        static let keyboardSize = "keyboardSize"
    }

    // MARK: Credentials

    #if !os(iOS)
    /// Where the Mac app keeps its keys encrypted (`MacVault`), set as it starts; none in the tests.
    static var vault: SecretVault?
    #endif

    /// Some key is there but cannot be read now (macOS was not allowed to open it).
    static var secretsLocked: Bool {
        #if os(iOS)
        return false
        #else
        return vault?.locked ?? false
        #endif
    }

    /// This one is there but cannot be read now: never replace it.
    static func isUnreadable(_ name: String, in store: UserDefaults = defaults) -> Bool {
        #if os(iOS)
        return false
        #else
        guard let vault, vault.holds(name, in: store) else { return false }
        return vault.read(name, from: store) == nil
        #endif
    }

    #if os(iOS)
    private static func query(_ name: String) -> [String: Any] {
        var q: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: "vn.mocsinh.mstrans.local.v1",
            kSecAttrAccount as String: name,
            kSecAttrSynchronizable as String: false
        ]
        // A re-signer may omit App Groups. In that case use this target's private Keychain.
        if FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: Config.appGroup) != nil {
            q[kSecAttrAccessGroup as String] = Config.appGroup
        }
        return q
    }
    #endif

    static func readSecret(_ name: String, from store: UserDefaults = defaults) -> String? {
        #if os(iOS)
        var q = query(name)
        q[kSecReturnData as String] = true
        var result: CFTypeRef?
        let status = SecItemCopyMatching(q as CFDictionary, &result)
        if status == errSecSuccess, let data = result as? Data { return String(data: data, encoding: .utf8) }
        guard status == errSecItemNotFound, let legacy = store.string(forKey: name) else { return nil }
        writeSecret(legacy, for: name, in: store)
        return legacy
        #else
        if let vault { return vault.read(name, from: store) }
        return store.string(forKey: name)
        #endif
    }

    @discardableResult
    static func writeSecret(_ value: String?, for name: String, in store: UserDefaults = defaults) -> Bool {
        #if os(iOS)
        let q = query(name)
        if let value, !value.isEmpty {
            let attrs: [String: Any] = [kSecValueData as String: Data(value.utf8),
                                        kSecAttrAccessible as String: name == "emailSuggestions"
                                            ? kSecAttrAccessibleWhenUnlockedThisDeviceOnly
                                            : kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly]
            var status = SecItemUpdate(q as CFDictionary, attrs as CFDictionary)
            if status == errSecItemNotFound {
                status = SecItemAdd(q.merging(attrs) { _, new in new } as CFDictionary, nil)
            }
            guard status == errSecSuccess else { return false }
        } else {
            let status = SecItemDelete(q as CFDictionary)
            guard status == errSecSuccess || status == errSecItemNotFound else { return false }
        }
        store.removeObject(forKey: name)
        #else
        if let vault { return vault.write(value, for: name, in: store) }
        store.set(value, forKey: name)
        #endif
        return true
    }

    static var savedEmails: [String] {
        readSecret("emailSuggestions")?.split(separator: "\n").map(String.init) ?? []
    }

    // MARK: Settings

    /// The OpenAI key, kept in the App Group container on this iPhone only: the user's own, or else
    /// the one the owner handed out with his approval (`Access`). Setting it sets the user's own.
    static var apiKey: String? {
        get { key(Key.apiKey) ?? key(Key.ownerApiKey) }
        set { writeSecret(newValue, for: Key.apiKey) }
    }

    /// The Soniox key (the Hội thoại tab's cheapest live translation), on this iPhone only.
    static var sonioxKey: String? {
        get { key(Key.sonioxKey) ?? key(Key.ownerSonioxKey) }
        set { writeSecret(newValue, for: Key.sonioxKey) }
    }

    /// The Google Cloud key (Google's voices in the Hội thoại tab), on this iPhone only.
    static var googleKey: String? {
        get { key(Key.googleKey) ?? key(Key.ownerGoogleKey) }
        set { writeSecret(newValue, for: Key.googleKey) }
    }

    /// The owner handed out this key (Cài đặt says so: the user need not paste one).
    static func ownerGave(_ name: String) -> Bool { key(name) != nil }

    private static func key(_ name: String) -> String? {
        let key = readSecret(name)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        return key.isEmpty ? nil : key
    }

    static var model: TranslationModel {
        TranslationModel(rawValue: defaults.string(forKey: Key.model) ?? "") ?? .sol
    }

    /// A language code, or `Language.autoCode` to follow the partner's language.
    static var targetCode: String {
        get { defaults.string(forKey: Key.targetCode) ?? Language.autoCode }
        set { defaults.set(newValue, forKey: Key.targetCode) }
    }

    /// The partner language seen most recently, used when "auto" has no context yet.
    static var lastPartnerCode: String {
        get { defaults.string(forKey: Key.lastPartnerCode) ?? "zh" }
        set { defaults.set(newValue, forKey: Key.lastPartnerCode) }
    }

    static var tone: Tone { Tone(rawValue: defaults.integer(forKey: Key.tone)) ?? .polite }
    static var profile: String { defaults.string(forKey: Key.profile) ?? "" }
    static var addressing: String { defaults.string(forKey: Key.addressing) ?? "" }
    /// 0 not given, 1 male, 2 female. Some languages (Thai, Japanese, Vietnamese) word things by gender.
    static var gender: Int { defaults.integer(forKey: Key.gender) }
    static var glossary: String { defaults.string(forKey: Key.glossary) ?? "" }
    static var checkMeaning: Bool { defaults.object(forKey: Key.checkMeaning) as? Bool ?? true }
    /// Read the copied message as the keyboard opens, no tap. Needs paste permission set to
    /// "Allow" for MSTrans, or iOS asks every time.
    static var instantIncoming: Bool { defaults.object(forKey: Key.instantIncoming) as? Bool ?? true }
    static var haptics: Bool { defaults.object(forKey: Key.haptics) as? Bool ?? true }
    /// Keys type as the finger lands (see `KeyboardLayoutView.typesOnTouchDown`); off, as the
    /// finger lifts, like the Apple keyboard.
    static var typesOnTouchDown: Bool { defaults.object(forKey: Key.typesOnTouchDown) as? Bool ?? true }
    /// Key sounds. With Full Access the keyboard plays them itself, so iOS's keyboard sound
    /// setting does not reach it; this one does (and the silent switch mutes them).
    static var keySounds: Bool { defaults.object(forKey: Key.keySounds) as? Bool ?? true }
    /// The enlarged letter above a pressed key (see `KeyboardLayoutView.showsPopups`); off by
    /// default, the key lights up instead, like the Apple keyboard with Character Preview off.
    static var keyPopups: Bool { defaults.bool(forKey: Key.keyPopups) }
    static var keyboardSize: KeyboardSize {
        KeyboardSize(rawValue: defaults.object(forKey: Key.keyboardSize) as? Int ?? KeyboardSize.medium.rawValue) ?? .medium
    }

    // MARK: State

    static var keyboardHasFullAccess: Bool {
        get { defaults.bool(forKey: Key.keyboardHasFullAccess) }
        set { defaults.set(newValue, forKey: Key.keyboardHasFullAccess) }
    }
    /// How far the keyboard got the last time iOS started it, for the app's diagnostics.
    static func noteKeyboard(_ stage: String) {
        defaults.set(stage, forKey: Key.keyboardStage)
        defaults.set(Date(), forKey: Key.keyboardStageAt)
    }

    static var keyboardStage: (stage: String, at: Date)? {
        guard let stage = defaults.string(forKey: Key.keyboardStage),
              let at = defaults.object(forKey: Key.keyboardStageAt) as? Date else { return nil }
        return (stage, at)
    }

    static var handledPasteboard: Int {
        get { defaults.integer(forKey: Key.handledPasteboard) }
        set { defaults.set(newValue, forKey: Key.handledPasteboard) }
    }

    /// The keyboard's recent typing events (see `TypingLog`), for the app's diagnostics.
    static var typingLog: [String] {
        get { defaults.stringArray(forKey: Key.typingLog) ?? [] }
        set { defaults.set(newValue.isEmpty ? nil : newValue, forKey: Key.typingLog) }
    }

    // MARK: Context

    /// Lines the keyboard saw: messages the user copied and translations it inserted.
    static func remember(_ line: ChatLine) {
        var lines = recentMemory()
        if lines.last?.text != line.text { lines.append(line) }
        save(Array(lines.suffix(Config.contextLimit)), Key.memory)
    }

    /// What the keyboard remembers of the chat, trimmed for a request: the newest lines within the
    /// character budget. A line longer than what is left keeps its end (where the question usually
    /// is): one long message from the partner used to leave the reply with no context at all.
    static func context() -> [ChatLine] {
        var kept: [ChatLine] = []
        var room = Config.contextCharacterLimit
        for var line in recentMemory().suffix(Config.contextLimit).reversed() where room > 0 {
            if line.text.count > room { line.text = "…" + line.text.suffix(room) }
            room -= line.text.count
            kept.insert(line, at: 0)
        }
        return kept
    }

    /// Takes back the line remembered last, if it is `text`: a translation undone was never sent.
    static func forgetLast(_ text: String) {
        var lines = recentMemory()
        guard lines.last?.text == text else { return }
        lines.removeLast()
        save(lines, Key.memory)
    }

    /// "Cuộc mới": a new conversation, with nothing from the one before.
    static func clearContext() {
        defaults.removeObject(forKey: Key.memory)
        defaults.removeObject(forKey: Key.incomingCache)
        defaults.set(Date(), forKey: Key.contextClearedAt)
    }

    /// When "Cuộc mới" last started a new conversation.
    static var contextClearedAt: Date? { defaults.object(forKey: Key.contextClearedAt) as? Date }

    // MARK: Incoming translations (never pay twice for the same message)

    static func cachedIncoming(_ text: String) -> String? {
        let key = cacheKey(text)
        return incomingCache().first { $0.count == 2 && $0[0] == key }?[1]
    }

    static func cacheIncoming(_ text: String, translation: String) {
        // Partner messages are not kept on the phone when history is off.
        guard keepHistory else { return }
        let key = cacheKey(text)
        var pairs = incomingCache().filter { $0.first != key }
        pairs.append([key, translation])
        defaults.set(Array(pairs.suffix(40)), forKey: Key.incomingCache)
    }

    /// The glossary or the user's details changed: a message copied again is translated again.
    static func clearIncomingCache() {
        defaults.removeObject(forKey: Key.incomingCache)
    }

    private static func incomingCache() -> [[String]] {
        defaults.array(forKey: Key.incomingCache) as? [[String]] ?? []
    }

    private static func cacheKey(_ text: String) -> String {
        String(text.lowercased().filter { !$0.isWhitespace })
    }

    // MARK: Storage

    private static func recentMemory() -> [ChatLine] {
        load(Key.memory).filter { Date().timeIntervalSince($0.date) < Config.memoryMaxAge }
    }

    private static func load(_ key: String) -> [ChatLine] {
        guard let data = defaults.data(forKey: key) else { return [] }
        return (try? JSONDecoder().decode([ChatLine].self, from: data)) ?? []
    }

    private static func save(_ lines: [ChatLine], _ key: String) {
        defaults.set(try? JSONEncoder().encode(lines), forKey: key)
    }
}
