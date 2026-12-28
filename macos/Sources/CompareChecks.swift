import Foundation

/// So sánh, with a stand-in for OpenAI: which requests are made, and what is shown when one fails.
@MainActor
enum MacCompareChecks {
    private final class Sent {
        var modes: [MacMode] = []
        var texts: [String] = []
        var failing: Set<MacMode> = []
    }

    static func run() async -> [(Bool, String)] {
        var results: [(Bool, String)] = []
        let sent = Sent()
        let model = TranslatorModel(send: { request, mode, _ in
            await MainActor.run { sent.modes.append(mode); sent.texts.append(request.text) }
            if await MainActor.run(body: { sent.failing.contains(mode) }) { throw TranslateError.busy }
            return Translation(text: "[\(mode.label)] 2500", meaning: nil, note: nil, language: request.target,
                               usage: TokenUsage(input: 100, cachedInput: 0, output: 10))
        })
        // The chat remembered and the cache are the user's: put back as they were.
        let defaults = SharedStore.defaults
        let before = defaults.dictionaryRepresentation()
        defer {
            for key in defaults.dictionaryRepresentation().keys where before[key] == nil { defaults.removeObject(forKey: key) }
            for (key, value) in before where !(value as AnyObject).isEqual(defaults.object(forKey: key)) { defaults.set(value, forKey: key) }
        }
        let chosen = MacMode.current()
        let other = MacMode.allCases.first { $0 != chosen } ?? .terra
        let third = MacMode.allCases.first { $0 != chosen && $0 != other } ?? .lunaMax
        model.outgoing = true
        model.targetCode = "en"
        model.source = "Giá 2.500 USD một tấn"
        model.run()
        await settle(model)
        results.append((sent.modes == [chosen] && model.shown == chosen && model.result.contains(chosen.label), "compare: the model chosen first"))
        results.append((model.warning == nil && model.status == chosen.label, "compare: whose it is, no warning when the amount is there"))
        model.compare(other)
        await settle(model)
        results.append((sent.modes == [chosen, other] && Set(sent.texts).count == 1 && model.shown == other, "compare: the same words to another model"))
        model.compare(chosen)
        await settle(model)
        results.append((sent.modes.count == 2 && model.result.contains(chosen.label) && model.status == chosen.label,
                        "compare: seen again without a request"))
        sent.failing = [third]
        model.compare(third)
        await settle(model)
        results.append((model.shown == chosen && model.result.contains(chosen.label) && !model.error.isEmpty && model.versions[third] == nil,
                        "compare: one that fails leaves the translation shown"))
        results.append((MacMode.current() == chosen, "compare: the model in Cài đặt is not changed"))
        model.source = "Tin khác"
        model.run()
        await settle(model)
        results.append((model.versions.count == 1 && sent.modes.last == chosen, "compare: a new message starts anew"))
        // Dán và dịch: what it pastes is translated at once, and its own change of the box does not stop it.
        model.paste("Giá 3.000 USD một tấn")
        model.edited()
        let started = model.busy
        await settle(model)
        results.append((started && sent.texts.last == "Giá 3.000 USD một tấn" && !model.result.isEmpty, "paste: translated at once"))
        model.source += " nhé"
        model.edited()
        results.append((model.result.isEmpty && !model.busy, "paste: words changed by hand clear the translation"))
        let count = sent.modes.count
        model.paste("  ")
        results.append((sent.modes.count == count && !model.error.isEmpty, "paste: nothing copied, nothing sent"))
        return results
    }

    private static func settle(_ model: TranslatorModel) async {
        for _ in 0..<200 {
            if !model.busy { return }
            try? await Task.sleep(nanoseconds: 10_000_000)
        }
    }
}
