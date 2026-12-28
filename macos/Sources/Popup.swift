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
    /// What the user typed, once the translation has taken its place in the chat box.
    @Published var original: String?
    @Published var note: String?
    /// An amount that is on one side only.
    @Published var warning: String?
    /// How putting the translation in the chat box went; said in `status` only when there is something to do.
    @Published var outcome: ReplaceResult?
    /// A long message: a wider popup, so that it is read without scrolling.
    @Published var wide = false
    /// The tallest a translation may be before its words scroll: what the screen leaves it.
    @Published var room: CGFloat = 600
    @Published var canCopy = false
    @Published var canApply = false
    @Published var canUndo = false
    @Published var showsSettings = false
    @Published var showsAccessibility = false
    @Published var showsAccess = false
    /// The tab of Cửa sổ dịch to paste the message in, when a shortcut could not read it.
    @Published var pasteTab: MainTab?
    @Published var hovering = false

    var copy: () -> Void = {}
    var apply: () -> Void = {}
    var undo: () -> Void = {}
    var close: () -> Void = {}
    var openSettings: () -> Void = {}
    var openAccessibility: () -> Void = {}
    var openAccess: () -> Void = {}
    var openPaste: (MainTab) -> Void = { _ in }

    var width: CGFloat { wide ? PopupView.wideWidth : PopupView.width }

    /// Its translation would take more than some ten lines (a Chinese character is two or three Vietnamese letters).
    static func isLong(_ text: String) -> Bool {
        let chinese = text.unicodeScalars.filter { (0x2E80...0x9FFF).contains($0.value) }.count
        return text.count + chinese * 3 / 2 > 450 || text.split(separator: "\n").count > 9
    }

    func reset() {
        heading = ""; text = ""; status = ""; failed = false; busy = false; note = nil
        warning = nil; outcome = nil; wide = false
        original = nil
        canCopy = false; canApply = false; canUndo = false
        showsSettings = false; showsAccessibility = false; showsAccess = false; pasteTab = nil
    }
}

struct PopupView: View {
    static let width: CGFloat = 440
    static let wideWidth: CGFloat = 640
    private static let textSize: CGFloat = 16
    private static let textSpacing: CGFloat = 4
    /// The sheet's corners. The panel has no frame of its own: the sheet is its shape.
    static let corner: CGFloat = 14

    @ObservedObject var model: PopupModel

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .center, spacing: 8) {
                Text(model.heading)
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundColor(MS.popupInk)
                    .lineLimit(1)
                    .accessibilityAddTraits(.isHeader)
                Spacer(minLength: 8)
                if model.busy { ProgressView().controlSize(.small).scaleEffect(0.75).frame(width: 16, height: 16) }
                Button(action: { model.close() }) {
                    Image(systemName: "xmark")
                        .font(.system(size: 10, weight: .bold))
                        .foregroundColor(MS.popupInk2)
                        .frame(width: 22, height: 22)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .help("Đóng")
                .accessibilityLabel("Đóng")
            }
            if let original = model.original, !original.isEmpty {
                HStack(alignment: .firstTextBaseline, spacing: 8) {
                    MSLabel(text: "Bạn viết", color: MS.popupInk2)
                    Text(original)
                        .font(.system(size: 13))
                        .foregroundColor(MS.popupInk2)
                        .lineLimit(3)
                        .fixedSize(horizontal: false, vertical: true)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
                .accessibilityElement(children: .combine)
            }
            if !model.text.isEmpty {
                // The popup is as tall as its words; only taller than the screen do they scroll.
                if MSText.height(model.text, size: PopupView.textSize, spacing: PopupView.textSpacing, width: model.width - 30) > model.room {
                    ScrollView { translation }.frame(height: model.room)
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
                        .foregroundColor(MS.popupInk2)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
            if !buttons.isEmpty {
                HStack(spacing: 8) {
                    ForEach(buttons, id: \.title) { button in
                        Button(button.title, action: button.action)
                            .buttonStyle(MSButtonStyle(kind: button.main ? .rose : .sheer, height: 28))
                    }
                    Spacer(minLength: 0)
                }
                .padding(.top, 2)
            }
        }
        .padding(EdgeInsets(top: 12, leading: 16, bottom: 14, trailing: 12))
        .frame(width: model.width, alignment: .leading)
        .fixedSize(horizontal: false, vertical: true)
        // A sheer rose sheet with a hairline: the colours of the chat under it show through, its words do not.
        .background(
            RoundedRectangle(cornerRadius: PopupView.corner, style: .continuous)
                .fill(LinearGradient(colors: [MS.popupTop, MS.popupBottom], startPoint: .top, endPoint: .bottom))
                .opacity(PopupBlur.sheet)
        )
        .background(PopupBlur())
        .overlay(
            RoundedRectangle(cornerRadius: PopupView.corner - 1, style: .continuous)
                .strokeBorder(LinearGradient(colors: [MS.popupGleam, .clear], startPoint: .top, endPoint: .center), lineWidth: 1)
                .padding(1)
                .allowsHitTesting(false)
        )
        .overlay(
            RoundedRectangle(cornerRadius: PopupView.corner, style: .continuous)
                .strokeBorder(MS.popupLine, lineWidth: 1)
                .allowsHitTesting(false)
        )
        .onHover { model.hovering = $0 }
    }

    private var translation: some View {
        Text(model.text)
            .font(.system(size: PopupView.textSize, weight: .medium))
            .foregroundColor(MS.popupInk)
            .lineSpacing(PopupView.textSpacing)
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
        if let tab = model.pasteTab { list.append(PopupButton(title: "Dán vào Cửa sổ dịch", main: list.isEmpty, action: { model.openPaste(tab) })) }
        if model.canUndo { list.append(PopupButton(title: "Hoàn tác", main: false, action: model.undo)) }
        if model.canCopy { list.append(PopupButton(title: "Sao chép", main: list.isEmpty, action: model.copy)) }
        return list
    }
}

/// The chat behind the popup, blurred: its words and the popup's do not mix.
struct PopupBlur: NSViewRepresentable {
    static var material = NSVisualEffectView.Material.popover
    /// How much of the rose sheet lies over the blur. (Changed only for `Screens`'s pictures.)
    static var sheet = 1.0

    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.blendingMode = .behindWindow
        view.material = PopupBlur.material
        // MSTrans is never the app in front while the popup shows.
        view.state = .active
        view.maskImage = PopupBlur.corners
        return view
    }

    func updateNSView(_ view: NSVisualEffectView, context: Context) {}

    private static let corners: NSImage = {
        let corner = PopupView.corner
        let image = NSImage(size: NSSize(width: corner * 2 + 1, height: corner * 2 + 1), flipped: false) { rect in
            NSColor.black.setFill()
            NSBezierPath(roundedRect: rect, xRadius: corner, yRadius: corner).fill()
            return true
        }
        image.capInsets = NSEdgeInsets(top: corner, left: corner, bottom: corner, right: corner)
        image.resizingMode = .stretch
        return image
    }()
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
        panel = PopupPanel(contentRect: NSRect(x: 0, y: 0, width: PopupView.width, height: 120),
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
        // Under the heading, what the user typed, a warning, the status and the buttons.
        model.room = max(200, screenArea.height - 300)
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
        let area = screenArea
        let height = min(max(hosting.fittingSize.height, 60), area.height - 16)
        var frame = panel.frame
        let top = frame.maxY
        frame.size = NSSize(width: model.width, height: height)
        if panel.isVisible {
            // The top edge stays, until the bottom of the screen: then the popup grows upwards.
            frame.origin.y = max(top - height, area.minY + 8)
            frame.origin.x = max(area.minX + 8, min(frame.origin.x, area.maxX - 8 - frame.width))
        }
        panel.setFrame(frame, display: true)
    }

    /// The screen the popup is on, or will be.
    private var screenArea: NSRect {
        let mouse = NSEvent.mouseLocation
        let screen = panel.isVisible ? panel.screen : NSScreen.screens.first { $0.frame.contains(mouse) }
        return (screen ?? NSScreen.main)?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
    }

    private func place() {
        let mouse = NSEvent.mouseLocation
        let area = screenArea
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
