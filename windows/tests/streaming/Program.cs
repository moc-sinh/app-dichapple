using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using TransLinguaWindows.Conversation;

// Dịch liền's and Soniox's sessions over a scripted socket and a loopback server: no real key, no outside service.
var tests = new (string Name, Func<Task> Run)[]
{
	("Dịch liền: the language first, sound as appends, events in order, the last words heard after closing", LiveSessionFlow),
	("Dịch liền: a refused key is told once, then closed", LiveRefused),
	("Dịch liền: a dropped network is told as such", LiveDropped),
	("Soniox: the greeting first (stt-rt-v6, one way, key), sound as binary copies, finalize, an empty text to end", SonioxFlow),
	("Soniox: a model Soniox no longer knows: the next one, unseen", SonioxOlderModel),
	("Soniox: refusals (no credit, wrong key) are told by their code", SonioxRefused),
	("A connection that cannot keep up is dropped at 16 MB queued", QueueLimit),
	("Cancelled: nothing more is told", Cancelled),
	("Real socket: bearer key, the language first, the last caption before the close handshake", LoopbackLive),
	("Real socket: a 401 on upgrade is a wrong key", LoopbackRefused),
};

int failed = 0;
foreach (var test in tests)
{
	try
	{
		await test.Run().WaitAsync(TimeSpan.FromSeconds(15));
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

static async Task LiveSessionFlow()
{
	using var model = new ModelContext("kiểm thử");
	var socket = new ScriptSocket();
	string? bearer = null;
	var events = new EventLog<LiveEvent>();
	var live = new LiveSession("sk-test", "vi", On(model), (url, key, _) => { bearer = key; return Task.FromResult<WebSocket>(socket); });
	model.Run(() =>
	{
		live.OnEvent = events.Add;
		live.Open();
		live.Send(new byte[] { 1, 2, 3, 4 });
	});
	var first = await socket.Take();
	Check(first.Type == WebSocketMessageType.Text && Encoding.UTF8.GetString(first.Data) == LiveEvent.LanguageMessage("vi"), "language message first");
	var update = JsonNode.Parse(Encoding.UTF8.GetString(first.Data))!;
	Check((string)update["session"]!["audio"]!["output"]!["language"]! == "vi" &&
		(string)update["session"]!["audio"]!["input"]!["transcription"]!["model"]! == "gpt-realtime-whisper",
		"the speaker's own words are asked for (OpenAI sends them only then)");
	var append = JsonNode.Parse(Encoding.UTF8.GetString((await socket.Take()).Data))!;
	Check((string)append["type"]! == "session.input_audio_buffer.append" && (string)append["audio"]! == Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }), "sound as base64 append");
	Check(bearer == "sk-test", "the key goes as the bearer");
	socket.Feed("""{"type":"session.created"}""");
	socket.Feed("""{"type":"session.input_transcript.delta","delta":"你好"}""", splitInsideUtf8: true);
	socket.Feed("""{"type":"session.output_transcript.delta","delta":"Xin chào"}""");
	socket.Feed("{\"type\":\"session.output_audio.delta\",\"delta\":\"" + Convert.ToBase64String(new byte[] { 9, 9, 9 }) + "\"}");
	await events.Wait(4);
	var seen = events.All;
	Check(seen[0] is LiveEvent.Ready && seen[1] is LiveEvent.Source { Delta: "你好" } && seen[2] is LiveEvent.Target { Delta: "Xin chào" } &&
		seen[3] is LiveEvent.Audio { Pcm.Length: 2 }, "events in order, odd byte trimmed: " + string.Join(",", seen));
	model.Run(live.Close);
	Check(Encoding.UTF8.GetString((await socket.Take()).Data) == LiveEvent.CloseMessage, "close asked for");
	socket.Feed("""{"type":"session.output_transcript.delta","delta":" anh"}""");
	socket.Feed("""{"type":"session.closed"}""");
	socket.FeedClose();
	await events.Wait(7);
	seen = events.All;
	Check(seen[4] is LiveEvent.Target { Delta: " anh" } && seen[5] is LiveEvent.Closed && seen[6] is LiveEvent.Closed &&
		!seen.OfType<LiveEvent.Failed>().Any(), "the last words after closing, no failure: " + string.Join(",", seen));
	Check(model.Run(() => !live.IsOpen), "closed");
}

static async Task LiveRefused()
{
	using var model = new ModelContext("kiểm thử");
	var events = new EventLog<LiveEvent>();
	var live = new LiveSession("sk-bad", "vi", On(model), (_, _, _) => throw new SocketLink.Refused(401));
	model.Run(() => { live.OnEvent = events.Add; live.Open(); });
	await events.Wait(2);
	await Task.Delay(100);
	var seen = events.All;
	Check(seen.Count == 2 && seen[0] is LiveEvent.Failed { Code: "invalid_api_key" } && seen[1] is LiveEvent.Closed, "refused: " + string.Join(",", seen));
	var forbidden = new EventLog<LiveEvent>();
	var other = new LiveSession("sk", "vi", On(model), (_, _, _) => throw new SocketLink.Refused(403));
	model.Run(() => { other.OnEvent = forbidden.Add; other.Open(); });
	await forbidden.Wait(2);
	Check(forbidden.All[0] is LiveEvent.Failed { Code: "model_not_available" }, "a key without live translation");
}

static async Task LiveDropped()
{
	using var model = new ModelContext("kiểm thử");
	var socket = new ScriptSocket();
	var events = new EventLog<LiveEvent>();
	var live = new LiveSession("sk", "vi", On(model), (_, _, _) => Task.FromResult<WebSocket>(socket));
	model.Run(() => { live.OnEvent = events.Add; live.Open(); });
	await socket.Take();
	socket.Break();
	await events.Wait(2);
	var seen = events.All;
	Check(seen[0] is LiveEvent.Failed { Code: "network", Message: "Mất kết nối mạng." } && seen[1] is LiveEvent.Closed, "dropped: " + string.Join(",", seen));
}

static async Task SonioxFlow()
{
	using var model = new ModelContext("kiểm thử");
	var socket = new ScriptSocket();
	var events = new EventLog<SonioxEvent>();
	var session = new SonioxSession("soniox-test", "vi", new[] { "zh", "vi" }, "báo giá = 报价", On(model), speakers: true,
		connect: (_, _, _) => Task.FromResult<WebSocket>(socket));
	byte[] sound = { 1, 2, 3, 4 };
	model.Run(() =>
	{
		session.OnEvent = events.Add;
		session.Open();
		session.Send(sound);
		sound[0] = 99;
		session.Settle();
	});
	var greeting = await socket.Take();
	var config = JsonNode.Parse(Encoding.UTF8.GetString(greeting.Data))!;
	Check(greeting.Type == WebSocketMessageType.Text && (string)config["model"]! == "stt-rt-v6" && (string)config["api_key"]! == "soniox-test" &&
		(string)config["translation"]!["type"]! == "one_way" && (bool)config["enable_speaker_diarization"]!, "the greeting");
	Check(Encoding.UTF8.GetString(greeting.Data).Contains("báo giá"), "the glossary as written, not escaped");
	var pcm = await socket.Take();
	Check(pcm.Type == WebSocketMessageType.Binary && pcm.Data.SequenceEqual(new byte[] { 1, 2, 3, 4 }), "sound sent as a copy");
	Check(Encoding.UTF8.GetString((await socket.Take()).Data) == SonioxEvent.FinalizeMessage, "finalize");
	socket.Feed("""{"tokens":[{"text":"你好","is_final":true,"language":"zh"}],"final_audio_proc_ms":500,"total_audio_proc_ms":600}""");
	await events.Wait(2);
	Check(events.All[0] is SonioxEvent.Processed { FinalMs: 500 } && events.All[1] is SonioxEvent.Tokens t && t.Items[0].Text == "你好", "tokens read");
	model.Run(session.Close);
	var end = await socket.Take();
	Check(end.Type == WebSocketMessageType.Text && end.Data.Length == 0, "an empty text ends it");
	socket.Feed("""{"tokens":[{"text":"Xin chào","is_final":true,"language":"vi","translation_status":"translation"}],"finished":true}""");
	socket.FeedClose();
	await events.Wait(5);
	var seen = events.All;
	Check(seen[2] is SonioxEvent.Tokens && seen[3] is SonioxEvent.Finished && seen[4] is SonioxEvent.Closed && !seen.OfType<SonioxEvent.Failed>().Any(),
		"its last words after closing: " + string.Join(",", seen));
}

static async Task SonioxOlderModel()
{
	using var model = new ModelContext("kiểm thử");
	var sockets = new Queue<ScriptSocket>(new[] { new ScriptSocket(), new ScriptSocket() });
	var opened = new List<ScriptSocket>();
	var events = new EventLog<SonioxEvent>();
	var session = new SonioxSession("k", "vi", new[] { "zh" }, "", On(model),
		connect: (_, _, _) => { var s = sockets.Dequeue(); lock (opened) opened.Add(s); return Task.FromResult<WebSocket>(s); });
	model.Run(() => { session.OnEvent = events.Add; session.Open(); });
	var firstGreeting = JsonNode.Parse(Encoding.UTF8.GetString((await Opened(opened, 0).Take()).Data))!;
	Check((string)firstGreeting["model"]! == "stt-rt-v6", "the newest first");
	Opened(opened, 0).Feed("""{"error_code":400,"error_message":"Invalid model: stt-rt-v6"}""");
	await Until(() => { lock (opened) return opened.Count == 2; });
	var second = JsonNode.Parse(Encoding.UTF8.GetString((await Opened(opened, 1).Take()).Data))!;
	Check((string)second["model"]! == "stt-rt-v5" && model.Run(() => session.Model) == "stt-rt-v5", "then the one before");
	await Task.Delay(200);
	Check(events.All.Count == 0, "the user is not told: " + string.Join(",", events.All));
	model.Run(session.Close);

	static ScriptSocket Opened(List<ScriptSocket> list, int i) { lock (list) return list[i]; }
}

static async Task SonioxRefused()
{
	using var model = new ModelContext("kiểm thử");
	foreach (var (status, code) in new[] { (402, 402), (403, 401), (401, 401), (500, -1) })
	{
		var events = new EventLog<SonioxEvent>();
		var session = new SonioxSession("k", "vi", new[] { "zh" }, "", On(model), connect: (_, _, _) => throw new SocketLink.Refused(status));
		model.Run(() => { session.OnEvent = events.Add; session.Open(); });
		await events.Wait(2);
		Check(events.All[0] is SonioxEvent.Failed f && f.Code == code && events.All[1] is SonioxEvent.Closed, $"HTTP {status}: " + string.Join(",", events.All));
	}
}

static async Task QueueLimit()
{
	using var model = new ModelContext("kiểm thử");
	var socket = new ScriptSocket { BlockWrites = true };
	var ended = new TaskCompletionSource<(int?, string)>(TaskCreationOptions.RunContinuationsAsynchronously);
	var link = new SocketLink(On(model)) { OnEnded = (status, message) => ended.TrySetResult((status, message)) };
	link.Open(new Uri("wss://example.invalid/"), "k", (_, _, _) => Task.FromResult<WebSocket>(socket));
	byte[] megabyte = new byte[1024 * 1024];
	for (int i = 0; i < 18; i++) link.SendBinary(megabyte);
	var (code, why) = await ended.Task;
	Check(code == 0 && why == "Đường truyền quá chậm, kết nối bị ngắt.", $"dropped: {code} {why}");
}

static async Task Cancelled()
{
	using var model = new ModelContext("kiểm thử");
	var socket = new ScriptSocket();
	int told = 0;
	var link = new SocketLink(On(model)) { OnText = _ => Interlocked.Increment(ref told), OnEnded = (_, _) => Interlocked.Increment(ref told) };
	link.Open(new Uri("wss://example.invalid/"), "k", (_, _, _) => Task.FromResult<WebSocket>(socket));
	link.SendText("x");
	await socket.Take();
	link.Cancel();
	socket.Feed("""{"late":true}""");
	await Task.Delay(300);
	Check(told == 0, $"told {told} times after cancel");
}

static async Task LoopbackLive()
{
	using var listener = new TcpListener(IPAddress.Loopback, 0);
	listener.Start();
	using var model = new ModelContext("kiểm thử");
	var events = new EventLog<LiveEvent>();
	var live = new LiveSession("local-test-value", "vi", On(model), url: Endpoint(listener));
	Task server = Serve();
	model.Run(() => { live.OnEvent = events.Add; live.Open(); });
	await server;
	await events.Wait(3);
	var seen = events.All;
	Check(seen[0] is LiveEvent.Target { Delta: "xin chào" } && seen[1] is LiveEvent.Closed && seen[2] is LiveEvent.Closed &&
		!seen.OfType<LiveEvent.Failed>().Any(), "over a real socket: " + string.Join(",", seen));

	async Task Serve()
	{
		using TcpClient connection = await listener.AcceptTcpClientAsync();
		await using NetworkStream stream = connection.GetStream();
		var headers = await ReadUpgrade(stream);
		Check(headers["Authorization"] == "Bearer local-test-value", "bearer authorization");
		string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(headers["Sec-WebSocket-Key"] + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
		await stream.WriteAsync(Encoding.ASCII.GetBytes(
			$"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"));
		using WebSocket server = WebSocket.CreateFromStream(stream, isServer: true, subProtocol: null, keepAliveInterval: Timeout.InfiniteTimeSpan);
		byte[] frame = new byte[4096];
		var read = await server.ReceiveAsync(frame.AsMemory(), CancellationToken.None);
		Check(Encoding.UTF8.GetString(frame, 0, read.Count) == LiveEvent.LanguageMessage("vi"), "the language first over a real socket");
		model.Run(live.Close);
		read = await server.ReceiveAsync(frame.AsMemory(), CancellationToken.None);
		Check(Encoding.UTF8.GetString(frame, 0, read.Count) == LiveEvent.CloseMessage, "close asked for over a real socket");
		await SendText(server, """{"type":"session.output_transcript.delta","delta":"xin chào"}""");
		await SendText(server, """{"type":"session.closed"}""");
		await server.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
		read = await server.ReceiveAsync(frame.AsMemory(), CancellationToken.None);
		Check(read.MessageType == WebSocketMessageType.Close, "the client answers the close handshake");
	}
}

static async Task LoopbackRefused()
{
	using var listener = new TcpListener(IPAddress.Loopback, 0);
	listener.Start();
	using var model = new ModelContext("kiểm thử");
	var events = new EventLog<LiveEvent>();
	var live = new LiveSession("local-test-value", "vi", On(model), url: Endpoint(listener));
	model.Run(() => { live.OnEvent = events.Add; live.Open(); });
	using TcpClient connection = await listener.AcceptTcpClientAsync();
	await using NetworkStream stream = connection.GetStream();
	await ReadUpgrade(stream);
	await stream.WriteAsync("HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
	await events.Wait(2);
	Check(events.All[0] is LiveEvent.Failed { Code: "invalid_api_key" }, "401 on upgrade: " + string.Join(",", events.All));
}

static string Endpoint(TcpListener listener) =>
	$"ws://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/v1/realtime/translations?model=gpt-realtime-translate";

static async Task<Dictionary<string, string>> ReadUpgrade(NetworkStream stream)
{
	using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
	string? request = await reader.ReadLineAsync();
	Check(request == "GET /v1/realtime/translations?model=gpt-realtime-translate HTTP/1.1", "request line: " + request);
	var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
	while (await reader.ReadLineAsync() is { Length: > 0 } line)
	{
		int colon = line.IndexOf(':');
		headers[line[..colon]] = line[(colon + 1)..].Trim();
	}
	return headers;
}

static ValueTask SendText(WebSocket socket, string text) =>
	socket.SendAsync(Encoding.UTF8.GetBytes(text).AsMemory(), WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);

static async Task Until(Func<bool> condition)
{
	for (int i = 0; i < 300 && !condition(); i++) await Task.Delay(10);
	Check(condition(), "timed out waiting");
}

static Action<Action> On(ModelContext model) => action => model.Post(_ => action(), null);

static void Check(bool condition, string message)
{
	if (!condition) throw new InvalidOperationException(message);
}

/// <summary>Events told on the meeting's thread, read from the test's.</summary>
sealed class EventLog<T>
{
	private readonly List<T> _items = new();

	public void Add(T item)
	{
		lock (_items) _items.Add(item);
	}

	public List<T> All
	{
		get { lock (_items) return _items.ToList(); }
	}

	public async Task Wait(int count)
	{
		for (int i = 0; i < 500 && All.Count < count; i++) await Task.Delay(10);
		if (All.Count < count) throw new InvalidOperationException($"{All.Count} of {count} events: " + string.Join(",", All));
	}
}

/// <summary>A socket whose server is the test: what it says is fed, what the app sends is taken.</summary>
sealed class ScriptSocket : WebSocket
{
	private readonly Channel<(byte[] Data, bool End, WebSocketMessageType Type)> _incoming = Channel.CreateUnbounded<(byte[], bool, WebSocketMessageType)>();
	private readonly Channel<(WebSocketMessageType Type, byte[] Data)> _outgoing = Channel.CreateUnbounded<(WebSocketMessageType, byte[])>();
	private volatile WebSocketState _state = WebSocketState.Open;
	public bool BlockWrites { get; set; }
	public override WebSocketState State => _state;
	public override WebSocketCloseStatus? CloseStatus => null;
	public override string? CloseStatusDescription => null;
	public override string? SubProtocol => null;

	public void Feed(string text, bool splitInsideUtf8 = false)
	{
		byte[] data = Encoding.UTF8.GetBytes(text);
		if (!splitInsideUtf8)
		{
			_incoming.Writer.TryWrite((data, true, WebSocketMessageType.Text));
			return;
		}
		int cut = Array.FindIndex(data, b => b > 127) + 1;
		_incoming.Writer.TryWrite((data[..cut], false, WebSocketMessageType.Text));
		_incoming.Writer.TryWrite((data[cut..], true, WebSocketMessageType.Text));
	}

	public void FeedClose() => _incoming.Writer.TryWrite((Array.Empty<byte>(), true, WebSocketMessageType.Close));

	public void Break() => _incoming.Writer.TryComplete(new WebSocketException("reset"));

	public ValueTask<(WebSocketMessageType Type, byte[] Data)> Take() => _outgoing.Reader.ReadAsync();

	public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancel)
	{
		(byte[] Data, bool End, WebSocketMessageType Type) message;
		try
		{
			message = await _incoming.Reader.ReadAsync(cancel);
		}
		catch (ChannelClosedException closed) when (closed.InnerException is WebSocketException broken)
		{
			throw broken;
		}
		message.Data.AsSpan().CopyTo(buffer.AsSpan());
		if (message.Type == WebSocketMessageType.Close) _state = WebSocketState.CloseReceived;
		return new WebSocketReceiveResult(message.Data.Length, message.Type, message.End);
	}

	public override async Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType type, bool endOfMessage, CancellationToken cancel)
	{
		if (BlockWrites) await Task.Delay(Timeout.InfiniteTimeSpan, cancel);
		await _outgoing.Writer.WriteAsync((type, buffer.ToArray()), cancel);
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
