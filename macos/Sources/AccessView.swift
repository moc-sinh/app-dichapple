import AppKit
import SwiftUI

/// Opens MSTrans with an invitation or follows the email approval steps. Pending email requests are polled.
@MainActor
final class AccessModel: ObservableObject {
    enum Screen { case invite, ask, code, waiting, blocked, recheck }

    @Published var screen = Screen.invite
    @Published var state = Access.State.none
    @Published var busy = false
    @Published var working = ""
    @Published var message = ""
    @Published var note = ""
    @Published var name: String
    @Published var email: String
    @Published var invitation = ""
    @Published var code = ""
    var granted: () -> Void = {}
    private let access: Access
    private var requestedScreen: Screen?
    private var poll: Timer?
    private var checkingQuietly = false
    private var didGrant = false

    var savedEmail: String { access.email }
    var mayReturn: Bool { state != .none }

    init(access: Access = .shared) {
        self.access = access
        name = access.name
        email = access.email
        redraw()
    }

    func redraw() {
        state = access.state
        if access.active {
            stop()
            if !didGrant {
                didGrant = true
                DispatchQueue.main.async { [weak self] in
                    if let self, self.access.active { self.granted() }
                }
            }
            return
        }
        didGrant = false
        switch state {
        case _ where requestedScreen != nil: screen = requestedScreen ?? .invite
        case .none: screen = .invite
        case .verify: screen = .code
        case .pending: screen = .waiting
        case .rejected, .revoked: screen = .blocked
        case .approved: screen = .recheck
        }
        if screen == .waiting { start() } else { stop() }
    }

    func updateInvitation(_ text: String) {
        let bounded = String(text.prefix(4096))
        invitation = Access.inviteCode(bounded) ?? bounded.uppercased()
        message = ""
    }

    func unlock() {
        guard !invitation.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return }
        let entered = invitation
        run("Đang mở khoá…") { [access = self.access] in
            await access.redeem(code: entered, platform: MacInfo.platform, app: MacInfo.appName)
        }
    }

    func send() {
        let n = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let e = email.trimmingCharacters(in: .whitespacesAndNewlines)
        if n.isEmpty { message = "Nhập tên của bạn."; return }
        if e.range(of: #"^[^@\s]+@[^@\s]+\.[^@\s]+$"#, options: .regularExpression) == nil {
            message = "Email chưa đúng. Kiểm tra lại."
            return
        }
        run("Đang gửi…") { [access = self.access] in
            await access.request(name: n, email: e, platform: MacInfo.platform, app: MacInfo.appName)
        }
    }

    func verify() {
        let digits = code.filter { $0.isASCII && $0.isNumber }
        guard digits.count == 6 else { message = "Nhập đủ 6 số."; return }
        run("Đang kiểm tra…") { [access = self.access] in await access.verify(code: String(digits)) }
    }

    func resend() {
        run("Đang gửi…", success: "Đã gửi mã mới tới \(access.email).") { [access = self.access] in
            await access.request(name: access.name, email: access.email, platform: MacInfo.platform, app: MacInfo.appName)
        }
    }

    func check() {
        run("Đang kiểm tra…") { [access = self.access] in await access.refresh(app: MacInfo.appName) }
    }

    func showEmail() { navigate(.ask) }
    func showInvitation() { navigate(.invite) }
    func goBack() { navigate(nil) }

    private func navigate(_ next: Screen?) {
        guard !busy else { return }
        requestedScreen = next
        message = ""
        note = ""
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
        guard !busy, !checkingQuietly, screen == .waiting, access.state == .pending else { return }
        checkingQuietly = true
        Task {
            _ = await access.refresh(app: MacInfo.appName)
            self.checkingQuietly = false
            if self.access.state != .pending { self.redraw() }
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
                self.requestedScreen = nil
                self.invitation = ""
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
    @FocusState private var invitationFocused: Bool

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
            case .invite: inviteForm
            case .ask: askForm
            case .code: codeForm
            case .waiting: waiting
            case .blocked: blocked
            case .recheck: recheck
            }
            if !model.message.isEmpty && model.screen != .invite { MSNote(text: model.message, tone: .problem) }
            if !model.note.isEmpty { MSNote(text: model.note, tone: .fine) }
            Spacer(minLength: 0)
        }
        .padding(26)
        .frame(minWidth: 440, minHeight: 400, alignment: .topLeading)
        .background(MS.bg)
    }

    private var inviteForm: some View {
        VStack(alignment: .leading, spacing: 12) {
            heading("Mở khoá MSTrans")
            detail("Dán mã mời chủ app gửi cho bạn.")
            VStack(alignment: .leading, spacing: 5) {
                Text("Mã mời").font(.system(size: 12, weight: .medium)).foregroundColor(MS.ink2)
                TextField("MS-7K3P-Q9XD", text: Binding(get: { model.invitation }, set: model.updateInvitation))
                    .modifier(MSField(height: 44, font: .system(size: 17, weight: .medium, design: .monospaced)))
                    .accessibilityLabel("Mã mời")
                    .focused($invitationFocused)
                    .disabled(model.busy)
                    .onSubmit { model.unlock() }
            }
            if !model.message.isEmpty { MSNote(text: model.message, tone: .problem) }
            wide(model.busy ? model.working : "Mở khoá", kind: .primary,
                 disabled: model.invitation.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty) { model.unlock() }
                .keyboardShortcut(.defaultAction)
            HStack(spacing: 8) {
                link("Chưa có mã? Xin quyền bằng email") { model.showEmail() }
                if model.mayReturn { link("Quay lại") { model.goBack() } }
            }
        }
        .onAppear { invitationFocused = true }
    }

    private var askForm: some View {
        VStack(alignment: .leading, spacing: 12) {
            heading("Xin quyền dùng")
            detail("MSTrans chỉ chạy khi chủ app (Mộc Sinh) đồng ý. Mã 6 số sẽ gửi tới email để xác minh, rồi yêu cầu tới chủ app duyệt.")
            field("Tên của bạn", text: $model.name)
            field("Email (Gmail)", text: $model.email)
                .onSubmit { model.send() }
            wide(model.busy ? model.working : "Gửi mã xác minh", kind: .primary) { model.send() }
            HStack(spacing: 8) {
                link("Đã có mã mời?") { model.showInvitation() }
                if model.mayReturn { link("Quay lại") { model.goBack() } }
            }
        }
    }

    private var codeForm: some View {
        VStack(alignment: .leading, spacing: 12) {
            heading("Nhập mã xác minh")
            detail("Mã 6 số đã gửi tới \(model.savedEmail). Xem cả mục Thư rác, Quảng cáo. Mã dùng được 15 phút.")
            TextField("000000", text: $model.code)
                .modifier(MSField(height: 48, font: .system(size: 24, weight: .medium, design: .monospaced)))
                .multilineTextAlignment(.center)
                .onSubmit { model.verify() }
            wide(model.busy ? model.working : "Xác nhận", kind: .primary) { model.verify() }
            HStack(spacing: 8) {
                wide("Gửi lại mã") { model.resend() }
                wide("Đổi email") { model.showEmail() }
            }
            link("Có mã mời mới?") { model.showInvitation() }
        }
    }

    private var waiting: some View {
        VStack(alignment: .leading, spacing: 12) {
            heading("Đang chờ chủ app duyệt")
            detail("Email \(model.savedEmail) đã xác minh, yêu cầu đã tới chủ app. Khi được duyệt, MSTrans tự mở khoá.")
            ProgressView().progressViewStyle(.linear).tint(MS.brand)
            HStack(spacing: 8) {
                wide(model.busy ? model.working : "Kiểm tra lại") { model.check() }
                wide("Đổi email", kind: .quiet) { model.showEmail() }
            }
            link("Có mã mời mới?") { model.showInvitation() }
        }
    }

    private var blocked: some View {
        VStack(alignment: .leading, spacing: 12) {
            heading(model.state == .revoked ? "Quyền dùng đã bị thu hồi" : "Chưa được cấp quyền")
            detail(model.state == .revoked
                   ? "Chủ app đã thu hồi quyền dùng MSTrans trên máy Mac này."
                   : "Chủ app chưa đồng ý cho dùng MSTrans trên máy Mac này.")
            wide("Xin quyền bằng email", kind: .primary) { model.showEmail() }
            link("Có mã mời mới?") { model.showInvitation() }
        }
    }

    private var recheck: some View {
        VStack(alignment: .leading, spacing: 12) {
            heading("Cần kiểm tra lại quyền dùng")
            detail("Lâu rồi MSTrans chưa kiểm tra được với chủ app. Bật mạng rồi bấm Kiểm tra lại.")
            wide(model.busy ? model.working : "Kiểm tra lại", kind: .primary) { model.check() }
            link("Có mã mời mới?") { model.showInvitation() }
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
            TextField("", text: text).modifier(MSField(height: 34)).accessibilityLabel(label)
        }
    }

    private func wide(_ title: String, kind: MSButtonStyle.Kind = .secondary, disabled: Bool = false,
                      action: @escaping () -> Void) -> some View {
        Button(title, action: action)
            .buttonStyle(MSButtonStyle(kind: kind, wide: true, height: 38))
            .disabled(model.busy || disabled)
    }

    private func link(_ title: String, action: @escaping () -> Void) -> some View {
        Button(title, action: action)
            .buttonStyle(MSButtonStyle(kind: .quiet, height: 28))
            .disabled(model.busy)
    }
}
