using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

/// <summary>Why a speech or translation request failed, in words for the user.</summary>
public sealed class SpeechError : Exception
{
	public enum Kinds { NoKey, Empty, Network, Busy, Server }

	public Kinds Kind { get; }

	public SpeechError(Kinds kind, string message) : base(message)
	{
		Kind = kind;
	}

	/// <summary>Worth one more try without bothering the user.</summary>
	public bool Transient => Kind == Kinds.Network || Kind == Kinds.Busy;

	public static SpeechError Network() => new SpeechError(Kinds.Network, "Không kết nối được. Kiểm tra mạng rồi thử lại.");

	public static SpeechError Busy() => new SpeechError(Kinds.Busy, "Máy chủ OpenAI đang bận. Thử lại.");

	public static SpeechError Server(string message) => new SpeechError(Kinds.Server, message);

	/// <summary>What went wrong with OpenAI, as the phones say it.</summary>
	public static string Explain(int status, string code, string message, string model)
	{
		switch (code)
		{
			case "insufficient_quota": return "Tài khoản OpenAI đã hết tiền. Nạp thêm tại platform.openai.com (Billing) rồi thử lại.";
			case "unsupported_country_region_territory": return "OpenAI không phục vụ mạng ở khu vực này. Tắt VPN hoặc đổi mạng rồi thử lại.";
			case "model_not_found": return $"Key này chưa dùng được model {model}. Đổi chế độ dịch trong Cài đặt.";
			case "invalid_api_key": return "API key không đúng. Kiểm tra lại trong Cài đặt.";
		}
		return status switch
		{
			401 => "API key không đúng. Kiểm tra lại trong Cài đặt.",
			403 => "OpenAI từ chối key này (403)" + (message.Length == 0 ? "." : ": " + message),
			404 => $"Key này chưa dùng được model {model}. Đổi chế độ dịch trong Cài đặt.",
			429 => "OpenAI đang giới hạn số lần gọi. Thử lại sau ít phút.",
			_ => message.Contains("model", StringComparison.OrdinalIgnoreCase)
				? $"Key này chưa dùng được model {model}. Đổi chế độ dịch trong Cài đặt."
				: $"Lỗi {status}" + (message.Length == 0 ? ". Thử lại." : ": " + message),
		};
	}

	public static Exception Failure(int status, string body, string model)
	{
		if (status >= 500 && status <= 599) return Busy();
		JsonObject? error = Json.Parse(body)?["error"] as JsonObject;
		return Server(Explain(status, Json.Str(error?["code"]) ?? "", Json.Str(error?["message"]) ?? "", model));
	}
}

/// <summary>Small helpers for reading answers.</summary>
public static class Json
{
	public static JsonObject? Parse(string text)
	{
		try { return JsonNode.Parse(text) as JsonObject; } catch { return null; }
	}

	public static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? s) ? s : null;

	public static double? Number(JsonNode? node)
	{
		if (node is not JsonValue v) return null;
		if (v.TryGetValue(out double d)) return d;
		if (v.TryGetValue(out long l)) return l;
		if (v.TryGetValue(out int i)) return i;
		return null;
	}

	public static bool? Bool(JsonNode? node) => node is JsonValue v && v.TryGetValue(out bool b) ? b : null;
}

/// <summary>One HTTP client for Hội thoại's requests: no overall timeout (voices stream for a while), cancelled per request.</summary>
public static class ConversationHttp
{
	public static HttpClient Client { get; set; } = Create();

	/// <summary>
	/// A client that asks for HTTP/2, as the phones' do: a meeting's requests at the same moment (four
	/// sentences translated at once, a voice, a translation asked again) share one connection instead of
	/// each opening its own, and a connection gone quiet is found out by its pings. A server that only
	/// speaks HTTP/1.1 is still answered.
	/// </summary>
	public static HttpClient Create() => new HttpClient(new Http2Requests(new SocketsHttpHandler
	{
		PooledConnectionLifetime = TimeSpan.FromMinutes(5),
		ConnectTimeout = TimeSpan.FromSeconds(10),
		KeepAlivePingDelay = TimeSpan.FromSeconds(20),
		KeepAlivePingTimeout = TimeSpan.FromSeconds(10),
		KeepAlivePingPolicy = HttpKeepAlivePingPolicy.WithActiveRequests,
	}))
	{
		Timeout = Timeout.InfiniteTimeSpan,
	};

	/// <summary>Every request asks for HTTP/2 and takes what the server speaks (a request made by hand asks for 1.1 otherwise).</summary>
	private sealed class Http2Requests(HttpMessageHandler inner) : DelegatingHandler(inner)
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
		{
			request.Version = System.Net.HttpVersion.Version20;
			request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
			return base.SendAsync(request, cancel);
		}
	}
}

/// <summary>OpenAI's speech recognition and voices, with the user's key. (Ported from Android.)</summary>
public sealed class SpeechServices
{
	public sealed record Transcript(string Text, string? Language);

	private sealed class ModelUnavailable : Exception
	{
		public ModelUnavailable(string message) : base(message) { }
	}

	/// <summary>The newest recognizer first; an account that cannot use it yet gets the one before.</summary>
	internal static readonly string[] TranscribeModels = { "gpt-transcribe", "gpt-4o-transcribe" };
	private static int _preferredModel;

	public const string VoiceModel = "gpt-4o-mini-tts";

	private readonly string _apiKey;
	private readonly string _base;
	private readonly HttpClient _client;

	public SpeechServices(string apiKey, HttpClient? client = null, string baseUrl = "https://api.openai.com/v1")
	{
		_apiKey = apiKey;
		_client = client ?? ConversationHttp.Client;
		_base = baseUrl;
	}

	/// <summary>For tests: the first recognizer again.</summary>
	internal static void ResetModel() => _preferredModel = 0;

	/// <summary>"zh-TW" and "zh-Hant" are Traditional Chinese; other codes keep only their language.</summary>
	public static string Normalized(string code)
	{
		string lower = code.ToLowerInvariant();
		if (lower.StartsWith("zh-hant", StringComparison.Ordinal) || lower == "zh-tw" || lower == "zh-hk") return "zh-Hant";
		int dash = lower.IndexOf('-');
		return dash < 0 ? lower : lower.Substring(0, dash);
	}

	public static string VoiceInstructions(ConversationLanguage language) =>
		$"The text is in {language.EnglishName}; speak it with a native {language.EnglishName} accent. " +
		"Speak like a professional interpreter: clear, natural and warm, at a brisk conversational pace.";

	/// <summary>
	/// One utterance (a WAV file) to text. `prompt`: the meeting's latest sentences and the glossary's
	/// terms, so names and products come out spelt right.
	/// </summary>
	public async Task<Transcript> TranscribeAsync(byte[] wav, string prompt, CancellationToken cancel = default)
	{
		while (true)
		{
			int index = Volatile.Read(ref _preferredModel);
			try
			{
				return await TranscribeAsync(wav, prompt, TranscribeModels[index], cancel).ConfigureAwait(false);
			}
			catch (ModelUnavailable e)
			{
				if (index + 1 < TranscribeModels.Length) Interlocked.CompareExchange(ref _preferredModel, index + 1, index);
				if (Volatile.Read(ref _preferredModel) <= index) throw SpeechError.Server(e.Message);
			}
		}
	}

	private async Task<Transcript> TranscribeAsync(byte[] wav, string prompt, string model, CancellationToken cancel)
	{
		using var form = new MultipartFormDataContent();
		form.Add(new StringContent(model), "model");
		form.Add(new StringContent("json"), "response_format");
		if (prompt.Length > 0) form.Add(new StringContent(prompt.Length > 800 ? prompt.Substring(prompt.Length - 800) : prompt), "prompt");
		var file = new ByteArrayContent(wav);
		file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
		form.Add(file, "file", "speech.wav");
		using var request = new HttpRequestMessage(HttpMethod.Post, _base + "/audio/transcriptions") { Content = form };
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
		var (status, body) = await LoadAsync(request, cancel).ConfigureAwait(false);
		JsonObject? json = Json.Parse(body);
		if (status != 200)
		{
			JsonObject? error = json?["error"] as JsonObject;
			string code = Json.Str(error?["code"]) ?? "";
			string message = Json.Str(error?["message"]) ?? "";
			if (code == "model_not_found" || status == 404 || (status == 400 && message.Contains("model", StringComparison.OrdinalIgnoreCase)))
			{
				throw new ModelUnavailable(SpeechError.Explain(status, code, message, model));
			}
			throw SpeechError.Failure(status, body, model);
		}
		string text = (Json.Str(json?["text"]) ?? "").Trim();
		string? language = Json.Str((json?["languages"] as JsonArray)?.FirstOrDefault()?["code"]);
		return new Transcript(text, language == null ? null : Normalized(language));
	}

	/// <summary>How long OpenAI's voice may send nothing (no answer yet, or no more sound) before it is given up.</summary>
	public static TimeSpan VoicePatience { get; set; } = TimeSpan.FromSeconds(30);

	/// <summary>
	/// The translation read aloud: 24 kHz mono PCM16. OpenAI sends the voice as it makes it: `heard`
	/// gets it a tenth of a second at a time, so reading begins long before the end is made.
	/// </summary>
	public async Task<byte[]> SpeakAsync(string text, string voice, ConversationLanguage language, Action<byte[]>? heard = null, CancellationToken cancel = default)
	{
		var body = new JsonObject
		{
			["model"] = VoiceModel,
			["voice"] = voice,
			["input"] = text.Length > 3000 ? text.Substring(0, 3000) : text,
			["instructions"] = VoiceInstructions(language),
			["response_format"] = "pcm",
		};
		using var request = new HttpRequestMessage(HttpMethod.Post, _base + "/audio/speech")
		{
			Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
		};
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
		// A voice that stops answering is given up (the phones' read timeout): sentences are read in
		// order, so one that hangs would keep every later one from being read.
		using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
		stall.CancelAfter(VoicePatience);
		HttpResponseMessage response;
		try
		{
			response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
		}
		catch (HttpRequestException)
		{
			throw SpeechError.Network();
		}
		catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
		{
			throw SpeechError.Network();
		}
		using (response)
		{
			if ((int)response.StatusCode != 200)
			{
				string error = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
				throw SpeechError.Failure((int)response.StatusCode, error, VoiceModel);
			}
			using var all = new MemoryStream();
			var piece = new byte[4800];
			int filled = 0;
			try
			{
				using Stream source = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
				while (true)
				{
					stall.CancelAfter(VoicePatience);
					int n = await source.ReadAsync(piece.AsMemory(filled, piece.Length - filled), stall.Token).ConfigureAwait(false);
					if (n <= 0) break;
					filled += n;
					if (filled == piece.Length)
					{
						byte[] part = (byte[])piece.Clone();
						heard?.Invoke(part);
						all.Write(part, 0, part.Length);
						filled = 0;
					}
				}
			}
			catch (IOException)
			{
				throw SpeechError.Network();
			}
			catch (HttpRequestException)
			{
				throw SpeechError.Network();
			}
			catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
			{
				throw SpeechError.Network();
			}
			if (filled > 0)
			{
				byte[] part = piece.AsSpan(0, filled).ToArray();
				heard?.Invoke(part);
				all.Write(part, 0, part.Length);
			}
			return all.ToArray();
		}
	}

	private async Task<(int, string)> LoadAsync(HttpRequestMessage request, CancellationToken cancel)
	{
		try
		{
			using HttpResponseMessage response = await _client.SendAsync(request, cancel).ConfigureAwait(false);
			return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false));
		}
		catch (HttpRequestException)
		{
			throw SpeechError.Network();
		}
	}
}

/// <summary>A voice being made: its sound is kept as it comes, so reading can begin before the end is made.</summary>
public sealed class VoiceStream
{
	private readonly object _gate = new object();
	private byte[] _bytes = Array.Empty<byte>();
	private int _size;
	private bool _done;
	private Exception? _error;

	public VoiceStream()
	{
	}

	/// <summary>Made before: all there already.</summary>
	public VoiceStream(byte[] made)
	{
		_bytes = made;
		_size = made.Length;
		_done = true;
	}

	public sealed record Part(byte[] Pcm, bool Finished, Exception? Failure);

	/// <summary>The next part as it is made.</summary>
	public void Append(byte[] pcm)
	{
		lock (_gate)
		{
			if (_done) return;
			if (_size + pcm.Length > _bytes.Length)
			{
				var bigger = new byte[Math.Max(_size + pcm.Length, Math.Max(_bytes.Length * 2, 48_000))];
				Array.Copy(_bytes, bigger, _size);
				_bytes = bigger;
			}
			Array.Copy(pcm, 0, _bytes, _size, pcm.Length);
			_size += pcm.Length;
		}
	}

	/// <summary>All of it (which begins with what came before), or why it could not be made.</summary>
	public void Finish(byte[]? pcm, Exception? failure = null)
	{
		lock (_gate)
		{
			if (pcm != null && pcm.Length >= _size)
			{
				_bytes = pcm;
				_size = pcm.Length;
			}
			_error = failure;
			_done = true;
		}
	}

	/// <summary>The sound after its first `after` bytes, whether it is all there, and why it stopped short.</summary>
	public Part Sound(int after)
	{
		lock (_gate)
		{
			int start = Math.Clamp(after, 0, _size);
			return new Part(_bytes.AsSpan(start, _size - start).ToArray(), _done, _error);
		}
	}

	/// <summary>How much has come so far, and whether that is all.</summary>
	public (int Size, bool Done) Available()
	{
		lock (_gate) return (_size, _done);
	}

	/// <summary>All of it, once made.</summary>
	public async Task<byte[]> WholeAsync(CancellationToken cancel = default)
	{
		while (true)
		{
			Part now = Sound(0);
			if (now.Finished)
			{
				if (now.Failure != null) throw now.Failure;
				return now.Pcm;
			}
			await Task.Delay(20, cancel).ConfigureAwait(false);
		}
	}
}

/// <summary>
/// Voices already made, so Đọc lại plays at once and is not paid for again. The newest are kept, up
/// to `limit` bytes (a minute of voice is 2.9 MB).
/// </summary>
public sealed class VoiceCache
{
	private readonly int _limit;
	private readonly object _gate = new object();
	private readonly LinkedList<(string Key, byte[] Pcm)> _order = new LinkedList<(string, byte[])>();
	private readonly Dictionary<string, LinkedListNode<(string Key, byte[] Pcm)>> _items = new Dictionary<string, LinkedListNode<(string, byte[])>>();
	private int _bytes;

	public VoiceCache(int limit = 12_000_000)
	{
		_limit = limit;
	}

	public static string Key(string text, string voice, string language) => $"{voice}|{language}|{text}";

	public byte[]? Get(string key)
	{
		lock (_gate)
		{
			if (!_items.TryGetValue(key, out var node)) return null;
			_order.Remove(node);
			_order.AddLast(node);
			return node.Value.Pcm;
		}
	}

	public void Put(string key, byte[] pcm)
	{
		lock (_gate)
		{
			if (pcm.Length > _limit) return;
			if (_items.TryGetValue(key, out var old))
			{
				_bytes -= old.Value.Pcm.Length;
				_order.Remove(old);
			}
			_items[key] = _order.AddLast((key, pcm));
			_bytes += pcm.Length;
			while (_bytes > _limit && _order.First != null)
			{
				var first = _order.First;
				_order.RemoveFirst();
				_items.Remove(first.Value.Key);
				_bytes -= first.Value.Pcm.Length;
			}
		}
	}

	public int Count
	{
		get { lock (_gate) return _items.Count; }
	}
}
