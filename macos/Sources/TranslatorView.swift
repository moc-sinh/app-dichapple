import SwiftUI

/// Đọc tin đến and Soạn tin đi: a message typed or pasted, translated either way, for apps the shortcuts cannot reach.
@MainActor
final class TranslatorModel: ObservableObject {
    @Published var outgoing = true
    @Published var source = ""
    @Published var targetCode = SharedStore.targetCode
    @Published var result = ""
    @Published var meaning: String?
    /// A back-translation is asked for with this translation: its column is shown from the start.
    @Published var expectsMeaning = false
    /// The language of the translation shown, as "Tiếng Trung".
    @Published var targetName = ""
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
        expectsMeaning = false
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
        let context = SharedStore.context()
        let target = outgoing ? Language.target(code: targetCode, context: context) : Language.vietnamese
        error = ""
        result = ""
        meaning = nil
        expectsMeaning = outgoing && checkMeaning && target.code != Language.vietnamese.code
        targetName = MacInfo.title(target.name)
        note = nil
        copied = false
        busy = true
        task = Task {
            do {
                let translator = Translator(apiKey: key)
                let translation: Translation
                if outgoing {
                    translation = try await translator.translate(text, to: target, context: context, checkMeaning: checkMeaning, progress: { partial, _ in
                        Task { @MainActor in self.partial(partial, id) }
                    }, meaningProgress: { meaning in
                        Task { @MainActor in self.partialMeaning(meaning, id) }
                    })
                    guard id == self.job else { return }
                    SharedStore.remember(ChatLine(side: .me, text: translation.text, date: Date()))
                } else {
                    if let cached = SharedStore.cachedIncoming(text) {
                        translation = Translation(text: cached, meaning: nil, note: nil, language: .vietnamese)
                    } else {
                        translation = try await translator.translate(text, to: .vietnamese, context: context) { partial, _ in
                            Task { @MainActor in self.partial(partial, id) }
                        }
                        guard id == self.job else { return }
                        SharedStore.cacheIncoming(text, translation: translation.text)
                    }
                    SharedStore.remember(ChatLine(side: .partner, text: text, date: Date()))
                }
                guard id == self.job else { return }
                self.result = translation.text
                self.busy = false
                self.meaning = outgoing ? translation.meaning.flatMap { $0.isBlank ? nil : $0 } : nil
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

    /// The back-translation as it is written, beside the translation.
    private func partialMeaning(_ text: String, _ id: UUID) {
        guard id == job, busy else { return }
        meaning = text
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
                        ForEach(Language.all, id: \.code) { language in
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
                if model.busy { ProgressView().controlSize(.small) }
                Spacer()
            }
            if !model.error.isEmpty {
                MSNote(text: model.error, tone: .problem)
            }
            if !model.result.isEmpty {
                MSCard {
                    if model.expectsMeaning || model.meaning != nil {
                        // The translation and what it says back in Vietnamese, side by side, line against line.
                        HStack(alignment: .top, spacing: 14) {
                            VStack(alignment: .leading, spacing: 6) {
                                MSLabel(text: model.targetName.isEmpty ? "Bản dịch" : "Bản dịch · \(model.targetName)")
                                ScrollView { translation }.frame(minHeight: 40, maxHeight: 220)
                            }
                            .frame(maxWidth: .infinity, alignment: .topLeading)
                            VStack(alignment: .leading, spacing: 6) {
                                MSLabel(text: "Dịch ngược · Tiếng Việt", color: MS.brandInk)
                                ScrollView {
                                    Text(meaningShown)
                                        .font(.system(size: 14))
                                        .foregroundColor((model.meaning ?? "").isEmpty ? MS.muted : MS.ink2)
                                        .lineSpacing(3)
                                        .textSelection(.enabled)
                                        .frame(maxWidth: .infinity, alignment: .leading)
                                }
                                .frame(minHeight: 40, maxHeight: 220)
                            }
                            .padding(.horizontal, 12)
                            .padding(.vertical, 10)
                            .frame(maxWidth: .infinity, alignment: .topLeading)
                            .background(RoundedRectangle(cornerRadius: MS.radiusMD, style: .continuous).fill(MS.surface2))
                        }
                    } else {
                        MSLabel(text: model.outgoing || model.targetName.isEmpty ? "Bản dịch" : "Bản dịch · \(model.targetName)")
                        ScrollView { translation }.frame(minHeight: 40, maxHeight: 220)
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
        .padding(.horizontal, 24)
        .padding(.top, 18)
        .padding(.bottom, 24)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .onChange(of: model.source) { _ in model.cancel() }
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

    /// The back-translation, or what is known of it: still being written, or lost with the connection.
    private var meaningShown: String {
        if let meaning = model.meaning, !meaning.isEmpty { return meaning }
        return model.busy ? "Đang dịch ngược…" : "Chưa dịch ngược được lần này."
    }
}
