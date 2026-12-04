import Combine
import SwiftUI

/// Cài đặt: the iPhone's settings (same names, same storage keys) and what only the Mac has.
struct SettingsView: View {
    @AppStorage(SharedStore.Key.model, store: SharedStore.defaults) private var model = TranslationModel.sol.rawValue
    @AppStorage(SharedStore.Key.targetCode, store: SharedStore.defaults) private var targetCode = Language.autoCode
    @AppStorage(SharedStore.Key.tone, store: SharedStore.defaults) private var tone = Tone.polite.rawValue
    @AppStorage(SharedStore.Key.checkMeaning, store: SharedStore.defaults) private var checkMeaning = true
    @AppStorage(SharedStore.Key.gender, store: SharedStore.defaults) private var gender = 0
    @AppStorage(SharedStore.Key.addressing, store: SharedStore.defaults) private var addressing = ""
    @AppStorage(SharedStore.Key.profile, store: SharedStore.defaults) private var profile = ""
    @AppStorage(SharedStore.Key.glossary, store: SharedStore.defaults) private var glossary = ""
    @AppStorage(MacStore.Key.autoReplace, store: SharedStore.defaults) private var autoReplace = true

    @State private var keyText = ""
    @State private var keyNote = ""
    @State private var keyState = KeyState.current
    @State private var testing = false
    @State private var testResult = ""
    @State private var testFailed = false
    @State private var trusted = ChatBox.trusted
    @State private var launchAtLogin = LoginItem.enabled
    @State private var loginNote = ""
    @State private var contextNote = ""

    private let refresh = Timer.publish(every: 2, on: .main, in: .common).autoconnect()

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                connection
                translating
                aboutYou
                keysAndPermission
                if Access.shared.configured { access }
                Text("MSTrans cho Mac \(MacInfo.version) (bản \(MacInfo.build)) · dùng chung bộ dịch với MSTrans trên iPhone.")
                    .font(.caption)
                    .foregroundColor(.secondary)
            }
            .padding(20)
        }
        .frame(minWidth: 560, minHeight: 560)
        .onReceive(refresh) { _ in
            trusted = ChatBox.trusted
            keyState = KeyState.current
        }
    }

    // MARK: Kết nối AI

    private enum KeyState {
        case own, owner, missing

        static var current: KeyState {
            if MacStore.hasOwnKey { return .own }
            if MacStore.hasOwnerKey { return .owner }
            return .missing
        }
    }

    private var connection: some View {
        GroupBox(label: Text("Kết nối AI").font(.headline)) {
            VStack(alignment: .leading, spacing: 10) {
                Text("Chế độ dịch").font(.subheadline.weight(.semibold))
                Picker("Chế độ dịch", selection: $model) {
                    ForEach(TranslationModel.allCases, id: \.rawValue) { choice in
                        Text(choice.label).tag(choice.rawValue)
                    }
                }
                .pickerStyle(.radioGroup)
                .labelsHidden()
                .onChange(of: model) { _ in SharedStore.clearIncomingCache() }
                hint("“Chuẩn nhất” dùng GPT-6.1 Sol, dịch sát nghĩa nhất, khoảng 0,003 USD mỗi tin. “Nhanh” dùng GPT-6 Luna, nhanh hơn và rẻ hơn khoảng 20 lần.")

                Divider()
                Text("OpenAI API key").font(.subheadline.weight(.semibold))
                switch keyState {
                case .own: hint("Đang dùng key của bạn (lưu trên máy Mac này, chỉ gửi tới OpenAI).")
                case .owner: hint("Đang dùng key do chủ app cấp kèm quyền dùng (không hiển thị). Không cần dán key.")
                case .missing: hint("Chưa có key. Dán OpenAI API key (bắt đầu bằng sk-) rồi bấm Lưu key.")
                }
                HStack {
                    SecureField("sk-…", text: $keyText)
                        .textFieldStyle(.roundedBorder)
                        .onSubmit { saveKey() }
                    Button("Lưu key") { saveKey() }
                        .disabled(keyText.isBlank)
                }
                HStack(spacing: 10) {
                    Button(testing ? "Đang thử…" : "Thử dịch") { test() }
                        .disabled(testing || keyState == .missing)
                    if keyState == .own {
                        Button("Xoá key của bạn") {
                            SharedStore.apiKey = nil
                            keyState = KeyState.current
                            keyNote = "Đã xoá key của bạn."
                        }
                    }
                    Spacer()
                }
                if !keyNote.isEmpty { hint(keyNote) }
                if !testResult.isEmpty {
                    Text(testResult)
                        .font(.callout)
                        .foregroundColor(testFailed ? .red : .green)
                        .fixedSize(horizontal: false, vertical: true)
                        .textSelection(.enabled)
                }
            }
            .padding(8)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    private func saveKey() {
        let key = keyText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !key.isEmpty else { return }
        SharedStore.apiKey = key
        keyText = ""
        keyState = KeyState.current
        keyNote = key.hasPrefix("sk-") ? "Đã lưu key. Bấm Thử dịch để kiểm tra." : "Đã lưu, nhưng key OpenAI thường bắt đầu bằng sk-. Bấm Thử dịch để kiểm tra."
    }

    private func test() {
        guard let key = SharedStore.apiKey else { return }
        testing = true
        testResult = ""
        let chosen = TranslationModel(rawValue: model) ?? .sol
        Task {
            do {
                let result = try await Translator(apiKey: key, model: chosen)
                    .translate("Bên em gửi báo giá trước 4 giờ chiều nay nhé.", to: Language.named("en") ?? Language.all[0], checkMeaning: true)
                testFailed = false
                testResult = "Dịch được (\(chosen.label)): \(result.text)" + (result.meaning.map { "\nNghĩa: \($0)" } ?? "")
            } catch {
                testFailed = true
                testResult = MacInfo.onMac(error.localizedDescription)
            }
            testing = false
        }
    }

    // MARK: Khi dịch

    private var translating: some View {
        GroupBox(label: Text("Khi dịch").font(.headline)) {
            VStack(alignment: .leading, spacing: 10) {
                Picker("Tin của bạn dịch sang", selection: $targetCode) {
                    Text("Tự động theo đối tác").tag(Language.autoCode)
                    Divider()
                    ForEach(Language.all, id: \.code) { language in
                        Text("\(MacInfo.title(language.name)) · \(language.label)").tag(language.code)
                    }
                }
                hint("“Tự động theo đối tác” dịch sang tiếng đối tác đang viết (từ các tin bạn vừa dịch bằng Đọc tin); chưa có tin nào thì dùng tiếng gặp gần nhất.")
                Picker("Giọng văn tin bạn gửi", selection: $tone) {
                    ForEach(Tone.allCases, id: \.rawValue) { choice in
                        Text(choice.label).tag(choice.rawValue)
                    }
                }
                .onChange(of: tone) { _ in SharedStore.clearIncomingCache() }
                Toggle("Kiểm tra nghĩa: hiện dòng “Nghĩa” (dịch ngược sang tiếng Việt) dưới bản dịch tin bạn gửi", isOn: $checkMeaning)
                Toggle("Dịch xong tự thay vào ô chat (không bao giờ tự gửi)", isOn: $autoReplace)
                hint("Tắt: bản dịch được chép sẵn, bấm Thay vào ô chat trên bảng dịch hoặc ⌘V để dán.")
            }
            .padding(8)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    // MARK: Về bạn

    private var aboutYou: some View {
        GroupBox(label: Text("Về bạn").font(.headline)) {
            VStack(alignment: .leading, spacing: 10) {
                hint("Giúp bản dịch xưng hô đúng và dùng đúng tiểu từ lịch sự (tiếng Thái, Nhật, Hàn…).")
                Picker("Giới tính", selection: $gender) {
                    Text("Không nêu").tag(0)
                    Text("Nam").tag(1)
                    Text("Nữ").tag(2)
                }
                .frame(maxWidth: 260)
                .onChange(of: gender) { _ in SharedStore.clearIncomingCache() }
                Text("Xưng hô").font(.subheadline.weight(.semibold))
                TextField("Ví dụ: tôi xưng em, gọi đối tác là anh", text: $addressing)
                    .textFieldStyle(.roundedBorder)
                    .onChange(of: addressing) { _ in SharedStore.clearIncomingCache() }
                Text("Công việc của bạn").font(.subheadline.weight(.semibold))
                TextField("Ví dụ: Lan, phụ trách mua hàng, nhập hoa quả từ Trung Quốc", text: $profile)
                    .textFieldStyle(.roundedBorder)
                    .onChange(of: profile) { _ in SharedStore.clearIncomingCache() }
                Text("Thuật ngữ riêng").font(.subheadline.weight(.semibold))
                hint("Mỗi dòng một thuật ngữ, luôn dịch như vậy. Ví dụ: 主轴 = trục chính. Chỉ ghi một từ nếu muốn giữ nguyên, ví dụ FOB.")
                TextEditor(text: $glossary)
                    .font(.system(size: 13))
                    .frame(height: 90)
                    .overlay(RoundedRectangle(cornerRadius: 6).stroke(Color.secondary.opacity(0.35)))
                    .onChange(of: glossary) { _ in SharedStore.clearIncomingCache() }
            }
            .padding(8)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    // MARK: Phím tắt và quyền

    private var keysAndPermission: some View {
        GroupBox(label: Text("Phím tắt và quyền Trợ năng").font(.headline)) {
            VStack(alignment: .leading, spacing: 10) {
                row("Đọc tin \(HotKeys.read.label)", "Bôi đen tin của đối tác rồi bấm: bản dịch tiếng Việt hiện cạnh con trỏ chuột.")
                row("Soạn tin \(HotKeys.write.label)", "Gõ tiếng Việt trong ô chat rồi bấm: bản dịch thay vào ô (chưa gửi), kèm dòng Nghĩa và nút Hoàn tác.")
                Divider()
                HStack(alignment: .top) {
                    Image(systemName: trusted ? "checkmark.circle.fill" : "exclamationmark.triangle.fill")
                        .foregroundColor(trusted ? .green : .orange)
                    VStack(alignment: .leading, spacing: 4) {
                        Text(trusted ? "Đã bật quyền Trợ năng." : "Chưa bật quyền Trợ năng: MSTrans chưa đọc và thay được chữ trong ô chat.")
                        hint("Cài đặt hệ thống → Quyền riêng tư & Bảo mật → Trợ năng → bật MSTrans. Sau mỗi lần cập nhật MSTrans, nếu phím không chạy: bỏ MSTrans khỏi danh sách (nút −) rồi bật lại.")
                    }
                    Spacer()
                    if !trusted {
                        Button("Mở cài đặt Trợ năng") {
                            ChatBox.askForTrust()
                            ChatBox.openAccessibilitySettings()
                        }
                    }
                }
                Divider()
                HStack {
                    Button("Cuộc mới: quên các tin đã nhớ") {
                        SharedStore.clearContext()
                        contextNote = "Đã quên. Tin dịch tiếp theo không kèm tin cũ."
                    }
                    Spacer()
                }
                hint(contextNote.isEmpty ? "MSTrans nhớ các tin bạn dịch trong 45 phút để dịch đúng xưng hô và điều đang nói tới. Sang cuộc chat với người khác thì bấm Cuộc mới." : contextNote)
                if LoginItem.available {
                    Toggle("Mở MSTrans khi đăng nhập máy Mac", isOn: Binding(get: { launchAtLogin }, set: { on in
                        if let problem = LoginItem.set(on) { loginNote = problem }
                        launchAtLogin = LoginItem.enabled
                    }))
                    if !loginNote.isEmpty { hint(loginNote) }
                }
            }
            .padding(8)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    // MARK: Quyền dùng

    private var access: some View {
        GroupBox(label: Text("Quyền dùng MSTrans").font(.headline)) {
            HStack {
                Text(Access.shared.active ? "Đã được chủ app cấp quyền" + (Access.shared.email.isEmpty ? "." : " (\(Access.shared.email)).") : MacInfo.lockedMessage)
                    .fixedSize(horizontal: false, vertical: true)
                Spacer()
                Button("Mở") { AppDelegate.shared?.showAccess() }
            }
            .padding(8)
        }
    }

    // MARK: Pieces

    private func hint(_ text: String) -> some View {
        Text(text)
            .font(.callout)
            .foregroundColor(.secondary)
            .fixedSize(horizontal: false, vertical: true)
    }

    private func row(_ title: String, _ detail: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(title).font(.body.weight(.semibold))
            hint(detail)
        }
    }
}
