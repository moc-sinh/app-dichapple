using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

/// <summary>Soniox (live recognition and translation), with GPT's translation again and ahead: the phones' rules.</summary>
public sealed partial class ConversationModel
{
	/// <summary>
	/// A Soniox sentence paused without a full stop ends once its speaker has said nothing more for this
	/// long (ms): a thought said in two breaths ("if you order five hundred, … we give five percent") is
	/// translated as one.
	/// </summary>
	private const long PauseEnds = 1200;
	/// <summary>Seconds before each try to open a dropped Soniox session again.</summary>
	private static readonly double[] ReconnectDelays = { 0.0, 0.5, 1.0, 2.0, 3.0, 5.0, 5.0, 5.0 };
	/// <summary>
	/// The room's words wait this long on the screen for Soniox's translation before GPT is asked to
	/// translate ahead (seconds). GPT gets this long to answer (ms), and is asked at most this many times a
	/// sentence.
	/// </summary>
	private const double AheadWait = 1.2;
	private const int AheadPatience = 4000;
	private const int AheadAsks = 12;
	/// <summary>Soniox's translation shows again instead of GPT's once it reaches this far past it (ms).</summary>
	private const int AheadMargin = 1500;

	private SonioxSession? _sonioxToVietnamese;
	private SonioxSession? _sonioxToPartner;
	/// <summary>The user's voice taken out of what the room's Soniox session hears in their turns.</summary>
	private MyVoiceFilter _myVoice = new();
	/// <summary>The meeting's own numbers for the room's voices, kept over every Soniox session of it.</summary>
	private SpeakerRoster _roster = new();
	/// <summary>
	/// The sound lately sent to each side's Soniox session (true: the others'), and where in it each
	/// session's sound begins: a session that drops is followed by one sent again what the first had not
	/// settled, and what was said meanwhile (it was lost).
	/// </summary>
	private readonly Dictionary<bool, SoundTrail> _trails = new();
	private readonly Dictionary<bool, double> _origins = new();
	private readonly Dictionary<bool, double> _replayFrom = new();
	/// <summary>
	/// Listening stopped with Soniox: its sessions settle what they heard, and their last words and
	/// translations still come in until finished, bounded by ten seconds. The sides whose sessions have answered.
	/// </summary>
	private bool _draining;
	private readonly HashSet<bool> _settledAll = new();
	private readonly HashSet<bool> _drained = new();
	private Job? _drainJob;
	/// <summary>What each Soniox session has heard (true: the others'), cut into sentences.</summary>
	private readonly Dictionary<bool, SonioxTranscript> _transcripts = new();
	/// <summary>Soniox sentences GPT is translating, by their number in the transcript (true: the others').</summary>
	private readonly Dictionary<bool, Dictionary<int, string>> _sonioxEntries = new();
	/// <summary>Seconds of sound sent to each Soniox session (true: the others'), for how far it lags.</summary>
	private readonly Dictionary<bool, double> _sonioxSent = new();
	/// <summary>When the last of it was sent (`Now()`'s clock).</summary>
	private readonly Dictionary<bool, double> _sonioxSentAt = new();
	private readonly Dictionary<string, HeardTime> _heardTimes = new();
	private readonly Dictionary<string, Ahead> _ahead = new();
	private SonioxLags _sonioxLags = new(0);

	/// <summary>
	/// Seconds into a Soniox session's sound: where a sentence's words begin and end, and how much had
	/// been sent when its words, then its first translation, showed (for the speed log). And how late its
	/// words, and Soniox's and GPT's translations of them, came at worst.
	/// </summary>
	private sealed class HeardTime
	{
		public double? Start;
		public double? End;
		public double? Shown;
		public double? Translated;
		public double? Covered;
		public double? Newest;
		public double WordsLate;
		public double SonioxLate;
		public double? GptLate;
	}

	/// <summary>
	/// GPT's translation of the room's sentence while it is still being said (dịch trước). Soniox's own
	/// translation follows the words it has settled, which in a noisy room of several people can be seconds
	/// after they were said: the text fell behind the speaker. When words have waited on the screen a
	/// moment for their translation, or the speaker pauses, GPT translates the sentence so far (guessed
	/// words too); whichever translation has come further shows, and when the sentence ends as GPT was asked
	/// it, that answer is its final translation at once. By the sentence's entry.
	/// </summary>
	private sealed class Ahead
	{
		/// <summary>The words asked, while GPT translates them.</summary>
		public string? Asked;
		public Job? Job;
		/// <summary>GPT's latest translation, of which words, and where they end in the session's sound (ms).</summary>
		public AheadAnswer? Answer;
		/// <summary>Soniox's translation of the sentence as last told, and where the words it reaches end.</summary>
		public string? SonioxTranslation;
		public int? SonioxCovered;
		/// <summary>GPT's is the translation shown: the next is asked as soon as this one is in.</summary>
		public bool Showing;
		public int Asks;
		/// <summary>When the sentence's words came (`Now()`), by where they end (ms).</summary>
		public readonly List<(int End, double At)> Seen = new();
	}

	private sealed record AheadAnswer(string Translation, string Text, int EndMs);

	/// <summary>
	/// The room's Soniox session, over the last half minute: how far behind the sound sent it has heard and
	/// settled; GPT asked to translate ahead, and how long its answers took.
	/// </summary>
	private sealed class SonioxLags(double since)
	{
		public double Since { get; } = since;
		public int Count;
		public double Heard;
		public double HeardMost;
		public double Settled;
		public double SettledMost;
		public int Asks;
		public int Answers;
		public double Answering;
	}

	/// <summary>
	/// The sound sent to one side's Soniox sessions lately, a fiftieth of a second or more at a time, each
	/// with where it begins in all the sound that side was sent.
	/// </summary>
	private sealed class SoundTrail
	{
		/// <summary>Long enough for a session to be opened again a few times.</summary>
		public const double Kept = 15.0;

		public sealed record Chunk(double At, byte[] Data);

		private readonly LinkedList<Chunk> _chunks = new();

		/// <summary>Seconds of sound that side was sent, all its sessions together.</summary>
		public double End { get; private set; }

		public void Add(byte[] data)
		{
			_chunks.AddLast(new Chunk(End, data));
			End += Pcm.Seconds(data);
			while (_chunks.First != null && End - _chunks.First.Value.At > Kept) _chunks.RemoveFirst();
		}

		/// <summary>The sound from `position` on, from the piece it falls in.</summary>
		public List<Chunk> Since(double position) => _chunks.Where(chunk => chunk.At + Pcm.Seconds(chunk.Data) > position).ToList();
	}

	private SoundTrail? Trail(bool room) => _trails.TryGetValue(room, out SoundTrail? trail) ? trail : null;

	private SoundTrail TrailOf(bool room)
	{
		if (!_trails.TryGetValue(room, out SoundTrail? trail))
		{
			trail = new SoundTrail();
			_trails[room] = trail;
		}
		return trail;
	}

	private double Sent(bool room) => _sonioxSent.TryGetValue(room, out double seconds) ? seconds : 0.0;

	private double Origin(bool room) => _origins.TryGetValue(room, out double origin) ? origin : 0.0;

	private void CloseSoniox()
	{
		_sonioxToVietnamese?.Close();
		_sonioxToPartner?.Close();
		_sonioxToVietnamese = null;
		_sonioxToPartner = null;
		_transcripts.Clear();
		_trails.Clear();
		_origins.Clear();
		_replayFrom.Clear();
	}

	/// <summary>
	/// Listening stopped: end audio with an empty text frame and retain both transcripts until the
	/// service confirms finished, with a bounded drain for a lost connection.
	/// </summary>
	private void DrainSoniox()
	{
		if (!_draining) return;
		_drained.Clear();
		_settledAll.Clear();
		foreach ((bool fromOthers, SonioxSession? session) in new[] { (true, _sonioxToVietnamese), (false, _sonioxToPartner) })
		{
			// End-of-audio on a stream with no PCM is rejected by Soniox.
			if (session != null && session.IsOpen && Sent(fromOthers) > 0) session.Close();
			else
			{
				session?.Cancel();
				_drained.Add(fromOthers);
			}
		}
		_drainJob?.Cancel();
		_drainJob = Launch(async token =>
		{
			await Delay(10000, token);
			if (_draining && _drained.Count < 2)
				Problem = "Soniox chưa xác nhận hết phần âm thanh cuối. Nội dung đã nhận được giữ lại; hãy kiểm tra câu cuối.";
			EndDrain();
		});
		if (_drained.Count == 2) EndDrain();
	}

	/// <summary>What is left is finished as it is known, and the sessions closed.</summary>
	private void EndDrain()
	{
		if (!_draining) return;
		_draining = false;
		_drainJob?.Cancel();
		_drainJob = null;
		foreach (bool fromOthers in new[] { true, false })
		{
			if (_transcripts.TryGetValue(fromOthers, out SonioxTranscript? transcript) && transcript.FinishSettled() is { } sentence)
				FinishSentence(sentence, fromOthers);
		}
		foreach (Caption current in _captions.Values.ToList()) FinishCaption(current.Id);
		_captions.Clear();
		CloseSoniox();
		BillLive();
		_store.Save(_meeting);
		Notify();
	}

	/// <summary>
	/// The microphone's echo cancelling, which keeps the computer's voice out of what it hears, but also
	/// favours a voice close to it: far voices in a meeting room come through weaker. Only when the
	/// computer speaks while it listens: Dịch liền, and Soniox reading the others' words aloud. Windows'
	/// microphone has none: the room is sent silence while the computer speaks.
	/// </summary>
	private bool EchoCancelling => _audio.CancelsEcho &&
		(Engine == ConversationEngine.Live || (Engine == ConversationEngine.Soniox && ReadAloud));

	/// <summary>Đọc to or Chỉ chữ chosen while listening: the microphone is opened again with or without it.</summary>
	private void CancelEchoIfNeeded()
	{
		if (!_audio.CancelsEcho) return;
		try
		{
			_audio.SetEchoCancelling(EchoCancelling);
			Log(null, EchoCancelling ? "Bật khử tiếng vọng (đọc to)" : "Tắt khử tiếng vọng: micrô nghe xa hơn");
		}
		catch (Exception error)
		{
			Problem = error is ConversationAudioException ? error.Message : "Không mở được micrô.";
		}
	}

	private void OpenSoniox()
	{
		_liveRetries = 0;
		_othersGate.Reset();
		_transcripts.Clear();
		_sonioxEntries.Clear();
		_trails.Clear();
		_origins.Clear();
		_replayFrom.Clear();
		_myVoice = new MyVoiceFilter();
		// Listening again in the same meeting: its people keep their numbers, new voices get the next.
		int numbered = _meeting.Lines.Select(line => line.Speaker).Concat(_entries.Select(entry => (string?)entry.Speaker))
			.Select(speaker => int.TryParse(speaker, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int number) ? number : 0)
			.DefaultIfEmpty(0).Max();
		_roster = new SpeakerRoster(Math.Max(_roster.Count, numbered));
		_sonioxLags = new SonioxLags(Now());
		_sonioxToVietnamese = MakeSoniox(Vi);
		// Start the other stream only on the first push-to-talk turn.
	}

	/// <summary>
	/// Everything the others say is translated into Vietnamese; the user's words into the partners'
	/// language. Soniox hears any language, so it is told which to expect only as a hint. The room's
	/// session tells its speakers apart.
	/// </summary>
	private SonioxSession? MakeSoniox(string target)
	{
		string key = _keys?.Soniox ?? "";
		if (key.Length == 0) return null;
		bool room = target == Vi;
		string partner = SonioxEvent.LanguageCode(Partner.Code);
		string[] hints = room ? new[] { partner, Vi } : new[] { Vi };
		// The trade's terms in the partners' language: theirs to hear in the room, the user's Vietnamese in theirs.
		var about = SonioxEvent.About(TradeOn, Topic, _settings.Profile);
		var session = new SonioxSession(key, target, hints, _settings.GlossaryText ?? "", Post, speakers: room, about: about.General,
			url: _deps.SonioxUrl, extra: TradeOn ? Trade.Pairs(room ? partner : target) : null, connect: _deps.Connect,
			background: about.Text);
		session.OnEvent = sonioxEvent => Soniox(sonioxEvent, session);
		_sonioxSent[room] = 0.0;
		_sonioxSentAt.Remove(room);
		// Soniox numbers a new session's speakers anew: the meeting's own numbers go on from the last.
		if (room)
		{
			_myVoice.NewSession();
			_roster.NewSession();
		}
		session.Open();
		// Opened again after a drop: sent at once what the one before had not settled, and what was said meanwhile.
		SoundTrail? trail = Trail(room);
		bool replays = _replayFrom.Remove(room, out double from);
		if (replays && trail != null)
		{
			List<SoundTrail.Chunk> missed = trail.Since(from);
			_origins[room] = missed.Count > 0 ? missed[0].At : trail.End;
			foreach (SoundTrail.Chunk chunk in missed)
			{
				session.Send(chunk.Data);
				_sonioxSent[room] = Sent(room) + Pcm.Seconds(chunk.Data);
				_unbilledLive += Pcm.Seconds(chunk.Data);
			}
			if (missed.Count > 0)
			{
				_sonioxSentAt[room] = Now();
				Log(null, $"Soniox nối lại: gửi lại {SpeedLog.Seconds(trail.End - Origin(room))} tiếng chưa chốt");
			}
		}
		else
		{
			_origins[room] = trail?.End ?? 0.0;
		}
		return session;
	}

	/// <summary>The session for the user's words, opened again when the partners' language changes.</summary>
	private void OpenSonioxPartner()
	{
		string code = SonioxEvent.LanguageCode(Partner.Code);
		SonioxSession? current = _sonioxToPartner;
		if (current != null && current.Target == code && current.IsOpen) return;
		_sonioxToPartner?.Close();
		_transcripts.Remove(false);
		_sonioxEntries.Remove(false);
		_sonioxToPartner = MakeSoniox(code);
	}

	/// <summary>
	/// When an OpenAI key is present, finalized sentences keep the existing GPT refinement.
	/// Speaker separation is enabled for Soniox-only meetings too.
	/// </summary>
	private bool SonioxUsesGpt => !string.IsNullOrEmpty(_apiKey);

	private SonioxTranscript NewTranscript(string target) => new(target) { Splits = true };

	private void Soniox(SonioxEvent sonioxEvent, SonioxSession session)
	{
		if (session != _sonioxToVietnamese && session != _sonioxToPartner) return;
		bool fromOthers = session == _sonioxToVietnamese;
		switch (sonioxEvent)
		{
			case SonioxEvent.Tokens tokens:
				SonioxTokens(tokens.Items, session, fromOthers);
				break;
			case SonioxEvent.Processed processed:
				if (fromOthers) NoteProcessed(processed.FinalMs, processed.TotalMs);
				break;
			case SonioxEvent.Finished:
				if (_draining)
				{
					_drained.Add(fromOthers);
					if (_drained.Count == 2) EndDrain();
				}
				break;
			case SonioxEvent.Failed failed:
				switch (failed.Code)
				{
					case 401:
						Problem = "Key Soniox không dùng được. Kiểm tra lại trong Cài đặt › Soniox.";
						Stop();
						break;
					case 402:
					case 429:
						Problem = "Tài khoản Soniox hết tiền hoặc đang bị giới hạn. Nạp thêm ở console.soniox.com.";
						Stop();
						break;
					// Stopped, its last words still coming in: nothing is opened again.
					case -1:
						if (_running) Problem = "Mất kết nối. Đang nối lại…";
						break;
					default:
						Problem = failed.Message.Length == 0 ? $"Soniox gặp lỗi ({failed.Code})." : "Soniox: " + Masked(failed.Message);
						break;
				}
				break;
			case SonioxEvent.Closed:
				SonioxClosed(session, fromOthers);
				break;
		}
	}

	private void SonioxTokens(IReadOnlyList<SonioxToken> tokens, SonioxSession session, bool fromOthers)
	{
		_liveRetries = 0;
		if (_problem?.StartsWith("Mất kết nối", StringComparison.Ordinal) == true) Problem = null;
		_transcripts.TryGetValue(fromOthers, out SonioxTranscript? known);
		// Nothing new, nothing guessed to take back.
		if (tokens.Count == 0 && known?.ShowsGuess != true) return;
		SonioxTranscript transcript = known ?? (_transcripts[fromOthers] = NewTranscript(session.Target));
		// The user's own words out first, so only the others' voices are numbered.
		IReadOnlyList<SonioxToken> heard = fromOthers ? _roster.Number(_myVoice.Filter(tokens, Origin(true))) : tokens;
		List<SonioxTranscript.Sentence> finished = transcript.Take(heard);
		// How far the words Soniox settled are behind the sound sent to it.
		double? lag = transcript.SettledEnd is double settled ? Sent(fromOthers) - settled : null;
		foreach (SonioxTranscript.Sentence sentence in finished) FinishSentence(sentence, fromOthers, lag);
		ShowPreviews(transcript.Previews, fromOthers);
		SonioxTranscript.Sentence current = transcript.Current;
		// Cut by GPT's sentences, a piece of translation no sentence took is not shown on its own.
		if (transcript.Splits ? current.Text.Length > 0 : !current.IsEmpty)
		{
			ShowSentence(current, fromOthers);
		}
		else if (_captions.TryGetValue(fromOthers, out Caption? caption) && Find(caption.Id)?.State == ConversationEntryState.Preview)
		{
			// Words guessed, then taken back (or taken out as the user's): nothing of them is kept.
			_captions.Remove(fromOthers);
			_heardTimes.Remove(caption.Id);
			Remove(caption.Id);
		}
		if (fromOthers) TranslateAhead();
		// <fin> can precede delayed translation tokens. Only finished:true or a closed
		// connection completes draining; keep accepting the remaining final response.

	}

	private void SonioxClosed(SonioxSession session, bool fromOthers)
	{
		if (_draining)
		{
			_drained.Add(fromOthers);
			if (_drained.Count == 2) EndDrain();
			return;
		}
		if (!_running || Engine != ConversationEngine.Soniox) return;
		// Dropped (network, a time limit): what it settled stays, and it is opened again at once (then a few
		// more times, waiting longer), sent again what it had not settled. Let go of at once, so a second word
		// of it closing opens nothing more.
		session.Close();
		_transcripts.TryGetValue(fromOthers, out SonioxTranscript? transcript);
		_replayFrom[fromOthers] = Origin(fromOthers) + (transcript?.SettledEnd ?? 0.0);
		if (transcript?.FinishSettled() is { } settled) FinishSentence(settled, fromOthers);
		_transcripts.Remove(fromOthers);
		_sonioxEntries.Remove(fromOthers);
		if (fromOthers) _sonioxToVietnamese = null; else _sonioxToPartner = null;
		Log(null, "Soniox mất kết nối, nối lại");
		_liveRetries += 1;
		if (_liveRetries > ReconnectDelays.Length)
		{
			Problem = "Không nối lại được Soniox. Kiểm tra mạng rồi bấm Nghe để nghe lại.";
			Stop();
			return;
		}
		long wait = (long)(ReconnectDelays[_liveRetries - 1] * 1000);
		Launch(async token =>
		{
			if (wait > 0) await Delay(wait, token);
			if (!_running || Engine != ConversationEngine.Soniox) return;
			if (fromOthers)
			{
				_sonioxToVietnamese ??= MakeSoniox(Vi);
			}
			else
			{
				OpenSonioxPartner();
			}
		});
	}

	/// <summary>The sentence being said, word by word as Soniox hears and translates it.</summary>
	private string ShowSentence(SonioxTranscript.Sentence sentence, bool fromOthers)
	{
		long now = Millis();
		string speaker = fromOthers ? sentence.Speaker : "";
		if (_captions.TryGetValue(fromOthers, out Caption? current) && Find(current.Id) is { } shown)
		{
			bool grew = shown.Text != sentence.Text;
			string translation = fromOthers ? ShownTranslation(current.Id, sentence) : sentence.Translation;
			Update(current.Id, it =>
			{
				it.Text = sentence.Text;
				it.Translation = translation;
				if (sentence.Language.Length > 0) it.Language = sentence.Language;
				if (speaker.Length > 0) it.Speaker = speaker;
			});
			// When its words last changed: how long the speaker has said nothing more.
			_captions[fromOthers] = new Caption(current.Id, grew ? now : current.Last);
			if (fromOthers) NoteSeen(current.Id, sentence);
			NoteHeard(current.Id, sentence, fromOthers);
			return current.Id;
		}
		var entry = new Entry(Guid.NewGuid().ToString(), now, !fromOthers,
			sentence.Language.Length == 0 && !fromOthers ? Vi : sentence.Language, sentence.Text, sentence.Translation,
			fromOthers ? Vi : Partner.Code, ConversationEntryState.Preview, speaker);
		_entries.Add(entry);
		// Someone started a sentence: by its end, GPT's connection is open.
		if (SonioxUsesGpt) _deps.WarmUp();
		_captions[fromOthers] = new Caption(entry.Id, now);
		if (fromOthers) NoteSeen(entry.Id, sentence);
		NoteHeard(entry.Id, sentence, fromOthers);
		Notify();
		return entry.Id;
	}

	/// <summary>When the room sentence's newest words came: how long a word has waited for its translation.</summary>
	private void NoteSeen(string id, SonioxTranscript.Sentence sentence)
	{
		if (!SonioxUsesGpt || sentence.EndMs is not int end) return;
		if (!_ahead.TryGetValue(id, out Ahead? state))
		{
			state = new Ahead();
			_ahead[id] = state;
		}
		if (end > (state.Seen.Count > 0 ? state.Seen[^1].End : int.MinValue)) state.Seen.Add((end, Now()));
	}

	/// <summary>
	/// What a room sentence shows of its translation: Soniox's, or GPT's asked ahead once it has come
	/// further, and then until Soniox's has come well past it (the text does not jump between the two as
	/// each comes a little further).
	/// </summary>
	private string ShownTranslation(string id, SonioxTranscript.Sentence sentence)
	{
		if (!_ahead.TryGetValue(id, out Ahead? state)) return sentence.Translation;
		state.SonioxTranslation = sentence.Translation;
		state.SonioxCovered = sentence.CoveredMs;
		return Shown(state);
	}

	private static string Shown(Ahead state)
	{
		string soniox = state.SonioxTranslation ?? "";
		AheadAnswer? answer = state.Answer;
		if (answer == null) return soniox;
		int reached = state.SonioxCovered ?? int.MinValue;
		if (state.Showing)
		{
			if (reached > answer.EndMs + AheadMargin) state.Showing = false;
		}
		else if (soniox.Length == 0 || answer.EndMs > reached)
		{
			state.Showing = true;
		}
		return state.Showing ? answer.Translation : soniox;
	}

	/// <summary>
	/// The room's sentence being said is given to GPT to translate (see `Ahead`): once its first word
	/// without a translation has waited `AheadWait` on the screen, as soon as more is said while GPT's
	/// translation is the one shown, or when the speaker pauses (its translation is then ready if the
	/// sentence ends there). One question at a time; Luna, the quick one, whatever the final's model.
	/// </summary>
	private void TranslateAhead()
	{
		if (!_running || Engine != ConversationEngine.Soniox || !SonioxUsesGpt) return;
		string apiKey = _apiKey!;
		if (!_captions.TryGetValue(true, out Caption? caption)) return;
		if (!_ahead.TryGetValue(caption.Id, out Ahead? state)) return;
		if (state.Asked != null || state.Asks >= AheadAsks) return;
		if (!_transcripts.TryGetValue(true, out SonioxTranscript? transcript)) return;
		Entry? entry = Find(caption.Id);
		if (entry == null || entry.State != ConversationEntryState.Preview) return;
		SonioxTranscript.Sentence sentence = transcript.Current;
		string text = sentence.Text.Trim();
		if (sentence.EndMs is not int end) return;
		if (text.Length == 0 || text == state.Answer?.Text || sentence.Language == Vi) return;
		int reached = Math.Max(sentence.CoveredMs ?? int.MinValue, state.Answer?.EndMs ?? int.MinValue);
		double waited = 0.0;
		foreach ((int seenEnd, double at) in state.Seen)
		{
			if (seenEnd <= reached) continue;
			waited = Now() - at;
			break;
		}
		// At a pause the answer is asked for the sentence's final translation (when made with Luna too).
		bool paused = transcript.Ended && !transcript.HasGuess && (QualityModel == AppSettings.LunaModel || reached < end);
		if (!paused && waited < AheadWait && !(state.Showing && end > reached)) return;
		state.Asked = text;
		state.Asks += 1;
		_sonioxLags.Asks += 1;
		string id = caption.Id;
		SpokenContext context = SpokenContextOf(entry);
		SpokenProfile user = SpokenProfile.Of(_settings);
		var translate = _deps.Translate;
		double began = Now();
		// A connection that hangs does not hold it up: the question is given up, and asked again.
		state.Job = Launch(async token =>
		{
			SpokenTranslation? translation;
			using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
			{
				limit.CancelAfter(AheadPatience);
				try
				{
					translation = await Detached(translate(apiKey, text, ConversationLanguage.Vietnamese, context, user,
						AppSettings.LunaModel, false, limit.Token));
				}
				catch (OperationCanceledException) when (token.IsCancellationRequested)
				{
					throw;
				}
				catch (Exception)
				{
					translation = null;
				}
			}
			AnsweredAhead(id, text, end, translation, Now() - began);
		});
	}

	private void AnsweredAhead(string id, string text, int endMs, SpokenTranslation? translation, double seconds)
	{
		if (!_ahead.TryGetValue(id, out Ahead? state)) return;
		state.Asked = null;
		state.Job = null;
		if (translation == null || translation.Text.Length == 0) return;
		Charge(cost => cost.Used(translation.Usage, AppSettings.LunaModel));
		_sonioxLags.Answers += 1;
		_sonioxLags.Answering += seconds;
		// Asked for fewer words than an answer already in: not kept.
		if (endMs >= (state.Answer?.EndMs ?? int.MinValue)) state.Answer = new AheadAnswer(translation.Text, text, endMs);
		string shown = Shown(state);
		Entry? entry = Find(id);
		if (entry != null && entry.State is ConversationEntryState.Preview or ConversationEntryState.Translating && entry.Translation != shown)
		{
			Update(id, it => it.Translation = shown);
			if (state.Showing) NoteAhead(id, endMs);
		}
		TranslateAhead();
	}

	/// <summary>
	/// GPT's translation asked while the sentence was being said, when it is of exactly its words, and by
	/// the model its translation is made with: waited for when still coming.
	/// </summary>
	private async Task<string?> AheadTranslation(Entry entry, string model)
	{
		if (entry.Mine || model != AppSettings.LunaModel) return null;
		if (!_ahead.TryGetValue(entry.Id, out Ahead? state)) return null;
		if (state.Answer?.Text != entry.Text && state.Asked == entry.Text && state.Job is { } job) await job.Done;
		if (!_ahead.TryGetValue(entry.Id, out state) || state.Answer is not { } answer) return null;
		return answer.Text == entry.Text ? answer.Translation : null;
	}

	/// <summary>
	/// When a Soniox sentence was said (`Now()`'s clock), from where its words are in the sound sent: the
	/// sound goes as it is heard, so the end of what was sent was said when it was sent (after Dừng, nothing
	/// more is).
	/// </summary>
	private (double From, double To) SaidTime(SonioxTranscript.Sentence sentence, bool fromOthers)
	{
		double now = _sonioxSentAt.TryGetValue(fromOthers, out double at) ? at : Now();
		double sent = Sent(fromOthers);
		double to = sentence.EndMs is int end ? now - (sent - end / 1000.0) : now;
		double from = sentence.StartMs is int start ? now - (sent - start / 1000.0) : to - 3;
		return (Math.Min(from, to), to);
	}

	/// <summary>
	/// When a Soniox sentence was said, and how soon after its first word its words and its first
	/// translation showed (in the session's sound: Soniox's lag and the app's together).
	/// </summary>
	private void NoteHeard(string id, SonioxTranscript.Sentence sentence, bool fromOthers)
	{
		double sent = Sent(fromOthers);
		if (!_heardTimes.TryGetValue(id, out HeardTime? times))
		{
			times = new HeardTime();
			_heardTimes[id] = times;
		}
		if (times.Start == null && sentence.StartMs is int start) times.Start = start / 1000.0;
		if (sentence.EndMs is int endMs)
		{
			double end = endMs / 1000.0;
			// A word said after all those shown before: how late it came.
			if (end > (times.Newest ?? -1.0))
			{
				times.WordsLate = Math.Max(times.WordsLate, sent - end);
				times.Newest = end;
			}
			times.End = end;
		}
		if (sentence.CoveredMs is int coveredMs)
		{
			double covered = coveredMs / 1000.0;
			if (covered > (times.Covered ?? -1.0))
			{
				times.SonioxLate = Math.Max(times.SonioxLate, sent - covered);
				times.Covered = covered;
			}
		}
		if (times.Start is not double first) return;
		if (times.Shown == null && sentence.Text.Length > 0) times.Shown = sent - first;
		if (times.Translated == null && sentence.Translation.Length > 0) times.Translated = sent - first;
	}

	/// <summary>GPT's translation ahead shows: how late after the words it reaches.</summary>
	private void NoteAhead(string id, int endMs)
	{
		if (!_heardTimes.TryGetValue(id, out HeardTime? times)) return;
		double sent = Sent(true);
		times.GptLate = Math.Max(times.GptLate ?? 0.0, sent - endMs / 1000.0);
		if (times.Translated == null && times.Start is double start) times.Translated = sent - start;
	}

	/// <summary>The room's session told how far it has heard and settled: every half minute, how far behind it was, in the speed log.</summary>
	private void NoteProcessed(int finalMs, int totalMs)
	{
		double heard = Sent(true) - totalMs / 1000.0;
		double settled = (totalMs - finalMs) / 1000.0;
		SonioxLags lags = _sonioxLags;
		lags.Count += 1;
		lags.Heard += heard;
		lags.HeardMost = Math.Max(lags.HeardMost, heard);
		lags.Settled += settled;
		lags.SettledMost = Math.Max(lags.SettledMost, settled);
		if (Now() - lags.Since < 30) return;
		string note = $"Soniox nửa phút: nghe chậm TB {SpeedLog.Seconds(lags.Heard / lags.Count)}, tối đa " +
			$"{SpeedLog.Seconds(lags.HeardMost)} · chốt chậm TB {SpeedLog.Seconds(lags.Settled / lags.Count)}, tối đa " +
			$"{SpeedLog.Seconds(lags.SettledMost)} · GPT dịch trước {lags.Asks} lần";
		if (lags.Answers > 0) note += $", trả lời TB {SpeedLog.Seconds(lags.Answering / lags.Answers)}";
		Log(null, note);
		_sonioxLags = new SonioxLags(Now());
	}

	/// <summary>
	/// A sentence ended. With an OpenAI key it is translated again by GPT, with the meeting's latest
	/// sentences and the glossary (Soniox's own translation shows meanwhile), then kept and read aloud
	/// (the user's always, the others' with Đọc to). Without one, Soniox's is kept.
	/// </summary>
	private void FinishSentence(SonioxTranscript.Sentence sentence, bool fromOthers, double? lag = null)
	{
		string id = ShowSentence(sentence, fromOthers);
		_captions.Remove(fromOthers);
		// The computer's Vietnamese voice heard again through the microphone.
		var (saidFrom, saidTo) = SaidTime(sentence, fromOthers);
		if (fromOthers && _echo.IsEcho(sentence.Text, saidFrom, saidTo))
		{
			Log(id, "Soniox: tiếng của máy nghe lại, bỏ");
			_heardTimes.Remove(id);
			Remove(id);
			return;
		}
		string note = "Soniox";
		if (fromOthers && sentence.Speaker.Length > 0) note += " · Người " + sentence.Speaker;
		note += $" · {(sentence.Language.Length == 0 ? "?" : sentence.Language)} · {TranscriptFilter.SyllableCount(sentence.Text)} âm tiết";
		if (lag is double late) note += " · nhận chậm " + SpeedLog.Seconds(late);
		if (_heardTimes.TryGetValue(id, out HeardTime? times))
		{
			if (times.Shown is double shown) note += " · chữ hiện sau " + SpeedLog.Seconds(shown);
			// How late after they were said the words, and the translations reaching them, came at worst.
			note += " · chữ chậm tối đa " + SpeedLog.Seconds(times.WordsLate);
			if (times.Covered != null) note += " · bản dịch Soniox chậm tối đa " + SpeedLog.Seconds(times.SonioxLate);
			if (times.GptLate is double gpt) note += " · GPT dịch trước chậm tối đa " + SpeedLog.Seconds(gpt);
		}
		if (_ahead.TryGetValue(id, out Ahead? asked) && asked.Asks > 0) note += $" · hỏi GPT dịch trước {asked.Asks} lần";
		Log(id, note);
		string language = sentence.Text.Length == 0 ? sentence.Language : LanguageOf(sentence.Text, sentence.Language);
		// A Vietnamese speaker in the room is shown as they said it.
		if (!SonioxUsesGpt || sentence.Text.Length == 0 || (fromOthers && language == Vi))
		{
			_heardTimes.Remove(id);
			if (_ahead.Remove(id, out Ahead? state)) state.Job?.Cancel();
			if (language.Length > 0) Update(id, it => it.Language = language);
			FinishCaption(id);
			if (!SonioxUsesGpt)
			{
				if (!_sonioxEntries.TryGetValue(fromOthers, out var retained)) _sonioxEntries[fromOthers] = retained = new();
				retained[sentence.Number] = id;
				while (retained.Count > 32) retained.Remove(retained.Keys.Min());
			}
			Entry? kept = Find(id);
			if (kept == null || kept.State != ConversationEntryState.Done || kept.Translation.Length == 0) return;
			if (kept.Mine || ReadAloud) SayOnce(kept);
			return;
		}
		ConversationLanguage target = fromOthers ? ConversationLanguage.Vietnamese : Partner;
		string translation = fromOthers ? ShownTranslation(id, sentence) : sentence.Translation;
		Update(id, it =>
		{
			it.Text = sentence.Text;
			it.Translation = translation;
			it.Language = language;
			it.Target = target.Code;
			it.State = ConversationEntryState.Translating;
		});
		if (fromOthers) NoteSpoken(language, sentence.Text);
		if (!_sonioxEntries.TryGetValue(fromOthers, out var numbers))
		{
			numbers = new Dictionary<int, string>();
			_sonioxEntries[fromOthers] = numbers;
		}
		numbers[sentence.Number] = id;
		int number = sentence.Number;
		Launch(async token =>
		{
			await TranslateAgain(id, target, speaks: true, token);
			// Soniox's pieces still coming for it go on to it (not to the next sentence), unseen.
			if (_sonioxEntries.TryGetValue(fromOthers, out var map) && map.TryGetValue(number, out string? known) && known == id)
				map.Remove(number);
		});
		// GPT that does not answer soon (a slow network): Soniox's translation is read meanwhile.
		if (fromOthers && !ReadAloud) return;
		Launch(async token =>
		{
			await Delay(5000, token);
			Entry? entry = Find(id);
			if (entry == null || entry.State != ConversationEntryState.Translating || entry.Translation.Length == 0 || _voiced.Contains(id)) return;
			Log(id, "GPT chưa xong sau 5 s: đọc bản dịch của Soniox");
			SayOnce(entry);
		});
	}

	/// <summary>
	/// GPT's translation of a sentence heard live (Soniox's, or a Dịch liền caption), with the meeting's
	/// latest sentences: what is shown and kept, and read aloud when `speaks` (the user's always, the
	/// others' with Đọc to). When it fails, the live translation stays.
	/// </summary>
	private async Task TranslateAgain(string id, ConversationLanguage target, bool speaks, CancellationToken token)
	{
		string? apiKey = _apiKey;
		if (string.IsNullOrEmpty(apiKey)) return;
		Entry? entry = Find(id);
		if (entry == null) return;
		// What the partners hear is the user's own words: the app's translation model.
		string model = entry.Mine ? _settings.Model : QualityModel;
		long began = Millis();
		string? early = await AheadTranslation(entry, model);
		if (early != null)
		{
			// GPT translated exactly these words while they were being said.
			Update(id, it =>
			{
				it.Translation = early;
				it.State = ConversationEntryState.Done;
			});
			Log(id, $"GPT {Name(model)} đã dịch trước, dùng ngay" + HeardNote(id, entry.Mine));
		}
		else
		{
			for (int attempt = 1; attempt <= 2; attempt++)
			{
				try
				{
					SpokenTranslation result = await GptTranslation(entry, target, model, apiKey, token);
					Charge(cost => cost.Used(result.Usage, model));
					Update(id, it =>
					{
						it.Translation = result.Text;
						it.State = ConversationEntryState.Done;
					});
					Log(id, $"GPT {Name(model)} {SpeedLog.Seconds((Millis() - began) / 1000.0)}" + HeardNote(id, entry.Mine));
					break;
				}
				catch (OperationCanceledException) when (token.IsCancellationRequested)
				{
					throw;
				}
				catch (Exception error)
				{
					// Asked once more a moment later (a busy server, a network that blinked). Meanwhile the live
					// translation goes on coming in: it was kept as it was when GPT failed, cut short.
					if (attempt == 1)
					{
						Log(id, $"GPT lỗi sau {SpeedLog.Seconds((Millis() - began) / 1000.0)}: hỏi lại sau 1,5 s");
						await Delay(1500, token);
						continue;
					}
					// The live translation that has come furthest: Soniox's once all of it is in.
					string? kept = KeptTranslation(id);
					string message = Message(error);
					Update(id, it =>
					{
						if (kept != null) it.Translation = kept;
						if (it.Translation.Length == 0)
						{
							it.State = ConversationEntryState.Failed;
							it.Problem = message;
						}
						else
						{
							it.State = ConversationEntryState.Done;
						}
					});
					Log(id, $"GPT lỗi sau {SpeedLog.Seconds((Millis() - began) / 1000.0)}: giữ bản dịch trực tiếp");
					_heardTimes.Remove(id);
				}
			}
		}
		if (_ahead.Remove(id, out Ahead? state)) state.Job?.Cancel();
		Entry? done = Find(id);
		if (done == null || done.State != ConversationEntryState.Done) return;
		Record(id);
		if (speaks && done.Translation.Length > 0 && (done.Mine || ReadAloud)) SayOnce(done);
	}

	/// <summary>
	/// Soniox's translation of the sentences GPT is still translating, as it comes (or GPT's asked ahead,
	/// while it has come further).
	/// </summary>
	private void ShowPreviews(List<SonioxTranscript.Sentence> previews, bool fromOthers)
	{
		foreach (SonioxTranscript.Sentence preview in previews)
		{
			if (!_sonioxEntries.TryGetValue(fromOthers, out var numbers) || !numbers.TryGetValue(preview.Number, out string? id)) continue;
			Entry? entry = Find(id);
			if (entry == null || (entry.State != ConversationEntryState.Translating && (SonioxUsesGpt || entry.State != ConversationEntryState.Done))) continue;
			string translation = fromOthers ? ShownTranslation(id, preview) : preview.Translation;
			if (entry.Translation == translation) continue;
			Update(id, it => it.Translation = translation);
			if (!SonioxUsesGpt && entry.State == ConversationEntryState.Done) Record(id);
			NoteHeard(id, preview, fromOthers);
		}
	}

	/// <summary>
	/// When GPT's translation of a finished sentence failed: of the live translations, the one reaching
	/// furthest into it (Soniox's, once all its pieces are in), or null to keep what shows.
	/// </summary>
	private string? KeptTranslation(string id)
	{
		if (!_ahead.TryGetValue(id, out Ahead? state) || state.SonioxTranslation is not { } soniox) return null;
		AheadAnswer? answer = state.Answer;
		if (answer != null && (soniox.Length == 0 || answer.EndMs > (state.SonioxCovered ?? int.MinValue))) return answer.Translation;
		return soniox.Length == 0 ? null : soniox;
	}

	/// <summary>
	/// For the speed log, once GPT's translation of a Soniox sentence shows: how soon after its first word
	/// a translation (Soniox's, or else GPT's) first showed, and GPT's after its last word.
	/// </summary>
	private string HeardNote(string id, bool mine)
	{
		if (!_heardTimes.Remove(id, out HeardTime? times) || times.Start is not double start) return "";
		double sent = Sent(!mine);
		string note = $" · bản dịch đầu tiên sau {SpeedLog.Seconds(times.Translated ?? (sent - start))}";
		if (times.End is double end) note += $" · bản GPT sau {SpeedLog.Seconds(sent - end)} từ lúc ngừng nói";
		return note;
	}

	/// <summary>
	/// A sentence Soniox ended but whose translation never came, one paused without a full stop (or said
	/// before the user began to speak) whose speaker says nothing more, or one Soniox stopped sending words
	/// for (the connection hung): finished with what is known, after a moment.
	/// </summary>
	private void ExpireSentences()
	{
		bool turn = _talking || Millis() < _mineTailUntil;
		foreach ((bool fromOthers, Caption current) in _captions.ToList())
		{
			long quiet = Millis() - current.Last;
			_transcripts.TryGetValue(fromOthers, out SonioxTranscript? transcript);
			bool splits = transcript?.Splits == true;
			// While the user speaks, the room's Soniox hears their turn and sends no end of sentence: the
			// room's sentence ends after the quiet moment that ends a pause. Not while its words are still
			// guessed (they settle first).
			bool paused = transcript?.Ended == true || (fromOthers && turn && splits);
			long wait = !paused || transcript?.HasGuess == true ? 8000 : splits ? PauseEnds : 2000;
			if (quiet < wait) continue;
			if (transcript?.Finish() is { } sentence)
			{
				FinishSentence(sentence, fromOthers);
			}
			else
			{
				FinishCaption(current.Id);
				_captions.Remove(fromOthers);
			}
		}
	}
}
