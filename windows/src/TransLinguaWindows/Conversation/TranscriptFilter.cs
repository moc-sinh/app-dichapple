using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// Text a speech recognizer writes without anyone having said it: channel sign-offs ("Cảm ơn các
/// bạn đã theo dõi", "Thanks for watching", "字幕由…提供"), one syllable many times, or more words
/// than the sound could hold. Such text is dropped before it is translated. (Ported from Android.)
/// </summary>
public static class TranscriptFilter
{
	public static bool IsNoise(string text, double seconds)
	{
		string trimmed = text.Trim();
		if (!trimmed.Any(char.IsLetterOrDigit)) return true;
		return IsRepetitive(trimmed) || IsImplausiblyFast(trimmed, seconds) || IsKnownPhantom(trimmed);
	}

	/// <summary>One short piece over and over ("ha ha ha ha ha", "的的的的的的") making up most of the text.</summary>
	public static bool IsRepetitive(string text)
	{
		string letters = new string(text.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
		if (letters.Length < 12) return false;
		int longest = 0;
		for (int unit = 1; unit <= 12; unit++)
		{
			if (unit * 4 > letters.Length) break;
			int start = 0;
			while (start + unit * 4 <= letters.Length)
			{
				int repeats = 1;
				while (start + (repeats + 1) * unit <= letters.Length &&
					string.CompareOrdinal(letters, start + repeats * unit, letters, start, unit) == 0)
				{
					repeats++;
				}
				if (repeats >= 4) longest = Math.Max(longest, repeats * unit);
				start += repeats >= 4 ? repeats * unit : 1;
			}
		}
		return (double)longest / letters.Length > 0.6;
	}

	/// <summary>More syllables than the sound could hold: nobody says eleven a second for long.</summary>
	public static bool IsImplausiblyFast(string text, double seconds)
	{
		int syllables = SyllableCount(text);
		return syllables >= 8 && syllables > 11 * Math.Max(0.5, seconds - 0.35) + 1;
	}

	/// <summary>Words, except in Chinese and Japanese, where each character is a syllable.</summary>
	public static int SyllableCount(string text)
	{
		int count = 0;
		bool inWord = false;
		foreach (Rune rune in text.EnumerateRunes())
		{
			int cp = rune.Value;
			if (IsIdeographic(cp))
			{
				count++;
				inWord = false;
			}
			else if (Rune.IsLetter(rune) || (cp >= '0' && cp <= '9'))
			{
				if (!inWord) count++;
				inWord = true;
			}
			else if (IsMark(rune))
			{
				// Thai, Lao, Khmer vowel signs are part of the word, as Java's isAlphabetic takes them.
			}
			else
			{
				inWord = false;
			}
		}
		return count;
	}

	internal static bool IsMark(Rune rune)
	{
		UnicodeCategory category = Rune.GetUnicodeCategory(rune);
		return category == UnicodeCategory.NonSpacingMark || category == UnicodeCategory.SpacingCombiningMark;
	}

	internal static bool IsIdeographic(int cp) =>
		(cp >= 0x3040 && cp <= 0x30FF) || (cp >= 0x3400 && cp <= 0x4DBF) || (cp >= 0x4E00 && cp <= 0x9FFF) || (cp >= 0xF900 && cp <= 0xFAFF);

	private static readonly string[] PhantomPhrases =
	{
		"字幕由", "字幕提供", "请不吝点赞", "订阅我的频道", "明镜与点点", "ご視聴ありがとうございました",
		"チャンネル登録", "시청해주셔서 감사합니다", "구독과 좋아요", "mbc 뉴스",
	};

	private static readonly string[] PhantomWords =
	{
		"thanks for watching", "thank you for watching", "please subscribe", "like and subscribe",
		"subscribe to my channel",
	};

	/// <summary>Sign-offs of online videos, which recognizers write for silence.</summary>
	public static bool IsKnownPhantom(string text)
	{
		string lower = text.ToLowerInvariant();
		foreach (string phrase in PhantomPhrases)
		{
			if (lower.Contains(phrase, StringComparison.Ordinal)) return true;
		}
		string words = Folded(text);
		if (words.StartsWith("cam on cac ban da theo doi", StringComparison.Ordinal) ||
			words.StartsWith("de khong bo lo nhung video", StringComparison.Ordinal) ||
			words.Contains("ung ho kenh", StringComparison.Ordinal))
		{
			return true;
		}
		if ((words.Contains("subscribe", StringComparison.Ordinal) || words.Contains("dang ky", StringComparison.Ordinal) || words.Contains("dang ki", StringComparison.Ordinal)) &&
			words.Contains("kenh", StringComparison.Ordinal))
		{
			return true;
		}
		return PhantomWords.Any(p => words.Contains(p, StringComparison.Ordinal));
	}

	/// <summary>Lower case without marks (đ as d), words of plain letters and digits joined by one space.</summary>
	public static string Folded(string text)
	{
		string plain = text.ToLowerInvariant().Replace("đ", "d").Normalize(NormalizationForm.FormD);
		var words = new List<string>();
		var word = new StringBuilder();
		foreach (char c in plain)
		{
			if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
			{
				word.Append(c);
			}
			else if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
			{
				continue;
			}
			else if (word.Length > 0)
			{
				words.Add(word.ToString());
				word.Clear();
			}
		}
		if (word.Length > 0) words.Add(word.ToString());
		return string.Join(" ", words);
	}
}

/// <summary>
/// The computer's own voice heard again. When a translation is read aloud through the speaker, the
/// microphone hears it: a sentence said while the computer was saying the same words is that echo,
/// not someone speaking. Compared by pairs of words (characters, in Chinese and Japanese).
/// </summary>
public sealed class EchoGuard
{
	private sealed class Said
	{
		public double From;
		public double To;
		public HashSet<string> Words = new HashSet<string>();
		public HashSet<string> Pairs = new HashSet<string>();
	}

	/// <summary>The voice is heard while it plays and a moment after.</summary>
	public const double Tail = 1.5;
	private const double Kept = 60.0;

	private readonly List<Said> _spoken = new List<Said>();

	/// <summary>Lower-case words; in Chinese and Japanese, each character.</summary>
	public static List<string> Words(string text)
	{
		var words = new List<string>();
		var word = new StringBuilder();
		foreach (Rune rune in text.ToLowerInvariant().EnumerateRunes())
		{
			int cp = rune.Value;
			if (TranscriptFilter.IsIdeographic(cp))
			{
				if (word.Length > 0) { words.Add(word.ToString()); word.Clear(); }
				words.Add(rune.ToString());
			}
			else if (Rune.IsLetter(rune) || (cp >= '0' && cp <= '9') || (word.Length > 0 && TranscriptFilter.IsMark(rune)))
			{
				word.Append(rune.ToString());
			}
			else if (word.Length > 0)
			{
				words.Add(word.ToString());
				word.Clear();
			}
		}
		if (word.Length > 0) words.Add(word.ToString());
		return words;
	}

	public static List<string> Pairs(List<string> words)
	{
		var pairs = new List<string>();
		for (int i = 0; i + 1 < words.Count; i++) pairs.Add(words[i] + " " + words[i + 1]);
		return pairs;
	}

	/// <summary>The computer begins saying text at `at` (seconds on the clock heard sentences are timed by).</summary>
	public void Spoke(string text, double at)
	{
		List<string> words = Words(text);
		if (words.Count == 0) return;
		_spoken.Add(new Said { From = at, To = double.PositiveInfinity, Words = new HashSet<string>(words), Pairs = new HashSet<string>(Pairs(words)) });
		_spoken.RemoveAll(s => at - s.To > Kept);
	}

	/// <summary>The computer stopped speaking.</summary>
	public void Stopped(double at)
	{
		foreach (Said said in _spoken)
		{
			if (double.IsPositiveInfinity(said.To)) said.To = at;
		}
	}

	/// <summary>A sentence said from `from` to `to`: the computer's voice heard back, when said while it said the same words.</summary>
	public bool IsEcho(string text, double from, double to)
	{
		List<string> heard = Words(text);
		List<Said> during = _spoken.Where(s => from <= s.To + Tail && to >= s.From).ToList();
		if (heard.Count == 0 || during.Count == 0) return false;
		if (heard.Count < 3)
		{
			var saidWords = new HashSet<string>();
			foreach (Said s in during) saidWords.UnionWith(s.Words);
			return heard.All(saidWords.Contains);
		}
		var saidPairs = new HashSet<string>();
		foreach (Said s in during) saidPairs.UnionWith(s.Pairs);
		List<string> pairs = Pairs(heard);
		int matched = pairs.Count(saidPairs.Contains);
		return matched * 2 >= pairs.Count && matched >= Math.Min(pairs.Count, 3);
	}
}

/// <summary>
/// How long each sentence of Hội thoại took, for the user to send when it feels slow. Numbers,
/// languages and lengths only, never what was said. The last few hundred lines.
/// </summary>
public sealed class SpeedLog
{
	private const int Limit = 400;
	private readonly List<string> _lines = new List<string>();
	private readonly object _gate = new object();

	public void Add(string line, DateTime? at = null)
	{
		lock (_gate)
		{
			_lines.Add((at ?? DateTime.Now).ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + line);
			if (_lines.Count > Limit) _lines.RemoveRange(0, _lines.Count - Limit);
		}
	}

	public string Text
	{
		get { lock (_gate) return string.Join("\n", _lines); }
	}

	/// <summary>"1,2 s".</summary>
	public static string Seconds(double value) => Math.Max(0.0, value).ToString("0.0", CultureInfo.InvariantCulture).Replace(".", ",") + " s";
}
