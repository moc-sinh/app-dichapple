using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// The Hội thoại window's engine, for a meeting or a conversation with foreign partners: the phones'
/// (Android's ConversationModel), ported rule for rule.
///
/// While it runs, everything the others say comes up as Vietnamese text (Vietnamese speakers as they
/// spoke), and with Đọc to it is also read aloud; Chỉ chữ only shows it. When the user wants to speak,
/// they hold the Tôi nói button: what they say is translated into the partners' language and read aloud.
///
/// How it translates (Cách dịch):
/// - Chính xác: each sentence is recognised and translated once it ends, with the glossary and the
///   meeting's context; four at once, shown in the order they were said.
/// - Dịch liền: OpenAI's live speech translation, text (and voice) as people speak, cut into sentences,
///   each translated again by GPT for the text.
/// - Soniox: Soniox's live recognition and translation, word by word as people speak. With an OpenAI key,
///   sentences are cut speaker by speaker and each is translated again by GPT with the meeting's context
///   (and ahead, while it is still being said) before it is read aloud.
///
/// A room that talks on is not let to run ahead of the voice: it reads faster while behind, and an old
/// sentence with newer ones waiting is left on the screen unread. The speed log says how long each step
/// of each sentence took, for a real meeting that felt slow.
///
/// Windows' microphone does not take the computer's own voice out of what it hears (the phones' echo
/// cancelling): the room is sent silence while the computer speaks, the others' words are read in the
/// room's pauses, and with Dịch liền the partners hear the user's words once the user has let go.
///
/// Used on the thread it was made on (the window's) only, as the phones' model is on their main thread:
/// everything it does, and everything the microphone, the network and the voices tell it, happens there,
/// one thing at a time.
/// </summary>
public sealed partial class ConversationModel : IDisposable
{
	/// <summary>Sentences recognised and translated at once: a busy meeting does not fall behind.</summary>
	private const int Parallel = 4;
	/// <summary>The others' sentence whose voice is this late (seconds after its translation), with newer ones waiting, is left on the screen unread.</summary>
	private const double Stale = 6.0;
	/// <summary>GPT this slow to answer is asked again alongside (a network can stall one connection for many seconds): the first answer is taken.</summary>
	private const double LunaPatience = 2.5;
	private const double SolPatience = 5.0;
	/// <summary>The meeting's latest sentences GPT gets with each one.</summary>
	private const int ContextLines = 8;
	/// <summary>How long the sound after the button goes up is still the user's turn (ms).</summary>
	private const long MineTail = 350;
	/// <summary>A transcription that takes longer than this has hung (ms).</summary>
	private const int TranscribeLimit = 40_000;
	/// <summary>Sound enough to begin reading without running dry while the rest is made: 0.4 s.</summary>
	private const int StartingSound = (int)(Pcm.Rate * 2 * 0.4);
	public const int LongestTopic = 200;

	private const string Vi = "vi";
	private const string NoAccess = "MSTrans chưa có quyền sử dụng. Vào Cài đặt để kiểm tra quyền truy cập.";
	private const string NoOpenAi = "Chưa có API key OpenAI. Nhập key trong Cài đặt, hoặc đổi Cách dịch sang Soniox.";
	private const string NoSoniox = "Chưa có key Soniox. Dán key trong Cài đặt › Soniox, hoặc đổi Cách dịch.";

	private readonly SynchronizationContext _context;
	private readonly ModelContext? _ownContext;
	private readonly IConversationAudio _audio;
	private readonly MeetingStore _store;
	private readonly ConversationDependencies _deps;
	private readonly Timer _accessTimer;
	private AppSettings _settings;
	private ConversationOptions _options;
	/// <summary>Every job started is cancelled with it: when the model is closed, or what was being done is let go of.</summary>
	private CancellationTokenSource _life = new();
	private bool _disposed;
	private bool _access;

	// State

	private readonly List<Entry> _entries = new();
	private Meeting _meeting;
	private bool _running;
	private bool _starting;
	/// <summary>Counts the starts: one stopped while the microphone opened is told by it.</summary>
	private int _startAttempt;
	/// <summary>0…1, for the meter.</summary>
	private double _level;
	private bool _hearsSpeech;
	private string? _problem;
	/// <summary>The Tôi nói button is down: what the microphone hears is the user.</summary>
	private bool _talking;
	/// <summary>The computer is reading a translation aloud; `_speakingMine`: the user's.</summary>
	private bool _speaking;
	private bool _speakingMine;
	private bool _summarizing;
	/// <summary>The language the others spoke last (for "Tự động").</summary>
	private string? _detectedPartner;

	private Listener? _listener;
	/// <summary>The OpenAI key, from the moment listening first started ("" with Soniox and no OpenAI key).</summary>
	private string? _apiKey;
	private ConversationKeys? _keys;
	private bool _wantsToTalk;
	private bool _heardThisTurn;
	private readonly List<Waiting> _waiting = new();
	private int _inFlight;
	/// <summary>Sound of sentences that could not be recognised (no network), to try again.</summary>
	private readonly Dictionary<string, short[]> _unrecognised = new();
	private readonly EchoGuard _echo = new();
	private double _unbilledLive;
	private readonly SpeedLog _speedLog = new();

	private sealed record Waiting(string Id, short[] Samples, bool Mine);

	private sealed class Entry
	{
		public Entry(string id, long at, bool mine, string language, string text, string translation, string target,
			ConversationEntryState state, string speaker = "")
		{
			Id = id;
			At = at;
			Mine = mine;
			Language = language;
			Text = text;
			Translation = translation;
			Target = target;
			State = state;
			Speaker = speaker;
		}

		public string Id { get; }
		public long At { get; }
		public Meeting.Line? RecordedLine { get; set; }
		/// <summary>Said by the user with the Tôi nói button (translated and read aloud).</summary>
		public bool Mine { get; }
		/// <summary>What it was spoken in ("vi", "zh"…), empty until known.</summary>
		public string Language { get; set; }
		public string Text { get; set; }
		public string Translation { get; set; }
		/// <summary>What it is translated into.</summary>
		public string Target { get; set; }
		public ConversationEntryState State { get; set; }
		/// <summary>Why it failed (Failed only).</summary>
		public string? Problem { get; set; }
		/// <summary>Who said it, as Soniox tells the room's speakers apart ("1", "2"…); empty when not told.</summary>
		public string Speaker { get; set; }

		public bool IsVietnamese => Language == Vi;

		public (string, string, string, string, ConversationEntryState, string?, string) Look() =>
			(Language, Text, Translation, Target, State, Problem, Speaker);
	}

	public ConversationModel(AppSettings settings, IConversationAudio audio, MeetingStore? store = null, ConversationDependencies? dependencies = null)
	{
		SynchronizationContext? current = SynchronizationContext.Current;
		if (current == null) _ownContext = new ModelContext();
		_context = current ?? _ownContext!;
		_settings = settings;
		_options = ReadOptions(settings);
		_audio = audio;
		_store = store ?? new MeetingStore(MeetingStore.DefaultFolder);
		_deps = dependencies ?? new ConversationDependencies();
		_meeting = new Meeting();
		_access = _deps.HasAccess();
		if (!_access) _problem = NoAccess;
		_audio.OnFailure = message => Post(() => MicrophoneFailed(message));
		_store.StorageFailed += OnStorageFailed;
		_accessTimer = new Timer(_ => Post(CheckAccess), null, 500, 500);
	}

	/// <summary>Raised on the model's thread after anything shown changes.</summary>
	public event Action? Changed;

	private void Notify() => Changed?.Invoke();

	/// <summary>Runs `action` on the model's thread, after what is already waiting there (nothing once closed).</summary>
	private void Post(Action action) => _context.Post(_ =>
	{
		if (!_disposed) action();
	}, null);

	private string? Problem
	{
		get => _problem;
		set
		{
			_problem = value;
			Notify();
		}
	}

	private static long Millis() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

	private static double Now() => Millis() / 1000.0;

	// Jobs: the phones' coroutines

	/// <summary>Work started on the model's thread: cancelled on its own, or with everything (<see cref="_life"/>).</summary>
	private sealed class Job
	{
		private readonly CancellationTokenSource _cancel;
		private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private bool _finished;

		public Job(CancellationTokenSource cancel)
		{
			_cancel = cancel;
			Token = cancel.Token;
		}

		public CancellationToken Token { get; }

		/// <summary>Over (done, failed or cancelled): those waiting for it go on after, never inside the call that ended it.</summary>
		public Task Done => _done.Task;

		public void Cancel()
		{
			if (!_finished) _cancel.Cancel();
		}

		public void Finish()
		{
			if (_finished) return;
			_finished = true;
			_cancel.Dispose();
			_done.TrySetResult();
		}
	}

	/// <summary>Starts `body` on the model's thread, after what is already waiting there (as the phones' scope.launch).</summary>
	private Job Launch(Func<CancellationToken, Task> body)
	{
		var job = new Job(CancellationTokenSource.CreateLinkedTokenSource(_life.Token));
		_context.Post(_ => Run(job, body), null);
		return job;
	}

	private async void Run(Job job, Func<CancellationToken, Task> body)
	{
		CancellationToken token = job.Token;
		try
		{
			// A cancelled job still runs, to its first wait: what it holds (a place among the four) is given back.
			if (!_disposed) await body(token);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
		}
		catch (Exception error)
		{
			Log(null, "Lỗi trong Hội thoại: " + error.GetType().Name);
		}
		finally
		{
			job.Finish();
		}
	}

	/// <summary>A wait whose end is always posted, never run inside the call that cancels it (as the phones' coroutines resume).</summary>
	private static Task Delay(long milliseconds, CancellationToken token) =>
		Detached(Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, milliseconds)), token));

	/// <summary>`task`, whose end is always posted: what waits for it never runs inside the call that ended it.</summary>
	private static Task Detached(Task task)
	{
		if (task.IsCompleted) return task;
		var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		task.ContinueWith(t =>
		{
			if (t.IsCanceled) done.TrySetCanceled();
			else if (t.IsFaulted) done.TrySetException(t.Exception!.InnerExceptions);
			else done.TrySetResult();
		}, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
		return done.Task;
	}

	private static Task<T> Detached<T>(Task<T> task)
	{
		if (task.IsCompleted) return task;
		var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
		task.ContinueWith(t =>
		{
			if (t.IsCanceled) done.TrySetCanceled();
			else if (t.IsFaulted) done.TrySetException(t.Exception!.InnerExceptions);
			else done.TrySetResult(t.Result);
		}, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
		return done.Task;
	}

	// Settings, kept in the app's settings

	private ConversationEngine Engine => _options.Engine;

	/// <summary>Đọc to: the others' words are read aloud in Vietnamese too. Chỉ chữ: only shown.</summary>
	private bool ReadAloud => _options.ReadAloud;

	private ConversationVoice Voice => _options.Voice;

	/// <summary>The user's trade (frozen seafood, meat and fruit): its terms go to GPT and Soniox.</summary>
	private bool TradeOn => _options.Trade;

	/// <summary>What the others' words are translated with (the user's own: the app's model).</summary>
	private string QualityModel => _options.Quality == ConversationQuality.Best ? AppSettings.SolModel : AppSettings.LunaModel;

	/// <summary>What the meeting is about, in the user's words: GPT is told with every sentence, Soniox when listening starts.</summary>
	private string Topic => _meeting.Topic ?? "";

	private static bool Streams(ConversationEngine engine) => engine != ConversationEngine.Accurate;

	private static string Name(string model) => model == AppSettings.LunaModel ? "Luna" : "Sol";

	private static double Silence(double seconds) => double.IsFinite(seconds) ? Math.Clamp(seconds, 0.4, 1.4) : 0.8;

	private static ConversationOptions ReadOptions(AppSettings settings) => new(
		settings.ConversationEngine switch
		{
			"Live" => ConversationEngine.Live,
			"Soniox" => ConversationEngine.Soniox,
			_ => ConversationEngine.Accurate,
		},
		ConversationLanguage.Named(settings.ConversationPartner)?.Code ?? ConversationLanguage.Auto,
		settings.ConversationReadAloud,
		Enum.TryParse(settings.ConversationVoice, out ConversationVoice voice) && Enum.IsDefined(voice) ? voice : ConversationVoice.Windows,
		settings.ConversationTrade,
		Silence(settings.ConversationSilence),
		settings.ConversationQuality == nameof(ConversationQuality.Best) ? ConversationQuality.Best : ConversationQuality.Economy,
		settings.ConversationSource == nameof(ConversationSource.Computer) ? ConversationSource.Computer : ConversationSource.Microphone);

	/// <summary>The window's choices. The engine and where the others are heard from stay while listening (and while Soniox's last words come in).</summary>
	public void SetOptions(ConversationOptions options)
	{
		if (_disposed) return;
		if (_running || _starting || _draining) options = options with { Engine = _options.Engine, Source = _options.Source };
		options = options with
		{
			PartnerCode = ConversationLanguage.Named(options.PartnerCode)?.Code ?? ConversationLanguage.Auto,
			Silence = Silence(options.Silence),
		};
		ConversationOptions before = _options;
		_options = options;
		if (_running && before.ReadAloud != options.ReadAloud) CancelEchoIfNeeded();
		if (before.Silence != options.Silence && _listener is { } listener)
		{
			double seconds = options.Silence;
			_audio.OnAudioThread(() => listener.SetSilence(seconds));
		}
		Keep(options);
		Notify();
	}

	private void Keep(ConversationOptions options)
	{
		_settings.ConversationEngine = options.Engine.ToString();
		_settings.ConversationPartner = options.PartnerCode;
		_settings.ConversationReadAloud = options.ReadAloud;
		_settings.ConversationVoice = options.Voice.ToString();
		_settings.ConversationTrade = options.Trade;
		_settings.ConversationSilence = options.Silence;
		_settings.ConversationQuality = options.Quality.ToString();
		_settings.ConversationSource = options.Source.ToString();
	}

	/// <summary>The app's settings changed (keys, glossary, who the user is): from the next sentence, the next start for the keys.</summary>
	public void UpdateSettings(AppSettings latest)
	{
		if (_disposed) return;
		_settings = latest;
		if (!_running && !_starting && !_draining) _options = ReadOptions(latest);
		CheckAccess();
		Notify();
	}

	/// <summary>The language the user's words are translated into: the one chosen, or the one the others spoke last.</summary>
	private ConversationLanguage Partner
	{
		get
		{
			if (_options.PartnerCode != ConversationLanguage.Auto && ConversationLanguage.Named(_options.PartnerCode) is { } chosen) return chosen;
			return ConversationLanguage.Named(_detectedPartner)
				?? ConversationLanguage.Named(ConversationLanguage.FromChatCode(_settings.LastPartnerLanguage))
				?? ConversationLanguage.All[0];
		}
	}

	/// <summary>OpenAI's live translation speaks 13 languages; Thai, Lao, Khmer, Malay and Arabic are not among them.</summary>
	private bool LiveSpeaksPartner => LiveSession.OutputCode(Partner.Code) != null;

	/// <summary>Soniox hears and translates neither Lao nor Khmer: a meeting in them goes through Chính xác.</summary>
	private bool SonioxHearsPartner => SonioxEvent.Hears(Partner.Code);

	private string SonioxCannotHear => $"Soniox chưa nghe được {Partner.Name}. Đổi Cách dịch sang Chính xác, hoặc chọn ngôn ngữ khác.";

	// What the window shows

	public ConversationViewState Snapshot
	{
		get
		{
			var entries = new ConversationEntry[_entries.Count];
			for (int index = 0; index < entries.Length; index++) entries[index] = View(_entries[index]);
			bool settling = Settling;
			return new ConversationViewState(_options, _running, _starting, _talking || (_starting && _wantsToTalk), _speaking,
				_summarizing, _level, _problem, _detectedPartner, entries, _meeting.CopyDeep(), Spent,
				!_running && !_starting && !_draining && !_summarizing && !settling && _entries.Count > 0,
				settling, _running && !_talking && !_speaking, _access);
		}
	}

	private ConversationEntry View(Entry entry) => new(entry.Id, entry.At, entry.Mine, entry.Language, entry.Text,
		entry.Translation, entry.Target, entry.Speaker.Length == 0 ? null : entry.Speaker, entry.State,
		entry.State == ConversationEntryState.Failed ? entry.Problem : null,
		entry.State == ConversationEntryState.Failed && (_unrecognised.ContainsKey(entry.Id) || entry.Text.Length > 0));

	/// <summary>Sentences still being recognised or translated, or Soniox's last words still coming in.</summary>
	private bool Settling => _draining ||
		_entries.Any(entry => entry.State is ConversationEntryState.Recognizing or ConversationEntryState.Translating);

	/// <summary>What this meeting has cost so far, estimated.</summary>
	private double Spent => (_meeting.Cost?.Dollars ?? 0.0) +
		_unbilledLive / 60 * (Engine == ConversationEngine.Soniox ? CostMeter.SonioxPerMinute : CostMeter.LivePerMinute);

	/// <summary>
	/// What an hour costs with the choices made, estimated as the phones show it (Soniox: an hour of meeting;
	/// otherwise an hour of people speaking); `WithOpenAi`: Soniox's words are translated again by GPT too.
	/// </summary>
	public (double Dollars, bool WithOpenAi) HourlyCost
	{
		get
		{
			bool openAi = (_keys ?? _deps.Keys(_settings)).OpenAi.Length > 0;
			bool again = Engine == ConversationEngine.Live || (Engine == ConversationEngine.Soniox && openAi);
			return (CostMeter.PerHour(Engine == ConversationEngine.Live, Engine == ConversationEngine.Soniox, QualityModel, ReadAloud,
				IsOpenAiVoice(Voice), again), openAi);
		}
	}

	// Start and stop

	public async Task<bool> StartAsync()
	{
		CheckAccess();
		if (_disposed || _running || _starting) return _running;
		EndDrain();
		_problem = null;
		if (!_access)
		{
			Problem = NoAccess;
			return false;
		}
		ConversationKeys keys = _deps.Keys(_settings);
		// Soniox hears and translates by itself: the OpenAI key is only for GPT, its voices and summaries.
		string key;
		if (Engine == ConversationEngine.Soniox)
		{
			if (keys.Soniox.Length == 0)
			{
				Problem = NoSoniox;
				return false;
			}
			if (!SonioxHearsPartner)
			{
				Problem = SonioxCannotHear;
				return false;
			}
			key = keys.OpenAi;
			if (key.Length == 0 && IsOpenAiVoice(Voice))
			{
				_options = _options with { Voice = ConversationVoice.Windows };
				Keep(_options);
			}
		}
		else
		{
			if (keys.OpenAi.Length == 0)
			{
				Problem = NoOpenAi;
				return false;
			}
			key = keys.OpenAi;
		}
		_starting = true;
		int attempt = ++_startAttempt;
		Notify();
		try
		{
			_keys = keys;
			_apiKey = key;
			if (key.Length > 0) _deps.WarmUp();
			var listener = new Listener(_options.Silence, Streams(Engine), Post)
			{
				OnUtterance = HeardUtterance,
				OnMine = Said,
				OnLevel = HeardLevel,
				OnChunk = Stream,
			};
			_listener = listener;
			_audio.OnSamples = listener.Take;
			bool echo = EchoCancelling;
			ConversationSource source = _options.Source;
			try
			{
				// Opening the microphone can take a moment: the window stays alive meanwhile.
				await Detached(Task.Run(() =>
				{
					_audio.SetSource(source);
					_audio.Start(echo);
				}));
			}
			catch (Exception error)
			{
				if (attempt == _startAttempt)
				{
					_problem = error is ConversationAudioException ? error.Message
						: source == ConversationSource.Computer ? "Không nghe được tiếng máy tính. Bấm Nghe để thử lại, hoặc đổi Nguồn nghe sang Micrô."
						: "Không mở được micrô. Kiểm tra micrô và quyền micrô của ứng dụng trong Cài đặt Windows › Quyền riêng tư.";
				}
				if (_listener == listener) _listener = null;
				return false;
			}
			if (attempt != _startAttempt || _disposed)
			{
				// Stopped (or closed) while the microphone opened; a newer start keeps it.
				if (!_starting && !_running)
				{
					try { _audio.Stop(); } catch (Exception) { }
				}
				if (_listener == listener && !_starting && !_running) _listener = null;
				return false;
			}
			_running = true;
			if (_meeting.Lines.Count == 0) _meeting.Started = Millis();
			_deps.KeepAwake(true);
			if (Engine == ConversationEngine.Live) OpenLive();
			if (Engine == ConversationEngine.Soniox) OpenSoniox();
			if (_wantsToTalk) Talk(true);
			WarmUpGoogle();
			Log(null, $"Bắt đầu · {Engine} · {(ReadAloud ? "đọc to" : "chỉ chữ")} · dịch đối phương {Name(QualityModel)}" +
				$" · lời tôi {Name(_settings.Model)} · giọng {Voice}" + (TradeOn ? " · thuật ngữ đông lạnh, hoa quả" : "") +
				(source != ConversationSource.Computer ? "" : _audio.LeavesOwnVoiceOut ? " · nghe tiếng máy tính" : " · nghe tiếng máy tính, lẫn cả tiếng MSTrans") +
				(_audio.CancelsEcho ? "" : " · không khử tiếng vọng"));
			return true;
		}
		finally
		{
			if (attempt == _startAttempt) _starting = false;
			Notify();
		}
	}

	/// <summary>With a Google voice, a key that does not work is told at once rather than at the first sentence.</summary>
	private void WarmUpGoogle()
	{
		if (GoogleName(Voice) == null) return;
		string key = _keys?.Google ?? "";
		if (key.Length == 0) return;
		Launch(async token =>
		{
			GoogleVoice.Failure? failure;
			try { failure = await Detached(_deps.GoogleWarmUp(key, token)); }
			catch (Exception error) when (error is not OperationCanceledException) { return; }
			if (failure != null) Problem = failure.Message;
		});
	}

	public void Stop()
	{
		if (_disposed) return;
		if (_starting && !_running)
		{
			// The microphone is still opening: it is closed once open.
			_startAttempt += 1;
			_starting = false;
			_wantsToTalk = false;
			Notify();
			return;
		}
		if (!_running) return;
		if (_talking) Talk(false);
		_wantsToTalk = false;
		_running = false;
		_level = 0;
		_hearsSpeech = false;
		StopSpeaking();
		try { _audio.Stop(); } catch (Exception) { }
		// Soniox is sent the last of the sound, then asked to settle all it heard.
		_draining = Engine == ConversationEngine.Soniox && (_sonioxToVietnamese != null || _sonioxToPartner != null);
		bool soniox = _draining;
		// After the sound already taken: the sentence being said still goes in.
		Listener? listener = _listener;
		if (listener != null)
		{
			_audio.OnAudioThread(() =>
			{
				listener.Flush();
				if (soniox) Post(DrainSoniox);
			});
		}
		else if (soniox)
		{
			DrainSoniox();
		}
		CloseLive();
		EndLiveCaptions(all: true);
		if (!_draining)
		{
			foreach (Caption current in _captions.Values.ToList()) FinishCaption(current.Id);
			_captions.Clear();
		}
		BillLive();
		_deps.KeepAwake(false);
		_store.Save(_meeting);
		Log(null, "Dừng");
		Notify();
	}

	/// <summary>The microphone stopped working (unplugged…): listening stops, what was heard is kept.</summary>
	private void MicrophoneFailed(string message)
	{
		if (!_running) return;
		Stop();
		Problem = message;
	}

	private void OnStorageFailed() => Post(() =>
	{
		if (_access) Problem = _store.LastError;
	});

	private void HeardLevel(double level, bool speaking)
	{
		if (!_running) return;
		// -60 dBFS (a quiet room) to -15 (a voice close by).
		_level = Math.Clamp((level + 60) / 45, 0.0, 1.0);
		_hearsSpeech = speaking;
		if (Engine == ConversationEngine.Live) EndLiveCaptions(all: false);
		if (Engine == ConversationEngine.Soniox)
		{
			ExpireSentences();
			TranslateAhead();
		}
		Notify();
	}

	// The Tôi nói button

	public void BeginTalk()
	{
		CheckAccess();
		if (_disposed) return;
		if (!_access)
		{
			Problem = NoAccess;
			return;
		}
		Talk(true);
	}

	public void EndTalk()
	{
		if (_disposed) return;
		Talk(false);
	}

	/// <summary>The button went down (true) or up. Pressed before listening started, listening starts.</summary>
	private void Talk(bool down)
	{
		_wantsToTalk = down;
		if (!_running)
		{
			if (down && !_starting) _ = StartAsync();
			Notify();
			return;
		}
		if (_talking == down) return;
		if (down)
		{
			// Listening to the computer's sound, the user's turn needs a microphone all the same.
			if (_audio.TalkProblem is { } unheard)
			{
				Problem = unheard;
				_wantsToTalk = false;
				return;
			}
			// The user speaks now: the computer stops reading what it was reading.
			StopSpeaking();
			if (Engine == ConversationEngine.Live)
			{
				OpenPartnerSession();
				if (_liveToPartner == null)
				{
					Problem = $"Dịch liền chưa nói được {Partner.Name}. Đổi Cách dịch sang Chính xác.";
					_wantsToTalk = false;
					return;
				}
			}
			if (Engine == ConversationEngine.Soniox)
			{
				// The partners' language was changed to one Soniox does not hear while it listened.
				if (!SonioxHearsPartner)
				{
					Problem = SonioxCannotHear;
					_wantsToTalk = false;
					return;
				}
				OpenSonioxPartner();
				_myVoice.Began(Trail(true)?.End ?? 0.0);
				// Whoever spoke in the room has stopped: their sentence ends now, as at Soniox's end of a
				// sentence, which it does not send while the user talks on.
				if (SonioxUsesGpt && _transcripts.TryGetValue(true, out SonioxTranscript? room))
				{
					foreach (SonioxTranscript.Sentence sentence in room.EndHere()) FinishSentence(sentence, true);
				}
			}
		}
		else if (Engine == ConversationEngine.Live)
		{
			// The sound said just before the button went up, then a moment of silence lets the last words through.
			_mineTailUntil = Millis() + MineTail;
			_partnerTailUntil = Millis() + 1500;
			PlayHeldMineAfterTail();
		}
		else if (Engine == ConversationEngine.Soniox)
		{
			// The sound said just before the button went up, then the user's last words are settled and
			// translated at once, not after a pause.
			_mineTailUntil = Millis() + MineTail;
			SonioxSession? session = _sonioxToPartner;
			Launch(async token =>
			{
				await Delay(MineTail + 50, token);
				if (!_running || _talking) return;
				_myVoice.Ended(Trail(true)?.End ?? 0.0);
				if (_sonioxToPartner == session && Sent(false) > 0) session?.Settle();
			});
		}
		_talking = down;
		Listener? listener = _listener;
		// From the computer's sound, the moments before the turn are the others', not the user's first word:
		// the audio gives the microphone's own instead, after the turn has begun.
		bool computer = _options.Source == ConversationSource.Computer;
		if (Engine == ConversationEngine.Accurate && listener != null)
		{
			_audio.OnAudioThread(() =>
			{
				if (down) listener.BeginMine(withRecent: !computer); else listener.EndMine();
			});
		}
		// A live engine takes the sound of a moment after the turn as the user's still (`_mineTailUntil`).
		_audio.SetTalking(down, Engine == ConversationEngine.Accurate ? 0 : (int)MineTail);
		Notify();
	}

	// Chính xác: sentence by sentence

	/// <summary>Someone else finished a sentence (after Dừng too: the sentence being said when it was pressed).</summary>
	private void HeardUtterance(SpeechSegmenter.Utterance utterance)
	{
		if (Engine != ConversationEngine.Accurate || _apiKey == null) return;
		Enqueue(utterance.Samples, mine: false, at: Millis() - (long)(utterance.Duration * 1000));
	}

	/// <summary>The user let go of the button (`last`), or a long turn goes on piece by piece.</summary>
	private void Said(short[] samples, bool first, bool last)
	{
		if (_apiKey == null) return;
		if (first) _heardThisTurn = false;
		double seconds = samples.Length / (double)Pcm.Rate;
		// Nothing louder than the room: the button was tapped, nobody spoke.
		double loudest = -100.0;
		for (int start = 0; start < samples.Length - SpeechSegmenter.Frame; start += SpeechSegmenter.Frame)
			loudest = Math.Max(loudest, Pcm.Dbfs(samples, start, start + SpeechSegmenter.Frame));
		if (seconds < 0.5 || loudest <= -50)
		{
			if (last && !_heardThisTurn) Problem = "Chưa nghe thấy bạn nói. Giữ nút Tôi nói (hoặc phím Space) trong lúc nói nhé.";
			return;
		}
		_heardThisTurn = true;
		Enqueue(samples, mine: true, at: Millis() - (long)(seconds * 1000));
	}

	private void Enqueue(short[] samples, bool mine, long at)
	{
		var entry = new Entry(Guid.NewGuid().ToString(), at, mine, mine ? Vi : "", "", "",
			mine ? Partner.Code : Vi, ConversationEntryState.Recognizing);
		_entries.Add(entry);
		_deps.WarmUp();
		// The user's own words go first (in the order said): the room is waiting for them.
		int place = _waiting.Count;
		if (mine)
		{
			int others = _waiting.FindIndex(waiting => !waiting.Mine);
			if (others >= 0) place = others;
		}
		_waiting.Insert(place, new Waiting(entry.Id, samples, mine));
		Notify();
		Pump();
	}

	private void Pump()
	{
		while (_inFlight < Parallel && _waiting.Count > 0)
		{
			Waiting next = _waiting[0];
			_waiting.RemoveAt(0);
			_inFlight += 1;
			Launch(async token =>
			{
				try
				{
					await Recognise(next.Id, next.Samples, token);
				}
				finally
				{
					_inFlight -= 1;
					Pump();
				}
			});
		}
	}

	private async Task Recognise(string id, short[] samples, CancellationToken token)
	{
		string? apiKey = _apiKey;
		if (apiKey == null) return;
		double seconds = samples.Length / (double)Pcm.Rate;
		long began = Millis();
		SpeechServices.Transcript transcript;
		try
		{
			byte[] wav = await Detached(Task.Run(() => Pcm.Wav(samples), token));
			transcript = await Transcribe(apiKey, wav, RecognitionPrompt(), token);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
			Remove(id);
			throw;
		}
		catch (Exception error)
		{
			_unrecognised[id] = samples;
			Fail(id, error);
			return;
		}
		Log(id, $"nhận {SpeedLog.Seconds((Millis() - began) / 1000.0)} · câu dài {SpeedLog.Seconds(seconds)}");
		_unrecognised.Remove(id);
		Charge(cost => cost.Transcribed(seconds));
		Entry? entry = Find(id);
		if (entry == null) return;
		string text = transcript.Text;
		// Noise the recognizer wrote words for, or the computer's own voice heard again.
		double said = entry.At / 1000.0;
		if (TranscriptFilter.IsNoise(text, seconds) || (!entry.Mine && _echo.IsEcho(text, said, said + seconds)))
		{
			if (entry.Mine) Problem = "Chưa nghe rõ bạn nói. Thử lại, nói gần micrô hơn.";
			Remove(id);
			return;
		}
		string language = LanguageOf(text, transcript.Language);
		Update(id, it =>
		{
			it.Text = text;
			it.Language = language;
		});
		await Translate(id, token);
	}

	/// <summary>One transcription, 40 seconds at most, asked once more after a network that blinked or a busy server.</summary>
	private async Task<SpeechServices.Transcript> Transcribe(string apiKey, byte[] wav, string prompt, CancellationToken token)
	{
		for (int attempt = 0; ; attempt++)
		{
			using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
			limit.CancelAfter(TranscribeLimit);
			try
			{
				return await Detached(_deps.Transcribe(apiKey, wav, prompt, limit.Token));
			}
			catch (OperationCanceledException) when (!token.IsCancellationRequested)
			{
				throw SpeechError.Network();
			}
			catch (SpeechError error) when (error.Transient && attempt == 0)
			{
				await Delay(350, token);
			}
		}
	}

	private async Task Translate(string id, CancellationToken token)
	{
		string? apiKey = _apiKey;
		if (apiKey == null) return;
		Entry? entry = Find(id);
		if (entry == null) return;
		// A Vietnamese speaker in the room: shown as they said it.
		if (!entry.Mine && entry.IsVietnamese)
		{
			Update(id, it =>
			{
				it.Target = Vi;
				it.State = ConversationEntryState.Done;
			});
			Record(id);
			return;
		}
		if (!entry.Mine) NoteSpoken(entry.Language, entry.Text);
		ConversationLanguage target = entry.Mine ? Partner : ConversationLanguage.Vietnamese;
		Update(id, it =>
		{
			it.Target = target.Code;
			it.State = ConversationEntryState.Translating;
			it.Problem = null;
		});
		// What the partners hear is the user's own words: the app's translation model. The others' words
		// are only read by the user: the cheaper model by default.
		string model = entry.Mine ? _settings.Model : QualityModel;
		long began = Millis();
		try
		{
			SpokenTranslation result = await GptTranslation(entry, target, model, apiKey, token);
			Charge(cost => cost.Used(result.Usage, model));
			Log(id, $"GPT {Name(model)} {SpeedLog.Seconds((Millis() - began) / 1000.0)}");
			Update(id, it =>
			{
				it.Translation = result.Text;
				it.State = ConversationEntryState.Done;
			});
			Record(id);
			if (entry.Mine || ReadAloud) Say(result.Text, entry.Mine, target, entry: id);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception error)
		{
			Fail(id, error);
		}
	}

	private void Fail(string id, Exception error)
	{
		string message = Message(error);
		Update(id, it =>
		{
			it.State = ConversationEntryState.Failed;
			it.Problem = message;
		});
	}

	public void Retry(string id)
	{
		CheckAccess();
		if (_disposed || !_access) return;
		Entry? entry = Find(id);
		if (entry == null || entry.State != ConversationEntryState.Failed) return;
		if (string.IsNullOrEmpty(_apiKey))
		{
			string key = _deps.Keys(_settings).OpenAi;
			if (key.Length == 0)
			{
				Problem = NoOpenAi;
				return;
			}
			_apiKey = key;
		}
		if (_unrecognised.TryGetValue(id, out short[]? samples))
		{
			Update(id, it =>
			{
				it.State = ConversationEntryState.Recognizing;
				it.Problem = null;
			});
			Launch(token => Recognise(id, samples, token));
		}
		else if (entry.Text.Length > 0)
		{
			Launch(token => Translate(id, token));
		}
	}

	/// <summary>Reads a translation aloud again: at once, in Chỉ chữ too, and after listening has stopped.</summary>
	public void Repeat(string id)
	{
		CheckAccess();
		if (_disposed || !_access) return;
		Entry? entry = Find(id);
		if (entry == null || entry.Translation.Length == 0) return;
		_keys ??= _deps.Keys(_settings);
		_apiKey ??= _keys.OpenAi;
		ConversationLanguage language = ConversationLanguage.OfCode(entry.Target);
		if (_running) Say(entry.Translation, entry.Mine, language, requested: true);
		else SayAlone(entry.Translation, language);
	}

	/// <summary>A foreign sentence long enough to tell: "Tự động" now means its language.</summary>
	private void NoteSpoken(string code, string text)
	{
		if (code == Vi || TranscriptFilter.SyllableCount(text) < 4) return;
		ConversationLanguage? language = ConversationLanguage.Named(code)
			?? ConversationLanguage.Named(ConversationLanguage.FromChatCode(PartnerLanguage.Language(text) ?? ""));
		if (language == null) return;
		_detectedPartner = language.Code;
		_settings.LastPartnerLanguage = ConversationLanguage.ChatCode(language.Code);
	}

	/// <summary>Vietnamese written with its marks.</summary>
	internal static bool IsVietnamese(string text) => PartnerLanguage.Detect(text) == Vi && PartnerLanguage.HasVietnameseMarks(text);

	/// <summary>
	/// The language a sentence was spoken in: what the recognizer heard, checked against the text
	/// (Vietnamese written with its marks is Vietnamese, whatever was heard).
	/// </summary>
	internal static string LanguageOf(string text, string? heard)
	{
		if (IsVietnamese(text)) return Vi;
		if (!string.IsNullOrEmpty(heard))
		{
			if (heard == "zh" && PartnerLanguage.Detect(text) == "zh-Hant") return "zh-Hant";
			return heard;
		}
		string? detected = PartnerLanguage.Language(text);
		return detected == null ? "en" : ConversationLanguage.FromChatCode(detected);
	}

	/// <summary>Who GPT is told said a sentence, with the name the user gave that voice.</summary>
	private string Who(Entry entry) => SpokenContext.SpeakerOf(entry.Mine, entry.Speaker, _meeting.NameOf(entry.Speaker));

	/// <summary>
	/// What `entry` is translated with: who said it, the meeting's latest sentences before it (those still
	/// being translated too: several are at once) with who said them and their translations once done
	/// (names and terms stay the same from one sentence to the next), and the topic.
	/// </summary>
	private SpokenContext SpokenContextOf(Entry entry)
	{
		List<SpokenContext.Line> lines = _entries.Where(it => it.At < entry.At && it.Text.Length > 0).TakeLast(ContextLines)
			.Select(it => new SpokenContext.Line(Who(it), it.Text, it.State == ConversationEntryState.Done ? it.Translation : ""))
			.ToList();
		return new SpokenContext(Who(entry), lines, Topic, TradeOn ? Trade.Prompt : "");
	}

	/// <summary>
	/// GPT's translation of `entry`, asked a second time alongside when the first answer is slow: whichever
	/// comes first is taken and the other cancelled. It fails only once both have.
	/// </summary>
	private async Task<SpokenTranslation> GptTranslation(Entry entry, ConversationLanguage target, string model, string key, CancellationToken token)
	{
		var translate = _deps.Translate;
		string text = entry.Text;
		SpokenContext context = SpokenContextOf(entry);
		SpokenProfile user = SpokenProfile.Of(_settings);
		double patience = model == AppSettings.LunaModel ? LunaPatience : SolPatience;
		using var asks = CancellationTokenSource.CreateLinkedTokenSource(token);
		var answers = new List<Task<SpokenTranslation>>();
		Task<SpokenTranslation> Ask()
		{
			// The second on a connection of its own: a stalled one would hold it too.
			bool spare = answers.Count > 0;
			Task<SpokenTranslation> answer = Detached(translate(key, text, target, context, user, model, spare, asks.Token));
			answers.Add(answer);
			return answer;
		}
		try
		{
			Task<SpokenTranslation> first = Ask();
			if (await Task.WhenAny(first, Delay((long)(patience * 1000), asks.Token)) != first)
			{
				token.ThrowIfCancellationRequested();
				Log(entry.Id, $"GPT chưa xong sau {SpeedLog.Seconds(patience)}: hỏi thêm lần nữa");
				Ask();
			}
			var pending = new List<Task<SpokenTranslation>>(answers);
			Exception? failure = null;
			while (pending.Count > 0)
			{
				Task<SpokenTranslation> answered = await Task.WhenAny(pending);
				pending.Remove(answered);
				if (answered.IsCompletedSuccessfully) return answered.Result;
				token.ThrowIfCancellationRequested();
				failure = answered.Exception?.InnerException ?? failure;
			}
			throw failure ?? SpeechError.Network();
		}
		finally
		{
			asks.Cancel();
			foreach (Task<SpokenTranslation> answer in answers)
				_ = answer.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
		}
	}

	/// <summary>Names and terms the recognizer should spell right: the glossary only.</summary>
	private string RecognitionPrompt()
	{
		var terms = new List<string>();
		foreach (TranslationGlossaryEntry item in TranslationGlossary.Parse(_settings.GlossaryText, 1_000))
		{
			foreach (string side in item.Keep ? new[] { item.Source } : new[] { item.Source, item.Target })
			{
				string term = side.Trim();
				if (term.Length > 0 && term.Length <= 40) terms.Add(term);
			}
		}
		return terms.Count == 0 ? "" : "Thuật ngữ / Terms: " + string.Join(", ", terms.Take(40));
	}

	/// <summary>Into the minutes, in the order things were said.</summary>
	private void Record(string id)
	{
		Entry? entry = Find(id);
		if (entry == null || entry.Text.Length == 0) return;
		var line = new Meeting.Line(entry.At, entry.Mine, entry.Language, entry.Text, entry.Translation, entry.Target,
			entry.Speaker.Length == 0 ? null : entry.Speaker);
		int recorded = entry.RecordedLine == null ? -1 : _meeting.Lines.IndexOf(entry.RecordedLine);
		if (recorded >= 0) _meeting.Lines[recorded] = line;
		else
		{
			int index = _meeting.Lines.FindLastIndex(it => it.At <= line.At);
			_meeting.Lines.Insert(index < 0 ? 0 : index + 1, line);
		}
		entry.RecordedLine = line;
		BillLive();
		_store.Save(_meeting);
	}

	/// <summary>Into the meeting's cost (kept with it).</summary>
	private void Charge(Action<CostMeter> change)
	{
		_meeting.Cost ??= new CostMeter();
		change(_meeting.Cost);
	}

	private void BillLive()
	{
		if (_unbilledLive <= 0) return;
		double seconds = _unbilledLive;
		bool soniox = Engine == ConversationEngine.Soniox;
		_unbilledLive = 0;
		Charge(cost => cost.Streamed(seconds, soniox));
	}

	private Entry? Find(string id)
	{
		foreach (Entry entry in _entries)
			if (entry.Id == id) return entry;
		return null;
	}

	/// <summary>Only a change is drawn: Soniox sends its guesses again with every message, mostly the same.</summary>
	private void Update(string id, Action<Entry> change)
	{
		Entry? entry = Find(id);
		if (entry == null) return;
		var before = entry.Look();
		change(entry);
		if (!entry.Look().Equals(before)) Notify();
	}

	private void Remove(string id)
	{
		_entries.RemoveAll(entry => entry.Id == id);
		_unrecognised.Remove(id);
		if (_ahead.Remove(id, out Ahead? state)) state.Job?.Cancel();
		Notify();
	}

	// Meetings

	public IReadOnlyList<Meeting> SavedMeetings() => _store.All();

	private bool Busy => _running || _starting || _draining || _summarizing || Settling;

	/// <summary>The meeting so far goes to the saved ones; the next starts empty.</summary>
	public void NewMeeting()
	{
		if (_disposed || Busy) return;
		BillLive();
		_store.Save(_meeting);
		Load(new Meeting());
		Notify();
	}

	public void OpenMeeting(Meeting meeting)
	{
		if (_disposed || Busy) return;
		BillLive();
		_store.Save(_meeting);
		Load(meeting.CopyDeep());
		Notify();
	}

	public void DeleteMeeting(Meeting meeting)
	{
		if (_disposed) return;
		bool current = meeting.Id == _meeting.Id;
		if (current && Busy) return;
		if (current) Load(new Meeting());
		_store.Delete(meeting);
		Notify();
	}

	/// <summary>
	/// The user says who a voice is ("Người 2" is anh Vương), for the screen, the minutes and GPT's forms of
	/// address; an empty name takes it back. The same name on two numbers: one person.
	/// </summary>
	public void NameSpeaker(string number, string name)
	{
		if (_disposed || string.IsNullOrEmpty(number)) return;
		string clean = Meeting.CleanName(name);
		Dictionary<string, string> names = _meeting.SpeakerNames ?? new Dictionary<string, string>(StringComparer.Ordinal);
		if (clean.Length == 0) names.Remove(number);
		else names[number] = clean;
		_meeting.SpeakerNames = names.Count == 0 ? null : names;
		if (_meeting.Lines.Count > 0) _store.Save(_meeting);
		Log(null, clean.Length == 0 ? $"Bỏ tên Người {number}" : $"Đặt tên cho Người {number}");
		Notify();
	}

	private void Load(Meeting meeting)
	{
		_meeting = meeting;
		// Another meeting: its voices are numbered from its own last number (openSoniox counts them).
		_roster = new SpeakerRoster();
		_entries.Clear();
		_heardTimes.Clear();
		foreach (Ahead state in _ahead.Values.ToList()) state.Job?.Cancel();
		_ahead.Clear();
		_unrecognised.Clear();
		_voiced.Clear();
		_detectedPartner = null;
		_problem = _access ? null : NoAccess;
		foreach (Meeting.Line line in meeting.Lines)
		{
			_entries.Add(new Entry(Guid.NewGuid().ToString(), line.At, line.Mine, line.Language, line.Text, line.Translation,
				line.Target, ConversationEntryState.Done, line.Speaker ?? ""));
			if (!line.Mine) NoteSpoken(line.Language, line.Text);
		}
	}

	/// <summary>What the meeting is about, in the user's words ("báo giá máy CNC với nhà cung cấp Thâm Quyến").</summary>
	public void SetTopic(string topic)
	{
		if (_disposed) return;
		string value = topic.Trim();
		if (value.Length > LongestTopic) value = value[..LongestTopic];
		_meeting.Topic = value.Length == 0 ? null : value;
		_store.Save(_meeting);
		Log(null, value.Length == 0 ? "Bỏ chủ đề cuộc họp" : $"Chủ đề cuộc họp: {TranscriptFilter.SyllableCount(value)} âm tiết");
		Notify();
	}

	/// <summary>Minutes of the meeting in Vietnamese, written by the app's model.</summary>
	public async Task SummarizeAsync()
	{
		CheckAccess();
		if (_disposed || !_access || _summarizing || _meeting.Lines.Count == 0 || Settling) return;
		string key = _deps.Keys(_settings).OpenAi;
		if (key.Length == 0)
		{
			Problem = NoOpenAi;
			return;
		}
		_problem = null;
		_summarizing = true;
		Notify();
		Meeting snapshot = _meeting.CopyDeep();
		snapshot.Summary = null;
		string model = _settings.Model;
		CancellationToken token = _life.Token;
		try
		{
			SpokenTranslation summary = await Detached(_deps.Write(key, model, SpokenPrompt.SummaryInstructions, snapshot.Transcript, token));
			if (_disposed || token.IsCancellationRequested) return;
			Charge(cost => cost.Used(summary.Usage, model));
			if (_meeting.Id == snapshot.Id && _meeting.Lines.Count == snapshot.Lines.Count && _meeting.Topic == snapshot.Topic)
				_meeting.Summary = summary.Text;
			else
				_problem = "Cuộc họp vừa có thêm nội dung. Hãy tóm tắt lại sau khi nói xong.";
			_store.Save(_meeting);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
		}
		catch (Exception error)
		{
			if (!_disposed) _problem = Message(error);
		}
		finally
		{
			if (!_disposed && !token.IsCancellationRequested) _summarizing = false;
			Notify();
		}
	}

	// Speed log

	/// <summary>A line of the speed log (`id`: the sentence it is about, by the start of its id).</summary>
	private void Log(string? id, string text) =>
		_speedLog.Add(id == null ? text : $"{id[..Math.Min(4, id.Length)].ToUpperInvariant()} {text}");

	/// <summary>For the user to send when Hội thoại feels slow: timings, languages and lengths, never words.</summary>
	public string SpeedLogText => $"MSTrans Windows {AppIdentity.DisplayVersion} · nhật ký tốc độ Hội thoại\n" + _speedLog.Text;

	// Access, errors, closing

	public void CheckAccess()
	{
		if (_disposed) return;
		bool allowed = _deps.HasAccess();
		if (allowed == _access) return;
		if (!allowed)
		{
			Abort(NoAccess, accessLost: true);
			return;
		}
		_access = true;
		if (_problem == NoAccess) _problem = null;
		Notify();
	}

	/// <summary>Stops listening and lets go of everything still being done, now (access lost, the window closed).</summary>
	public void Cancel()
	{
		if (_disposed) return;
		Abort(null, accessLost: false);
	}

	private void Abort(string? message, bool accessLost)
	{
		_startAttempt += 1;
		bool wasRunning = _running;
		_running = _starting = _talking = _wantsToTalk = false;
		// What the microphone still has on its way is let go of too.
		if (_listener is { } listener)
		{
			listener.OnUtterance = null;
			listener.OnMine = null;
			listener.OnLevel = null;
			listener.OnChunk = null;
			_listener = null;
		}
		_level = 0;
		_hearsSpeech = false;
		_waiting.Clear();
		StopSpeaking();
		if (wasRunning)
		{
			try { _audio.Stop(); } catch (Exception) { }
		}
		try { _audio.StopAlone(); } catch (Exception) { }
		_aloneTask = null;
		_draining = false;
		_drainJob = null;
		_liveToVietnamese?.Close();
		_liveToPartner?.Close();
		_liveToVietnamese = null;
		_liveToPartner = null;
		CloseSoniox();
		// Every job is cancelled (each gives back what it holds as it ends).
		CancellationTokenSource old = _life;
		_life = new CancellationTokenSource();
		old.Cancel();
		foreach (Ahead state in _ahead.Values.ToList()) state.Job?.Cancel();
		_ahead.Clear();
		_captions.Clear();
		_liveCaptions.Clear();
		_liveEntries.Clear();
		_sonioxEntries.Clear();
		_transcripts.Clear();
		_heardTimes.Clear();
		_unrecognised.Clear();
		_heldMine.Clear();
		_playingAloud = 0;
		_playingMine = 0;
		_speaking = false;
		_speakingMine = false;
		_entries.RemoveAll(entry => entry.State is ConversationEntryState.Recognizing or ConversationEntryState.Translating
			or ConversationEntryState.Preview);
		_summarizing = false;
		BillLive();
		_deps.KeepAwake(false);
		_store.Save(_meeting);
		if (accessLost) _access = false;
		_problem = _access ? message : NoAccess;
		Notify();
	}

	public void Dispose()
	{
		if (_disposed) return;
		Abort(null, accessLost: false);
		_disposed = true;
		_accessTimer.Dispose();
		_audio.OnSamples = null;
		_audio.OnFailure = null;
		_store.StorageFailed -= OnStorageFailed;
		_life.Cancel();
		try { _audio.Dispose(); } catch (Exception) { }
		_store.Flush();
		_ownContext?.Dispose();
	}

	/// <summary>A message the user can read, without any key in it.</summary>
	private string Message(Exception error) => Masked(error switch
	{
		SpeechError or GoogleVoice.Failure or ConversationAudioException or WindowsVoice.Missing or WindowsVoice.Failure => error.Message,
		HttpRequestException or IOException or TimeoutException => SpeechError.Network().Message,
		OperationCanceledException => "OpenAI trả lời quá lâu. Thử lại.",
		_ => error.Message.Length > 0 ? error.Message : "Lỗi không rõ.",
	});

	/// <summary>`text` with any of the user's keys in it hidden (a server's message may repeat what it was sent).</summary>
	private string Masked(string text)
	{
		ConversationKeys keys = _keys ?? _deps.Keys(_settings);
		foreach (string key in new[] { keys.OpenAi, keys.Soniox, keys.Google })
		{
			if (key.Length >= 6) text = text.Replace(key, "[ẩn]", StringComparison.Ordinal);
		}
		return text;
	}
}
