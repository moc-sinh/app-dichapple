using System.Collections.Generic;
using System.Linq;

namespace TransLinguaWindows;

public static class LanguageCatalog
{
	public static readonly Language Auto = new Language("auto", "Tự nhận diện");

	// "Tin đi dịch sang": the language the partner writes in (PartnerLanguage), as on the phones.
	public static readonly Language Partner = new Language("auto", "Tự động theo đối tác");

	public static readonly IReadOnlyList<Language> All = new List<Language>
	{
		new Language("en", "Tiếng Anh"),
		new Language("zh-Hans", "Tiếng Trung (Giản thể)"),
		new Language("zh-Hant", "Tiếng Trung (Phồn thể)"),
		new Language("vi", "Tiếng Việt"),
		new Language("ar", "Ả Rập"),
		new Language("bn", "Bengali"),
		new Language("bg", "Bulgaria"),
		new Language("hr", "Croatia"),
		new Language("cs", "Séc"),
		new Language("da", "Đan Mạch"),
		new Language("nl", "Hà Lan"),
		new Language("et", "Estonia"),
		new Language("fi", "Phần Lan"),
		new Language("fr", "Tiếng Pháp"),
		new Language("de", "Tiếng Đức"),
		new Language("el", "Hy Lạp"),
		new Language("gu", "Gujarati"),
		new Language("he", "Do Thái"),
		new Language("hi", "Hindi"),
		new Language("hu", "Hungary"),
		new Language("id", "Indonesia"),
		new Language("it", "Tiếng Ý"),
		new Language("ja", "Tiếng Nhật"),
		new Language("kn", "Kannada"),
		new Language("km", "Khmer (Campuchia)"),
		new Language("ko", "Tiếng Hàn"),
		new Language("lo", "Lào"),
		new Language("lt", "Litva"),
		new Language("lv", "Latvia"),
		new Language("ms", "Mã Lai"),
		new Language("ml", "Malayalam"),
		new Language("mr", "Marathi"),
		new Language("no", "Na Uy"),
		new Language("fa", "Ba Tư"),
		new Language("pl", "Ba Lan"),
		new Language("pt-BR", "Bồ Đào Nha (Brazil)"),
		new Language("pt-PT", "Bồ Đào Nha (Bồ Đào Nha)"),
		new Language("ro", "Romania"),
		new Language("ru", "Tiếng Nga"),
		new Language("sr", "Serbia"),
		new Language("sk", "Slovakia"),
		new Language("sl", "Slovenia"),
		new Language("es", "Tiếng Tây Ban Nha"),
		new Language("sv", "Thụy Điển"),
		new Language("ta", "Tamil"),
		new Language("te", "Telugu"),
		new Language("th", "Thái"),
		new Language("tr", "Thổ Nhĩ Kỳ"),
		new Language("uk", "Ukraina"),
		new Language("ur", "Urdu")
	};

	public static Language Find(string code)
	{
		Language language;
		if (!(code == "auto"))
		{
			language = All.FirstOrDefault((Language x) => x.Code == code);
			if ((object)language == null)
			{
				return Auto;
			}
		}
		else
		{
			language = Auto;
		}
		return language;
	}

	// The name shown for a target that may be "auto" (Partner): "auto" never reads as "Tự nhận diện" there.
	public static string TargetName(string code)
	{
		return code == "auto" ? Partner.Name : Find(code).Name;
	}

	public static string EnglishName(string code)
	{
		return code switch
		{
			"ar" => "Arabic", 
			"bn" => "Bengali", 
			"bg" => "Bulgarian", 
			"zh-Hans" => "Simplified Chinese (Mainland China)", 
			"zh-Hant" => "Traditional Chinese (Taiwan)", 
			"hr" => "Croatian", 
			"cs" => "Czech", 
			"da" => "Danish", 
			"nl" => "Dutch", 
			"en" => "English", 
			"et" => "Estonian", 
			"fi" => "Finnish", 
			"fr" => "French", 
			"de" => "German", 
			"el" => "Greek", 
			"gu" => "Gujarati", 
			"he" => "Hebrew", 
			"hi" => "Hindi", 
			"hu" => "Hungarian", 
			"id" => "Indonesian", 
			"it" => "Italian", 
			"ja" => "Japanese", 
			"kn" => "Kannada", 
			"km" => "Khmer (Cambodian)", 
			"ko" => "Korean", 
			"lo" => "Lao", 
			"lt" => "Lithuanian", 
			"lv" => "Latvian", 
			"ms" => "Malay", 
			"ml" => "Malayalam", 
			"mr" => "Marathi", 
			"no" => "Norwegian", 
			"fa" => "Persian", 
			"pl" => "Polish", 
			"pt-BR" => "Brazilian Portuguese", 
			"pt-PT" => "European Portuguese", 
			"ro" => "Romanian", 
			"ru" => "Russian", 
			"sr" => "Serbian", 
			"sk" => "Slovak", 
			"sl" => "Slovenian", 
			"es" => "Spanish", 
			"sv" => "Swedish", 
			"ta" => "Tamil", 
			"te" => "Telugu", 
			"th" => "Thai", 
			"tr" => "Turkish", 
			"uk" => "Ukrainian", 
			"ur" => "Urdu", 
			"vi" => "Vietnamese", 
			_ => "unknown", 
		};
	}
}
