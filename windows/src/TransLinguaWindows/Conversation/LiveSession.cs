using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace TransLinguaWindows.Conversation;

/// <summary>What OpenAI's live speech translation (`gpt-realtime-translate`) sends back while people talk (as on the phones).</summary>
public abstract record LiveEvent
{
	public sealed record Ready : LiveEvent;
	/// <summary>More of what was said, as recognised.</summary>
	public sealed record Source(string Delta) : LiveEvent;
	/// <summary>More of its translation.</summary>
	public sealed record Target(string Delta) : LiveEvent;
	/// <summary>More of the translation spoken: 24 kHz mono PCM16.</summary>
	public sealed record Audio(byte[] Pcm) : LiveEvent;
	public sealed record Failed(string Code, string Message) : LiveEvent;
	public sealed record Closed : LiveEvent;

	public static LiveEvent? Parse(string text)
	{
		JsonObject? o = Json.Parse(text);
		if (o == null) return null;
		switch (Json.Str(o["type"]))
		{
			case "session.created": return new Ready();
			case "session.closed": return new Closed();
			case "session.input_transcript.delta": return Json.Str(o["delta"]) is { } source ? new Source(source) : null;
			case "session.output_transcript.delta": return Json.Str(o["delta"]) is { } target ? new Target(target) : null;
			case "session.output_audio.delta":
				if (Json.Str(o["delta"]) is not { } delta) return null;
				try
				{
					byte[] pcm = Convert.FromBase64String(delta);
					return pcm.Length >= 2 ? new Audio(pcm.Length % 2 == 0 ? pcm : pcm[..^1]) : null;
				}
				catch (FormatException)
				{
					return null;
				}
			case "error":
				JsonObject error = o["error"] as JsonObject ?? o;
				return new Failed(Json.Str(error["code"]) ?? "error", Json.Str(error["message"]) ?? "");
			default:
				return null;
		}
	}

	/// <summary>Sound for the session (24 kHz mono PCM16). Base64 needs no escaping in JSON.</summary>
	public static string AppendMessage(byte[] pcm) =>
		"{\"type\":\"session.input_audio_buffer.append\",\"audio\":\"" + Convert.ToBase64String(pcm) + "\"}";

	/// <summary>
	/// The language spoken, and the words said written down too: OpenAI sends what the speaker said
	/// (`session.input_transcript.delta`) only when `audio.input.transcription` is set. Without it a
	/// sentence has no original to show, nor for GPT to translate again.
	/// </summary>
	public static string LanguageMessage(string code) =>
		"{\"type\":\"session.update\",\"session\":{\"audio\":{\"input\":{\"transcription\":{\"model\":\"gpt-realtime-whisper\"}}," +
		"\"output\":{\"language\":\"" + code + "\"}}}}";

	public const string CloseMessage = "{\"type\":\"session.close\"}";
}

/// <summary>
/// One live translation session: sound goes in, and its translation into one language comes back as
/// text and voice while the speaker is still talking. Two-way talk needs one per direction. Used on the
/// meeting's thread only: what the socket says is handled there too.
/// </summary>
public sealed class LiveSession
{
	public const string Url = "wss://api.openai.com/v1/realtime/translations?model=gpt-realtime-translate";

	/// <summary>The languages OpenAI's live translation can speak (any of 70 can be heard).</summary>
	public static readonly IReadOnlySet<string> OutputLanguages = new HashSet<string>(StringComparer.Ordinal)
		{ "vi", "en", "zh", "ja", "ko", "es", "pt", "fr", "de", "ru", "it", "hi", "id" };

	public static string? OutputCode(string code)
	{
		string normalized = code.ToLowerInvariant() switch
		{
			"zh-hant" or "zh-hans" => "zh",
			"pt-br" or "pt-pt" => "pt",
			var other => other,
		};
		return OutputLanguages.Contains(normalized) ? normalized : null;
	}

	private readonly string _apiKey;
	private readonly Action<Action> _post;
	private readonly SocketLink.Connector _connect;
	private readonly Uri _url;
	private SocketLink? _socket;
	private bool _closing;

	public LiveSession(string apiKey, string language, Action<Action> post, SocketLink.Connector? connect = null, string url = Url)
	{
		_apiKey = apiKey;
		Language = language;
		_post = post;
		_connect = connect ?? SocketLink.Default;
		_url = new Uri(url);
	}

	/// <summary>The language it translates into (OpenAI's code).</summary>
	public string Language { get; }

	/// <summary>Called on the meeting's thread.</summary>
	public Action<LiveEvent>? OnEvent { get; set; }

	public bool IsOpen { get; private set; }

	public void Open()
	{
		if (_socket != null) return;
		_closing = false;
		IsOpen = true;
		var socket = new SocketLink(_post);
		_socket = socket;
		socket.OnText = text => Message(socket, text);
		socket.OnEnded = (status, message) => Ended(socket, status, message);
		socket.Open(_url, _apiKey, _connect);
		socket.SendText(LiveEvent.LanguageMessage(Language));
	}

	/// <summary>24 kHz mono PCM16, about 100 ms at a time.</summary>
	public void Send(byte[] pcm) => _socket?.SendText(LiveEvent.AppendMessage(pcm));

	/// <summary>Asks for what is still on its way, then ends the session.</summary>
	public void Close()
	{
		SocketLink? socket = _socket;
		if (socket == null) return;
		_closing = true;
		IsOpen = false;
		socket.SendText(LiveEvent.CloseMessage);
		socket.Close(TimeSpan.FromSeconds(3));
		_socket = null;
	}

	private void Message(SocketLink socket, string text)
	{
		if (socket != _socket && !_closing) return;
		if (LiveEvent.Parse(text) is { } e) OnEvent?.Invoke(e);
	}

	private void Ended(SocketLink socket, int? status, string message)
	{
		if (socket != _socket && !_closing) return;
		bool wasClosing = _closing;
		if (socket == _socket) _socket = null;
		IsOpen = false;
		if (!wasClosing)
		{
			// Refused at the start: a wrong key, or one without live translation.
			OnEvent?.Invoke(status switch
			{
				401 => new LiveEvent.Failed("invalid_api_key", ""),
				403 or 404 => new LiveEvent.Failed("model_not_available", ""),
				_ => new LiveEvent.Failed("network", message),
			});
		}
		OnEvent?.Invoke(new LiveEvent.Closed());
	}
}

/// <summary>
/// Dịch liền is paid by the minute of sound sent, so a quiet room is not sent: sound goes to a session
/// while someone speaks, with the half second before (the first syllable) and the three seconds after
/// (so it finishes the sentence), and nothing while nobody speaks.
/// </summary>
public sealed class LiveGate
{
	/// <summary>In samples (24 kHz PCM16): half a second, and three.</summary>
	public const int Preroll = Pcm.Rate / 2;
	public const int Hold = Pcm.Rate * 3;

	private readonly List<byte[]> _buffered = new();
	private int _left;

	/// <summary>The sound just heard (any length), and whether someone is speaking in it; returns what to send now.</summary>
	public List<byte[]> Feed(byte[] chunk, bool speech)
	{
		if (speech)
		{
			_left = Hold;
			var output = new List<byte[]>(_buffered) { chunk };
			_buffered.Clear();
			return output;
		}
		if (_left > 0)
		{
			_left -= chunk.Length / 2;
			return new List<byte[]> { chunk };
		}
		_buffered.Add(chunk);
		// The last piece, and those before it that fit in the half second.
		int kept = _buffered[^1].Length / 2;
		int first = _buffered.Count - 1;
		while (first > 0 && kept + _buffered[first - 1].Length / 2 <= Preroll)
		{
			first -= 1;
			kept += _buffered[first].Length / 2;
		}
		_buffered.RemoveRange(0, first);
		return new List<byte[]>();
	}

	public void Reset()
	{
		_buffered.Clear();
		_left = 0;
	}
}

/// <summary>
/// Dịch liền's captions, cut into sentences. OpenAI's live translation sends what it heard and its
/// translation as two streams of pieces, saying neither where a sentence ends nor which sentence a piece
/// of translation belongs to; and a room that talks on never goes quiet for long, so one caption ran on
/// for minutes, several people in it. A caption is cut after a full stop once it is a few seconds long
/// (after a comma once it is long, anywhere once it is very long), and the translation still coming for
/// it goes to it (`Awaiting`) until it has as many sentence ends as what was said, or none has come for a while.
/// </summary>
public sealed class LiveCaptions
{
	public sealed record Caption(int Number, string Text, string Translation, double Started);

	/// <summary>Nothing heard this long: the caption ends; after a full stop, sooner.</summary>
	public const double Quiet = 2.5;
	public const double QuietAfterFullStop = 0.8;
	/// <summary>A caption is cut after a full stop once it is this long; after a comma, and anywhere.</summary>
	public const double Shortest = 3.0;
	public const double Long = 10.0;
	public const double Longest = 20.0;
	/// <summary>No piece of its translation this long: an ended caption's translation is done.</summary>
	public const double TranslationQuiet = 3.0;

	private const string SentenceEnds = ".?!。？！…";

	/// <summary>Sentence ends in `text` ("..." is one).</summary>
	public static int Ends(string text)
	{
		int count = 0;
		bool previous = false;
		foreach (char character in text)
		{
			bool end = SentenceEnds.Contains(character);
			if (end && !previous) count += 1;
			previous = end;
		}
		return count;
	}

	/// <summary>Its translation has as many sentence ends as what was said.</summary>
	public static bool IsComplete(Caption caption)
	{
		int said = Ends(caption.Text);
		return said > 0 && Ends(caption.Translation) >= said;
	}

	private readonly List<Caption> _waiting = new();
	private readonly List<Caption> _released = new();
	private readonly Dictionary<int, double> _lastPiece = new();
	private double _last;
	private int _nextNumber = 1;

	/// <summary>The caption being heard.</summary>
	public Caption? Current { get; private set; }

	/// <summary>Ended captions whose translation may still be coming, oldest first.</summary>
	public IReadOnlyList<Caption> Awaiting => _waiting;

	/// <summary>More of what was said; returns the caption it ended, if any.</summary>
	public Caption? Heard(string delta, double now)
	{
		Caption? ended = null;
		if (Current is { } caption && Cuts(caption, delta, now)) ended = FinishCurrent(now);
		Begin(now);
		Current = Current! with { Text = Current.Text + delta };
		_last = now;
		return ended;
	}

	/// <summary>More of the translation; returns the number of the caption it went to.</summary>
	public int Translated(string delta, double now)
	{
		while (_waiting.Count > 0)
		{
			Caption first = _waiting[0];
			if (IsComplete(first) || now - (_lastPiece.TryGetValue(first.Number, out double at) ? at : now) > TranslationQuiet)
			{
				Release(first.Number);
				continue;
			}
			_waiting[0] = first with { Translation = first.Translation + delta };
			_lastPiece[first.Number] = now;
			return first.Number;
		}
		Begin(now);
		Current = Current! with { Translation = Current.Translation + delta };
		_last = now;
		return Current.Number;
	}

	/// <summary>Time passing: the caption being heard ends after a quiet moment; returns it.</summary>
	public Caption? Tick(double now)
	{
		foreach (Caption caption in _waiting.ToList())
		{
			if (now - (_lastPiece.TryGetValue(caption.Number, out double at) ? at : now) > TranslationQuiet) Release(caption.Number);
		}
		if (Current is not { } current) return null;
		string text = current.Text.Trim();
		bool ended = text.Length > 0 && SentenceEnds.Contains(text[^1]);
		if (now - _last < (ended ? QuietAfterFullStop : Quiet)) return null;
		return FinishCurrent(now);
	}

	/// <summary>Listening stops, or the session is gone: everything ends as it is; returns the caption heard.</summary>
	public Caption? FinishAll(double now)
	{
		Caption? ended = Current == null ? null : FinishCurrent(now);
		while (_waiting.Count > 0) Release(_waiting[0].Number);
		return ended;
	}

	/// <summary>Captions whose translation is in (or stopped coming), since this was last asked.</summary>
	public List<Caption> TakeReleased()
	{
		var taken = _released.ToList();
		_released.Clear();
		return taken;
	}

	private void Begin(double now)
	{
		if (Current != null) return;
		Current = new Caption(_nextNumber, "", "", now);
		_nextNumber += 1;
	}

	private Caption? FinishCurrent(double now)
	{
		Caption? caption = Current;
		if (caption == null) return null;
		Current = null;
		if (caption.Text.Any(char.IsLetterOrDigit) && !IsComplete(caption))
		{
			_waiting.Add(caption);
			_lastPiece[caption.Number] = now;
			while (_waiting.Count > 2) Release(_waiting[0].Number);
		}
		else
		{
			_released.Add(caption);
		}
		return caption;
	}

	private void Release(int number)
	{
		int index = _waiting.FindIndex(caption => caption.Number == number);
		if (index < 0) return;
		_released.Add(_waiting[index]);
		_waiting.RemoveAt(index);
		_lastPiece.Remove(number);
	}

	/// <summary>A piece of speech after the caption's end of sentence (or clause, or anything, as it grows).</summary>
	private static bool Cuts(Caption caption, string delta, double now)
	{
		if (!delta.Any(char.IsLetterOrDigit)) return false;
		string text = caption.Text.Trim();
		if (text.Length == 0) return false;
		char end = text[^1];
		double age = now - caption.Started;
		if (SentenceEnds.Contains(end)) return age >= Shortest;
		if (",，、;；:：".Contains(end)) return age >= Long;
		return age >= Longest;
	}
}
