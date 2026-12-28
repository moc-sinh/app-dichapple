import AppKit
import SwiftUI

/// MSTrans's look on the Mac, the same as on Windows (12/2026): a quiet, cool-neutral page with a breath of the
/// brand's green in it, white surfaces with a hairline, deep emerald only for the one main button and what is
/// chosen, terracotta for the partner, muted status colours that always come with words. The system's own sans
/// everywhere (San Francisco): no serif, no capitals for labels. Light and dark; nothing else in `Sources/`
/// writes a colour. Every pair of words and background is checked at 4.5:1 or better (`SelfCheck.checkLook`).
enum MS {
    // The page, surfaces, lines.
    static let bg = color(0xF6F8F7, 0x101412)
    static let surface = color(0xFFFFFF, 0x171C19)
    static let surface2 = color(0xEEF2F0, 0x1D2320)
    static let sunken = color(0xE2E8E5, 0x252C28)
    static let line = color(0xE1E7E4, 0x2A322E)
    static let lineStrong = color(0x87938D, 0x6F7A74)

    // Words.
    static let ink = color(0x18201C, 0xE7ECE9)
    static let ink2 = color(0x3A4640, 0xC3CBC6)
    static let muted = color(0x5C6862, 0x96A29B)

    // The brand: the main button and what is chosen. Gold marks what needs a look. Terracotta is the partner.
    static let brand = color(0x1F5A43, 0x2F7356)
    static let brandHover = color(0x194B38, 0x367D5E)
    static let brandPressed = color(0x143E2E, 0x29664C)
    static let brandInk = color(0x1F5A43, 0x8FCDB0)
    static let brandSoft = color(0xE4EFE9, 0x1A3027)
    static let onBrand = Color.white
    static let gold = color(0xB38B4D, 0xB38B4D)
    static let accent = color(0xB4532A, 0xB4532A)
    static let accentInk = color(0x97421F, 0xF0A07C)
    static let accentSoft = color(0xF8ECE4, 0x3A241A)

    // States: red, earth yellow, indigo; "fine" is the brand.
    static let danger = color(0xA3392B, 0xC2483A)
    static let dangerInk = color(0x9B3426, 0xF29A8A)
    static let dangerSoft = color(0xF8E7E3, 0x3A1F1B)
    static let warningInk = color(0x7A5513, 0xE5C07A)
    static let warningSoft = color(0xF7EFDC, 0x332A19)
    static let infoInk = color(0x2D4C75, 0xA3C0E8)
    static let infoSoft = color(0xE7EDF5, 0x182638)

    // The room's voices in Hội thoại: an ink for each, so who is speaking shows at a glance in a meeting of four
    // people and more. The first is the partner's terracotta; never the user's emerald or the red of a failure.
    static let voiceInks: [(UInt32, UInt32)] = [
        (0x97421F, 0xF0A07C), (0x2D4C75, 0xA3C0E8), (0x7A3E78, 0xD9A6D6), (0x7A5513, 0xE5C07A),
        (0x1E6278, 0x8CCBE0), (0x9A3A5C, 0xF0A3BF), (0x54498F, 0xB9AFEA), (0x5E5A1E, 0xCFC97A),
    ]
    static let voices: [Color] = MS.voiceInks.map { MS.color($0.0, $0.1) }

    /// Which of the inks a voice Soniox told apart has: by its number, or by the first number that has its name
    /// (a person heard again under a new number keeps their colour once named the same). Nil when not told apart.
    static func voiceIndex(of speaker: String, names: [String: String] = [:]) -> Int? {
        guard var number = Int(speaker), number > 0 else { return nil }
        if let name = names[speaker] {
            number = names.filter { $0.value == name }.compactMap { Int($0.key) }.min() ?? number
        }
        return (number - 1) % voiceInks.count
    }

    static func voice(_ speaker: String, names: [String: String] = [:]) -> Color? {
        voiceIndex(of: speaker, names: names).map { voices[$0] }
    }

    // The translation popup: a pale, sheer rose over the blurred chat (a deep one at night), with inks of its own so that
    // its words stay the clearest thing on it.
    static let popupTop = sheer(0xFFF0F5, 0.52, 0x523541, 0.58)
    static let popupBottom = sheer(0xFFE0EA, 0.46, 0x432A35, 0.58)
    static let popupInk = color(0x1D1216, 0xFBF1F4)
    static let popupInk2 = color(0x43303A, 0xEDE0E5)
    /// The hairline around it, and the light caught by its upper edge.
    static let popupLine = sheer(0xE2AABA, 0.50, 0xFFBED2, 0.22)
    static let popupGleam = sheer(0xFFFFFF, 0.75, 0xFFFFFF, 0.10)
    /// Its buttons: tinted glass, the one to press next in rose.
    static let rose = sheer(0xC95C80, 0.14, 0xFFAAC3, 0.13)
    static let roseHover = sheer(0xC95C80, 0.22, 0xFFAAC3, 0.20)
    static let roseLine = sheer(0xC95C80, 0.26, 0xFFBED2, 0.28)
    static let roseInk = color(0x651633, 0xFFEEF3)
    static let popupButton = sheer(0xFFFFFF, 0.45, 0xFFFFFF, 0.08)
    static let popupButtonHover = sheer(0xFFFFFF, 0.80, 0xFFFFFF, 0.16)

    private static func sheer(_ light: UInt32, _ lightAlpha: CGFloat, _ dark: UInt32, _ darkAlpha: CGFloat) -> Color {
        Color(nsColor: NSColor(name: nil) { appearance in
            let night = appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
            let hex = night ? dark : light
            return NSColor(srgbRed: CGFloat((hex >> 16) & 255) / 255, green: CGFloat((hex >> 8) & 255) / 255, blue: CGFloat(hex & 255) / 255,
                           alpha: night ? darkAlpha : lightAlpha)
        })
    }

    // AppKit's copies, for window backgrounds.
    static let nsBg = nsColor(0xF6F8F7, 0x101412)
    static let nsSurface = nsColor(0xFFFFFF, 0x171C19)

    // Shape: 6 / 10 / 14.
    static let radiusSM: CGFloat = 6
    static let radiusMD: CGFloat = 10
    static let radiusLG: CGFloat = 14

    /// A window's title: the system's sans, semibold. Weight and size carry the hierarchy, not a second typeface.
    static func title(_ size: CGFloat = 22) -> Font { .system(size: size, weight: .semibold) }

    private static func color(_ light: UInt32, _ dark: UInt32) -> Color { Color(nsColor: nsColor(light, dark)) }

    static func nsColor(_ light: UInt32, _ dark: UInt32) -> NSColor {
        NSColor(name: nil) { appearance in
            let rgb = appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua ? dark : light
            return NSColor(srgbRed: CGFloat((rgb >> 16) & 0xFF) / 255, green: CGFloat((rgb >> 8) & 0xFF) / 255,
                           blue: CGFloat(rgb & 0xFF) / 255, alpha: 1)
        }
    }
}

/// What a chip, a note or a dot means. Colour never stands alone: there are always words with it.
enum MSTone {
    case fine, attention, problem, info, quiet, partner

    var ink: Color {
        switch self {
        case .fine: return MS.brandInk
        case .attention: return MS.warningInk
        case .problem: return MS.dangerInk
        case .info: return MS.infoInk
        case .quiet: return MS.ink2
        case .partner: return MS.accentInk
        }
    }

    var soft: Color {
        switch self {
        case .fine: return MS.brandSoft
        case .attention: return MS.warningSoft
        case .problem: return MS.dangerSoft
        case .info: return MS.infoSoft
        case .quiet: return MS.surface2
        case .partner: return MS.accentSoft
        }
    }

    var dot: Color {
        switch self {
        case .fine: return MS.brand
        case .attention: return MS.gold
        case .problem: return MS.danger
        case .info: return MS.infoInk
        case .quiet: return MS.muted
        case .partner: return MS.accent
        }
    }

    var symbol: String {
        switch self {
        case .fine: return "checkmark.circle"
        case .attention: return "exclamationmark.triangle"
        case .problem: return "exclamationmark.circle"
        case .info, .quiet, .partner: return "info.circle"
        }
    }
}

enum MSText {
    /// How tall `text` stands at this width, set as the popup's and the window's translations are.
    static func height(_ text: String, size: CGFloat, weight: NSFont.Weight = .medium, spacing: CGFloat, width: CGFloat) -> CGFloat {
        let style = NSMutableParagraphStyle()
        style.lineSpacing = spacing
        let words = NSAttributedString(string: text, attributes: [.font: NSFont.systemFont(ofSize: size, weight: weight), .paragraphStyle: style])
        return ceil(words.boundingRect(with: NSSize(width: width, height: .greatestFiniteMagnitude), options: [.usesLineFragmentOrigin, .usesFontLeading]).height)
    }
}

/// A group's name: small, semibold, muted, written as a sentence (capitals with Vietnamese marks read badly).
struct MSLabel: View {
    let text: String
    var color: Color = MS.muted

    var body: some View {
        Text(text)
            .font(.system(size: 12, weight: .semibold))
            .foregroundColor(color)
            .lineLimit(1)
            .accessibilityAddTraits(.isHeader)
    }
}

/// A window's title on the page, with what goes with it on the same line. No sentence under it.
struct MSPageTitle<Trailing: View>: View {
    let title: String
    var detail: String?
    @ViewBuilder var trailing: Trailing

    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: 10) {
            Text(title)
                .font(MS.title())
                .foregroundColor(MS.ink)
                .accessibilityAddTraits(.isHeader)
            if let detail, !detail.isEmpty {
                Text(detail).font(.system(size: 13)).foregroundColor(MS.muted)
            }
            Spacer(minLength: 8)
            trailing
        }
    }
}

extension MSPageTitle where Trailing == EmptyView {
    init(title: String, detail: String? = nil) {
        self.init(title: title, detail: detail) { EmptyView() }
    }
}

/// A white surface with a hairline.
struct MSCard<Content: View>: View {
    var padding: CGFloat = 16
    var fill: Color = MS.surface
    @ViewBuilder var content: Content

    var body: some View {
        VStack(alignment: .leading, spacing: 12) { content }
            .padding(padding)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).fill(fill))
            .overlay(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).strokeBorder(MS.line, lineWidth: 1))
    }
}

/// A named group: the label on the page, the rows on a card.
struct MSSection<Content: View>: View {
    let title: String
    @ViewBuilder var content: Content

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            MSLabel(text: title)
            MSCard { content }
        }
    }
}

/// One setting: its name (and a short line under it) on the left, the control on the right.
struct MSRow<Control: View>: View {
    let title: String
    var detail: String?
    @ViewBuilder var control: Control

    var body: some View {
        HStack(alignment: .center, spacing: 16) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.system(size: 13, weight: .medium)).foregroundColor(MS.ink)
                if let detail, !detail.isEmpty {
                    Text(detail)
                        .font(.system(size: 12))
                        .foregroundColor(MS.muted)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
            Spacer(minLength: 12)
            control
        }
    }
}

/// The hairline between rows of a card.
struct MSDivider: View {
    var body: some View {
        Rectangle().fill(MS.line).frame(height: 1).accessibilityHidden(true)
    }
}

/// A state in words, with a dot before it. Rectangular, slightly rounded: never a pill, never colour alone.
struct MSChip: View {
    let text: String
    var tone: MSTone = .quiet

    var body: some View {
        HStack(spacing: 6) {
            Circle().fill(tone.dot).frame(width: 6, height: 6).accessibilityHidden(true)
            Text(text)
                .font(.system(size: 12, weight: .medium))
                .foregroundColor(tone.ink)
                .lineLimit(1)
        }
        .padding(.horizontal, 8)
        .padding(.vertical, 3)
        .background(RoundedRectangle(cornerRadius: MS.radiusSM, style: .continuous).fill(tone.soft))
    }
}

/// Something worth a second look (or an error), on its soft colour, next to where it matters.
struct MSNote<Actions: View>: View {
    let text: String
    var tone: MSTone = .attention
    @ViewBuilder var actions: Actions

    var body: some View {
        HStack(alignment: .top, spacing: 8) {
            Image(systemName: tone.symbol)
                .font(.system(size: 13, weight: .semibold))
                .padding(.top, 1)
                .accessibilityHidden(true)
            Text(text)
                .font(.system(size: 13))
                .fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity, alignment: .leading)
            actions
        }
        .foregroundColor(tone.ink)
        .padding(.horizontal, 12)
        .padding(.vertical, 10)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: MS.radiusSM, style: .continuous).fill(tone.soft))
    }
}

extension MSNote where Actions == EmptyView {
    init(text: String, tone: MSTone = .attention) {
        self.init(text: text, tone: tone) { EmptyView() }
    }
}

/// The buttons: the one main action (emerald), the others (white with a hairline), and quiet ones (words in
/// emerald). `danger` for deleting.
struct MSButtonStyle: ButtonStyle {
    /// rose and sheer: the popup's two, on its rose sheet.
    enum Kind { case primary, secondary, quiet, danger, rose, sheer }

    var kind: Kind = .secondary
    var wide = false
    var height: CGFloat = 32

    func makeBody(configuration: Configuration) -> some View {
        MSButtonBody(configuration: configuration, kind: kind, wide: wide, height: height)
    }
}

private struct MSButtonBody: View {
    let configuration: ButtonStyleConfiguration
    let kind: MSButtonStyle.Kind
    let wide: Bool
    let height: CGFloat
    @Environment(\.isEnabled) private var enabled
    @State private var hovering = false

    var body: some View {
        configuration.label
            .font(.system(size: 13, weight: kind == .quiet ? .medium : .semibold))
            .lineLimit(1)
            .foregroundColor(foreground)
            .padding(.horizontal, kind == .quiet ? 8 : 14)
            .frame(minHeight: height)
            .frame(maxWidth: wide ? .infinity : nil)
            .background(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).fill(background))
            .overlay(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).strokeBorder(border, lineWidth: 1))
            .contentShape(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous))
            .opacity(enabled ? 1 : 0.45)
            .onHover { hovering = $0 && enabled }
    }

    private var pressed: Bool { configuration.isPressed }

    private var foreground: Color {
        switch kind {
        case .primary: return MS.onBrand
        case .secondary: return MS.ink
        case .rose: return MS.roseInk
        case .sheer: return MS.popupInk
        case .quiet: return MS.brandInk
        case .danger: return MS.dangerInk
        }
    }

    private var background: Color {
        switch kind {
        case .primary: return pressed ? MS.brandPressed : hovering ? MS.brandHover : MS.brand
        case .secondary: return pressed ? MS.sunken : hovering ? MS.surface2 : MS.surface
        case .rose: return pressed || hovering ? MS.roseHover : MS.rose
        case .sheer: return pressed || hovering ? MS.popupButtonHover : MS.popupButton
        case .quiet: return pressed ? MS.sunken : hovering ? MS.surface2 : .clear
        case .danger: return pressed ? MS.dangerSoft : hovering ? MS.dangerSoft : MS.surface
        }
    }

    private var border: Color {
        switch kind {
        case .primary: return .clear
        case .rose: return MS.roseLine
        case .secondary: return MS.line
        case .sheer: return MS.popupLine
        case .quiet: return .clear
        case .danger: return MS.line
        }
    }
}

/// A text box on white with the input border.
struct MSField: ViewModifier {
    var height: CGFloat = 32
    var font: Font = .system(size: 13)

    func body(content: Content) -> some View {
        content
            .textFieldStyle(.plain)
            .font(font)
            .foregroundColor(MS.ink)
            .padding(.horizontal, 10)
            .frame(minHeight: height)
            .background(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).fill(MS.surface))
            .overlay(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).strokeBorder(MS.lineStrong.opacity(0.55), lineWidth: 1))
    }
}

/// A long text box (the glossary, a message to translate) with the same border.
struct MSEditor: View {
    @Binding var text: String
    var size: CGFloat = 13
    var minHeight: CGFloat = 90

    var body: some View {
        TextEditor(text: $text)
            .font(.system(size: size))
            .foregroundColor(MS.ink)
            .modifier(ClearEditorBackground())
            .padding(6)
            .frame(minHeight: minHeight)
            .background(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).fill(MS.surface))
            .overlay(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).strokeBorder(MS.lineStrong.opacity(0.55), lineWidth: 1))
    }
}

private struct ClearEditorBackground: ViewModifier {
    func body(content: Content) -> some View {
        if #available(macOS 13.0, *) {
            content.scrollContentBackground(.hidden)
        } else {
            content
        }
    }
}

/// The segmented block: one of a few ways, the chosen one raised on white. A marked one has a red dot before
/// its name (a recording light: Hội thoại's microphone is on), and the mark's words for VoiceOver.
struct MSSegmented<Value: Hashable>: View {
    @Binding var selection: Value
    let options: [(value: Value, title: String)]
    var marks: [Value: String] = [:]

    var body: some View {
        HStack(spacing: 2) {
            ForEach(Array(options.enumerated()), id: \.offset) { _, option in
                let chosen = option.value == selection
                let mark = marks[option.value]
                Button {
                    selection = option.value
                } label: {
                    HStack(spacing: 6) {
                        if mark != nil {
                            Circle().fill(MS.danger).frame(width: 7, height: 7).accessibilityHidden(true)
                        }
                        Text(option.title)
                    }
                        .font(.system(size: 13, weight: chosen ? .semibold : .regular))
                        .foregroundColor(chosen ? MS.ink : MS.muted)
                        .lineLimit(1)
                        .padding(.horizontal, 12)
                        .frame(maxWidth: .infinity, minHeight: 28)
                        .background(
                            RoundedRectangle(cornerRadius: MS.radiusSM + 1, style: .continuous)
                                .fill(chosen ? MS.surface : Color.clear)
                        )
                        .overlay(
                            RoundedRectangle(cornerRadius: MS.radiusSM + 1, style: .continuous)
                                .strokeBorder(chosen ? MS.line : Color.clear, lineWidth: 1)
                        )
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(mark.map { "\(option.title), \($0)" } ?? option.title)
                .accessibilityAddTraits(chosen ? .isSelected : [])
            }
        }
        .padding(2)
        .background(RoundedRectangle(cornerRadius: MS.radiusMD - 1, style: .continuous).fill(MS.surface2))
        .overlay(RoundedRectangle(cornerRadius: MS.radiusMD - 1, style: .continuous).strokeBorder(MS.line, lineWidth: 1))
    }
}

extension View {
    /// Switches and checkboxes in the brand's emerald.
    func msControls() -> some View {
        self.tint(MS.brand).accentColor(MS.brand)
    }
}

/// MSTrans's windows on the page colour, title bar included.
enum MSWindow {
    @MainActor
    static func dress(_ window: NSWindow, surface: Bool = false) {
        window.backgroundColor = surface ? MS.nsSurface : MS.nsBg
        window.titlebarAppearsTransparent = true
    }
}
