using System;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

/// <summary>OpenAI's dedicated translation session, with source captions and translated text and PCM.</summary>
public sealed class LiveSession : StreamingSocketSession
{
	private static readonly Uri Endpoint = new("wss://api.openai.com/v1/realtime/translations?model=gpt-realtime-translate");
	private static readonly Frame End = Frame.Text("""{"type":"session.close"}""");
	private static readonly HashSet<string> OutputLanguages = new(StringComparer.Ordinal)
		{ "vi", "en", "zh", "ja", "ko", "es", "pt", "fr", "de", "ru", "it", "hi", "id" };
	private readonly Frame configuration;

	public LiveSession(string apiKey, string language) : this(apiKey, language, Endpoint) { }

	internal LiveSession(string apiKey, string language, Uri endpoint) : this(language, Connector(endpoint, apiKey)) { }

	internal LiveSession(string language, Func<CancellationToken, Task<WebSocket>> connect) : base(connect)
	{
		string outputLanguage = OutputCode(language) ?? throw new ArgumentException("Ngôn ngữ này chưa hỗ trợ Dịch liền.", nameof(language));
		configuration = new Frame(WebSocketMessageType.Text, JsonSerializer.SerializeToUtf8Bytes(new
		{
			type = "session.update",
			session = new
			{
				audio = new
				{
					input = new { transcription = new { model = "gpt-realtime-whisper" } },
					output = new { language = outputLanguage }
				}
			}
		}));
	}

	public static string? OutputCode(string code)
	{
		string normalized = code.ToLowerInvariant() switch
		{
			"zh-hans" or "zh-hant" => "zh",
			"pt-br" or "pt-pt" => "pt",
			var language => language
		};
		return OutputLanguages.Contains(normalized) ? normalized : null;
	}

	private protected override Frame Configuration => configuration;
	private protected override Frame EndMessage => End;
	private protected override bool WaitForConfiguration => true;

	private protected override Frame EncodeAudio(ReadOnlyMemory<byte> pcm) =>
		new(WebSocketMessageType.Text, JsonSerializer.SerializeToUtf8Bytes(new
		{
			type = "session.input_audio_buffer.append",
			audio = Convert.ToBase64String(pcm.Span)
		}));

	private protected override IEnumerable<StreamingSpeechEvent> ReadEvents(JsonElement message)
	{
		switch (Text(Field(message, "type")))
		{
			case "session.updated":
				yield return new StreamingSpeechEvent.Ready();
				break;
			case "session.closed":
				yield return new StreamingSpeechEvent.Closed();
				break;
			case "session.input_transcript.delta":
				if (Text(Field(message, "delta")) is { Length: > 0 } source)
					yield return new StreamingSpeechEvent.Source(source);
				break;
			case "session.output_transcript.delta":
				if (Text(Field(message, "delta")) is { Length: > 0 } target)
					yield return new StreamingSpeechEvent.Target(target);
				break;
			case "session.output_audio.delta":
				if (DecodeAudio(message) is { } pcm) yield return new StreamingSpeechEvent.Audio(pcm);
				break;
			case "error":
				JsonElement error = Field(message, "error");
				if (error.ValueKind != JsonValueKind.Object) error = message;
				string code = Text(Field(error, "code")) ?? "error";
				yield return Failure(code);
				break;
		}
	}

	private static byte[]? DecodeAudio(JsonElement message)
	{
		if (Integer(Field(message, "sample_rate")) is int rate && rate != Pcm.Rate) return null;
		if (Integer(Field(message, "channels")) is int channels && channels != 1) return null;
		if (Text(Field(message, "format")) is string format && format != "pcm16") return null;
		JsonElement delta = Field(message, "delta");
		if (delta.ValueKind != JsonValueKind.String || !delta.TryGetBytesFromBase64(out byte[]? pcm)) return null;
		return pcm.Length > 0 && pcm.Length % sizeof(short) == 0 ? pcm : null;
	}

	private protected override StreamingSpeechEvent.Failed UpgradeError(int statusCode) => statusCode switch
	{
		401 => Failure("invalid_api_key"),
		403 or 404 => Failure("model_not_available"),
		429 => Failure("rate_limit_exceeded"),
		_ => Failure("network")
	};

	private static StreamingSpeechEvent.Failed Failure(string code) => new(code, code switch
	{
		"invalid_api_key" => "API key OpenAI không đúng. Kiểm tra lại trong Cài đặt.",
		"model_not_found" or "model_not_available" => "API key này chưa dùng được Dịch liền của OpenAI.",
		"insufficient_quota" => "Tài khoản OpenAI đã hết hạn mức. Kiểm tra phần thanh toán.",
		"rate_limit_exceeded" => "OpenAI đang giới hạn số lần gọi. Thử lại sau ít phút.",
		"network" => "Không kết nối được với OpenAI. Kiểm tra mạng rồi thử lại.",
		_ => "OpenAI không thể tiếp tục phiên Dịch liền."
	});
}
