import AppKit

/// The two shortcuts' work: Đọc tin (the partner's selected message, into Vietnamese, in the popup) and
/// Soạn tin (the user's Vietnamese in the chat box, into the partner's language, put back in the box).
/// Context: the messages translated here in the last 45 minutes (as the iPhone keyboard remembers them).
@MainActor
final class Translate {
    static let shared = Translate()

    let popup = Popup()
    private var task: Task<Void, Never>?
    /// The current job: answers for an older one are dropped.
    private var job = UUID()
    /// The translation shown (Sao chép copies it).
    private var shown = ""
    /// Soạn tin without "Dịch xong tự thay vào ô chat": the box and the translation for Thay vào ô chat.
    private var pending: (capture: ChatCapture, translation: String)?
    /// After a replacement of the whole box: what Hoàn tác puts back.
    private var undoable: (capture: ChatCapture, original: String, translation: String)?

    /// One Soạn tin: whether its translation reached the chat already (before its back-translation), and whether
    /// its answer has ended (a piece of the back-translation still on its way must not replace the whole one).
    @MainActor
    private final class WriteJob {
        let capture: ChatCapture
        var delivered = false
        var finished = false
        init(capture: ChatCapture) { self.capture = capture }
    }

    private init() {
        let model = popup.model
        model.copy = { [weak self] in self?.copyShown() }
        model.apply = { [weak self] in self?.applyPending() }
        model.undo = { [weak self] in self?.undoLast() }
        model.openSettings = { AppDelegate.shared?.showSettings() }
        model.openAccessibility = {
            ChatBox.askForTrust()
            ChatBox.openAccessibilitySettings()
        }
        model.openAccess = { AppDelegate.shared?.showAccess() }
    }

    func read() {
        let id = begin()
        task = Task { await self.runRead(id) }
    }

    func write() {
        let id = begin()
        task = Task { await self.runWrite(id) }
    }

    /// Revocation/quit invalidates partial and final callbacks as well as the network task.
    func cancel() {
        task?.cancel()
        task = nil
        job = UUID()
        pending = nil
        undoable = nil
        shown = ""
        popup.hide()
    }

    /// The web check's stand-in for OpenAI (`WebCheck`): never set in the app the user runs.
    static var standIn: ((_ source: String, _ target: Language) async -> String)?

    private static func ask(_ key: String, _ mode: MacMode, _ source: String, to target: Language, context: [ChatLine], checkMeaning: Bool = false,
                            progress: @escaping Translator.Progress, meaningProgress: Translator.MeaningProgress? = nil) async throws -> Translation {
        if let standIn {
            let text = await standIn(source, target)
            progress(text, true)
            return Translation(text: text, meaning: nil, note: nil, language: target)
        }
        return try await Translator(apiKey: key, engine: mode.engine)
            .translate(source, to: target, context: context, checkMeaning: checkMeaning, progress: progress, meaningProgress: meaningProgress)
    }

    private func begin() -> UUID {
        task?.cancel()
        job = UUID()
        pending = nil
        undoable = nil
        return job
    }

    // MARK: Đọc tin

    private func runRead(_ id: UUID) async {
        guard let key = ready("Đọc tin") else { return }
        guard let capture = await ChatBox.captureSelection(isCurrent: { id == self.job }) else {
            guard id == job else { return }
            say("Đọc tin", "Bôi đen (hoặc chép) tin của đối tác rồi bấm \(HotKeys.read.label): MSTrans dịch tin đó sang tiếng Việt.")
            return
        }
        guard id == job else { return }
        let source = capture.text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard source.count <= 6000 else {
            say("Đọc tin", "Đoạn bôi đen quá dài (\(source.count) ký tự). Chọn từng tin rồi dịch.", failed: true)
            return
        }
        let model = popup.model
        model.reset()
        model.heading = "Tin đối tác → Tiếng Việt"
        model.busy = true
        model.status = "Đang dịch…"
        popup.show()
        if let language = LanguageDetector.language(of: source).flatMap(Language.textKnown) {
            Language.lastTextCode = language.code
        }
        if let cached = SharedStore.cachedIncoming(source) {
            finishRead(source, text: cached, note: nil, status: "Đã dịch tin này trước đó.")
            return
        }
        let context = SharedStore.context()
        do {
            let mode = MacMode.current()
            let result = try await Self.ask(key, mode, source, to: .vietnamese, context: context, progress: { partial, _ in
                Task { @MainActor in self.showPartial(partial, id) }
            })
            guard id == job else { return }
            SharedStore.cacheIncoming(source, translation: result.text)
            model.cost = mode.costText(result.usage)
            finishRead(source, text: result.text, note: result.note, status: "Bấm Sao chép nếu cần dán bản dịch.")
        } catch {
            guard id == job, !(error is CancellationError) else { return }
            fail(error)
        }
    }

    private func finishRead(_ source: String, text: String, note: String?, status: String) {
        SharedStore.remember(ChatLine(side: .partner, text: source, date: Date()))
        shown = text
        let model = popup.model
        model.text = text
        model.note = note
        model.warning = MacStore.numberWarning(source: source, translation: text)
        model.busy = false
        model.canCopy = true
        model.status = status
        popup.update(keepOpen: 25 + Double(text.count) / 15)
    }

    // MARK: Soạn tin

    private func runWrite(_ id: UUID) async {
        guard let key = ready("Soạn tin") else { return }
        guard let capture = await ChatBox.captureDraft(isCurrent: { id == self.job }) else {
            guard id == job else { return }
            say("Soạn tin", "Bấm vào ô soạn tin có câu tiếng Việt (hoặc bôi đen câu cần dịch) rồi bấm \(HotKeys.write.label).")
            return
        }
        guard id == job else { return }
        let source = capture.text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard source.count <= 6000 else {
            say("Soạn tin", "Tin quá dài (\(source.count) ký tự). Chia tin ra rồi dịch.", failed: true)
            return
        }
        let context = SharedStore.context()
        let target = Language.textTarget(code: SharedStore.targetCode, context: context)
        let checkMeaning = SharedStore.checkMeaning
        let mode = MacMode.current()
        let model = popup.model
        model.reset()
        model.heading = "Tin của bạn → \(MacInfo.title(target.name))"
        model.targetName = MacInfo.title(target.name)
        // The back-translation's column is there from the start: the popup keeps its width while both are written.
        model.expectsMeaning = checkMeaning && target.code != Language.vietnamese.code
        model.busy = true
        model.status = "Đang dịch sang \(target.name)…"
        popup.show()
        let state = WriteJob(capture: capture)
        do {
            let result = try await Self.ask(key, mode, source, to: target, context: context, checkMeaning: checkMeaning, progress: { partial, whole in
                Task { @MainActor in
                    guard id == self.job, !state.delivered else { return }
                    if whole {
                        await self.deliver(partial, state, id, meaningComing: checkMeaning)
                    } else {
                        self.showPartial(partial, id)
                    }
                }
            }, meaningProgress: { meaning in
                // The back-translation as it is written, beside the translation already in the chat.
                Task { @MainActor in
                    guard id == self.job, state.delivered, !state.finished else { return }
                    model.meaning = meaning
                    self.popup.update()
                }
            })
            guard id == job else { return }
            state.finished = true
            if !state.delivered {
                await deliver(result.text, state, id, meaningComing: false)
                guard id == job else { return }
            }
            model.meaning = checkMeaning ? result.meaning.flatMap { $0.isBlank ? nil : $0 } : nil
            model.note = result.note
            model.cost = mode.costText(result.usage)
            model.busy = false
            popup.update()
        } catch {
            guard id == job, !(error is CancellationError) else { return }
            state.finished = true
            if state.delivered {
                // The translation is in; only its back-translation was lost (its column says so).
                model.meaning = nil
                model.busy = false
                if !model.expectsMeaning { model.status += " Chưa dịch ngược được." }
                popup.update()
            } else {
                fail(error)
            }
        }
    }

    /// The translation is whole: into the chat box now; its meaning check follows when it comes.
    private func deliver(_ translation: String, _ state: WriteJob, _ id: UUID, meaningComing: Bool) async {
        guard !state.delivered else { return }
        state.delivered = true
        shown = translation
        let model = popup.model
        model.text = translation
        model.warning = MacStore.numberWarning(source: state.capture.text, translation: translation)
        model.canCopy = true
        if meaningComing { model.meaning = "" }
        SharedStore.remember(ChatLine(side: .me, text: translation, date: Date()))
        // Zalo's and WhatsApp's name tags do not survive a paste: the user decides.
        let tagged = state.capture.origin == .box && state.capture.text.mentionsSomeone
        if MacStore.autoReplace, !tagged {
            model.status = "Đang thay vào ô chat…"
            popup.update()
            let result = await ChatBox.replace(state.capture, with: translation, isCurrent: { id == self.job })
            guard id == job else { return }
            replaced(result, state.capture, translation)
        } else {
            ChatBox.copy(translation)
            pending = state.capture.canReplace ? (state.capture, translation) : nil
            model.canApply = state.capture.canReplace
            model.status = tagged && state.capture.canReplace
                ? "Câu có nhắc tên (@) nên chưa tự thay: thay vào sẽ mất thẻ nhắc tên. Đã chép bản dịch · bấm Thay vào ô chat nếu vẫn muốn."
                : state.capture.canReplace ? "Đã chép bản dịch · bấm Thay vào ô chat, hoặc ⌘V để dán." : "Đã chép bản dịch · chọn đúng ô chat rồi ⌘V để dán."
            popup.update(keepOpen: 45)
        }
    }

    private func replaced(_ result: ReplaceResult, _ capture: ChatCapture, _ translation: String) {
        let model = popup.model
        model.canApply = false
        pending = nil
        switch result {
        case .replaced, .unverified:
            model.status = result == .replaced
                ? "Đã thay bản dịch vào ô chat · chưa gửi."
                : "Đã dán bản dịch vào ô chat · xem lại trước khi gửi."
            // The box now holds the translation: what the user typed stays in the popup, to read against the
            // back-translation.
            model.original = capture.text.trimmingCharacters(in: .whitespacesAndNewlines)
            if capture.origin == .box {
                undoable = (capture, capture.text, translation)
                model.canUndo = true
            }
        case .changed:
            model.status = "Ô chat đã khác lúc bấm dịch nên MSTrans không thay. Bấm Sao chép để tự dán vào đúng ô."
        case .focusChanged:
            model.status = "Không xác nhận được đúng ô chat ban đầu nên MSTrans không thay. Bấm Sao chép để tự dán vào đúng ô."
        }
        popup.update(keepOpen: 30)
    }

    // MARK: Buttons

    private func copyShown() {
        guard !shown.isEmpty else { return }
        ChatBox.copy(shown)
        popup.model.status = "Đã chép bản dịch."
        popup.update()
    }

    /// Thay vào ô chat: the box must still be the one the message was read from, with the same text.
    private func applyPending() {
        guard let waiting = pending else { return }
        let capture = waiting.capture
        let translation = waiting.translation
        pending = nil
        popup.model.canApply = false
        popup.model.status = "Đang thay vào ô chat…"
        popup.update()
        let id = job
        Task {
            let result = await ChatBox.replace(capture, with: translation, isCurrent: { id == self.job })
            guard id == self.job else { return }
            self.replaced(result, capture, translation)
        }
    }

    /// Hoàn tác: the user's own message back in the box, if it still holds the translation.
    private func undoLast() {
        guard let last = undoable else { return }
        let capture = last.capture
        let original = last.original
        let translation = last.translation
        undoable = nil
        // A meaning check still coming is for a translation no longer sent.
        task?.cancel()
        job = UUID()
        let id = job
        let model = popup.model
        model.canUndo = false
        model.meaning = nil
        model.expectsMeaning = false
        model.original = nil
        model.busy = true
        model.status = "Đang trả lại câu gốc vào ô chat…"
        popup.update()
        task = Task {
            var box = capture
            box.text = translation
            let result = await ChatBox.replace(box, with: original, isCurrent: { id == self.job })
            guard id == self.job else { return }
            model.busy = false
            switch result {
            case .replaced, .unverified:
                SharedStore.forgetLast(translation)
                self.shown = original
                model.text = original
                model.heading = "Câu gốc"
                model.status = result == .replaced ? "Đã trả lại câu gốc vào ô chat." : "Đã trả lại câu gốc; xem lại ô chat."
            case .changed:
                model.status = "Ô chat đã khác bản dịch vừa thay (bạn đã sửa hoặc gửi) nên MSTrans không hoàn tác."
            case .focusChanged:
                model.status = "Bạn đã chuyển sang ô hoặc cửa sổ khác nên MSTrans không hoàn tác, để tránh sửa nhầm."
            }
            self.popup.update()
        }
    }

    // MARK: Shared

    /// The API key, once MSTrans may translate here (the owner's approval, a key, Accessibility).
    private func ready(_ action: String) -> String? {
        if Self.standIn != nil { return "" }
        let access = Access.shared
        if access.configured {
            guard access.active else {
                say(action, MacInfo.lockedMessage, failed: true, access: true)
                AppDelegate.shared?.showAccess()
                return nil
            }
            if access.due(30 * 60) { AppDelegate.shared?.refreshAccess() }
        }
        guard let key = SharedStore.apiKey else {
            say(action, SharedStore.secretsLocked ? "macOS chưa cho MSTrans mở key đã lưu. Mở Cài đặt → Kết nối AI → Mở lại key."
                : "Chưa có OpenAI API key. Mở Cài đặt → Kết nối AI để dán key.", failed: true, settings: true)
            return nil
        }
        guard ChatBox.trusted else {
            ChatBox.askForTrust()
            say(action, "MSTrans cần quyền Trợ năng để đọc tin đã bôi đen và thay bản dịch vào ô chat. Mở Cài đặt hệ thống → Quyền riêng tư & Bảo mật → Trợ năng, bật MSTrans, rồi bấm lại phím.",
                failed: true, accessibility: true)
            return nil
        }
        return key
    }

    private func showPartial(_ text: String, _ id: UUID) {
        guard id == job, popup.model.busy, !text.isEmpty else { return }
        popup.model.text = text
        popup.update()
    }

    private func say(_ heading: String, _ text: String, failed: Bool = false, settings: Bool = false,
                     accessibility: Bool = false, access: Bool = false) {
        let model = popup.model
        model.reset()
        model.heading = heading
        model.status = text
        model.failed = failed
        model.showsSettings = settings
        model.showsAccessibility = accessibility
        model.showsAccess = access
        popup.show()
        popup.update(keepOpen: 12)
    }

    private func fail(_ error: Error) {
        let model = popup.model
        model.busy = false
        model.failed = true
        model.text = ""
        model.status = MacInfo.onMac(error.localizedDescription)
        if let known = error as? TranslateError, case .noKey = known { model.showsSettings = true }
        popup.update(keepOpen: 15)
    }
}
