import Foundation

/// The languages a written message can be translated into on the Mac: the iPhone's 16 and the rest of Windows' list.
/// Hội thoại keeps the iPhone's (its speech services were chosen for those).
extension Language {
    static let forText: [Language] = all + [
        Language(code: "bn", label: "বাংলা", name: "tiếng Bengali", englishName: "Bengali"),
        Language(code: "bg", label: "Български", name: "tiếng Bulgaria", englishName: "Bulgarian"),
        Language(code: "hr", label: "Hrvatski", name: "tiếng Croatia", englishName: "Croatian"),
        Language(code: "cs", label: "Čeština", name: "tiếng Séc", englishName: "Czech"),
        Language(code: "da", label: "Dansk", name: "tiếng Đan Mạch", englishName: "Danish"),
        Language(code: "nl", label: "Nederlands", name: "tiếng Hà Lan", englishName: "Dutch"),
        Language(code: "et", label: "Eesti", name: "tiếng Estonia", englishName: "Estonian"),
        Language(code: "fi", label: "Suomi", name: "tiếng Phần Lan", englishName: "Finnish"),
        Language(code: "el", label: "Ελληνικά", name: "tiếng Hy Lạp", englishName: "Greek"),
        Language(code: "gu", label: "ગુજરાતી", name: "tiếng Gujarati", englishName: "Gujarati"),
        Language(code: "he", label: "עברית", name: "tiếng Do Thái", englishName: "Hebrew"),
        Language(code: "hu", label: "Magyar", name: "tiếng Hungary", englishName: "Hungarian"),
        Language(code: "it", label: "Italiano", name: "tiếng Ý", englishName: "Italian"),
        Language(code: "kn", label: "ಕನ್ನಡ", name: "tiếng Kannada", englishName: "Kannada"),
        Language(code: "lt", label: "Lietuvių", name: "tiếng Litva", englishName: "Lithuanian"),
        Language(code: "lv", label: "Latviešu", name: "tiếng Latvia", englishName: "Latvian"),
        Language(code: "ml", label: "മലയാളം", name: "tiếng Malayalam", englishName: "Malayalam"),
        Language(code: "mr", label: "मराठी", name: "tiếng Marathi", englishName: "Marathi"),
        Language(code: "no", label: "Norsk", name: "tiếng Na Uy", englishName: "Norwegian (Bokmål)"),
        Language(code: "fa", label: "فارسی", name: "tiếng Ba Tư", englishName: "Persian"),
        Language(code: "pl", label: "Polski", name: "tiếng Ba Lan", englishName: "Polish"),
        Language(code: "pt-BR", label: "Português (Brasil)", name: "tiếng Bồ Đào Nha (Brazil)", englishName: "Brazilian Portuguese"),
        Language(code: "pt-PT", label: "Português (Portugal)", name: "tiếng Bồ Đào Nha (Bồ Đào Nha)", englishName: "European Portuguese"),
        Language(code: "ro", label: "Română", name: "tiếng Romania", englishName: "Romanian"),
        Language(code: "sr", label: "Српски", name: "tiếng Serbia", englishName: "Serbian"),
        Language(code: "sk", label: "Slovenčina", name: "tiếng Slovakia", englishName: "Slovak"),
        Language(code: "sl", label: "Slovenščina", name: "tiếng Slovenia", englishName: "Slovenian"),
        Language(code: "sv", label: "Svenska", name: "tiếng Thuỵ Điển", englishName: "Swedish"),
        Language(code: "ta", label: "தமிழ்", name: "tiếng Tamil", englishName: "Tamil"),
        Language(code: "te", label: "తెలుగు", name: "tiếng Telugu", englishName: "Telugu"),
        Language(code: "tr", label: "Türkçe", name: "tiếng Thổ Nhĩ Kỳ", englishName: "Turkish"),
        Language(code: "uk", label: "Українська", name: "tiếng Ukraina", englishName: "Ukrainian"),
        Language(code: "ur", label: "اردو", name: "tiếng Urdu", englishName: "Urdu"),
    ]

    /// The partner's language last seen in a written message. Hội thoại's own memory (`lastPartnerCode`) follows only for
    /// the languages it knows: given another, it would speak Chinese.
    static var lastTextCode: String {
        get { SharedStore.defaults.string(forKey: "macLastTextCode") ?? SharedStore.lastPartnerCode }
        set {
            SharedStore.defaults.set(newValue, forKey: "macLastTextCode")
            if named(newValue) != nil { SharedStore.lastPartnerCode = newValue }
        }
    }

    static func textNamed(_ code: String) -> Language? { forText.first { $0.code == code } }

    /// The one in this list for a language macOS recognized, which names two of them otherwise.
    static func textKnown(_ detected: Language) -> Language? { textNamed(["nb": "no", "pt": "pt-BR"][detected.code] ?? detected.code) }

    /// As `target`, over the Mac's longer list: the language chosen, or with "Tự động" the partner's own.
    static func textTarget(code: String, context: [ChatLine]) -> Language {
        guard code == autoCode else { return textNamed(code) ?? all[0] }
        if let detected = LanguageDetector.partnerLanguage(in: context) {
            guard let known = textKnown(detected) else { return detected }
            lastTextCode = known.code
            return known
        }
        return textNamed(lastTextCode) ?? all[0]
    }
}
