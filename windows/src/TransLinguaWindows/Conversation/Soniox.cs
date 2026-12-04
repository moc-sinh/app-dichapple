using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

public sealed record SonioxToken(
	string Text, bool IsFinal, bool IsTranslation, string Language, string Speaker = "",
	int? StartMs = null, int? EndMs = null, string SourceLanguage = "")
{
	public bool EndsSentence => Text is "<end>" or "<fin>";
	public bool IsFin => Text == "<fin>";
}

/// <summary>Soniox real-time speech recognition and translation, including interim and settled tokens.</summary>
public sealed class SonioxSession : StreamingSocketSession
{
	private static readonly Uri Endpoint = new("wss://stt-rt.soniox.com/transcribe-websocket");
	private static readonly Frame End = Frame.Text("");
	private static readonly Frame KeepAlive = Frame.Text("""{"type":"keepalive"}""");
	private static readonly Frame FinalizeTurn = Frame.Text("""{"type":"finalize"}""");
	private static readonly HashSet<string> Supported = new(
		("af sq ar az eu be bn bs bg ca zh hr cs da nl en et fi fr gl de el gu he hi hu id it ja kn kk ko lv lt " +
		 "mk ms ml mr no fa pl pt pa ro ru sr sk sl es sw sv tl ta te th tr uk ur vi cy").Split(' '), StringComparer.Ordinal);
	private static readonly JsonSerializerOptions ConfigJson = new()
	{
		DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
	};
	private readonly Frame configuration;

	public SonioxSession(string apiKey, string languageA, string languageB, IReadOnlyDictionary<string, string>? glossary = null)
		: this(languageA, languageB, glossary, Connector(Endpoint, apiKey)) { }

	public SonioxSession(string apiKey, string target, IReadOnlyList<string> hints, bool diarization,
		IReadOnlyDictionary<string, string>? glossary = null)
		: this(target, hints, diarization, glossary, Connector(Endpoint, apiKey)) { }

	internal SonioxSession(string target, IReadOnlyList<string> hints, bool diarization,
		IReadOnlyDictionary<string, string>? glossary, Func<CancellationToken, Task<WebSocket>> connect) : base(connect)
	{
		string output = RequiredCode(target);
		configuration = Configure(new { type = "one_way", target_language = output },
			hints.Append(output), diarization, glossary, twoWay: false);
	}

	internal SonioxSession(string languageA, string languageB, IReadOnlyDictionary<string, string>? glossary,
		Func<CancellationToken, Task<WebSocket>> connect) : base(connect)
	{
		string a = RequiredCode(languageA);
		string b = RequiredCode(languageB);
		if (a == b) throw new ArgumentException("Hai ngôn ngữ Soniox phải khác nhau.", nameof(languageB));
		configuration = Configure(new { type = "two_way", language_a = a, language_b = b },
			new[] { a, b }, diarization: true, glossary, twoWay: true);
	}

	public static string Code(string code) => code.ToLowerInvariant() switch
	{
		"zh-hans" or "zh-hant" => "zh",
		"pt-br" or "pt-pt" => "pt",
		var language => language
	};

	public static bool Hears(string code) => Supported.Contains(Code(code));

	private static string RequiredCode(string code)
	{
		if (!Hears(code)) throw new ArgumentException("Ngôn ngữ này chưa được Soniox hỗ trợ.", nameof(code));
		return Code(code);
	}

	private protected override Frame Configuration => configuration;
	private protected override Frame EndMessage => End;
	private protected override Frame? KeepAliveMessage => KeepAlive;
	private protected override Frame? FinalizeMessage => FinalizeTurn;

	private protected override Frame EncodeAudio(ReadOnlyMemory<byte> pcm) => new(WebSocketMessageType.Binary, pcm.ToArray());

	private static Frame Configure(object translation, IEnumerable<string> hints, bool diarization,
		IReadOnlyDictionary<string, string>? glossary, bool twoWay) =>
		new(WebSocketMessageType.Text, JsonSerializer.SerializeToUtf8Bytes(new
		{
			model = "stt-rt-v6",
			audio_format = "pcm_s16le",
			sample_rate = Pcm.Rate,
			num_channels = 1,
			language_hints = hints.Select(Code).Where(Supported.Contains).Distinct().ToArray(),
			enable_language_identification = true,
			enable_speaker_diarization = diarization,
			enable_endpoint_detection = true,
			max_endpoint_delay_ms = 500,
			translation,
			context = Context(glossary, twoWay)
		}, ConfigJson));

	private static object? Context(IReadOnlyDictionary<string, string>? glossary, bool twoWay)
	{
		if (glossary == null || glossary.Count == 0) return null;
		var terms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var pairs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		int termsLeft = 2_000;
		int pairsLeft = 4_500;
		foreach (var entry in glossary)
		{
			string source = entry.Key.Trim();
			string target = entry.Value.Trim();
			AddTerm(source);
			AddTerm(target);
			AddPair(source, target);
			if (twoWay) AddPair(target, source);
		}
		if (terms.Count == 0 && pairs.Count == 0) return null;
		return new { terms, translation_terms = pairs.Select(pair => new { source = pair.Key, target = pair.Value }) };

		void AddTerm(string term)
		{
			int cost = term.Length + 3;
			if (term.Length is > 0 and <= 40 && cost <= termsLeft && terms.Add(term)) termsLeft -= cost;
		}

		void AddPair(string source, string target)
		{
			int cost = source.Length + target.Length + 25;
			if (source.Length > 0 && target.Length > 0 && cost <= pairsLeft && pairs.TryAdd(source, target))
				pairsLeft -= cost;
		}
	}

	private protected override IEnumerable<StreamingSpeechEvent> ReadEvents(JsonElement message)
	{
		if (message.TryGetProperty("error_code", out JsonElement status) || Field(message, "error_message").ValueKind == JsonValueKind.String)
		{
			yield return Failure(Integer(status) ?? 0, Text(Field(message, "error_type")));
			yield break;
		}
		if (Integer(Field(message, "final_audio_proc_ms")) is int final && final >= 0 &&
			Integer(Field(message, "total_audio_proc_ms")) is int total && total >= final)
			yield return new StreamingSpeechEvent.Processed(final, total);

		bool finished = Field(message, "finished").ValueKind == JsonValueKind.True;
		JsonElement items = Field(message, "tokens");
		if (items.ValueKind == JsonValueKind.Array)
		{
			var tokens = new List<SonioxToken>();
			foreach (JsonElement token in items.EnumerateArray())
			{
				if (Text(Field(token, "text")) is not { Length: > 0 } text) continue;
				JsonElement speaker = Field(token, "speaker");
				tokens.Add(new SonioxToken(
					text, Field(token, "is_final").ValueKind == JsonValueKind.True,
					Text(Field(token, "translation_status")) == "translation",
					Text(Field(token, "language")) ?? "",
					Text(speaker) ?? Integer(speaker)?.ToString(CultureInfo.InvariantCulture) ?? "",
					Integer(Field(token, "start_ms")), Integer(Field(token, "end_ms")), Text(Field(token, "source_language")) ?? ""));
			}
			// Provisional tokens are a snapshot and can be withdrawn via an empty response.
			if (tokens.Count != 0 || !finished) yield return new StreamingSpeechEvent.Tokens(tokens);
		}
		if (finished) yield return new StreamingSpeechEvent.Finished();
	}

	private protected override StreamingSpeechEvent.Failed UpgradeError(int statusCode) => Failure(statusCode, null);

	private static StreamingSpeechEvent.Failed Failure(int statusCode, string? errorType)
	{
		string message = statusCode switch
		{
			401 or 403 => "API key Soniox không đúng hoặc chưa được cấp quyền. Kiểm tra lại trong Cài đặt.",
			402 => "Tài khoản Soniox đã hết hạn mức. Kiểm tra phần thanh toán.",
			429 => "Soniox đang giới hạn kết nối hoặc tài khoản đã hết hạn mức.",
			408 => "Soniox phản hồi quá chậm. Thử kết nối lại.",
			>= 500 => "Dịch vụ Soniox đang bận. Thử lại sau ít phút.",
			_ => "Soniox không thể tiếp tục phiên Dịch tức thì."
		};
		string code = statusCode > 0 ? statusCode.ToString(CultureInfo.InvariantCulture) : errorType ?? "error";
		return new StreamingSpeechEvent.Failed(code, message);
	}
}
