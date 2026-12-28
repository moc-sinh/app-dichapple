import Foundation

/// Báo cáo: what translating messages used, by day and by model. Counts only: no words, nobody's name. (Hội thoại shows
/// its own cost while it runs.)
enum UsageReport {
    struct Line: Codable, Equatable {
        var messages = 0
        var tokens = 0
        /// At the price of the day.
        var dollars = 0.0

        static func + (a: Line, b: Line) -> Line {
            Line(messages: a.messages + b.messages, tokens: a.tokens + b.tokens, dollars: a.dollars + b.dollars)
        }
    }

    enum Span: CaseIterable {
        case today, week, month

        var title: String {
            switch self {
            case .today: return "Hôm nay"
            case .week: return "7 ngày qua"
            case .month: return "Tháng này"
            }
        }
    }

    /// One translation, for the list of the latest.
    struct Entry: Codable, Equatable {
        let date: Date
        let mode: String
        /// Nil: OpenAI did not say.
        let tokens: Int?
        let dollars: Double
    }

    static let key = "macUsageReport"
    static let latestKey = "macUsageLatest"
    static let latestShown = 12
    /// Days kept: the report looks back a month at most.
    private static let kept = 62

    /// One translation answered. Without `usage` OpenAI did not say what it used: only counted.
    static func add(_ mode: MacMode, _ usage: TokenUsage?, at date: Date = Date(), in defaults: UserDefaults = SharedStore.defaults) {
        var days = load(defaults)
        let one = Line(messages: 1, tokens: usage.map { $0.input + $0.output } ?? 0, dollars: usage.map(mode.dollars) ?? 0)
        var today = days[day(date)] ?? [:]
        today[mode.rawValue] = (today[mode.rawValue] ?? Line()) + one
        days[day(date)] = today
        while days.count > kept, let oldest = days.keys.min() { days[oldest] = nil }
        if let data = try? JSONEncoder().encode(days) { defaults.set(data, forKey: key) }
        let entry = Entry(date: date, mode: mode.rawValue, tokens: usage.map { $0.input + $0.output }, dollars: one.dollars)
        if let data = try? JSONEncoder().encode(Array(([entry] + latest(in: defaults)).prefix(latestShown))) { defaults.set(data, forKey: latestKey) }
    }

    /// The latest translations, newest first.
    static func latest(in defaults: UserDefaults = SharedStore.defaults) -> [Entry] {
        defaults.data(forKey: latestKey).flatMap { try? JSONDecoder().decode([Entry].self, from: $0) } ?? []
    }

    /// What each model used in `span`; a model not used is not there.
    static func lines(_ span: Span, at now: Date = Date(), in defaults: UserDefaults = SharedStore.defaults) -> [MacMode: Line] {
        let last = day(now)
        let first: String
        switch span {
        case .today: first = last
        case .week: first = day(Calendar(identifier: .gregorian).date(byAdding: .day, value: -6, to: now) ?? now)
        case .month: first = String(last.prefix(8)) + "01"
        }
        var sums: [MacMode: Line] = [:]
        for (day, modes) in load(defaults) where day >= first && day <= last {
            for (name, line) in modes {
                if let mode = MacMode(rawValue: name) { sums[mode] = (sums[mode] ?? Line()) + line }
            }
        }
        return sums
    }

    static func total(_ span: Span, at now: Date = Date(), in defaults: UserDefaults = SharedStore.defaults) -> Line {
        lines(span, at: now, in: defaults).values.reduce(Line(), +)
    }

    /// "1.234"
    static func number(_ value: Int) -> String { text(Double(value), decimals: 0) }

    /// "191 đ", with one decimal under ten đồng.
    static func dong(_ dollars: Double) -> String {
        let value = dollars * MacMode.dongPerDollar
        return text(value, decimals: value > 0 && value < 10 ? 1 : 0) + " đ"
    }

    private static func text(_ value: Double, decimals: Int) -> String {
        let format = NumberFormatter()
        format.numberStyle = .decimal
        format.groupingSeparator = "."
        format.decimalSeparator = ","
        format.usesGroupingSeparator = true
        format.minimumFractionDigits = decimals
        format.maximumFractionDigits = decimals
        return format.string(from: NSNumber(value: value)) ?? "\(value)"
    }

    private static func load(_ defaults: UserDefaults) -> [String: [String: Line]] {
        defaults.data(forKey: key).flatMap { try? JSONDecoder().decode([String: [String: Line]].self, from: $0) } ?? [:]
    }

    private static func day(_ date: Date) -> String {
        let format = DateFormatter()
        format.calendar = Calendar(identifier: .gregorian)
        format.locale = Locale(identifier: "en_US_POSIX")
        format.dateFormat = "yyyy-MM-dd"
        return format.string(from: date)
    }
}
