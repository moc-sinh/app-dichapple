import AppKit
import AVFoundation
import Combine
import SwiftUI

/// The pages of Cài đặt, in the menu on the left.
enum SettingsPage: String, CaseIterable, Identifiable {
    case ai, translating, you, conversation, keys, report, access

    var id: String { rawValue }

    var title: String {
        switch self {
        case .ai: return "Kết nối AI"
        case .translating: return "Khi dịch"
        case .you: return "Về bạn"
        case .conversation: return "Hội thoại"
        case .keys: return "Phím tắt và quyền"
        case .report: return "Báo cáo"
        case .access: return "Quyền dùng"
        }
    }

    var symbol: String {
        switch self {
        case .ai: return "bolt.horizontal"
        case .translating: return "character.bubble"
        case .you: return "person"
        case .conversation: return "waveform"
        case .keys: return "command"
        case .report: return "chart.bar"
        case .access: return "checkmark.shield"
        }
    }
}

/// Which page Cài đặt shows; other windows open it at a page ("Mở Cài đặt › Hội thoại").
final class SettingsNavigation: ObservableObject {
    static let shared = SettingsNavigation()
    @Published var page = SettingsPage.ai

    init(page: SettingsPage = .ai) { self.page = page }
}

/// Cài đặt: the iPhone's settings (same names, same storage keys) and what only the Mac has, one page at a time.
struct SettingsView: View {
    @ObservedObject var navigation: SettingsNavigation

    @State private var mode = MacMode.current()
    @AppStorage(SharedStore.Key.targetCode, store: SharedStore.defaults) private var targetCode = Language.autoCode
    @AppStorage(SharedStore.Key.tone, store: SharedStore.defaults) private var tone = Tone.polite.rawValue
    @AppStorage(SharedStore.Key.gender, store: SharedStore.defaults) private var gender = 0
    @AppStorage(SharedStore.Key.addressing, store: SharedStore.defaults) private var addressing = ""
    @AppStorage(SharedStore.Key.profile, store: SharedStore.defaults) private var profile = ""
    @AppStorage(SharedStore.Key.glossary, store: SharedStore.defaults) private var glossary = ""
    @State private var sonioxKey = SharedStore.readSecret(SharedStore.Key.sonioxKey) ?? ""
    @State private var googleKey = SharedStore.readSecret(SharedStore.Key.googleKey) ?? ""
    @AppStorage(MacStore.Key.autoReplace, store: SharedStore.defaults) private var autoReplace = true
    @AppStorage(MacStore.Key.numberCheck, store: SharedStore.defaults) private var numberCheck = true

    @State private var givingUp = false
    @State private var keyText = ""
    @State private var keyNote = ""
    @State private var keyState = KeyState.current
    @State private var testing = false
    @State private var testResult = ""
    @State private var testFailed = false
    /// Hội thoại's keys: what the service said to the key last tried, until the key is changed.
    @State private var sonioxCheck: KeyCheck.Verdict?
    @State private var googleCheck: KeyCheck.Verdict?
    @State private var checkingSoniox = false
    @State private var checkingGoogle = false
    @State private var trusted = ChatBox.trusted
    @State private var microphone = MicrophoneState.current
    @State private var launchAtLogin = LoginItem.enabled
    @State private var loginNote = ""
    @State private var contextNote = ""

    private let refresh = Timer.publish(every: 2, on: .main, in: .common).autoconnect()

    init(navigation: SettingsNavigation = .shared) {
        self.navigation = navigation
    }

    var body: some View {
        HStack(spacing: 0) {
            sidebar
            ScrollView {
                VStack(alignment: .leading, spacing: 22) {
                    MSPageTitle(title: navigation.page.title)
                    page
                }
                .padding(.horizontal, 30)
                .padding(.vertical, 26)
                .frame(maxWidth: 680, alignment: .leading)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .background(MS.bg)
        }
        .frame(minWidth: 780, minHeight: 560)
        .background(MS.bg)
        .msControls()
        .onReceive(refresh) { _ in
            trusted = ChatBox.trusted
            keyState = KeyState.current
            microphone = MicrophoneState.current
        }
    }

    // MARK: The menu

    private var pages: [SettingsPage] {
        SettingsPage.allCases.filter { $0 != .access || Access.shared.configured }
    }

    private var sidebar: some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 10) {
                Image(nsImage: NSApp.applicationIconImage)
                    .resizable()
                    .frame(width: 28, height: 28)
                    .accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 0) {
                    Text("MSTrans").font(MS.title(17)).foregroundColor(MS.ink)
                    Text("Cài đặt").font(.system(size: 11)).foregroundColor(MS.muted)
                }
            }
            .padding(.horizontal, 10)
            .padding(.top, 14)
            .padding(.bottom, 16)
            ForEach(pages) { item in sidebarItem(item) }
            Spacer(minLength: 12)
            Text("Bản \(MacInfo.version) (\(MacInfo.build))")
                .font(.system(size: 11))
                .foregroundColor(MS.muted)
                .padding(.horizontal, 10)
                .padding(.bottom, 14)
        }
        .padding(.horizontal, 10)
        .frame(width: 210)
        .frame(maxHeight: .infinity, alignment: .top)
        .background(MS.surface2)
        .overlay(alignment: .trailing) { Rectangle().fill(MS.line).frame(width: 1) }
    }

    private func sidebarItem(_ item: SettingsPage) -> some View {
        let chosen = item == navigation.page
        return Button {
            navigation.page = item
        } label: {
            HStack(spacing: 10) {
                Image(systemName: item.symbol)
                    .font(.system(size: 13, weight: .medium))
                    .frame(width: 18)
                Text(item.title)
                    .font(.system(size: 13, weight: chosen ? .semibold : .regular))
                    .lineLimit(1)
                Spacer(minLength: 4)
                if needsAttention(item) {
                    Circle().fill(MS.accent).frame(width: 7, height: 7)
                        .accessibilityLabel("Cần làm")
                }
            }
            .foregroundColor(chosen ? MS.brandInk : MS.ink2)
            .padding(.horizontal, 10)
            .frame(height: 32)
            .background(RoundedRectangle(cornerRadius: MS.radiusSM, style: .continuous).fill(chosen ? MS.brandSoft : Color.clear))
            .overlay(alignment: .leading) {
                if chosen {
                    RoundedRectangle(cornerRadius: 1.5).fill(MS.gold).frame(width: 3, height: 16)
                }
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(chosen ? .isSelected : [])
    }

    /// What keeps MSTrans from translating, marked in the menu like the web's count of waiting work.
    private func needsAttention(_ item: SettingsPage) -> Bool {
        switch item {
        case .ai: return keyState == .missing
        case .keys: return !trusted
        case .access: return Access.shared.configured && !Access.shared.active
        default: return false
        }
    }

    @ViewBuilder private var page: some View {
        switch navigation.page {
        case .ai: connection
        case .translating: translating
        case .you: aboutYou
        case .conversation: conversation
        case .keys: keysAndPermission
        case .report: UsageReportView()
        case .access: access
        }
    }

    // MARK: Kết nối AI

    private enum KeyState {
        case own, owner, missing, locked

        static var current: KeyState {
            if MacStore.hasOwnKey { return .own }
            if MacStore.hasOwnerKey { return .owner }
            return SharedStore.secretsLocked ? .locked : .missing
        }
    }

    /// What was saved cannot be opened: asked again, or given up when its master key is gone.
    private func locked(_ trouble: MacVault.Trouble) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            MSNote(text: trouble == .refused
                ? "macOS chưa cho MSTrans mở key đã lưu. Bấm Mở lại key, nhập mật khẩu máy Mac rồi chọn Luôn cho phép."
                : "Key đã lưu không mở được nữa, thường do Keychain của máy Mac này đã bị đặt lại. Thử mở lại; nếu vẫn không được thì bỏ key cũ, dán lại key và xin lại quyền dùng.",
                tone: .problem)
            HStack(spacing: 8) {
                Button("Mở lại key") {
                    AppDelegate.shared?.unlockKeys()
                    readKeys()
                }
                .buttonStyle(MSButtonStyle(kind: .primary, height: 28))
                if trouble == .lost {
                    Button("Bỏ key cũ…") { givingUp = true }
                        .buttonStyle(MSButtonStyle(kind: .danger, height: 28))
                        .alert("Bỏ các key không mở được?", isPresented: $givingUp) {
                            Button("Bỏ key cũ", role: .destructive) {
                                MacVault.shared.forget(in: SharedStore.defaults)
                                readKeys()
                                AppDelegate.shared?.refreshAccess()
                            }
                            Button("Thôi", role: .cancel) {}
                        } message: {
                            Text("Bạn sẽ phải dán lại key riêng và có thể phải xin lại quyền dùng MSTrans. Không lấy lại được.")
                        }
                }
            }
        }
    }

    private func readKeys() {
        keyState = KeyState.current
        sonioxKey = SharedStore.readSecret(SharedStore.Key.sonioxKey) ?? ""
        googleKey = SharedStore.readSecret(SharedStore.Key.googleKey) ?? ""
    }

    private var connection: some View {
        VStack(alignment: .leading, spacing: 22) {
            MSSection(title: "Mô hình dịch tin nhắn") {
                MSSegmented(selection: $mode, options: MacMode.allCases.map { ($0, $0.label) })
                    .onChange(of: mode) { chosen in
                        MacMode.choose(chosen)
                        SharedStore.clearIncomingCache()
                    }
                hint("Giá mỗi token: Sol cao nhất, Terra bằng một nửa Sol, Luna bằng một phần hai mươi. Chi phí từng tin hiện dưới bản dịch, là số ước tính. Bấm So sánh trong Cửa sổ dịch để thử cùng câu bằng mô hình khác.")
            }
            MSSection(title: "OpenAI API key") {
                HStack(spacing: 8) {
                    switch keyState {
                    case .own: MSChip(text: "Key của bạn", tone: .fine)
                    case .owner: MSChip(text: "Key do chủ app cấp", tone: .fine)
                    case .missing: MSChip(text: "Chưa có key", tone: .problem)
                    case .locked: MSChip(text: "Chưa mở được key đã lưu", tone: .problem)
                    }
                    Spacer()
                    if keyState == .own {
                        Button("Xoá key của bạn") {
                            SharedStore.apiKey = nil
                            keyState = KeyState.current
                            keyNote = "Đã xoá key của bạn."
                        }
                        .buttonStyle(MSButtonStyle(kind: .danger, height: 28))
                    }
                }
                HStack(spacing: 8) {
                    SecureField(keyState == .missing ? "Dán key bắt đầu bằng sk-" : "Dán key khác để thay", text: $keyText)
                        .modifier(MSField())
                        .onSubmit { saveKey() }
                    Button("Lưu key") { saveKey() }
                        .buttonStyle(MSButtonStyle(kind: keyState == .missing ? .primary : .secondary))
                        .disabled(keyText.isBlank)
                    Button(testing ? "Đang thử…" : "Thử dịch") { test() }
                        .buttonStyle(MSButtonStyle(kind: .secondary))
                        .disabled(testing || keyState == .missing || keyState == .locked)
                }
                if let trouble = MacVault.shared.trouble { locked(trouble) }
                hint(keyNote.isEmpty ? keyHint : keyNote)
                if !testResult.isEmpty {
                    MSNote(text: testResult, tone: testFailed ? .problem : .fine)
                }
            }
        }
    }

    private var keyHint: String {
        switch keyState {
        case .own: return "Mã hoá trên máy Mac này, chỉ gửi tới OpenAI."
        case .owner: return "Chủ app cấp kèm quyền dùng, không hiển thị. Không cần dán key."
        case .missing: return "Lấy key ở platform.openai.com › API keys."
        case .locked: return "Key vẫn còn trên máy, chỉ là chưa mở được."
        }
    }

    private func saveKey() {
        let key = keyText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !key.isEmpty else { return }
        SharedStore.apiKey = key
        guard SharedStore.apiKey == key else {
            keyState = KeyState.current
            keyNote = "Chưa lưu được: macOS chưa cho MSTrans mở chỗ cất key. Bấm Mở lại key rồi lưu lại."
            return
        }
        keyText = ""
        keyState = KeyState.current
        keyNote = key.hasPrefix("sk-") ? "Đã lưu key. Bấm Thử dịch để kiểm tra." : "Đã lưu, nhưng key OpenAI thường bắt đầu bằng sk-. Bấm Thử dịch để kiểm tra."
    }

    private func test() {
        guard let key = SharedStore.apiKey else { return }
        testing = true
        testResult = ""
        let chosen = mode
        Task {
            do {
                let result = try await Translator(apiKey: key, engine: chosen.engine)
                    .translate("Bên em gửi báo giá trước 4 giờ chiều nay nhé.", to: Language.named("en") ?? Language.all[0])
                UsageReport.add(chosen, result.usage)
                testFailed = false
                testResult = "Dịch được (\(chosen.label)): \(result.text)"
            } catch {
                testFailed = true
                testResult = MacInfo.onMac(error.localizedDescription)
            }
            testing = false
        }
    }

    // MARK: Khi dịch

    private var translating: some View {
        VStack(alignment: .leading, spacing: 22) {
            MSSection(title: "Tin của bạn") {
                MSRow(title: "Dịch sang", detail: "Tự động: theo tiếng đối tác vừa viết (tin bạn dịch bằng Đọc tin).") {
                    Picker("Dịch sang", selection: $targetCode) {
                        Text("Tự động theo đối tác").tag(Language.autoCode)
                        Divider()
                        ForEach(Language.forText, id: \.code) { language in
                            Text("\(MacInfo.title(language.name)) · \(language.label)").tag(language.code)
                        }
                    }
                    .labelsHidden()
                    .fixedSize()
                }
                MSDivider()
                MSRow(title: "Giọng văn") {
                    MSSegmented(selection: $tone, options: Tone.allCases.map { ($0.rawValue, $0.label) })
                        .frame(width: 300)
                        .onChange(of: tone) { _ in SharedStore.clearIncomingCache() }
                }
                MSDivider()
                MSRow(title: "Tự thay vào ô chat", detail: "Không bao giờ tự gửi. Tắt: bản dịch được chép sẵn, bấm Thay vào ô chat hoặc ⌘V.") {
                    Toggle("Tự thay vào ô chat", isOn: $autoReplace).labelsHidden().toggleStyle(.switch)
                }
                MSDivider()
                MSRow(title: "Cảnh báo số", detail: "Báo khi giá, số lượng trong tin gốc và bản dịch không khớp nhau.") {
                    Toggle("Cảnh báo số", isOn: $numberCheck).labelsHidden().toggleStyle(.switch)
                }
            }
            MSSection(title: "Ngữ cảnh") {
                MSRow(title: "Cuộc mới",
                      detail: contextNote.isEmpty ? "MSTrans nhớ tin đã dịch trong 45 phút để xưng hô đúng. Sang người khác thì bấm Quên." : contextNote) {
                    Button("Quên các tin đã nhớ") {
                        SharedStore.clearContext()
                        contextNote = "Đã quên. Tin dịch tiếp theo không kèm tin cũ."
                    }
                    .buttonStyle(MSButtonStyle(kind: .secondary))
                }
            }
        }
    }

    // MARK: Về bạn

    private var aboutYou: some View {
        VStack(alignment: .leading, spacing: 22) {
            MSSection(title: "Xưng hô") {
                MSRow(title: "Giới tính", detail: "Cho tiểu từ lịch sự đúng (tiếng Thái, Nhật, Hàn…).") {
                    MSSegmented(selection: $gender, options: [(0, "Không nêu"), (1, "Nam"), (2, "Nữ")])
                        .frame(width: 250)
                        .onChange(of: gender) { _ in SharedStore.clearIncomingCache() }
                }
                MSDivider()
                field("Xưng hô", "Ví dụ: tôi xưng em, gọi đối tác là anh", text: $addressing)
                field("Công việc của bạn", "Ví dụ: Lan, phụ trách mua hàng, nhập hoa quả từ Trung Quốc", text: $profile)
            }
            MSSection(title: "Thuật ngữ riêng") {
                hint("Mỗi dòng một thuật ngữ, luôn dịch như vậy: 主轴 = trục chính. Một từ thì giữ nguyên, ví dụ FOB.")
                MSEditor(text: $glossary, minHeight: 130)
                    .onChange(of: glossary) { _ in SharedStore.clearIncomingCache() }
            }
        }
    }

    private func field(_ title: String, _ placeholder: String, text: Binding<String>) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(title).font(.system(size: 13, weight: .medium)).foregroundColor(MS.ink)
            TextField(placeholder, text: text)
                .modifier(MSField())
                .onChange(of: text.wrappedValue) { _ in SharedStore.clearIncomingCache() }
        }
    }

    // MARK: Hội thoại

    private var conversation: some View {
        VStack(alignment: .leading, spacing: 22) {
            if !Conversations.available {
                MSNote(text: "Hội thoại cần macOS 14 (Sonoma) trở lên. Các phím Đọc tin, Soạn tin vẫn chạy trên máy này.", tone: .attention)
            }
            MSSection(title: "Micro") {
                MSRow(title: "Quyền dùng micro", detail: microphone.detail) {
                    HStack(spacing: 8) {
                        MSChip(text: microphone.chip, tone: microphone.tone)
                        if microphone == .denied {
                            Button("Mở cài đặt Micro") { MacInfo.openMicrophoneSettings() }
                                .buttonStyle(MSButtonStyle(kind: .primary))
                        }
                    }
                }
            }
            MSSection(title: "Soniox") {
                keyField("Key Soniox", text: $sonioxKey, name: SharedStore.Key.sonioxKey, owner: SharedStore.Key.ownerSonioxKey)
                    .onChange(of: sonioxKey) { value in
                        SharedStore.writeSecret(value, for: SharedStore.Key.sonioxKey)
                        sonioxCheck = nil
                    }
                keyCheck(checking: checkingSoniox, verdict: sonioxCheck, hasKey: SharedStore.sonioxKey != nil) { checkSoniox() }
                hint("Cho Cách dịch Soniox: chữ và bản dịch chạy ngay khi mọi người đang nói, khoảng 0,2 USD mỗi giờ. Key chỉ lưu trên máy Mac này.")
                link("Lấy key ở console.soniox.com", "https://console.soniox.com")
            }
            MSSection(title: "Giọng Google") {
                keyField("Key Google Cloud", text: $googleKey, name: SharedStore.Key.googleKey, owner: SharedStore.Key.ownerGoogleKey)
                    .onChange(of: googleKey) { value in
                        SharedStore.writeSecret(value, for: SharedStore.Key.googleKey)
                        googleCheck = nil
                    }
                keyCheck(checking: checkingGoogle, verdict: googleCheck, hasKey: SharedStore.googleKey != nil) { checkGoogle() }
                hint("Giọng Aoede (nữ), Charon (nam): tiếng Việt tự nhiên. Miễn phí 1 triệu ký tự mỗi tháng (khoảng 20 giờ đọc), dự án Google cần gắn thanh toán.")
                link("Bật Cloud Text-to-Speech API và tạo key", "https://console.cloud.google.com/apis/library/texttospeech.googleapis.com")
            }
            if Conversations.available {
                Button("Mở cửa sổ Hội thoại") { AppDelegate.shared?.showConversation() }
                    .buttonStyle(MSButtonStyle(kind: .secondary))
            }
        }
    }

    private func keyField(_ placeholder: String, text: Binding<String>, name: String, owner: String) -> some View {
        let unreadable = SharedStore.isUnreadable(name)
        return VStack(alignment: .leading, spacing: 6) {
            SecureField(placeholder, text: text).modifier(MSField()).disabled(unreadable)
            if unreadable { MSChip(text: "Chưa mở được key đã lưu. Vào Kết nối AI, bấm Mở lại key.", tone: .problem) }
            if text.wrappedValue.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && SharedStore.ownerGave(owner) {
                MSChip(text: "Đang dùng key do chủ app cấp", tone: .fine)
            }
        }
    }

    /// "Kiểm tra key" under a key's box: the key is tried with the service itself (the one typed, or the
    /// owner's), and what the service said stays there until the key is changed.
    private func keyCheck(checking: Bool, verdict: KeyCheck.Verdict?, hasKey: Bool, run: @escaping () -> Void) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            Button(checking ? "Đang kiểm tra…" : "Kiểm tra key") { run() }
                .buttonStyle(MSButtonStyle(kind: .secondary))
                .disabled(checking || !hasKey)
            if let verdict {
                MSNote(text: verdict.message, tone: verdict.works ? .fine : .problem)
            }
        }
    }

    private func checkSoniox() {
        guard let key = SharedStore.sonioxKey else { return }
        checkingSoniox = true
        sonioxCheck = nil
        KeyCheck.soniox(key) { verdict in
            checkingSoniox = false
            // A key typed since is another key: this answer is not about it.
            if SharedStore.sonioxKey == key { sonioxCheck = verdict }
        }
    }

    private func checkGoogle() {
        guard let key = SharedStore.googleKey else { return }
        checkingGoogle = true
        googleCheck = nil
        Task {
            let verdict = await KeyCheck.google(key)
            checkingGoogle = false
            if SharedStore.googleKey == key { googleCheck = verdict }
        }
    }

    private func link(_ title: String, _ address: String) -> some View {
        Button(title + " ↗") {
            if let url = URL(string: address) { NSWorkspace.shared.open(url) }
        }
        .buttonStyle(MSButtonStyle(kind: .quiet, height: 26))
        .padding(.leading, -8)
    }

    // MARK: Phím tắt và quyền

    private var keysAndPermission: some View {
        VStack(alignment: .leading, spacing: 22) {
            MSSection(title: "Phím tắt") {
                MSRow(title: "Đọc tin", detail: "Bôi đen tin của đối tác rồi bấm: bản dịch tiếng Việt hiện cạnh con trỏ chuột.") {
                    ShortcutField(slot: .read)
                }
                MSDivider()
                MSRow(title: "Soạn tin", detail: "Gõ tiếng Việt trong ô chat rồi bấm: bản dịch thay vào ô (chưa gửi), có nút Hoàn tác.") {
                    ShortcutField(slot: .write)
                }
                if Conversations.available {
                    MSDivider()
                    MSRow(title: "Hội thoại", detail: "Mở cửa sổ Hội thoại từ bất kỳ app nào. Trong cửa sổ: giữ Space để nói, ⌘↩ để bắt đầu hoặc dừng nghe.") {
                        ShortcutField(slot: .conversation)
                    }
                }
            }
            MSSection(title: "Trợ năng") {
                MSRow(title: "Quyền Trợ năng",
                      detail: "Cài đặt hệ thống › Quyền riêng tư & Bảo mật › Trợ năng › bật MSTrans. Sau mỗi bản mới, nếu phím không chạy: xoá MSTrans khỏi danh sách (nút −) rồi bật lại.") {
                    if trusted {
                        MSChip(text: "Đã bật", tone: .fine)
                    } else {
                        Button("Mở cài đặt") {
                            ChatBox.askForTrust()
                            ChatBox.openAccessibilitySettings()
                        }
                        .buttonStyle(MSButtonStyle(kind: .primary))
                    }
                }
            }
            if LoginItem.available {
                MSSection(title: "Khởi động") {
                    MSRow(title: "Mở khi đăng nhập máy Mac", detail: loginNote.isEmpty ? nil : loginNote) {
                        Toggle("Mở khi đăng nhập", isOn: Binding(get: { launchAtLogin }, set: { on in
                            if let problem = LoginItem.set(on) { loginNote = problem }
                            launchAtLogin = LoginItem.enabled
                        }))
                        .labelsHidden()
                        .toggleStyle(.switch)
                    }
                }
            }
        }
    }

    // MARK: Quyền dùng

    private var access: some View {
        MSSection(title: "Chủ app cấp quyền") {
            MSRow(title: Access.shared.active ? "Được dùng" : "Chưa được dùng",
                  detail: Access.shared.active ? (Access.shared.email.isEmpty ? nil : Access.shared.email) : MacInfo.lockedMessage) {
                HStack(spacing: 8) {
                    MSChip(text: Access.shared.active ? "Đã duyệt" : "Bị khoá", tone: Access.shared.active ? .fine : .problem)
                    Button("Mở") { AppDelegate.shared?.showAccess() }
                        .buttonStyle(MSButtonStyle(kind: .secondary))
                }
            }
        }
    }

    // MARK: Pieces

    private func hint(_ text: String) -> some View {
        Text(text)
            .font(.system(size: 12))
            .foregroundColor(MS.muted)
            .fixedSize(horizontal: false, vertical: true)
    }
}

/// A shortcut as printed on a key.
struct KeyCap: View {
    let text: String

    var body: some View {
        Text(text)
            .font(.system(size: 13, weight: .semibold, design: .rounded))
            .foregroundColor(MS.ink)
            .padding(.horizontal, 9)
            .padding(.vertical, 4)
            .background(RoundedRectangle(cornerRadius: MS.radiusSM, style: .continuous).fill(MS.surface2))
            .overlay(RoundedRectangle(cornerRadius: MS.radiusSM, style: .continuous).strokeBorder(MS.line, lineWidth: 1))
    }
}

/// A shortcut with "Đổi": the next keys pressed become it. Esc leaves it as it was.
struct ShortcutField: View {
    let slot: HotKeys.Slot
    @State private var shortcut: Shortcut
    @State private var monitor: Any?
    @State private var note = ""
    /// Ends the recording going on in another row: one press is for one shortcut.
    @MainActor private static var stopOther: (() -> Void)?

    init(slot: HotKeys.Slot) {
        self.slot = slot
        _shortcut = State(initialValue: HotKeys.shared.shortcut(slot))
    }

    var body: some View {
        VStack(alignment: .trailing, spacing: 6) {
            HStack(spacing: 8) {
                KeyCap(text: monitor == nil ? shortcut.label : "Bấm phím mới…")
                Button(monitor == nil ? "Đổi" : "Thôi") { if monitor == nil { listen() } else { stop() } }
                    .buttonStyle(MSButtonStyle(kind: .secondary, height: 26))
                    .accessibilityLabel("Đổi phím \(slot.title)")
                if shortcut != slot.standard, monitor == nil {
                    Button("Mặc định") { choose(slot.standard) }.buttonStyle(MSButtonStyle(kind: .quiet, height: 26))
                }
            }
            if !note.isEmpty {
                Text(note).font(.system(size: 12)).foregroundColor(MS.danger).multilineTextAlignment(.trailing)
                    .frame(maxWidth: 260, alignment: .trailing)
            }
        }
        .onDisappear { stop() }
        // Closed, or another app in front: the shortcuts work again.
        .onReceive(NotificationCenter.default.publisher(for: NSWindow.willCloseNotification)) { _ in stop() }
        .onReceive(NotificationCenter.default.publisher(for: NSWindow.didResignKeyNotification)) { _ in stop() }
    }

    @MainActor private func listen() {
        note = ""
        Self.stopOther?()
        Self.stopOther = { stop() }
        HotKeys.shared.pause()
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            if event.keyCode == 53 { stop(); return nil } // Esc
            guard let pressed = Shortcut(keyCode: event.keyCode, flags: event.modifierFlags, characters: event.characters(byApplyingModifiers: [])) else {
                note = "Phím này không dùng được. Chọn một phím chữ hoặc số."
                return nil
            }
            if let problem = pressed.problem { note = problem; return nil }
            stop()
            choose(pressed)
            return nil
        }
    }

    @MainActor private func stop() {
        guard let monitor else { return }
        NSEvent.removeMonitor(monitor)
        self.monitor = nil
        Self.stopOther = nil
        HotKeys.shared.resume()
    }

    private func choose(_ new: Shortcut) {
        note = HotKeys.shared.change(slot, to: new) ?? ""
        shortcut = HotKeys.shared.shortcut(slot)
    }
}

/// Whether macOS lets MSTrans use the microphone (Hội thoại).
enum MicrophoneState: Equatable {
    case allowed, denied, notAsked

    static var current: MicrophoneState {
        switch AVCaptureDevice.authorizationStatus(for: .audio) {
        case .authorized: return .allowed
        case .notDetermined: return .notAsked
        default: return .denied
        }
    }

    var chip: String {
        switch self {
        case .allowed: return "Đã cho phép"
        case .denied: return "Bị chặn"
        case .notAsked: return "Chưa hỏi"
        }
    }

    var tone: MSTone {
        switch self {
        case .allowed: return .fine
        case .denied: return .problem
        case .notAsked: return .quiet
        }
    }

    var detail: String {
        switch self {
        case .allowed: return "Hội thoại nghe được mọi người trong phòng."
        case .denied: return "Cài đặt hệ thống › Quyền riêng tư & Bảo mật › Micro › bật MSTrans."
        case .notAsked: return "macOS hỏi lần đầu bạn bấm Nghe trong cửa sổ Hội thoại."
        }
    }
}

/// Báo cáo: what translating messages used, in rows and columns.
private struct UsageReportView: View {
    private struct Row: Identifiable {
        let id: String
        let cells: [String]
    }

    @State private var spans: [Row] = []
    @State private var modes: [Row] = []
    @State private var latest: [Row] = []
    private let refresh = Timer.publish(every: 2, on: .main, in: .common).autoconnect()

    var body: some View {
        VStack(alignment: .leading, spacing: 22) {
            MSSection(title: "Dịch tin nhắn") { table(["", "Số tin", "Token", "Ước tính"], spans) }
            if !modes.isEmpty {
                MSSection(title: "Tháng này, theo mô hình") { table(["Mô hình", "Số tin", "Token", "Ước tính"], modes) }
            }
            if !latest.isEmpty {
                MSSection(title: "Các lần dịch gần nhất") { table(["Lúc", "Mô hình", "Token", "Ước tính"], latest) }
            }
            Text("Tính theo giá OpenAI công bố, 1 USD = \(UsageReport.number(Int(MacMode.dongPerDollar))) đ. Chưa gồm Hội thoại. Chỉ đếm số, không lưu nội dung tin.")
                .font(.system(size: 12))
                .foregroundColor(MS.muted)
                .fixedSize(horizontal: false, vertical: true)
        }
        .onAppear(perform: load)
        .onReceive(refresh) { _ in load() }
    }

    private func table(_ header: [String], _ rows: [Row]) -> some View {
        VStack(spacing: 10) {
            line(header, head: true)
            ForEach(rows) { row in
                MSDivider()
                line(row.cells, head: false)
            }
        }
    }

    private func line(_ cells: [String], head: Bool) -> some View {
        HStack(spacing: 12) {
            ForEach(cells.indices, id: \.self) { index in
                Text(cells[index])
                    .font(.system(size: head ? 12 : 13, weight: head ? .semibold : .regular).monospacedDigit())
                    .foregroundColor(head ? MS.muted : MS.ink)
                    .lineLimit(1)
                    .frame(maxWidth: .infinity, alignment: index == 0 ? .leading : .trailing)
            }
        }
    }

    private func load() {
        func cells(_ name: String, _ line: UsageReport.Line) -> [String] {
            [name, UsageReport.number(line.messages), UsageReport.number(line.tokens), UsageReport.dong(line.dollars)]
        }
        spans = UsageReport.Span.allCases.map { Row(id: $0.title, cells: cells($0.title, UsageReport.total($0))) }
        modes = UsageReport.lines(.month).sorted { $0.value.dollars > $1.value.dollars }
            .map { Row(id: $0.key.rawValue, cells: cells($0.key.label, $0.value)) }
        let format = DateFormatter()
        format.dateFormat = "HH:mm dd/MM"
        latest = UsageReport.latest().enumerated().map { (index, entry) -> Row in
            let model: String = MacMode(rawValue: entry.mode)?.label ?? entry.mode
            var used: [String] = ["không rõ", "không rõ"]
            if let tokens = entry.tokens { used = [UsageReport.number(tokens), UsageReport.dong(entry.dollars)] }
            return Row(id: "\(index)", cells: [format.string(from: entry.date), model] + used)
        }
    }
}
