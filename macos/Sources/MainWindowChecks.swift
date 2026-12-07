import Foundation

/// The main window's tabs, checked inside the packaged app with a stand-in microphone (nothing is heard, sent or
/// paid for): Hội thoại is made when its tab is first opened, another tab leaves the microphone on with the red dot,
/// closing or hiding stops it and keeps the meeting, Escape never hides a meeting, Space is Tôi nói only on Hội thoại.
@MainActor
enum MacMainWindowChecks {
    static func run() async -> [(Bool, String)] {
        var results: [(Bool, String)] = []
        func check(_ ok: Bool, _ name: String) { results.append((ok, name)) }

        // The keys, as the window's key monitor decides them.
        func key(_ code: UInt16, down: Bool = true, tab: MainTab, typing: Bool = false, sheet: Bool = false,
                 mic: Bool = false, plain: Bool = true, repeated: Bool = false) -> MainKey {
            MainKey.action(keyCode: code, down: down, isRepeat: repeated, plain: plain, tab: tab, typing: typing,
                           sheetOpen: sheet, micOn: mic, canTalk: true)
        }
        check(key(MainKey.space, tab: .conversation) == .talk(true) && key(MainKey.space, down: false, tab: .conversation) == .talk(false)
              && key(MainKey.space, tab: .conversation, repeated: true) == .swallow,
              "main window: Space is Tôi nói on the Hội thoại tab")
        check(key(MainKey.space, tab: .read) == .pass && key(MainKey.space, tab: .write) == .pass
              && key(MainKey.space, tab: .read, mic: true) == .pass && key(MainKey.space, down: false, tab: .write) == .pass,
              "main window: Space types a space on Đọc tin đến and Soạn tin đi")
        check(key(MainKey.space, tab: .conversation, typing: true) == .pass && key(MainKey.space, tab: .conversation, sheet: true) == .pass
              && key(MainKey.space, tab: .conversation, plain: false) == .pass,
              "main window: Space in a text box, a sheet or with ⌘⌃⌥ is not Tôi nói")
        check(key(MainKey.escape, tab: .write) == .close && key(MainKey.escape, tab: .conversation) == .close,
              "main window: Escape hides the window")
        check(key(MainKey.escape, tab: .conversation, mic: true) == .swallow && key(MainKey.escape, tab: .read, mic: true) == .swallow
              && key(MainKey.escape, tab: .write, typing: true, mic: true) == .swallow,
              "main window: Escape never hides it while the microphone is on")
        check(key(MainKey.escape, tab: .write, sheet: true) == .pass, "main window: Escape closes a sheet first")

        // Made the first time its tab is opened, once.
        var made = 0
        let lazy = MainWindowState(tab: .write, makeHost: { made += 1; return nil })
        lazy.choose(.read)
        let before = made == 0 && lazy.host == nil && lazy.tab == .read
        lazy.choose(.conversation)
        check(before && made == 1 && lazy.tab == .conversation, "main window: Hội thoại is made when its tab is first opened")
        lazy.choose(.write)
        check(lazy.messageTab == .write && lazy.tab == .write, "main window: Cửa sổ dịch… comes back to the message tab shown last")

        guard #available(macOS 14.0, *) else { return results }
        let suite = "MSTrans.MainWindowChecks." + UUID().uuidString
        guard let defaults = UserDefaults(suiteName: suite) else { return results + [(false, "main window: isolated preferences")] }
        defer { defaults.removePersistentDomain(forName: suite) }
        var openings = 0
        let model = ConversationModel(defaults: defaults, hasAccess: { true }, permission: { true }, personalKey: { "fixture" },
                                      saveMeeting: { _ in }, openAudio: { _, _ in openings += 1 })
        model.engine = .accurate
        model.services.warmUp = {}
        let host = ConversationHost(model: model, allowed: { true })
        var hosts = 0
        let state = MainWindowState(tab: .write, makeHost: { hosts += 1; return host })
        check(hosts == 0 && !state.micOn && state.marks.isEmpty, "main window: no microphone and no dot before Hội thoại")
        state.choose(.conversation)
        check(hosts == 1 && openings == 0 && !model.running, "main window: opening the Hội thoại tab does not open the microphone")

        await model.start()
        check(openings == 1 && model.running && state.micOn, "main window: Nghe opens the (stand-in) microphone")
        var closed = false
        check(state.handle(down: true, keyCode: MainKey.escape, isRepeat: false, plain: true, typing: false, sheetOpen: false,
                           close: { closed = true }) && !closed && model.running,
              "main window: Escape during a meeting is swallowed, the window stays")

        // Space held on Hội thoại: Tôi nói; leaving the tab lets it go and keeps listening.
        _ = state.handle(down: true, keyCode: MainKey.space, isRepeat: false, plain: true, typing: false, sheetOpen: false, close: {})
        let talking = model.talking
        state.choose(.read)
        check(talking && !model.talking && model.running && state.micOn, "main window: Đọc tin đến ends Tôi nói, the microphone stays on")
        check(state.marks[.conversation] == "micrô đang bật", "main window: the Hội thoại tab shows the red dot while listening")
        let typed = state.handle(down: true, keyCode: MainKey.space, isRepeat: false, plain: true, typing: false, sheetOpen: false, close: {})
        check(!typed && !model.talking, "main window: Space on Đọc tin đến does not talk")
        state.choose(.write)
        check(model.running && state.micOn, "main window: Soạn tin đi keeps the microphone on")
        state.choose(.conversation)
        check(hosts == 1 && model.running, "main window: back on Hội thoại, the same meeting is still listening")

        // Closed or hidden: the microphone stops, the meeting stays, its dot goes.
        let meeting = model.meeting.id
        state.hidden()
        check(!model.running && !model.starting && !state.micOn && state.marks.isEmpty && model.meeting.id == meeting && state.host === host,
              "main window: closing or hiding stops the microphone and keeps the meeting")
        _ = state.handle(down: true, keyCode: MainKey.escape, isRepeat: false, plain: true, typing: false, sheetOpen: false,
                         close: { closed = true })
        check(closed, "main window: Escape hides it once the microphone is off")

        // A permission still being asked when the window closes: the microphone never opens afterwards.
        let permit = Gate()
        var lateOpenings = 0
        let slow = ConversationModel(defaults: defaults, hasAccess: { true }, permission: { await permit.wait() },
                                     personalKey: { "fixture" }, saveMeeting: { _ in }, openAudio: { _, _ in lateOpenings += 1 })
        slow.engine = .accurate
        slow.services.warmUp = {}
        let slowState = MainWindowState(tab: .conversation, makeHost: { ConversationHost(model: slow, allowed: { true }) })
        let opening = Task { await slow.start() }
        var asked = false
        for _ in 0..<200 where !asked {
            asked = await permit.waiting
            if !asked { try? await Task.sleep(nanoseconds: 10_000_000) }
        }
        let dotWhileOpening = slowState.micOn
        slowState.hidden()
        await permit.open()
        await opening.value
        check(asked && dotWhileOpening && lateOpenings == 0 && !slow.running && !slowState.micOn,
              "main window: closing while the microphone opens never opens it")
        model.abort()
        slow.abort()
        return results
    }

    /// A permission answer that waits until it is let through.
    private actor Gate {
        private var continuation: CheckedContinuation<Bool, Never>?
        private var opened = false
        var waiting: Bool { continuation != nil }

        func wait() async -> Bool {
            if opened { return true }
            return await withCheckedContinuation { continuation = $0 }
        }

        func open() {
            opened = true
            continuation?.resume(returning: true)
            continuation = nil
        }
    }
}
