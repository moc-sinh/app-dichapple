using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using TransLinguaWindows.Conversation;

var tests = new (string Name, Func<Task> Run)[]
{
    ("OpenAI enables source captions and drains fragmented UTF-8 captions and audio", LiveDrain),
    ("Soniox sends binary PCM and drains final tokens after an empty text frame", SonioxDrain),
    ("Soniox room uses one-way translation, normalized language hints and speaker tags", SonioxRoom),
    ("Soniox emits an empty token snapshot to retract the previous guesses", SonioxRetraction),
    ("The receive limit rejects oversized fragmented messages", ReceiveLimit),
    ("Slow writes are bounded and cancellation aborts the socket", SlowWrites),
    ("Disposing during upgrade cancels the connection", CancelUpgrade),
    ("Cancelling startup interrupts a socket awaiting configuration", CancelStartup),
    ("Graceful stop cancellation interrupts a server that never acknowledges", CancelStop),
    ("Concurrent repeated disposal and subsequent stop leave one closed session", RepeatedDisposal),
    ("Service errors report one failure and one closed event", ServiceError),
    ("ClientWebSocket uses bearer authorization and exchanges a real close handshake", LoopbackLive),
    ("ClientWebSocket maps an authorization failure during upgrade", LoopbackAuthFailure),
};

foreach (var test in tests)
{
    await test.Run().WaitAsync(TimeSpan.FromSeconds(5));
    Console.WriteLine($"PASS {test.Name}");
}
Console.WriteLine($"Streaming checks passed ({tests.Length}).");

static async Task LiveDrain()
{
    var socket = new ScriptSocket();
    await using var live = new LiveSession("zh-Hant", _ => Task.FromResult<WebSocket>(socket));
    var events = new ConcurrentQueue<StreamingSpeechEvent>();
    live.EventReceived += events.Enqueue;

    socket.Feed("""{"type":"session.created"}""");
    Task start = live.StartAsync();
    using var config = JsonDocument.Parse((await socket.Take()).Data);
    Check(!start.IsCompleted, "Start completed before OpenAI acknowledged the target language.");
    var audio = config.RootElement.GetProperty("session").GetProperty("audio");
    Check(audio.GetProperty("output").GetProperty("language").GetString() == "zh", "Wrong normalized target language.");
    Check(audio.GetProperty("input").GetProperty("transcription").GetProperty("model").GetString() == "gpt-realtime-whisper", "Source transcription was not enabled.");
    socket.Feed("""{"type":"session.updated"}""");
    await start;

    await live.SendAsync(new byte[] { 0x00, 0x10, 0x00, 0x20 });
    using var append = JsonDocument.Parse((await socket.Take()).Data);
    Check(append.RootElement.GetProperty("type").GetString() == "session.input_audio_buffer.append", "Wrong append event.");
    Check(append.RootElement.GetProperty("audio").GetString() == "ABAAIA==", "Incorrect audio encoding.");
    Task stop = live.StopAsync();
    using var close = JsonDocument.Parse((await socket.Take()).Data);
    Check(close.RootElement.GetProperty("type").GetString() == "session.close" && !stop.IsCompleted, "Stop must wait for the server to flush.");

    socket.Feed("""{"type":"session.input_transcript.delta","delta":"xin chào"}""", splitInsideUtf8: true);
    socket.Feed("""{"type":"session.output_transcript.delta","delta":"你好"}""", splitInsideUtf8: true);
    socket.Feed("""{"type":"session.output_audio.delta","delta":"!!!"}""");
    socket.Feed("""{"type":"session.output_audio.delta","delta":"AAECAw==","sample_rate":24000,"channels":1,"format":"pcm16"}""");
    socket.Feed("""{"type":"session.closed"}""");
    await stop;

    Check(events.OfType<StreamingSpeechEvent.Ready>().Count() == 1, "Expected exactly one ready event.");
    Check(events.OfType<StreamingSpeechEvent.Source>().Single().Text == "xin chào", "Fragmented source text corrupted.");
    Check(events.OfType<StreamingSpeechEvent.Target>().Single().Text == "你好", "Fragmented translated text corrupted.");
    Check(events.OfType<StreamingSpeechEvent.Audio>().Single().Pcm.SequenceEqual(new byte[] { 0, 1, 2, 3 }), "Wrong translated PCM.");
    Check(events.Last() is StreamingSpeechEvent.Closed && events.OfType<StreamingSpeechEvent.Closed>().Count() == 1, "Expected one final closed event.");
    Check(socket.CloseSent, "WebSocket closing frame was omitted after session closure.");
}

static async Task SonioxDrain()
{
    var socket = new ScriptSocket();
    await using var speech = new SonioxSession("vi", "zh-Hans", new Dictionary<string, string> { ["báo giá"] = "报价" }, _ => Task.FromResult<WebSocket>(socket));
    var events = new ConcurrentQueue<StreamingSpeechEvent>();
    speech.EventReceived += events.Enqueue;
    await speech.StartAsync();
    using var config = JsonDocument.Parse((await socket.Take()).Data);
    var start = config.RootElement;
    Check(start.GetProperty("model").GetString() == "stt-rt-v6" && !start.TryGetProperty("api_key", out _), "Incorrect model/authentication fields.");
    Check(start.GetProperty("audio_format").GetString() == "pcm_s16le" && start.GetProperty("sample_rate").GetInt32() == 24_000 && start.GetProperty("num_channels").GetInt32() == 1, "Incorrect raw audio format.");
    var translation = start.GetProperty("translation");
    Check(translation.GetProperty("type").GetString() == "two_way" && translation.GetProperty("language_b").GetString() == "zh", "Wrong Soniox translation mode or language.");
    Check(start.GetProperty("context").GetProperty("translation_terms")[0].GetProperty("target").GetString() == "报价", "Configured translation glossary was dropped.");

    byte[] owned = [0x02, 0x04];
    await speech.SendAsync(owned);
    owned[0] = 0xff;
    var input = await socket.Take();
    Check(input.Type == WebSocketMessageType.Binary && input.Data.SequenceEqual(new byte[] { 0x02, 0x04 }), "PCM should be copied and sent as binary.");
    await speech.FinalizeAsync();
    Check(Encoding.UTF8.GetString((await socket.Take()).Data) == """{"type":"finalize"}""", "Missing manual finalization.");
    Task stop = speech.StopAsync();
    var end = await socket.Take();
    Check(end.Type == WebSocketMessageType.Text && end.Data.Length == 0 && !stop.IsCompleted, "Soniox must get an empty text frame before waiting for final tokens.");
    socket.Feed("""{"tokens":[{"text":"报价","is_final":true,"translation_status":"original","language":"zh","speaker":2,"start_ms":100,"end_ms":320},{"text":"báo giá","is_final":true,"translation_status":"translation","language":"vi","source_language":"zh"},{"text":"<fin>","is_final":true}],"final_audio_proc_ms":320,"total_audio_proc_ms":450}""", splitInsideUtf8: true);
    socket.Feed("""{"tokens":[],"final_audio_proc_ms":450,"total_audio_proc_ms":450,"finished":true}""");
    await stop;
    IReadOnlyList<SonioxToken> tokens = events.OfType<StreamingSpeechEvent.Tokens>().Single().Items;
    Check(tokens[0] is { Text: "报价", IsFinal: true, IsTranslation: false, Speaker: "2", Language: "zh", StartMs: 100, EndMs: 320 }, "Soniox original token metadata lost.");
    Check(tokens[1] is { Text: "báo giá", IsTranslation: true, SourceLanguage: "zh", StartMs: null, EndMs: null } &&
        tokens[2].IsFin && tokens[2].EndsSentence, "Soniox translated token metadata or final marker lost.");
    Check(events.OfType<StreamingSpeechEvent.Processed>().First() is { FinalMs: 320, TotalMs: 450 }, "Incorrect billing/processing counters.");
    Check(events.ElementAt(events.Count - 2) is StreamingSpeechEvent.Finished && events.Last() is StreamingSpeechEvent.Closed, "Final tokens must precede finished and closed.");
}

static async Task SonioxRetraction()
{
    var socket = new ScriptSocket();
    await using var speech = new SonioxSession("vi", "en", null, _ => Task.FromResult<WebSocket>(socket));
    var events = new ConcurrentQueue<StreamingSpeechEvent>();
    speech.EventReceived += events.Enqueue;
    await speech.StartAsync();
    socket.Feed("""{"tokens":[{"text":"probably","is_final":false}]}""");
    socket.Feed("""{"tokens":[]}""");
    socket.Feed("""{"tokens":[],"finished":true}""");
    await speech.StopAsync();
    var snapshots = events.OfType<StreamingSpeechEvent.Tokens>().ToArray();
    Check(snapshots.Length == 2 && snapshots[0].Items.Single().Text == "probably" && snapshots[1].Items.Count == 0, "Soniox provisional words must be retractable.");
}

static async Task SonioxRoom()
{
    var socket = new ScriptSocket();
    await using var speech = new SonioxSession("vi", new[] { "vi", "zh-Hant", "pt-BR", "lo" }, true, null,
        _ => Task.FromResult<WebSocket>(socket));
    await speech.StartAsync();
    using var config = JsonDocument.Parse((await socket.Take()).Data);
    var root = config.RootElement;
    var hints = root.GetProperty("language_hints").EnumerateArray().Select(x => x.GetString());
    Check(hints.SequenceEqual(new[] { "vi", "zh", "pt" }), "Room hints should use supported Soniox language codes once each.");
    Check(root.GetProperty("enable_speaker_diarization").GetBoolean(), "Room captions require speaker labels.");
    var translation = root.GetProperty("translation");
    Check(translation.GetProperty("type").GetString() == "one_way" && translation.GetProperty("target_language").GetString() == "vi", "Room translation should always target Vietnamese.");
}

static async Task ReceiveLimit()
{
    var socket = new ScriptSocket();
    await using var speech = new SonioxSession("vi", "en", null, _ => Task.FromResult<WebSocket>(socket));
    var failure = new TaskCompletionSource<StreamingSpeechEvent.Failed>(TaskCreationOptions.RunContinuationsAsynchronously);
    speech.EventReceived += e => { if (e is StreamingSpeechEvent.Failed failed) failure.TrySetResult(failed); };
    await speech.StartAsync();
    for (int i = 0; i < 280; i++) socket.Feed(new byte[4096], endOfMessage: false);
    Check((await failure.Task).Code == "message_too_large", "Oversized receive message was not reported.");
}

static async Task SlowWrites()
{
    var socket = new ScriptSocket();
    await using var speech = new SonioxSession("vi", "en", null, _ => Task.FromResult<WebSocket>(socket));
    await speech.StartAsync();
    await socket.Take();
    socket.BlockWrites = true;
    await speech.SendAsync(new byte[] { 0, 0 });
    await socket.WriteEntered.Task;

    bool full = false;
    for (int i = 0; i < 128; i++)
    {
        try { await speech.SendAsync(new byte[] { 0, 0 }); }
        catch (InvalidOperationException) { full = true; break; }
    }
    Check(full, "Slow socket allowed an unbounded audio backlog.");
    await speech.DisposeAsync();
    Check(socket.State == WebSocketState.Closed, "Cancellation did not release the socket.");
}

static async Task CancelUpgrade()
{
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    await using var live = new LiveSession("en", async cancel =>
    {
        entered.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, cancel);
        throw new InvalidOperationException("Connection should have been cancelled.");
    });
    Task start = live.StartAsync();
    await entered.Task;
    await live.DisposeAsync();
    await Throws<OperationCanceledException>(start);
}

static async Task CancelStop()
{
    var socket = new ScriptSocket();
    await using var speech = new SonioxSession("vi", "en", null, _ => Task.FromResult<WebSocket>(socket));
    await speech.StartAsync();
    await socket.Take();
    using var cancellation = new CancellationTokenSource();
    Task stop = speech.StopAsync(cancellation.Token);
    await socket.Take();
    cancellation.Cancel();
    await Throws<OperationCanceledException>(stop);
    Check(socket.State == WebSocketState.Closed, "Stop returned before cancelling the pending receive.");
}

static async Task CancelStartup()
{
    var socket = new ScriptSocket();
    await using var live = new LiveSession("vi", _ => Task.FromResult<WebSocket>(socket));
    using var cancellation = new CancellationTokenSource();
    Task start = live.StartAsync(cancellation.Token);
    await socket.Take();
    cancellation.Cancel();
    await Throws<OperationCanceledException>(start);
    Check(socket.State == WebSocketState.Closed, "Startup cancellation returned while the socket was open.");
}

static async Task ServiceError()
{
    var socket = new ScriptSocket();
    await using var live = new LiveSession("en", _ => Task.FromResult<WebSocket>(socket));
    var events = new ConcurrentQueue<StreamingSpeechEvent>();
    live.EventReceived += events.Enqueue;
    Task start = live.StartAsync();
    await socket.Take();
    socket.Feed("""{"type":"error","error":{"code":"invalid_api_key","message":"bad key"}}""");
    await Throws<InvalidOperationException>(start);
    await live.StopAsync();
    Check(events.OfType<StreamingSpeechEvent.Failed>().Single().Code == "invalid_api_key", "OpenAI error code lost.");
    Check(events.OfType<StreamingSpeechEvent.Closed>().Count() == 1, "Closure must only be published once.");
}

static async Task RepeatedDisposal()
{
    var socket = new ScriptSocket();
    await using var speech = new SonioxSession("vi", "en", null, _ => Task.FromResult<WebSocket>(socket));
    var events = new ConcurrentQueue<StreamingSpeechEvent>();
    speech.EventReceived += events.Enqueue;
    await speech.StartAsync();
    await Task.WhenAll(
        Task.Run(async () => await speech.DisposeAsync()),
        Task.Run(async () => await speech.DisposeAsync()));
    await speech.StopAsync();
    Check(socket.State == WebSocketState.Closed && events.OfType<StreamingSpeechEvent.Closed>().Count() == 1,
        "Repeated cleanup published an extra event or failed to close the socket.");
    await Throws<ObjectDisposedException>(speech.StartAsync());
}

static async Task LoopbackLive()
{
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    Uri endpoint = LoopbackEndpoint(listener);
    await using var live = new LiveSession("local-test-value", "vi", endpoint);
    var events = new ConcurrentQueue<StreamingSpeechEvent>();
    var closeArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var allowCloseReply = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    live.EventReceived += events.Enqueue;
    Task server = Serve();
    await live.StartAsync();
    Task stop = live.StopAsync();
    await closeArrived.Task;
    try
    {
        Task deadline = Task.Delay(TimeSpan.FromMilliseconds(100));
        Check(await Task.WhenAny(stop, deadline) == deadline, "Client disposed the transport before the peer could acknowledge close.");
    }
    finally { allowCloseReply.TrySetResult(); }
    await stop;
    await server;
    Check(events.OfType<StreamingSpeechEvent.Target>().Single().Text == "xin chào", "Real socket lost the final caption.");

    async Task Serve()
    {
        using TcpClient connection = await listener.AcceptTcpClientAsync();
        await using NetworkStream stream = connection.GetStream();
        var headers = await ReadUpgrade(stream);
        string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(
            headers["Sec-WebSocket-Key"] + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            $"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"));
        using WebSocket serverSocket = WebSocket.CreateFromStream(stream, isServer: true, subProtocol: null, keepAliveInterval: Timeout.InfiniteTimeSpan);
        byte[] frame = new byte[2048];
        var read = await serverSocket.ReceiveAsync(frame.AsMemory(), CancellationToken.None);
        using var config = JsonDocument.Parse(frame.AsMemory(0, read.Count));
        Check(config.RootElement.GetProperty("type").GetString() == "session.update", "Real socket did not send configuration first.");
        await SendText(serverSocket, """{"type":"session.updated"}""");
        read = await serverSocket.ReceiveAsync(frame.AsMemory(), CancellationToken.None);
        using var close = JsonDocument.Parse(frame.AsMemory(0, read.Count));
        Check(close.RootElement.GetProperty("type").GetString() == "session.close", "Real socket did not request graceful application close.");
        await SendText(serverSocket, """{"type":"session.output_transcript.delta","delta":"xin chào"}""");
        await SendText(serverSocket, """{"type":"session.closed"}""");
        read = await serverSocket.ReceiveAsync(frame.AsMemory(), CancellationToken.None);
        Check(read.MessageType == WebSocketMessageType.Close, "Real socket skipped the transport close handshake.");
        closeArrived.TrySetResult();
        await allowCloseReply.Task;
        await serverSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
    }
}

static async Task LoopbackAuthFailure()
{
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    await using var live = new LiveSession("local-test-value", "vi", LoopbackEndpoint(listener));
    var events = new ConcurrentQueue<StreamingSpeechEvent>();
    live.EventReceived += events.Enqueue;
    Task start = live.StartAsync();
    using TcpClient connection = await listener.AcceptTcpClientAsync();
    await using NetworkStream stream = connection.GetStream();
    await ReadUpgrade(stream);
    await stream.WriteAsync("HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
    await Throws<InvalidOperationException>(start);
    Check(events.OfType<StreamingSpeechEvent.Failed>().Single().Code == "invalid_api_key", "Handshake errors must retain authorization status.");
}

static Uri LoopbackEndpoint(TcpListener listener) =>
    new($"ws://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/v1/realtime/translations?model=gpt-realtime-translate");

static async Task<Dictionary<string, string>> ReadUpgrade(NetworkStream stream)
{
    using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
    string? request = await reader.ReadLineAsync();
    Check(request == "GET /v1/realtime/translations?model=gpt-realtime-translate HTTP/1.1", "Wrong request URI.");
    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    while (await reader.ReadLineAsync() is { Length: > 0 } line)
    {
        int colon = line.IndexOf(':');
        headers.Add(line[..colon], line[(colon + 1)..].Trim());
    }
    Check(headers["Authorization"] == "Bearer local-test-value", "Missing bearer authorization.");
    return headers;
}

static ValueTask SendText(WebSocket socket, string text) => socket.SendAsync(
    Encoding.UTF8.GetBytes(text).AsMemory(), WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);

static async Task Throws<T>(Task task) where T : Exception
{
    try { await task; }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}.");
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

sealed class ScriptSocket : WebSocket
{
    private readonly Channel<(byte[] Data, bool End)> incoming = Channel.CreateUnbounded<(byte[], bool)>();
    private readonly Channel<(WebSocketMessageType Type, byte[] Data)> outgoing = Channel.CreateUnbounded<(WebSocketMessageType, byte[])>();
    private volatile WebSocketState state = WebSocketState.Open;
    public bool BlockWrites { get; set; }
    public bool CloseSent { get; private set; }
    public TaskCompletionSource WriteEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public override WebSocketState State => state;
    public override WebSocketCloseStatus? CloseStatus => null;
    public override string? CloseStatusDescription => null;
    public override string? SubProtocol => null;

    public void Feed(string text, bool splitInsideUtf8 = false)
    {
        byte[] data = Encoding.UTF8.GetBytes(text);
        if (!splitInsideUtf8) { Feed(data); return; }
        int cut = Array.FindIndex(data, b => b > 127) + 1;
        Feed(data[..cut], endOfMessage: false);
        Feed(data[cut..]);
    }

    public void Feed(byte[] bytes, bool endOfMessage = true) => incoming.Writer.TryWrite((bytes, endOfMessage));
    public ValueTask<(WebSocketMessageType Type, byte[] Data)> Take() => outgoing.Reader.ReadAsync();

    public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
    {
        var message = await incoming.Reader.ReadAsync(cancellationToken);
        message.Data.AsSpan().CopyTo(buffer.AsSpan());
        return new WebSocketReceiveResult(message.Data.Length, WebSocketMessageType.Text, message.End);
    }

    public override async Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
    {
        if (BlockWrites)
        {
            WriteEntered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
        await outgoing.Writer.WriteAsync((messageType, buffer.ToArray()), cancellationToken);
    }

    public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
    {
        CloseSent = true;
        state = WebSocketState.CloseSent;
        return Task.CompletedTask;
    }

    public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
        CloseOutputAsync(closeStatus, statusDescription, cancellationToken);

    public override void Abort() => state = WebSocketState.Aborted;
    public override void Dispose() => state = WebSocketState.Closed;
}
