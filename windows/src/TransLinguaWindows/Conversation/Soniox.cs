using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;

namespace TransLinguaWindows.Conversation;

/// <summary>One piece of what Soniox heard: a word (or part of one) as it was said, or of its translation.</summary>
public sealed record SonioxToken(
	string Text,
	/// <summary>Settled: it will not change. Otherwise Soniox's guess so far, sent again with its next message.</summary>
	bool IsFinal,
	/// <summary>Part of the translation, not of what was said.</summary>
	bool IsTranslation,
	/// <summary>The language it is in ("vi", "zh"…), empty when not told.</summary>
	string Language,
	/// <summary>Who said it (Soniox's speaker number, "1", "2"…), empty when not told.</summary>
	string Speaker = "",
	/// <summary>Where it begins and ends in the sound sent, in milliseconds (words said, not their translation).</summary>
	int? StartMs = null,
	int? EndMs = null)
{
	/// <summary>`&lt;end&gt;`: the speaker finished a sentence. `&lt;fin&gt;`: what was asked to be settled now is.</summary>
	public bool EndsSentence => Text is "<end>" or "<fin>";
	/// <summary>`&lt;fin&gt;`: the turn was ended on purpose (the button let go, listening stopped).</summary>
	public bool IsFin => Text == "<fin>";
}

/// <summary>What a Soniox session sends back, and what it is sent (as on the phones).</summary>
public abstract record SonioxEvent
{
	public sealed record Tokens(IReadOnlyList<SonioxToken> Items) : SonioxEvent;
	/// <summary>How much of the sound sent Soniox has turned into settled words, and into words at all, in milliseconds.</summary>
	public sealed record Processed(int FinalMs, int TotalMs) : SonioxEvent;
	/// <summary>Everything sent has been answered; the session ends.</summary>
	public sealed record Finished : SonioxEvent;
	/// <summary>401 a wrong key, 402 or 429 no credit left, 400 a request it does not take; -1 the network.</summary>
	public sealed record Failed(int Code, string Message) : SonioxEvent;
	public sealed record Closed : SonioxEvent;

	public const string KeepaliveMessage = "{\"type\":\"keepalive\"}";
	/// <summary>Settles what is still guessed now, without waiting for more sound.</summary>
	public const string FinalizeMessage = "{\"type\":\"finalize\"}";

	/// <summary>How much of Soniox's context the glossary takes at most (characters, with the JSON around each).</summary>
	public const int TermsRoom = 2_000;
	public const int PairsRoom = 4_500;

	private static int? Integer(JsonNode? node) => Json.Number(node) is double value ? (int)value : null;

	public static List<SonioxEvent> Parse(string text)
	{
		var events = new List<SonioxEvent>();
		JsonObject? o = Json.Parse(text);
		if (o == null) return events;
		if (o.ContainsKey("error_code") || o.ContainsKey("error_message"))
		{
			events.Add(new Failed(Integer(o["error_code"]) ?? 0, Json.Str(o["error_message"]) ?? ""));
			return events;
		}
		if (Integer(o["final_audio_proc_ms"]) is int final && Integer(o["total_audio_proc_ms"]) is int total)
			events.Add(new Processed(final, total));
		JsonArray? list = o["tokens"] as JsonArray;
		var tokens = new List<SonioxToken>();
		foreach (JsonObject token in (list ?? new JsonArray()).OfType<JsonObject>())
		{
			string? t = Json.Str(token["text"]);
			if (string.IsNullOrEmpty(t)) continue;
			tokens.Add(new SonioxToken(t, Json.Bool(token["is_final"]) ?? false,
				Json.Str(token["translation_status"]) == "translation", Json.Str(token["language"]) ?? "",
				Json.Str(token["speaker"]) ?? Integer(token["speaker"])?.ToString(CultureInfo.InvariantCulture) ?? "",
				Integer(token["start_ms"]), Integer(token["end_ms"])));
		}
		// An empty list too: Soniox's guesses, sent again whole in every message, are gone (taken back).
		bool finished = Json.Bool(o["finished"]) == true;
		if (list != null && !(tokens.Count == 0 && finished)) events.Add(new Tokens(tokens));
		if (finished) events.Add(new Finished());
		return events;
	}

	private static readonly System.Text.Json.JsonSerializerOptions AsWritten =
		new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

	/// <summary>
	/// The session's first message: how the sound comes (24 kHz mono PCM16), the languages expected, the
	/// words to hear right, and what everything heard is translated into. A sentence ends half a second
	/// after the speaker stops. `speakers`: each word says who said it. `about`: what the talk is, for
	/// Soniox's `general` context, which guides both the words it hears and its translation.
	/// </summary>
	public static string ConfigMessage(string apiKey, string model, string target, IReadOnlyList<string> hints,
		IReadOnlyList<string> terms, IReadOnlyList<(string Source, string Target)> pairs, bool speakers = false,
		IReadOnlyList<(string Key, string Value)>? about = null)
	{
		var o = new JsonObject
		{
			["api_key"] = apiKey,
			["audio_format"] = "pcm_s16le",
		};
		about ??= Array.Empty<(string, string)>();
		if (about.Count > 0 || terms.Count > 0 || pairs.Count > 0)
		{
			var context = new JsonObject();
			if (about.Count > 0)
				context["general"] = new JsonArray(about.Select(item => (JsonNode)new JsonObject { ["key"] = item.Key, ["value"] = item.Value }).ToArray());
			if (terms.Count > 0) context["terms"] = new JsonArray(terms.Select(term => (JsonNode)JsonValue.Create(term)!).ToArray());
			if (pairs.Count > 0)
				context["translation_terms"] = new JsonArray(pairs.Select(pair => (JsonNode)new JsonObject { ["source"] = pair.Source, ["target"] = pair.Target }).ToArray());
			o["context"] = context;
		}
		o["enable_endpoint_detection"] = true;
		o["enable_language_identification"] = true;
		if (speakers) o["enable_speaker_diarization"] = true;
		o["language_hints"] = new JsonArray(hints.Select(hint => (JsonNode)JsonValue.Create(hint)!).ToArray());
		o["max_endpoint_delay_ms"] = 500;
		o["model"] = model;
		o["num_channels"] = 1;
		o["sample_rate"] = Pcm.Rate;
		o["translation"] = new JsonObject { ["target_language"] = target, ["type"] = "one_way" };
		// Words as they are, as the phones send them: escaped, a glossary of Vietnamese and Chinese grows
		// several times over, past what Soniox takes.
		return o.ToJsonString(AsWritten);
	}

	/// <summary>Soniox's code for a language (it writes Chinese one way).</summary>
	public static string LanguageCode(string code) => code is "zh-Hant" or "zh-Hans" ? "zh" : code;

	/// <summary>Lao and Khmer are not among the languages Soniox hears and translates.</summary>
	public static bool Hears(string code) => code is not ("lo" or "km");

	/// <summary>
	/// The glossary's lines ("báo giá = 报价"): every term is a word to hear right, and each pair with one
	/// Vietnamese side says how it is translated, from Vietnamese or into it. Then `extra` (the trade's
	/// terms, Vietnamese first) while there is room: the partners' word to hear for the room's session
	/// (into Vietnamese), the Vietnamese for the user's.
	/// </summary>
	public static (List<string> Terms, List<(string Source, string Target)> Pairs) Glossary(string text, bool intoVietnamese,
		IReadOnlyList<(string Vietnamese, string Other)>? extra = null)
	{
		var terms = new List<string>();
		var pairs = new List<(string Source, string Target)>();
		int termsLeft = TermsRoom;
		int pairsLeft = PairsRoom;
		void Term(string word)
		{
			int cost = word.Length + 3;
			if (word.Length == 0 || word.Length > 40 || cost > termsLeft || terms.Contains(word)) return;
			terms.Add(word);
			termsLeft -= cost;
		}
		void Pair(string vietnamese, string other)
		{
			(string Source, string Target) pair = intoVietnamese ? (other, vietnamese) : (vietnamese, other);
			int cost = vietnamese.Length + other.Length + 25;
			if (cost > pairsLeft || pairs.Any(p => p.Source == pair.Source)) return;
			pairs.Add(pair);
			pairsLeft -= cost;
		}
		foreach (TranslationGlossaryEntry entry in TranslationGlossary.Parse(text, 1_000))
		{
			Term(entry.Source);
			if (entry.Keep) continue;
			Term(entry.Target);
			bool sourceMarked = PartnerLanguage.HasVietnameseMarks(entry.Source);
			bool targetMarked = PartnerLanguage.HasVietnameseMarks(entry.Target);
			if (sourceMarked == targetMarked) continue;
			if (sourceMarked) Pair(entry.Source, entry.Target); else Pair(entry.Target, entry.Source);
		}
		foreach ((string vietnamese, string other) in extra ?? Array.Empty<(string, string)>())
		{
			Term(intoVietnamese ? other : vietnamese);
			Pair(vietnamese, other);
		}
		return (terms, pairs);
	}
}

/// <summary>
/// What one Soniox session has heard, cut into sentences: the one being said (its settled words, then
/// Soniox's guess at the rest, shown as they come) and those finished (as on the phones).
///
/// With `Splits` (the app makes each sentence's translation itself, with GPT), a sentence also ends where
/// another person starts speaking, where the language changes, and after a long speech's full stop,
/// without waiting for Soniox's end of sentence. Soniox's end of sentence ends one only after a full stop
/// (or a question mark…): one in the middle of a thought is a pause. A word or two of another speaker in
/// the middle of a sentence cuts it only once that speaker has said three syllables.
///
/// Soniox sends what was said and its translation as one stream, each piece of translation right after the
/// words it translates, and settles the stream from its start. So a piece of translation belongs to the
/// sentence of the words just before it: a sentence cut at its full stop still gets the translation of its
/// last words (`awaiting`, shown as a preview), and the next sentence's words settling mean it is all in.
///
/// A sentence's language is the one most of its syllables were said in, not its first word's.
/// </summary>
public sealed class SonioxTranscript
{
	public sealed class Sentence
	{
		public Sentence(string text = "", string translation = "", string language = "", string speaker = "", int number = 0,
			int? startMs = null, int? endMs = null, int? coveredMs = null)
		{
			Text = text;
			Translation = translation;
			Language = language;
			Speaker = speaker;
			Number = number;
			StartMs = startMs;
			EndMs = endMs;
			CoveredMs = coveredMs;
		}

		public string Text { get; }
		public string Translation { get; }
		/// <summary>The language most of it was said in, empty when not told.</summary>
		public string Language { get; }
		/// <summary>Who said it (Soniox's speaker number), empty when not told.</summary>
		public string Speaker { get; }
		/// <summary>Counts the session's sentences, so a finished one can be found again.</summary>
		public int Number { get; }
		/// <summary>Where its words begin and end in the session's sound (milliseconds), when told.</summary>
		public int? StartMs { get; }
		public int? EndMs { get; }
		/// <summary>Where the words its translation has come for so far end: the words after it are still untranslated.</summary>
		public int? CoveredMs { get; }

		public bool IsEmpty => Text.Length == 0 && Translation.Length == 0;

		public Sentence Copy(string? text = null, string? translation = null, int? coveredMs = null, bool keepCovered = true) =>
			new(text ?? Text, translation ?? Translation, Language, Speaker, Number, StartMs, EndMs, keepCovered && coveredMs == null ? CoveredMs : coveredMs);

		/// <summary>The same words, translation, language and speaker (its number and times aside).</summary>
		public override bool Equals(object? other) => other is Sentence s && Text == s.Text && Translation == s.Translation &&
			Language == s.Language && Speaker == s.Speaker;

		public override int GetHashCode() => HashCode.Combine(Text, Translation, Language, Speaker);

		public override string ToString() => $"Sentence(text={Text}, translation={Translation}, language={Language}, speaker={Speaker}, number={Number})";
	}

	private sealed class Builder
	{
		public readonly StringBuilder Text = new();
		public readonly StringBuilder Translation = new();
		public string Language = "";
		public string Speaker = "";
		public int Number;
		public int? StartMs;
		public int? EndMs;
		public int? CoveredMs;
		/// <summary>Syllables said in each language.</summary>
		public readonly Dictionary<string, int> Syllables = new(StringComparer.Ordinal);

		public bool IsEmpty => Text.Length == 0 && Translation.Length == 0;

		public void Clear()
		{
			Text.Clear();
			Translation.Clear();
			Language = "";
			Speaker = "";
			StartMs = null;
			EndMs = null;
			CoveredMs = null;
			Syllables.Clear();
		}

		/// <summary>The translation has come for the words up to `end`.</summary>
		public void Cover(int? end)
		{
			if (end is int value) CoveredMs = Math.Max(CoveredMs ?? value, value);
		}

		public Builder Copy()
		{
			var copy = new Builder
			{
				Language = Language, Speaker = Speaker, Number = Number, StartMs = StartMs, EndMs = EndMs, CoveredMs = CoveredMs,
			};
			copy.Text.Append(Text);
			copy.Translation.Append(Translation);
			foreach (var (language, count) in Syllables) copy.Syllables[language] = count;
			return copy;
		}

		public Sentence ToSentence() => new(Text.ToString(), Translation.ToString(), Language, Speaker, Number, StartMs, EndMs, CoveredMs);
	}

	private const string ClauseEnds = ".?!。？！…,，、;；:：";
	/// <summary>Syllables another speaker says in the middle of a sentence before it is theirs.</summary>
	private const int SwitchSyllables = 3;

	private readonly Builder _settled = new();
	private readonly Builder _guess = new();
	/// <summary>`Splits`: settled words of another speaker in the middle of a sentence, not yet three syllables, and the settled translation after them.</summary>
	private readonly List<SonioxToken> _switching = new();
	private readonly StringBuilder _switchingTranslation = new();
	private int? _switchingCovered;
	/// <summary>`Splits`: finished sentences whose translation may still be coming, and those whose last came now.</summary>
	private readonly List<Sentence> _awaiting = new();
	private readonly List<Sentence> _released = new();
	/// <summary>Soniox's guess at the translation of a finished sentence, and which one.</summary>
	private readonly StringBuilder _awaitingGuess = new();
	private int _awaitingGuessNumber;
	private int? _awaitingGuessCovered;
	/// <summary>The sentence of the words settled last (0: none yet): the next settled piece of translation is its.</summary>
	private int _owner;
	private int _nextNumber = 1;

	public SonioxTranscript(string target)
	{
		Target = target;
		_settled.Number = _nextNumber;
	}

	/// <summary>What it is translated into.</summary>
	public string Target { get; }

	/// <summary>Cut by speaker, language and sentence as it is said (see above).</summary>
	public bool Splits { get; set; }

	/// <summary>The speaker finished the sentence (without `Splits`), or paused in the middle of one (with `Splits`).</summary>
	public bool Ended { get; private set; }

	/// <summary>Where the words settled last end in the sound sent (seconds), for how far Soniox lags.</summary>
	public double? SettledEnd { get; private set; }

	/// <summary>The sentence being said, as far as it is known.</summary>
	public Sentence Current
	{
		get
		{
			Builder sentence = _settled.Copy();
			foreach (SonioxToken word in _switching) Add(word, sentence);
			sentence.Translation.Append(_switchingTranslation);
			sentence.Cover(_switchingCovered);
			sentence.Text.Append(_guess.Text);
			sentence.Translation.Append(_guess.Translation);
			sentence.Cover(_guess.CoveredMs);
			foreach (var (language, count) in _guess.Syllables)
				sentence.Syllables[language] = (sentence.Syllables.TryGetValue(language, out int had) ? had : 0) + count;
			sentence.Language = Majority(sentence.Syllables, sentence.Language.Length > 0 ? sentence.Language : _guess.Language);
			if (sentence.Speaker.Length == 0) sentence.Speaker = _guess.Speaker;
			sentence.StartMs ??= _guess.StartMs;
			if (_guess.EndMs is int end) sentence.EndMs = end;
			return sentence.ToSentence();
		}
	}

	/// <summary>One message's tokens; returns the sentences it finished.</summary>
	public List<Sentence> Take(IReadOnlyList<SonioxToken> tokens)
	{
		var finished = new List<Sentence>();
		// The guesses come again whole in every message.
		_guess.Clear();
		_awaitingGuess.Clear();
		_awaitingGuessCovered = null;
		_released.Clear();
		// A guessed word came in this message: guessed translation after it is of the words being said.
		bool guessing = false;
		// Where the last word of this message ends: a piece of translation after it has come for it.
		int? saidEnd = null;
		foreach (SonioxToken token in tokens)
		{
			if (token.EndsSentence)
			{
				if (Splits) EndSpoken(token.IsFin, finished); else Ended = true;
				continue;
			}
			if (token.IsTranslation)
			{
				AddTranslation(token, guessing, saidEnd);
				continue;
			}
			if (token.EndMs is int end) saidEnd = end;
			if (token.IsFinal && token.EndMs is int settledEnd) SettledEnd = settledEnd / 1000.0;
			if (Splits)
			{
				if (token.IsFinal)
				{
					SettleSplit(token, finished);
				}
				else
				{
					Add(token, _guess);
					guessing = true;
				}
				continue;
			}
			// Words said after the end begin the next sentence.
			if (Ended && Finish() is { } done) finished.Add(done);
			if (token.IsFinal)
			{
				Settle(token);
			}
			else
			{
				Add(token, _guess);
				guessing = true;
			}
		}
		// Without `Splits`, an ended sentence is done once nothing of it is guessed and its translation is in
		// (or it needs none: said in the language it is translated into).
		if (!Splits)
		{
			bool translated = _settled.Translation.Length > 0 || _settled.Language == Target || string.IsNullOrWhiteSpace(_settled.Text.ToString());
			if (Ended && _guess.IsEmpty && translated && Finish() is { } done) finished.Add(done);
		}
		return finished;
	}

	/// <summary>The finished sentences still getting Soniox's translation, and those whose last piece just came.</summary>
	public List<Sentence> Previews => _released.Concat(_awaiting).Select(sentence =>
	{
		if (sentence.Number != _awaitingGuessNumber) return sentence.Copy(translation: sentence.Translation.Trim());
		int? covered = _awaitingGuessCovered is int guessCovered ? Math.Max(sentence.CoveredMs ?? guessCovered, guessCovered) : sentence.CoveredMs;
		return sentence.Copy(translation: (sentence.Translation + _awaitingGuess).Trim(), coveredMs: covered, keepCovered: false);
	}).ToList();

	/// <summary>Something shown is Soniox's guess (words or translation): a message without it takes it back.</summary>
	public bool ShowsGuess => !_guess.IsEmpty || _awaitingGuess.Length > 0;

	/// <summary>Words of the sentence being said are still Soniox's guess: its speaker goes on (or someone else begins).</summary>
	public bool HasGuess => !string.IsNullOrWhiteSpace(_guess.Text.ToString());

	/// <summary>
	/// The user began to speak (Tôi nói): the room's speaker has stopped, as at Soniox's end of a sentence,
	/// which Soniox does not send while the user talks on. Not while words of it are still guessed.
	/// </summary>
	public List<Sentence> EndHere()
	{
		var finished = new List<Sentence>();
		if (!Splits || HasGuess) return finished;
		EndSpoken(false, finished);
		return finished;
	}

	/// <summary>Ends the sentence being said, with what is known of it (null when nothing is).</summary>
	public Sentence? Finish()
	{
		// A word or two of another speaker at its very end stay in it.
		KeepSwitching();
		Sentence sentence = Current;
		string settledTranslation = _settled.Translation.ToString();
		int? settledCovered = _settled.CoveredMs;
		_settled.Clear();
		_guess.Clear();
		Ended = false;
		_nextNumber += 1;
		_settled.Number = _nextNumber;
		Sentence trimmed = sentence.Copy(text: sentence.Text.Trim(), translation: sentence.Translation.Trim());
		if (trimmed.IsEmpty) return null;
		// The translation of its last words may still come (unless none is needed). Only what Soniox settled
		// is kept: its guess at the rest comes again in its next message, settled or guessed.
		if (Splits && _owner == trimmed.Number && trimmed.Text.Length > 0 && trimmed.Language != Target)
		{
			_awaiting.Add(trimmed.Copy(translation: settledTranslation.Trim(), coveredMs: settledCovered, keepCovered: false));
			while (_awaiting.Count > 2) _awaiting.RemoveAt(0);
		}
		return trimmed;
	}

	/// <summary>Ends the sentence with its settled words only: the session is gone, and their sound is sent again to the next one.</summary>
	public Sentence? FinishSettled()
	{
		_guess.Clear();
		return Finish();
	}

	/// <summary>A settled word, with `Splits`: it may end the sentence before it, or wait to tell a word or two of another speaker.</summary>
	private void SettleSplit(SonioxToken token, List<Sentence> finished)
	{
		bool wordless = !token.Text.Any(char.IsLetterOrDigit);
		if (_switching.Count > 0)
		{
			if (token.Speaker == _switching[0].Speaker || wordless)
			{
				Hold(token, finished);
				return;
			}
			if (token.Speaker.Length == 0 || token.Speaker == _settled.Speaker)
			{
				// The speaker goes on: the few words were theirs, or said over them; they stay in it.
				KeepSwitching();
			}
			else
			{
				ConfirmSwitch(finished);
			}
		}
		string said = _settled.Text.ToString().Trim();
		if (said.Length > 0 && !wordless)
		{
			if (token.Speaker.Length > 0 && _settled.Speaker.Length > 0 && token.Speaker != _settled.Speaker)
			{
				// Someone else, after a sentence or a clause (or after Soniox's end of one): now. In the
				// middle of one: once they have said a few syllables.
				if (!Ended && !ClauseEnds.Contains(said[^1]))
				{
					Hold(token, finished);
					return;
				}
				if (Finish() is { } done) finished.Add(done);
			}
			else if (StartsAnotherLanguage(token))
			{
				if (Finish() is { } done) finished.Add(done);
			}
		}
		Ended = false;
		Settle(token);
		if (EndsLongSpeech(token) && Finish() is { } longSpeech) finished.Add(longSpeech);
	}

	/// <summary>A settled word of another speaker in the middle of a sentence: held until they have said a few syllables, then theirs.</summary>
	private void Hold(SonioxToken token, List<Sentence> finished)
	{
		_switching.Add(token);
		if (_switching.Sum(word => TranscriptFilter.SyllableCount(word.Text)) < SwitchSyllables) return;
		ConfirmSwitch(finished);
		if (EndsLongSpeech(token) && Finish() is { } done) finished.Add(done);
	}

	/// <summary>The words held were the speaker's own, or said over them: they stay in the sentence.</summary>
	private void KeepSwitching()
	{
		foreach (SonioxToken word in _switching) Settle(word);
		_settled.Translation.Append(_switchingTranslation);
		_settled.Cover(_switchingCovered);
		_switching.Clear();
		_switchingTranslation.Clear();
		_switchingCovered = null;
	}

	/// <summary>The few words of another speaker were theirs: the sentence before ends without them, and they begin the next.</summary>
	private void ConfirmSwitch(List<Sentence> finished)
	{
		var words = _switching.ToList();
		string translation = _switchingTranslation.ToString();
		int? covered = _switchingCovered;
		_switching.Clear();
		_switchingTranslation.Clear();
		_switchingCovered = null;
		if (words.Count == 0) return;
		if (Finish() is { } done) finished.Add(done);
		foreach (SonioxToken word in words) Settle(word);
		_settled.Translation.Append(translation);
		_settled.Cover(covered);
	}

	/// <summary>Soniox's end of sentence, with `Splits`: after a full stop, or a turn ended on purpose, the sentence is done; else a pause.</summary>
	private void EndSpoken(bool fin, List<Sentence> finished)
	{
		if (_switching.Count > 0) ConfirmSwitch(finished);
		string said = _settled.Text.ToString().Trim();
		if (said.Length == 0) return;
		if (fin || EndsSentence(said))
		{
			if (Finish() is { } done) finished.Add(done);
		}
		else
		{
			Ended = true;
		}
	}

	private void Settle(SonioxToken token)
	{
		Add(token, _settled);
		// Settled words of this sentence: what came before them, translations too, is settled.
		_owner = _settled.Number;
		_released.AddRange(_awaiting);
		_awaiting.Clear();
	}

	/// <summary>Another language after a sentence or a clause of some length. A foreign word inside a sentence stays in it.</summary>
	private bool StartsAnotherLanguage(SonioxToken token)
	{
		string said = _settled.Text.ToString().Trim();
		if (token.Language.Length == 0 || _settled.Language.Length == 0 || token.Language == _settled.Language) return false;
		if (said.Length == 0) return false;
		return ClauseEnds.Contains(said[^1]) && TranscriptFilter.SyllableCount(said) >= 4;
	}

	/// <summary>A full stop ending a long speech, or a comma in a very long one: translated now, the rest goes on as a new sentence.</summary>
	private bool EndsLongSpeech(SonioxToken token)
	{
		int syllables = TranscriptFilter.SyllableCount(_settled.Text.ToString());
		if (EndsSentence(token.Text)) return syllables >= 12;
		string text = token.Text.Trim();
		if (text.Length == 0) return false;
		return ",，、;；".Contains(text[^1]) && syllables >= 40;
	}

	/// <summary>
	/// A piece of translation: of the words just before it. After words held: theirs. A settled piece follows
	/// the words settled last (`_owner`), which may be a sentence already cut; a guessed one, the words guessed
	/// before it in this message, or else the settled ones. Without `Splits`, the sentence being said.
	/// </summary>
	private void AddTranslation(SonioxToken token, bool guessing, int? saidEnd)
	{
		if (_switching.Count > 0)
		{
			if (token.IsFinal)
			{
				_switchingTranslation.Append(token.Text);
				_switchingCovered = saidEnd ?? _switching[^1].EndMs;
			}
			else
			{
				Add(token, _guess);
				_guess.Cover(saidEnd ?? _switching[^1].EndMs);
			}
			return;
		}
		int number = !Splits || guessing || _owner == 0 ? _settled.Number : _owner;
		if (number != _settled.Number)
		{
			// A cut sentence's: the one waiting for it (one let go of is gone, and the piece with it).
			int index = _awaiting.FindIndex(sentence => sentence.Number == number);
			if (index < 0) return;
			Sentence waiting = _awaiting[index];
			int? covered = saidEnd ?? waiting.EndMs;
			if (token.IsFinal)
			{
				int? reached = covered is int c ? Math.Max(waiting.CoveredMs ?? c, c) : waiting.CoveredMs;
				_awaiting[index] = waiting.Copy(translation: waiting.Translation + token.Text, coveredMs: reached, keepCovered: false);
			}
			else
			{
				_awaitingGuess.Append(token.Text);
				_awaitingGuessNumber = number;
				_awaitingGuessCovered = covered;
			}
			return;
		}
		if (token.IsFinal)
		{
			Add(token, _settled);
			_settled.Cover(saidEnd ?? _settled.EndMs);
		}
		else
		{
			Add(token, _guess);
			_guess.Cover(saidEnd ?? _guess.EndMs ?? _settled.EndMs);
		}
	}

	private static void Add(SonioxToken token, Builder sentence)
	{
		if (token.IsTranslation)
		{
			sentence.Translation.Append(token.Text);
			return;
		}
		sentence.Text.Append(token.Text);
		int syllables = TranscriptFilter.SyllableCount(token.Text);
		if (syllables > 0 && token.Language.Length > 0)
			sentence.Syllables[token.Language] = (sentence.Syllables.TryGetValue(token.Language, out int had) ? had : 0) + syllables;
		sentence.Language = Majority(sentence.Syllables, sentence.Language.Length > 0 ? sentence.Language : token.Language);
		if (sentence.Speaker.Length == 0) sentence.Speaker = token.Speaker;
		sentence.StartMs ??= token.StartMs;
		if (token.EndMs is int end) sentence.EndMs = end;
	}

	public static bool EndsSentence(string text)
	{
		string trimmed = text.Trim();
		return trimmed.Length > 0 && ".?!。？！…".Contains(trimmed[^1]);
	}

	/// <summary>The language most syllables were said in; on a tie, the one it had.</summary>
	public static string Majority(IReadOnlyDictionary<string, int> syllables, string first)
	{
		string best = first;
		int most = syllables.TryGetValue(first, out int had) ? had : 0;
		foreach (var (language, count) in syllables.OrderBy(pair => pair.Key, StringComparer.Ordinal))
		{
			if (count > most)
			{
				best = language;
				most = count;
			}
		}
		return best;
	}
}

/// <summary>
/// The user's own voice in what the room's Soniox session hears. The room is listened to during the user's
/// turns (Tôi nói) too, so a partner who answers meanwhile is not lost; the user's words, which their own
/// session translates, are taken out. In a turn only a voice known to be a partner's passes: one heard
/// saying a few syllables in another language than Vietnamese outside the user's turns, more than it said
/// in Vietnamese in them.
/// </summary>
public sealed class MyVoiceFilter
{
	private sealed class Turn(double from)
	{
		public double From { get; } = from;
		public double To { get; set; } = double.PositiveInfinity;
	}

	/// <summary>Sound around a turn that is still the user's: the button pressed a moment after they began, and how far Soniox's times are off.</summary>
	public const double Margin = 0.3;
	/// <summary>Syllables a voice says in another language outside the user's turns before it is a partner's.</summary>
	public const int Known = 3;

	/// <summary>The user's turns, in seconds of the room's sound (the last one open while it lasts).</summary>
	private readonly List<Turn> _turns = new();
	/// <summary>Syllables each of the room's voices said in Vietnamese in the user's turns, and in another language outside them.</summary>
	private readonly Dictionary<string, int> _mine = new(StringComparer.Ordinal);
	private readonly Dictionary<string, int> _theirs = new(StringComparer.Ordinal);
	/// <summary>The last settled word was taken out: the settled translation after it goes too.</summary>
	private bool _droppingSettled;

	public void Began(double at)
	{
		if (_turns.Count > 0 && double.IsPositiveInfinity(_turns[^1].To)) return;
		_turns.Add(new Turn(at));
		if (_turns.Count > 20) _turns.RemoveAt(0);
	}

	public void Ended(double at)
	{
		foreach (Turn turn in _turns)
			if (double.IsPositiveInfinity(turn.To)) turn.To = at;
	}

	/// <summary>The room's session was opened again: Soniox numbers its speakers anew.</summary>
	public void NewSession()
	{
		_mine.Clear();
		_theirs.Clear();
		_droppingSettled = false;
	}

	/// <summary>The room's tokens without the user's words said in their turns, and the translation of those words (`origin`: where this session's sound begins).</summary>
	public List<SonioxToken> Filter(IReadOnlyList<SonioxToken> tokens, double origin)
	{
		if (_turns.Count == 0)
		{
			foreach (SonioxToken token in tokens) Learn(token);
			return tokens.ToList();
		}
		var kept = new List<SonioxToken>();
		bool dropping = _droppingSettled;
		foreach (SonioxToken token in tokens)
		{
			if (token.EndsSentence)
			{
				kept.Add(token);
			}
			else if (token.IsTranslation)
			{
				if (!dropping) kept.Add(token);
			}
			else
			{
				dropping = IsMine(token, origin);
				if (token.IsFinal) _droppingSettled = dropping;
				if (!dropping) kept.Add(token);
			}
		}
		return kept;
	}

	private bool IsMine(SonioxToken token, double origin)
	{
		if (token.StartMs is not int start)
		{
			Learn(token);
			return false;
		}
		double at = origin + start / 1000.0;
		if (!_turns.Any(turn => at >= turn.From - Margin && at <= turn.To + Margin))
		{
			Learn(token);
			return false;
		}
		if (token.Language == ConversationLanguage.Vietnamese.Code)
		{
			if (token.IsFinal && token.Speaker.Length > 0)
				_mine[token.Speaker] = (_mine.TryGetValue(token.Speaker, out int had) ? had : 0) + TranscriptFilter.SyllableCount(token.Text);
			return true;
		}
		int said = _theirs.TryGetValue(token.Speaker, out int theirs) ? theirs : 0;
		return token.Speaker.Length == 0 || said < Known || said <= (_mine.TryGetValue(token.Speaker, out int mine) ? mine : 0);
	}

	/// <summary>A word outside the user's turns: a voice heard in another language is a partner's.</summary>
	private void Learn(SonioxToken token)
	{
		if (!token.IsFinal || token.IsTranslation || token.Speaker.Length == 0 || token.Language.Length == 0 ||
			token.Language == ConversationLanguage.Vietnamese.Code) return;
		_theirs[token.Speaker] = (_theirs.TryGetValue(token.Speaker, out int had) ? had : 0) + TranscriptFilter.SyllableCount(token.Text);
	}
}

/// <summary>
/// One Soniox session: sound goes in, and what was said comes back as text with its translation into one
/// language, word by word while the speaker is still talking. Used on the meeting's thread only.
/// </summary>
public sealed class SonioxSession
{
	public const string Url = "wss://stt-rt.soniox.com/transcribe-websocket";

	/// <summary>
	/// Newest first: the next is tried when Soniox no longer knows the one before. stt-rt-v6 has been
	/// Soniox's current model since 3 November 2026; stt-rt-v5 is retired on 15 December 2026.
	/// </summary>
	public static readonly IReadOnlyList<string> Models = new[] { "stt-rt-v6", "stt-rt-v5" };

	/// <summary>Lao and Khmer are not among the languages Soniox hears and translates.</summary>
	public static bool Hears(string code) => SonioxEvent.Hears(code);

	private readonly string _apiKey;
	private readonly IReadOnlyList<string> _hints;
	private readonly Action<Action> _post;
	private readonly bool _speakers;
	private readonly IReadOnlyList<(string Key, string Value)> _about;
	private readonly Uri _url;
	private readonly SocketLink.Connector _connect;
	private readonly (List<string> Terms, List<(string Source, string Target)> Pairs) _terms;
	private int _model;
	private SocketLink? _socket;
	private bool _closing;
	private bool _answered;
	private long _lastSent;
	private Timer? _keepalive;

	public SonioxSession(string apiKey, string target, IReadOnlyList<string> hints, string glossary, Action<Action> post,
		bool speakers = false, IReadOnlyList<(string Key, string Value)>? about = null, string url = Url,
		IReadOnlyList<(string Vietnamese, string Other)>? extra = null, SocketLink.Connector? connect = null)
	{
		_apiKey = apiKey;
		Target = target;
		_hints = hints;
		_post = post;
		_speakers = speakers;
		_about = about ?? Array.Empty<(string, string)>();
		_url = new Uri(url);
		_connect = connect ?? SocketLink.Default;
		_terms = SonioxEvent.Glossary(glossary, intoVietnamese: target == ConversationLanguage.Vietnamese.Code, extra);
	}

	/// <summary>The language it translates into (Soniox's code).</summary>
	public string Target { get; }

	public Action<SonioxEvent>? OnEvent { get; set; }

	public bool IsOpen { get; private set; }

	/// <summary>The model this session asked for last.</summary>
	public string Model => Models[_model];

	public void Open()
	{
		if (_socket != null) return;
		_closing = false;
		_answered = false;
		IsOpen = true;
		var socket = new SocketLink(_post);
		_socket = socket;
		socket.OnText = text => Message(socket, text);
		socket.OnEnded = (status, message) => Ended(socket, status, message);
		socket.Open(_url, _apiKey, _connect);
		SendText(SonioxEvent.ConfigMessage(_apiKey, Models[_model], Target, _hints, _terms.Terms, _terms.Pairs, _speakers, _about));
		// Soniox ends a session that hears nothing for a while: a session not spoken to is kept open.
		_keepalive?.Dispose();
		_keepalive = new Timer(_ => _post(() =>
		{
			if (_socket == socket && Environment.TickCount64 - Interlocked.Read(ref _lastSent) >= 4000) SendText(SonioxEvent.KeepaliveMessage);
		}), null, 2000, 2000);
	}

	/// <summary>24 kHz mono PCM16, about 100 ms at a time.</summary>
	public void Send(byte[] pcm)
	{
		SocketLink? socket = _socket;
		if (socket == null) return;
		Interlocked.Exchange(ref _lastSent, Environment.TickCount64);
		socket.SendBinary(pcm);
	}

	/// <summary>The speaker stopped: what is still guessed is settled and translated now.</summary>
	public void Settle() => SendText(SonioxEvent.FinalizeMessage);

	/// <summary>Asks for what is still on its way (an empty message), then ends the session.</summary>
	public void Close()
	{
		_keepalive?.Dispose();
		_keepalive = null;
		SocketLink? socket = _socket;
		if (socket == null) return;
		_closing = true;
		IsOpen = false;
		socket.SendText("");
		socket.Close(TimeSpan.FromSeconds(3));
		_socket = null;
	}

	private void SendText(string message)
	{
		SocketLink? socket = _socket;
		if (socket == null) return;
		Interlocked.Exchange(ref _lastSent, Environment.TickCount64);
		socket.SendText(message);
	}

	/// <summary>A model Soniox no longer offers: the session starts again with the next one, unseen.</summary>
	private bool RetriesNewerModel(int code, string message)
	{
		SocketLink? socket = _socket;
		if (code != 400 || _answered || !message.Contains("model", StringComparison.OrdinalIgnoreCase) ||
			_model + 1 >= Models.Count || socket == null) return false;
		_model += 1;
		_socket = null;
		socket.Cancel();
		Open();
		return true;
	}

	private void Message(SocketLink socket, string text)
	{
		List<SonioxEvent> events = SonioxEvent.Parse(text);
		if (events.Count == 0) return;
		if (socket != _socket && !_closing) return;
		foreach (SonioxEvent e in events)
		{
			if (e is SonioxEvent.Failed failed && socket == _socket && RetriesNewerModel(failed.Code, failed.Message)) return;
			if (e is SonioxEvent.Tokens) _answered = true;
			OnEvent?.Invoke(e);
		}
	}

	private void Ended(SocketLink socket, int? status, string message)
	{
		if (socket != _socket && !_closing) return;
		bool wasClosing = _closing;
		if (socket == _socket) _socket = null;
		IsOpen = false;
		_keepalive?.Dispose();
		_keepalive = null;
		if (!wasClosing)
		{
			// Refused at the start: a wrong key, or no credit.
			OnEvent?.Invoke(status is 401 or 402 or 403 or 429
				? new SonioxEvent.Failed(status == 403 ? 401 : status.Value, "")
				: new SonioxEvent.Failed(-1, message));
		}
		OnEvent?.Invoke(new SonioxEvent.Closed());
	}
}
