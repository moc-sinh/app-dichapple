import Foundation

/// Exercises the exact file operations used by MeetingStore, without touching any real meeting.
enum MacMeetingChecks {
    static func run() -> [(Bool, String)] {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("mstrans-meeting-check-" + UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        var meeting = Meeting()
        meeting.topic = "Báo giá thử"
        meeting.lines = [.init(at: Date(), mine: false, language: "zh", text: "价格十二美元", translation: "Giá 12 đô", target: "vi", speaker: "2")]
        var checks: [(Bool, String)] = []
        do {
            try MeetingStore.write(meeting, to: folder)
            let read = try MeetingStore.read(from: folder)
            checks.append((read.count == 1 && read[0] == meeting, "meeting: atomic bilingual JSON roundtrip"))
            try MeetingStore.remove(meeting, from: folder)
            checks.append((try MeetingStore.read(from: folder).isEmpty, "meeting: delete persists"))
            let blocked = folder.appendingPathComponent("file-instead-of-folder")
            try Data("keep".utf8).write(to: blocked)
            do { try MeetingStore.write(meeting, to: blocked); checks.append((false, "meeting: write failure is observable")) }
            catch { checks.append((true, "meeting: write failure is observable")) }
            do { _ = try MeetingStore.read(from: blocked); checks.append((false, "meeting: directory failure is observable")) }
            catch { checks.append((true, "meeting: directory failure is observable")) }
        } catch { checks.append((false, "meeting: isolated file fixture")) }
        return checks
    }
}
