import AppKit
import SwiftUI

@main
@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuDelegate, NSWindowDelegate {
    /// Kept here: NSApplication holds its delegate weakly.
    static var shared: AppDelegate?

    private var statusItem: NSStatusItem?
    private var windows: [String: NSWindow] = [:]
    private var accessTimer: Timer?
    private var expiryTimer: Timer?
    private var accessWasActive = false
    private var refreshing = false
    private var accessModel: AccessModel?
    /// The main window's tabs and Hội thoại's meeting, kept while MSTrans runs (the window comes and goes).
    private(set) lazy var mainWindow = MainWindowState()
    private var keyMonitor: Any?

    static func main() {
        let arguments = CommandLine.arguments
        if arguments.contains("--self-check") { SelfCheck.runAndExit() }
        if WebCheck.arguments != nil { WebCheck.prepare() }
        let app = NSApplication.shared
        if let index = arguments.firstIndex(of: "--look"), index + 1 < arguments.count {
            app.setActivationPolicy(.accessory)
            Screens.look(in: arguments[index + 1])
        }
        if let index = arguments.firstIndex(of: "--screens"), index + 1 < arguments.count {
            app.setActivationPolicy(.accessory)
            Screens.capture(to: arguments[index + 1])
        }
        // From here on the keys are kept encrypted (the checks and the pictures use none of the user's).
        if WebCheck.arguments == nil { SharedStore.vault = MacVault.shared }
        let delegate = AppDelegate()
        shared = delegate
        app.delegate = delegate
        app.setActivationPolicy(.accessory)
        app.run()
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        buildMainMenu()
        buildStatusItem()
        HotKeys.shared.start(.read) { Translate.shared.read() }
        HotKeys.shared.start(.write) { Translate.shared.write() }
        if Conversations.available {
            HotKeys.shared.start(.conversation) { AppDelegate.shared?.showConversation() }
        }
        NSWorkspace.shared.notificationCenter.addObserver(self, selector: #selector(appActivated(_:)),
                                                          name: NSWorkspace.didActivateApplicationNotification, object: nil)
        if let front = NSWorkspace.shared.frontmostApplication { ChatBox.wakeAccessibility(of: front) }
        watchMainWindowKeys()
        if WebCheck.arguments != nil {
            Task { await WebCheck.run() }
            return
        }
        startAccess()
        firstLook()
    }

    /// The first launch, or one that cannot translate yet: what is missing is asked for at once.
    private func firstLook() {
        if !ChatBox.trusted { ChatBox.askForTrust() }
        let access = Access.shared
        if access.configured && !access.active {
            showAccess()
        } else if SharedStore.apiKey == nil || !MacStore.launchedBefore {
            showSettings()
        }
        MacStore.launchedBefore = true
    }

    @objc private func appActivated(_ notification: Notification) {
        if let app = notification.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication {
            ChatBox.clipboardSeen()
            ChatBox.wakeAccessibility(of: app)
        }
    }

    // MARK: The owner's approval

    private func startAccess() {
        guard Access.shared.configured else { return }
        accessWasActive = Access.shared.active
        expiryTimer = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { _ in
            Task { @MainActor in
                guard let app = AppDelegate.shared else { return }
                let active = Access.shared.active
                let expired = app.accessWasActive && !active
                app.accessWasActive = active
                if expired { app.accessLost() }
            }
        }
        accessTimer = Timer.scheduledTimer(withTimeInterval: 30 * 60, repeats: true) { _ in
            Task { @MainActor in AppDelegate.shared?.refreshAccess() }
        }
        if Access.shared.asked { refreshAccess() }
    }

    /// Asks the owner's server again. No answer (no network): what was known stays. Revoked or refused:
    /// MSTrans stops at once and shows why.
    func refreshAccess() {
        guard !refreshing, Access.shared.configured, Access.shared.asked else { return }
        refreshing = true
        Task {
            _ = await Access.shared.refresh(app: MacInfo.appName)
            self.refreshing = false
            self.accessModel?.redraw()
            let access = Access.shared
            if !access.active {
                self.accessLost()
            }
        }
    }

    private func accessLost() {
        accessWasActive = false
        Translate.shared.cancel()
        stopConversation()
        NotificationCenter.default.post(name: .accessLost, object: nil)
        showAccess()
    }

    // MARK: Menu bar

    private func buildStatusItem() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        if let button = item.button {
            let image = NSImage(systemSymbolName: "character.bubble", accessibilityDescription: "MSTrans")
            image?.isTemplate = true
            button.image = image
            button.toolTip = "MSTrans"
        }
        let menu = NSMenu()
        menu.delegate = self
        item.menu = menu
        statusItem = item
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        if let problem = problem {
            let warning = NSMenuItem(title: "⚠︎ " + problem.text, action: problem.action, keyEquivalent: "")
            warning.target = self
            menu.addItem(warning)
            menu.addItem(.separator())
        }
        let read = add(menu, "Đọc tin: dịch tin đã bôi đen", #selector(readMessage), key: HotKeys.read.character)
        read.keyEquivalentModifierMask = HotKeys.read.menuModifiers
        let write = add(menu, "Soạn tin: dịch câu trong ô chat", #selector(writeMessage), key: HotKeys.write.character)
        write.keyEquivalentModifierMask = HotKeys.write.menuModifiers
        menu.addItem(.separator())
        add(menu, "Cửa sổ dịch…", #selector(openTranslator))
        let conversation = add(menu, "Hội thoại…", #selector(openConversation), key: HotKeys.conversation.character)
        conversation.keyEquivalentModifierMask = HotKeys.conversation.menuModifiers
        add(menu, "Cuộc mới (quên các tin đã nhớ)", #selector(newConversation))
        add(menu, "Cài đặt…", #selector(openSettings), key: ",")
        if Access.shared.configured { add(menu, "Quyền dùng MSTrans…", #selector(openAccess)) }
        menu.addItem(.separator())
        let state = NSMenuItem(title: "Mô hình dịch: \(MacMode.current().label)", action: nil, keyEquivalent: "")
        state.isEnabled = false
        menu.addItem(state)
        let version = NSMenuItem(title: "MSTrans \(MacInfo.version) (\(MacInfo.build))", action: nil, keyEquivalent: "")
        version.isEnabled = false
        menu.addItem(version)
        add(menu, "Thoát MSTrans", #selector(quit), key: "q")
    }

    /// The first thing that keeps MSTrans from translating, for the top of the menu.
    private var problem: (text: String, action: Selector)? {
        let access = Access.shared
        if access.configured && !access.active { return ("Chưa được cấp quyền dùng", #selector(openAccess)) }
        if SharedStore.apiKey == nil {
            return SharedStore.secretsLocked ? ("macOS chưa cho mở key đã lưu", #selector(unlockKeys)) : ("Chưa có API key", #selector(openSettings))
        }
        if !ChatBox.trusted { return ("Chưa bật quyền Trợ năng cho MSTrans", #selector(openAccessibility)) }
        if !HotKeys.shared.works(.read) { return ("\(HotKeys.read.label) đang bị app khác dùng", #selector(openSettings)) }
        if !HotKeys.shared.works(.write) { return ("\(HotKeys.write.label) đang bị app khác dùng", #selector(openSettings)) }
        return nil
    }

    @discardableResult
    private func add(_ menu: NSMenu, _ title: String, _ action: Selector, key: String = "") -> NSMenuItem {
        let item = NSMenuItem(title: title, action: action, keyEquivalent: key)
        item.target = self
        menu.addItem(item)
        return item
    }

    /// macOS asks again for the Mac's password; the approval is checked anew with what was opened.
    @objc func unlockKeys() {
        MacVault.shared.retry()
        if SharedStore.apiKey == nil { showSettings() }
        refreshAccess()
    }

    @objc private func readMessage() { Translate.shared.read() }
    @objc private func writeMessage() { Translate.shared.write() }
    @objc private func openTranslator() { showTranslator() }
    @objc private func openConversation() { showConversation() }
    @objc private func openSettings() { showSettings() }
    @objc private func openAccess() { showAccess() }
    @objc private func quit() { NSApp.terminate(nil) }

    @objc private func openAccessibility() {
        ChatBox.askForTrust()
        ChatBox.openAccessibilitySettings()
    }

    @objc private func newConversation() {
        SharedStore.clearContext()
    }

    /// An app only in the menu bar has no menu of its own, so ⌘C, ⌘V, ⌘A, ⌘Z would do nothing in its
    /// text boxes (pasting the API key): this menu is never shown, its shortcuts work.
    private func buildMainMenu() {
        let main = NSMenu()
        let appItem = NSMenuItem()
        main.addItem(appItem)
        let appMenu = NSMenu()
        appMenu.addItem(withTitle: "Thoát MSTrans", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        appItem.submenu = appMenu
        let editItem = NSMenuItem()
        main.addItem(editItem)
        let edit = NSMenu(title: "Sửa")
        edit.addItem(withTitle: "Hoàn tác", action: Selector(("undo:")), keyEquivalent: "z")
        let redo = edit.addItem(withTitle: "Làm lại", action: Selector(("redo:")), keyEquivalent: "z")
        redo.keyEquivalentModifierMask = [.command, .shift]
        edit.addItem(.separator())
        edit.addItem(withTitle: "Cắt", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        edit.addItem(withTitle: "Sao chép", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        edit.addItem(withTitle: "Dán", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        edit.addItem(withTitle: "Chọn tất cả", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        editItem.submenu = edit
        let windowItem = NSMenuItem()
        main.addItem(windowItem)
        let windowMenu = NSMenu(title: "Cửa sổ")
        windowMenu.addItem(withTitle: "Đóng", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
        windowItem.submenu = windowMenu
        NSApp.mainMenu = main
    }

    // MARK: Windows

    /// Space (Tôi nói on the Hội thoại tab) and Escape (hides the window, not while the microphone is on).
    private func watchMainWindowKeys() {
        keyMonitor = NSEvent.addLocalMonitorForEvents(matching: [.keyDown, .keyUp]) { event in
            MainActor.assumeIsolated {
                guard let app = AppDelegate.shared, let window = app.windows["main"], event.window === window else { return event }
                return app.mainWindow.handle(event, in: window) ? nil : event
            }
        }
    }

    func showSettings() {
        show("settings", title: "Cài đặt MSTrans", size: NSSize(width: 840, height: 640)) { SettingsView() }
    }

    /// Cửa sổ dịch…: the main window on the message tab shown last (Hội thoại, if listening, listens on).
    func showTranslator(_ tab: MainTab? = nil) {
        mainWindow.choose(tab ?? mainWindow.messageTab)
        showMain()
    }

    /// Hội thoại…, ⌃⌥H: the main window on the Hội thoại tab. The meeting stays when the window closes
    /// (listening stops), to come back to.
    func showConversation() {
        mainWindow.choose(.conversation)
        showMain()
    }

    private func showMain() {
        show("main", title: "MSTrans", size: NSSize(width: 780, height: 700)) { MainWindowView(state: mainWindow) }
        windows["main"]?.minSize = NSSize(width: 600, height: 520)
    }

    private func stopConversation() {
        mainWindow.abort()
    }

    /// ⌘H, or Ẩn MSTrans: the microphone stops, the meeting stays.
    func applicationDidHide(_ notification: Notification) {
        mainWindow.hidden()
    }

    func applicationWillTerminate(_ notification: Notification) {
        accessTimer?.invalidate()
        expiryTimer?.invalidate()
        accessModel?.stop()
        Translate.shared.cancel()
        stopConversation()
        MeetingStore.flush()
    }

    func showAccess() {
        if windows["access"] != nil {
            accessModel?.redraw()
        }
        show("access", title: "Mở khoá MSTrans", size: NSSize(width: 460, height: 420)) { () -> AccessView in
            let model = AccessModel()
            model.granted = { [weak self] in self?.accessGranted() }
            accessModel = model
            return AccessView(model: model)
        }
    }

    private func accessGranted() {
        accessWasActive = Access.shared.active
        windows["access"]?.close()
        if SharedStore.apiKey == nil { showSettings() }
    }

    private func show<Content: View>(_ name: String, title: String, size: NSSize, content: () -> Content) {
        if let window = windows[name] {
            NSApp.activate(ignoringOtherApps: true)
            window.makeKeyAndOrderFront(nil)
            return
        }
        let window = NSWindow(contentRect: NSRect(origin: .zero, size: size),
                              styleMask: [.titled, .closable, .miniaturizable, .resizable],
                              backing: .buffered, defer: false)
        window.title = title
        MSWindow.dress(window)
        window.isReleasedWhenClosed = false
        window.contentViewController = NSHostingController(rootView: content())
        window.setContentSize(size)
        window.delegate = self
        window.center()
        windows[name] = window
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }

    func windowWillClose(_ notification: Notification) {
        guard let window = notification.object as? NSWindow,
              let name = windows.first(where: { $0.value === window })?.key else { return }
        windows[name] = nil
        if name == "access" {
            accessModel?.stop()
            accessModel = nil
        }
        if name == "main" {
            // Closed (⌘W, the red button, Escape): the microphone stops, the meeting stays.
            mainWindow.hidden()
        }
    }

    /// The main window lost the keyboard: a Space held for Tôi nói is let go somewhere else.
    func windowDidResignKey(_ notification: Notification) {
        guard let window = notification.object as? NSWindow, window === windows["main"] else { return }
        mainWindow.endTurn()
    }
}
