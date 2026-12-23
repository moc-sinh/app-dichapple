using System.Windows;
using System.Windows.Markup;

namespace TransLinguaWindows;

// Windows draws Han characters with the font of the element's language. Told nothing, it takes the characters
// Japanese also has from a Japanese font and the rest from a Chinese one: a Chinese sentence in two fonts, with
// two weights when bold. So every element that shows a message is told what it shows.
internal static class TextLanguage
{
	private static readonly XmlLanguage Hans = XmlLanguage.GetLanguage("zh-Hans");

	private static readonly XmlLanguage Hant = XmlLanguage.GetLanguage("zh-Hant");

	private static readonly XmlLanguage Japanese = XmlLanguage.GetLanguage("ja");

	private static readonly XmlLanguage Korean = XmlLanguage.GetLanguage("ko");

	public static void Apply(FrameworkElement element, string? text, string? known = null)
	{
		XmlLanguage? language = TextScript.Tag(text, known) switch
		{
			"ja" => Japanese,
			"ko" => Korean,
			"zh-Hant" => Hant,
			"zh-Hans" => Hans,
			_ => null
		};
		if (language == null)
		{
			element.ClearValue(FrameworkElement.LanguageProperty);
		}
		else if (!Equals(element.Language, language))
		{
			element.Language = language;
		}
	}
}
