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
	("Soniox: stop before first PCM does not submit an empty recording", Meetings.SonioxEmpty),
	("Soniox: the room's sentence with its translation; stopping settles the last words", Meetings.SonioxMeeting),
	("Soniox alone: four speakers over 24 turns, late translations and a complete stop drain", Meetings.SonioxFourSpeakers),
	("Soniox: a voice keeps the meeting's own number when listening starts again, and the name the user gives it", Meetings.SonioxVoicesKeepNumbers),
	("Tiếng máy tính: a call is heard while the computer reads; the user's turn is the microphone's, and needs one", Meetings.ComputerSound),
	("Tiếng máy tính, Dịch liền: the live voice plays as it comes; the user's words wait for the end of the turn", Meetings.ComputerSoundLive),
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

	public static async Task SonioxEmpty()
	{
		using var meeting = new Harness(soniox: true);
		meeting.Set(o => o with { Engine = ConversationEngine.Soniox, PartnerCode = "zh" });
		Check(await meeting.Start(), "started");
		var room = await meeting.Socket(text => text.Contains("enable_speaker_diarization"));
		meeting.Do(m => m.Stop());
		await Until(() => !meeting.State.Settling || room.Sent.Contains(""), "stop completes");
		Check(!room.Sent.Contains(""), "no recording to drain");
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
		Check(meeting.Sockets.Count == 1, "listen only: no empty Tôi nói stream");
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

	public static async Task SonioxVoicesKeepNumbers()
	{
		using var meeting = new Harness(soniox: true);
		meeting.Set(o => o with { Engine = ConversationEngine.Soniox, PartnerCode = "zh" });
		static string Sentence(string text, string speaker, string translation) => System.Text.Json.JsonSerializer.Serialize(new
		{
			tokens = new object[]
			{
				new { text, is_final = true, language = "zh", speaker, start_ms = 0, end_ms = 900 },
				new { text = translation, is_final = true, language = "vi", translation_status = "translation" },
				new { text = "<end>", is_final = true },
			},
			final_audio_proc_ms = 1000,
			total_audio_proc_ms = 1000,
		});
		async Task<ScriptSocket> Listen(ScriptSocket? before)
		{
			Check(await meeting.Start(), "started: " + meeting.State.Problem);
			ScriptSocket? room = null;
			await Until(() => (room = meeting.Sockets.LastOrDefault(s => s != before && s.Sent.Count > 0 && s.Sent[0].Contains("enable_speaker_diarization"))) != null, "the room's session opened");
			meeting.Audio.Feed(new Sound().Speech(1.0));
			await Until(() => room!.BinaryCount > 0, "the room's sound sent");
			return room!;
		}
		async Task StopListening(ScriptSocket room)
		{
			meeting.Do(m => m.Stop());
			await Until(() => room.Sent.Contains(""), "the last of the sound settled");
			room.Feed("""{"tokens":[],"finished":true}""");
			room.FeedClose();
			await meeting.Until(s => !s.Settling && !s.Running, "stopped, nothing left settling");
		}

		ScriptSocket first = await Listen(null);
		// Soniox's own number is not the meeting's: the first voice kept is Người 1, whatever Soniox called it.
		first.Feed(Sentence(Question, "2", "Giá này là bao nhiêu?"));
		var state = await meeting.Until(s => s.Entries.Any(e => e.Text == Question && e.State == ConversationEntryState.Done), "the first voice's sentence done");
		Check(state.Entries.Single(e => e.Text == Question).Speaker == "1", "the first voice heard is Người 1: " + state.Entries.Single(e => e.Text == Question).Speaker);
		await StopListening(first);

		meeting.Do(m => m.NameSpeaker("1", "  Anh <Vương>\n"));
		state = meeting.State;
		Check(state.Meeting.NameOf("1") == "Anh Vương" && state.Meeting.Transcript.Contains("] Anh Vương · "), "the name the user gave is kept clean and written in the minutes: " + state.Meeting.NameOf("1"));

		// Listening again: Soniox starts from "1" again, for someone else. The meeting does not.
		ScriptSocket second = await Listen(first);
		second.Feed(Sentence("可以的。", "1", "Được."));
		state = await meeting.Until(s => s.Entries.Any(e => e.Text == "可以的。" && e.State == ConversationEntryState.Done), "the second voice's sentence done");
		Check(state.Entries.Single(e => e.Text == "可以的。").Speaker == "2", "a voice of a new session never takes a number someone had: " + state.Entries.Single(e => e.Text == "可以的。").Speaker);
		Check(state.Entries.Single(e => e.Text == Question).Speaker == "1" && state.Meeting.NameOf("1") == "Anh Vương", "the first voice keeps its number and its name");
		await StopListening(second);
		Check(meeting.State.Meeting.Lines.Any(l => l.Text == "可以的。" && l.Speaker == "2"), "the minutes keep the meeting's own number");

		meeting.Do(m => m.NameSpeaker("1", ""));
		Check(meeting.State.Meeting.SpeakerNames == null, "an empty name takes it back");
	}

	public static async Task SonioxFourSpeakers()
	{
		using var meeting = new Harness(soniox: true, openAi: false);
		meeting.Set(o => o with { Engine = ConversationEngine.Soniox, PartnerCode = "zh", ReadAloud = false });
		Check(await meeting.Start(), "Soniox-only meeting starts without OpenAI");
		ScriptSocket room = await meeting.Socket(first => first.Contains("\"target_language\":\"vi\""));
		meeting.Audio.Feed(new Sound().Speech(1.0));
		await Until(() => room.BinaryCount > 0, "room receives real PCM before stop");
		static string Spoken(int turn, string speaker) => System.Text.Json.JsonSerializer.Serialize(new { tokens = new[] { new { text = "Order " + turn, is_final = true, language = turn % 2 == 0 ? "en" : "zh", speaker, start_ms = turn * 1000, end_ms = turn * 1000 + 500 } } });
		static string Translated(int turn, string speaker, bool final = true) => System.Text.Json.JsonSerializer.Serialize(new { tokens = new[] { new { text = "Đơn " + turn, is_final = final, language = "vi", source_language = turn % 2 == 0 ? "en" : "zh", speaker, translation_status = "translation" } } });
		for (int turn = 0; turn < 24; turn++)
		{
			string speaker = (turn % 4 + 1).ToString();
			room.Feed(Spoken(turn, speaker));
			room.Feed(Translated(turn, speaker));
			await meeting.Until(s => s.Entries.Any(e => e.Text == "Order " + turn && e.Translation == "Đơn " + turn && e.Speaker == speaker), "speaker's own translated turn " + turn);
		}
		Check(meeting.Translated.Count == 0, "Soniox-only flow sends no GPT translation requests");
		room.Feed(Spoken(24, "1"));
		room.Feed(Spoken(25, "2"));
		room.Feed(Translated(24, "1", final: false));
		await meeting.Until(s => s.Entries.Any(e => e.Text == "Order 24" && e.Translation == "Đơn 24"), "a delayed guess updates the preceding speaker");
		room.Feed("""{"tokens":[]}""");
		await meeting.Until(s => s.Entries.Any(e => e.Text == "Order 24" && e.Translation == ""), "withdrawn delayed guess is removed");
		room.Feed(Translated(24, "1"));
		await meeting.Until(s => s.Meeting.Lines.Any(e => e.Text == "Order 24" && e.Translation == "Đơn 24"), "late confirmed translation updates the saved original line");
		Check(meeting.State.Meeting.Lines.Count(e => e.Text == "Order 24") == 1, "late updates never duplicate the saved source turn");
		meeting.Do(m => m.Stop());
		await Until(() => room.Sent.Contains(""), "stop sends an empty text frame immediately");
		Check(!room.Sent.Contains(SonioxEvent.FinalizeMessage), "continuous room is not force-finalized on stop");
		room.Feed(Translated(25, "2"));
		room.Feed("""{"tokens":[{"text":"<fin>","is_final":true}]}""");
		await meeting.Until(s => s.Entries.Any(e => e.Text == "Order 25" && e.Translation == "Đơn 25"), "last translation remains accepted after end audio");
		Check(meeting.State.Settling, "a fin marker alone does not discard pending service output");
		room.Feed("""{"finished":true}""");
		room.FeedClose();
		var done = await meeting.Until(s => !s.Settling, "finished acknowledgement ends the drain");
		Check(done.Meeting.Lines.Count == 26 && done.Meeting.Lines.Last().Translation == "Đơn 25", "all 26 turns are saved once with the final translation");
	}

	public static async Task ComputerSound()
	{
		// A microphone hears the computer read: the next sentence said meanwhile is not heard.
		using (var room = new Harness())
		{
			room.Set(o => o with { ReadAloud = true });
			Check(await room.Start(), "started: " + room.State.Problem);
			Check(room.Audio.Sources.LastOrDefault() == ConversationSource.Microphone, "the audio is told to hear the microphone");
			var noise = new Sound();
			room.Audio.HoldPlayback = true;
			room.Audio.Feed(noise.Quiet(1.0), noise.Speech(2.0), noise.Quiet(1.2));
			await Until(() => room.Audio.PlayedBytes > 0, "the first sentence read aloud");
			room.Audio.Feed(noise.Speech(2.0), noise.Quiet(1.2));
			await Task.Delay(500);
			Check(room.State.Entries.Count == 1, "through a microphone, what is said while the computer reads is not heard");
			room.Audio.ReleasePlayback();
		}

		using var meeting = new Harness();
		meeting.Audio.Apart = true;
		meeting.Set(o => o with { Source = ConversationSource.Computer, ReadAloud = true });
		Check(await meeting.Start(), "started: " + meeting.State.Problem);
		Check(meeting.Audio.Sources.LastOrDefault() == ConversationSource.Computer, "the audio is told to hear the computer's sound");
		meeting.Set(o => o with { Source = ConversationSource.Microphone, PartnerCode = "zh" });
		ConversationOptions options = meeting.State.Options;
		Check(options.Source == ConversationSource.Computer && options.PartnerCode == "zh", "where the others are heard from stays while listening; their language can change");
		Check(meeting.Run(m => m.SpeedLogText).Contains("nghe tiếng máy tính"), "the speed log tells where the others are heard from");

		// The computer reads the first sentence, and goes on reading: the call's next sentence is heard all the same.
		var sound = new Sound();
		meeting.Audio.HoldPlayback = true;
		meeting.Audio.Feed(sound.Quiet(1.0), sound.Speech(2.0), sound.Quiet(1.2));
		await Until(() => meeting.Audio.PlayedBytes > 0, "the first sentence read aloud");
		meeting.Audio.Feed(sound.Speech(2.0), sound.Quiet(1.2));
		await meeting.Until(s => s.Entries.Count == 2 && s.Entries[1].State == ConversationEntryState.Done, "the call's next sentence heard while the computer reads");
		meeting.Audio.ReleasePlayback();

		// The user's turn: the audio is told, so the microphone is heard instead of the call.
		meeting.MineNext = true;
		meeting.Do(m => m.BeginTalk());
		Check(meeting.Audio.Talks.LastOrDefault() == (true, 0), "Tôi nói down: the audio hears the microphone");
		meeting.Audio.Feed(sound.Speech(3.0));
		meeting.Do(m => m.EndTalk());
		Check(meeting.Audio.Talks.LastOrDefault() == (false, 0), "Tôi nói up: the audio hears the call again, at once with Chính xác");
		var state = await meeting.Until(s => s.Entries.Any(e => e.Mine && e.State == ConversationEntryState.Done), "the user's sentence translated");
		Check(state.Entries.Count(e => e.Mine) == 1, "one sentence of the user's");
		meeting.MineNext = false;

		// What the call said just before a turn is the others', not the user's first word.
		meeting.Audio.Feed(sound.Speech(0.4));
		meeting.Do(m => m.BeginTalk());
		meeting.Audio.Feed(sound.Quiet(0.25));
		meeting.Do(m => m.EndTalk());
		state = await meeting.Until(s => s.Problem?.Contains("Chưa nghe thấy bạn nói") == true, "a turn with nothing said in it is told so");
		Check(state.Entries.Count(e => e.Mine) == 1, "the call's last moments were not taken for the user's words");

		// No microphone beside the computer's sound: the turn says why, and nothing is switched.
		const string noMicrophone = "Không thấy micrô. Cắm micrô (hoặc bật micrô trong Cài đặt Windows › Âm thanh) rồi bấm Nghe.";
		meeting.Audio.NoMicrophone = noMicrophone;
		int told = meeting.Audio.Talks.Count;
		meeting.Do(m => m.BeginTalk());
		state = meeting.State;
		Check(state.Problem == noMicrophone && !state.Talking && state.Running && meeting.Audio.Talks.Count == told,
			$"no microphone: the turn is refused with the reason, listening goes on ({state.Problem})");

		meeting.Do(m => m.Stop());
		meeting.Set(o => o with { Source = ConversationSource.Microphone });
		Check(meeting.State.Options.Source == ConversationSource.Microphone, "stopped: the source can be chosen again");
		Check(meeting.Run(m => m.Snapshot.Options) == meeting.State.Options, "the choice is the model's");
	}

	public static async Task ComputerSoundLive()
	{
		using var meeting = new Harness();
		meeting.Audio.Apart = true;
		meeting.Set(o => o with { Engine = ConversationEngine.Live, PartnerCode = "zh", ReadAloud = true, Source = ConversationSource.Computer });
		Check(await meeting.Start(), "started: " + meeting.State.Problem);
		await Until(() => meeting.Sockets.Count == 2, "two sessions: the call's and the user's");
		ScriptSocket room = await meeting.Socket(text => text == LiveEvent.LanguageMessage("vi"));
		ScriptSocket mine = meeting.Sockets.First(s => s != room);
		var sound = new Sound();
		meeting.Audio.Feed(sound.Speech(1.5));
		await Until(() => room.Sent.Any(x => x.Contains("input_audio_buffer.append")), "the call's speech is sent");
		room.Feed("""{"type":"session.created"}""");
		room.Feed("{\"type\":\"session.input_transcript.delta\",\"delta\":\"" + Question + "\"}");
		room.Feed("{\"type\":\"session.output_audio.delta\",\"delta\":\"" + Convert.ToBase64String(new byte[4_800]) + "\"}");
		await Until(() => meeting.Audio.PlayedBytes >= 4_800, "the live voice is played as it comes: MSTrans's voice is not in what is heard");

		// The user's turn is a microphone's, which hears the speaker: their words are played once they let go.
		meeting.Do(m => m.BeginTalk());
		Check(meeting.Audio.Talks.LastOrDefault() == (true, 350), "Tôi nói down: the audio hears the microphone");
		long before = meeting.Audio.PlayedBytes;
		mine.Feed("""{"type":"session.created"}""");
		mine.Feed("{\"type\":\"session.output_audio.delta\",\"delta\":\"" + Convert.ToBase64String(new byte[9_600]) + "\"}");
		await Task.Delay(300);
		Check(meeting.Audio.PlayedBytes == before, "nothing is played over the user while the microphone listens");
		meeting.Do(m => m.EndTalk());
		Check(meeting.Audio.Talks.LastOrDefault() == (false, 350), "Tôi nói up: the microphone a moment more, then the call");
		await Until(() => meeting.Audio.PlayedBytes >= before + 9_600, "the user's words are played once the turn is over");

		// The computer speaks the user's words (and goes on): the call is still sent, not silence.
		meeting.Audio.HoldPlayback = true;
		mine.Feed("{\"type\":\"session.output_audio.delta\",\"delta\":\"" + Convert.ToBase64String(new byte[9_600]) + "\"}");
		await Until(() => meeting.Audio.PlayedBytes >= before + 19_200, "the computer speaks the user's words");
		await Task.Delay(500);
		int heard = room.Sent.Count(Loud);
		meeting.Audio.Feed(sound.Speech(1.5));
		await Until(() => room.Sent.Count(Loud) > heard + 10, "the call is heard while the computer speaks the user's words (its sound is sent, not silence)", seconds: 4);
		meeting.Audio.ReleasePlayback();
		meeting.Do(m => m.Stop());
	}

	/// <summary>Sound sent to Dịch liền that is more than silence.</summary>
	private static bool Loud(string message)
	{
		if (!message.Contains("input_audio_buffer.append")) return false;
		string? audio = (string?)JsonNode.Parse(message)?["audio"];
		if (audio == null) return false;
		short[] samples = Pcm.Samples(Convert.FromBase64String(audio));
		return samples.Length > 0 && Pcm.Dbfs(samples) > -45;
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

	public Harness(bool soniox = false, bool openAi = true)
	{
		Folder = Path.Combine(Path.GetTempPath(), "mstrans-meetings-" + Guid.NewGuid().ToString("N"));
		var keys = new ConversationKeys(openAi ? "sk-test-openai" : "", soniox ? "soniox-test" : "", "");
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
	/// <summary>The computer's own sound, MSTrans's voice left out of it.</summary>
	public volatile bool Apart;
	public bool CancelsEcho => Apart;
	public bool LeavesOwnVoiceOut => Apart;
	public volatile string? NoMicrophone;
	public string? TalkProblem => NoMicrophone;
	public volatile bool Started;
	public long PlayedBytes => Interlocked.Read(ref _played);
	private readonly List<ConversationSource> _sources = new();
	private readonly List<(bool Talking, int Tail)> _talks = new();
	private readonly List<Action> _heldPlayback = new();
	/// <summary>What is given to play goes on playing until released (or stopped).</summary>
	public volatile bool HoldPlayback;

	public List<ConversationSource> Sources
	{
		get { lock (_sources) return _sources.ToList(); }
	}

	public List<(bool Talking, int Tail)> Talks
	{
		get { lock (_talks) return _talks.ToList(); }
	}

	public void SetSource(ConversationSource source)
	{
		lock (_sources) _sources.Add(source);
	}

	public void SetTalking(bool talking, int tailMilliseconds = 0)
	{
		lock (_talks) _talks.Add((talking, tailMilliseconds));
	}

	public void ReleasePlayback()
	{
		HoldPlayback = false;
		List<Action> held;
		lock (_heldPlayback)
		{
			held = _heldPlayback.ToList();
			_heldPlayback.Clear();
		}
		foreach (Action done in held) done();
	}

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
		if (HoldPlayback)
		{
			lock (_heldPlayback) _heldPlayback.Add(done);
			return;
		}
		done();
	}

	public double Backlog => 0;
	public void SetRate(float rate) { }

	public void StopPlayback()
	{
		List<Action> held;
		lock (_heldPlayback)
		{
			held = _heldPlayback.ToList();
			_heldPlayback.Clear();
		}
		foreach (Action done in held) done();
	}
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
