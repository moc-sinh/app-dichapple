using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace TransLinguaWindows;

// An @mention in a Zalo or WhatsApp draft is a tag, not text: pasting the same characters back gives plain text and
// the tag is gone. So the chat box is edited around the mentions instead of being replaced: Kept stays in the box as
// it is, Head (before it) becomes NewHead and Tail (after it) becomes NewTail. Kept is where the draft and the
// translation agree from the first mention on, which works because the prompt asks the model to copy mentions
// exactly. Mentions after Kept with other words in between cannot be kept that way; they are counted in Lost.
public static class MentionText
{
	public sealed record Plan(string Head, string NewHead, string Kept, string Tail, string NewTail, int Lost);

	// Chat editors may put a native tag directly after prose without a separating space.
	// Inspect every @; only a complete adjacent ASCII email token is exempt.
	private static readonly Regex Anchor = new Regex("@", RegexOptions.Compiled | RegexOptions.CultureInvariant);
	private static readonly Regex Email = new Regex("\\A[A-Za-z0-9_%+-]+(?:\\.[A-Za-z0-9_%+-]+)*@[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?(?:\\.[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?)+\\z", RegexOptions.Compiled | RegexOptions.CultureInvariant);

	public static bool HasMention(string text)
	{
		return text.IndexOf('\uFFFC') >= 0 || Anchors(text).Count > 0;
	}

	private static List<Match> Anchors(string text)
	{
		var anchors = new List<Match>();
		foreach (Match match in Anchor.Matches(text))
		{
			int left = match.Index;
			int right = match.Index + 1;
			while (left > 0 && !IsAddressDelimiter(text[left - 1])) left--;
			while (right < text.Length && !IsAddressDelimiter(text[right])) right++;
			if (!Email.IsMatch(text.Substring(left, right - left))) anchors.Add(match);
		}
		return anchors;
	}

	private static bool IsAddressDelimiter(char c)
	{
		return char.IsWhiteSpace(c) || "<>()[]{}:,;!?\"".IndexOf(c) >= 0;
	}

	// Null when the draft has no mention, or when the translation does not carry the first one over unchanged.
	public static Plan? PlanFor(string draft, string translation)
	{
		// A rich-text object copied without its display name has no reliable text boundary.
		if (draft.IndexOf('\uFFFC') >= 0 || translation.IndexOf('\uFFFC') >= 0) return null;
		List<Match> anchors = Anchors(draft);
		List<Match> translatedAnchors = Anchors(translation);
		if (anchors.Count == 0 || translatedAnchors.Count != anchors.Count)
		{
			return null;
		}
		int start = anchors[0].Index;
		int at = -1;
		int length = 0;
		foreach (Match match in translatedAnchors)
		{
			int run = 0;
			while (start + run < draft.Length && match.Index + run < translation.Length && draft[start + run] switch
				{
					' ' or '\u00A0' => translation[match.Index + run] is ' ' or '\u00A0',
					var c => c == translation[match.Index + run]
				})
			{
				run++;
			}
			if (run > length)
			{
				at = match.Index;
				length = run;
			}
		}
		// End Kept after a space or punctuation, never inside a word that goes on differently in either text.
		while (length > 0 && IsWord(draft[start + length - 1]) && (IsWordAt(draft, start + length) || IsWordAt(translation, at + length)))
		{
			length--;
		}
		if (length < 2 || (start == 0 && at != 0))
		{
			return null;
		}
		// Never cut a display-name emoji or Vietnamese combining cluster in half.
		if (start + length < draft.Length && !System.Array.Exists(StringInfo.ParseCombiningCharacters(draft), index => index == start + length)) return null;
		if (at + length < translation.Length && !System.Array.Exists(StringInfo.ParseCombiningCharacters(translation), index => index == at + length)) return null;
		// A matching first name is not proof that the whole native display name survived.
		// Without a delimiter, an uppercase or uncased word immediately after the proposed boundary could
		// be a remaining surname (including Chinese/Japanese display names). Refuse that ambiguous boundary; the user can select the suffix.
		string tail = draft.Substring(start + length);
		string afterSpace = tail.TrimStart(' ', '\t', ' ');
		string kept = draft.Substring(start, length);
		string keptWithoutSpace = kept.TrimEnd(' ', '\t', ' ');
		// A capitalized first-person sentence is common after a copied tag.
		bool sentence = kept.Length > keptWithoutSpace.Length &&
			(afterSpace.StartsWith("Tôi ", System.StringComparison.Ordinal) ||
			 afterSpace.StartsWith("Chúng tôi ", System.StringComparison.Ordinal) ||
			 afterSpace.StartsWith("Mình ", System.StringComparison.Ordinal));
		if (!sentence && afterSpace.Length > 0 && (char.IsUpper(afterSpace[0]) || CharUnicodeInfo.GetUnicodeCategory(afterSpace[0]) == UnicodeCategory.OtherLetter) && keptWithoutSpace.Length > 0 &&
			IsWord(keptWithoutSpace[^1]) && (char.IsWhiteSpace(tail.Length > 0 ? tail[0] : '\0') || kept.Length != keptWithoutSpace.Length))
		{
			return null;
		}
		int lost = 0;
		foreach (Match match in anchors)
		{
			if (match.Index >= start + length)
			{
				lost++;
			}
		}
		return new Plan(draft.Substring(0, start), translation.Substring(0, at), draft.Substring(start, length), draft.Substring(start + length), translation.Substring(at + length), lost);
	}

	// Caret stops for the arrow keys: one per user-perceived character (Vietnamese letters with combining marks and
	// emoji sequences included), one per line break.
	public static int CaretStops(string text)
	{
		return new StringInfo(text.Replace("\r\n", "\n")).LengthInTextElements;
	}

	// What a chat box copies back is compared after this: line breaks, no-break spaces and zero-width spaces vary.
	public static string Plain(string text)
	{
		return text.Replace("\r\n", "\n").Replace('\r', '\n').Replace(' ', ' ').Replace("​", "");
	}

	internal static bool SelfTest()
	{
		Plan? lead = PlanFor("@Olga Kashparova tôi muốn dịch", "@Olga Kashparova I want to translate");
		Plan? middle = PlanFor("Chào @Olga, em gửi hóa đơn", "Hi @Olga, I'm sending the invoice");
		Plan? comma = PlanFor("@Olga Kashparova ok chị", "@Olga Kashparova, okay");
		Plan? two = PlanFor("@Olga @Elena xin chào", "@Olga @Elena hello");
		Plan? spread = PlanFor("@Olga chào chị, @Elena cảm ơn", "@Olga hi, @Elena thanks");
		return lead == new Plan("", "", "@Olga Kashparova ", "tôi muốn dịch", "I want to translate", 0)
			&& middle == new Plan("Chào ", "Hi ", "@Olga, ", "em gửi hóa đơn", "I'm sending the invoice", 0)
			&& comma == new Plan("", "", "@Olga Kashparova", " ok chị", ", okay", 0)
			&& two == new Plan("", "", "@Olga @Elena ", "xin chào", "hello", 0)
			&& spread?.Kept == "@Olga " && spread.Lost == 1
			&& PlanFor("@Olga Kashparova Tôi", "@Ольга I") == null
			&& PlanFor("@Olga Kashparova tôi muốn", "@Olga Kashparova Tomorrow")?.Kept == "@Olga Kashparova "
			&& PlanFor("@Olga Kashparova Tôi muốn dịch", "@Olga I want to translate") == null
			&& PlanFor("@Olga Kashparova, Tôi muốn dịch", "@Olga Kashparova, I want to translate")?.Kept == "@Olga Kashparova, "
			&& !HasMention("gửi a@b.com nhé") && HasMention("(@Olga)")
			&& CaretStops("Tiếng Việt") == 10 && CaretStops("ok 👍🏽\r\nmai") == 8 && CaretStops("á") == 1;
	}

	private static bool IsWordAt(string text, int index)
	{
		if (index >= 0 && index < text.Length)
		{
			return IsWord(text[index]);
		}
		return false;
	}

	private static bool IsWord(char c)
	{
		if (!char.IsLetterOrDigit(c) && c != '_')
		{
			return CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark;
		}
		return true;
	}
}
