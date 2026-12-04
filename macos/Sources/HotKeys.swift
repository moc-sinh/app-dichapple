import AppKit
import Carbon.HIToolbox

/// The shortcuts, system-wide (Carbon hot keys: no Accessibility permission needed to hear them).
final class HotKeys {
    struct Binding {
        let keyCode: UInt32
        let modifiers: UInt32
        /// As macOS writes it in menus.
        let label: String
        let character: String
    }

    /// Đọc tin: ⌃⌥D. Soạn tin: ⌃⌥S. The function keys are the Mac's brightness and volume keys.
    static let read = Binding(keyCode: UInt32(kVK_ANSI_D), modifiers: UInt32(controlKey | optionKey), label: "⌃⌥D", character: "d")
    static let write = Binding(keyCode: UInt32(kVK_ANSI_S), modifiers: UInt32(controlKey | optionKey), label: "⌃⌥S", character: "s")
    /// Hội thoại: ⌃⌥H opens its window from any app.
    static let conversation = Binding(keyCode: UInt32(kVK_ANSI_H), modifiers: UInt32(controlKey | optionKey), label: "⌃⌥H", character: "h")

    static let shared = HotKeys()

    private var references: [EventHotKeyRef] = []
    private var actions: [UInt32: () -> Void] = [:]
    private var handler: EventHandlerRef?

    /// False when another app already holds the same keys.
    @discardableResult
    func register(_ binding: Binding, id: UInt32, action: @escaping () -> Void) -> Bool {
        installHandler()
        var reference: EventHotKeyRef?
        let hotKeyID = EventHotKeyID(signature: OSType(0x4D53_5452), id: id) // "MSTR"
        let status = RegisterEventHotKey(binding.keyCode, binding.modifiers, hotKeyID, GetApplicationEventTarget(), 0, &reference)
        guard status == noErr, let reference else { return false }
        references.append(reference)
        actions[id] = action
        return true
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
            DispatchQueue.main.async { keys.actions[id]?() }
            return noErr
        }, 1, &spec, Unmanaged.passUnretained(self).toOpaque(), &handler)
    }
}
