import AppKit
import SwiftUI

/// Đọc tin đến and Soạn tin đi: a message typed or pasted, translated either way, for apps the shortcuts cannot reach.
@MainActor
final class TranslatorModel: ObservableObject {
    @Published var outgoing = true
    @Published var source = ""
    @Published var targetCode = SharedStore.targetCode
    @Published var result = ""
    /// The language of the translation shown, as "Tiếng Trung".
    @Published var targetName = ""
    @Published var note: String?
    /// An amount that is on one side only.
    @Published var warning: String?
    /// The model whose translation is shown. (What it used is in Cài đặt → Báo cáo.)
    @Published var status = ""
    @Published var busy = false
    @Published var error = ""
    @Published var copied = false
    /// This message as each model translated it, for So sánh: seen again without asking OpenAI.
    @Published private(set) var versions: [MacMode: Version] = [:]
    /// Whose translation is shown.
    @Published private(set) var shown: MacMode?
    private var task: Task<Void, Never>?
    private var job = UUID()
    /// The message as first sent: So sánh sends the same words and the same context to another model.
    private var request: Request?

    struct Version: Equatable {
        let text: String
        let note: String?
        let origin: String
    }

    struct Request {
        let text: String
        let outgoing: Bool
        let target: Language
        let context: [ChatLine]
    }

    /// How a request is answered (OpenAI; a stand-in in the self-check).
    typealias Send = (_ request: Request, _ mode: MacMode, _ progress: @escaping Translator.Progress) async throws -> Translation
    private let send: Send?

    init(send: Send? = nil) { self.send = send }

    func cancel() {
        task?.cancel()
        task = nil
        job = UUID()
        busy = false
        request = nil
        versions = [:]
        shown = nil
        clearResult()
    }

    private func clearResult() {
        error = ""
        result = ""
        note = nil
        warning = nil
        status = ""
        copied = false
    }

    /// The words in the box changed. Not what `paste` put there: that is being translated.
    func edited() {
        if source.trimmingCharacters(in: .whitespacesAndNewlines) != request?.text { cancel() }
    }

    /// Dán và dịch: the message copied in the chat app, for one the shortcuts cannot read.
    func paste(_ copied: String? = NSPasteboard.general.string(forType: .string)) {
        guard let copied, !copied.isBlank else {
            cancel()
            error = "Chưa chép chữ nào. Chép tin trong app chat rồi bấm lại Dán và dịch."
            return
        }
        source = copied
        run()
    }

    func run() {
        let text = source.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else { return }
        guard text.count <= 6000 else {
            error = "Nội dung quá dài. Chia thành các đoạn tối đa 6.000 ký tự rồi dịch."
            return
        }
        let context = SharedStore.context()
        let target = outgoing ? Language.textTarget(code: targetCode, context: context) : Language.vietnamese
        let first = Request(text: text, outgoing: outgoing, target: target, context: context)
        guard let sender = self.sender() else { return }
        cancel()
        request = first
        let mode = MacMode.current()
        if !first.outgoing, let cached = SharedStore.cachedIncoming(text) {
            targetName = MacInfo.title(target.name)
            show(Version(text: cached, note: nil, origin: "Đã dịch trước đó"), of: mode)
            SharedStore.remember(ChatLine(side: .partner, text: text, date: Date()))
            return
        }
        start(first, mode, sender) { translation in
            if first.outgoing {
                SharedStore.remember(ChatLine(side: .me, text: translation.text, date: Date()))
            } else {
                SharedStore.cacheIncoming(text, translation: translation.text)
                SharedStore.remember(ChatLine(side: .partner, text: text, date: Date()))
            }
        }
    }

    /// So sánh: another model's translation of the same message. One already made is shown again and nothing is sent;
    /// neither changes the model chosen in Cài đặt, the context or the translation remembered for this message.
    func compare(_ mode: MacMode) {
        guard !busy, let request, mode != shown else { return }
        if let version = versions[mode] {
            clearResult()
            show(version, of: mode)
            return
        }
        guard let sender = self.sender() else { return }
        start(request, mode, sender) { _ in }
    }

    private func show(_ version: Version, of mode: MacMode) {
        guard let request else { return }
        versions[mode] = version
        shown = mode
        result = version.text
        note = version.note
        warning = MacStore.numberWarning(source: request.text, translation: version.text)
        status = version.origin
    }

    /// Who answers, or nil after saying what is missing (the owner's approval, the key).
    private func sender() -> Send? {
        if let send { return send }
        let access = Access.shared
        if access.configured && !access.active {
            error = MacInfo.lockedMessage
            AppDelegate.shared?.showAccess()
            return nil
        }
        guard let key = SharedStore.apiKey else {
            error = SharedStore.secretsLocked ? "macOS chưa cho MSTrans mở key đã lưu. Mở Cài đặt → Kết nối AI → Mở lại key."
                : "Chưa có OpenAI API key. Mở Cài đặt → Kết nối AI để dán key."
            return nil
        }
        return { request, mode, progress in
            let translation = try await Translator(apiKey: key, engine: mode.engine)
                .translate(request.text, to: request.target, context: request.context, progress: progress)
            await MainActor.run { UsageReport.add(mode, translation.usage) }
            return translation
        }
    }

    private func start(_ request: Request, _ mode: MacMode, _ send: @escaping Send, done: @escaping (Translation) -> Void) {
        task?.cancel()
        job = UUID()
        let id = job
        // What So sánh goes back to if this model does not answer.
        let previous = shown
        clearResult()
        targetName = MacInfo.title(request.target.name)
        status = "Đang dịch · \(mode.label)"
        busy = true
        task = Task {
            do {
                let translation = try await send(request, mode, { partial, _ in
                    Task { @MainActor in self.partial(partial, id) }
                })
                guard id == self.job else { return }
                self.busy = false
                done(translation)
                self.show(Version(text: translation.text, note: translation.note, origin: mode.label), of: mode)
            } catch {
                guard id == self.job, !(error is CancellationError) else { return }
                self.busy = false
                self.clearResult()
                if let previous, let version = self.versions[previous] { self.show(version, of: previous) }
                self.error = MacInfo.onMac(error.localizedDescription)
            }
        }
    }

    private func partial(_ text: String, _ id: UUID) {
        guard id == job, busy else { return }
        result = text
    }

    func copy() {
        guard !result.isEmpty else { return }
        ChatBox.copy(result)
        copied = true
    }
}

/// Đọc tin đến and Soạn tin đi: the main window's message tabs (`MainWindowView` owns the model, so the words
/// stay while Hội thoại is shown).
struct TranslatorPane: View {
    @ObservedObject var model: TranslatorModel

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(spacing: 8) {
                Text(model.outgoing ? "Tin của bạn, dịch sang" : "Tin đối tác, dịch sang tiếng Việt")
                    .font(.system(size: 13))
                    .foregroundColor(MS.muted)
                if model.outgoing {
                    Picker("Dịch sang", selection: $model.targetCode) {
                        Text("Tự động theo đối tác").tag(Language.autoCode)
                        Divider()
                        ForEach(Language.forText, id: \.code) { language in
                            Text("\(MacInfo.title(language.name)) · \(language.label)").tag(language.code)
                        }
                    }
                    .labelsHidden()
                    .fixedSize()
                }
                Spacer()
            }
            .frame(minHeight: 24)
            MSEditor(text: $model.source, size: 14, minHeight: 120)
            HStack(spacing: 10) {
                Button(model.busy ? "Đang dịch…" : "Dịch") { model.run() }
                    .buttonStyle(MSButtonStyle(kind: .primary))
                    .keyboardShortcut(.return, modifiers: .command)
                    .disabled(model.busy || model.source.isBlank)
                Text("⌘↩").font(.system(size: 12)).foregroundColor(MS.muted)
                Button("Dán và dịch") { model.paste() }
                    .buttonStyle(MSButtonStyle(kind: .secondary))
                    .disabled(model.busy)
                    .help("Lấy tin vừa chép trong app chat và dịch luôn, thay cho chữ đang có trong ô.")
                if model.busy { ProgressView().controlSize(.small) }
                Spacer()
            }
            if !model.error.isEmpty {
                MSNote(text: model.error, tone: .problem)
            }
            if !model.result.isEmpty {
                MSCard {
                    MSLabel(text: model.targetName.isEmpty ? "Bản dịch" : "Bản dịch · \(model.targetName)")
                    ScrollView { translation }.frame(minHeight: 40, maxHeight: 220)
                    if let warning = model.warning, !warning.isEmpty {
                        MSNote(text: warning, tone: .problem)
                    }
                    if let note = model.note, !note.isEmpty {
                        MSNote(text: note, tone: .attention)
                    }
                    HStack(spacing: 8) {
                        Text(model.status).font(.system(size: 12)).foregroundColor(MS.muted).lineLimit(2)
                        Spacer()
                        Menu("So sánh") {
                            ForEach(MacMode.allCases, id: \.self) { mode in
                                Button(compareTitle(mode)) { model.compare(mode) }.disabled(mode == model.shown)
                            }
                        }
                        .fixedSize()
                        .disabled(model.busy || model.shown == nil)
                        .help("Dịch cùng câu này bằng mô hình khác. Dịch mới có thể phát sinh phí, Xem thì không.")
                        Button(model.copied ? "Đã chép" : "Sao chép") { model.copy() }
                            .buttonStyle(MSButtonStyle(kind: .secondary))
                            .disabled(model.busy)
                    }
                }
            }
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 24)
        .padding(.top, 18)
        .padding(.bottom, 24)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .onChange(of: model.source) { _ in model.edited() }
        .onChange(of: model.outgoing) { _ in model.cancel() }
        .onChange(of: model.targetCode) { _ in model.cancel() }
    }

    private var translation: some View {
        Text(model.result)
            .font(.system(size: 15))
            .foregroundColor(MS.ink)
            .lineSpacing(3)
            .textSelection(.enabled)
            .frame(maxWidth: .infinity, alignment: .leading)
    }

    private func compareTitle(_ mode: MacMode) -> String {
        if mode == model.shown { return "✓ \(mode.label)" }
        return (model.versions[mode] == nil ? "Dịch mới · " : "Xem · ") + mode.label
    }
}
