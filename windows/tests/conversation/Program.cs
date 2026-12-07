using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using TransLinguaWindows;
using TransLinguaWindows.Conversation;

// Hội thoại end to end on Windows: a scripted microphone and speaker, the services faked. No real
// microphone is opened, no key is used, nothing is sent outside.
Environment.SetEnvironmentVariable("MSTRANS_TEST_MODE", "1");
Environment.SetEnvironmentVariable("MSTRANS_TEST_DATA_DIR", Path.Combine(Path.GetTempPath(), "mstrans-conversation-" + Guid.NewGuid().ToString("N")));

var tests = new (string Name, Func<Task> Run)[]
{
	("Chính xác: a meeting sentence by sentence (the phones' test)", Meetings.SentenceBySentence),
	("Chính xác: without echo cancelling, the others' translation is read once the room pauses", Meetings.WaitsForPause),
	("Cancelled: what was still being recognised is let go of, nothing late is shown or read", Meetings.CancelLetsGo),
	("The microphone fails: listening stops, the reason is shown", Meetings.MicrophoneFails),
	("Dịch liền: a quiet room is not sent; a caption becomes a sentence translated again by GPT and read", Meetings.LiveMeeting),
	("Soniox: the room's sentence with its translation; stopping settles the last words", Meetings.SonioxMeeting),
};

int failed = 0;
foreach (var test in tests)
{
	try
	{
		await test.Run().WaitAsync(TimeSpan.FromSeconds(60));
		Console.WriteLine("PASS " + test.Name);
	}
	catch (Exception error)
	{
		failed++;
		Console.WriteLine("FAIL " + test.Name + ": " + error.Message);
	}
}
Console.WriteLine($"{tests.Length - failed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

static class Meetings
{
	private const string Question = "这个价格是多少？";
	private const string QuestionVi = "Giá này bao nhiêu?";
	private const string Offer = "Nếu anh đặt năm trăm chiếc, bên em giảm năm phần trăm";
	private const string OfferZh = "如果您订五百台，我们优惠百分之五";

	public static async Task SentenceBySentence()
	{
		using var meeting = new Harness();
		meeting.Set(o => o with { ReadAloud = true, Voice = ConversationVoice.OpenAi });
		Check(await meeting.Start(), "started: " + meeting.State.Problem);
		Check(meeting.Audio.Started, "the microphone is open");
		var sound = new Sound();
		meeting.Audio.Feed(sound.Quiet(1.0), sound.Speech(2.0), sound.Quiet(1.2));
		var state = await meeting.Until(s => s.Entries.FirstOrDefault()?.State == ConversationEntryState.Done, "the first sentence translated");
		var first = state.Entries[0];
		Check(first.Language == "zh" && first.Translation == QuestionVi && !first.Mine, $"the others' sentence: {first}");
		Check(state.DetectedPartner == "zh", "Tự động follows the others' language: " + state.DetectedPartner);
		await Until(() => meeting.Audio.PlayedBytes > 0, "the translation read aloud");

		meeting.MineNext = true;
		meeting.Do(m => m.BeginTalk());
		long before = meeting.Audio.PlayedBytes;
		meeting.Audio.Feed(sound.Speech(3.0));
		meeting.Do(m => m.EndTalk());
		state = await meeting.Until(s => s.Entries.Count >= 2 && s.Entries[1].State == ConversationEntryState.Done, "the user's sentence translated");
		var mine = state.Entries[1];
		Check(mine.Mine && mine.Target == "zh" && mine.Translation == OfferZh, $"the user's sentence, into the partners' language: {mine}");
		await Until(() => meeting.Audio.PlayedBytes >= before + 48_000, "the user's words read to the partners");

		meeting.Do(m => m.Stop());
		state = meeting.State;
		Check(!state.Running && state.Meeting.Lines.Count == 2, $"stopped, two lines kept: {state.Meeting.Lines.Count}");
		Check(state.Spent > 0, "the meeting's cost is counted");
		await Until(() => new MeetingStore(meeting.Folder).All().FirstOrDefault()?.Lines.Count == 2, "the meeting saved");
		Check(meeting.Run(m => m.SpeedLogText).Contains("Bắt đầu"), "the speed log tells the start");
	}

	public static async Task WaitsForPause()
	{
		using var meeting = new Harness();
		meeting.Set(o => o with { ReadAloud = true });
		Check(await meeting.Start(), "started");
		var sound = new Sound();
		// A sentence, then the room talks on.
		meeting.Audio.Feed(sound.Quiet(1.0), sound.Speech(2.0), sound.Quiet(1.0), sound.Speech(1.5));
		await meeting.Until(s => s.Entries.FirstOrDefault()?.State == ConversationEntryState.Done, "the first sentence translated");
		await Task.Delay(1000);
		Check(meeting.Audio.PlayedBytes == 0, "not read over the room");
		meeting.Audio.Feed(sound.Quiet(1.2));
		await Until(() => meeting.Audio.PlayedBytes > 0, "read once the room pauses");
	}

	public static async Task CancelLetsGo()
	{
		using var meeting = new Harness();
		meeting.Set(o => o with { ReadAloud = true });
		meeting.HoldTranscription = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		Check(await meeting.Start(), "started");
		var sound = new Sound();
		meeting.Audio.Feed(sound.Quiet(1.0), sound.Speech(2.0), sound.Quiet(1.2));
		await meeting.Until(s => s.Entries.Any(e => e.State == ConversationEntryState.Recognizing), "a sentence being recognised");
		meeting.Do(m => m.Cancel());
		meeting.HoldTranscription.TrySetResult();
		await Task.Delay(800);
		var state = meeting.State;
		Check(!state.Running && state.Entries.Count == 0 && meeting.Audio.PlayedBytes == 0 && !meeting.Audio.Started,
			$"let go of: running {state.Running}, {state.Entries.Count} entries, {meeting.Audio.PlayedBytes} bytes read");
	}

	public static async Task MicrophoneFails()
	{
		using var meeting = new Harness();
		Check(await meeting.Start(), "started");
		const string reason = "Micrô đã ngắt kết nối hoặc ngừng gửi âm thanh. Kiểm tra thiết bị rồi bấm Nghe để thử lại.";
		await Task.Run(() => meeting.Audio.OnFailure!(reason));
		var state = await meeting.Until(s => !s.Running, "listening stopped");
		Check(state.Problem == reason, "the reason shown: " + state.Problem);
	}

	public static async Task LiveMeeting()
	{
		using var meeting = new Harness();
		meeting.Set(o => o with { Engine = ConversationEngine.Live, PartnerCode = "zh", ReadAloud = true });
		Check(await meeting.Start(), "started: " + meeting.State.Problem);
		await Until(() => meeting.Sockets.Count == 2, "two sessions: the room's and the user's");
		ScriptSocket room = await meeting.Socket(text => text == LiveEvent.LanguageMessage("vi"));
		var sound = new Sound();
		meeting.Audio.Feed(sound.Quiet(1.5));
		await Task.Delay(300);
		Check(room.Sent.Count(x => x.Contains("input_audio_buffer.append")) == 0, "a quiet room is not sent (paid by the minute)");
		meeting.Audio.Feed(sound.Speech(1.5));
		await Until(() => room.Sent.Any(x => x.Contains("input_audio_buffer.append")), "speech is sent");
		room.Feed("""{"type":"session.created"}""");
		room.Feed("{\"type\":\"session.input_transcript.delta\",\"delta\":\"" + Question + "\"}");
		room.Feed("{\"type\":\"session.output_transcript.delta\",\"delta\":\"Giá này là bao nhiêu?\"}");
		// The room falls quiet, as it goes by.
		using var quiet = new CancellationTokenSource();
		Task pauses = meeting.Audio.FeedInTime(() => sound.Quiet(0.1), quiet.Token);
		try
		{
			var state = await meeting.Until(s => s.Entries.Any(e => e.Text.Contains("这个价格") && e.State == ConversationEntryState.Done), "the caption done");
			var entry = state.Entries.First(e => e.Text.Contains("这个价格"));
			Check(entry.Translation == QuestionVi, "translated again by GPT: " + entry.Translation);
			Check(meeting.Translated.Contains(Question), "GPT was given what was said");
			await Until(() => meeting.Audio.PlayedBytes > 0, "GPT's translation read in the pause (the live voice is not played without echo cancelling)");
		}
		finally
		{
			quiet.Cancel();
			await pauses;
		}
		meeting.Do(m => m.Stop());
		await Until(() => room.Sent.Contains(LiveEvent.CloseMessage), "the session closed on stop");
	}

	public static async Task SonioxMeeting()
	{
		using var meeting = new Harness(soniox: true);
		meeting.Set(o => o with { Engine = ConversationEngine.Soniox, PartnerCode = "zh" });
		Check(await meeting.Start(), "started: " + meeting.State.Problem);
		ScriptSocket room = await meeting.Socket(text => text.Contains("enable_speaker_diarization"));
		var greeting = JsonNode.Parse(room.Sent[0])!;
		Check((string)greeting["model"]! == "stt-rt-v6" && (string)greeting["translation"]!["target_language"]! == "vi", "the room's greeting");
		var sound = new Sound();
		meeting.Audio.Feed(sound.Speech(1.0));
		await Until(() => room.BinaryCount > 0, "the room's sound sent");
		room.Feed("{\"tokens\":[{\"text\":\"" + Question + "\",\"is_final\":true,\"language\":\"zh\",\"speaker\":\"1\",\"start_ms\":0,\"end_ms\":900}," +
			"{\"text\":\"Giá này là bao nhiêu?\",\"is_final\":true,\"language\":\"vi\",\"translation_status\":\"translation\"}," +
			"{\"text\":\"<end>\",\"is_final\":true}],\"final_audio_proc_ms\":1000,\"total_audio_proc_ms\":1000}");
		var state = await meeting.Until(s => s.Entries.Any(e => e.Text == Question && e.State == ConversationEntryState.Done), "the sentence done");
		var entry = state.Entries.First(e => e.Text == Question);
		Check(!entry.Mine && entry.Language == "zh" && entry.Translation.Length > 0, $"the room's sentence: {entry}");
		meeting.Do(m => m.Stop());
		await Until(() => room.Sent.Contains(""), "the last of the sound settled: an empty message ends it");
		room.Feed("""{"tokens":[],"finished":true}""");
		room.FeedClose();
		await meeting.Until(s => !s.Settling, "nothing left settling");
	}

	public static void Check(bool ok, string what)
	{
		if (!ok) throw new InvalidOperationException(what);
	}

	public static async Task Until(Func<bool> condition, string what, int seconds = 10)
	{
		for (int i = 0; i < seconds * 50 && !condition(); i++) await Task.Delay(20);
		Check(condition(), "timed out: " + what);
	}
}

/// <summary>A model on its own thread, with the faked microphone, speaker and services.</summary>
sealed class Harness : IDisposable
{
	private readonly ModelContext _context = new("kiểm thử Hội thoại");
	private readonly ConversationModel _model;
	private readonly List<ScriptSocket> _sockets = new();
	private readonly List<string> _translated = new();

	public Harness(bool soniox = false)
	{
		Folder = Path.Combine(Path.GetTempPath(), "mstrans-meetings-" + Guid.NewGuid().ToString("N"));
		var keys = new ConversationKeys("sk-test-openai", soniox ? "soniox-test" : "", "");
		var dependencies = new ConversationDependencies
		{
			HasAccess = () => true,
			Keys = _ => keys,
			WarmUp = () => { },
			KeepAwake = _ => { },
			Transcribe = async (_, wav, _, _) =>
			{
				if (wav.Length <= 44) throw new InvalidOperationException("an empty recording");
				if (HoldTranscription is { } hold) await hold.Task;
				return MineNext ? new SpeechServices.Transcript("Nếu anh đặt năm trăm chiếc, bên em giảm năm phần trăm", "vi")
					: new SpeechServices.Transcript("这个价格是多少？", "zh");
			},
			Translate = (_, text, target, _, _, _, _, _) =>
			{
				lock (_translated) _translated.Add(text);
				return Task.FromResult(new SpokenTranslation(target.Code == "vi" ? "Giá này bao nhiêu?" : "如果您订五百台，我们优惠百分之五",
					new TokenUsage(800, 0, 40)));
			},
			Write = (_, _, _, _, _) => Task.FromResult(new SpokenTranslation("Tóm tắt")),
			OpenAiVoice = (_, _, _, _, heard, _) =>
			{
				var pcm = new byte[48_000];
				heard(pcm[..24_000]);
				return Task.FromResult(pcm);
			},
			WindowsVoice = (_, _, _) => Task.FromResult(new byte[48_000]),
			GoogleVoice = (_, _, _, _, _) => Task.FromResult(new byte[48_000]),
			GoogleWarmUp = (_, _) => Task.FromResult<GoogleVoice.Failure?>(null),
			Connect = (_, _, _) =>
			{
				var socket = new ScriptSocket();
				lock (_sockets) _sockets.Add(socket);
				return Task.FromResult<WebSocket>(socket);
			},
		};
		_model = _context.Run(() => new ConversationModel(new AppSettings(), Audio, new MeetingStore(Folder), dependencies));
	}

	public FakeAudio Audio { get; } = new();
	public string Folder { get; }
	public volatile bool MineNext;
	public TaskCompletionSource? HoldTranscription;

	public List<ScriptSocket> Sockets
	{
		get { lock (_sockets) return _sockets.ToList(); }
	}

	public List<string> Translated
	{
		get { lock (_translated) return _translated.ToList(); }
	}

	public ConversationViewState State => _context.Run(() => _model.Snapshot);

	public void Do(Action<ConversationModel> action) => _context.Run(() => action(_model));

	public T Run<T>(Func<ConversationModel, T> work) => _context.Run(() => work(_model));

	public void Set(Func<ConversationOptions, ConversationOptions> change) => Do(m => m.SetOptions(change(m.Snapshot.Options)));

	public Task<bool> Start() => _context.Run(() => _model.StartAsync());

	public async Task<ConversationViewState> Until(Func<ConversationViewState, bool> condition, string what, int seconds = 10)
	{
		ConversationViewState state = State;
		for (int i = 0; i < seconds * 50 && !condition(state); i++)
		{
			await Task.Delay(20);
			state = State;
		}
		if (!condition(state))
		{
			throw new InvalidOperationException($"timed out: {what} (running {state.Running}, problem {state.Problem}, entries: " +
				string.Join(" | ", state.Entries.Select(e => $"{e.State} {e.Text} → {e.Translation}")) + ")");
		}
		return state;
	}

	/// <summary>The session whose first message matches.</summary>
	public async Task<ScriptSocket> Socket(Func<string, bool> first)
	{
		ScriptSocket? found = null;
		await Meetings.Until(() => (found = Sockets.FirstOrDefault(s => s.Sent.Count > 0 && first(s.Sent[0]))) != null, "the session opened");
		return found!;
	}

	public void Dispose()
	{
		try { _context.Run(_model.Dispose); } catch { }
		_context.Dispose();
		try { Directory.Delete(Folder, recursive: true); } catch { }
	}
}

/// <summary>A microphone fed by the test, and a speaker that has heard each sound at once.</summary>
sealed class FakeAudio : IConversationAudio
{
	private readonly object _audioThread = new();
	private long _played;

	public Action<short[]>? OnSamples { get; set; }
	public Action<string>? OnFailure { get; set; }
	public bool CancelsEcho => false;
	public volatile bool Started;
	public long PlayedBytes => Interlocked.Read(ref _played);

	public void Start(bool echoCancelling) => Started = true;
	public void SetEchoCancelling(bool on) { }
	public void Stop() => Started = false;

	public void OnAudioThread(Action block)
	{
		lock (_audioThread) block();
	}

	/// <summary>The microphone's sound, a tenth of a second at a time, on the "audio thread".</summary>
	public void Feed(params short[][] parts)
	{
		foreach (short[] samples in parts)
		{
			for (int i = 0; i < samples.Length; i += 2_400)
			{
				short[] chunk = samples[i..Math.Min(samples.Length, i + 2_400)];
				lock (_audioThread) OnSamples?.Invoke(chunk);
			}
		}
	}

	/// <summary>Sound fed as time goes by, a tenth of a second every tenth of a second.</summary>
	public async Task FeedInTime(Func<short[]> next, CancellationToken stop)
	{
		while (!stop.IsCancellationRequested)
		{
			Feed(next());
			try { await Task.Delay(100, stop); } catch (OperationCanceledException) { }
		}
	}

	public void Play(byte[] pcm, Action done)
	{
		Interlocked.Add(ref _played, pcm.Length);
		done();
	}

	public double Backlog => 0;
	public void SetRate(float rate) { }
	public void StopPlayback() { }
	public void PlayAlone(byte[] pcm, Action done) => done();
	public void StopAlone() { }
	public void Dispose() => Started = false;
}

/// <summary>Room noise and speech-like sound, the same every time (the phones' test sound).</summary>
sealed class Sound
{
	private ulong _state = 7;

	private double Next()
	{
		_state = unchecked(_state * 6364136223846793005UL + 1442695040888963407UL);
		return (long)(_state >> 11) % 2000 / 1000.0 - 1;
	}

	public short[] Quiet(double seconds, double db = -62)
	{
		double amplitude = Math.Pow(10, db / 20) * 32768 * 1.7;
		var samples = new short[(int)(seconds * 24_000)];
		for (int i = 0; i < samples.Length; i++) samples[i] = (short)Math.Clamp(Next() * amplitude, -32767, 32767);
		return samples;
	}

	/// <summary>A voice whose loudness rises and falls four times a second (syllables), over room noise.</summary>
	public short[] Speech(double seconds, double db = -26)
	{
		double amplitude = Math.Pow(10, db / 20) * 32768 * 1.41;
		short[] floor = Quiet(seconds);
		var samples = new short[floor.Length];
		for (int i = 0; i < samples.Length; i++)
		{
			double t = i / 24_000.0;
			double syllable = Math.Max(0.08, Math.Abs(Math.Sin(Math.PI * 4 * t)));
			samples[i] = (short)Math.Clamp(Math.Sin(2 * Math.PI * 180 * t) * amplitude * syllable + floor[i], -32767, 32767);
		}
		return samples;
	}
}

/// <summary>A socket whose server is the test: what the app sends is kept, what the server says is fed.</summary>
sealed class ScriptSocket : WebSocket
{
	private readonly Channel<(byte[] Data, WebSocketMessageType Type)> _incoming = Channel.CreateUnbounded<(byte[], WebSocketMessageType)>();
	private readonly List<string> _sent = new();
	private int _binary;
	private volatile WebSocketState _state = WebSocketState.Open;

	public List<string> Sent
	{
		get { lock (_sent) return _sent.ToList(); }
	}

	public int BinaryCount => Volatile.Read(ref _binary);
	public override WebSocketState State => _state;
	public override WebSocketCloseStatus? CloseStatus => null;
	public override string? CloseStatusDescription => null;
	public override string? SubProtocol => null;

	public void Feed(string text) => _incoming.Writer.TryWrite((Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text));

	public void FeedClose() => _incoming.Writer.TryWrite((Array.Empty<byte>(), WebSocketMessageType.Close));

	public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancel)
	{
		var (data, type) = await _incoming.Reader.ReadAsync(cancel);
		data.AsSpan().CopyTo(buffer.AsSpan());
		if (type == WebSocketMessageType.Close) _state = WebSocketState.CloseReceived;
		return new WebSocketReceiveResult(data.Length, type, true);
	}

	public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType type, bool endOfMessage, CancellationToken cancel)
	{
		if (type == WebSocketMessageType.Binary) Interlocked.Increment(ref _binary);
		else lock (_sent) _sent.Add(Encoding.UTF8.GetString(buffer));
		return Task.CompletedTask;
	}

	public override Task CloseOutputAsync(WebSocketCloseStatus status, string? description, CancellationToken cancel)
	{
		_state = WebSocketState.CloseSent;
		return Task.CompletedTask;
	}

	public override Task CloseAsync(WebSocketCloseStatus status, string? description, CancellationToken cancel) => CloseOutputAsync(status, description, cancel);
	public override void Abort() => _state = WebSocketState.Aborted;
	public override void Dispose() => _state = WebSocketState.Closed;
}
