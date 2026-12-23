import AppKit
import SwiftUI
import UniformTypeIdentifiers

extension Notification.Name {
    /// The owner took MSTrans back: the microphone stops at once.
    static let accessLost = Notification.Name("MSTransAccessLost")
}

/// Whether this Mac runs Hội thoại: the iPhone's model is `@Observable`, and the Mac's own voices are read
/// into sound the iPhone's way only from macOS 14.
enum Conversations {
    static var available: Bool {
        if #available(macOS 14.0, *) { return true }
        return false
    }

    /// MSTrans may be used (the owner's approval, where the build asks for it).
    static var allowed: Bool {
        let access = Access.shared
        return !access.configured || access.active
    }
}

/// Hold to talk and let go to translate, or tap, speak and tap again: the Tôi nói button and the Space bar alike.
@available(macOS 14.0, *)
@MainActor @Observable
final class TalkPress {
    /// A tap (not a hold) started the user's turn: the next press ends it.
    private(set) var latched = false
    @ObservationIgnored private var pressedAt: Date?

    func down(_ model: ConversationModel) {
        guard pressedAt == nil else { return }
        pressedAt = Date()
        // The second press of a tapped turn ends it when it is let go.
        if latched, model.talking || model.starting { return }
        latched = false
        model.talk(true)
    }

    func up(_ model: ConversationModel) {
        guard let pressed = pressedAt else { return }
        pressedAt = nil
        if latched {
            latched = false
            model.talk(false)
        } else if Date().timeIntervalSince(pressed) < 0.35 {
            latched = true
        } else {
            model.talk(false)
        }
    }

    /// The turn ended another way (listening stopped): the next press starts a new one.
    func reset() {
        latched = false
        pressedAt = nil
    }
}

/// The meeting while MSTrans runs: made the first time the Hội thoại tab is opened. Closing or hiding the main
/// window stops listening; the meeting stays to come back to. Another tab leaves the microphone on.
@available(macOS 14.0, *)
@MainActor
final class ConversationHost {
    let model: ConversationModel
    let press: TalkPress
    private let allowed: @MainActor () -> Bool
    private var failures: NSObjectProtocol?

    init(model: ConversationModel, allowed: @escaping @MainActor () -> Bool) {
        self.model = model
        self.allowed = allowed
        press = TalkPress()
        // Also while another tab is shown: the problem waits on the Hội thoại tab.
        failures = NotificationCenter.default.addObserver(forName: MeetingStore.failureNotification, object: nil,
                                                          queue: .main) { [weak self] notification in
            let message = notification.userInfo?["message"] as? String
            MainActor.assumeIsolated {
                if let message { self?.model.problem = message }
            }
        }
    }

    convenience init() {
        self.init(model: ConversationModel(hasAccess: { Conversations.allowed }), allowed: { Conversations.allowed })
    }

    /// Dịch liền cannot speak every language: Tôi nói waits for Chính xác then.
    var canTalk: Bool { !model.finishingCapture && !(model.engine == .live && !model.liveSpeaksPartner) }

    func talk(down: Bool) {
        if down {
            guard allowed() else {
                AppDelegate.shared?.showAccess()
                return
            }
            press.down(model)
        } else {
            press.up(model)
        }
    }

    func listen() {
        guard allowed() else {
            AppDelegate.shared?.showAccess()
            return
        }
        model.requestStart()
    }

    /// Closing the window preserves the last spoken words for the minutes.
    func stop() {
        press.reset()
        model.stop()
    }

    func abort() {
        press.reset()
        model.abort()
    }

    /// The tab or the window went out of sight: a held or tapped Tôi nói is translated as it stands, and its key
    /// or button, let go elsewhere, cannot leave it on.
    func endTurn() {
        press.reset()
        model.talk(false)
    }
}

@available(macOS 14.0, *)
private enum ConversationSheet: Identifiable {
    case summary, saved, topic
    case enlarged(ConversationModel.Entry)

    var id: String {
        switch self {
        case .summary: return "summary"
        case .saved: return "saved"
        case .topic: return "topic"
        case .enlarged(let entry): return "enlarged-" + entry.id.uuidString
        }
    }
}

/// The Hội thoại tab: what the others say comes up as Vietnamese, read aloud too with Đọc to; Tôi nói (or Space)
/// turns the user's Vietnamese into the partners' language, read aloud. The iPhone tab's model, laid out as on the
/// phone: the state and two menus (Cuộc họp, Tuỳ chọn) on top, then who is spoken with and how, the transcript,
/// and Nghe and Tôi nói at the bottom with the meeting's name and cost.
@available(macOS 14.0, *)
struct ConversationWindowView: View {
    let host: ConversationHost
    /// Sample sentences instead of the meeting's, for `--screens`, and the names given to their voices.
    var demo: [ConversationModel.Entry]?
    var demoNames: [String: String] = [:]
    @Bindable private var model: ConversationModel
    @State private var sheet: ConversationSheet?
    /// The transcript keeps its last sentence in view until the user scrolls up to read.
    @State private var following = true
    @State private var unseen = false

    private static let bottom = "bottom"

    init(host: ConversationHost, demo: [ConversationModel.Entry]? = nil, demoNames: [String: String] = [:]) {
        self.host = host
        self.demo = demo
        self.demoNames = demoNames
        _model = Bindable(wrappedValue: host.model)
    }

    var body: some View {
        VStack(spacing: 0) {
            header
            choices
            MSDivider()
            transcript
            controls
        }
        .background(MS.bg)
        .frame(minWidth: 560, minHeight: 440)
        .msControls()
        .sheet(item: $sheet) { which in
            switch which {
            case .summary: SummarySheet(model: model)
            case .saved: SavedMeetingsSheet()
            case .topic: TopicSheet(model: model)
            case .enlarged(let entry): EnlargedSheet(entry: entry)
            }
        }
        .onChange(of: model.talking) { _, talking in
            if !talking, !model.starting { host.press.reset() }
        }
        // Another tab chosen, or the window closed: a held Tôi nói cannot be let go here any more.
        .onDisappear { host.endTurn() }
        .onReceive(NotificationCenter.default.publisher(for: .accessLost)) { _ in host.abort() }
    }

    private var entries: [ConversationModel.Entry] { demo ?? model.entries }

    /// The names the user gave the room's voices, by their number.
    private var speakerNames: [String: String] { demo == nil ? (model.meeting.speakerNames ?? [:]) : demoNames }

    // MARK: Header

    /// What Hội thoại is doing on the left; the meeting's menu and the options on the right.
    private var header: some View {
        HStack(spacing: 8) {
            ConversationStatusChip(model: model, sentences: demo?.count)
            Spacer(minLength: 12)
            menuButton("Cuộc họp", symbol: "doc.text") { meetingMenu }
            menuButton("Tuỳ chọn", symbol: "slider.horizontal.3") { optionsMenu }
        }
        .padding(.horizontal, 20)
        .padding(.top, 12)
        .padding(.bottom, 10)
    }

    /// Chosen before a meeting: who is spoken with, how, and whether the translation is read aloud. The rest is in
    /// Tuỳ chọn.
    private var choices: some View {
        HStack(alignment: .bottom, spacing: 14) {
            choice("Tiếng đối tác") {
                Picker("Tiếng đối tác", selection: $model.partnerCode) {
                    Text("Tự động · \(MacInfo.title(model.partnerLanguage.name))").tag(Language.autoCode)
                    Divider()
                    ForEach(Language.all, id: \.code) { language in
                        Text("\(MacInfo.title(language.name)) · \(language.label)").tag(language.code)
                    }
                }
                .labelsHidden()
                .fixedSize()
            }
            choice("Cách dịch") {
                Picker("Cách dịch", selection: $model.engine) {
                    ForEach(ConversationModel.Engine.allCases) { Text($0.title).tag($0) }
                }
                .labelsHidden()
                .fixedSize()
                .disabled(model.running || model.starting || model.finishingCapture)
                .help(model.running ? "Dừng nghe để đổi cách dịch" : "Cách nghe và dịch lời mọi người")
            }
            Toggle("Đọc to", isOn: $model.readAloud)
                .toggleStyle(.checkbox)
                .font(.system(size: 13))
                .foregroundColor(MS.ink)
                .padding(.bottom, 3)
                .help("Đọc to bản dịch lời đối tác. Máy đọc lúc phòng ngừng nói, để micro không nghe lại tiếng loa.")
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 20)
        .padding(.bottom, 12)
    }

    private func choice<Content: View>(_ title: String, @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title).font(.system(size: 12)).foregroundColor(MS.muted)
            content()
        }
    }

    /// A menu that looks like the window's other buttons: white with a hairline, its name and an arrow.
    private func menuButton<Items: View>(_ title: String, symbol: String, @ViewBuilder items: () -> Items) -> some View {
        Menu {
            items()
        } label: {
            HStack(spacing: 5) {
                Image(systemName: symbol).font(.system(size: 12))
                Text(title).font(.system(size: 13, weight: .medium))
            }
            .foregroundColor(MS.ink)
        }
        .menuStyle(.button)
        .buttonStyle(.borderless)
        // A borderless menu takes the window's tint for its words: the emerald readable on white and in the dark.
        .tint(MS.brandInk)
        .menuIndicator(.visible)
        .fixedSize()
        .padding(.horizontal, 10)
        .frame(height: 30)
        .background(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).fill(MS.surface))
        .overlay(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).strokeBorder(MS.line, lineWidth: 1))
        .help(title)
        .accessibilityLabel(title)
    }

    /// The meeting itself: a new one, the saved ones, what it is about, its summary and minutes.
    @ViewBuilder private var meetingMenu: some View {
        Button("Cuộc họp mới") { model.newMeeting() }
            .disabled(!model.canStartNewMeeting)
        Button("Cuộc họp đã lưu…") { sheet = .saved }
        Button(model.topic.isEmpty ? "Chủ đề cuộc họp…" : "Chủ đề: \(model.topic)") { sheet = .topic }
        Divider()
        Button("Tóm tắt cuộc họp") {
            sheet = .summary
            Task { await model.summarizeCurrent() }
        }
        .disabled(model.meeting.lines.isEmpty)
        Button("Chép biên bản") { ChatBox.copy(model.meeting.transcript) }
            .disabled(model.meeting.lines.isEmpty)
        Button("Lưu biên bản thành tệp…") { MinutesFile.save(model.meeting) }
            .disabled(model.meeting.lines.isEmpty)
    }

    /// How the others' words are translated and read, how the transcript looks, and Hội thoại's settings.
    @ViewBuilder private var optionsMenu: some View {
        Picker("Dịch lời đối phương", selection: $model.quality) {
            ForEach(ConversationModel.Quality.allCases) { Text($0.title).tag($0) }
        }
        Picker("Giọng đọc", selection: $model.voice) {
            ForEach(ConversationModel.voices, id: \.id) { Text(MacInfo.onMac($0.name)).tag($0.id) }
        }
        Toggle("Thuật ngữ đông lạnh, hoa quả", isOn: $model.trade)
        Picker("Ngừng bao lâu là hết câu", selection: $model.silence) {
            ForEach(ConversationModel.silenceChoices, id: \.self) { seconds in
                Text(String(format: "%.1f giây", seconds).replacingOccurrences(of: ".", with: ",")).tag(seconds)
            }
        }
        Picker("Cỡ chữ", selection: $model.textSize) {
            ForEach(ConversationModel.TextSize.allCases) { Text($0.title).tag($0) }
        }
        Toggle("Hiện câu gốc", isOn: $model.showsOriginal)
        Divider()
        Button("Cài đặt Hội thoại…") {
            SettingsNavigation.shared.page = .conversation
            AppDelegate.shared?.showSettings()
        }
        Button("Sao chép nhật ký tốc độ") { ChatBox.copy(model.speedLogText) }
    }

    // MARK: Transcript

    /// The others' sentences come up once they are recognised: a cough, dropped then, never flashes up.
    /// Meanwhile one line at the bottom says something is coming.
    private var transcript: some View {
        let shown = entries.filter { $0.mine || $0.state != .recognizing }
        let pending = entries.count - shown.count
        return ScrollViewReader { proxy in
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 10) {
                    if entries.isEmpty { emptyState }
                    ForEach(ConversationModel.blocks(shown), id: \.first?.id) { block in
                        ConversationBlockCard(entries: block,
                                              size: model.textSize,
                                              showsOriginal: model.showsOriginal,
                                              retry: { model.retry($0) },
                                              repeatAloud: { model.repeatAloud($0) },
                                              enlarge: { sheet = .enlarged($0) },
                                              speakerNames: speakerNames,
                                              nameSpeaker: demo == nil ? { model.nameSpeaker($0, as: $1) } : nil)
                    }
                    if pending > 0 {
                        HStack(spacing: 8) {
                            ProgressView().controlSize(.small)
                            Text(pending > 1 ? "Đang nhận \(pending) câu vừa nói…" : "Đang nhận câu vừa nói…")
                                .font(.system(size: 13))
                                .foregroundColor(MS.muted)
                        }
                        .padding(.horizontal, 4)
                    }
                    Color.clear.frame(height: 1).id(Self.bottom)
                }
                .padding(.horizontal, 24)
                .padding(.vertical, 18)
                .frame(maxWidth: 860)
                .frame(maxWidth: .infinity)
            }
            .modifier(FollowsBottom(following: $following))
            .onChange(of: TranscriptEnd(last: shown.last?.id, count: shown.count, pending: pending)) { _, _ in
                if following {
                    withAnimation(.easeOut(duration: 0.2)) { proxy.scrollTo(Self.bottom, anchor: .bottom) }
                } else {
                    unseen = true
                }
            }
            // The last sentence growing word by word: kept in view, without an animation for each word.
            .onChange(of: shown.last.map { "\($0.text.count) \($0.translation.count) \($0.state)" }) { _, _ in
                if following { proxy.scrollTo(Self.bottom, anchor: .bottom) }
            }
            .onChange(of: following) { _, now in
                if now { unseen = false }
            }
            .onAppear { proxy.scrollTo(Self.bottom, anchor: .bottom) }
            .overlay(alignment: .bottom) {
                if unseen, !following {
                    Button {
                        following = true
                        withAnimation(.easeOut(duration: 0.25)) { proxy.scrollTo(Self.bottom, anchor: .bottom) }
                    } label: {
                        Label("Câu mới", systemImage: "arrow.down")
                    }
                    .buttonStyle(MSButtonStyle(kind: .primary, height: 30))
                    .shadow(color: .black.opacity(0.12), radius: 8, y: 2)
                    .padding(.bottom, 10)
                }
            }
        }
    }

    /// The first time, or after Cuộc họp mới: three steps, and only what is missing.
    private var emptyState: some View {
        MSCard(padding: 22) {
            Text("Sẵn sàng nghe")
                .font(MS.title(20))
                .foregroundColor(MS.ink)
            step(1, "Bấm **Nghe** rồi để máy Mac gần người nói. Lời đối tác hiện bằng tiếng Việt ở đây"
                 + (model.readAloud ? ", và được đọc to." : "."))
            step(2, "Đến lượt bạn: **giữ Tôi nói** (hoặc phím **Space**) trong lúc nói tiếng Việt, thả ra để dịch sang "
                 + "\(model.partnerLanguage.name) và đọc to cho mọi người.")
            step(3, "Bấm chuột phải vào một câu để đọc lại, chép hoặc hiện to cho đối tác xem.")
            MSDivider()
            Text(engineLine)
                .font(.system(size: 12))
                .foregroundColor(MS.muted)
                .fixedSize(horizontal: false, vertical: true)
            ForEach(missing, id: \.self) { text in
                MSNote(text: text, tone: .attention) {
                    Button("Mở Cài đặt") {
                        SettingsNavigation.shared.page = text.contains("OpenAI") ? .ai : .conversation
                        AppDelegate.shared?.showSettings()
                    }
                    .buttonStyle(MSButtonStyle(kind: .secondary, height: 26))
                }
            }
            Text(costLine)
                .font(.system(size: 12))
                .foregroundColor(MS.muted)
        }
        .frame(maxWidth: 640, alignment: .leading)
    }

    private func step(_ number: Int, _ text: String) -> some View {
        HStack(alignment: .top, spacing: 10) {
            Text("\(number)")
                .font(.system(size: 12, weight: .semibold))
                .foregroundColor(MS.brandInk)
                .frame(width: 22, height: 22)
                .background(Circle().fill(MS.brandSoft))
            Text(LocalizedStringKey(text))
                .font(.system(size: 13))
                .foregroundColor(MS.ink2)
                .fixedSize(horizontal: false, vertical: true)
                .padding(.top, 2)
        }
    }

    private var engineLine: String {
        let way: String
        switch model.engine {
        case .soniox:
            way = SharedStore.apiKey == nil
                ? "Soniox, chữ và bản dịch chạy ngay khi mọi người đang nói"
                : "Soniox, chữ chạy ngay khi mọi người nói, hết câu GPT dịch lại cho chuẩn"
        case .live:
            way = "Dịch liền, chữ và giọng chạy ngay khi người khác nói, hết câu GPT dịch lại chữ cho chuẩn"
        case .accurate:
            way = "Chính xác, chữ hiện sau mỗi câu, dùng thuật ngữ và ngữ cảnh cuộc họp"
        }
        return "Cách dịch: \(way). Đổi ở ô Cách dịch phía trên."
    }

    /// What keeps the chosen way from working, each with the way to fix it.
    private var missing: [String] {
        var notes: [String] = []
        let partner = model.partnerLanguage.name
        if model.engine != .soniox, SharedStore.apiKey == nil {
            notes.append("Chưa có OpenAI API key: Chính xác và Dịch liền cần key này.")
        }
        if model.engine == .soniox {
            if SharedStore.sonioxKey == nil { notes.append("Chưa có key Soniox. Dán key trong Cài đặt › Hội thoại.") }
            if !model.sonioxHearsPartner { notes.append("Soniox chưa nghe được \(partner). Đổi Cách dịch sang Chính xác (ô Cách dịch phía trên).") }
        }
        if model.engine == .live, !model.liveSpeaksPartner {
            notes.append("Dịch liền chưa đọc được \(partner). Muốn nói, đổi Cách dịch sang Chính xác (ô Cách dịch phía trên).")
        }
        if GoogleVoice.name(of: model.voice) != nil, SharedStore.googleKey == nil {
            notes.append("Chưa có key Google nên đang đọc bằng giọng Mac. Dán key trong Cài đặt › Hội thoại.")
        }
        return notes
    }

    private var hourlyCost: Double {
        CostMeter.perHour(live: model.engine == .live, soniox: model.engine == .soniox,
                          translatesAgain: model.engine == .live || (model.engine == .soniox && SharedStore.apiKey != nil),
                          model: model.quality.model,
                          readAloud: model.readAloud, openAIVoice: ConversationModel.isOpenAIVoice(model.voice))
    }

    private var costLine: String {
        model.engine == .soniox
            ? "Ước tính \(CostMeter.text(hourlyCost)) mỗi giờ họp."
            : "Ước tính \(CostMeter.text(hourlyCost)) mỗi giờ có người nói; khoảng lặng không tính tiền."
    }

    // MARK: Controls

    /// What the user wrote it was about (Chủ đề cuộc họp), or when it started.
    private var meetingName: String {
        if let topic = model.meeting.topic, !topic.isEmpty { return topic }
        return "Cuộc họp \(model.meeting.title)"
    }

    private var controls: some View {
        VStack(spacing: 10) {
            if let problem = model.problem {
                MSNote(text: MacInfo.onMac(problem), tone: .problem) {
                    HStack(spacing: 4) {
                        if model.micDenied {
                            Button("Mở cài đặt Micro") { MacInfo.openMicrophoneSettings() }
                                .buttonStyle(MSButtonStyle(kind: .secondary, height: 26))
                        }
                        Button {
                            model.problem = nil
                        } label: {
                            Image(systemName: "xmark").font(.system(size: 10, weight: .bold)).frame(width: 22, height: 22)
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel("Đóng thông báo")
                    }
                }
            }
            HStack(spacing: 12) {
                ListenControl(model: model) { host.listen() }
                TalkControl(model: model, press: host.press, enabled: host.canTalk) { host.talk(down: $0) }
            }
            // Under the buttons, as on the phone: the meeting and what it has cost so far.
            HStack(spacing: 6) {
                Text(meetingName)
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundColor(MS.ink2)
                    .lineLimit(1)
                    .truncationMode(.tail)
                Text("·").font(.system(size: 12)).foregroundColor(MS.muted).accessibilityHidden(true)
                Text("Chi phí \(CostMeter.text(model.spent)) (ước tính)")
                    .font(.system(size: 12))
                    .foregroundColor(MS.muted)
                    .lineLimit(1)
                    .fixedSize()
                    .help("Ước tính tham khảo, chưa đối chiếu hoá đơn. \(costLine)")
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 2)
        }
        .padding(.horizontal, 20)
        .padding(.top, 14)
        .padding(.bottom, 12)
        .frame(maxWidth: .infinity)
        .background(MS.surface)
        .overlay(alignment: .top) { MSDivider() }
    }
}

/// What Hội thoại is doing, in words, with the time listened.
@available(macOS 14.0, *)
private struct ConversationStatusChip: View {
    let model: ConversationModel
    /// The sample's count, for `--screens`.
    var sentences: Int?

    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { context in
            let now = describe(at: context.date)
            MSChip(text: now.text, tone: now.tone)
        }
    }

    private func describe(at now: Date) -> (text: String, tone: MSTone) {
        if let sentences { return sentences == 0 ? ("Chưa nghe", .quiet) : ("Đã dừng · \(sentences) câu", .quiet) }
        if model.starting { return ("Đang mở micro…", .info) }
        guard model.running, let started = model.startedAt else {
            return model.meeting.lines.isEmpty ? ("Chưa nghe", .quiet) : ("Đã dừng · \(model.meeting.lines.count) câu", .quiet)
        }
        if model.interrupted { return ("Tạm dừng: micro đang bận", .attention) }
        if model.speakingMine { return ("Đang đọc câu của bạn", .info) }
        if model.speaking { return ("Đang đọc bản dịch", .info) }
        if model.talking { return ("Đang nghe bạn nói", .partner) }
        let seconds = max(0, Int(now.timeIntervalSince(started)))
        let time = String(format: "%d:%02d", seconds / 60, seconds % 60)
        return (model.hearsSpeech ? "Đang nghe · \(time) · có người nói" : "Đang nghe · \(time)", .fine)
    }
}

/// Start and stop listening; the ring follows the room's loudness. Its own view, so the meter (ten times a
/// second) does not draw the transcript again. ⌘↩ too.
@available(macOS 14.0, *)
private struct ListenControl: View {
    let model: ConversationModel
    var listen: () -> Void

    var body: some View {
        Button {
            if model.running || model.starting { model.stop() } else { listen() }
        } label: {
            HStack(spacing: 10) {
                ZStack {
                    Circle()
                        .stroke(model.running ? MS.danger : MS.onBrand, lineWidth: 2)
                        .scaleEffect(0.7 + model.level * 0.3)
                        .opacity(model.running ? 1 : 0)
                    if model.starting {
                        ProgressView().controlSize(.small)
                    } else {
                        Image(systemName: model.running ? "stop.fill" : "waveform")
                            .font(.system(size: 15, weight: .semibold))
                    }
                }
                .frame(width: 28, height: 28)
                .animation(.easeOut(duration: 0.1), value: model.level)
                Text(model.running || model.starting ? "Dừng" : model.finishingCapture ? "Đang chốt câu…" : "Nghe")
                    .font(.system(size: 15, weight: .semibold))
            }
            .foregroundColor(model.running ? MS.dangerInk : MS.onBrand)
            .padding(.leading, 14)
            .padding(.trailing, 18)
            .frame(height: 52)
            .background(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).fill(model.running ? MS.surface : MS.brand))
            .overlay(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).strokeBorder(model.running ? MS.line : Color.clear, lineWidth: 1))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(model.finishingCapture)
        .keyboardShortcut(.return, modifiers: .command)
        .help(model.running || model.starting ? "Dừng nghe (⌘↩)" : "Bắt đầu nghe (⌘↩)")
        .accessibilityLabel(model.running || model.starting ? "Dừng nghe" : "Bắt đầu nghe")
    }
}

/// Tôi nói: hold while speaking Vietnamese and let go, or press once, speak, press again. While listening it is
/// the one filled button; while the user speaks it turns terracotta.
@available(macOS 14.0, *)
private struct TalkControl: View {
    let model: ConversationModel
    let press: TalkPress
    let enabled: Bool
    var talk: (Bool) -> Void

    var body: some View {
        let active = model.talking
        let filled = active || model.running
        HStack(spacing: 12) {
            Image(systemName: active ? "mic.fill" : "mic")
                .font(.system(size: 17, weight: .semibold))
            VStack(alignment: .leading, spacing: 1) {
                Text(active ? "Đang nghe bạn…" : "Tôi nói")
                    .font(.system(size: 15, weight: .semibold))
                Text(subtitle)
                    .font(.system(size: 12))
                    .lineLimit(1)
                    .opacity(0.85)
            }
            Spacer(minLength: 0)
        }
        .foregroundColor(filled ? MS.onBrand : MS.ink)
        .padding(.horizontal, 16)
        .frame(maxWidth: .infinity, minHeight: 52)
        .background(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous)
            .fill(active ? MS.accent : filled ? MS.brand : MS.surface))
        .overlay(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous)
            .strokeBorder(filled ? Color.clear : MS.line, lineWidth: 1))
        .opacity(enabled ? 1 : 0.45)
        .contentShape(Rectangle())
        .gesture(DragGesture(minimumDistance: 0)
            .onChanged { _ in talk(true) }
            .onEnded { _ in talk(false) },
                 including: enabled ? .all : .none)
        .help("Giữ để nói, hoặc giữ phím Space")
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(active ? "Đang nghe bạn nói" : "Tôi nói, sang \(model.partnerLanguage.name)")
        .accessibilityAddTraits(.isButton)
        .accessibilityAction { model.talk(!model.talking) }
    }

    private var subtitle: String {
        if model.talking { return press.latched ? "Nói xong, bấm lần nữa để dịch" : "Nói xong, thả ra để dịch" }
        return "Giữ nút hoặc phím Space · sang \(MacInfo.title(model.partnerLanguage.name))"
    }
}

/// One person's sentences said one after another: who and when once, then each sentence's translation over the
/// words as said. A right click offers Đọc lại, Hiện to and copying; a double click shows the user's own large.
/// A voice Soniox told apart has its own colour, and a click on who it is names it.
@available(macOS 14.0, *)
private struct ConversationBlockCard: View {
    let entries: [ConversationModel.Entry]
    let size: ConversationModel.TextSize
    let showsOriginal: Bool
    var retry: (UUID) -> Void
    var repeatAloud: (UUID) -> Void
    var enlarge: (ConversationModel.Entry) -> Void
    /// The names the user gave the room's voices, by their number.
    var speakerNames: [String: String] = [:]
    /// A voice's number and the name the user gives it (empty: none); nil where names cannot be given.
    var nameSpeaker: ((String, String) -> Void)?
    @State private var naming = false
    @State private var nameDraft = ""

    private var first: ConversationModel.Entry { entries[0] }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 8) {
                if let nameSpeaker, !first.mine, !first.speaker.isEmpty {
                    Button {
                        nameDraft = speakerNames[first.speaker] ?? ""
                        naming = true
                    } label: {
                        whoLabel.contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .help("Bấm để đặt tên cho người nói này")
                    .accessibilityHint("Đặt tên cho người nói này")
                    .popover(isPresented: $naming, arrowEdge: .bottom) {
                        SpeakerNameForm(number: first.speaker, name: $nameDraft, current: speakerNames[first.speaker],
                                        others: otherNames) { name in
                            nameSpeaker(first.speaker, name)
                            naming = false
                        }
                    }
                } else {
                    whoLabel
                }
                Spacer()
                Text(first.at, style: .time)
                    .font(.system(size: 11))
                    .foregroundColor(MS.muted)
            }
            ForEach(entries) { sentence($0) }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).fill(first.mine ? MS.surface2 : MS.surface))
        .overlay(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).strokeBorder(MS.line, lineWidth: 1))
    }

    private func sentence(_ entry: ConversationModel.Entry) -> some View {
        let main = entry.translation.isEmpty ? entry.text : entry.translation
        let original = entry.translation.isEmpty ? "" : entry.text
        return VStack(alignment: .leading, spacing: 3) {
            if !main.isEmpty {
                Text(main)
                    .font(.system(size: mainSize, weight: entry.mine ? .medium : .regular))
                    // Lighter while it may still change.
                    .foregroundColor(entry.state == .done ? MS.ink : MS.ink.opacity(0.62))
                    .lineSpacing(2)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            if showsOriginal, !original.isEmpty {
                Text(original)
                    .font(.system(size: originalSize))
                    .foregroundColor(MS.muted)
            }
            status(entry)
        }
        .contentShape(Rectangle())
        .onTapGesture(count: 2) {
            if entry.mine, !entry.translation.isEmpty { enlarge(entry) }
        }
        .contextMenu {
            if entry.state == .done, !entry.translation.isEmpty {
                Button("Đọc lại") { repeatAloud(entry.id) }
            }
            if !entry.translation.isEmpty {
                Button("Hiện to") { enlarge(entry) }
                Button("Chép bản dịch") { ChatBox.copy(entry.translation) }
            }
            if !entry.text.isEmpty {
                Button("Chép câu gốc") { ChatBox.copy(entry.text) }
            }
        }
    }

    /// A line only while there is nothing to read yet, or when it failed.
    @ViewBuilder private func status(_ entry: ConversationModel.Entry) -> some View {
        switch entry.state {
        case .recognizing:
            progress(entry.mine ? "Đang nhận câu của bạn…" : "Đang nghe…")
        case .translating where entry.translation.isEmpty:
            progress(entry.mine ? "Đang dịch sang \(Meeting.languageName(entry.target))…" : "Đang dịch…")
        case .failed(let message):
            HStack(spacing: 8) {
                Text(MacInfo.onMac(message))
                    .font(.system(size: 12))
                    .foregroundColor(MS.dangerInk)
                Spacer()
                Button("Thử lại") { retry(entry.id) }
                    .buttonStyle(MSButtonStyle(kind: .quiet, height: 24))
            }
        default:
            EmptyView()
        }
    }

    private func progress(_ text: String) -> some View {
        HStack(spacing: 6) {
            ProgressView().controlSize(.small).scaleEffect(0.8)
            Text(text).font(.system(size: 12)).foregroundColor(MS.muted)
        }
    }

    private var mainSize: CGFloat {
        switch size {
        case .small: return 13
        case .medium: return 15
        case .large: return 18
        case .extraLarge: return 22
        }
    }

    private var originalSize: CGFloat {
        switch size {
        case .small, .medium: return 12
        case .large: return 14
        case .extraLarge: return 16
        }
    }

    /// What the block was said in, once known.
    private var language: String { entries.first { !$0.language.isEmpty }?.language ?? "" }

    /// The dot and who spoke: the voice's name (or "Người 2") in its own colour, then what it spoke.
    private var whoLabel: some View {
        HStack(spacing: 8) {
            Circle().fill(dot).frame(width: 7, height: 7).accessibilityHidden(true)
            (Text(speaker).foregroundColor(voice ?? MS.ink2) + Text(spoke).foregroundColor(MS.ink2))
                .font(.system(size: 12, weight: .semibold))
        }
    }

    /// The name the user gave this voice, or its number; nothing for the user and for a voice not told apart.
    private var speaker: String {
        if first.mine || first.speaker.isEmpty { return "" }
        return speakerNames[first.speaker] ?? "Người \(first.speaker)"
    }

    private var spoke: String {
        if first.mine { return "Tôi → \(Meeting.languageName(first.target))" }
        return (speaker.isEmpty ? "" : " · ") + (language.isEmpty ? "Đang nghe" : Meeting.languageName(language))
    }

    /// Names given to the other voices: this one may be one of them, heard again under a new number.
    private var otherNames: [String] {
        Set(speakerNames.values).subtracting([speakerNames[first.speaker] ?? ""]).sorted()
    }

    private var voice: Color? { first.mine ? nil : MS.voice(first.speaker, names: speakerNames) }

    /// Emerald: the user. A voice told apart: its own colour, the same wherever it speaks. Otherwise terracotta
    /// for a partner and grey for someone speaking Vietnamese.
    private var dot: Color {
        if first.mine { return MS.brand }
        if let voice { return voice }
        return language == Language.vietnamese.code ? MS.muted : MS.accent
    }
}

/// Who a voice is: a name typed, or one already given (the same person heard again under a new number).
@available(macOS 14.0, *)
struct SpeakerNameForm: View {
    let number: String
    @Binding var name: String
    /// The name this voice has now, if any.
    var current: String?
    /// Names given to the other voices.
    var others: [String]
    var save: (String) -> Void
    @FocusState private var typing: Bool

    init(number: String, name: Binding<String>, current: String? = nil, others: [String] = [], save: @escaping (String) -> Void) {
        self.number = number
        _name = name
        self.current = current
        self.others = others
        self.save = save
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Người \(number) là ai?")
                .font(.system(size: 13, weight: .semibold))
                .foregroundColor(MS.ink)
            TextField("Tên, ví dụ: Anh Vương", text: $name)
                .modifier(MSField(height: 30))
                .focused($typing)
                .onSubmit { save(name) }
            if !others.isEmpty {
                VStack(alignment: .leading, spacing: 6) {
                    Text("Hoặc là người đã có tên")
                        .font(.system(size: 12))
                        .foregroundColor(MS.muted)
                    ForEach(others, id: \.self) { other in
                        Button(other) { save(other) }
                            .buttonStyle(MSButtonStyle(kind: .secondary, height: 26))
                    }
                }
            }
            HStack(spacing: 8) {
                if current != nil {
                    Button("Bỏ tên") { save("") }
                        .buttonStyle(MSButtonStyle(kind: .quiet, height: 28))
                }
                Spacer()
                Button("Lưu") { save(name) }
                    .buttonStyle(MSButtonStyle(kind: .primary, height: 28))
                    .keyboardShortcut(.defaultAction)
            }
            Text("Tên hiện thay cho “Người \(number)” trên màn hình, trong biên bản và giúp bản dịch xưng hô đúng.")
                .font(.system(size: 12))
                .foregroundColor(MS.muted)
                .fixedSize(horizontal: false, vertical: true)
        }
        .padding(16)
        .frame(width: 280)
        .onAppear { typing = true }
    }
}

/// The user's translation in large type, to turn the screen to the partner.
@available(macOS 14.0, *)
private struct EnlargedSheet: View {
    let entry: ConversationModel.Entry
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            HStack {
                MSLabel(text: Meeting.languageName(entry.target))
                Spacer()
                Button("Đóng") { dismiss() }
                    .buttonStyle(MSButtonStyle(kind: .secondary))
                    .keyboardShortcut(.cancelAction)
            }
            Spacer(minLength: 0)
            Text(entry.translation)
                .font(.system(size: 46, weight: .semibold))
                .foregroundColor(MS.ink)
                .minimumScaleFactor(0.3)
                .textSelection(.enabled)
                .frame(maxWidth: .infinity, alignment: .leading)
            Spacer(minLength: 0)
            Text(entry.text)
                .font(.system(size: 15))
                .foregroundColor(MS.muted)
        }
        .padding(30)
        .frame(minWidth: 760, minHeight: 440)
        .background(MS.surface)
    }
}

/// The current meeting's summary.
@available(macOS 14.0, *)
private struct SummarySheet: View {
    let model: ConversationModel
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            MSPageTitle(title: "Tóm tắt", detail: model.meeting.title) {
                if let summary = model.meeting.summary {
                    Button("Chép") { ChatBox.copy(summary) }.buttonStyle(MSButtonStyle(kind: .secondary))
                }
                Button("Xong") { dismiss() }
                    .buttonStyle(MSButtonStyle(kind: .primary))
                    .keyboardShortcut(.defaultAction)
            }
            ScrollView {
                Group {
                    if model.summarizing {
                        HStack(spacing: 10) {
                            ProgressView().controlSize(.small)
                            Text("Đang tóm tắt cuộc họp…").font(.system(size: 13)).foregroundColor(MS.muted)
                        }
                    } else if let summary = model.meeting.summary {
                        Text(summary)
                            .font(.system(size: 14))
                            .foregroundColor(MS.ink)
                            .lineSpacing(3)
                            .textSelection(.enabled)
                    } else if let problem = model.problem {
                        MSNote(text: MacInfo.onMac(problem), tone: .problem)
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(18)
            }
            .background(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).fill(MS.surface))
            .overlay(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).strokeBorder(MS.line, lineWidth: 1))
        }
        .padding(24)
        .frame(width: 620, height: 540)
        .background(MS.bg)
    }
}

/// Vài chữ về cuộc họp, for hearing and translating the right terms.
@available(macOS 14.0, *)
private struct TopicSheet: View {
    let model: ConversationModel
    @State private var draft: String
    @Environment(\.dismiss) private var dismiss

    init(model: ConversationModel) {
        self.model = model
        _draft = State(initialValue: model.topic)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Chủ đề cuộc họp").font(MS.title(20)).foregroundColor(MS.ink)
            Text("Vài chữ về nội dung, đối tác, sản phẩm: giúp nghe và dịch đúng thuật ngữ. GPT dùng ngay; Soniox dùng từ lần bấm Nghe sau. Để trống nếu không cần.")
                .font(.system(size: 13))
                .foregroundColor(MS.muted)
                .fixedSize(horizontal: false, vertical: true)
            TextField("Ví dụ: báo giá máy CNC với nhà cung cấp Thâm Quyến", text: $draft)
                .modifier(MSField(height: 34))
                .onSubmit(save)
            HStack(spacing: 8) {
                Spacer()
                Button("Huỷ") { dismiss() }
                    .buttonStyle(MSButtonStyle(kind: .secondary))
                    .keyboardShortcut(.cancelAction)
                Button("Lưu", action: save)
                    .buttonStyle(MSButtonStyle(kind: .primary))
                    .keyboardShortcut(.defaultAction)
            }
        }
        .padding(24)
        .frame(width: 520)
        .background(MS.bg)
    }

    private func save() {
        model.setTopic(draft)
        dismiss()
    }
}

/// Meetings kept on this Mac, newest first, with one open beside the list.
@available(macOS 14.0, *)
private struct SavedMeetingsSheet: View {
    @Environment(\.dismiss) private var dismiss
    @State private var meetings: [Meeting] = []
    @State private var loaded = false
    @State private var chosen: Meeting.ID?

    var body: some View {
        VStack(spacing: 0) {
            HStack(alignment: .firstTextBaseline, spacing: 10) {
                Text("Cuộc họp đã lưu").font(MS.title(20)).foregroundColor(MS.ink)
                if loaded { Text("\(meetings.count)").font(.system(size: 13)).foregroundColor(MS.muted) }
                Spacer()
                Button("Xong") { dismiss() }
                    .buttonStyle(MSButtonStyle(kind: .primary))
                    .keyboardShortcut(.defaultAction)
            }
            .padding(.horizontal, 22)
            .padding(.vertical, 14)
            MSDivider()
            if loaded && meetings.isEmpty {
                Text("Chưa có cuộc họp nào được lưu.")
                    .font(.system(size: 13))
                    .foregroundColor(MS.muted)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                HStack(spacing: 0) {
                    list
                    if let meeting = meetings.first(where: { $0.id == chosen }) {
                        MeetingDetail(meeting: meeting,
                                      changed: { updated in
                                          if let index = meetings.firstIndex(where: { $0.id == updated.id }) { meetings[index] = updated }
                                      },
                                      deleted: { gone in
                                          meetings.removeAll { $0.id == gone.id }
                                          chosen = meetings.first?.id
                                      })
                            .id(meeting.id)
                    } else {
                        Color.clear.frame(maxWidth: .infinity, maxHeight: .infinity)
                    }
                }
            }
        }
        .frame(width: 900, height: 600)
        .background(MS.bg)
        .task {
            meetings = await Task.detached { MeetingStore.all() }.value
            chosen = meetings.first?.id
            loaded = true
        }
    }

    private var list: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 2) {
                ForEach(meetings) { meeting in
                    let selected = meeting.id == chosen
                    Button {
                        chosen = meeting.id
                    } label: {
                        VStack(alignment: .leading, spacing: 3) {
                            Text(meeting.topic?.isEmpty == false ? meeting.topic! : meeting.title)
                                .font(.system(size: 13, weight: .semibold))
                                .foregroundColor(MS.ink)
                                .lineLimit(1)
                            Text("\(meeting.title) · \(meeting.length) · \(meeting.lines.count) câu")
                                .font(.system(size: 12))
                                .foregroundColor(MS.muted)
                                .lineLimit(1)
                        }
                        .padding(.horizontal, 12)
                        .padding(.vertical, 9)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(RoundedRectangle(cornerRadius: MS.radiusSM, style: .continuous).fill(selected ? MS.surface : Color.clear))
                        .overlay(alignment: .leading) {
                            if selected { RoundedRectangle(cornerRadius: 1.5).fill(MS.gold).frame(width: 3, height: 20) }
                        }
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(10)
        }
        .frame(width: 280)
        .background(MS.surface2)
        .overlay(alignment: .trailing) { Rectangle().fill(MS.line).frame(width: 1) }
    }
}

@available(macOS 14.0, *)
private struct MeetingDetail: View {
    @State var meeting: Meeting
    var changed: (Meeting) -> Void
    var deleted: (Meeting) -> Void
    @State private var summarizing = false
    @State private var problem: String?
    @State private var confirming = false
    @State private var summaryTask: Task<Void, Never>?
    @State private var summaryJob = UUID()

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                MSPageTitle(title: meeting.topic?.isEmpty == false ? meeting.topic! : meeting.title,
                            detail: "\(meeting.length) · \(meeting.lines.count) câu")
                HStack(spacing: 8) {
                    Button("Chép biên bản") { ChatBox.copy(meeting.transcript) }
                        .buttonStyle(MSButtonStyle(kind: .secondary))
                    Button("Lưu thành tệp…") { MinutesFile.save(meeting) }
                        .buttonStyle(MSButtonStyle(kind: .secondary))
                    Spacer()
                    Button("Xoá") { confirming = true }
                        .buttonStyle(MSButtonStyle(kind: .danger))
                }
                MSSection(title: "Tóm tắt") {
                    if let summary = meeting.summary {
                        Text(summary)
                            .font(.system(size: 14))
                            .foregroundColor(MS.ink)
                            .lineSpacing(3)
                            .textSelection(.enabled)
                    } else if summarizing {
                        HStack(spacing: 10) {
                            ProgressView().controlSize(.small)
                            Text("Đang tóm tắt…").font(.system(size: 13)).foregroundColor(MS.muted)
                        }
                    } else {
                        Button("Tóm tắt cuộc họp này") { beginSummary() }
                            .buttonStyle(MSButtonStyle(kind: .primary))
                    }
                    if let problem { MSNote(text: MacInfo.onMac(problem), tone: .problem) }
                    if let cost = meeting.cost {
                        Text("Chi phí OpenAI ước tính: \(CostMeter.text(cost.dollars))")
                            .font(.system(size: 12))
                            .foregroundColor(MS.muted)
                    }
                }
                VStack(alignment: .leading, spacing: 8) {
                    MSLabel(text: "Biên bản")
                    LazyVStack(alignment: .leading, spacing: 0) {
                        ForEach(Array(meeting.lines.enumerated()), id: \.offset) { index, line in
                            if index > 0 { MSDivider() }
                            VStack(alignment: .leading, spacing: 3) {
                                HStack(spacing: 8) {
                                    Circle().fill(line.mine ? MS.brand : MS.voice(line.speaker ?? "", names: meeting.speakerNames ?? [:]) ?? MS.accent)
                                        .frame(width: 6, height: 6)
                                    Text(meeting.who(line)).font(.system(size: 12, weight: .semibold)).foregroundColor(MS.ink2)
                                    Spacer()
                                    Text(line.at, style: .time).font(.system(size: 11)).foregroundColor(MS.muted)
                                }
                                Text(line.translation.isEmpty ? line.text : line.translation)
                                    .font(.system(size: 14))
                                    .foregroundColor(MS.ink)
                                if !line.translation.isEmpty {
                                    Text(line.text).font(.system(size: 12)).foregroundColor(MS.muted)
                                }
                            }
                            .textSelection(.enabled)
                            .padding(.vertical, 10)
                        }
                    }
                    .padding(.horizontal, 16)
                    .background(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).fill(MS.surface))
                    .overlay(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).strokeBorder(MS.line, lineWidth: 1))
                }
            }
            .padding(24)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .confirmationDialog("Xoá cuộc họp này?", isPresented: $confirming) {
            Button("Xoá", role: .destructive) {
                cancelSummary()
                MeetingStore.delete(meeting)
                deleted(meeting)
            }
            Button("Huỷ", role: .cancel) {}
        } message: {
            Text("Biên bản và tóm tắt bị xoá khỏi máy Mac này, không lấy lại được.")
        }
        .onDisappear { cancelSummary() }
        .onReceive(NotificationCenter.default.publisher(for: .accessLost)) { _ in cancelSummary() }
    }

    private func cancelSummary() {
        summaryJob = UUID()
        summaryTask?.cancel()
        summaryTask = nil
        summarizing = false
    }

    private func beginSummary() {
        guard !summarizing, Conversations.allowed else { return }
        summaryJob = UUID()
        let id = summaryJob
        summaryTask = Task { await summarize(id) }
    }

    private func summarize(_ id: UUID) async {
        guard id == summaryJob, Conversations.allowed else { return }
        summarizing = true
        problem = nil
        let snapshot = meeting
        defer { if id == summaryJob { summarizing = false } }
        do {
            let summary = try await ConversationModel.summarize(snapshot)
            guard id == summaryJob, !Task.isCancelled, Conversations.allowed, meeting.id == snapshot.id else { return }
            meeting.summary = summary.text
            var cost = meeting.cost ?? CostMeter()
            cost.used(summary.usage, by: summary.model)
            meeting.cost = cost
            MeetingStore.saveExisting(meeting, replacing: snapshot)
            changed(meeting)
        } catch {
            guard id == summaryJob, !Task.isCancelled, Conversations.allowed else { return }
            problem = error.localizedDescription
        }
    }
}

/// "Lưu biên bản thành tệp…": the minutes as a text file where the user chooses.
enum MinutesFile {
    @MainActor
    static func save(_ meeting: Meeting) {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.plainText]
        panel.canCreateDirectories = true
        panel.nameFieldStringValue = fileName(meeting)
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            try meeting.transcript.write(to: url, atomically: true, encoding: .utf8)
        } catch {
            let alert = NSAlert()
            alert.messageText = "Chưa lưu được biên bản"
            alert.informativeText = error.localizedDescription
            alert.runModal()
        }
    }

    /// "Biên bản 05-12-2026 14.30.txt": no slashes or colons, which a file name cannot hold.
    static func fileName(_ meeting: Meeting) -> String {
        let title = meeting.title
            .replacingOccurrences(of: "/", with: "-")
            .replacingOccurrences(of: ":", with: ".")
        return "Biên bản \(title).txt"
    }
}

/// What the transcript's end shows: a new sentence there, and the transcript follows it down.
private struct TranscriptEnd: Equatable {
    let last: UUID?
    let count: Int
    let pending: Int
}

/// Follows the transcript's end while it is in view; stops once the user scrolls up to read (and starts again
/// when they scroll back down). Before macOS 15 it always follows.
private struct FollowsBottom: ViewModifier {
    @Binding var following: Bool
    @State private var userScrolling = false

    func body(content: Content) -> some View {
        if #available(macOS 15.0, *) {
            content
                .onScrollPhaseChange { _, phase in
                    userScrolling = phase == .tracking || phase == .interacting || phase == .decelerating
                }
                .onScrollGeometryChange(for: Bool.self) { geometry in
                    geometry.visibleRect.maxY >= geometry.contentSize.height - 80
                } action: { _, atBottom in
                    if atBottom {
                        following = true
                    } else if userScrolling {
                        following = false
                    }
                }
        } else {
            content
        }
    }
}
