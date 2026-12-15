import SwiftUI
import Security
import LocalAuthentication
import CryptoKit

// App-only access group. Nothing in the keyboard target reads a saved password.
private enum PasswordVault {
    static func query(_ email: String) -> [String: Any] {
        let account = SHA256.hash(data: Data(email.utf8)).map { String(format: "%02x", $0) }.joined()
        return [kSecClass as String: kSecClassGenericPassword,
                kSecAttrService as String: "vn.mocsinh.mstrans.passwords.v1",
                kSecAttrAccount as String: account, kSecAttrSynchronizable as String: false]
    }

    static func save(_ password: String, email: String, context: LAContext) -> Bool {
        guard let acl = SecAccessControlCreateWithFlags(nil, kSecAttrAccessibleWhenPasscodeSetThisDeviceOnly,
                                                        .userPresence, nil) else { return false }
        var q = query(email)
        q[kSecUseAuthenticationContext as String] = context
        let data = Data(password.utf8)
        var add = q
        add[kSecAttrAccessControl as String] = acl
        add[kSecValueData as String] = data
        let status = SecItemAdd(add as CFDictionary, nil)
        if status == errSecDuplicateItem {
            return SecItemUpdate(q as CFDictionary, [kSecValueData as String: data] as CFDictionary) == errSecSuccess
        }
        return status == errSecSuccess
    }

    static func read(_ email: String, context: LAContext) -> String? {
        var q = query(email)
        q[kSecUseAuthenticationContext as String] = context
        q[kSecReturnData as String] = true
        var result: CFTypeRef?
        guard SecItemCopyMatching(q as CFDictionary, &result) == errSecSuccess, let data = result as? Data else { return nil }
        return String(data: data, encoding: .utf8)
    }

    static func remove(_ email: String) -> Bool {
        let result = SecItemDelete(query(email) as CFDictionary)
        return result == errSecSuccess || result == errSecItemNotFound
    }
}

struct AccountsView: View {
    @Environment(\.scenePhase) private var phase
    @State private var emails = SharedStore.savedEmails
    @State private var address = ""
    @State private var password = ""
    @State private var revealed: String?
    @State private var current: String?
    @State private var deleting: String?
    @State private var note: String?
    @State private var busy = false

    var body: some View {
        Form {
            Section {
                TextField("Địa chỉ Gmail", text: $address)
                    .keyboardType(.emailAddress).textInputAutocapitalization(.never).autocorrectionDisabled()
                SecureField("Mật khẩu (không bắt buộc)", text: $password)
                    .textInputAutocapitalization(.never).autocorrectionDisabled()
                Button("Lưu trên iPhone này", action: save)
                if let note { Text(note).font(.footnote).foregroundStyle(.secondary) }
            } footer: {
                Text("Bàn phím chỉ gợi ý địa chỉ. Để trống nếu muốn giữ mật khẩu cũ. Mật khẩu trong MSTrans không đồng bộ iCloud và không tự điền vào ô bảo mật.")
            }
            ForEach(emails, id: \.self) { email in
                Section {
                    Button(email) { address = email; password = "" }
                    if current == email, let revealed, phase == .active {
                        Text(revealed).font(.body.monospaced()).privacySensitive()
                        Button("Ẩn mật khẩu") { hide() }
                    } else {
                        Button("Xem mật khẩu") {
                            authenticate { context in
                                guard let value = PasswordVault.read(email, context: context) else {
                                    note = "Chưa có mật khẩu hoặc iPhone không mở được."
                                    return
                                }
                                current = email
                                revealed = value
                            }
                        }
                    }
                    Button("Xóa khỏi máy", role: .destructive) { deleting = email }
                }
            }
        }
        .disabled(busy)
        .navigationTitle("Gmail và mật khẩu")
        .navigationBarTitleDisplayMode(.inline)
        .confirmationDialog("Xóa địa chỉ và mật khẩu khỏi MSTrans?", isPresented: Binding(
            get: { deleting != nil }, set: { if !$0 { deleting = nil } }
        ), presenting: deleting) { email in
            Button("Xóa", role: .destructive) {
                hide()
                if PasswordVault.remove(email) { update(emails.filter { $0 != email }) }
                else { note = "Không xóa được mật khẩu." }
            }
        }
        .onChange(of: phase) { _, value in
            if value != .active { hide() }
            if value == .background { password = "" }
        }
        .onDisappear { hide(); password = "" }
        .task(id: current) {
            guard current != nil else { return }
            try? await Task.sleep(for: .seconds(15))
            if !Task.isCancelled { hide() }
        }
    }

    private func hide() { current = nil; revealed = nil }

    private func authenticate(_ action: @escaping (LAContext) -> Void) {
        hide()
        note = nil
        busy = true
        Task { @MainActor in
            defer { busy = false }
            let context = LAContext()
            do {
                if try await context.evaluatePolicy(.deviceOwnerAuthentication,
                    localizedReason: "Mở kho mật khẩu trên iPhone này"), Access.shared.active {
                    action(context)
                }
            } catch { note = "Chưa xác thực. Cần bật mật mã iPhone để lưu và xem mật khẩu." }
            context.invalidate()
        }
    }

    private func update(_ list: [String]) {
        if SharedStore.writeSecret(list.joined(separator: "\n"), for: "emailSuggestions") {
            emails = list
            address = ""
            password = ""
            note = "Đã cập nhật trên iPhone này."
        } else { note = "Không lưu được địa chỉ trên iPhone." }
    }

    private func save() {
        let email = address.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        guard email.count <= 254, email.range(of: #"^[^\s@]+@[^\s@]+\.[^\s@]+$"#, options: .regularExpression) != nil else {
            note = "Kiểm tra lại địa chỉ email."
            return
        }
        let list = [email] + emails.filter { $0 != email }
        hide()
        guard !password.isEmpty else { return update(list) }
        authenticate { context in
            guard !password.isEmpty, PasswordVault.save(password, email: email, context: context) else {
                note = "Chưa lưu được mật khẩu."
                return
            }
            update(list)
        }
    }
}
