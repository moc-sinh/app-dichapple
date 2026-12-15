import SwiftUI
import UIKit

extension Notification.Name {
    /// The owner took this iPhone back while the app was open: what runs (the microphone) stops.
    static let accessLost = Notification.Name("MSTransAccessLost")
}

/// The only screen until the owner approves this iPhone (see `Access`): a name and an email to ask
/// with, the code sent to the email, then the wait for the owner. Approved, `done` opens the app.
/// Android: ui/AccessScreen.kt, the same.
struct AccessView: View {
    let done: () -> Void

    private let access = Access.shared
    /// The state drawn: the server's last answer.
    @State private var state = Access.shared.state
    /// Asking again with another email (the code went to a wrong one).
    @State private var admin = false
    @State private var pin = ""
    @State private var changing = false
    @State private var name = Access.shared.name
    @State private var email = Access.shared.email
    @State private var code = ""
    /// What is under way ("Đang gửi…"), while a request is out.
    @State private var working: String?
    @State private var problem: String?
    @State private var note: String?
    @FocusState private var focused: Field?
    @Environment(\.scenePhase) private var scenePhase

    private enum Field { case name, email, code, pin }

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                Image("Logo")
                    .resizable()
                    .scaledToFit()
                    .frame(width: 64, height: 64)
                    .accessibilityHidden(true)
                if admin {
                    title("Mở bằng mã quản trị")
                    boxed(SecureField("Mã bảo mật 7 số", text: $pin)
                        .keyboardType(.numberPad)
                        .multilineTextAlignment(.center)
                        .font(.title3.monospacedDigit())
                        .focused($focused, equals: .pin)
                        .onChange(of: pin) { _, text in
                            pin = String(text.filter { $0.isASCII && $0.isNumber }.prefix(7))
                        })
                    primary("Mở MSTrans") {
                        let entered = pin
                        pin = ""
                        let platform = Self.platform
                        run("Đang mở…") {
                            await access.admin(code: entered, platform: platform, app: Access.appVersion)
                        }
                    }.disabled(pin.count != 7)
                    secondary("Quay lại") { admin = false; problem = nil; pin = "" }
                } else {
                    switch changing ? Access.State.none : state {
                    case .verify: codeForm
                    case .pending: waiting
                    case .approved: recheck
                    default: askForm
                    }
                    secondary("Nhập mã quản trị") {
                        admin = true
                        problem = nil
                        note = nil
                        focused = .pin
                    }
                }
                if let working {
                    HStack(spacing: 8) {
                        ProgressView()
                        Text(working).foregroundStyle(.secondary)
                    }
                }
                if let problem {
                    Text(problem).font(.footnote).foregroundStyle(.red).multilineTextAlignment(.center)
                } else if let note {
                    Text(note).font(.footnote).foregroundStyle(.secondary).multilineTextAlignment(.center)
                }
            }
            .padding(.horizontal, 28)
            .padding(.vertical, 40)
            .frame(maxWidth: 440)
            .frame(maxWidth: .infinity)
        }
        .scrollDismissesKeyboard(.interactively)
        .background(Color(.systemGroupedBackground))
        .disabled(working != nil)
        .task { refresh(quietly: true) }
        .task(id: state) { await poll() }
        .onChange(of: scenePhase) { _, phase in
            // The owner may have decided meanwhile.
            if phase == .active { refresh(quietly: true) } else { pin = "" }
        }
    }

    // MARK: The three steps

    @ViewBuilder private var askForm: some View {
        title("Xin quyền dùng MSTrans")
        if !changing, state == .revoked {
            NoteBox(text: "Chủ app đã thu hồi quyền dùng MSTrans trên iPhone này. Muốn dùng lại, gửi yêu cầu mới.")
        } else if !changing, state == .rejected {
            NoteBox(text: "Chủ app chưa đồng ý cho iPhone này dùng MSTrans. Có thể gửi lại yêu cầu.")
        }
        detail("MSTrans chỉ chạy khi chủ app (Mộc Sinh) đồng ý. Nhập tên và email của bạn: một mã 6 số sẽ gửi tới email đó để xác minh, rồi yêu cầu được gửi cho chủ app duyệt.")
        boxed(TextField("Tên của bạn", text: $name)
            .textContentType(.name)
            .textInputAutocapitalization(.words)
            .focused($focused, equals: .name)
            .submitLabel(.next)
            .onSubmit { focused = .email }
            .onChange(of: name) { _, new in if new.count > 60 { name = String(new.prefix(60)) } })
        boxed(TextField("Email (Gmail)", text: $email)
            .textContentType(.emailAddress)
            .keyboardType(.emailAddress)
            .textInputAutocapitalization(.never)
            .autocorrectionDisabled()
            .focused($focused, equals: .email)
            .submitLabel(.send)
            .onSubmit(send))
        primary("Gửi mã xác minh", action: send)
        if changing {
            secondary("Huỷ") {
                changing = false
                problem = nil
            }
        }
    }

    @ViewBuilder private var codeForm: some View {
        title("Nhập mã xác minh")
        detail("Mã 6 số đã gửi tới \(access.email). Mở email (xem cả mục Thư rác, Quảng cáo), rồi nhập mã vào đây. Mã dùng được 15 phút.")
        boxed(TextField("••••••", text: $code)
            .keyboardType(.numberPad)
            .textContentType(.oneTimeCode)
            .multilineTextAlignment(.center)
            .font(.title2.monospacedDigit())
            .focused($focused, equals: .code)
            .onChange(of: code) { _, new in
                let digits = String(new.filter { $0.isASCII && $0.isNumber }.prefix(6))
                if digits != new { code = digits }
            })
        primary("Xác nhận") {
            guard code.count == 6 else { return problem = "Nhập đủ 6 số." }
            let entered = code
            run("Đang kiểm tra…") { await access.verify(code: entered) }
        }
        secondary("Gửi lại mã") {
            let platform = Self.platform
            run("Đang gửi…", success: "Đã gửi mã mới tới \(access.email).") {
                await access.request(name: access.name, email: access.email, platform: platform, app: Access.appVersion)
            }
        }
        secondary("Đổi email") { change() }
    }

    @ViewBuilder private var waiting: some View {
        title("Đang chờ chủ app duyệt")
        detail("Email \(access.email) đã được xác minh và yêu cầu đã gửi cho chủ app. Khi chủ app đồng ý, MSTrans tự mở; không cần làm gì thêm.")
        ProgressView().controlSize(.large)
        secondary("Kiểm tra lại") { run("Đang kiểm tra…") { await access.refresh() } }
        secondary("Đổi email") { change() }
    }

    @ViewBuilder private var recheck: some View {
        title("Cần kiểm tra lại quyền dùng")
        detail("Đã lâu MSTrans chưa kiểm tra được quyền dùng với chủ app. Bật mạng rồi bấm Kiểm tra lại.")
        primary("Kiểm tra lại") { run("Đang kiểm tra…") { await access.refresh() } }
    }

    // MARK: Parts

    private func title(_ text: String) -> some View {
        Text(text).font(.title2.bold()).multilineTextAlignment(.center)
    }

    private func detail(_ text: String) -> some View {
        Text(text).font(.subheadline).foregroundStyle(.secondary).multilineTextAlignment(.center)
    }

    private func boxed(_ field: some View) -> some View {
        field
            .padding(14)
            .background(Color(.secondarySystemGroupedBackground), in: RoundedRectangle(cornerRadius: 14, style: .continuous))
            .frame(maxWidth: 300)
    }

    private func primary(_ label: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Text(label).font(.body.weight(.semibold)).frame(maxWidth: .infinity)
        }
        .buttonStyle(.borderedProminent)
        .tint(.brandGreen)
        .controlSize(.large)
        .frame(maxWidth: 300)
    }

    private func secondary(_ label: String, action: @escaping () -> Void) -> some View {
        Button(label, action: action)
            .buttonStyle(.borderless)
            .tint(.brandGreen)
    }

    // MARK: Asking

    private func send() {
        let asker = name.trimmingCharacters(in: .whitespacesAndNewlines)
        let address = email.trimmingCharacters(in: .whitespacesAndNewlines)
        if asker.isEmpty { return problem = "Nhập tên của bạn." }
        if address.range(of: #"^[^\s@]+@[^\s@]+\.[^\s@]+$"#, options: .regularExpression) == nil {
            return problem = "Email chưa đúng. Kiểm tra lại."
        }
        let platform = Self.platform
        run("Đang gửi…") { await access.request(name: asker, email: address, platform: platform, app: Access.appVersion) }
    }

    private func change() {
        changing = true
        problem = nil
        note = nil
    }

    /// One request, shown as under way; then the screen for what was answered.
    private func run(_ label: String, success: String? = nil, _ ask: @escaping () async -> Access.Answer) {
        guard working == nil else { return }
        working = label
        problem = nil
        note = nil
        focused = nil
        Task {
            let answer = await ask()
            working = nil
            if case .ok = answer {
                changing = false
                code = ""
            }
            after(answer, note: success)
        }
    }

    /// Asks the server what became of the request, without a word unless something changed.
    private func refresh(quietly: Bool) {
        guard working == nil, !admin, !changing, access.asked else { return }
        let before = access.state
        Task {
            let answer = await access.refresh()
            guard working == nil else { return }
            after(answer, quietly: quietly && before == access.state)
        }
    }

    /// While waiting for the owner: asks every 15 seconds, while this screen shows.
    private func poll() async {
        guard state == .pending else { return }
        while !Task.isCancelled {
            try? await Task.sleep(nanoseconds: 15_000_000_000)
            if Task.isCancelled || access.state != .pending { return }
            refresh(quietly: true)
        }
    }

    private func after(_ answer: Access.Answer, quietly: Bool = false, note: String? = nil) {
        if access.active { return done() }
        state = access.state
        // Nothing new: what is being typed stays.
        guard !quietly else { return }
        if !changing {
            if !access.name.isEmpty { name = access.name }
            if !access.email.isEmpty { email = access.email }
        }
        switch answer {
        case .failed(let text): problem = text
        case .ok: self.note = note
        }
    }

    /// Sent with each request, so the owner sees which phone asks: "iOS 18.1 · iPhone16,2".
    @MainActor static var platform: String {
        var system = utsname()
        uname(&system)
        let machine = withUnsafeBytes(of: &system.machine) { bytes in
            String(decoding: bytes.prefix { $0 != 0 }, as: UTF8.self)
        }
        return "iOS \(UIDevice.current.systemVersion) · \(machine)"
    }
}
