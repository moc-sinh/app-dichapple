import AppKit
import Carbon.HIToolbox

/// A key with its modifiers, as the user chose it.
struct Shortcut: Codable, Equatable {
    let keyCode: UInt32
    /// Carbon's: controlKey, optionKey, shiftKey, cmdKey.
    let modifiers: UInt32
    /// The key alone, lower case, as menus want it ("d").
    let character: String

    /// As macOS writes it in menus: "⌃⌥D".
    var label: String {
        var text = ""
        if modifiers & UInt32(controlKey) != 0 { text += "⌃" }
        if modifiers & UInt32(optionKey) != 0 { text += "⌥" }
        if modifiers & UInt32(shiftKey) != 0 { text += "⇧" }
        if modifiers & UInt32(cmdKey) != 0 { text += "⌘" }
        return text + (character == " " ? "Space" : character.uppercased())
    }

    var menuModifiers: NSEvent.ModifierFlags {
        var flags: NSEvent.ModifierFlags = []
        if modifiers & UInt32(controlKey) != 0 { flags.insert(.control) }
        if modifiers & UInt32(optionKey) != 0 { flags.insert(.option) }
        if modifiers & UInt32(shiftKey) != 0 { flags.insert(.shift) }
        if modifiers & UInt32(cmdKey) != 0 { flags.insert(.command) }
        return flags
    }

    init(keyCode: UInt32, modifiers: UInt32, character: String) {
        self.keyCode = keyCode
        self.modifiers = modifiers
        self.character = character
    }

    /// The keys pressed; nil for a key that writes nothing (F5, arrows, Esc).
    init?(keyCode: UInt16, flags: NSEvent.ModifierFlags, characters: String?) {
        guard let character = characters?.lowercased().first, let scalar = character.unicodeScalars.first,
              scalar.value >= 0x20, scalar.value != 0x7F, !(0xF700...0xF8FF).contains(scalar.value) else { return nil }
        var modifiers: UInt32 = 0
        if flags.contains(.control) { modifiers |= UInt32(controlKey) }
        if flags.contains(.option) { modifiers |= UInt32(optionKey) }
        if flags.contains(.shift) { modifiers |= UInt32(shiftKey) }
        if flags.contains(.command) { modifiers |= UInt32(cmdKey) }
        self.init(keyCode: UInt32(keyCode), modifiers: modifiers, character: String(character))
    }

    /// Why these keys cannot be a shortcut of MSTrans, or nil. Two modifiers keep it off the keys that type
    /// (⌥D writes ∂) and off every app's own ⌘C, ⌘V, ⌘W.
    var problem: String? {
        let held = [controlKey, optionKey, shiftKey, cmdKey].filter { modifiers & UInt32($0) != 0 }
        if held.count < 2 { return "Cần giữ ít nhất hai phím trong ⌃ ⌥ ⇧ ⌘ rồi bấm thêm một phím chữ." }
        // Screenshots, log out, redo; lock screen, full screen, emoji; the Dock, Finder's search.
        let taken: [Int: [String]] = [shiftKey | cmdKey: ["3", "4", "5", "q", "z"], controlKey | cmdKey: ["q", "f", " "],
                                      optionKey | cmdKey: ["d", " "]]
        return taken[Int(modifiers)]?.contains(character) == true ? "\(label) là phím tắt của macOS. Chọn tổ hợp khác." : nil
    }
}

/// The shortcuts, system-wide (Carbon hot keys: no Accessibility permission needed to hear them).
final class HotKeys {
    enum Slot: UInt32, CaseIterable {
        case read = 1, write, conversation

        /// Đọc tin: ⌃⌥D. Soạn tin: ⌃⌥S. Hội thoại: ⌃⌥H. The function keys are the Mac's brightness and volume keys.
        var standard: Shortcut {
            let modifiers = UInt32(controlKey | optionKey)
            switch self {
            case .read: return Shortcut(keyCode: UInt32(kVK_ANSI_D), modifiers: modifiers, character: "d")
            case .write: return Shortcut(keyCode: UInt32(kVK_ANSI_S), modifiers: modifiers, character: "s")
            case .conversation: return Shortcut(keyCode: UInt32(kVK_ANSI_H), modifiers: modifiers, character: "h")
            }
        }

        var title: String {
            switch self {
            case .read: return "Đọc tin"
            case .write: return "Soạn tin"
            case .conversation: return "Hội thoại"
            }
        }

        var storageKey: String { "macShortcut.\(rawValue)" }
    }

    static let shared = HotKeys()

    static var read: Shortcut { shared.shortcut(.read) }
    static var write: Shortcut { shared.shortcut(.write) }
    static var conversation: Shortcut { shared.shortcut(.conversation) }

    private let defaults: UserDefaults
    private var references: [Slot: EventHotKeyRef] = [:]
    private var actions: [Slot: () -> Void] = [:]
    private var handler: EventHandlerRef?

    init(defaults: UserDefaults = SharedStore.defaults) { self.defaults = defaults }

    func shortcut(_ slot: Slot) -> Shortcut {
        guard let data = defaults.data(forKey: slot.storageKey), let saved = try? JSONDecoder().decode(Shortcut.self, from: data),
              saved.problem == nil else { return slot.standard }
        return saved
    }

    /// Heard now (false: another app holds the same keys, or the slot is not in use).
    func works(_ slot: Slot) -> Bool { references[slot] != nil }

    func start(_ slot: Slot, action: @escaping () -> Void) {
        actions[slot] = action
        listen(slot)
    }

    /// Changes a slot's keys. nil when done, else why not (the old keys stay).
    func change(_ slot: Slot, to new: Shortcut) -> String? {
        if let problem = new.problem { return problem }
        if let other = Slot.allCases.first(where: { $0 != slot && same(shortcut($0), new) }) {
            return "\(new.label) đang là phím \(other.title). Chọn tổ hợp khác."
        }
        let old = defaults.data(forKey: slot.storageKey)
        defaults.set(try? JSONEncoder().encode(new), forKey: slot.storageKey)
        guard actions[slot] != nil else { return nil }
        listen(slot)
        if works(slot) { return nil }
        defaults.set(old, forKey: slot.storageKey)
        listen(slot)
        return "\(new.label) đang bị app khác dùng. Chọn tổ hợp khác."
    }

    /// While new keys are being pressed in Cài đặt, the old ones must reach it instead of translating.
    func pause() { for slot in Slot.allCases { silence(slot) } }
    func resume() { for slot in Slot.allCases where actions[slot] != nil { listen(slot) } }

    private func same(_ a: Shortcut, _ b: Shortcut) -> Bool { a.keyCode == b.keyCode && a.modifiers == b.modifiers }

    private func silence(_ slot: Slot) {
        if let reference = references.removeValue(forKey: slot) { UnregisterEventHotKey(reference) }
    }

    private func listen(_ slot: Slot) {
        installHandler()
        silence(slot)
        let keys = shortcut(slot)
        var reference: EventHotKeyRef?
        let id = EventHotKeyID(signature: OSType(0x4D53_5452), id: slot.rawValue) // "MSTR"
        guard RegisterEventHotKey(keys.keyCode, keys.modifiers, id, GetApplicationEventTarget(), 0, &reference) == noErr else { return }
        references[slot] = reference
    }

    private func installHandler() {
        guard handler == nil else { return }
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, userData in
            guard let event, let userData else { return OSStatus(eventNotHandledErr) }
            var hotKeyID = EventHotKeyID()
            let status = GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID),
                                           nil, MemoryLayout<EventHotKeyID>.size, nil, &hotKeyID)
            guard status == noErr else { return status }
            let keys = Unmanaged<HotKeys>.fromOpaque(userData).takeUnretainedValue()
            let id = hotKeyID.id
            DispatchQueue.main.async { Slot(rawValue: id).flatMap { keys.actions[$0] }?() }
            return noErr
        }, 1, &spec, Unmanaged.passUnretained(self).toOpaque(), &handler)
    }
}
