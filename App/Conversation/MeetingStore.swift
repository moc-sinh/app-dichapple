import Foundation

/// One meeting or conversation of the Hội thoại tab, as it is kept on the phone.
struct Meeting: Codable, Identifiable, Equatable {
    struct Line: Codable, Equatable {
        var at: Date
        /// Said by the user (with the Tôi nói button).
        var mine: Bool
        /// What was spoken in ("vi", "zh"…).
        var language: String
        var text: String
        var translation: String
        /// What it was translated into.
        var target: String
        /// Who said it, as Soniox tells the room's speakers apart ("1", "2"…); nil when not told.
        var speaker: String? = nil

        /// "Tôi", or who spoke which language ("Người 2 · Tiếng Trung").
        var who: String {
            if mine { return "Tôi" }
            let language = Meeting.languageName(self.language)
            guard let speaker, !speaker.isEmpty else { return language }
            return "Người \(speaker) · \(language)"
        }
    }

    var id = UUID()
    var started = Date()
    var lines: [Line] = []
    var summary: String?
    /// What it was about, as the user wrote it (Chủ đề cuộc họp); nil when not told.
    var topic: String?
    /// What it cost with OpenAI, estimated (meetings saved before 1.8.0 have none).
    var cost: CostMeter?
    /// The names the user gave the people Soniox told apart, by their number ("2": "Anh Vương").
    /// Two numbers with one name are one person (heard again after a pause under a new number).
    var speakerNames: [String: String]?

    /// The name given to a speaker's number, or nil.
    func name(ofSpeaker number: String?) -> String? {
        guard let number, let name = speakerNames?[number], !name.isEmpty else { return nil }
        return name
    }

    /// "Tôi", or who spoke which language ("Anh Vương · Tiếng Trung", "Người 2 · Tiếng Trung").
    func who(_ line: Line) -> String {
        guard !line.mine, let name = name(ofSpeaker: line.speaker) else { return line.who }
        return "\(name) · \(Meeting.languageName(line.language))"
    }

    /// A name as it is kept: one line, no characters that would break the tags GPT is given, short.
    static func cleanName(_ name: String) -> String {
        let plain = name.unicodeScalars.filter { !CharacterSet.newlines.contains($0) && !"<>\"&:→".unicodeScalars.contains($0) }
        return String(String(String.UnicodeScalarView(plain)).trimmingCharacters(in: .whitespaces).prefix(24))
    }

    var ended: Date { lines.last?.at ?? started }

    var title: String {
        Self.dateFormatter.string(from: started)
    }

    /// "32 phút", "1 giờ 5 phút".
    var length: String {
        let minutes = max(1, Int(ended.timeIntervalSince(started) / 60))
        return minutes < 60 ? "\(minutes) phút" : "\(minutes / 60) giờ \(minutes % 60) phút"
    }

    /// The minutes as text: each sentence, who spoke which language, and its translation.
    var transcript: String {
        var text = "Cuộc họp \(title) (\(length))\n"
        if let topic, !topic.isEmpty { text += "Chủ đề: \(topic)\n" }
        for line in lines {
            text += "\n[\(Self.timeFormatter.string(from: line.at))] \(who(line)): \(line.text)\n"
            if !line.translation.isEmpty { text += "  → \(line.translation)\n" }
        }
        if let summary, !summary.isEmpty { text += "\nTÓM TẮT\n\(summary)\n" }
        return text
    }

    static func languageName(_ code: String) -> String {
        if code == Language.vietnamese.code { return Language.vietnamese.label }
        if let known = Language.named(code) { return known.label }
        return Locale(identifier: "vi").localizedString(forLanguageCode: code)?.capitalized ?? code
    }

    static let dateFormatter: DateFormatter = {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "vi_VN")
        formatter.dateFormat = "dd/MM/yyyy HH:mm"
        return formatter
    }()

    static let timeFormatter: DateFormatter = {
        let formatter = DateFormatter()
        formatter.dateFormat = "HH:mm:ss"
        return formatter
    }()
}

/// Meetings are files in the app's own Documents folder (not the App Group: the keyboard never
/// needs them), one JSON file each, written as the meeting goes so an app closed by iOS loses
/// nothing.
enum MeetingStore {
    private static var folder: URL? {
        #if os(macOS)
        // The Mac: MSTrans's own folder (its Documents would make macOS ask about the user's files).
        guard let support = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first else { return nil }
        let folder = support.appendingPathComponent("MSTrans/Meetings", isDirectory: true)
        #else
        guard let documents = FileManager.default.urls(for: .documentDirectory, in: .userDomainMask).first else { return nil }
        let folder = documents.appendingPathComponent("Meetings", isDirectory: true)
        #endif
        return folder
    }

    private static let queue = DispatchQueue(label: "MSTrans.meetings", qos: .utility)
    static func flush() { queue.sync { } }
    static let failureNotification = Notification.Name("MSTransMeetingStorageFailed")

    private static func failed() {
        DispatchQueue.main.async {
            NotificationCenter.default.post(name: failureNotification, object: nil, userInfo: ["message":
                "Không lưu hoặc cập nhật được biên bản trên máy. Hãy chép hoặc xuất tệp để giữ nội dung, rồi kiểm tra dung lượng và quyền ghi thư mục."])
        }
    }

    static func write(_ meeting: Meeting, to directory: URL) throws {
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let data = try JSONEncoder().encode(meeting)
        try data.write(to: directory.appendingPathComponent("\(meeting.id.uuidString).json"), options: .atomic)
    }

    static func read(from directory: URL) throws -> [Meeting] {
        guard FileManager.default.fileExists(atPath: directory.path) else { return [] }
        let files = try FileManager.default.contentsOfDirectory(at: directory, includingPropertiesForKeys: nil)
        return files.filter { $0.pathExtension == "json" }
            .compactMap { try? JSONDecoder().decode(Meeting.self, from: Data(contentsOf: $0)) }
            .sorted { $0.started > $1.started }
    }

    static func remove(_ meeting: Meeting, from directory: URL) throws {
        let url = directory.appendingPathComponent("\(meeting.id.uuidString).json")
        if FileManager.default.fileExists(atPath: url.path) { try FileManager.default.removeItem(at: url) }
    }

    @discardableResult
    static func writeExisting(_ meeting: Meeting, to directory: URL, replacing expected: Meeting? = nil) throws -> Bool {
        let url = directory.appendingPathComponent("\(meeting.id.uuidString).json")
        guard FileManager.default.fileExists(atPath: url.path) else { return false }
        if let expected {
            let current = try JSONDecoder().decode(Meeting.self, from: Data(contentsOf: url))
            guard current == expected else { return false }
        }
        try write(meeting, to: directory)
        return true
    }

    /// A late summary must never recreate a meeting the user has deleted from this queue.
    static func saveExisting(_ meeting: Meeting, replacing expected: Meeting) {
        queue.async {
            guard let folder else { return failed() }
            guard !Access.shared.configured || Access.shared.active else { return }
            do { try writeExisting(meeting, to: folder, replacing: expected) } catch { failed() }
        }
    }

    /// Written off the main thread, in order.
    static func save(_ meeting: Meeting) {
        guard !meeting.lines.isEmpty else { return }
        queue.async {
            guard let folder else { return failed() }
            do { try write(meeting, to: folder) } catch { failed() }
        }
    }

    /// Newest first.
    static func all() -> [Meeting] {
        queue.sync {
            guard let folder else { failed(); return [] }
            do { return try read(from: folder) } catch { failed(); return [] }
        }
    }

    static func delete(_ meeting: Meeting) {
        queue.async {
            guard let folder else { return failed() }
            do { try remove(meeting, from: folder) } catch { failed() }
        }
    }
}
