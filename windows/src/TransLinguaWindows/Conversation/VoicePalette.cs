using System.Collections.Generic;
using System.Globalization;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// A colour for each of the room's voices, so who is speaking shows at a glance in a meeting of four people and
/// more (as on the phones and the Mac). The first is the partner's terracotta; never the user's emerald or the
/// red of a failure. Each reads at 4.5:1 or better on the transcript's white sheet.
/// </summary>
public static class VoicePalette
{
	public static readonly IReadOnlyList<string> Inks = new[]
	{
		"#97421F", "#2D4C75", "#7A3E78", "#7A5513", "#1E6278", "#9A3A5C", "#54498F", "#5E5A1E",
	};

	/// <summary>
	/// Which of the inks a voice Soniox told apart has: by its number, or by the first number that has its name
	/// (a person heard again under a new number keeps their colour once named the same). Null when not told apart.
	/// </summary>
	public static int? Index(string? speaker, IReadOnlyDictionary<string, string>? names = null)
	{
		if (!Number(speaker, out int number)) return null;
		if (names != null && names.TryGetValue(speaker!, out string? name))
		{
			foreach (KeyValuePair<string, string> other in names)
			{
				if (other.Value == name && Number(other.Key, out int first) && first < number) number = first;
			}
		}
		return (number - 1) % Inks.Count;
	}

	private static bool Number(string? speaker, out int number) =>
		int.TryParse(speaker, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0;
}
