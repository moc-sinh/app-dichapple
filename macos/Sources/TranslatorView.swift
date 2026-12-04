import SwiftUI

/// Cửa sổ dịch: a message typed or pasted, translated either way, for apps the shortcuts cannot reach.
@MainActor
final class TranslatorModel: ObservableObject {
    @Published var outgoing = true
    @Published var source = ""
    @Published var targetCode = SharedStore.targetCode
    @Published var result = ""
    @Published var meaning: String?
    @Published var note: String?
    @Published var busy = false
    @Published var error = ""
    @Published var copied = false
    private var task: Task<Void, Never>?
    private var job = UUID()

    func cancel() {
        task?.cancel()
        task = nil
        job = UUID()
        busy = false
        result = ""
        meaning = nil
        note = nil
        copied = false
    }

    func run() {
        let text = source.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else { return }
        guard text.count <= 6000 else {
            error = "Nội dung quá dài. Chia thành các đoạn tối đa 6.000 ký tự rồi dịch."
            return
        }
        let access = Access.shared
        if access.configured && !access.active {
            error = MacInfo.lockedMessage
            AppDelegate.shared?.showAccess()
            return
        }
        guard let key = SharedStore.apiKey else {
            error = "Chưa có OpenAI API key. Mở Cài đặt → Kết nối AI để dán key."
            return
        }
        task?.cancel()
        job = UUID()
        let id = job
        let outgoing = outgoing
        let checkMeaning = SharedStore.checkMeaning
        error = ""
        result = ""
        meaning = nil
        note = nil
        copied = false
        busy = true
        task = Task {
            do {
                let translator = Translator(apiKey: key)
                let translation: Translation
                if outgoing {
                    let context = SharedStore.context()
                    let target = Language.target(code: self.targetCode, context: context)
                    translation = try await translator.translate(text, to: target, context: context, checkMeaning: checkMeaning) { partial, _ in
                        Task { @MainActor in self.partial(partial, id) }
                    }
                    guard id == self.job else { return }
                    SharedStore.remember(ChatLine(side: .me, text: translation.text, date: Date()))
                } else {
                    if let cached = SharedStore.cachedIncoming(text) {
                        translation = Translation(text: cached, meaning: nil, note: nil, language: .vietnamese)
                    } else {
                        translation = try await translator.translate(text, to: .vietnamese, context: SharedStore.context()) { partial, _ in
                            Task { @MainActor in self.partial(partial, id) }
                        }
                        guard id == self.job else { return }
                        SharedStore.cacheIncoming(text, translation: translation.text)
                    }
                    SharedStore.remember(ChatLine(side: .partner, text: text, date: Date()))
                }
                guard id == self.job else { return }
                self.result = translation.text
                self.meaning = outgoing ? translation.meaning : nil
                self.note = translation.note
            } catch {
                guard id == self.job, !(error is CancellationError) else { return }
                self.error = MacInfo.onMac(error.localizedDescription)
            }
            self.busy = false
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

struct TranslatorView: View {
    @StateObject private var model = TranslatorModel()

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            MSPageTitle(title: "Dịch") {
                MSSegmented(selection: $model.outgoing, options: [(true, "Tin của bạn"), (false, "Tin đối tác")])
                    .frame(width: 250)
            }
            HStack(spacing: 8) {
                Text(model.outgoing ? "Dịch sang" : "Dịch sang tiếng Việt")
                    .font(.system(size: 13))
                    .foregroundColor(MS.muted)
                if model.outgoing {
                    Picker("Dịch sang", selection: $model.targetCode) {
                        Text("Tự động theo đối tác").tag(Language.autoCode)
                        Divider()
                        ForEach(Language.all, id: \.code) { language in
                            Text("\(MacInfo.title(language.name)) · \(language.label)").tag(language.code)
                        }
                    }
                    .labelsHidden()
                    .fixedSize()
                }
                Spacer()
            }
            MSEditor(text: $model.source, size: 14, minHeight: 120)
            HStack(spacing: 10) {
                Button(model.busy ? "Đang dịch…" : "Dịch") { model.run() }
                    .buttonStyle(MSButtonStyle(kind: .primary))
                    .keyboardShortcut(.return, modifiers: .command)
                    .disabled(model.busy || model.source.isBlank)
                Text("⌘↩").font(.system(size: 12)).foregroundColor(MS.muted)
                if model.busy { ProgressView().controlSize(.small) }
                Spacer()
            }
            if !model.error.isEmpty {
                MSNote(text: model.error, tone: .problem)
            }
            if !model.result.isEmpty {
                MSCard {
                    MSLabel(text: "Bản dịch")
                    ScrollView {
                        Text(model.result)
                            .font(.system(size: 15))
                            .foregroundColor(MS.ink)
                            .lineSpacing(3)
                            .textSelection(.enabled)
                            .frame(maxWidth: .infinity, alignment: .leading)
                    }
                    .frame(minHeight: 40, maxHeight: 220)
                    if let meaning = model.meaning, !meaning.isEmpty {
                        MSDivider()
                        MSLabel(text: "Nghĩa")
                        Text(meaning)
                            .font(.system(size: 13))
                            .foregroundColor(MS.ink2)
                            .fixedSize(horizontal: false, vertical: true)
                            .textSelection(.enabled)
                    }
                    if let note = model.note, !note.isEmpty {
                        MSNote(text: note, tone: .attention)
                    }
                    HStack {
                        Spacer()
                        Button(model.copied ? "Đã chép" : "Sao chép") { model.copy() }
                            .buttonStyle(MSButtonStyle(kind: .secondary))
                            .disabled(model.busy)
                    }
                }
            }
            Spacer(minLength: 0)
        }
        .padding(24)
        .frame(minWidth: 500, minHeight: 460, alignment: .topLeading)
        .background(MS.bg)
        .msControls()
        .onReceive(NotificationCenter.default.publisher(for: .accessLost)) { _ in model.cancel() }
        .onDisappear { model.cancel() }
        .onChange(of: model.source) { _ in model.cancel() }
        .onChange(of: model.outgoing) { _ in model.cancel() }
        .onChange(of: model.targetCode) { _ in model.cancel() }
    }
}
