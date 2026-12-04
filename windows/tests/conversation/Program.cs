using System.Net;
using System.Text.Json.Nodes;
using TransLinguaWindows;
using TransLinguaWindows.Conversation;

await AccurateConversation();
await CancellationAndAccessLoss();
await RecognitionRetryAndNoise();
await PlaybackKeepsRoomOrder();
await BoundsBackloggedSpeech();
await RejectsUnsupportedTalkWithoutOpeningMic();
await StreamingConversation(ConversationEngine.Live);
await StreamingConversation(ConversationEngine.Soniox);
await StreamingDoesNotPublishAfterAccessLoss();
await RepairsMissingStreamTranslation();
await AssociatesDelayedSonioxTranslations();
await RejectsAmbiguousSonioxTranslations();
await ReportsOverlongLiveAudio();
await RequestPayloads();
Console.WriteLine("PASS: 14 conversation model and HTTP scenarios");

static async Task AccurateConversation()
{
    using var fixture = new Fixture();
    fixture.Audio.AfterCaptureStart = () => Interlocked.Increment(ref fixture.Starts);
    var heard = new Queue<SpeechServices.Transcript>([new("Please send us two containers", "en"), new("Tôi giao hàng ngày mai", "vi")]);
    var requests = new List<ConversationTranslationRequest>();
    using var model = fixture.Model(new()
    {
        Transcribe = (_, _, _, _) => Task.FromResult(heard.Dequeue()),
        Translate = (_, request, _) =>
        {
            requests.Add(request);
            return Task.FromResult(new ConversationAnswer(request.Mine ? "I deliver tomorrow" : "Vui lòng gửi hai container", new TokenUsage(500, 100, 150)));
        },
        Summarize = (_, meeting, _, _) =>
        {
            Require(meeting.Lines.Count == 2, "summary consumes both saved turns");
            return Task.FromResult(new ConversationAnswer("Giao hàng ngày mai", new TokenUsage(500, 100, 150)));
        },
    });
    Require(fixture.Starts == 0, "constructing a model must not open the microphone");
    Require(await model.StartAsync(), "explicit listen starts capture");
    fixture.Audio.Utterance();
    await Until(() => model.Snapshot.Meeting.Lines.Count == 1);
    Require(model.Snapshot.DetectedPartner == "en", "recognition chooses outgoing language in auto mode");
    model.BeginTalk();
    fixture.Audio.Send(1, 4200);
    model.EndTalk();
    await Until(() => model.Snapshot.Meeting.Lines.Count == 2 && fixture.Audio.Said.Count == 1);
    model.Stop();
    Require(requests.Select(r => r.Target.Code).SequenceEqual(["vi", "en"]), "room and user have opposite targets");
    Require(requests[1].Context.Single().Text == "Please send us two containers", "preceding spoken words are available as context");
    Require(fixture.Audio.Said.Single() == "I deliver tomorrow", "the partner hears only the user's outgoing turn");
    await model.SummarizeAsync();
    Require(model.Snapshot.Spent > 0 && model.Snapshot.Meeting.Summary == "Giao hàng ngày mai", "meeting tracks charges and summary");
    model.NewMeeting();
    var saved = model.SavedMeetings().Single();
    Require(saved.Lines.Count == 2, "opening a new meeting preserves the original on disk");
    model.OpenMeeting(saved);
    Require(model.Snapshot.Entries.Count == 2 && model.Snapshot.Meeting.Summary == saved.Summary, "loading saved content restores the transcript and summary");
}

static async Task CancellationAndAccessLoss()
{
    foreach (bool revoke in new[] { false, true })
    {
        using var fixture = new Fixture();
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new TaskCompletionSource<ConversationAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var model = fixture.Model(new()
        {
            Transcribe = (_, _, _, _) => Task.FromResult(new SpeechServices.Transcript("Please send us two containers", "en")),
            Translate = (_, _, _) => { sent.SetResult(); return late.Task; },
        });
        model.SetOptions(new(ReadAloud: true));
        Require(await model.StartAsync(), "starts while access is active");
        fixture.Audio.Utterance();
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (revoke) { fixture.Access = false; model.CheckAccess(); }
        else model.Cancel();
        late.SetResult(new("Bản dịch tới trễ"));
        await Task.Delay(80);
        Require(!model.Snapshot.Running && !model.Snapshot.Settling, "cancellation stops capture and clears pending rows");
        Require(model.Snapshot.Meeting.Lines.Count == 0 && model.SavedMeetings().Count == 0, "late output must not reach the meeting or disk");
        Require(fixture.Audio.Said.IsEmpty, "cancelled results must never be spoken");
        if (revoke) Require(!await model.StartAsync(), "mic cannot restart while access is inactive");
    }
}

static async Task RecognitionRetryAndNoise()
{
    using var fixture = new Fixture();
    int attempts = 0;
    using var model = fixture.Model(new()
    {
        Transcribe = (_, _, _, _) => (++attempts) switch
        {
            1 => Task.FromException<SpeechServices.Transcript>(SpeechError.Server("Lỗi nhận dạng thử nghiệm.")),
            2 => Task.FromResult(new SpeechServices.Transcript("Cảm ơn các bạn đã theo dõi", "vi")),
            _ => Task.FromResult(new SpeechServices.Transcript("Hẹn gặp lại vào ngày mai", "vi")),
        },
        Translate = (_, _, _) => Task.FromException<ConversationAnswer>(new Exception("Vietnamese speech does not require translation")),
    });
    Require(await model.StartAsync(), "recognition test starts capture");
    fixture.Audio.Utterance();
    await Until(() => model.Snapshot.Entries.FirstOrDefault()?.State == ConversationEntryState.Failed);
    model.Retry(model.Snapshot.Entries.Single().Id);
    await Until(() => attempts == 2 && model.Snapshot.Entries.Count == 0);
    fixture.Audio.Utterance();
    await Until(() => model.Snapshot.Meeting.Lines.Count == 1);
    Require(model.Snapshot.Meeting.Lines.Single().Translation == "", "recognizer noise is removed, real Vietnamese is kept verbatim");
}

static async Task StreamingConversation(ConversationEngine engine)
{
    using var fixture = new Fixture();
    var sessions = new System.Collections.Concurrent.ConcurrentQueue<ConversationStreamRequest>();
    using var model = fixture.Model(new()
    {
        OpenStream = request => { sessions.Enqueue(request); return new FakeStream(request); },
    });
    model.SetOptions(new(engine, "en"));
    Require(await model.StartAsync(), "streaming starts with a provider key");
    fixture.Audio.Utterance();
    await Until(() => model.Snapshot.Meeting.Lines.Count == 1);
    if (engine == ConversationEngine.Soniox)
    {
        fixture.Audio.Utterance();
        await Until(() => model.Snapshot.Meeting.Lines.Count == 2);
    }
    model.BeginTalk();
    fixture.Audio.Send(1, 4200);
    model.EndTalk();
    await Until(() => model.Snapshot.Meeting.Lines.Count == (engine == ConversationEngine.Soniox ? 3 : 2));
    var lines = model.Snapshot.Meeting.Lines;
    Require(lines[0].Text == "We will send two containers" && lines[0].Translation == "Chúng tôi sẽ gửi hai container", "final room caption is recorded once");
    Require(lines[^1].Mine && lines[^1].Translation == "We agree to the price", "user's stream reaches the partner language");
    Require(sessions.Select(s => s.Target).SequenceEqual(engine == ConversationEngine.Soniox ? ["vi", "vi", "en"] : ["vi", "en"]),
        "provider sessions isolate microphone directions");
    if (engine == ConversationEngine.Soniox)
    {
        Require(lines[0].Speaker == "1 (lượt 1)", "Soniox labels the voice within its provider turn");
        Require(lines[1].Speaker == "1 (lượt 2)", "the same raw voice label from another connection does not imply identity");
    }
    Require(model.Snapshot.Spent > 0, "stream estimate uses transmitted audio duration");
}

static async Task PlaybackKeepsRoomOrder()
{
    using var fixture = new Fixture();
    var answer = new TaskCompletionSource<ConversationAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
    var firstSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var secondSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    int calls = 0;
    using var model = fixture.Model(new()
    {
        Transcribe = (_, _, _, _) => Task.FromResult(new SpeechServices.Transcript(
            Interlocked.Increment(ref calls) == 1 ? "We require two containers first" : "We require three containers later", "en")),
        Translate = (_, request, _) =>
        {
            if (request.Text.Contains("first")) { firstSeen.SetResult(); return answer.Task; }
            secondSeen.SetResult();
            return Task.FromResult(new ConversationAnswer("Đợt sau cần ba container"));
        },
    });
    model.SetOptions(new(ReadAloud: true));
    Require(await model.StartAsync(), "ordered playback starts");
    fixture.Audio.Utterance();
    await firstSeen.Task.WaitAsync(TimeSpan.FromSeconds(5));
    fixture.Audio.Utterance();
    await secondSeen.Task.WaitAsync(TimeSpan.FromSeconds(5));
    await Until(() => model.Snapshot.Meeting.Lines.Count == 1);
    await Task.Delay(50);
    Require(fixture.Audio.Said.IsEmpty, "second speaker result waits for the earlier result before reading aloud");
    answer.SetResult(new("Đợt đầu cần hai container"));
    await Until(() => fixture.Audio.Said.Count == 2);
    Require(fixture.Audio.Said.SequenceEqual(["Đợt đầu cần hai container", "Đợt sau cần ba container"]), "room playback follows the original order");
}

static async Task BoundsBackloggedSpeech()
{
    using var fixture = new Fixture();
    var release = new TaskCompletionSource<SpeechServices.Transcript>(TaskCreationOptions.RunContinuationsAsynchronously);
    using var model = fixture.Model(new()
    {
        Transcribe = (_, _, _, _) => release.Task,
    });
    Require(await model.StartAsync(), "queue test starts");
    for (int i = 0; i < 30; i++) fixture.Audio.Utterance();
    Require(model.Snapshot.Entries.Count <= 14 && model.Snapshot.Problem != null, "waiting microphone work has a bounded queue and explains overflow");
    model.Cancel();
    release.SetResult(new("Lời nói đến trễ", "vi"));
    Require(model.Snapshot.Entries.Count == 0, "cancel clears queued work");
}

static async Task RejectsUnsupportedTalkWithoutOpeningMic()
{
    using var fixture = new Fixture();
    fixture.Audio.AfterCaptureStart = () => Interlocked.Increment(ref fixture.Starts);
    using var model = fixture.Model(new());
    model.SetOptions(new(ConversationEngine.Live, "lo"));
    model.BeginTalk();
    await Task.Delay(100);
    Require(fixture.Starts == 0 && !model.Snapshot.Running && !model.Snapshot.Talking && model.Snapshot.Problem != null,
        "a rejected outgoing language must not activate room capture");
}

static async Task StreamingDoesNotPublishAfterAccessLoss()
{
    using var fixture = new Fixture();
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var model = fixture.Model(new()
    {
        OpenStream = request => new FakeStream(request, started, release),
    });
    model.SetOptions(new(ConversationEngine.Live));
    Require(await model.StartAsync(), "late callback test starts");
    fixture.Audio.Utterance();
    await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
    fixture.Access = false;
    model.CheckAccess();
    release.SetResult();
    await Task.Delay(50);
    Require(model.Snapshot.Entries.Count == 0 && model.SavedMeetings().Count == 0 && !model.Snapshot.Running,
        "no streaming caption is published after access is revoked");
}

static async Task RepairsMissingStreamTranslation()
{
    using var fixture = new Fixture();
    using var model = fixture.Model(new()
    {
        OpenStream = request => new FakeStream(request, omitTranslation: true),
        Translate = (_, request, _) => Task.FromResult(new ConversationAnswer(request.Target.Code == "vi" && request.Text == "We will send two containers"
            ? "Chúng tôi sẽ gửi hai container" : "Sai yêu cầu")),
    });
    model.SetOptions(new(ConversationEngine.Live, "en"));
    Require(await model.StartAsync(), "streaming repair starts");
    fixture.Audio.Utterance();
    await Until(() => model.Snapshot.Entries.SingleOrDefault()?.State == ConversationEntryState.Failed);
    var entry = model.Snapshot.Entries.Single();
    Require(entry.Retryable && entry.Text == "We will send two containers", "missing target is actionable and keeps the confirmed source");
    model.Retry(entry.Id);
    await Until(() => model.Snapshot.Meeting.Lines.Count == 1);
    Require(model.Snapshot.Meeting.Lines.Single().Translation == "Chúng tôi sẽ gửi hai container",
        "a final foreign caption without target text uses accurate translation if available");
}

static async Task AssociatesDelayedSonioxTranslations()
{
    using var fixture = new Fixture();
    using var model = fixture.Model(new()
    {
        OpenStream = request => new FakeStream(request, delayedTranslations: true),
    });
    model.SetOptions(new(ConversationEngine.Soniox, "en"));
    Require(await model.StartAsync(), "multi-speaker Soniox test starts");
    fixture.Audio.Utterance();
    await Until(() => model.Snapshot.Meeting.Lines.Count == 2);
    var lines = model.Snapshot.Meeting.Lines;
    Require(lines[0].Speaker == "1 (lượt 1)" && lines[0].Translation == "Chúng tôi gửi hai container", "first speaker receives its delayed translation");
    Require(lines[1].Speaker == "2 (lượt 1)" && lines[1].Translation == "Chúng tôi đồng ý", "second speaker retains its own translation");
}

static async Task RejectsAmbiguousSonioxTranslations()
{
    using var fixture = new Fixture();
    int translations = 0;
    using var model = fixture.Model(new()
    {
        OpenStream = request => new FakeStream(request, output: [
            new StreamingSpeechEvent.Tokens([
                new("We send two containers", true, false, "en", "1", 200, 700),
                new("<end>", true, false, ""),
                new("We accept the new price", true, false, "en", "1", 800, 1300),
                new("<end>", true, false, ""),
            ]),
            new StreamingSpeechEvent.Tokens([
                new("Chúng tôi gửi hai container", true, true, "vi", "1", SourceLanguage: "en"),
                new("Chúng tôi đồng ý giá mới", true, true, "vi", "1", SourceLanguage: "en"),
            ]),
        ]),
        Translate = (_, _, _) => { Interlocked.Increment(ref translations); return Task.FromResult(new ConversationAnswer("Bản dịch thử lại")); },
    });
    model.SetOptions(new(ConversationEngine.Soniox, "en", ReadAloud: true));
    Require(await model.StartAsync(), "ambiguous Soniox test starts");
    fixture.Audio.Utterance();
    await Until(() => model.Snapshot is { Settling: false, Entries.Count: 2 });
    var entries = model.Snapshot.Entries;
    Require(entries.Select(entry => entry.Text).SequenceEqual(["We send two containers", "We accept the new price"]),
        "ambiguous translation preserves both recognized sources separately");
    Require(entries.All(entry => entry is { State: ConversationEntryState.Failed, Retryable: true, Translation: "" }),
        "originals stay retryable and an unassociated translation never appears under either caption");
    Require(model.Snapshot.Meeting.Lines.Count == 0 && fixture.Audio.Said.IsEmpty && translations == 0,
        "no unassociated translation is saved, read aloud, or sent to GPT automatically");
    model.Retry(entries[0].Id);
    await Until(() => model.Snapshot.Meeting.Lines.Count == 1);
    Require(translations == 1 && model.Snapshot.Meeting.Lines.Single().Text == entries[0].Text,
        "user can explicitly retry one confirmed source");
}

static async Task ReportsOverlongLiveAudio()
{
    using var fixture = new Fixture();
    using var model = fixture.Model(new()
    {
        OpenStream = request => new FakeStream(request, output: [
            new StreamingSpeechEvent.Source("We send two containers"),
            new StreamingSpeechEvent.Target("Chúng tôi gửi hai container"),
            new StreamingSpeechEvent.Audio(new byte[10 * 24_000 * sizeof(short)]),
            new StreamingSpeechEvent.Audio(new byte[3 * 24_000 * sizeof(short)]),
            new StreamingSpeechEvent.Audio(new byte[24_000 * sizeof(short)]),
        ]),
    });
    model.SetOptions(new(ConversationEngine.Live, "en", ReadAloud: true));
    Require(await model.StartAsync(), "live PCM cap test starts");
    fixture.Audio.Utterance();
    await Until(() => model.Snapshot is { Settling: false, Meeting.Lines.Count: 1 });
    ConversationViewState view = model.Snapshot;
    Require(view.Problem?.Contains("Đọc lại", StringComparison.Ordinal) == true &&
        view.Entries.Single().Translation == "Chúng tôi gửi hai container", "the cap notice offers replay of the complete written translation");
    Require(fixture.Audio.Played.IsEmpty && fixture.Audio.Said.IsEmpty, "oversized provider audio is discarded without splicing later fragments or auto-speaking");
    model.Repeat(view.Entries.Single().Id);
    await Until(() => fixture.Audio.Said.Count == 1);
    Require(fixture.Audio.Said.Single() == "Chúng tôi gửi hai container" && fixture.Audio.Played.IsEmpty,
        "explicit replay reads all of the text instead of truncated provider audio");
}

static async Task RequestPayloads()
{
    var handler = new StubHttp();
    var service = new ConversationTranslation("fake", new HttpClient(handler), "https://fake.invalid/v1");
    var answer = await service.TranslateAsync(new("Mai tôi gửi 2 cont", ConversationLanguage.OfCode("en"), true,
        "vi", null, "Hàng đông lạnh", "cont = container", [new(0, false, "en", "Two containers", "Hai container", "vi")], AppSettings.SolModel));
    Require(answer.Text == "Tomorrow I will send two containers." && answer.Usage?.CachedInput == 2, "Responses text and token usage are parsed");
    JsonObject data = handler.LastBody!;
    Require(data["store"]?.GetValue<bool>() == false, "replies disable server storage");
    string input = data["input"]!.GetValue<string>();
    Require(input.Contains("Two containers") && input.Contains("2 cont") && data["instructions"]!.GetValue<string>().Contains("English"), "speech and preceding context are sent in the ordered translation request");
}

static async Task Until(Func<bool> complete)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
    while (!complete())
    {
        try { await Task.Delay(10, timeout.Token); }
        catch (OperationCanceledException) { throw new Exception("Conversation state did not settle in time."); }
    }
}

static void Require(bool condition, string description)
{
    if (!condition) throw new Exception(description);
}

sealed class Fixture : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mst-conversation-" + Guid.NewGuid());
    public readonly FakeAudio Audio = new();
    public bool Access = true;
    public int Starts;
    public ConversationModel Model(ConversationDependencies dependencies) => new(new AppSettings(), Audio,
        new MeetingStore(_folder), dependencies with { HasAccess = () => Volatile.Read(ref Access), Keys = _ => new("fake", "fake", "") });
    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }
}

sealed class FakeAudio : IConversationAudio
{
    public event Action<short[]>? Samples;
    public event Action? CaptureFailed { add { } remove { } }
    public Action? AfterCaptureStart;
    public System.Collections.Concurrent.ConcurrentQueue<string> Said { get; } = new();
    public System.Collections.Concurrent.ConcurrentQueue<int> Played { get; } = new();
    public void StartCapture() => AfterCaptureStart?.Invoke();
    public void StopCapture() { }
    public Task PlayAsync(byte[] pcm, CancellationToken token) { token.ThrowIfCancellationRequested(); Played.Enqueue(pcm.Length); return Task.CompletedTask; }
    public Task SpeakAsync(string text, string language, CancellationToken token) { token.ThrowIfCancellationRequested(); Said.Enqueue(text); return Task.CompletedTask; }
    public void StopPlayback() { }
    public void Dispose() { }

    public void Utterance() { Send(.4, 0); Send(1, 4200); Send(1, 0); }
    public void Send(double seconds, short value)
    {
        var samples = Enumerable.Repeat(value, SpeechSegmenter.Frame).ToArray();
        for (int i = 0; i < seconds * 50; i++) Samples?.Invoke(samples);
    }
}

sealed class FakeStream(ConversationStreamRequest request, TaskCompletionSource? started = null, TaskCompletionSource? release = null,
    bool omitTranslation = false, bool delayedTranslations = false, IReadOnlyList<StreamingSpeechEvent>? output = null) : IStreamingSpeech
{
    private bool _sent;
    public event Action<StreamingSpeechEvent>? EventReceived;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        EventReceived?.Invoke(new StreamingSpeechEvent.Ready());
        return Task.CompletedTask;
    }

    public Task SendAsync(ReadOnlyMemory<byte> pcm, CancellationToken cancellationToken = default)
    {
        _sent = pcm.Length > 0;
        return Task.CompletedTask;
    }

    public Task FinalizeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (!_sent) throw new Exception("No audio for turn");
        Action<StreamingSpeechEvent>? send = EventReceived;
        if (release != null)
        {
            started!.SetResult();
            await release.Task;
        }
        string text = request.Mine ? "Chúng tôi đồng ý giá này" : "We will send two containers";
        string translation = request.Mine ? "We agree to the price" : "Chúng tôi sẽ gửi hai container";
        if (output != null)
        {
            foreach (StreamingSpeechEvent frame in output) send?.Invoke(frame);
        }
        else if (request.Engine == ConversationEngine.Soniox)
        {
            if (delayedTranslations)
            {
                send?.Invoke(new StreamingSpeechEvent.Tokens([
                    new("We send two containers", true, false, "en", "1", 200, 700),
                    new("<end>", true, false, "", "", 700, 700),
                    new("Nous acceptons la commande", true, false, "fr", "2", 800, 1300),
                    new("<end>", true, false, "", "", 1300, 1300),
                ]));
                send?.Invoke(new StreamingSpeechEvent.Tokens([
                    new("Chúng tôi gửi hai container", true, true, "vi", SourceLanguage: "en"),
                    new("Chúng tôi đồng ý", true, true, "vi", SourceLanguage: "fr"),
                ]));
            }
            else send?.Invoke(new StreamingSpeechEvent.Tokens([
                    new(text, true, false, request.Mine ? "vi" : "en", "1", 300, 1000),
                    new(translation, true, true, request.Target, SourceLanguage: request.Mine ? "vi" : "en"),
                    new("<end>", true, false, "", "", 1000, 1000),
                ]));
        }
        else
        {
            send?.Invoke(new StreamingSpeechEvent.Source(text));
            if (!omitTranslation) send?.Invoke(new StreamingSpeechEvent.Target(translation));
        }
        send?.Invoke(new StreamingSpeechEvent.Finished());
        send?.Invoke(new StreamingSpeechEvent.Closed());
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

sealed class StubHttp : HttpMessageHandler
{
    public JsonObject? LastBody;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        LastBody = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"Tomorrow I will send two containers."}]}],"usage":{"input_tokens":9,"input_tokens_details":{"cached_tokens":2},"output_tokens":5}}
                """)
        };
    }
}
