using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

public enum ConversationEngine { Accurate, Live, Soniox }
public enum ConversationVoice { Windows, OpenAi, GoogleFemale, GoogleMale }
public enum ConversationEntryState { Recognizing, Translating, Preview, Done, Failed }

public sealed record ConversationOptions(ConversationEngine Engine = ConversationEngine.Accurate, string PartnerCode = "auto",
	bool ReadAloud = false, ConversationVoice Voice = ConversationVoice.Windows, bool Trade = true, double Silence = 0.8);

public sealed record ConversationEntry(string Id, long At, bool Mine, string Language, string Text, string Translation,
	string Target, string? Speaker, ConversationEntryState State, string? Problem = null, bool Retryable = false);

public sealed record ConversationViewState(ConversationOptions Options, bool Running, bool Starting, bool Talking,
	bool Speaking, bool Summarizing, double Level, string? Problem, string? DetectedPartner, IReadOnlyList<ConversationEntry> Entries,
	Meeting Meeting, double Spent, bool CanStartNewMeeting, bool Settling, bool Listening, bool AccessActive);

public sealed record ConversationKeys(string OpenAi, string Soniox, string Google)
{
	internal static ConversationKeys FromSettings(AppSettings settings)
	{
		static string Pick(string own, Func<string?> owner) => string.IsNullOrWhiteSpace(own) ? owner()?.Trim() ?? "" : own.Trim();
		return new ConversationKeys(AssistantClient.ApiKey(settings), Pick(settings.SonioxKey, () => AccessService.Shared.OwnerSonioxKey),
			Pick(settings.GoogleKey, () => AccessService.Shared.OwnerGoogleKey));
	}
}

public sealed record ConversationStreamRequest(ConversationEngine Engine, string Key, string Target, bool Mine,
	string Partner, IReadOnlyDictionary<string, string> Glossary);

public sealed record ConversationDependencies
{
	public Func<bool> HasAccess { get; init; } = () => AccessService.Shared.Active;
	public Func<AppSettings, ConversationKeys> Keys { get; init; } = ConversationKeys.FromSettings;
	public Func<string, byte[], string, CancellationToken, Task<SpeechServices.Transcript>> Transcribe { get; init; } =
		(key, wav, prompt, token) => new SpeechServices(key).TranscribeAsync(wav, prompt, token);
	public Func<string, ConversationTranslationRequest, CancellationToken, Task<ConversationAnswer>> Translate { get; init; } =
		(key, request, token) => new ConversationTranslation(key).TranslateAsync(request, token);
	public Func<string, Meeting, string, CancellationToken, Task<ConversationAnswer>> Summarize { get; init; } =
		(key, meeting, model, token) => new ConversationTranslation(key).SummarizeAsync(meeting, model, token);
	public Func<string, string, ConversationLanguage, CancellationToken, Task<byte[]>> OpenAiVoice { get; init; } =
		(key, text, language, token) => new SpeechServices(key).SpeakAsync(text, "marin", language, cancel: token);
	public Func<string, string, string, string, CancellationToken, Task<byte[]>> GoogleVoice { get; init; } =
		(key, text, voice, language, token) => new GoogleVoice(key).SpeakAsync(text, voice, language, token);
	public Func<ConversationStreamRequest, IStreamingSpeech> OpenStream { get; init; } = request => request.Engine == ConversationEngine.Live
		? new LiveSession(request.Key, request.Target)
		: new SonioxSession(request.Key, request.Target, new[] { "vi", request.Partner }, !request.Mine, request.Glossary);
}

/// <summary>Owns the current meeting, microphone direction, translation work and speaker queue.</summary>
public sealed class ConversationModel : IDisposable
{
	private const int WorkLimit = 14;
	private const int WorkParallelism = 2;
	private const int RetryLimit = 8;
	private const int TalkLimit = 10 * Pcm.Rate;
	private const int MaxStreamPcm = 12 * Pcm.Rate * sizeof(short);
	private const int MaxCaption = 16_000;
	private const string NoAccess = "MSTrans chưa có quyền sử dụng. Vào Cài đặt để kiểm tra quyền truy cập.";
	private const string NoOpenAi = "Chưa có API key OpenAI. Nhập key trong Cài đặt hoặc đổi cách dịch.";
	private const string NoSoniox = "Chưa có API key Soniox. Nhập key trong Cài đặt hoặc đổi cách dịch.";
	private const string TooBusy = "Hội thoại đang xử lý nhiều câu. Chờ một chút rồi nói lại câu vừa rồi.";
	private const string NoSpeech = "Chưa nghe rõ bạn nói. Hãy giữ nút Tôi nói và nói gần micrô hơn.";
	private readonly object _gate = new();
	// Native calls and their starting checks share this lock. No native call runs with _gate held.
	private readonly object _nativeGate = new();
	private readonly IConversationAudio _audio;
	private readonly MeetingStore _store;
	private readonly ConversationDependencies _deps;
	private readonly Timer _accessTimer;
	private readonly List<ConversationEntry> _entries = new();
	private readonly List<AccurateWork> _waiting = new();
	private readonly Dictionary<string, AccurateWork> _retry = new();
	private readonly List<Playback> _playback = new();
	private readonly SampleBuffer _mine = new();
	private readonly SampleBuffer _streamLead = new();
	private readonly EchoGuard _echo = new();
	private readonly VoiceCache _voices = new();
	private AppSettings _settings;
	private ConversationOptions _options;
	private ConversationKeys _captureKeys = new("", "", "");
	private CancellationTokenSource _work = new();
	private CancellationTokenSource _sound = new();
	private Meeting _meeting = new();
	private SpeechSegmenter _segmenter = new();
	private StreamTurn? _turn;
	private int _accurateJobs;
	private int _streamJobs;
	private bool _voiceWorker;
	private bool _running;
	private bool _starting;
	private bool _talking;
	private bool _mineHeard;
	private bool _speaking;
	private bool _summarizing;
	private bool _access;
	private bool _disposed;
	private string? _problem;
	private string? _detectedPartner;
	private long _lastAt;
	private long _lastMeterUpdate;
	private long _captureVersion;
	private int _roomStreamSequence;
	private double _ignoreRoomUntil;
	private double _roomStartedAt;
	private double _level;

	private sealed record AccurateWork(string Id, short[]? Samples, double From, double To, ConversationKeys Keys, long CaptureVersion);
	private sealed record Playback(long At, string Text, string Language, bool Mine, bool Requested, byte[]? Pcm, ConversationVoice Voice, ConversationKeys Keys);

	public ConversationModel(AppSettings settings, IConversationAudio audio, MeetingStore? store = null, ConversationDependencies? dependencies = null)
	{
		_settings = settings;
		_options = ReadOptions(settings);
		_audio = audio;
		_store = store ?? new MeetingStore(MeetingStore.DefaultFolder);
		_deps = dependencies ?? new ConversationDependencies();
		_access = _deps.HasAccess();
		if (!_access) _problem = NoAccess;
		_audio.Samples += Samples;
		_audio.CaptureFailed += CaptureFailed;
		_store.StorageFailed += StorageFailed;
		_accessTimer = new Timer(_ => CheckAccess(), null, TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(500));
	}

	/// <summary>May be raised on a worker thread. Read Snapshot on the UI dispatcher.</summary>
	public event Action? Changed;

	public ConversationViewState Snapshot
	{
		get
		{
			lock (_gate)
			{
				bool settling = Settling;
				return new ConversationViewState(_options, _running, _starting, _talking, _speaking, _summarizing, _level,
					_problem, _detectedPartner, _entries.ToArray(), _meeting.CopyDeep(), _meeting.Cost?.Dollars ?? 0,
					!_running && !_starting && !settling && !_summarizing && _entries.Count > 0,
					settling, _running && !_talking && !_speaking && NowSeconds >= _ignoreRoomUntil, _access);
			}
		}
	}

	private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
	private static double NowSeconds => Now / 1000.0;
	private bool Settling => _accurateJobs > 0 || _waiting.Count > 0 || _streamJobs > 0;
	private string PartnerCode => _options.PartnerCode != "auto" ? _options.PartnerCode : _detectedPartner ??
		ConversationLanguage.Named(ConversationLanguage.FromChatCode(_settings.LastPartnerLanguage))?.Code ?? "zh";
	private bool Active(CancellationToken token) => !_disposed && !token.IsCancellationRequested && token == _work.Token && _access && _deps.HasAccess();
	private void Notify() => Changed?.Invoke();

	private static ConversationOptions ReadOptions(AppSettings settings) => new(
		settings.ConversationEngine switch { "Live" => ConversationEngine.Live, "Soniox" => ConversationEngine.Soniox, _ => ConversationEngine.Accurate },
		ConversationLanguage.Named(settings.ConversationPartner)?.Code ?? "auto", settings.ConversationReadAloud,
		settings.ConversationVoice switch
		{
			"OpenAi" => ConversationVoice.OpenAi,
			"GoogleFemale" => ConversationVoice.GoogleFemale,
			"GoogleMale" => ConversationVoice.GoogleMale,
			_ => ConversationVoice.Windows,
		}, settings.ConversationTrade, Silence(settings.ConversationSilence));

	private static double Silence(double seconds) => double.IsFinite(seconds) ? Math.Clamp(seconds, 0.4, 1.4) : 0.8;

	public void SetOptions(ConversationOptions options)
	{
		lock (_gate)
		{
			if (_disposed) return;
			if (_running || _starting || Settling) options = options with { Engine = _options.Engine, PartnerCode = _options.PartnerCode };
			_options = options with { PartnerCode = ConversationLanguage.Named(options.PartnerCode)?.Code ?? "auto", Silence = Silence(options.Silence) };
			_segmenter.Silence = _options.Silence;
			_settings.ConversationEngine = _options.Engine.ToString();
			_settings.ConversationPartner = _options.PartnerCode;
			_settings.ConversationReadAloud = _options.ReadAloud;
			_settings.ConversationVoice = _options.Voice.ToString();
			_settings.ConversationTrade = _options.Trade;
			_settings.ConversationSilence = _options.Silence;
		}
		Notify();
	}

	public void UpdateSettings(AppSettings latest)
	{
		lock (_gate)
		{
			if (_disposed) return;
			_settings = latest;
			if (!_running && !_starting && !Settling) _options = ReadOptions(latest);
		}
		CheckAccess();
		Notify();
	}

	public Task<bool> StartAsync()
	{
		CheckAccess();
		CancellationToken token;
		long version;
		bool starting;
		lock (_gate)
		{
			if (_disposed) return Task.FromResult(false);
			if (_running || _starting) return Task.FromResult(_running);
			_captureKeys = _access ? _deps.Keys(_settings) : new("", "", "");
			_problem = StartProblem();
			starting = _starting = _problem == null;
			if (!_starting) _talking = false;
			token = _work.Token;
			version = ++_captureVersion;
		}
		Notify();
		return starting ? Task.Run(() => StartNative(token, version)) : Task.FromResult(false);
	}

	private string? StartProblem()
	{
		if (!_access) return NoAccess;
		if (_talking && TalkProblem() is { } unsupported) return unsupported;
		if (_options.Engine != ConversationEngine.Soniox) return _captureKeys.OpenAi.Length == 0 ? NoOpenAi : null;
		if (_captureKeys.Soniox.Length == 0) return NoSoniox;
		return SonioxSession.Hears(PartnerCode) ? null : "Soniox chưa hỗ trợ ngôn ngữ đã chọn. Hãy dùng chế độ Chính xác.";
	}

	private bool StartNative(CancellationToken token, long version)
	{
		bool started = false;
		lock (_nativeGate)
		{
			lock (_gate)
			{
				if (!_starting || version != _captureVersion || !Active(token)) return false;
			}
			try
			{
				_audio.StartCapture();
				lock (_gate)
				{
					started = Active(token);
					if (started)
					{
						ResetRoom();
						_running = true;
						if (_meeting.Lines.Count == 0 && _entries.Count == 0) _meeting.Started = Now;
					}
				}
				if (!started) _audio.StopCapture();
			}
			catch (Exception error)
			{
				_audio.StopCapture();
				lock (_gate) _problem = error is ConversationAudioException ? error.Message :
					"Không mở được micrô. Hãy kiểm tra thiết bị và quyền micrô trong Cài đặt Windows.";
			}
			finally
			{
				lock (_gate)
				{
					_starting = false;
					if (!started) _talking = false;
				}
			}
		}
		Notify();
		return started;
	}

	/// <summary>Stops capture and lets work already spoken settle into the current meeting.</summary>
	public void Stop()
	{
		lock (_nativeGate)
		{
			bool stopCapture;
			lock (_gate)
			{
				if (_disposed) return;
				stopCapture = _running;
				if (_running || _starting)
				{
					if (_running)
					{
						if (_talking) FinishMine(); else FinishRoom();
					}
					_captureVersion++;
					_running = _starting = _talking = false;
					_level = 0;
					_store.Save(_meeting);
				}
			}
			if (stopCapture) _audio.StopCapture();
			StopSound();
		}
		Notify();
	}

	/// <summary>Immediately discards unsettled work, stops audio, and invalidates every late callback.</summary>
	public void Cancel() => Abort(null, disposing: false);

	public void CheckAccess()
	{
		bool allowed = _deps.HasAccess();
		if (!allowed)
		{
			lock (_gate)
			{
				if (_disposed || !_access) return;
			}
			Abort(NoAccess, disposing: false, accessLost: true);
			return;
		}
		lock (_gate)
		{
			if (_disposed || _access) return;
			_access = true;
			if (_problem == NoAccess) _problem = null;
		}
		Notify();
	}

	private void CaptureFailed()
	{
		long version;
		lock (_gate)
		{
			if (_disposed || (!_running && !_starting)) return;
			version = _captureVersion;
		}
		_ = Task.Run(() => Abort("Micrô đã ngắt kết nối. Kiểm tra thiết bị rồi bấm Nghe để thử lại.", disposing: false, captureVersion: version));
	}

	private void StorageFailed()
	{
		lock (_gate)
		{
			if (_disposed || !_access) return;
			_problem = _store.LastError;
		}
		Notify();
	}

	private void Abort(string? message, bool disposing, bool accessLost = false, long? captureVersion = null)
	{
		lock (_nativeGate)
		{
			CancellationTokenSource old;
			bool stopCapture;
			lock (_gate)
			{
				if (_disposed || (accessLost && !_access) || (captureVersion != null && captureVersion != _captureVersion)) return;
				_disposed = disposing;
				if (accessLost) _access = false;
				stopCapture = _running;
				old = _work;
				_work = new CancellationTokenSource();
				_waiting.Clear();
				_retry.Clear();
				_accurateJobs = 0;
				_streamJobs = 0;
				_captureVersion++;
				_captureKeys = new ConversationKeys("", "", "");
				_running = _starting = _talking = _summarizing = false;
				_level = 0;
				_problem = _access ? message : NoAccess;
				_turn?.Input.Writer.TryComplete();
				_turn = null;
				_mine.Clear();
				_entries.RemoveAll(entry => entry.State is ConversationEntryState.Recognizing or ConversationEntryState.Translating or ConversationEntryState.Preview);
				for (int index = 0; index < _entries.Count; index++)
					if (_entries[index].Retryable) _entries[index] = _entries[index] with { Retryable = false };
				_store.Save(_meeting);
			}
			old.Cancel();
			old.Dispose();
			if (stopCapture) _audio.StopCapture();
			StopSound();
			if (disposing)
			{
				_accessTimer.Dispose();
				_audio.Samples -= Samples;
				_audio.CaptureFailed -= CaptureFailed;
				_store.StorageFailed -= StorageFailed;
				_audio.Dispose();
				_work.Dispose();
				_sound.Dispose();
			}
		}
		if (disposing) _store.Flush(); else Notify();
	}

	public void Dispose() => Abort(null, disposing: true);

	public void BeginTalk()
	{
		bool start = false;
		bool accepted = false;
		lock (_nativeGate)
		{
			lock (_gate)
			{
				if (_disposed || _talking) return;
				_problem = !_deps.HasAccess() ? NoAccess : TalkProblem();
				if (_problem == null)
				{
					start = !_running && !_starting;
					accepted = true;
					if (_running) FinishRoom();
					_mine.Clear();
					_mineHeard = false;
					_talking = true;
				}
			}
			if (accepted) StopSound();
		}
		Notify();
		if (start) _ = StartAsync(); else CheckAccess();
	}

	private string? TalkProblem()
	{
		bool supported = _options.Engine switch
		{
			ConversationEngine.Live => LiveSession.OutputCode(PartnerCode) != null,
			ConversationEngine.Soniox => SonioxSession.Hears(PartnerCode),
			_ => true,
		};
		return supported ? null : "Cách dịch này chưa hỗ trợ ngôn ngữ đối tác. Hãy dùng chế độ Chính xác.";
	}

	public void EndTalk()
	{
		lock (_gate)
		{
			if (_disposed || !_talking) return;
			if (_running) FinishMine();
			_talking = false;
			ResetRoom();
			PumpVoice();
		}
		Notify();
	}

	private void ResetRoom()
	{
		_segmenter = new SpeechSegmenter(_options.Silence, 10);
		_roomStartedAt = NowSeconds;
		_streamLead.Clear();
	}

	private void Samples(short[] samples)
	{
		if (samples.Length == 0) return;
		if (!_deps.HasAccess()) { _ = Task.Run(CheckAccess); return; }
		bool show;
		lock (_gate)
		{
			if (_disposed || !_running || !_access) return;
			_level = Math.Clamp((Pcm.Dbfs(samples) + 60) / 45, 0, 1);
			int entries = _entries.Count;
			if (_talking)
			{
				CaptureMine(samples);
			}
			else if (!_speaking && NowSeconds >= _ignoreRoomUntil)
			{
				if (_options.Engine == ConversationEngine.Accurate)
				{
					foreach (SpeechSegmenter.Utterance ended in _segmenter.Push(samples)) QueueRoom(ended);
				}
				else CaptureStreamRoom(samples);
			}
			PumpVoice();
			long tick = Environment.TickCount64;
			show = entries != _entries.Count || tick - _lastMeterUpdate >= 100;
			if (show) _lastMeterUpdate = tick;
		}
		if (show) Notify();
	}

	private void QueueRoom(SpeechSegmenter.Utterance utterance)
	{
		double from = _roomStartedAt + utterance.Start;
		QueueAccurate(utterance.Samples, false, from, from + utterance.Duration);
	}

	private void FinishRoom()
	{
		if (_options.Engine == ConversationEngine.Accurate && _segmenter.Flush() is { } utterance) QueueRoom(utterance);
		EndStreamTurn();
	}

	private void CaptureMine(short[] samples)
	{
		if (_options.Engine != ConversationEngine.Accurate)
		{
			if (_turn == null)
			{
				_mine.Append(samples);
				int bufferLimit = Pcm.Rate / 4;
				if (_mine.Size > bufferLimit) _mine.RemoveFirst(_mine.Size - bufferLimit);
				if (_mine.Size < Pcm.Rate / 8 || !HasVoice(_mine.ToArray())) return;
				StartStreamTurn(true, _mine.ToArray());
				_mineHeard |= _turn != null;
				_mine.Clear();
				return;
			}
			AddStreamSamples(_turn, samples);
			if (_turn?.Frames >= TalkLimit) EndStreamTurn();
			return;
		}
		_mine.Append(samples);
		if (_mine.Size < TalkLimit) return;
		int splitAt = SpeechSegmenter.Split(_mine.Array, _mine.Size);
		RecordMine(_mine.ToArray(0, splitAt));
		_mine.RemoveFirst(splitAt);
	}

	private void FinishMine()
	{
		if (_options.Engine == ConversationEngine.Accurate) RecordMine(_mine.ToArray());
		EndStreamTurn();
		_mine.Clear();
		if (!_mineHeard && _problem == null) _problem = NoSpeech;
	}

	private void RecordMine(short[] samples)
	{
		if (samples.Length < Pcm.Rate / 3 || !HasVoice(samples)) return;
		double to = NowSeconds;
		QueueAccurate(samples, true, to - samples.Length / (double)Pcm.Rate, to);
		_mineHeard = true;
	}

	private static bool HasVoice(short[] samples)
	{
		int loud = 0;
		for (int start = 0; start + SpeechSegmenter.Frame <= samples.Length; start += SpeechSegmenter.Frame)
		{
			if (Pcm.Dbfs(samples, start, start + SpeechSegmenter.Frame) > -49 && ++loud >= 3) return true;
		}
		return false;
	}

	private ConversationEntry NewEntry(bool mine, string target, ConversationEntryState state)
	{
		_lastAt = Math.Max(Now, _lastAt + 1);
		var entry = new ConversationEntry(Guid.NewGuid().ToString(), _lastAt, mine, mine ? "vi" : "", "", "", target, null, state);
		_entries.Add(entry);
		return entry;
	}

	private ConversationEntry? Find(string id) => _entries.Find(entry => entry.Id == id);

	private void SetEntry(ConversationEntry entry)
	{
		int index = _entries.FindIndex(existing => existing.Id == entry.Id);
		if (index >= 0) _entries[index] = entry;
	}

	private void QueueAccurate(short[] samples, bool mine, double from, double to)
	{
		if (!MakeWorkSpace(mine)) return;
		var entry = NewEntry(mine, mine ? PartnerCode : "vi", ConversationEntryState.Recognizing);
		Queue(new AccurateWork(entry.Id, samples, from, to, _captureKeys, _captureVersion), mine);
	}

	private bool MakeWorkSpace(bool mine)
	{
		if (_waiting.Count + _accurateJobs < WorkLimit) return true;
		_problem = TooBusy;
		if (!mine) return false;
		int index = _waiting.FindLastIndex(item => Find(item.Id) is { Mine: false });
		if (index < 0) return false;
		string dropped = _waiting[index].Id;
		_waiting.RemoveAt(index);
		_entries.RemoveAll(entry => entry.Id == dropped);
		return true;
	}

	private void Queue(AccurateWork work, bool mine)
	{
		int index = mine ? _waiting.FindIndex(item => Find(item.Id) is { Mine: false }) : -1;
		_waiting.Insert(index < 0 ? _waiting.Count : index, work);
		PumpAccurate();
	}

	private void PumpAccurate()
	{
		CancellationToken token = _work.Token;
		while (Active(token) && _accurateJobs < WorkParallelism && _waiting.Count > 0)
		{
			AccurateWork next = _waiting[0];
			_waiting.RemoveAt(0);
			_accurateJobs++;
			_ = Task.Run(() => AccurateAsync(next, token));
		}
	}

	private async Task AccurateAsync(AccurateWork work, CancellationToken token)
	{
		try
		{
			if (work.Samples is { } samples)
			{
				string prompt;
				lock (_gate)
				{
					if (!Active(token)) return;
					prompt = RecognitionPrompt(_settings.GlossaryText);
				}
				byte[] wav = Pcm.Wav(samples);
				var transcript = await RequestAsync(cancel => _deps.Transcribe(work.Keys.OpenAi, wav, prompt, cancel), token).ConfigureAwait(false);
				lock (_gate)
				{
					if (!Active(token) || Find(work.Id) is not { } entry) return;
					_retry.Remove(work.Id);
					double seconds = samples.Length / (double)Pcm.Rate;
					Cost.Transcribed(seconds);
					string text = transcript.Text.Trim();
					if (TranscriptFilter.IsNoise(text, seconds) || (!entry.Mine && _echo.IsEcho(text, work.From, work.To)))
					{
						_entries.Remove(entry);
						if (entry.Mine) _problem = NoSpeech;
						return;
					}
					string language = RecognizedLanguage(text, transcript.Language, entry.Mine);
					NotePartner(language, text, entry.Mine);
					SetEntry(entry with { Text = text, Language = language, Target = entry.Mine ? PartnerCode : "vi" });
				}
				work = work with { Samples = null };
			}
			await TranslateAsync(work, token).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested) { }
		catch (Exception error)
		{
			lock (_gate)
			{
				if (!Active(token) || Find(work.Id) is not { } entry) return;
				RememberRetry(entry, work, Friendly(error, "Không xử lý được câu này. Hãy thử lại.", work.Keys));
			}
		}
		finally
		{
			lock (_gate)
			{
				if (Active(token)) { _accurateJobs--; PumpAccurate(); PumpVoice(); }
			}
			Notify();
		}
	}

	private async Task TranslateAsync(AccurateWork work, CancellationToken token)
	{
		ConversationTranslationRequest request;
		lock (_gate)
		{
			if (!Active(token) || Find(work.Id) is not { } entry) return;
			if (entry.Language == entry.Target)
			{
				Record(entry, "");
				return;
			}
			SetEntry(entry with { State = ConversationEntryState.Translating });
			var context = _entries.Where(previous => previous.At < entry.At && previous.Text.Length > 0).TakeLast(8)
				.Select(previous => new Meeting.Line(previous.At, previous.Mine, previous.Language, previous.Text,
					previous.State == ConversationEntryState.Done ? previous.Translation : "", previous.Target, previous.Speaker)).ToArray();
			string glossary = _settings.GlossaryText ?? "";
			if (_options.Trade) glossary += "\n" + Trade.Prompt;
			request = new ConversationTranslationRequest(entry.Text, ConversationLanguage.OfCode(entry.Target), entry.Mine,
				entry.Language, entry.Speaker, _meeting.Topic ?? "", glossary, context,
				entry.Mine ? _settings.Model : AppSettings.LunaModel, _settings.Profile, _settings.Addressing, _settings.Tone, _settings.Gender);
		}
		Notify();
		var translated = await RequestAsync(cancel => _deps.Translate(work.Keys.OpenAi, request, cancel), token).ConfigureAwait(false);
		lock (_gate)
		{
			if (!Active(token) || Find(work.Id) is not { } entry) return;
			if (string.IsNullOrWhiteSpace(translated.Text)) throw new SpeechError(SpeechError.Kinds.Empty, "Dịch vụ chưa trả về bản dịch. Hãy thử lại.");
			Cost.Used(translated.Usage, request.Model);
			Record(entry, translated.Text.Trim());
			if (_running && work.CaptureVersion == _captureVersion && (entry.Mine || _options.ReadAloud)) Voice(entry, translated.Text.Trim(), work.Keys);
		}
	}

	private static string RecognitionPrompt(string? glossary) => string.Join(", ", TranslationGlossary.Parse(glossary)
		.SelectMany(term => new[] { term.Source, term.Target }).Where(term => term.Length <= 40).Distinct().Take(40));

	private static string RecognizedLanguage(string text, string? reported, bool mine)
	{
		string? detected = PartnerLanguage.Detect(text);
		if (mine && string.IsNullOrWhiteSpace(reported)) return "vi";
		if (string.IsNullOrWhiteSpace(reported)) return detected == null ? "" : ConversationLanguage.FromChatCode(detected);
		string language = SpeechServices.Normalized(reported);
		return language == "zh" && detected == "zh-Hant" ? "zh-Hant" : language;
	}

	private void NotePartner(string language, string text, bool mine)
	{
		if (!mine && ConversationLanguage.Named(language) != null && TranscriptFilter.SyllableCount(text) >= 4)
		{
			_detectedPartner = language;
			_settings.LastPartnerLanguage = ConversationLanguage.ChatCode(language);
		}
	}

	private CostMeter Cost => _meeting.Cost ??= new CostMeter();

	private void Record(ConversationEntry entry, string translation)
	{
		SetEntry(entry with { Translation = translation, State = ConversationEntryState.Done, Problem = null, Retryable = false });
		var line = new Meeting.Line(entry.At, entry.Mine, entry.Language, entry.Text, translation, entry.Target, entry.Speaker);
		_meeting.Lines.Insert(_meeting.Lines.FindLastIndex(previous => previous.At <= line.At) + 1, line);
		_meeting.Summary = null;
		_retry.Remove(entry.Id);
		_store.Save(_meeting);
	}

	private void RememberRetry(ConversationEntry entry, AccurateWork work, string message)
	{
		SetEntry(entry with { State = ConversationEntryState.Failed, Problem = message, Retryable = true });
		_retry[work.Id] = work;
		if (_retry.Count <= RetryLimit) return;
		string dropped = _retry.Keys.First();
		_retry.Remove(dropped);
		if (Find(dropped) is { } prior) SetEntry(prior with { Retryable = false });
	}

	public void Retry(string id)
	{
		CheckAccess();
		lock (_gate)
		{
			if (_disposed || !_access || !_deps.HasAccess() || Find(id) is not { State: ConversationEntryState.Failed } entry) return;
			if (!_retry.TryGetValue(id, out var work)) { _problem = "Câu này cần được nói lại."; }
			else if (MakeWorkSpace(entry.Mine))
			{
				ConversationKeys keys = _deps.Keys(_settings);
				if (keys.OpenAi.Length == 0) _problem = NoOpenAi;
				else
				{
					SetEntry(entry with { State = work.Samples == null ? ConversationEntryState.Translating : ConversationEntryState.Recognizing, Problem = null, Retryable = false });
					_retry.Remove(id);
					Queue(work with { Keys = keys, CaptureVersion = _captureVersion }, entry.Mine);
				}
			}
		}
		Notify();
	}

	public void SetTopic(string topic)
	{
		lock (_gate)
		{
			if (_disposed) return;
			string value = topic.Trim();
			_meeting.Topic = value.Length == 0 ? null : value.Length > 600 ? value[..600] : value;
			_store.Save(_meeting);
		}
		Notify();
	}

	public void NewMeeting()
	{
		lock (_gate)
		{
			if (_disposed || _running || _starting || Settling || _summarizing) return;
			_store.Save(_meeting);
			Load(new Meeting());
		}
		Notify();
	}

	public IReadOnlyList<Meeting> SavedMeetings() => _store.All();

	public void OpenMeeting(Meeting meeting)
	{
		lock (_gate)
		{
			if (_disposed || _running || _starting || Settling || _summarizing) return;
			_store.Save(_meeting);
			Load(meeting.CopyDeep());
		}
		Notify();
	}

	public void DeleteMeeting(Meeting meeting)
	{
		lock (_gate)
		{
			if (_disposed || (meeting.Id == _meeting.Id && (_running || _starting || Settling || _summarizing))) return;
			if (meeting.Id == _meeting.Id) Load(new Meeting());
			_store.Delete(meeting);
		}
		Notify();
	}

	private void Load(Meeting meeting)
	{
		_meeting = meeting;
		_entries.Clear();
		_retry.Clear();
		_lastAt = meeting.Ended;
		_roomStreamSequence = meeting.Lines.Select(line => SonioxTurnNumber(line.Speaker)).DefaultIfEmpty().Max();
		_detectedPartner = null;
		_problem = _access ? null : NoAccess;
		foreach (Meeting.Line line in meeting.Lines)
		{
			_entries.Add(new ConversationEntry(Guid.NewGuid().ToString(), line.At, line.Mine, line.Language, line.Text,
				line.Translation, line.Target, line.Speaker, ConversationEntryState.Done));
			NotePartner(line.Language, line.Text, line.Mine);
		}
	}

	private static int SonioxTurnNumber(string? speaker)
	{
		const string prefix = " (lượt ";
		if (speaker == null || !speaker.EndsWith(')')) return 0;
		int at = speaker.LastIndexOf(prefix, StringComparison.Ordinal);
		return at >= 0 && int.TryParse(speaker.AsSpan(at + prefix.Length, speaker.Length - at - prefix.Length - 1),
			NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number < int.MaxValue ? number : 0;
	}

	public async Task SummarizeAsync()
	{
		CheckAccess();
		ConversationKeys keys;
		Meeting snapshot;
		CancellationToken token;
		string model;
		lock (_gate)
		{
			if (_disposed || !_access || _summarizing || _meeting.Lines.Count == 0 || Settling) return;
			keys = _deps.Keys(_settings);
			if (keys.OpenAi.Length == 0) _problem = NoOpenAi;
			else { _problem = null; _summarizing = true; }
			snapshot = _meeting.CopyDeep();
			token = _work.Token;
			model = _settings.Model;
		}
		Notify();
		if (keys.OpenAi.Length == 0) return;
		try
		{
			var summary = await RequestAsync(cancel => _deps.Summarize(keys.OpenAi, snapshot, model, cancel), token).ConfigureAwait(false);
			lock (_gate)
			{
				if (!Active(token)) return;
				Cost.Used(summary.Usage, model);
				if (_meeting.Lines.Count == snapshot.Lines.Count && _meeting.Topic == snapshot.Topic)
					_meeting.Summary = summary.Text;
				else _problem = "Cuộc họp vừa có thêm nội dung. Hãy tóm tắt lại sau khi nói xong.";
				_store.Save(_meeting);
			}
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested) { }
		catch (Exception error)
		{
			lock (_gate) if (Active(token)) _problem = Friendly(error, "Chưa tạo được tóm tắt. Hãy thử lại.", keys);
		}
		finally
		{
			lock (_gate) if (Active(token)) _summarizing = false;
			Notify();
		}
	}

	private static async Task<T> RequestAsync<T>(Func<CancellationToken, Task<T>> request, CancellationToken token)
	{
		for (int attempt = 0; ; attempt++)
		{
			using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
			limit.CancelAfter(TimeSpan.FromSeconds(40));
			try { return await request(limit.Token).WaitAsync(limit.Token).ConfigureAwait(false); }
			catch (OperationCanceledException) when (!token.IsCancellationRequested)
			{
				throw SpeechError.Network();
			}
			catch (SpeechError error) when (error.Transient && attempt == 0)
			{
				await Task.Delay(350, token).ConfigureAwait(false);
			}
		}
	}

	private static string Friendly(Exception error, string fallback, ConversationKeys keys)
	{
		string description = error is SpeechError or GoogleVoice.Failure or ConversationAudioException ? error.Message : fallback;
		foreach (string key in new[] { keys.OpenAi, keys.Soniox, keys.Google })
			if (key.Length >= 6) description = description.Replace(key, "[ẩn]", StringComparison.Ordinal);
		return description;
	}

	private void Voice(ConversationEntry entry, string text, ConversationKeys keys, bool requested = false, byte[]? pcm = null)
	{
		if (text.Length == 0 || (_talking && !entry.Mine)) return;
		if (_playback.Count >= 8)
		{
			if (!entry.Mine && !requested) return;
			_playback.RemoveAt(_playback.Count - 1);
		}
		var voice = new Playback(entry.At, text, entry.Target, entry.Mine, requested, pcm, _options.Voice, keys);
		int position = _playback.FindIndex(item => voice.Mine && !item.Mine || voice.Mine == item.Mine && voice.At < item.At);
		_playback.Insert(position < 0 ? _playback.Count : position, voice);
		PumpVoice();
	}

	public void Repeat(string id)
	{
		CheckAccess();
		lock (_nativeGate)
		{
			lock (_gate)
			{
				if (_disposed || !_access || _talking || Find(id) is not { State: ConversationEntryState.Done, Translation.Length: > 0 }) return;
			}
			StopSound();
			lock (_gate)
			{
				if (Find(id) is { } entry) Voice(entry, entry.Translation, _deps.Keys(_settings), requested: true);
			}
		}
		Notify();
	}

	private void PumpVoice()
	{
		if (_disposed || _voiceWorker || _talking || _playback.Count == 0) return;
		Playback item = _playback[0];
		if (!item.Requested && (_turn != null || _segmenter.Speaking || _entries.Any(earlier =>
			earlier.Mine == item.Mine && earlier.At < item.At && earlier.State is ConversationEntryState.Recognizing or ConversationEntryState.Translating or ConversationEntryState.Preview))) return;
		_voiceWorker = true;
		_playback.RemoveAt(0);
		CancellationToken work = _work.Token;
		CancellationToken sound = _sound.Token;
		_ = Task.Run(() => PlayAsync(item, work, sound));
	}

	private async Task PlayAsync(Playback item, CancellationToken work, CancellationToken sound)
	{
		try
		{
			byte[]? audio = item.Pcm;
			if (audio == null && item.Voice != ConversationVoice.Windows)
			{
				if (item.Voice == ConversationVoice.OpenAi && item.Keys.OpenAi.Length == 0) throw new SpeechError(SpeechError.Kinds.NoKey, NoOpenAi);
				if (item.Voice != ConversationVoice.OpenAi && item.Keys.Google.Length == 0)
					throw new SpeechError(SpeechError.Kinds.NoKey, "Chưa có API key Google Cloud. Nhập key trong Cài đặt hoặc chọn Giọng Windows.");
				string cacheKey = VoiceCache.Key(item.Text, item.Voice.ToString(), item.Language);
				audio = _voices.Get(cacheKey);
				if (audio == null)
				{
					audio = await RequestAsync(token => item.Voice == ConversationVoice.OpenAi
						? _deps.OpenAiVoice(item.Keys.OpenAi, item.Text, ConversationLanguage.OfCode(item.Language), token)
						: _deps.GoogleVoice(item.Keys.Google, item.Text, item.Voice == ConversationVoice.GoogleFemale ? GoogleVoice.Female : GoogleVoice.Male, item.Language, token), sound).ConfigureAwait(false);
					lock (_gate)
					{
						if (!Active(work) || sound.IsCancellationRequested) return;
						_voices.Put(cacheKey, audio);
						if (item.Voice == ConversationVoice.OpenAi)
						{
							Cost.Voiced(Pcm.Seconds(audio));
							_store.Save(_meeting);
						}
					}
				}
			}
			Task playing;
			lock (_nativeGate)
			{
				lock (_gate)
				{
					if (!Active(work) || sound.IsCancellationRequested || _talking || (!_running && !item.Requested) ||
						(!item.Mine && !item.Requested && !_options.ReadAloud)) return;
					if (_running) FinishRoom();
					_speaking = true;
					_echo.Spoke(item.Text, NowSeconds);
				}
				playing = audio is { Length: > 0 } ? _audio.PlayAsync(audio, sound) : _audio.SpeakAsync(item.Text, item.Language, sound);
			}
			Notify();
			await playing.WaitAsync(sound).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (sound.IsCancellationRequested || work.IsCancellationRequested) { }
		catch (Exception error)
		{
			lock (_gate)
				if (Active(work) && !sound.IsCancellationRequested) _problem = Friendly(error,
					"Không đọc được bản dịch. Kiểm tra thiết bị phát hoặc chọn giọng khác.", item.Keys);
		}
		finally
		{
			lock (_gate)
			{
				if (!_disposed && sound == _sound.Token)
				{
					EndSpeech();
					_voiceWorker = false;
					PumpVoice();
				}
			}
			Notify();
		}
	}

	private void EndSpeech()
	{
		if (!_speaking) return;
		_speaking = false;
		_echo.Stopped(NowSeconds);
		_ignoreRoomUntil = NowSeconds + 0.25;
		ResetRoom();
	}

	// Called with _nativeGate, never with _gate.
	private void StopSound()
	{
		CancellationTokenSource old;
		lock (_gate)
		{
			old = _sound;
			_sound = new CancellationTokenSource();
			_playback.Clear();
			_voiceWorker = false;
			EndSpeech();
		}
		old.Cancel();
		old.Dispose();
		_audio.StopPlayback();
	}

	private sealed class StreamTurn(ConversationEntry entry, ConversationStreamRequest request, ConversationKeys keys, double from,
		long captureVersion, int sequence)
	{
		public ConversationEntry Entry { get; } = entry;
		public ConversationStreamRequest Request { get; } = request;
		public ConversationKeys Keys { get; } = keys;
		public double From { get; } = from;
		public long CaptureVersion { get; } = captureVersion;
		public int Sequence { get; } = sequence;
		public Channel<byte[]> Input { get; } = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(24) { SingleReader = true });
		public SampleBuffer Pending { get; } = new();
		public List<byte[]> Voice { get; } = new();
		public int VoiceBytes;
		public bool VoiceTooLong;
		public int Frames;
		public bool Ended;
		public bool Closed;
		public StreamingSpeechEvent.Failed? Failure;
		public readonly StringBuilder Heard = new();
		public readonly StringBuilder Translated = new();
		public readonly List<SonioxCaption> Captions = new();
		public bool SpeakerEnded;
		public long PreviewAt;
	}

	private sealed class SonioxCaption(string speaker, string language, int? startMs)
	{
		public string Speaker { get; } = speaker;
		public string Language { get; } = language;
		public int? StartMs { get; } = startMs;
		public int? EndMs;
		public StringBuilder Heard { get; } = new();
		public StringBuilder Translated { get; } = new();
		public bool TranslationAmbiguous;
	}

	private void CaptureStreamRoom(short[] samples)
	{
		for (int start = 0; start < samples.Length; start += SpeechSegmenter.Frame)
		{
			int end = Math.Min(samples.Length, start + SpeechSegmenter.Frame);
			short[] frame = start == 0 && end == samples.Length ? samples : samples[start..end];
			_segmenter.Push(frame);
			if (_turn is { } turn)
			{
				AddStreamSamples(turn, frame);
				if (!_segmenter.Speaking || turn.Frames >= TalkLimit) EndStreamTurn();
				continue;
			}
			_streamLead.Append(frame);
			int preroll = Pcm.Rate * 3 / 10;
			if (_streamLead.Size > preroll) _streamLead.RemoveFirst(_streamLead.Size - preroll);
			if (_segmenter.Speaking)
			{
				StartStreamTurn(false, _streamLead.ToArray());
				_streamLead.Clear();
			}
		}
	}

	private void StartStreamTurn(bool mine, short[] leading)
	{
		if (_streamJobs >= 4) { _problem = TooBusy; return; }
		string target = mine ? PartnerCode : "vi";
		ConversationEngine engine = _options.Engine;
		var request = new ConversationStreamRequest(engine, engine == ConversationEngine.Soniox ? _captureKeys.Soniox : _captureKeys.OpenAi,
			target, mine, PartnerCode, engine == ConversationEngine.Soniox ? StreamingGlossary(mine) : new Dictionary<string, string>());
		var entry = NewEntry(mine, target, ConversationEntryState.Preview);
		int sequence = engine == ConversationEngine.Soniox && !mine ? ++_roomStreamSequence : 0;
		if (engine == ConversationEngine.Soniox) _lastAt += 24; // Reserve chronological slots for captions inside this stream.
		var turn = new StreamTurn(entry, request, _captureKeys, NowSeconds - leading.Length / (double)Pcm.Rate, _captureVersion, sequence);
		_turn = turn;
		AddStreamSamples(turn, leading);
		_streamJobs++;
		CancellationToken token = _work.Token;
		_ = Task.Run(() => StreamAsync(turn, token));
	}

	private IReadOnlyDictionary<string, string> StreamingGlossary(bool mine)
	{
		var pairs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (TranslationGlossaryEntry term in TranslationGlossary.Parse(_settings.GlossaryText))
		{
			if (term.Source.Length <= 80 && term.Target.Length <= 80)
				pairs.TryAdd(mine ? term.Source : term.Target, mine ? term.Target : term.Source);
		}
		if (_options.Trade)
			foreach (var (vietnamese, other) in Trade.Pairs(PartnerCode)) pairs.TryAdd(mine ? vietnamese : other, mine ? other : vietnamese);
		return pairs;
	}

	private void AddStreamSamples(StreamTurn turn, short[] samples)
	{
		if (turn.Ended) return;
		turn.Frames += samples.Length;
		turn.Pending.Append(samples);
		const int chunk = Pcm.Rate / 4;
		while (turn.Pending.Size >= chunk)
		{
			if (!turn.Input.Writer.TryWrite(Pcm.Data(turn.Pending.Array, 0, chunk)))
			{
				ProblemForSlowStream(turn);
				EndStreamTurn();
				return;
			}
			turn.Pending.RemoveFirst(chunk);
		}
	}

	private void EndStreamTurn()
	{
		if (_turn is not { } turn) return;
		_turn = null;
		turn.Ended = true;
		if (turn.Pending.Size > 0 && turn.Failure == null && !turn.Input.Writer.TryWrite(Pcm.Data(turn.Pending.Array, 0, turn.Pending.Size)))
			ProblemForSlowStream(turn);
		turn.Pending.Clear();
		turn.Input.Writer.TryComplete();
	}

	private void ProblemForSlowStream(StreamTurn turn)
	{
		turn.Failure = new("overrun", "Kết nối giọng nói chậm, có thể đã thiếu cuối câu. Hãy nói lại câu vừa rồi.");
		_problem = turn.Failure.Message;
	}

	private async Task StreamAsync(StreamTurn turn, CancellationToken token)
	{
		var replay = new List<byte[]>();
		try
		{
			for (int attempt = 0; ; attempt++)
			{
				using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
				timeout.CancelAfter(TimeSpan.FromSeconds(32));
				try
				{
					await RunStreamAsync(turn, replay, token, timeout.Token).ConfigureAwait(false);
				}
				catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
				catch (Exception)
				{
					lock (_gate) turn.Failure ??= new("network", "Mất kết nối với dịch vụ giọng nói. Kiểm tra mạng rồi thử lại.");
				}
				lock (_gate)
				{
					if (!Active(token)) return;
					if (attempt != 0 || turn.Failure?.Code is not ("network" or "408" or "500" or "502" or "503" or "504") ||
						turn.Heard.Length > 0 || turn.Captions.Count > 0) break;
					turn.Failure = null;
					turn.Closed = false;
					turn.Translated.Clear();
					turn.Voice.Clear();
					turn.VoiceBytes = 0;
					turn.VoiceTooLong = false;
					_problem = "Mất kết nối. Đang thử kết nối lại…";
				}
				Notify();
				await Task.Delay(350, token).ConfigureAwait(false);
			}
			lock (_gate)
			{
				if (!Active(token)) return;
				if (_turn == turn) EndStreamTurn();
				FinishStream(turn);
			}
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested) { }
		finally
		{
			lock (_gate)
			{
				if (Active(token)) { _streamJobs--; PumpVoice(); }
			}
			Notify();
		}
	}

	private async Task RunStreamAsync(StreamTurn turn, List<byte[]> replay, CancellationToken work, CancellationToken token)
	{
		lock (_gate) if (!Active(work)) return;
		await using IStreamingSpeech session = _deps.OpenStream(turn.Request);
		using var io = CancellationTokenSource.CreateLinkedTokenSource(token);
		void Receive(StreamingSpeechEvent change)
		{
			if (OnStreamEvent(turn, change, work))
			{
				try { io.Cancel(); } catch (ObjectDisposedException) { }
			}
		}
		session.EventReceived += Receive;
		try
		{
			await session.StartAsync(io.Token).WaitAsync(io.Token).ConfigureAwait(false);
			foreach (byte[] frame in replay)
			{
				await SendAsync(frame).ConfigureAwait(false);
				await Task.Delay(15, io.Token).ConfigureAwait(false);
			}
			while (await turn.Input.Reader.WaitToReadAsync(io.Token).ConfigureAwait(false))
			{
				if (!turn.Input.Reader.TryRead(out byte[]? frame)) continue;
				replay.Add(frame);
				await SendAsync(frame).ConfigureAwait(false);
				if (turn.Input.Reader.Count > 4) await Task.Delay(15, io.Token).ConfigureAwait(false);
			}
			if (turn.Request.Engine == ConversationEngine.Soniox && turn.Entry.Mine)
				await session.FinalizeAsync(io.Token).WaitAsync(io.Token).ConfigureAwait(false);
			await session.StopAsync(io.Token).WaitAsync(io.Token).ConfigureAwait(false);
		}
		finally { session.EventReceived -= Receive; }

		async Task SendAsync(byte[] frame)
		{
			lock (_gate)
			{
				if (!Active(work)) throw new OperationCanceledException(work);
				if (turn.Closed || turn.Failure is not (null or { Code: "overrun" })) throw SpeechError.Network();
			}
			await session.SendAsync(frame, io.Token).WaitAsync(io.Token).ConfigureAwait(false);
			lock (_gate) if (Active(work)) Cost.Streamed(Pcm.Seconds(frame), turn.Request.Engine == ConversationEngine.Soniox);
		}
	}

	private bool OnStreamEvent(StreamTurn turn, StreamingSpeechEvent change, CancellationToken token)
	{
		bool publish = false;
		bool closedEarly = false;
		lock (_gate)
		{
			if (!Active(token) || Find(turn.Entry.Id) is not { State: ConversationEntryState.Preview } entry) return false;
			switch (change)
			{
				case StreamingSpeechEvent.Ready:
					if (_problem == "Mất kết nối. Đang thử kết nối lại…") { _problem = null; publish = true; }
					break;
				case StreamingSpeechEvent.Source source:
					AppendCaption(turn.Heard, source.Text);
					if (!entry.Mine) NotePartner(RecognizedLanguage(turn.Heard.ToString(), null, false), turn.Heard.ToString(), false);
					publish = Preview(turn, entry, turn.Heard.ToString(), turn.Translated.ToString());
					break;
				case StreamingSpeechEvent.Target target:
					AppendCaption(turn.Translated, target.Text);
					publish = Preview(turn, entry, turn.Heard.ToString(), turn.Translated.ToString());
					break;
				case StreamingSpeechEvent.Audio audio:
					if ((!entry.Mine && !_options.ReadAloud) || turn.VoiceTooLong || audio.Pcm.Length == 0) break;
					if (audio.Pcm.Length > MaxStreamPcm - turn.VoiceBytes)
					{
						turn.VoiceTooLong = true;
						turn.Voice.Clear();
						turn.VoiceBytes = 0;
					}
					else
					{
						turn.Voice.Add(audio.Pcm);
						turn.VoiceBytes += audio.Pcm.Length;
					}
					break;
				case StreamingSpeechEvent.Tokens tokens:
					publish = SonioxPreview(turn, entry, tokens.Items);
					break;
				case StreamingSpeechEvent.Failed failure:
					turn.Failure = failure;
					break;
				case StreamingSpeechEvent.Closed:
					turn.Closed = true;
					closedEarly = !turn.Ended;
					if (closedEarly) turn.Failure ??= new("network", "Dịch vụ giọng nói đã ngắt kết nối.");
					break;
			}
		}
		if (publish) Notify();
		return closedEarly;
	}

	private static void AppendCaption(StringBuilder caption, string text)
	{
		int length = Math.Min(text.Length, MaxCaption - caption.Length);
		if (length > 0) caption.Append(text.AsSpan(0, length));
	}

	private bool SonioxPreview(StreamTurn turn, ConversationEntry entry, IReadOnlyList<SonioxToken> items)
	{
		var provisional = new StringBuilder();
		var provisionalTranslation = new StringBuilder();
		foreach (SonioxToken item in items)
		{
			if (item.EndsSentence)
			{
				if (item.IsFinal && turn.Captions.Count > 0) turn.SpeakerEnded = true;
				continue;
			}
			if (!item.IsFinal)
			{
				AppendCaption(item.IsTranslation ? provisionalTranslation : provisional, item.Text);
				continue;
			}
			if (item.IsTranslation)
			{
				AppendSonioxTranslation(turn, item);
				continue;
			}
			SonioxCaption? caption = turn.Captions.LastOrDefault();
			if (caption == null || turn.SpeakerEnded || (item.Speaker.Length > 0 && caption.Speaker != item.Speaker) ||
				(item.Language.Length > 0 && caption.Language != item.Language))
			{
				if (turn.Captions.Count >= 24) continue;
				caption = new SonioxCaption(item.Speaker, item.Language, item.StartMs);
				turn.Captions.Add(caption);
				turn.SpeakerEnded = false;
			}
			AppendCaption(caption.Heard, item.Text);
			caption.EndMs = item.EndMs ?? caption.EndMs;
		}
		string heard = string.Join(" ", turn.Captions.Select(caption => caption.Heard.ToString().Trim()));
		string translated = string.Join(" ", turn.Captions.Select(caption => caption.Translated.ToString().Trim()));
		SonioxCaption? last = turn.Captions.LastOrDefault();
		if (!entry.Mine && last != null) NotePartner(RecognizedLanguage(last.Heard.ToString(), last.Language, false), last.Heard.ToString(), false);
		return Preview(turn, entry, heard + provisional, translated + provisionalTranslation);
	}

	private static void AppendSonioxTranslation(StreamTurn turn, SonioxToken item)
	{
		// Soniox sends translated tokens after their originals without timestamps or a caption ID.
		// Even a previous source endpoint does not guarantee its translation has finished.
		var candidates = turn.Captions.Where(caption => (item.Speaker.Length == 0 || item.Speaker == caption.Speaker) &&
			(caption.Language.Length == 0 || SonioxSession.Code(caption.Language) != SonioxSession.Code(turn.Request.Target)) &&
			(item.SourceLanguage.Length == 0 || caption.Language.Length == 0 || SonioxSession.Code(item.SourceLanguage) == SonioxSession.Code(caption.Language))).ToArray();
		if (candidates.Length == 1)
		{
			if (!candidates[0].TranslationAmbiguous) AppendCaption(candidates[0].Translated, item.Text);
			return;
		}
		foreach (SonioxCaption caption in candidates)
		{
			caption.TranslationAmbiguous = true;
			caption.Translated.Clear();
		}
	}

	private bool Preview(StreamTurn turn, ConversationEntry entry, string text, string translation)
	{
		SetEntry(entry with { Text = text.Trim(), Translation = translation.Trim() });
		long tick = Environment.TickCount64;
		if (tick - turn.PreviewAt < 70) return false;
		turn.PreviewAt = tick;
		return true;
	}

	private void FinishStream(StreamTurn turn)
	{
		if (Find(turn.Entry.Id) is not { } entry) return;
		if (turn.Failure is { } failure)
		{
			_problem = failure.Message;
			SetEntry(entry with { State = ConversationEntryState.Failed, Problem = failure.Message });
			_store.Save(_meeting);
			return;
		}
		if (turn.Request.Engine == ConversationEngine.Live)
		{
			string source = turn.Heard.ToString().Trim();
			string translation = turn.Translated.ToString().Trim();
			byte[]? audio = turn.VoiceBytes > 0 ? turn.Voice.SelectMany(frame => frame).ToArray() : null;
			if (!CompleteStreamCaption(turn, entry, source, translation, null, null, null, audio)) _entries.Remove(entry);
			return;
		}
		bool recorded = false;
		foreach (SonioxCaption caption in turn.Captions)
		{
			if (CompleteStreamCaption(turn, entry, caption.Heard.ToString().Trim(), caption.Translated.ToString().Trim(),
				caption.Language, caption.Speaker, caption, null))
			{
				recorded = true;
				int index = _entries.FindIndex(previous => previous.Id == entry.Id);
				entry = entry with { Id = Guid.NewGuid().ToString(), At = entry.At + 1 };
				_entries.Insert(index + 1, entry);
			}
		}
		_entries.Remove(entry);
		if (!recorded) _store.Save(_meeting);
	}

	private bool CompleteStreamCaption(StreamTurn turn, ConversationEntry entry, string source, string translation,
		string? language, string? speaker, SonioxCaption? caption, byte[]? audio)
	{
		double from = turn.From + (caption?.StartMs ?? 0) / 1000.0;
		double to = turn.From + (caption?.EndMs is int end ? end / 1000.0 : turn.Frames / (double)Pcm.Rate);
		if (TranscriptFilter.IsNoise(source, Math.Max(0.3, to - from)) || (!entry.Mine && _echo.IsEcho(source, from, to)))
		{
			if (entry.Mine) _problem ??= NoSpeech;
			return false;
		}
		string heard = RecognizedLanguage(source, language, entry.Mine);
		NotePartner(heard, source, entry.Mine);
		string? label = entry.Mine || string.IsNullOrEmpty(speaker) ? null : $"{speaker} (lượt {turn.Sequence.ToString(CultureInfo.InvariantCulture)})";
		var result = entry with { Text = source, Language = heard, Speaker = label };
		if (heard == entry.Target) translation = "";
		else if (translation.Length == 0)
		{
			string explanation = caption?.TranslationAmbiguous == true
				? "Soniox chưa xác định được bản dịch thuộc câu nào."
				: "Dịch vụ giọng nói chưa trả về bản dịch.";
			if (turn.Keys.OpenAi.Length > 0) RememberRetry(result with { Translation = "" },
				new AccurateWork(result.Id, null, from, to, turn.Keys, turn.CaptureVersion),
				explanation + " Bấm Thử lại để dịch câu này với OpenAI.");
			else SetEntry(result with { Translation = "", State = ConversationEntryState.Failed,
				Problem = explanation + " Hãy thử nói lại câu này." });
			return true;
		}
		Record(result, translation);
		if (translation.Length > 0 && turn.VoiceTooLong)
			_problem = "Âm thanh Dịch liền vượt quá giới hạn phát nên không được phát. Bấm Đọc lại để nghe toàn bộ bản dịch.";
		else if (_running && turn.CaptureVersion == _captureVersion && (entry.Mine || _options.ReadAloud)) Voice(result, translation, turn.Keys, pcm: audio);
		return true;
	}
}
