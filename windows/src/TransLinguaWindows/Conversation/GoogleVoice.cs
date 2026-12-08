using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// Google's Chirp 3 HD voices, with the user's Google Cloud key: natural in Vietnamese and in most
/// of the partners' languages, the first million characters of a month free. Asked for at 24 kHz like
/// OpenAI's, so they are queued and played the same way. (Ported from Android.)
/// </summary>
public sealed class GoogleVoice
{
	public sealed class Failure : Exception
	{
		public enum Kinds { BadKey, NotEnabled, Billing, Quota, Busy, Network, Unsupported, Refused }

		public Kinds Kind { get; }

		public string Detail { get; }

		public Failure(Kinds kind, string detail = "")
		{
			Kind = kind;
			Detail = detail;
		}

		public override string Message => Kind switch
		{
			Kinds.BadKey => "Key Google không đúng. Kiểm tra lại trong Cài đặt › Hội thoại.",
			Kinds.NotEnabled => "Dự án Google của key chưa bật Cloud Text-to-Speech API. Bật ở console.cloud.google.com rồi thử lại.",
			Kinds.Billing => "Dự án Google chưa gắn thanh toán. Google cần thẻ, dù chỉ dùng trong phần miễn phí.",
			Kinds.Quota => "Google báo đọc quá nhiều trong một lúc. Đợi một chút rồi thử lại.",
			Kinds.Busy => "Máy chủ Google đang bận. Thử lại.",
			Kinds.Network => "Không kết nối được Google. Kiểm tra mạng rồi thử lại.",
			Kinds.Unsupported => "Google chưa có giọng cho ngôn ngữ này.",
			_ => "Google không đọc được câu này: " + Detail,
		};
	}

	/// <summary>The voices offered, by Google's name for them (the same in every language).</summary>
	public const string Female = "Aoede";
	public const string Male = "Charon";
	private const string Prefix = "google-";

	/// <summary>Languages Google turned down this run: read by Windows' voice without asking again.</summary>
	private static readonly ConcurrentDictionary<string, bool> RefusedLocales = new ConcurrentDictionary<string, bool>();

	private readonly string _apiKey;
	private readonly string _base;
	private readonly HttpClient _client;

	public GoogleVoice(string apiKey, HttpClient? client = null, string baseUrl = "https://texttospeech.googleapis.com")
	{
		_apiKey = apiKey;
		_client = client ?? ConversationHttp.Client;
		_base = baseUrl;
	}

	/// <summary>A Google voice as the voice setting keeps it ("google-Aoede"), and back.</summary>
	public static string Id(string name) => Prefix + name;

	public static string? NameOf(string id) => id.StartsWith(Prefix, StringComparison.Ordinal) ? id.Substring(Prefix.Length) : null;

	/// <summary>Google's locale for a language; null where Chirp 3 HD has no voice.</summary>
	public static string? Locale(string code) => code switch
	{
		"vi" => "vi-VN",
		"zh" or "zh-Hant" => "cmn-CN",
		"en" => "en-US",
		"ko" => "ko-KR",
		"ja" => "ja-JP",
		"th" => "th-TH",
		"id" => "id-ID",
		"ru" => "ru-RU",
		"fr" => "fr-FR",
		"de" => "de-DE",
		"es" => "es-ES",
		"hi" => "hi-IN",
		"ar" => "ar-XA",
		_ => null,
	};

	public static string RequestBody(string text, string voice, string locale) => new JsonObject
	{
		["audioConfig"] = new JsonObject { ["audioEncoding"] = "LINEAR16", ["sampleRateHertz"] = Pcm.Rate },
		// Google takes 5,000 bytes: a sentence is far shorter.
		["input"] = new JsonObject { ["text"] = text.Length > 1500 ? text.Substring(0, 1500) : text },
		["voice"] = new JsonObject { ["languageCode"] = locale, ["name"] = $"{locale}-Chirp3-HD-{voice}" },
	}.ToJsonString();

	/// <summary>The voice in Google's answer: audioContent, a WAV file for LINEAR16.</summary>
	public static byte[]? PcmFromAnswer(string body)
	{
		string? content = Json.Str(Json.Parse(body)?["audioContent"]);
		if (content == null) return null;
		try
		{
			return Pcm.BodyOfWav(Convert.FromBase64String(content));
		}
		catch (FormatException)
		{
			return null;
		}
	}

	public static Failure FailureOf(int status, string body)
	{
		if (status >= 500 && status <= 599) return new Failure(Failure.Kinds.Busy);
		JsonObject? error = Json.Parse(body)?["error"] as JsonObject;
		string message = Json.Str(error?["message"]) ?? "";
		var reasons = (error?["details"] as JsonArray)?.Select(d => Json.Str(d?["reason"])).Where(r => r != null).ToList() ?? new();
		string lower = message.ToLowerInvariant();
		if (reasons.Contains("API_KEY_INVALID") || status == 401) return new Failure(Failure.Kinds.BadKey);
		if (reasons.Contains("BILLING_DISABLED") || lower.Contains("billing")) return new Failure(Failure.Kinds.Billing);
		if (reasons.Contains("SERVICE_DISABLED") || lower.Contains("has not been used")) return new Failure(Failure.Kinds.NotEnabled);
		if (status == 429 || reasons.Contains("RATE_LIMIT_EXCEEDED")) return new Failure(Failure.Kinds.Quota);
		if (status == 400 && (lower.Contains("voice") || lower.Contains("language"))) return new Failure(Failure.Kinds.Unsupported);
		return new Failure(Failure.Kinds.Refused, message.Length == 0 ? $"HTTP {status}" : message);
	}

	/// <summary>Text read in the language `code` by the voice `name` ("Aoede").</summary>
	public async Task<byte[]> SpeakAsync(string text, string name, string code, CancellationToken cancel = default)
	{
		string? locale = Locale(code);
		if (locale == null || RefusedLocales.ContainsKey(locale)) throw new Failure(Failure.Kinds.Unsupported);
		using var request = new HttpRequestMessage(HttpMethod.Post, _base + "/v1/text:synthesize")
		{
			Content = new StringContent(RequestBody(text, name, locale), Encoding.UTF8, "application/json"),
		};
		request.Headers.Add("X-Goog-Api-Key", _apiKey);
		var (status, body) = await LoadAsync(request, cancel).ConfigureAwait(false);
		if (status != 200)
		{
			Failure failure = FailureOf(status, body);
			if (failure.Kind == Failure.Kinds.Unsupported) RefusedLocales[locale] = true;
			throw failure;
		}
		byte[]? pcm = PcmFromAnswer(body);
		if (pcm == null || pcm.Length == 0) throw new Failure(Failure.Kinds.Refused, "không có tiếng");
		return pcm;
	}

	/// <summary>Opens the connection before the first sentence, and tells at once when the key does not work.</summary>
	public async Task<Failure?> WarmUpAsync(CancellationToken cancel = default)
	{
		Failure? failure;
		try
		{
			failure = await CheckAsync(cancel).ConfigureAwait(false);
		}
		catch
		{
			return null;
		}
		// A network or a server that is slow now may be fine by the first sentence: only the key's own faults are told.
		return failure is null or { Kind: Failure.Kinds.Busy or Failure.Kinds.Network } ? null : failure;
	}

	/// <summary>
	/// The key tried on Google's list of Vietnamese voices, which costs nothing: null when Google takes it,
	/// otherwise why not (the network and a busy server too). Throws only when cancelled.
	/// </summary>
	public async Task<Failure?> CheckAsync(CancellationToken cancel = default)
	{
		using var request = new HttpRequestMessage(HttpMethod.Get, _base + "/v1/voices?languageCode=vi-VN");
		request.Headers.Add("X-Goog-Api-Key", _apiKey);
		try
		{
			(int status, string body) = await LoadAsync(request, cancel).ConfigureAwait(false);
			return status == 200 ? null : FailureOf(status, body);
		}
		catch (Failure failure)
		{
			return failure;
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
			throw new Failure(Failure.Kinds.Network);
		}
	}
}
