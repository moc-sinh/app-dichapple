import AppKit
import SwiftUI

/// What the popup shows. Changed only on the main thread.
@MainActor
final class PopupModel: ObservableObject {
    @Published var heading = ""
    @Published var text = ""
    @Published var status = ""
    @Published var failed = false
    @Published var busy = false
    /// "Nghĩa": nil none, "" still coming.
    @Published var meaning: String?
    @Published var note: String?
    @Published var canCopy = false
    @Published var canApply = false
    @Published var canUndo = false
    @Published var showsSettings = false
    @Published var showsAccessibility = false
    @Published var showsAccess = false
    @Published var hovering = false

    var copy: () -> Void = {}
    var apply: () -> Void = {}
    var undo: () -> Void = {}
    var close: () -> Void = {}
    var openSettings: () -> Void = {}
    var openAccessibility: () -> Void = {}
    var openAccess: () -> Void = {}

    func reset() {
        heading = ""; text = ""; status = ""; failed = false; busy = false; meaning = nil; note = nil
        canCopy = false; canApply = false; canUndo = false
        showsSettings = false; showsAccessibility = false; showsAccess = false
    }
}

struct PopupView: View {
    @ObservedObject var model: PopupModel

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .center, spacing: 8) {
                MSLabel(text: model.heading)
                Spacer(minLength: 8)
                if model.busy { ProgressView().controlSize(.small).scaleEffect(0.75).frame(width: 16, height: 16) }
                Button(action: { model.close() }) {
                    Image(systemName: "xmark")
                        .font(.system(size: 10, weight: .bold))
                        .foregroundColor(MS.muted)
                        .frame(width: 22, height: 22)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .help("Đóng")
                .accessibilityLabel("Đóng")
            }
            if !model.text.isEmpty {
                if model.text.count > 700 {
                    ScrollView { translation }.frame(height: 320)
                } else {
                    translation
                }
            }
            if let meaning = model.meaning {
                VStack(alignment: .leading, spacing: 3) {
                    MSLabel(text: "Nghĩa")
                    Text(meaning.isEmpty ? "Đang kiểm tra…" : meaning)
                        .font(.system(size: 13))
                        .foregroundColor(meaning.isEmpty ? MS.muted : MS.ink2)
                        .fixedSize(horizontal: false, vertical: true)
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 8)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(RoundedRectangle(cornerRadius: MS.radiusSM, style: .continuous).fill(MS.surface2))
            }
            if let note = model.note, !note.isEmpty {
                MSNote(text: note, tone: .attention)
            }
            if !model.status.isEmpty {
                if model.failed {
                    MSNote(text: model.status, tone: .problem)
                } else {
                    Text(model.status)
                        .font(.system(size: 12))
                        .foregroundColor(MS.muted)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
            if !buttons.isEmpty {
                HStack(spacing: 8) {
                    ForEach(buttons, id: \.title) { button in
                        Button(button.title, action: button.action)
                            .buttonStyle(MSButtonStyle(kind: button.main ? .primary : .secondary, height: 28))
                    }
                    Spacer(minLength: 0)
                }
                .padding(.top, 2)
            }
        }
        .padding(EdgeInsets(top: 12, leading: 16, bottom: 14, trailing: 12))
        .frame(width: 440, alignment: .leading)
        .fixedSize(horizontal: false, vertical: true)
        .background(MS.surface)
        .onHover { model.hovering = $0 }
    }

    private var translation: some View {
        Text(model.text)
            .font(.system(size: 15))
            .foregroundColor(MS.ink)
            .lineSpacing(3)
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
    }

    /// The buttons shown. The one to press next is filled: putting the translation in, or what unblocks MSTrans;
    /// with neither, copying an incoming translation. Hoàn tác is never the filled one.
    private var buttons: [PopupButton] {
        var list: [PopupButton] = []
        if model.canApply { list.append(PopupButton(title: "Thay vào ô chat", main: true, action: model.apply)) }
        if model.showsAccess { list.append(PopupButton(title: "Xin quyền dùng", main: list.isEmpty, action: model.openAccess)) }
        if model.showsAccessibility { list.append(PopupButton(title: "Mở cài đặt Trợ năng", main: list.isEmpty, action: model.openAccessibility)) }
        if model.showsSettings { list.append(PopupButton(title: "Mở Cài đặt", main: list.isEmpty, action: model.openSettings)) }
        if model.canUndo { list.append(PopupButton(title: "Hoàn tác", main: false, action: model.undo)) }
        if model.canCopy { list.append(PopupButton(title: "Sao chép", main: list.isEmpty, action: model.copy)) }
        return list
    }
}

private struct PopupButton {
    let title: String
    let main: Bool
    let action: () -> Void
}

/// Clicks reach the buttons without MSTrans taking the keyboard from the chat app.
private final class ClickThroughHostingView<Content: View>: NSHostingView<Content> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

/// A floating panel next to the mouse that never becomes the key window: the chat box keeps the keyboard
/// (and its cursor), so a translation can be put back in it.
private final class PopupPanel: NSPanel {
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
}

@MainActor
final class Popup {
    let model = PopupModel()
    private let panel: PopupPanel
    private let hosting: ClickThroughHostingView<PopupView>
    private var expires = Date.distantFuture
    private var timer: Timer?

    init() {
        hosting = ClickThroughHostingView(rootView: PopupView(model: model))
        panel = PopupPanel(contentRect: NSRect(x: 0, y: 0, width: 440, height: 120),
                           styleMask: [.nonactivatingPanel, .titled, .fullSizeContentView],
                           backing: .buffered, defer: true)
        panel.titleVisibility = .hidden
        panel.titlebarAppearsTransparent = true
        for button in [NSWindow.ButtonType.closeButton, .miniaturizeButton, .zoomButton] {
            panel.standardWindowButton(button)?.isHidden = true
        }
        panel.isFloatingPanel = true
        panel.level = .floating
        panel.hidesOnDeactivate = false
        panel.isMovableByWindowBackground = true
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        panel.isReleasedWhenClosed = false
        panel.contentView = hosting
        panel.backgroundColor = MS.nsSurface
        model.close = { [weak self] in self?.hide() }
    }

    var isVisible: Bool { panel.isVisible }

    /// Shows the popup next to the mouse (or where it already is).
    func show() {
        if !panel.isVisible {
            fit()
            place()
            panel.orderFrontRegardless()
        } else {
            fit()
        }
        keepOpen(for: 30)
        startTimer()
    }

    /// The content changed: the height follows it, the top edge stays where it is.
    func update(keepOpen seconds: TimeInterval = 30) {
        guard panel.isVisible else { return }
        DispatchQueue.main.async { [weak self] in self?.fit() }
        keepOpen(for: seconds)
    }

    func hide() {
        timer?.invalidate()
        timer = nil
        expires = .distantFuture
        panel.orderOut(nil)
    }

    /// Open for at least `seconds` more (never shortened).
    func keepOpen(for seconds: TimeInterval) {
        let until = Date().addingTimeInterval(seconds)
        if expires == .distantFuture || until > expires { expires = until }
    }

    private func fit() {
        hosting.layoutSubtreeIfNeeded()
        let size = hosting.fittingSize
        let height = min(max(size.height, 60), 620)
        var frame = panel.frame
        let top = frame.maxY
        frame.size = NSSize(width: 440, height: height)
        if panel.isVisible { frame.origin.y = top - height }
        panel.setFrame(frame, display: true)
    }

    private func place() {
        let mouse = NSEvent.mouseLocation
        let screen = NSScreen.screens.first { $0.frame.contains(mouse) } ?? NSScreen.main
        let area = screen?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
        var frame = panel.frame
        frame.origin.x = min(max(mouse.x - 40, area.minX + 8), area.maxX - frame.width - 8)
        // Below the mouse when there is room, else above it.
        let below = mouse.y - 24 - frame.height
        frame.origin.y = below >= area.minY + 8 ? below : min(mouse.y + 24, area.maxY - frame.height - 8)
        panel.setFrame(frame, display: false)
    }

    private func startTimer() {
        guard timer == nil else { return }
        timer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.tick() }
        }
    }

    private func tick() {
        guard panel.isVisible else { return }
        if model.hovering || model.busy { expires = max(expires, Date().addingTimeInterval(4)) }
        if Date() > expires { hide() }
    }
}
