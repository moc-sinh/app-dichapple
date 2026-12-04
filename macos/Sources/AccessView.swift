import AppKit
import SwiftUI

/// "Xin quyền dùng MSTrans", as on the phones and Windows: name and email, the 6-digit code from that email,
/// then waiting for the owner (asked again every 15 seconds), or checking again when the approval was not
/// confirmed for too long. `granted` is called once MSTrans may be used.
@MainActor
final class AccessModel: ObservableObject {
    enum Screen { case ask, code, waiting, recheck }

    @Published var screen = Screen.ask
    @Published var state = Access.State.none
    /// "Đổi email": the request form again, though a request is under way.
    @Published var changing = false
    @Published var busy = false
    @Published var working = ""
    @Published var message = ""
    @Published var note = ""
    @Published var name = Access.shared.name
    @Published var email = Access.shared.email
    @Published var code = ""
    var granted: () -> Void = {}
    private var poll: Timer?

    init() { redraw() }

    func redraw() {
        let access = Access.shared
        state = access.state
        if access.active {
            stop()
            DispatchQueue.main.async { [weak self] in self?.granted() }
            return
        }
        switch state {
        case _ where changing: screen = .ask
        case .none, .rejected, .revoked: screen = .ask
        case .verify: screen = .code
        case .pending: screen = .waiting
        case .approved: screen = .recheck
        }
        if screen == .waiting { start() } else { stop() }
    }

    func send() {
        let n = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let e = email.trimmingCharacters(in: .whitespacesAndNewlines)
        if n.isEmpty { message = "Nhập tên của bạn."; return }
        if e.range(of: #"^[^@\s]+@[^@\s]+\.[^@\s]+$"#, options: .regularExpression) == nil {
            message = "Email chưa đúng. Kiểm tra lại."
            return
        }
        run("Đang gửi…") { await Access.shared.request(name: n, email: e, platform: MacInfo.platform, app: MacInfo.appName) }
    }

    func verify() {
        let digits = code.filter { $0.isASCII && $0.isNumber }
        guard digits.count == 6 else { message = "Nhập đủ 6 số."; return }
        run("Đang kiểm tra…") { await Access.shared.verify(code: String(digits)) }
    }

    func resend() {
        let access = Access.shared
        run("Đang gửi…", success: "Đã gửi mã mới tới \(access.email).") {
            await access.request(name: access.name, email: access.email, platform: MacInfo.platform, app: MacInfo.appName)
        }
    }

    func check() {
        run("Đang kiểm tra…") { await Access.shared.refresh(app: MacInfo.appName) }
    }

    func changeEmail() {
        changing = true
        message = ""
        note = ""
        redraw()
    }

    func cancelChange() {
        changing = false
        message = ""
        redraw()
    }

    func stop() {
        poll?.invalidate()
        poll = nil
    }

    private func start() {
        guard poll == nil else { return }
        poll = Timer.scheduledTimer(withTimeInterval: 15, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.quietCheck() }
        }
    }

    /// Waiting for the owner: asked again without a word unless the answer changed.
    private func quietCheck() {
        guard !busy, Access.shared.state == .pending else { return }
        Task {
            _ = await Access.shared.refresh(app: MacInfo.appName)
            if Access.shared.state != .pending { self.redraw() }
        }
    }

    private func run(_ label: String, success: String? = nil, _ ask: @escaping () async -> Access.Answer) {
        guard !busy else { return }
        busy = true
        working = label
        message = ""
        note = ""
        Task {
            let answer = await ask()
            self.busy = false
            switch answer {
            case .ok:
                self.changing = false
                if let success { self.note = success }
            case .failed(let text):
                self.message = MacInfo.onMac(text)
            }
            self.code = ""
            self.redraw()
        }
    }
}

struct AccessView: View {
    @ObservedObject var model: AccessModel

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 10) {
                Image(nsImage: NSApp.applicationIconImage)
                    .resizable()
                    .frame(width: 30, height: 30)
                    .accessibilityHidden(true)
                MSLabel(text: "MSTrans · Mộc Sinh")
                Spacer()
                if model.state == .pending && model.screen == .waiting { MSChip(text: "Chờ duyệt", tone: .attention) }
            }
            switch model.screen {
            case .ask: askForm
            case .code: codeForm
            case .waiting: waiting
            case .recheck: recheck
            }
            if !model.message.isEmpty { MSNote(text: model.message, tone: .problem) }
            if !model.note.isEmpty { MSNote(text: model.note, tone: .fine) }
            Spacer(minLength: 0)
        }
        .padding(26)
        .frame(minWidth: 440, minHeight: 400, alignment: .topLeading)
        .background(MS.bg)
    }

    private var askForm: some View {
        VStack(alignment: .leading, spacing: 12) {
            heading("Xin quyền dùng")
            if !model.changing && model.state == .revoked {
                MSNote(text: "Chủ app đã thu hồi quyền dùng trên máy Mac này. Muốn dùng lại, gửi yêu cầu mới.", tone: .problem)
            } else if !model.changing && model.state == .rejected {
                MSNote(text: "Chủ app chưa đồng ý cho máy Mac này. Có thể gửi lại yêu cầu.", tone: .problem)
            }
            detail("MSTrans chỉ chạy khi chủ app (Mộc Sinh) đồng ý. Mã 6 số sẽ gửi tới email để xác minh, rồi yêu cầu tới chủ app duyệt.")
            field("Tên của bạn", text: $model.name)
            field("Email (Gmail)", text: $model.email)
                .onSubmit { model.send() }
            wide(model.busy ? model.working : "Gửi mã xác minh", kind: .primary) { model.send() }
            if model.changing { wide("Huỷ", kind: .quiet) { model.cancelChange() } }
        }
    }

    private var codeForm: some View {
        VStack(alignment: .leading, spacing: 12) {
            heading("Nhập mã xác minh")
            detail("Mã 6 số đã gửi tới \(Access.shared.email). Xem cả mục Thư rác, Quảng cáo. Mã dùng được 15 phút.")
            TextField("000000", text: $model.code)
                .modifier(MSField(height: 48, font: .system(size: 24, weight: .medium, design: .monospaced)))
                .multilineTextAlignment(.center)
                .onSubmit { model.verify() }
            wide(model.busy ? model.working : "Xác nhận", kind: .primary) { model.verify() }
            HStack(spacing: 8) {
                wide("Gửi lại mã") { model.resend() }
                wide("Đổi email") { model.changeEmail() }
            }
        }
    }

    private var waiting: some View {
        VStack(alignment: .leading, spacing: 12) {
            heading("Đang chờ chủ app duyệt")
            detail("Email \(Access.shared.email) đã xác minh, yêu cầu đã tới chủ app. Khi được duyệt, MSTrans tự mở khoá.")
            ProgressView().progressViewStyle(.linear).tint(MS.brand)
            HStack(spacing: 8) {
                wide(model.busy ? model.working : "Kiểm tra lại") { model.check() }
                wide("Đổi email", kind: .quiet) { model.changeEmail() }
            }
        }
    }

    private var recheck: some View {
        VStack(alignment: .leading, spacing: 12) {
            heading("Cần kiểm tra lại quyền dùng")
            detail("Lâu rồi MSTrans chưa kiểm tra được với chủ app. Bật mạng rồi bấm Kiểm tra lại.")
            wide(model.busy ? model.working : "Kiểm tra lại", kind: .primary) { model.check() }
        }
    }

    private func heading(_ text: String) -> some View {
        Text(text).font(MS.title(24)).foregroundColor(MS.ink).accessibilityAddTraits(.isHeader)
    }

    private func detail(_ text: String) -> some View {
        Text(text)
            .font(.system(size: 13))
            .foregroundColor(MS.muted)
            .fixedSize(horizontal: false, vertical: true)
    }

    private func field(_ label: String, text: Binding<String>) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(label).font(.system(size: 12, weight: .medium)).foregroundColor(MS.ink2)
            TextField("", text: text).modifier(MSField(height: 34))
        }
    }

    private func wide(_ title: String, kind: MSButtonStyle.Kind = .secondary, action: @escaping () -> Void) -> some View {
        Button(title, action: action)
            .buttonStyle(MSButtonStyle(kind: kind, wide: true, height: 38))
            .disabled(model.busy)
    }
}
