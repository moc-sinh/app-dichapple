import Foundation

/// "Mô hình dịch" for written messages: Windows 1.20.1's four, by the same names, the same reasoning and the same
/// prices. Hội thoại keeps the two models it shares with the iPhone (`spoken`).
enum MacMode: String, CaseIterable {
    case lunaXHigh = "gpt-6-luna"
    case lunaMax = "gpt-6-luna/max"
    case terra = "gpt-6.1-terra"
    case sol = "gpt-6.2-sol"

    static let storageKey = "macMode"
    static let dongPerDollar = 26_000.0

    var label: String {
        switch self {
        case .lunaXHigh: return "Luna XHigh"
        case .lunaMax: return "Luna Max"
        case .terra: return "Terra 6.1 Medium"
        case .sol: return "Sol 6.2 Medium"
        }
    }

    var engine: TranslationEngine {
        switch self {
        case .lunaXHigh: return TranslationEngine(model: "gpt-6-luna", effort: "xhigh")
        case .lunaMax: return TranslationEngine(model: "gpt-6-luna", effort: "max")
        case .terra: return TranslationEngine(model: "gpt-6.1-terra", effort: "medium")
        case .sol: return TranslationEngine(model: "gpt-6.2-sol", effort: "medium")
        }
    }

    /// The model Hội thoại translates the user's own words with, as before: Luna or Sol.
    var spoken: TranslationModel { engine.model == "gpt-6-luna" ? .luna : .sol }

    /// US dollars per million tokens: input, input read from OpenAI's cache, output (reasoning included).
    var price: (input: Double, cached: Double, output: Double) {
        switch self {
        case .lunaXHigh, .lunaMax: return (0.1, 0.01, 0.5)
        case .terra: return (1, 0.05, 5)
        case .sol: return (2, 0.1, 10)
        }
    }

    /// The mode chosen; from before 1.6.0, Luna stays Luna and Sol 6.1 becomes Sol 6.2, as on Windows.
    static func current(in defaults: UserDefaults = SharedStore.defaults) -> MacMode {
        if let saved = defaults.string(forKey: storageKey), let mode = MacMode(rawValue: saved) { return mode }
        return defaults.string(forKey: SharedStore.Key.model) == TranslationModel.luna.rawValue ? .lunaXHigh : .sol
    }

    static func choose(_ mode: MacMode, in defaults: UserDefaults = SharedStore.defaults) {
        defaults.set(mode.rawValue, forKey: storageKey)
        defaults.set(mode.spoken.rawValue, forKey: SharedStore.Key.model)
    }

    func dollars(_ usage: TokenUsage) -> Double {
        let fresh = max(0, usage.input - usage.cachedInput)
        return (Double(fresh) * price.input + Double(usage.cachedInput) * price.cached + Double(usage.output) * price.output) / 1_000_000
    }

    /// "Sol 6.2 Medium · 1.234 token · ước tính 45,6 đ"; only the name when OpenAI did not say what was used.
    func costText(_ usage: TokenUsage?) -> String {
        guard let usage else { return label }
        let format = NumberFormatter()
        format.numberStyle = .decimal
        format.groupingSeparator = "."
        format.decimalSeparator = ","
        format.usesGroupingSeparator = true
        format.maximumFractionDigits = 0
        let tokens = format.string(from: NSNumber(value: usage.input + usage.output)) ?? "\(usage.input + usage.output)"
        format.minimumFractionDigits = 1
        format.maximumFractionDigits = 1
        let dong = format.string(from: NSNumber(value: dollars(usage) * Self.dongPerDollar)) ?? "?"
        return "\(label) · \(tokens) token · ước tính \(dong) đ"
    }
}
