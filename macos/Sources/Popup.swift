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
    /// "Dịch ngược": nil none, "" still coming.
    @Published var meaning: String?
    /// A back-translation is asked for with this translation: its column is there from the start, so the popup
    /// keeps its width and the translation its place while both are written.
    @Published var expectsMeaning = false
    /// The language of the translation, as "Tiếng Trung" (over its column, beside "Dịch ngược · Tiếng Việt").
    @Published var targetName = ""
    /// What the user typed, once the translation has taken its place in the chat box: to read against the
    /// back-translation.
    @Published var original: String?
    @Published var note: String?
    /// An amount that is on one side only.
    @Published var warning: String?
    /// The model and what the translation cost, estimated.
    @Published var cost = ""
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

    /// The translation and its back-translation side by side.
    var parallel: Bool { expectsMeaning || meaning != nil }

    /// The popup's width: wider with the two columns.
    var width: CGFloat { parallel ? PopupView.parallelWidth : PopupView.singleWidth }

    func reset() {
        heading = ""; text = ""; status = ""; failed = false; busy = false; meaning = nil; note = nil
        warning = nil; cost = ""
        expectsMeaning = false; targetName = ""; original = nil
        canCopy = false; canApply = false; canUndo = false
        showsSettings = false; showsAccessibility = false; showsAccess = false
    }
}

struct PopupView: View {
    static let singleWidth: CGFloat = 440
    static let parallelWidth: CGFloat = 680
    /// The sheet's corners. The panel has no frame of its own: the sheet is its shape.
    static let corner: CGFloat = 12

    @ObservedObject var model: PopupModel

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .center, spacing: 8) {
                Text(model.heading)
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundColor(MS.ink)
                    .lineLimit(1)
                    .accessibilityAddTraits(.isHeader)
                Spacer(minLength: 8)
                if model.busy { ProgressView().controlSize(.small).scaleEffect(0.75).frame(width: 16, height: 16) }
                Button(action: { model.close() }) {
                    Image(systemName: "xmark")
                        .font(.system(size: 10, weight: .bold))
                        .foregroundColor(MS.ink2)
                        .frame(width: 22, height: 22)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .help("Đóng")
                .accessibilityLabel("Đóng")
            }
            if let original = model.original, !original.isEmpty {
                HStack(alignment: .firstTextBaseline, spacing: 8) {
                    MSLabel(text: "Bạn viết", color: MS.ink2)
                    Text(original)
                        .font(.system(size: 13))
                        .foregroundColor(MS.ink2)
                        .lineLimit(3)
                        .fixedSize(horizontal: false, vertical: true)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
                .accessibilityElement(children: .combine)
            }
            if model.parallel {
                if long {
                    ScrollView { columns }.frame(height: 320)
                } else {
                    columns
                }
            } else if !model.text.isEmpty {
                if long {
                    ScrollView { translation }.frame(height: 320)
                } else {
                    translation
                }
            }
            if let warning = model.warning, !warning.isEmpty {
                MSNote(text: warning, tone: .problem)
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
                        .foregroundColor(MS.ink2)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
            if !model.cost.isEmpty {
                Text(model.cost).font(.system(size: 11)).foregroundColor(MS.ink2).lineLimit(1)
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
        .frame(width: model.width, alignment: .leading)
        .fixedSize(horizontal: false, vertical: true)
        // A sheer nude sheet with a hairline: the chat under the popup still shows through it.
        .background(
            RoundedRectangle(cornerRadius: PopupView.corner, style: .continuous)
                .fill(MS.popup.opacity(MS.popupOpacity))
        )
        .overlay(
            RoundedRectangle(cornerRadius: PopupView.corner, style: .continuous)
                .strokeBorder(MS.popupLine.opacity(0.55), lineWidth: 1)
                .allowsHitTesting(false)
        )
        .onHover { model.hovering = $0 }
    }

    /// Too long to show whole: the words scroll inside the popup. Two columns hold half as much a line.
    private var long: Bool {
        max(model.text.count, model.meaning?.count ?? 0) > (model.parallel ? 520 : 700)
    }

    private var translation: some View {
        Text(model.text)
            .font(.system(size: 15))
            .foregroundColor(MS.ink)
            .lineSpacing(3)
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
    }

    /// The translation and, beside it, what it says back in Vietnamese: two columns of the same width, read
    /// line against line. The back-translation sits on its own cell, so the eye knows which one is sent.
    private var columns: some View {
        HStack(alignment: .top, spacing: 12) {
            VStack(alignment: .leading, spacing: 4) {
                MSLabel(text: model.targetName.isEmpty ? "Bản dịch" : "Bản dịch · \(model.targetName)", color: MS.ink2)
                if model.text.isEmpty {
                    Text("Đang dịch…").font(.system(size: 13)).foregroundColor(MS.ink2)
                } else {
                    translation
                }
            }
            .padding(.vertical, 8)
            .frame(maxWidth: .infinity, alignment: .topLeading)
            VStack(alignment: .leading, spacing: 4) {
                MSLabel(text: "Dịch ngược · Tiếng Việt", color: MS.brandInk)
                Text(meaningShown)
                    .font(.system(size: 14))
                    .foregroundColor((model.meaning ?? "").isEmpty ? MS.ink2 : MS.ink)
                    .lineSpacing(3)
                    .fixedSize(horizontal: false, vertical: true)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 8)
            .frame(maxWidth: .infinity, alignment: .topLeading)
            .background(RoundedRectangle(cornerRadius: MS.radiusSM + 2, style: .continuous).fill(MS.popupCell))
            .accessibilityElement(children: .combine)
        }
    }

    /// The back-translation, or what is known of it: still being written, or lost with the connection.
    private var meaningShown: String {
        if let meaning = model.meaning, !meaning.isEmpty { return meaning }
        return model.busy || model.meaning != nil ? "Đang dịch ngược…" : "Chưa dịch ngược được lần này."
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
        // No title bar and no frame from the system: PopupView draws the sheet, corners and hairline included.
        panel = PopupPanel(contentRect: NSRect(x: 0, y: 0, width: PopupView.singleWidth, height: 120),
                           styleMask: [.nonactivatingPanel, .borderless],
                           backing: .buffered, defer: true)
        panel.isFloatingPanel = true
        panel.level = .floating
        panel.hidesOnDeactivate = false
        panel.isMovableByWindowBackground = true
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        panel.isReleasedWhenClosed = false
        panel.contentView = hosting
        // See-through: only the sheet is painted. No window shadow, which would show grey through the sheet; the
        // sheet's hairline is its edge.
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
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
        // Two columns when a back-translation goes with the translation; the left edge stays, unless the wider
        // popup would leave the screen.
        frame.size = NSSize(width: model.width, height: height)
        if panel.isVisible {
            frame.origin.y = top - height
            if let area = (panel.screen ?? NSScreen.main)?.visibleFrame, frame.maxX > area.maxX - 8 {
                frame.origin.x = max(area.minX + 8, area.maxX - 8 - frame.width)
            }
        }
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
