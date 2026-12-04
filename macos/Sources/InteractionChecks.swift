import AppKit

@MainActor
enum MacInteractionChecks {
    static func run() async -> [(Bool, String)] {
        let capture = ChatCapture(pid: getpid(), appName: "Self-check", element: nil, text: "Original", origin: .box, readable: false)
        let count = NSPasteboard.general.changeCount
        let result = await ChatBox.replace(capture, with: "Must never paste", isCurrent: { false })
        let copied = await ChatBox.captureSelection(isCurrent: { false })
        return [(result == .focusChanged && NSPasteboard.general.changeCount == count,
                 "chat: stale replacement never reaches accessibility, clipboard or keyboard"),
                (copied == nil && NSPasteboard.general.changeCount == count, "chat: stale capture never sends copy keys"),
                (!capture.canReplace && ChatBox.stillThere(capture) == .focusChanged, "chat: unreadable fields require manual paste")]
    }
}
