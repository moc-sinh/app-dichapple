import Foundation

/// Tells when an amount in a message is not in its translation, or the other way round (Windows' `MeaningCheck`,
/// the same rules): a wrong price or quantity is the mistake that costs the most and is the easiest to miss.
enum NumberCheck {
    struct Amount: Equatable {
        let value: Decimal
        /// As written, with its unit: "5万", "2.500".
        let text: String
    }

    // A number after a Latin letter is a code (CRSU6124767, A4), not an amount; after a Chinese character it is an
    // amount (订500台). Chinese units sit right against the next character, so they need no word boundary.
    private static let number = try! NSRegularExpression(
        pattern: #"(?<![A-Za-z\u00C0-\u024F\u1E00-\u1EFF\d.,])(\d{1,3}(?:[.,\u00A0 ]\d{3})+(?!\d)|\d+(?:[.,]\d+)?)(?:\s*(?:(k|nghìn|ngàn|thousand|tr|triệu|củ|million|tỷ|tỉ|billion|bn)\b|(万|萬|亿|億|千(?![克米瓦]))))?"#,
        options: [.caseInsensitive])
    private static let thousands = try! NSRegularExpression(pattern: #"^\d{1,3}(?:[.,\u00A0 ]\d{3})+$"#)

    private static let units: [String: Decimal] = [
        "k": 1_000, "nghìn": 1_000, "ngàn": 1_000, "thousand": 1_000, "千": 1_000,
        "万": 10_000, "萬": 10_000,
        "tr": 1_000_000, "triệu": 1_000_000, "củ": 1_000_000, "million": 1_000_000,
        "亿": 100_000_000, "億": 100_000_000,
        "tỷ": 1_000_000_000, "tỉ": 1_000_000_000, "billion": 1_000_000_000, "bn": 1_000_000_000,
    ]

    /// `annotations`: false leaves out a number right after a bracket, which a translation adds to explain a unit: 20 cân (10 kg).
    static func amounts(_ message: String, annotations: Bool = true) -> [Amount] {
        let text = plainDigits(message.precomposedStringWithCanonicalMapping)
        let whole = text as NSString
        return number.matches(in: text, range: NSRange(location: 0, length: whole.length)).compactMap { match in
            if !annotations, match.range.location > 0, "(（".contains(whole.substring(with: NSRange(location: match.range.location - 1, length: 1))) {
                return nil
            }
            let digits = whole.substring(with: match.range(at: 1))
            let grouped = thousands.firstMatch(in: digits, range: NSRange(location: 0, length: (digits as NSString).length)) != nil
            let plain = grouped ? digits.filter(\.isNumber) : digits.replacingOccurrences(of: ",", with: ".")
            guard let value = Decimal(string: plain, locale: Locale(identifier: "en_US_POSIX")) else { return nil }
            let unitRange = [match.range(at: 2), match.range(at: 3)].first { $0.location != NSNotFound }
            let unit = unitRange.map { whole.substring(with: $0).lowercased() } ?? ""
            let amount = value * (units[unit] ?? 1)
            // Small bare numbers are often written as words ("2 người", "hai người").
            guard amount > 10 || !unit.isEmpty else { return nil }
            return Amount(value: amount, text: whole.substring(with: match.range).trimmingCharacters(in: .whitespaces))
        }
    }

    /// "⚠ Kiểm tra lại số: …", or nil when every amount is on both sides.
    static func warning(source: String, translation: String) -> String? {
        var left = amounts(translation, annotations: false)
        var missing: [String] = []
        for amount in amounts(source) {
            if let index = left.firstIndex(where: { $0.value == amount.value }) {
                left.remove(at: index)
            } else {
                missing.append(amount.text)
            }
        }
        var parts: [String] = []
        if !missing.isEmpty { parts.append("tin gốc có " + list(missing) + " nhưng bản dịch không có") }
        if !left.isEmpty { parts.append("bản dịch có thêm " + list(left.map(\.text))) }
        return parts.isEmpty ? nil : "Kiểm tra lại số: " + parts.joined(separator: "; ") + "."
    }

    /// At most five, each once, in the order written.
    private static func list(_ texts: [String]) -> String {
        var seen: [String] = []
        for text in texts where !seen.contains(text) { seen.append(text) }
        return seen.prefix(5).joined(separator: ", ")
    }

    /// Thai, Lao and Khmer digits (๒๐๐) and full-width ones (２００) as ordinary digits, one for one.
    private static func plainDigits(_ text: String) -> String {
        var plain = String.UnicodeScalarView()
        for scalar in text.unicodeScalars {
            if scalar.properties.generalCategory == .decimalNumber, let digit = Character(scalar).wholeNumberValue,
               let ascii = Unicode.Scalar(48 + UInt32(digit)) {
                plain.append(ascii)
            } else {
                plain.append(scalar)
            }
        }
        return String(plain)
    }
}
