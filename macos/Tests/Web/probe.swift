import AppKit
import ApplicationServices
import Carbon.HIToolbox

// What each browser shows another app, step by step, on a real Mac: run by the probe job of .github/workflows/macos.yml.
// Measures only; the app's own code is not used here. usage: probe <address of page.html> <Chrome|Edge|Firefox|Safari>

setvbuf(stdout, nil, _IONBF, 0)

let which = CommandLine.arguments[2]
let apps = ["Chrome": "Google Chrome", "Edge": "Microsoft Edge", "Firefox": "Firefox", "Safari": "Safari"]
let appName = apps[which]!

let began = Date()
func print(_ line: String) { Swift.print(String(format: "%5.1f ", Date().timeIntervalSince(began)) + line) }

func pause(_ seconds: Double) { RunLoop.current.run(until: Date().addingTimeInterval(seconds)) }

func attribute(_ element: AXUIElement, _ name: String) -> (AXError, CFTypeRef?) {
    var value: CFTypeRef?
    let error = AXUIElementCopyAttributeValue(element, name as CFString, &value)
    return (error, value)
}

func text(_ element: AXUIElement, _ name: String) -> String {
    let (error, value) = attribute(element, name)
    guard error == .success else { return "<\(error.rawValue)>" }
    guard let string = value as? String else { return "(\(value.map { String(describing: CFCopyTypeIDDescription(CFGetTypeID($0))!) } ?? "nil"))" }
    return "\"" + string.replacingOccurrences(of: "\n", with: "⏎").prefix(120) + "\""
}

func element(_ parent: AXUIElement, _ name: String) -> AXUIElement? {
    let (error, value) = attribute(parent, name)
    guard error == .success, let value, CFGetTypeID(value) == AXUIElementGetTypeID() else { return nil }
    return (value as! AXUIElement)
}

func describe(_ label: String, _ app: AXUIElement) {
    let (error, _) = attribute(app, kAXFocusedUIElementAttribute)
    guard let focused = element(app, kAXFocusedUIElementAttribute) else {
        print("  [\(label)] focused: none (error \(error.rawValue))")
        return
    }
    var settable: DarwinBoolean = false
    AXUIElementIsAttributeSettable(focused, kAXValueAttribute as CFString, &settable)
    print("  [\(label)] role=\(text(focused, kAXRoleAttribute)) sub=\(text(focused, kAXSubroleAttribute)) settable=\(settable.boolValue)")
    print("      selected=\(text(focused, kAXSelectedTextAttribute)) value=\(text(focused, kAXValueAttribute)) hint=\(text(focused, "AXPlaceholderValue"))")
    print("      editableAncestor=\(element(focused, "AXEditableAncestor").map { text($0, kAXRoleAttribute) } ?? "none") dom=\(text(focused, "AXDOMIdentifier"))")
}

/// Asks every element down to `depth` for its role, as a client reading the page does. How many were met.
func walk(_ root: AXUIElement, depth: Int, budget: inout Int) {
    guard depth > 0, budget > 0 else { return }
    budget -= 1
    _ = attribute(root, kAXRoleAttribute)
    guard let children = attribute(root, kAXChildrenAttribute).1 as? [AXUIElement] else { return }
    for child in children { walk(child, depth: depth - 1, budget: &budget) }
}

func press(_ key: Int, _ flags: CGEventFlags) {
    let source = CGEventSource(stateID: .hidSystemState)
    for down in [true, false] {
        let event = CGEvent(keyboardEventSource: source, virtualKey: CGKeyCode(key), keyDown: down)
        event?.flags = flags
        event?.post(tap: .cghidEventTap)
    }
}

func copied(_ label: String, selectAll: Bool = false) {
    let board = NSPasteboard.general
    board.clearContents()
    let before = board.changeCount
    if selectAll {
        press(kVK_ANSI_A, .maskCommand)
        pause(0.1)
    }
    press(kVK_ANSI_C, .maskCommand)
    let start = Date()
    while board.changeCount == before, Date().timeIntervalSince(start) < 1.5 { pause(0.02) }
    let took = Int(Date().timeIntervalSince(start) * 1000)
    let got = board.changeCount == before ? "nothing" : "\"" + (board.string(forType: .string) ?? "nil").replacingOccurrences(of: "\n", with: "⏎").prefix(160) + "\""
    print("  [\(label)] \(selectAll ? "⌘A " : "")⌘C -> \(got) (\(took) ms)")
}

func open(_ part: String) {
    let process = Process()
    let program = "/Applications/\(appName).app/Contents/MacOS/\(which == "Firefox" ? "firefox" : appName)"
    process.executableURL = URL(fileURLWithPath: which == "Safari" ? "/usr/bin/open" : program)
    process.standardOutput = FileHandle.nullDevice
    process.standardError = FileHandle.nullDevice
    let address = CommandLine.arguments[1] + "?part=" + part
    let profile = NSTemporaryDirectory() + "probe-\(which)"
    switch which {
    case "Chrome", "Edge":
        process.arguments = ["--no-first-run", "--no-default-browser-check", "--use-mock-keychain", "--user-data-dir=\(profile)",
                             "--disable-features=msEdgeFirstRunExperience", "--new-window", address]
    case "Firefox":
        try? FileManager.default.createDirectory(atPath: profile, withIntermediateDirectories: true)
        try? """
        user_pref("browser.aboutwelcome.enabled", false);
        user_pref("datareporting.policy.dataSubmissionEnabled", false);
        user_pref("browser.shell.checkDefaultBrowser", false);
        user_pref("termsofuse.bypassNotification", true);
        user_pref("browser.startup.homepage_override.mstone", "ignore");
        """.write(toFile: profile + "/user.js", atomically: true, encoding: .utf8)
        process.arguments = ["-profile", profile, address]
    default:
        process.arguments = ["-a", appName, address]
    }
    do { try process.run() } catch { print("cannot start: \(error.localizedDescription)") }
}

func quit() {
    for app in NSWorkspace.shared.runningApplications where app.localizedName == appName { app.forceTerminate() }
    pause(2)
}

print("== \(which): trusted=\(AXIsProcessTrusted()) macOS \(ProcessInfo.processInfo.operatingSystemVersionString)")
for part in ["message", "textarea", "edit", "plainedit", "password"] {
    quit()
    open(part)
    var app: NSRunningApplication?
    let deadline = Date().addingTimeInterval(15)
    while Date() < deadline {
        pause(0.5)
        app = NSWorkspace.shared.runningApplications.first { $0.localizedName == appName }
        if let app, app.isFinishedLaunching { break }
    }
    guard let app else { print("-- \(part): \(appName) did not start"); continue }
    print("-- \(part): started")
    pause(4)
    app.activate(options: [.activateIgnoringOtherApps])
    pause(0.5)
    let front = NSWorkspace.shared.frontmostApplication?.localizedName ?? "?"
    print("-- \(part) (front: \(front))")
    let root = AXUIElementCreateApplication(app.processIdentifier)
    AXUIElementSetMessagingTimeout(root, 3)

    describe("0 untouched", root)
    copied("0 untouched")
    let electron = AXUIElementSetAttributeValue(root, "AXManualAccessibility" as CFString, kCFBooleanTrue)
    pause(0.5)
    describe("1 AXManualAccessibility=\(electron.rawValue)", root)
    print("      app role=\(text(root, kAXRoleAttribute))")
    pause(0.5)
    describe("2 app's role asked", root)
    var budget = 400
    let started = Date()
    if let window = element(root, kAXFocusedWindowAttribute) { walk(window, depth: 14, budget: &budget) }
    print("      walked \(400 - budget) elements in \(Int(Date().timeIntervalSince(started) * 1000)) ms")
    pause(1)
    describe("3 window walked", root)
    if part != "message" { copied("3 window walked", selectAll: true) }
    describe("4 after the copy", root)
    // Slow (Chrome waits two seconds before it answers) and once is enough: only for the page's own text and one box.
    guard part == "message" || part == "edit" else { continue }
    let enhanced = AXUIElementSetAttributeValue(root, "AXEnhancedUserInterface" as CFString, kCFBooleanTrue)
    pause(3)
    describe("5 AXEnhancedUserInterface=\(enhanced.rawValue)", root)
    AXUIElementSetAttributeValue(root, "AXEnhancedUserInterface" as CFString, kCFBooleanFalse)
}
quit()
