import AppKit
import SwiftUI

/// The main window's three tabs, as on Windows 1.13.0: Đọc tin đến and Soạn tin đi (a message typed or pasted,
/// translated either way, for apps the shortcuts cannot reach) and Hội thoại (the meeting).
enum MainTab: String, CaseIterable {
    case read, write, conversation

    var title: String {
        switch self {
        case .read: return "Đọc tin đến"
        case .write: return "Soạn tin đi"
        case .conversation: return "Hội thoại"
        }
    }
}

/// What a key does in the main window. Space is Tôi nói only on the Hội thoại tab (elsewhere it types a space);
/// Escape hides the window, except while the microphone is on: a meeting never stops by a stray Escape.
enum MainKey: Equatable {
    case pass, talk(Bool), swallow, close

    static let space: UInt16 = 49
    static let escape: UInt16 = 53

    /// `plain`: no ⌘, ⌃ or ⌥ held. `typing`: the keyboard is in a text box. `sheetOpen`: a sheet (Tóm tắt,
    /// Cuộc họp đã lưu…) has the keys.
    static func action(keyCode: UInt16, down: Bool, isRepeat: Bool, plain: Bool, tab: MainTab, typing: Bool,
                       sheetOpen: Bool, micOn: Bool, canTalk: Bool) -> MainKey {
        guard plain, !sheetOpen else { return .pass }
        switch keyCode {
        case space:
            guard tab == .conversation, !typing else { return .pass }
            guard canTalk else { return .swallow }
            if down { return isRepeat ? .swallow : .talk(true) }
            return .talk(false)
        case escape:
            guard down else { return .pass }
            return micOn ? .swallow : .close
        default:
            return .pass
        }
    }
}

/// The main window's state while MSTrans runs: the tab shown, and Hội thoại's meeting, made the first time its tab
/// is opened. The meeting outlives the window: closing or hiding it stops the microphone, the meeting stays.
@MainActor
final class MainWindowState: ObservableObject {
    @Published private(set) var tab: MainTab
    /// The message tab shown last, for Cửa sổ dịch… to come back to.
    private(set) var messageTab: MainTab
    /// Hội thoại's meeting (a `ConversationHost`, macOS 14 and later).
    @Published private(set) var host: AnyObject?
    /// For `--screens`: the tab's red dot without a microphone.
    var micShown: Bool?
    private let makeHost: @MainActor () -> AnyObject?

    init(tab: MainTab = .write, makeHost: @escaping @MainActor () -> AnyObject?) {
        self.tab = tab
        messageTab = tab == .conversation ? .write : tab
        self.makeHost = makeHost
        if tab == .conversation { host = makeHost() }
    }

    convenience init(tab: MainTab = .write) {
        self.init(tab: tab, makeHost: { MainWindowState.newHost() })
    }

    static func newHost() -> AnyObject? {
        if #available(macOS 14.0, *) { return ConversationHost() }
        return nil
    }

    /// A tab chosen. Leaving Hội thoại translates a held or tapped Tôi nói as it stands; the microphone stays on.
    func choose(_ next: MainTab) {
        if next == .conversation, host == nil { host = makeHost() }
        guard next != tab else { return }
        if tab == .conversation { endTurn() }
        if next != .conversation { messageTab = next }
        tab = next
    }

    /// Listening, or opening the microphone. Read in a view's body, it redraws the view when it changes.
    var micOn: Bool {
        if let micShown { return micShown }
        guard #available(macOS 14.0, *), let host = host as? ConversationHost else { return false }
        return host.model.running || host.model.starting
    }

    /// The Hội thoại tab's red dot, and what it says to VoiceOver.
    var marks: [MainTab: String] { micOn ? [.conversation: "micrô đang bật"] : [:] }

    private var canTalk: Bool {
        guard #available(macOS 14.0, *), let host = host as? ConversationHost else { return false }
        return host.canTalk
    }

    /// The tab or the window went out of sight (or lost the keyboard): a held or tapped Tôi nói is translated as it stands.
    func endTurn() {
        guard #available(macOS 14.0, *), let host = host as? ConversationHost else { return }
        host.endTurn()
    }

    /// The window was closed or MSTrans hidden: the microphone stops, the meeting stays to come back to.
    func hidden() {
        guard #available(macOS 14.0, *), let host = host as? ConversationHost else { return }
        host.stop()
    }

    /// Access was taken back or MSTrans quits: the microphone stops at once, late replies are dropped.
    func abort() {
        guard #available(macOS 14.0, *), let host = host as? ConversationHost else { return }
        host.abort()
    }

    /// A key in the main window: true when it was used here and goes no further.
    func handle(down: Bool, keyCode: UInt16, isRepeat: Bool, plain: Bool, typing: Bool, sheetOpen: Bool,
                close: () -> Void) -> Bool {
        let action = MainKey.action(keyCode: keyCode, down: down, isRepeat: isRepeat, plain: plain, tab: tab,
                                    typing: typing, sheetOpen: sheetOpen, micOn: micOn, canTalk: canTalk)
        switch action {
        case .pass:
            return false
        case .swallow:
            return true
        case .close:
            close()
            return true
        case .talk(let pressed):
            if #available(macOS 14.0, *), let host = host as? ConversationHost { host.talk(down: pressed) }
            return true
        }
    }

    func handle(_ event: NSEvent, in window: NSWindow) -> Bool {
        let down = event.type == .keyDown
        return handle(down: down, keyCode: event.keyCode, isRepeat: down && event.isARepeat,
                      plain: event.modifierFlags.intersection([.command, .control, .option]).isEmpty,
                      typing: window.firstResponder is NSTextView, sheetOpen: window.attachedSheet != nil,
                      close: { window.performClose(nil) })
    }
}

/// The main window: the three tabs on top, the chosen one under them. Hội thoại takes the message boxes' place.
struct MainWindowView: View {
    @ObservedObject var state: MainWindowState
    /// Sample sentences instead of the meeting's (`[ConversationModel.Entry]`), for `--screens`, and the names
    /// given to their voices.
    var conversationDemo: Any?
    var conversationNames: [String: String] = [:]
    @StateObject private var translator = TranslatorModel()

    init(state: MainWindowState, conversationDemo: Any? = nil, conversationNames: [String: String] = [:]) {
        self.state = state
        self.conversationDemo = conversationDemo
        self.conversationNames = conversationNames
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                MSSegmented(selection: Binding(get: { state.tab }, set: { state.choose($0) }),
                            options: MainTab.allCases.map { (value: $0, title: $0.title) },
                            marks: state.marks)
                    .frame(maxWidth: 440)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 20)
            .padding(.top, 12)
            .padding(.bottom, 10)
            MSDivider()
            if state.tab == .conversation {
                conversation
            } else {
                TranslatorPane(model: translator)
            }
        }
        .frame(minWidth: 600, minHeight: 520)
        .background(MS.bg)
        .msControls()
        .onAppear { translator.outgoing = state.tab != .read }
        .onChange(of: state.tab) { tab in
            if tab != .conversation { translator.outgoing = tab == .write }
        }
        .onReceive(NotificationCenter.default.publisher(for: .accessLost)) { _ in translator.cancel() }
        .onDisappear { translator.cancel() }
    }

    @ViewBuilder private var conversation: some View {
        if #available(macOS 14.0, *), let host = state.host as? ConversationHost {
            ConversationWindowView(host: host, demo: conversationDemo as? [ConversationModel.Entry], demoNames: conversationNames)
        } else {
            VStack(alignment: .leading, spacing: 12) {
                MSNote(text: "Hội thoại cần macOS 14 (Sonoma) trở lên. Máy Mac này chạy macOS "
                       + ProcessInfo.processInfo.operatingSystemVersionString
                       + ". Đọc tin đến, Soạn tin đi và các phím tắt vẫn dùng được.", tone: .attention)
                Spacer(minLength: 0)
            }
            .padding(24)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        }
    }
}
