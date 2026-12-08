using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

/// <summary>Reading aloud (the phones' rules), with Windows' voice besides OpenAI's and Google's.</summary>
public sealed partial class ConversationModel
{
	private Job? _speechChain;
	/// <summary>Counts the times what was being read (and waiting to be) was let go of.</summary>
	private int _speechGeneration;
	private int _playingAloud;
	private int _playingMine;
	/// <summary>Voices already made: Đọc lại plays them at once, without paying again.</summary>
	private readonly VoiceCache _voiceCache = new();
	private Job? _aloneTask;
	/// <summary>Entries already read aloud: one read from Soniox's translation is not read again for GPT's.</summary>
	private readonly HashSet<string> _voiced = new();
	/// <summary>Counts the others' sentences queued to be read, so one can tell how many wait behind it.</summary>
	private int _theirsQueued;
	/// <summary>Counts the user's sentences given to be read: an older sentence of the others' is not read before them.</summary>
	private int _mineQueued;
	private long _lastDropNote;
	/// <summary>Languages Windows has no voice for, told once in the speed log.</summary>
	private readonly HashSet<string> _windowsVoiceMissing = new();

	/// <summary>Made by OpenAI with the OpenAI key, and paid by the minute (Windows' and Google's are not).</summary>
	internal static bool IsOpenAiVoice(ConversationVoice voice) => voice is ConversationVoice.OpenAi or ConversationVoice.OpenAiMale;

	internal static string? GoogleName(ConversationVoice voice) => voice switch
	{
		ConversationVoice.GoogleFemale => GoogleVoice.Female,
		ConversationVoice.GoogleMale => GoogleVoice.Male,
		_ => null,
	};

	private static string OpenAiName(ConversationVoice voice) => voice == ConversationVoice.OpenAiMale ? "cedar" : "marin";

	/// <summary>
	/// The others' words are read once the room pauses, like an interpreter: always with Chính xác (it
	/// stops listening while it reads), and with every engine on a microphone that does not take the
	/// computer's voice out of what it hears (the room is sent silence while it reads).
	/// </summary>
	private bool WaitsForPause => Engine == ConversationEngine.Accurate || !EchoCancelling;

	/// <summary>
	/// Each translation is fetched as soon as it is ready and read after the one before, in the order the
	/// sentences were said (`entry`: one translated sooner waits a little for those said before it on the
	/// same side). `mine`: the user's words, in the partners' language; otherwise the others', in
	/// Vietnamese. `requested`: Đọc lại, read at once, even in Chỉ chữ and without waiting for a pause.
	/// </summary>
	private void Say(string text, bool mine, ConversationLanguage language, bool requested = false, string? entry = null)
	{
		string? apiKey = _apiKey;
		if (apiKey == null || !_running) return;
		// Counted at once, not once queued: the others' sentence that waits for it must not go first meanwhile.
		if (mine && !requested) _mineQueued += 1;
		int generation = _speechGeneration;
		long ready = Millis();
		VoiceStream sound = VoiceTask(text, Voice, language, apiKey);
		if (entry == null)
		{
			QueueSpeech(sound, text, mine, requested, generation, ready, null);
			return;
		}
		Launch(async token =>
		{
			await WaitForEarlier(entry, token);
			QueueSpeech(sound, text, mine, requested, generation, ready, entry);
		});
	}

	/// <summary>Read aloud once: a sentence read from Soniox's translation is not read again when GPT's comes.</summary>
	private void SayOnce(Entry entry)
	{
		if (!_voiced.Add(entry.Id)) return;
		Say(entry.Translation, entry.Mine, ConversationLanguage.OfCode(entry.Target), entry: entry.Id);
	}

	/// <summary>Read after what is already queued (unless the queue was dropped meanwhile).</summary>
	private void QueueSpeech(VoiceStream sound, string text, bool mine, bool requested, int generation, long ready, string? entry)
	{
		if (generation != _speechGeneration) return;
		int serial = 0;
		int mineBefore = _mineQueued;
		if (!mine && !requested)
		{
			_theirsQueued += 1;
			serial = _theirsQueued;
		}
		Job? previous = _speechChain;
		_speechChain = Launch(async token =>
		{
			if (previous != null) await previous.Done;
			if (generation != _speechGeneration) return;
			await Play(sound, text, generation, mine, requested, ready, serial, mineBefore, entry, token);
		});
	}

	/// <summary>The user's words still being heard, recognised or translated: they are read before anything of the others' that waits.</summary>
	private bool MineSettling
	{
		get
		{
			foreach (Entry entry in _entries)
			{
				if (entry.Mine && entry.State is ConversationEntryState.Preview or ConversationEntryState.Recognizing
					or ConversationEntryState.Translating) return true;
			}
			return false;
		}
	}

	/// <summary>Until the sentences said shortly before `id` on its side are translated, eight seconds at most.</summary>
	private async Task WaitForEarlier(string id, CancellationToken token)
	{
		for (int attempt = 0; attempt < 80; attempt++)
		{
			int index = _entries.FindIndex(it => it.Id == id);
			if (index < 0) return;
			Entry entry = _entries[index];
			bool earlierBusy = false;
			for (int before = 0; before < index && !earlierBusy; before++)
			{
				Entry it = _entries[before];
				earlierBusy = it.Mine == entry.Mine && entry.At - it.At < 60_000 &&
					it.State is ConversationEntryState.Recognizing or ConversationEntryState.Translating;
			}
			if (!earlierBusy) return;
			await Delay(100, token);
		}
	}

	/// <summary>Read again after listening stopped: the speaker only.</summary>
	private void SayAlone(string text, ConversationLanguage language)
	{
		ConversationVoice voice = Voice;
		string apiKey = _apiKey ?? "";
		if (IsOpenAiVoice(voice) && apiKey.Length == 0)
		{
			Problem = NoOpenAi;
			return;
		}
		_aloneTask?.Cancel();
		_audio.StopAlone();
		VoiceStream sound = VoiceTask(text, voice, language, apiKey);
		_aloneTask = Launch(async token =>
		{
			byte[]? pcm = null;
			Exception? failure = null;
			try
			{
				pcm = await Detached(sound.WholeAsync(token));
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception error)
			{
				failure = error;
			}
			if (_running) return;
			if (pcm != null) _audio.PlayAlone(pcm, () => { });
			else if (failure != null && failure is not OperationCanceledException) Problem = VoiceProblem(failure);
			_store.Save(_meeting);
		});
	}

	/// <summary>The voice for `text`: the one made before, or a new one, its sound coming in as it is made.</summary>
	private VoiceStream VoiceTask(string text, ConversationVoice voice, ConversationLanguage language, string apiKey)
	{
		string key = VoiceCache.Key(text, voice.ToString(), language.Code);
		if (_voiceCache.Get(key) is { } made) return new VoiceStream(made);
		var sound = new VoiceStream();
		Launch(async token =>
		{
			try
			{
				var (pcm, paid) = await Speak(apiKey, text, voice, language, sound.Append, token);
				sound.Finish(pcm);
				_voiceCache.Put(key, pcm);
				if (paid) Charge(cost => cost.Voiced(Pcm.Seconds(pcm)));
			}
			catch (Exception error)
			{
				sound.Finish(null, error);
				if (error is OperationCanceledException && token.IsCancellationRequested) throw;
			}
		});
		return sound;
	}

	/// <summary>
	/// 24 kHz mono PCM16 of `text` (`heard` gets it as it is made), and whether it was paid for. A Google
	/// voice without its key, or for a language Google has no voice in, reads with Windows'; Windows'
	/// without a voice for the language reads with OpenAI's (when there is an OpenAI key).
	/// </summary>
	private async Task<(byte[] Pcm, bool Paid)> Speak(string apiKey, string text, ConversationVoice voice, ConversationLanguage language,
		Action<byte[]> heard, CancellationToken token)
	{
		string? google = GoogleName(voice);
		string googleKey = _keys?.Google ?? "";
		if (google != null && googleKey.Length > 0)
		{
			try
			{
				return (await Detached(_deps.GoogleVoice(googleKey, text, google, language.Code, token)), false);
			}
			catch (GoogleVoice.Failure failure) when (failure.Kind == GoogleVoice.Failure.Kinds.Unsupported)
			{
			}
			return await SpeakWindows(apiKey, text, language, heard, token);
		}
		if (!IsOpenAiVoice(voice)) return await SpeakWindows(apiKey, text, language, heard, token);
		return (await Detached(_deps.OpenAiVoice(apiKey, text, OpenAiName(voice), language, heard, token)), true);
	}

	private async Task<(byte[] Pcm, bool Paid)> SpeakWindows(string apiKey, string text, ConversationLanguage language,
		Action<byte[]> heard, CancellationToken token)
	{
		try
		{
			return (await Detached(_deps.WindowsVoice(text, language.Code, token)), false);
		}
		catch (WindowsVoice.Missing) when (apiKey.Length > 0)
		{
			// Windows rarely has a voice for the partners' language: the sentence is read, by OpenAI's voice.
			if (_windowsVoiceMissing.Add(language.Code)) Log(null, $"Windows chưa có giọng {language.Code}: đọc bằng giọng OpenAI Marin");
			return (await Detached(_deps.OpenAiVoice(apiKey, text, "marin", language, heard, token)), true);
		}
	}

	private string VoiceProblem(Exception error) => error is WindowsVoice.Missing or WindowsVoice.Failure
		? error.Message
		: $"Không đọc to được: {Message(error)} Bản dịch vẫn hiện trên màn hình.";

	/// <summary>
	/// `serial`: the others' sentence's place in the queue (0 for the user's and Đọc lại). `mineBefore`: how
	/// many of the user's sentences had been queued before it.
	/// </summary>
	private async Task Play(VoiceStream sound, string text, int generation, bool mine, bool requested, long ready, int serial,
		int mineBefore, string? entry, CancellationToken token)
	{
		// Never over the user: a translation ready while they speak waits until they let go.
		while (_talking && _running) await Delay(100, token);
		// The user's words go first (the partners wait for them): the others' sentence waits while the
		// user's are still being translated, and stays on the screen unread once one of them is queued.
		if (serial > 0)
		{
			while ((_talking || MineSettling) && _running && generation == _speechGeneration) await Delay(100, token);
			if (_mineQueued != mineBefore && generation == _speechGeneration)
			{
				Log(entry, "bỏ đọc: câu của bạn đọc trước");
				return;
			}
		}
		// Like an interpreter, the others' words are read once the room pauses. A sentence that finds no
		// pause within ten seconds of being translated gets the text only.
		if (!mine && !requested && WaitsForPause)
		{
			long latest = ready + 10_000;
			while (_hearsSpeech && _running && Millis() < latest && generation == _speechGeneration) await Delay(100, token);
			if (_hearsSpeech)
			{
				Log(entry, "bỏ đọc: phòng nói liên tục 10 s");
				return;
			}
		}
		if (!_running || generation != _speechGeneration || !(mine || requested || ReadAloud)) return;
		// Read as soon as there is enough to go on with, not once all of it is made.
		VoiceStream.Part next = sound.Sound(0);
		while (!next.Finished && next.Pcm.Length < StartingSound && _running && generation == _speechGeneration)
		{
			await Delay(20, token);
			next = sound.Sound(0);
		}
		if (!_running || generation != _speechGeneration) return;
		if (next.Pcm.Length <= 1)
		{
			Exception? error = next.Failure;
			if (error != null && error is not OperationCanceledException) Problem = VoiceProblem(error);
			return;
		}
		// A room that talks on: an old sentence is left on the screen while newer ones wait to be read,
		// and the voice reads faster while it is behind (the pitch stays).
		double behind = (Millis() - ready) / 1000.0;
		int newer = serial > 0 ? _theirsQueued - serial : 0;
		if (newer > 0 && behind > Stale)
		{
			Log(entry, $"bỏ đọc: chậm {SpeedLog.Seconds(behind)}, {newer} câu mới hơn đang chờ");
			return;
		}
		float rate = serial == 0 ? 1f
			: newer >= 2 || behind > 5 ? 1.35f
			: newer >= 1 || behind > 2.5 ? 1.2f
			: 1f;
		_audio.SetRate(rate);
		if (serial > 0)
		{
			string faster = " · nhanh " + rate.ToString("0.00", CultureInfo.InvariantCulture).Replace(".", ",") + "×";
			Log(entry, $"đọc sau {SpeedLog.Seconds(behind)}" + (rate > 1 ? faster : "") + (newer > 0 ? $" · {newer} câu chờ" : ""));
		}
		BeginAloud(mine);
		// What the room's recognizer can hear of it: with Soniox, the room is sent silence while the user's
		// words are read, and while anything is read without echo cancelling.
		bool heard = Engine != ConversationEngine.Soniox || (!mine && EchoCancelling);
		if (heard) _echo.Spoke(text, Now());
		int played = 0;
		int playing = 0;
		try
		{
			while (_running && generation == _speechGeneration)
			{
				// Whole samples only: the odd byte goes with the next part.
				int whole = next.Pcm.Length / 2 * 2;
				if (whole > 0)
				{
					played += whole;
					playing += 1;
					byte[] part = whole == next.Pcm.Length ? next.Pcm : next.Pcm.AsSpan(0, whole).ToArray();
					_audio.Play(part, () => Post(() => playing -= 1));
				}
				if (next.Finished) break;
				await Delay(20, token);
				next = sound.Sound(played);
			}
			// Until the last part has been heard (or playback was stopped).
			long heardBy = Millis() + (long)(Pcm.Seconds(played) * 1000) + 2000;
			while (playing > 0 && Millis() < heardBy) await Delay(20, token);
		}
		finally
		{
			if (heard) _echo.Stopped(Now());
			EndAloud(mine);
		}
		Exception? failure = next.Failure;
		if (failure != null && failure is not OperationCanceledException && generation == _speechGeneration) Problem = VoiceProblem(failure);
	}

	/// <summary>The button went down, or listening stopped: what is being read, or waiting to be, stops.</summary>
	private void StopSpeaking()
	{
		_speechGeneration += 1;
		_speechChain = null;
		_heldMine.Clear();
		_audio.StopPlayback();
	}

	/// <summary>
	/// The microphone hears the computer's speaker. Chính xác listens to nobody meanwhile (it would
	/// translate its own voice), nor does any engine without echo cancelling (its sentences are cut at the
	/// room's pauses, not at the computer's); Dịch liền and Soniox send silence meanwhile (see `Stream`).
	/// </summary>
	private void BeginAloud(bool mine)
	{
		_playingAloud += 1;
		if (mine) _playingMine += 1;
		_speaking = true;
		_speakingMine = _playingMine > 0;
		Listener? listener = _listener;
		// The computer's own sound without MSTrans's voice in it: the others are heard while it reads.
		if (WaitsForPause && !_audio.LeavesOwnVoiceOut && _playingAloud == 1 && listener != null) _audio.OnAudioThread(listener.Mute);
		Notify();
	}

	private void EndAloud(bool mine)
	{
		// The room's echo dies down a moment after the voice.
		Launch(async token =>
		{
			await Delay(400, token);
			_playingAloud = Math.Max(0, _playingAloud - 1);
			if (mine) _playingMine = Math.Max(0, _playingMine - 1);
			_speakingMine = _playingMine > 0;
			if (_playingAloud == 0)
			{
				_speaking = false;
				if (_listener is { } listener) _audio.OnAudioThread(listener.Unmute);
			}
			Notify();
		});
	}
}
