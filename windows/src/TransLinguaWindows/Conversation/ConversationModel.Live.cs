using System;
using System.Collections.Generic;
using System.Linq;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// Dịch liền (OpenAI's live speech translation), and the sound sent to the live engines: the phones'
/// rules, and Windows' microphone, which does not take the computer's voice out of what it hears.
/// </summary>
public sealed partial class ConversationModel
{
	private LiveSession? _liveToVietnamese;
	private LiveSession? _liveToPartner;

	/// <summary>The entry being heard live, per side (true: the others'), and when its words last grew.</summary>
	private sealed record Caption(string Id, long Last);

	private readonly Dictionary<bool, Caption> _captions = new();
	/// <summary>Dịch liền's captions cut into sentences (true: the others'), and each caption's entry.</summary>
	private readonly Dictionary<bool, LiveCaptions> _liveCaptions = new();
	private readonly Dictionary<bool, Dictionary<int, string>> _liveEntries = new();
	private long _partnerTailUntil;
	/// <summary>
	/// The button just went up: the sound said just before is still on its way, and goes to the user's
	/// session until then (it went to the room's, and the user's last syllable was lost: "…được không"
	/// read as "…được", a question as a yes).
	/// </summary>
	private long _mineTailUntil;
	private int _liveRetries;
	/// <summary>Dịch liền: the others' sound is sent while someone speaks, not while the room is quiet.</summary>
	private readonly LiveGate _othersGate = new();
	/// <summary>
	/// Dịch liền's voice of the user's words, kept while the user still speaks: without echo cancelling the
	/// microphone would hear it as the user. Played as soon as the turn ends.
	/// </summary>
	private readonly List<byte[]> _heldMine = new();

	private void OpenLive()
	{
		_liveRetries = 0;
		_othersGate.Reset();
		_liveCaptions.Clear();
		_liveEntries.Clear();
		_heldMine.Clear();
		_liveToVietnamese = MakeSession(Vi);
		OpenPartnerSession();
	}

	private LiveSession? MakeSession(string code)
	{
		string? apiKey = _apiKey;
		if (string.IsNullOrEmpty(apiKey)) return null;
		var session = new LiveSession(apiKey, code, Post, _deps.Connect, _deps.LiveUrl);
		session.OnEvent = liveEvent => Live(liveEvent, session);
		session.Open();
		return session;
	}

	/// <summary>The session that speaks the partners' language, opened again when that language changes.</summary>
	private void OpenPartnerSession()
	{
		string? code = LiveSession.OutputCode(Partner.Code);
		if (code == null)
		{
			_liveToPartner?.Close();
			_liveToPartner = null;
			return;
		}
		LiveSession? current = _liveToPartner;
		if (current != null && current.Language == code && current.IsOpen) return;
		_liveToPartner?.Close();
		_liveToPartner = MakeSession(code);
	}

	private void CloseLive()
	{
		_liveToVietnamese?.Close();
		_liveToPartner?.Close();
		_liveToVietnamese = null;
		_liveToPartner = null;
		if (!_draining) CloseSoniox();
	}

	/// <summary>
	/// The microphone's sound goes to the session for whoever speaks: the user's while the button is down
	/// (and a moment after, for the sound still on its way), everyone else's otherwise. Dịch liền's room
	/// session gets silence meanwhile, so it finishes what it was saying, and is not sent a quiet room (paid
	/// by the minute sent). Soniox's room session hears everything, with GPT the user's turns too, without
	/// the user's voice (`_myVoice`): a quiet or far voice, the first syllable after a pause, a partner
	/// answering while the user speaks, are never lost, and Soniox hears for itself where a sentence ends.
	/// </summary>
	private void Stream(byte[] data, bool speech, bool audible)
	{
		if (!(_running || _draining) || !Streams(Engine)) return;
		var silent = new byte[data.Length];
		bool mine = _talking || Millis() < _mineTailUntil;
		if (mine)
		{
			SendMine(data);
		}
		else if (Engine == ConversationEngine.Live && Millis() < _partnerTailUntil)
		{
			SendMine(silent);
		}
		// The computer speaking the partners' language is not someone in the room to translate; nor is its
		// Vietnamese when no echo cancelling takes it out.
		// The computer's own sound without MSTrans's voice in it hears the others whatever MSTrans says; the
		// user's turn is a microphone's, which hears the speaker.
		bool apart = _audio.LeavesOwnVoiceOut && !mine;
		bool computerSpeaks = !apart && (_playingMine > 0 || (_playingAloud > 0 && !EchoCancelling));
		if (Engine == ConversationEngine.Soniox)
		{
			// Without GPT, Soniox's own translation of a sentence comes after its end, which Soniox sends only
			// after a quiet moment: the room is sent silence during the user's turn, as before.
			SendOthers(computerSpeaks || (mine && !SonioxUsesGpt) ? silent : data);
		}
		else
		{
			// A sound only some way above the room's noise may be what is left of the computer's own voice:
			// sent on only while the computer is silent.
			bool quiet = mine || computerSpeaks;
			bool voice = speech || (audible && _playingAloud == 0);
			foreach (byte[] chunk in _othersGate.Feed(quiet ? silent : data, voice && !quiet)) SendOthers(chunk);
		}
	}

	private void SendOthers(byte[] chunk)
	{
		if (Engine == ConversationEngine.Soniox)
		{
			TrailOf(true).Add(chunk);
			// While it is opened again, the sound waits in the trail.
			SonioxSession? session = _sonioxToVietnamese;
			if (session == null) return;
			session.Send(chunk);
			_sonioxSent[true] = Sent(true) + Pcm.Seconds(chunk);
			_sonioxSentAt[true] = Now();
		}
		else
		{
			LiveSession? session = _liveToVietnamese;
			if (session == null) return;
			session.Send(chunk);
		}
		_unbilledLive += Pcm.Seconds(chunk);
	}

	private void SendMine(byte[] chunk)
	{
		if (Engine == ConversationEngine.Soniox)
		{
			TrailOf(false).Add(chunk);
			SonioxSession? session = _sonioxToPartner;
			if (session == null) return;
			session.Send(chunk);
			_sonioxSent[false] = Sent(false) + Pcm.Seconds(chunk);
			_sonioxSentAt[false] = Now();
		}
		else
		{
			LiveSession? session = _liveToPartner;
			if (session == null) return;
			session.Send(chunk);
		}
		_unbilledLive += Pcm.Seconds(chunk);
	}

	private void Live(LiveEvent liveEvent, LiveSession session)
	{
		if (session != _liveToVietnamese && session != _liveToPartner) return;
		bool fromOthers = session == _liveToVietnamese;
		switch (liveEvent)
		{
			case LiveEvent.Ready:
				_liveRetries = 0;
				if (_problem?.StartsWith("Mất kết nối", StringComparison.Ordinal) == true) Problem = null;
				break;
			case LiveEvent.Source source:
				LiveSource(source.Delta, fromOthers);
				break;
			case LiveEvent.Target target:
				LiveTarget(target.Delta, fromOthers);
				break;
			case LiveEvent.Audio audio:
				LiveAudio(audio.Pcm, fromOthers);
				break;
			case LiveEvent.Failed failed:
				LiveFailed(failed);
				break;
			case LiveEvent.Closed:
				LiveClosed(session, fromOthers);
				break;
		}
	}

	private void LiveAudio(byte[] pcm, bool fromOthers)
	{
		if (!fromOthers)
		{
			// Without echo cancelling, the partners hear the user's words once the user has let go: played
			// while they still speak, the microphone would take the computer's voice for theirs.
			if ((!EchoCancelling || _audio.LeavesOwnVoiceOut) && (_talking || Millis() < _mineTailUntil))
			{
				_heldMine.Add(pcm);
				return;
			}
			PlayMine(pcm);
			return;
		}
		// Đọc to only, never over the user, and not a Vietnamese speaker's words again.
		if (!ReadAloud || _talking || OthersSpeakVietnamese) return;
		// Without echo cancelling, the room's live voice would be heard by the microphone as the room, and
		// the room would be sent silence while it plays: GPT's translation is read instead, in the room's
		// pauses (see `EndLiveCaption`).
		if (!EchoCancelling) return;
		// Behind a room that talks on: read faster, and past six seconds behind the sound is let go (the
		// text stays), so the voice is never far after the speaker.
		double backlog = _audio.Backlog;
		if (backlog > 6)
		{
			if (Millis() - _lastDropNote > 5000)
			{
				_lastDropNote = Millis();
				Log(null, $"Dịch liền: chậm {SpeedLog.Seconds(backlog)}, bỏ bớt tiếng đọc");
			}
			return;
		}
		_audio.SetRate(backlog > 4 ? 1.35f : backlog > 2 ? 1.2f : 1f);
		BeginAloud(false);
		_audio.Play(pcm, () => Post(() => EndAloud(false)));
	}

	private void PlayMine(byte[] pcm)
	{
		_audio.SetRate(1f);
		BeginAloud(true);
		_audio.Play(pcm, () => Post(() => EndAloud(true)));
	}

	/// <summary>The user's turn ended: what the partners are to hear of it is played once its last sound is through.</summary>
	private void PlayHeldMineAfterTail()
	{
		int generation = _speechGeneration;
		Launch(async token =>
		{
			await Delay(MineTail + 50, token);
			if (!_running || _talking || generation != _speechGeneration) return;
			List<byte[]> held = _heldMine.ToList();
			_heldMine.Clear();
			foreach (byte[] pcm in held) PlayMine(pcm);
		});
	}

	private void LiveFailed(LiveEvent.Failed failed)
	{
		string code = failed.Code;
		if (code.Contains("api_key", StringComparison.Ordinal) || code.Contains("auth", StringComparison.Ordinal) ||
			failed.Message.Contains("api key", StringComparison.OrdinalIgnoreCase))
		{
			Problem = "API key không dùng được cho Dịch liền. Kiểm tra lại trong Cài đặt.";
			Stop();
		}
		else if (code is "model_not_available" or "model_not_found")
		{
			Problem = "Key này chưa dùng được Dịch liền (gpt-realtime-translate). Dùng chế độ Chính xác.";
			Stop();
		}
		else if (code == "network")
		{
			Problem = "Mất kết nối. Đang nối lại…";
		}
		else
		{
			Problem = failed.Message.Length == 0 ? $"Dịch liền gặp lỗi ({code})." : Masked(failed.Message);
		}
	}

	private void LiveClosed(LiveSession session, bool fromOthers)
	{
		if (!_running || Engine != ConversationEngine.Live) return;
		// Dropped (network, a time limit): opened again, a few times. Let go of at once, so a second word
		// of it closing (the server's, then the socket's) opens nothing more.
		session.Close();
		if (fromOthers) _liveToVietnamese = null; else _liveToPartner = null;
		// What the dropped session was still translating will not come.
		EndLiveCaptions(all: true, sides: new[] { fromOthers });
		Log(null, "Dịch liền mất kết nối, nối lại");
		_liveRetries += 1;
		if (_liveRetries > 5)
		{
			Problem = "Không nối lại được Dịch liền. Kiểm tra mạng rồi bấm Nghe để nghe lại.";
			Stop();
			return;
		}
		Launch(async token =>
		{
			await Delay(1000, token);
			if (!_running || Engine != ConversationEngine.Live) return;
			if (fromOthers)
			{
				_liveToVietnamese ??= MakeSession(Vi);
			}
			else
			{
				OpenPartnerSession();
			}
		});
	}

	/// <summary>The sentence being heard live is Vietnamese (a Vietnamese speaker in the room).</summary>
	private bool OthersSpeakVietnamese
	{
		get
		{
			string? text = _liveCaptions.TryGetValue(true, out LiveCaptions? router) ? router.Current?.Text : null;
			if (text == null || text.Length < 12) return false;
			return IsVietnamese(text);
		}
	}

	private LiveCaptions RouterOf(bool fromOthers)
	{
		if (!_liveCaptions.TryGetValue(fromOthers, out LiveCaptions? router))
		{
			router = new LiveCaptions();
			_liveCaptions[fromOthers] = router;
		}
		return router;
	}

	/// <summary>More of what was said, live: into its caption, which may end the one before.</summary>
	private void LiveSource(string delta, bool fromOthers)
	{
		LiveCaptions router = RouterOf(fromOthers);
		LiveCaptions.Caption? ended = router.Heard(delta, Now());
		if (ended != null) EndLiveCaption(ended, fromOthers);
		if (router.Current is { } current) ShowLiveCaption(current, fromOthers);
		SettleLiveCaptions(fromOthers);
	}

	/// <summary>
	/// More of the live translation: to the caption it belongs to (one already ended, while its
	/// translation is still coming), not always to the one being heard.
	/// </summary>
	private void LiveTarget(string delta, bool fromOthers)
	{
		LiveCaptions router = RouterOf(fromOthers);
		int number = router.Translated(delta, Now());
		LiveCaptions.Caption? current = router.Current;
		if (current != null && current.Number == number)
		{
			ShowLiveCaption(current, fromOthers);
		}
		else
		{
			LiveCaptions.Caption? caption = router.Awaiting.FirstOrDefault(it => it.Number == number);
			string? id = _liveEntries.TryGetValue(fromOthers, out var numbers) && numbers.TryGetValue(number, out string? known) ? known : null;
			Entry? entry = id == null ? null : Find(id);
			if (caption != null && entry != null && entry.State is ConversationEntryState.Preview or ConversationEntryState.Translating)
			{
				string translation = caption.Translation.Trim();
				Update(entry.Id, it => it.Translation = translation);
			}
		}
		SettleLiveCaptions(fromOthers);
	}

	/// <summary>Dịch liền: the captions being heard end after a quiet moment (`all`: everything ends now).</summary>
	private void EndLiveCaptions(bool all, IEnumerable<bool>? sides = null)
	{
		foreach (bool fromOthers in sides ?? new[] { true, false })
		{
			if (!_liveCaptions.TryGetValue(fromOthers, out LiveCaptions? router)) continue;
			LiveCaptions.Caption? ended = all ? router.FinishAll(Now()) : router.Tick(Now());
			if (ended != null) EndLiveCaption(ended, fromOthers);
			SettleLiveCaptions(fromOthers);
		}
	}

	private void ShowLiveCaption(LiveCaptions.Caption caption, bool fromOthers)
	{
		string text = caption.Text.Trim();
		string translation = caption.Translation.Trim();
		if (!_liveEntries.TryGetValue(fromOthers, out var numbers))
		{
			numbers = new Dictionary<int, string>();
			_liveEntries[fromOthers] = numbers;
		}
		if (numbers.TryGetValue(caption.Number, out string? known) && Find(known) != null)
		{
			Update(known, it =>
			{
				it.Text = text;
				it.Translation = translation;
			});
			_captions[fromOthers] = new Caption(known, Millis());
			return;
		}
		var entry = new Entry(Guid.NewGuid().ToString(), Millis(), !fromOthers, fromOthers ? "" : Vi, text, translation,
			fromOthers ? Vi : Partner.Code, ConversationEntryState.Preview);
		_entries.Add(entry);
		_deps.WarmUp();
		numbers[caption.Number] = entry.Id;
		_captions[fromOthers] = new Caption(entry.Id, Millis());
		Notify();
	}

	/// <summary>
	/// A caption's words are all in (its translation may still be coming). The others' are translated
	/// again by GPT, with the meeting's latest sentences and the glossary, for the text (and, without echo
	/// cancelling, for the voice); the user's are kept as the partners heard them.
	/// </summary>
	private void EndLiveCaption(LiveCaptions.Caption caption, bool fromOthers)
	{
		if (!_liveEntries.TryGetValue(fromOthers, out var numbers) || !numbers.TryGetValue(caption.Number, out string? id)) return;
		Entry? entry = Find(id);
		if (entry == null) return;
		if (_captions.TryGetValue(fromOthers, out Caption? shown) && shown.Id == id) _captions.Remove(fromOthers);
		string text = caption.Text.Trim();
		if (!fromOthers)
		{
			Update(id, it => it.Text = text);
			return;
		}
		// A piece of translation of nothing heard: the end of a sentence already translated.
		if (text.Length == 0)
		{
			Remove(id);
			return;
		}
		string language = entry.Language.Length == 0 ? LanguageOf(text, null) : entry.Language;
		Log(id, $"Dịch liền · {language} · {TranscriptFilter.SyllableCount(text)} âm tiết · câu dài {SpeedLog.Seconds(Now() - caption.Started)}");
		Update(id, it =>
		{
			it.Text = text;
			it.Language = language;
		});
		// A Vietnamese speaker in the room: shown as they said it.
		if (language == Vi)
		{
			FinishCaption(id);
			return;
		}
		Update(id, it => it.State = ConversationEntryState.Translating);
		NoteSpoken(language, text);
		// The live voice read it already where echo cancelling let it play; otherwise GPT's is read.
		bool speaks = !EchoCancelling;
		Launch(token => TranslateAgain(id, ConversationLanguage.Vietnamese, speaks, token));
	}

	/// <summary>Captions whose live translation is all in: the user's are kept now.</summary>
	private void SettleLiveCaptions(bool fromOthers)
	{
		if (!_liveCaptions.TryGetValue(fromOthers, out LiveCaptions? router)) return;
		foreach (LiveCaptions.Caption caption in router.TakeReleased())
		{
			if (!_liveEntries.TryGetValue(fromOthers, out var numbers) || !numbers.Remove(caption.Number, out string? id)) continue;
			if (fromOthers) continue;
			string text = caption.Text.Trim();
			string translation = caption.Translation.Trim();
			Update(id, it =>
			{
				it.Text = text;
				it.Translation = translation;
			});
			FinishCaption(id);
		}
	}

	/// <summary>A sentence heard live is kept as it is known (Dịch liền's caption, or Soniox's sentence without GPT).</summary>
	private void FinishCaption(string id)
	{
		if (_ahead.Remove(id, out Ahead? state)) state.Job?.Cancel();
		Entry? entry = Find(id);
		if (entry == null || entry.State != ConversationEntryState.Preview) return;
		string text = entry.Text.Trim();
		string translation = entry.Translation.Trim();
		if (text.Length == 0 && translation.Length == 0)
		{
			Remove(id);
			return;
		}
		string language = entry.Language.Length == 0 ? LanguageOf(text, null) : entry.Language;
		// A Vietnamese speaker in the room: the "translation" is the same sentence again.
		if (!entry.Mine && language == Vi) translation = "";
		Update(id, it =>
		{
			it.Text = text;
			it.Translation = translation;
			it.Language = language;
			it.State = ConversationEntryState.Done;
		});
		if (!entry.Mine) NoteSpoken(language, text);
		Record(id);
	}
}
