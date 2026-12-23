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
	int? EndMs = null,
	/// <summary>Original language carried by a translation token, when supplied.</summary>
	string SourceLanguage = "")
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

	public const string KeepaliveMessage = "{\"type\":\"ping\",\"id\":1}";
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
				Integer(token["start_ms"]), Integer(token["end_ms"]), LanguageCode(Json.Str(token["source_language"]) ?? "")));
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
	/// words to hear right, and what everything heard is translated into. The key is sent only as a
	/// WebSocket Authorization header. `speakers` keeps continuous diarization context; `about` is for
	/// Soniox's `general` context, which guides both the words it hears and its translation.
	/// </summary>
	public static string ConfigMessage(string apiKey, string model, string target, IReadOnlyList<string> hints,
		IReadOnlyList<string> terms, IReadOnlyList<(string Source, string Target)> pairs, bool speakers = false,
		IReadOnlyList<(string Key, string Value)>? about = null, string background = "")
	{
		var o = new JsonObject
		{
			["audio_format"] = "pcm_s16le",
		};
		about ??= Array.Empty<(string, string)>();
		if (about.Count > 0 || background.Length > 0 || terms.Count > 0 || pairs.Count > 0)
		{
			var context = new JsonObject();
			if (about.Count > 0)
				context["general"] = new JsonArray(about.Select(item => (JsonNode)new JsonObject { ["key"] = item.Key, ["value"] = item.Value }).ToArray());
			// What is too long for a label of `general` (who the user is, a long topic): Soniox's longer background.
			if (background.Length > 0) context["text"] = background;
			if (terms.Count > 0) context["terms"] = new JsonArray(terms.Select(term => (JsonNode)JsonValue.Create(term)!).ToArray());
			if (pairs.Count > 0)
				context["translation_terms"] = new JsonArray(pairs.Select(pair => (JsonNode)new JsonObject { ["source"] = pair.Source, ["target"] = pair.Target }).ToArray());
			o["context"] = context;
		}
		// Continuous meeting audio gives v6 enough context to separate short speaker turns.
		// Forced endpoints reduce diarization accuracy; push-to-talk keeps its own endpoint.
		o["enable_endpoint_detection"] = !speakers;
		o["enable_language_identification"] = true;
		if (speakers) o["enable_speaker_diarization"] = true;
		var expected = (speakers ? hints.Concat(new[] { "vi", "en", "zh" }) : hints)
			.Select(LanguageCode).Where(code => !string.IsNullOrWhiteSpace(code)).Distinct(StringComparer.Ordinal);
		o["language_hints"] = new JsonArray(expected.Select(hint => (JsonNode)JsonValue.Create(hint)!).ToArray());
		o["language_hints_strict"] = false;
		if (!speakers) o["max_endpoint_delay_ms"] = 500;
		o["model"] = model;
		o["num_channels"] = 1;
		o["sample_rate"] = Pcm.Rate;
		o["translation"] = new JsonObject { ["target_language"] = LanguageCode(target), ["type"] = "one_way" };
		// Words as they are, as the phones send them: escaped, a glossary of Vietnamese and Chinese grows
		// several times over, past what Soniox takes.
		return o.ToJsonString(AsWritten);
	}

	/// <summary>Soniox's code for a language (it writes Chinese one way).</summary>
	public static string LanguageCode(string code) => code is "zh-Hant" or "zh-Hans" ? "zh" : code;

	/// <summary>Lao and Khmer are not among the languages Soniox hears and translates.</summary>
	public static bool Hears(string code) => code is not ("lo" or "km");

	/// <summary>A topic up to this long is a label of the `general` context; a longer one is background (`text`).</summary>
	public const int TopicLabel = 80;

	/// <summary>
	/// What Soniox is told about the talk (docs.soniox.com, "Context"): in `general`, two to eight short labels,
	/// the domain and the topic first of all; in `text`, the longer background, in the user's own words: a topic
	/// too long for a label, and who the user is (Cài đặt › Về bạn), which names their company and goods.
	/// </summary>
	public static (List<(string Key, string Value)> General, string Text) About(bool trade, string? topic, string? profile)
	{
		static string OneLine(string? text) => string.Join(" ", (text ?? "").Split('\r', '\n').Select(line => line.Trim()).Where(line => line.Length > 0));
		var general = new List<(string Key, string Value)>
		{
			("setting", "Business meeting or talk between a Vietnamese professional and foreign partners"),
		};
		if (trade) general.Add(Trade.About);
		var background = new List<string>();
		string subject = OneLine(topic);
		if (subject.Length > TopicLabel) background.Add("Chủ đề cuộc họp: " + (subject.Length > 500 ? subject[..500] : subject));
		else if (subject.Length > 0) general.Add(("topic", subject));
		string user = OneLine(profile);
		if (user.Length > 0) background.Add("Người dùng: " + (user.Length > 300 ? user[..300] : user));
		return (general, string.Join("\n", background));
	}

	/// <summary>
	/// A glossary term as people say it. "cấp đông rời (IQF)" is said "cấp đông rời" or "IQF", never with its
	/// brackets: listed whole, Soniox waits for words that never come, and a translation told for them is never
	/// used. The name before the brackets, then what is inside when it is another name for it (one or two words:
	/// "IQF", "chanh dây"), not a remark ("đối diện Tân Thanh"). A bare syllable or pair of letters ("na", "PD")
	/// is left out: too common a sound to listen for.
	/// </summary>
	public static List<string> SpokenForms(string term)
	{
		string text = term.Replace('（', '(').Replace('）', ')');
		var names = new List<string> { text };
		int open = text.IndexOf('(');
		int close = open < 0 ? -1 : text.IndexOf(')', open);
		if (close > open)
		{
			names = new List<string> { text[..open] + " " + text[(close + 1)..], text[(open + 1)..close] };
		}
		var forms = new List<string>();
		for (int index = 0; index < names.Count; index++)
		{
			string[] words = names[index].Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
			string form = string.Join(" ", words);
			if (form.Length == 0 || (index > 0 && words.Length > 2) || forms.Contains(form)) continue;
			// Latin letters only: two of them are no word to listen for. Two Chinese characters are.
			if (new System.Globalization.StringInfo(form).LengthInTextElements < 3 && form.All(c => c < 0x2E80)) continue;
			forms.Add(form);
		}
		return forms;
	}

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
		// A word to hear: as it is said, and with a letter in it (Soniox's guide: no numbers, codes or prices).
		void Term(string written)
		{
			foreach (string word in SpokenForms(written))
			{
				int cost = word.Length + 3;
				if (word.Length > 40 || cost > termsLeft || terms.Contains(word) || !word.Any(char.IsLetter)) continue;
				terms.Add(word);
				termsLeft -= cost;
			}
		}
		// Each way the source is said gets the translation. The partners read theirs without brackets; the
		// user's Vietnamese keeps them ("Pò Chài (đối diện Tân Thanh)" says where it is).
		void Pair(string vietnamese, string other)
		{
			string target = intoVietnamese ? vietnamese : SpokenForms(other).FirstOrDefault() ?? other;
			foreach (string source in SpokenForms(intoVietnamese ? other : vietnamese))
			{
				int cost = source.Length + target.Length + 25;
				if (cost > pairsLeft || pairs.Any(p => p.Source == source)) continue;
				pairs.Add((source, target));
				pairsLeft -= cost;
			}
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
/// With `Splits`, confirmed speaker changes end a turn immediately, including short replies.
/// Provisional tails are replaced on every transcription event; uncertain speaker guesses never
/// relabel already confirmed words. Translation tokens can arrive later and have no timestamps:
/// explicit speaker IDs are used only when they identify a unique retained turn.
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

	private readonly Builder _settled = new();
	private readonly Builder _guess = new();
	/// <summary>`Splits`: finished sentences whose translation may still be coming, and those whose last came now.</summary>
	private readonly List<Sentence> _awaiting = new();
	private readonly List<Sentence> _released = new();
	// Keep a small history for translations delayed behind several speakers. Retention does not
	// display duplicates; only a changed retained sentence is emitted again as a preview update.
	private readonly List<Sentence> _recent = new();
	private const int RetainedTurns = 16;
	private readonly Dictionary<int, Builder> _awaitingGuesses = new();
	private readonly Dictionary<int, (string Speaker, string Language)> _eventSources = new();
	private readonly Dictionary<(string Speaker, string Language), int> _translationOwners = new();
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
		_eventSources.Clear();
		// The guesses come again whole in every message.
		_guess.Clear();
		_released.Clear();
		// Revert a provisional translation of an older turn when the next tail withdraws it.
		foreach (int number in _awaitingGuesses.Keys)
		{
			Sentence? prior = _recent.FirstOrDefault(sentence => sentence.Number == number);
			if (prior != null) _released.Add(prior);
		}
		_awaitingGuesses.Clear();
		// A guessed word came in this message: guessed translation after it is of the words being said.
		bool guessing = false;
		bool uncertainGuess = false;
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
				if (!token.IsFinal && uncertainGuess) continue;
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
					if (token.Text.Any(char.IsLetterOrDigit)) _eventSources[_owner] = (token.Speaker, token.Language);
				}
				else
				{
					guessing = true;
					string speaker = _settled.Text.Length > 0 ? _settled.Speaker : _guess.Speaker;
					if ((_settled.Text.Length > 0 || _guess.Text.Length > 0) && token.Speaker != speaker)
					{
						uncertainGuess = true;
						continue;
					}
					Add(token, _guess);
					if (token.Text.Any(char.IsLetterOrDigit)) _eventSources[_settled.Number] = (token.Speaker, token.Language);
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
	public List<Sentence> Previews => _released.Concat(_awaiting).GroupBy(sentence => sentence.Number).Select(group =>
	{
		Sentence sentence = group.Last();
		if (!_awaitingGuesses.TryGetValue(sentence.Number, out Builder? guess)) return sentence.Copy(translation: sentence.Translation.Trim());
		int? covered = guess.CoveredMs is int guessed ? Math.Max(sentence.CoveredMs ?? guessed, guessed) : sentence.CoveredMs;
		return sentence.Copy(translation: (sentence.Translation + guess.Translation).Trim(), coveredMs: covered, keepCovered: false);
	}).ToList();

	/// <summary>Only transcription events clear these guesses; keepalive and processed-only frames do not.</summary>
	public bool ShowsGuess => !_guess.IsEmpty || _awaitingGuesses.Count > 0;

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
			while (_awaiting.Count > RetainedTurns) _awaiting.RemoveAt(0);
		}
		return trimmed;
	}

	/// <summary>Ends the sentence with its settled words only: the session is gone, and their sound is sent again to the next one.</summary>
	public Sentence? FinishSettled()
	{
		_guess.Clear();
		return Finish();
	}

	/// <summary>Final speaker IDs are immutable. Even a one-word reply belongs to its own speaker.</summary>
	private void SettleSplit(SonioxToken token, List<Sentence> finished)
	{
		bool wordless = !token.Text.Any(char.IsLetterOrDigit);
		if (_settled.Text.Length > 0 && !wordless && (token.Speaker != _settled.Speaker || StartsAnotherLanguage(token)))
		{
			if (Finish() is { } done) finished.Add(done);
		}
		Ended = false;
		Settle(token);
		if (EndsLongSpeech(token) && Finish() is { } longSpeech) finished.Add(longSpeech);
	}

	/// <summary>Soniox's end of sentence, with `Splits`: after a full stop, or a turn ended on purpose, the sentence is done; else a pause.</summary>
	private void EndSpoken(bool fin, List<Sentence> finished)
	{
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
		_owner = _settled.Number;
		_released.AddRange(_awaiting);
		foreach (Sentence sentence in _awaiting) Remember(sentence);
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

	private void Remember(Sentence sentence)
	{
		_recent.RemoveAll(previous => previous.Number == sentence.Number);
		_recent.Add(sentence);
		while (_recent.Count > RetainedTurns) _recent.RemoveAt(0);
	}

	/// <summary>Late translations with speaker metadata must never be attached to the latest unrelated turn.</summary>
	private void AddTranslation(SonioxToken token, bool guessing, int? saidEnd)
	{
		int number = !Splits || guessing || _owner == 0 ? _settled.Number : _owner;
		bool explicitSpeaker = Splits && token.Speaker.Length > 0;
		if (explicitSpeaker)
		{
			bool LanguageMatches(string language) => token.SourceLanguage.Length == 0 || language == token.SourceLanguage;
			var inEvent = _eventSources.Where(pair => pair.Value.Speaker == token.Speaker && LanguageMatches(pair.Value.Language))
				.Select(pair => pair.Key).ToList();
			var candidates = _awaiting.Concat(_recent).Where(sentence => sentence.Speaker == token.Speaker && LanguageMatches(sentence.Language))
				.GroupBy(sentence => sentence.Number).Select(group => group.Last()).ToList();
			Sentence current = Current;
			if (current.Speaker == token.Speaker && current.Text.Length > 0 && LanguageMatches(current.Language)) candidates.Add(current);
			var untranslated = candidates.Where(sentence => sentence.Translation.Length == 0).ToList();
			var key = (token.Speaker, token.SourceLanguage);
			if (inEvent.Count == 1) number = inEvent[0];
			else if (inEvent.Count > 1) return; // Two same-speaker turns in this event are genuinely ambiguous.
			else if (candidates.Count == 1) number = candidates[0].Number;
			else if (untranslated.Count == 1) number = untranslated[0].Number;
			else if (untranslated.Count == 0 && _translationOwners.TryGetValue(key, out int established) && candidates.Any(sentence => sentence.Number == established)) number = established;
			else return;
			if (token.IsFinal) _translationOwners[key] = number;
		}

		if (number != _settled.Number)
		{
			int index = _awaiting.FindIndex(sentence => sentence.Number == number);
			Sentence? waiting = index >= 0 ? _awaiting[index] : _recent.FirstOrDefault(sentence => sentence.Number == number);
			if (waiting == null) return;
			int? covered = explicitSpeaker ? waiting.EndMs : saidEnd ?? waiting.EndMs;
			if (token.IsFinal)
			{
				int? reached = covered is int c ? Math.Max(waiting.CoveredMs ?? c, c) : waiting.CoveredMs;
				Sentence updated = waiting.Copy(translation: waiting.Translation + token.Text, coveredMs: reached, keepCovered: false);
				if (index >= 0) _awaiting[index] = updated;
				else
				{
					Remember(updated);
					_released.RemoveAll(sentence => sentence.Number == number);
					_released.Add(updated);
				}
			}
			else
			{
				if (!_awaitingGuesses.TryGetValue(number, out Builder? guess))
					_awaitingGuesses[number] = guess = new Builder();
				guess.Translation.Append(token.Text);
				guess.Cover(covered);
				if (index < 0 && !_released.Any(sentence => sentence.Number == number)) _released.Add(waiting);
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
	private readonly Dictionary<string, bool> _dropBySpeaker = new(StringComparer.Ordinal);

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
		_dropBySpeaker.Clear();
	}

	/// <summary>The room's tokens without the user's words said in their turns, and the translation of those words (`origin`: where this session's sound begins).</summary>
	public List<SonioxToken> Filter(IReadOnlyList<SonioxToken> tokens, double origin)
	{
		if (_turns.Count == 0)
		{
			foreach (SonioxToken token in tokens)
			{
				Learn(token);
				if (token.IsFinal && !token.IsTranslation && token.Speaker.Length > 0) _dropBySpeaker[token.Speaker] = false;
			}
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
				bool exclude = token.Speaker.Length > 0 && _dropBySpeaker.TryGetValue(token.Speaker, out bool known) ? known : dropping;
				if (!exclude) kept.Add(token);
			}
			else
			{
				dropping = IsMine(token, origin);
				if (token.IsFinal)
				{
					_droppingSettled = dropping;
					if (token.Speaker.Length > 0) _dropBySpeaker[token.Speaker] = dropping;
				}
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
/// Who is who in a meeting, over all of its Soniox sessions (as on the phones). Soniox numbers the voices of each
/// session from 1 again, so after a dropped connection or a pause its "1" may be someone else, and two people
/// came out under one number. The meeting keeps numbers of its own instead: a voice keeps its number for as long
/// as its session lasts, and a voice of a new session gets the next number nobody has had, never one already
/// given (the same person heard again after a pause may get a second number, which the user can give the first
/// one's name; two people never share one).
/// </summary>
public sealed class SpeakerRoster
{
	/// <summary>Soniox's number in the session now open → the meeting's.</summary>
	private readonly Dictionary<string, string> _session = new(StringComparer.Ordinal);

	/// <summary>`count`: the voices a meeting taken up again already has.</summary>
	public SpeakerRoster(int count = 0)
	{
		Count = Math.Max(0, count);
	}

	/// <summary>How many voices the meeting has numbered so far.</summary>
	public int Count { get; private set; }

	/// <summary>The room's session was opened again: Soniox numbers its speakers anew.</summary>
	public void NewSession() => _session.Clear();

	/// <summary>
	/// One message's tokens, with the meeting's numbers in place of the session's. Only a settled word gives a
	/// new voice its number: a guess Soniox takes back (it now and then gives a word to a voice that was never
	/// there) leaves no gap, and shows under the number it would get.
	/// </summary>
	public List<SonioxToken> Number(IReadOnlyList<SonioxToken> tokens)
	{
		foreach (SonioxToken token in tokens)
		{
			if (!token.IsFinal || token.Speaker.Length == 0 || _session.ContainsKey(token.Speaker)) continue;
			Count += 1;
			_session[token.Speaker] = Count.ToString(CultureInfo.InvariantCulture);
		}
		Dictionary<string, string>? guessed = null;
		var numbered = new List<SonioxToken>(tokens.Count);
		foreach (SonioxToken token in tokens)
		{
			if (token.Speaker.Length == 0)
			{
				numbered.Add(token);
				continue;
			}
			if (!_session.TryGetValue(token.Speaker, out string? number))
			{
				guessed ??= new Dictionary<string, string>(StringComparer.Ordinal);
				if (!guessed.TryGetValue(token.Speaker, out number))
				{
					number = (Count + guessed.Count + 1).ToString(CultureInfo.InvariantCulture);
					guessed[token.Speaker] = number;
				}
			}
			numbered.Add(number == token.Speaker ? token : token with { Speaker = number });
		}
		return numbered;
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
	/// Current real-time model. Do not silently fall back to v5, retired on 15 December 2026.
	/// </summary>
	public static readonly IReadOnlyList<string> Models = new[] { "stt-rt-v6" };

	/// <summary>Lao and Khmer are not among the languages Soniox hears and translates.</summary>
	public static bool Hears(string code) => SonioxEvent.Hears(code);

	private readonly string _apiKey;
	private readonly IReadOnlyList<string> _hints;
	private readonly Action<Action> _post;
	private readonly bool _speakers;
	private readonly IReadOnlyList<(string Key, string Value)> _about;
	private readonly string _background;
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
		IReadOnlyList<(string Vietnamese, string Other)>? extra = null, SocketLink.Connector? connect = null,
		string? background = null)
	{
		_apiKey = apiKey;
		Target = target;
		_hints = hints;
		_post = post;
		_speakers = speakers;
		_about = about ?? Array.Empty<(string, string)>();
		_background = background ?? "";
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
		SendText(SonioxEvent.ConfigMessage(_apiKey, Models[_model], Target, _hints, _terms.Terms, _terms.Pairs, _speakers, _about, _background));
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
		if (socket == null || _closing) return;
		Interlocked.Exchange(ref _lastSent, Environment.TickCount64);
		socket.SendBinary(pcm);
	}

	/// <summary>The speaker stopped: what is still guessed is settled and translated now.</summary>
	public void Settle() => SendText(SonioxEvent.FinalizeMessage);

	public void Cancel()
	{
		_keepalive?.Dispose();
		_keepalive = null;
		_closing = true;
		IsOpen = false;
		_socket?.Cancel();
		_socket = null;
	}

	/// <summary>Asks for what is still on its way (an empty message), then ends the session.</summary>
	public void Close()
	{
		_keepalive?.Dispose();
		_keepalive = null;
		SocketLink? socket = _socket;
		if (socket == null || _closing) return;
		_closing = true;
		IsOpen = false;
		socket.SendText("");
		// Keep this socket as the owner until finished/closed, so delayed final words survive.
		socket.Close(TimeSpan.FromSeconds(12));
	}

	private void SendText(string message)
	{
		SocketLink? socket = _socket;
		if (socket == null || _closing) return;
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
		if (socket != _socket) return;
		foreach (SonioxEvent e in events)
		{
			if (e is SonioxEvent.Failed failed && socket == _socket && RetriesNewerModel(failed.Code, failed.Message)) return;
			if (e is SonioxEvent.Tokens) _answered = true;
			OnEvent?.Invoke(e);
			if (e is SonioxEvent.Finished)
			{
				_closing = true;
				IsOpen = false;
				socket.Finish();
			}
		}
	}

	private void Ended(SocketLink socket, int? status, string message)
	{
		if (socket != _socket) return;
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
