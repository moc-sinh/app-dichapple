using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// The languages of Hội thoại, as on the phones and the Mac: codes as the speech services give
/// them ("zh", not "zh-Hans"), each with its own name (shown on labels), a Vietnamese name (in
/// sentences) and an English one (in prompts).
/// </summary>
public sealed record ConversationLanguage(string Code, string Label, string Name, string EnglishName)
{
	/// <summary>Translate into whatever language the partner speaks.</summary>
	public const string Auto = "auto";

	public static readonly ConversationLanguage Vietnamese = new ConversationLanguage("vi", "Tiếng Việt", "tiếng Việt", "Vietnamese");

	public static readonly IReadOnlyList<ConversationLanguage> All = new List<ConversationLanguage>
	{
		new ConversationLanguage("zh", "中文", "tiếng Trung", "Simplified Chinese (Mainland China)"),
		new ConversationLanguage("zh-Hant", "繁體中文", "tiếng Trung phồn thể", "Traditional Chinese (Taiwan)"),
		new ConversationLanguage("en", "English", "tiếng Anh", "English"),
		new ConversationLanguage("ko", "한국어", "tiếng Hàn", "Korean"),
		new ConversationLanguage("ja", "日本語", "tiếng Nhật", "Japanese"),
		new ConversationLanguage("th", "ไทย", "tiếng Thái", "Thai"),
		new ConversationLanguage("lo", "ລາວ", "tiếng Lào", "Lao"),
		new ConversationLanguage("km", "ខ្មែរ", "tiếng Khmer (Campuchia)", "Khmer (Cambodian)"),
		new ConversationLanguage("id", "Indonesia", "tiếng Indonesia", "Indonesian"),
		new ConversationLanguage("ms", "Melayu", "tiếng Mã Lai", "Malay"),
		new ConversationLanguage("ru", "Русский", "tiếng Nga", "Russian"),
		new ConversationLanguage("fr", "Français", "tiếng Pháp", "French"),
		new ConversationLanguage("de", "Deutsch", "tiếng Đức", "German"),
		new ConversationLanguage("es", "Español", "tiếng Tây Ban Nha", "Spanish"),
		new ConversationLanguage("hi", "हिन्दी", "tiếng Hindi", "Hindi"),
		new ConversationLanguage("ar", "العربية", "tiếng Ả Rập", "Arabic"),
	};

	public static ConversationLanguage? Named(string? code) => All.FirstOrDefault(x => x.Code == code);

	/// <summary>Vietnamese for "vi", else a known language, else Vietnamese.</summary>
	public static ConversationLanguage OfCode(string code) => code == Vietnamese.Code ? Vietnamese : Named(code) ?? Vietnamese;

	/// <summary>A language not in the list, named by the system.</summary>
	public static ConversationLanguage Other(string code)
	{
		string name = code;
		string english = code;
		try
		{
			var culture = CultureInfo.GetCultureInfo(code);
			english = string.IsNullOrEmpty(culture.EnglishName) ? code : culture.EnglishName;
			name = english;
		}
		catch (CultureNotFoundException)
		{
		}
		return new ConversationLanguage(code, name, name, english);
	}

	/// <summary>"中文", "Tiếng Việt": the label of a known language, or the system's name for the code.</summary>
	public static string DisplayName(string code)
	{
		if (code == Vietnamese.Code) return Vietnamese.Label;
		ConversationLanguage? known = Named(code);
		if (known != null) return known.Label;
		if (string.IsNullOrEmpty(code)) return "";
		return Other(code).Label;
	}

	/// <summary>The code MSTrans's chat translation uses for the same language ("zh" is "zh-Hans" there).</summary>
	public static string ChatCode(string code) => code == "zh" ? "zh-Hans" : code;

	/// <summary>The conversation code for a chat language ("zh-Hans" is "zh" here).</summary>
	public static string FromChatCode(string code) => code == "zh-Hans" ? "zh" : code;
}
