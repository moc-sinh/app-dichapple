import CryptoKit
import Foundation
import Security

/// The keys (OpenAI, Soniox, Google) and this Mac's access secret, encrypted in the app's preferences with one
/// master key kept in the login Keychain, as Chrome and Electron keep theirs. One Keychain item, not one for each key:
/// MSTrans has no Developer ID, so macOS may ask for the Mac's password once after each new version, and only once.
///
/// Never loses a key: a plain one is taken out only after its encrypted copy was read back, and while the master key
/// cannot be read (`locked`) nothing is written over what is stored.
final class MacVault: SecretVault {
    enum MasterKey {
        case key(SymmetricKey)
        /// None was ever made (or the Keychain was reset).
        case missing
        /// It is there, but macOS or the user did not let MSTrans read it.
        case denied
    }

    static let shared = MacVault(master: KeychainMasterKey.read(create:))

    /// Reads the master key; with `create`, makes it when there is none.
    private let master: (_ create: Bool) -> MasterKey
    private let lock = NSRecursiveLock()
    private var known: SymmetricKey?
    private var refused = false

    init(master: @escaping (_ create: Bool) -> MasterKey) { self.master = master }

    static func sealedName(_ name: String) -> String { name + ".sealed" }

    /// Something stored cannot be read now: not the same as having no key.
    var locked: Bool { lock.withLock { refused } }

    /// Asks macOS again (after "Từ chối").
    func retry() { lock.withLock { refused = false; known = nil } }

    func read(_ name: String, from store: UserDefaults) -> String? {
        lock.withLock {
            if let sealed = store.data(forKey: Self.sealedName(name)) {
                guard let key = masterKey(create: false) else { return nil }
                return Self.open(sealed, with: key)
            }
            // From before 1.6.0: encrypted the first time it is read.
            guard let plain = store.string(forKey: name) else { return nil }
            if !plain.isEmpty { _ = write(plain, for: name, in: store) }
            return plain
        }
    }

    @discardableResult
    func write(_ value: String?, for name: String, in store: UserDefaults) -> Bool {
        lock.withLock {
            guard let value, !value.isEmpty else {
                store.removeObject(forKey: Self.sealedName(name))
                store.removeObject(forKey: name)
                return true
            }
            guard let key = masterKey(create: true), let sealed = Self.seal(value, with: key), Self.open(sealed, with: key) == value else {
                // Cannot be encrypted now. An encrypted one already there stays as it is; a plain one stays plain.
                if store.object(forKey: Self.sealedName(name)) == nil, store.string(forKey: name) != value { store.set(value, forKey: name) }
                return false
            }
            store.set(sealed, forKey: Self.sealedName(name))
            store.removeObject(forKey: name)
            return true
        }
    }

    private func masterKey(create: Bool) -> SymmetricKey? {
        if let known { return known }
        // Asked once: macOS would otherwise show its question again at every key read.
        guard !refused else { return nil }
        switch master(create) {
        case .key(let key):
            known = key
            return key
        case .missing:
            return nil
        case .denied:
            refused = true
            return nil
        }
    }

    private static func seal(_ value: String, with key: SymmetricKey) -> Data? {
        try? AES.GCM.seal(Data(value.utf8), using: key).combined
    }

    private static func open(_ sealed: Data, with key: SymmetricKey) -> String? {
        guard let box = try? AES.GCM.SealedBox(combined: sealed), let data = try? AES.GCM.open(box, using: key) else { return nil }
        return String(data: data, encoding: .utf8)
    }
}

/// The master key: 256 random bits in the login Keychain, on this Mac only.
enum KeychainMasterKey {
    static let service = "MSTrans"
    static let account = "MSTrans Safe Storage"

    static func read(create: Bool) -> MacVault.MasterKey { read(service: service, account: account, create: create) }

    static func read(service: String, account: String, create: Bool) -> MacVault.MasterKey {
        var query = item(service, account)
        query[kSecReturnData as String] = true
        var result: CFTypeRef?
        let status = SecItemCopyMatching(query as CFDictionary, &result)
        if status == errSecSuccess, let data = result as? Data, data.count == 32 { return .key(SymmetricKey(data: data)) }
        guard status == errSecItemNotFound else { return .denied }
        guard create else { return .missing }
        let key = SymmetricKey(size: .bits256)
        var new = item(service, account)
        new[kSecValueData as String] = key.withUnsafeBytes { Data($0) }
        new[kSecAttrLabel as String] = account
        return SecItemAdd(new as CFDictionary, nil) == errSecSuccess ? .key(key) : .denied
    }

    static func remove(service: String, account: String) { SecItemDelete(item(service, account) as CFDictionary) }

    private static func item(_ service: String, _ account: String) -> [String: Any] {
        [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: account]
    }
}
