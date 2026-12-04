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
        VStack(alignment: .leading, spacing: 12) {
            switch model.screen {
            case .ask: askForm
            case .code: codeForm
            case .waiting: waiting
            case .recheck: recheck
            }
            if !model.message.isEmpty {
                Text(model.message).foregroundColor(.red).fixedSize(horizontal: false, vertical: true)
            }
            if !model.note.isEmpty {
                Text(model.note).foregroundColor(.green).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 0)
        }
        .padding(22)
        .frame(minWidth: 420, minHeight: 360, alignment: .topLeading)
    }

    private var askForm: some View {
        VStack(alignment: .leading, spacing: 12) {
            heading("Xin quyền dùng MSTrans")
            if !model.changing && model.state == .revoked {
                box("Chủ app đã thu hồi quyền dùng MSTrans trên máy Mac này. Muốn dùng lại, gửi yêu cầu mới.")
            } else if !model.changing && model.state == .rejected {
                box("Chủ app chưa đồng ý cho máy Mac này dùng MSTrans. Có thể gửi lại yêu cầu.")
            }
            detail("MSTrans chỉ chạy khi chủ app (Mộc Sinh) đồng ý. Nhập tên và email của bạn: một mã 6 số sẽ gửi tới email đó để xác minh, rồi yêu cầu được gửi cho chủ app duyệt.")
            field("Tên của bạn", text: $model.name)
            field("Email (Gmail)", text: $model.email)
                .onSubmit { model.send() }
            wide(model.busy ? model.working : "Gửi mã xác minh", prominent: true) { model.send() }
            if model.changing { wide("Huỷ") { model.cancelChange() } }
        }
    }

    private var codeForm: some View {
        VStack(alignment: .leading, spacing: 12) {
            heading("Nhập mã xác minh")
            detail("Mã 6 số đã gửi tới \(Access.shared.email). Mở email (xem cả mục Thư rác, Quảng cáo), rồi nhập mã vào đây. Mã dùng được 15 phút.")
            TextField("Mã 6 số", text: $model.code)
                .textFieldStyle(.roundedBorder)
                .font(.system(size: 22, design: .monospaced))
                .multilineTextAlignment(.center)
                .onSubmit { model.verify() }
            wide(model.busy ? model.working : "Xác nhận", prominent: true) { model.verify() }
            wide("Gửi lại mã") { model.resend() }
            wide("Đổi email") { model.changeEmail() }
        }
    }

    private var waiting: some View {
        VStack(alignment: .leading, spacing: 12) {
            heading("Đang chờ chủ app duyệt")
            detail("Email \(Access.shared.email) đã được xác minh và yêu cầu đã gửi cho chủ app. Khi chủ app đồng ý, MSTrans tự mở khoá; không cần làm gì thêm.")
            ProgressView().progressViewStyle(.linear)
            wide(model.busy ? model.working : "Kiểm tra lại") { model.check() }
            wide("Đổi email") { model.changeEmail() }
        }
    }

    private var recheck: some View {
        VStack(alignment: .leading, spacing: 12) {
            heading("Cần kiểm tra lại quyền dùng")
            detail("Đã lâu MSTrans chưa kiểm tra được quyền dùng với chủ app. Bật mạng rồi bấm Kiểm tra lại.")
            wide(model.busy ? model.working : "Kiểm tra lại", prominent: true) { model.check() }
        }
    }

    private func heading(_ text: String) -> some View {
        Text(text).font(.system(size: 19, weight: .semibold))
    }

    private func detail(_ text: String) -> some View {
        Text(text).foregroundColor(.secondary).fixedSize(horizontal: false, vertical: true)
    }

    private func box(_ text: String) -> some View {
        Text(text)
            .fixedSize(horizontal: false, vertical: true)
            .padding(10)
            .frame(maxWidth: .infinity, alignment: .leading)
            .overlay(RoundedRectangle(cornerRadius: 8).stroke(Color.red.opacity(0.7)))
    }

    private func field(_ label: String, text: Binding<String>) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(label).font(.caption).foregroundColor(.secondary)
            TextField(label, text: text).textFieldStyle(.roundedBorder)
        }
    }

    @ViewBuilder
    private func wide(_ title: String, prominent: Bool = false, action: @escaping () -> Void) -> some View {
        if prominent {
            Button(action: action) { Text(title).frame(maxWidth: .infinity) }
                .buttonStyle(.borderedProminent)
                .controlSize(.large)
                .disabled(model.busy)
        } else {
            Button(action: action) { Text(title).frame(maxWidth: .infinity) }
                .controlSize(.large)
                .disabled(model.busy)
        }
    }
}
