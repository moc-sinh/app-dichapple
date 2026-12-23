namespace TransLinguaWindows;

// Which East Asian writing a text is in, as the language tag Windows picks its fonts by (TextLanguage).
internal static class TextScript
{
	// The language tag for the text's script: "ja" with kana, "ko" with hangul, Chinese for Han alone (traditional
	// when the known language says so), null for everything else (the window's own language does).
	public static string? Tag(string? text, string? known = null)
	{
		if (string.IsNullOrEmpty(text))
		{
			return null;
		}
		bool han = false;
		foreach (char c in text)
		{
			if (c >= '\u3040' && c <= '\u30FF')
			{
				return "ja";
			}
			if ((c >= '\uAC00' && c <= '\uD7AF') || (c >= '\u1100' && c <= '\u11FF'))
			{
				return "ko";
			}
			if ((c >= '\u4E00' && c <= '\u9FFF') || (c >= '\u3400' && c <= '\u4DBF'))
			{
				han = true;
			}
		}
		if (!han)
		{
			return null;
		}
		string code = (known ?? "").ToLowerInvariant();
		if (code.StartsWith("ja"))
		{
			return "ja";
		}
		if (code.StartsWith("ko"))
		{
			return "ko";
		}
		return code.StartsWith("zh-hant") || code.StartsWith("zh-tw") || code.StartsWith("zh-hk") || code.StartsWith("zh-mo") || code.StartsWith("yue") ? "zh-Hant" : "zh-Hans";
	}
}
