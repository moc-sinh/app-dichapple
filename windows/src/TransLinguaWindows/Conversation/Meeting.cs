using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

/// <summary>Tokens OpenAI counted for one request.</summary>
public sealed record TokenUsage(int Input, int CachedInput, int Output)
{
	public static TokenUsage? From(JsonNode? usage)
	{
		if (usage is not JsonObject o) return null;
		int Read(JsonNode? n) => n is JsonValue v && v.TryGetValue(out int i) ? i : 0;
		return new TokenUsage(Read(o["input_tokens"]), Read(o["input_tokens_details"]?["cached_tokens"]), Read(o["output_tokens"]));
	}
}

/// <summary>One meeting or conversation of Hội thoại, as it is kept on the computer.</summary>
public sealed class Meeting
{
	public sealed record Line(
		long At,
		/// <summary>Said by the user (with the Tôi nói button).</summary>
		bool Mine,
		string Language,
		string Text,
		string Translation,
		string Target,
		/// <summary>Who said it, as Soniox tells the room's speakers apart ("1", "2"…).</summary>
		string? Speaker = null)
	{
		/// <summary>"Tôi", or who spoke which language ("Người 2 · 中文").</summary>
		public string Who
		{
			get
			{
				if (Mine) return "Tôi";
				string language = ConversationLanguage.DisplayName(Language);
				return string.IsNullOrEmpty(Speaker) ? language : $"Người {Speaker} · {language}";
			}
		}
	}

	public string Id { get; init; } = Guid.NewGuid().ToString();

	/// <summary>Milliseconds since 1970, as on the phones.</summary>
	public long Started { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

	public List<Line> Lines { get; init; } = new List<Line>();

	public string? Summary { get; set; }

	/// <summary>What it cost with OpenAI and Soniox, estimated.</summary>
	public CostMeter? Cost { get; set; }

	/// <summary>What it was about, as the user wrote it; null when not told.</summary>
	public string? Topic { get; set; }

	/// <summary>
	/// The names the user gave the people Soniox told apart, by their number ("2": "Anh Vương"). Two numbers with
	/// one name are one person (heard again after a pause under a new number).
	/// </summary>
	public Dictionary<string, string>? SpeakerNames { get; set; }

	/// <summary>The name given to a speaker's number, or null.</summary>
	public string? NameOf(string? speaker) =>
		!string.IsNullOrEmpty(speaker) && SpeakerNames != null && SpeakerNames.TryGetValue(speaker, out string? name) && name.Length > 0 ? name : null;

	/// <summary>"Tôi", or who spoke which language ("Anh Vương · 中文", "Người 2 · 中文").</summary>
	public string Who(Line line) =>
		!line.Mine && NameOf(line.Speaker) is string name ? $"{name} · {ConversationLanguage.DisplayName(line.Language)}" : line.Who;

	/// <summary>A name as it is kept: one line, no characters that would break the tags GPT is given, short.</summary>
	public static string CleanName(string? name)
	{
		var plain = new StringBuilder();
		foreach (Rune rune in (name ?? "").EnumerateRunes())
		{
			int value = rune.Value;
			bool newline = value is >= 0x0A and <= 0x0D or 0x85 or 0x2028 or 0x2029;
			bool barred = rune.IsBmp && "<>\"&:→".Contains((char)value);
			if (!newline && !barred) plain.Append(rune.ToString());
		}
		string trimmed = plain.ToString().Trim();
		var info = new StringInfo(trimmed);
		return info.LengthInTextElements <= 24 ? trimmed : info.SubstringByTextElements(0, 24);
	}

	public long Ended => Lines.Count > 0 ? Lines[^1].At : Started;

	public static DateTime Local(long millis) => DateTimeOffset.FromUnixTimeMilliseconds(millis).LocalDateTime;

	public string Title => Local(Started).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

	/// <summary>"32 phút", "1 giờ 5 phút".</summary>
	public string Length
	{
		get
		{
			int minutes = Math.Max(1, (int)((Ended - Started) / 60_000));
			return minutes < 60 ? $"{minutes} phút" : $"{minutes / 60} giờ {minutes % 60} phút";
		}
	}

	/// <summary>The minutes as text: each sentence, who spoke which language, and its translation.</summary>
	public string Transcript
	{
		get
		{
			var text = new StringBuilder($"Cuộc họp {Title} ({Length})\n");
			if (!string.IsNullOrEmpty(Topic)) text.Append($"Chủ đề: {Topic}\n");
			foreach (Line line in Lines)
			{
				text.Append($"\n[{Local(line.At).ToString("HH:mm:ss", CultureInfo.InvariantCulture)}] {Who(line)}: {line.Text}\n");
				if (line.Translation.Length > 0) text.Append($"  → {line.Translation}\n");
			}
			if (!string.IsNullOrEmpty(Summary)) text.Append($"\nTÓM TẮT\n{Summary}\n");
			return text.ToString();
		}
	}

	/// <summary>"Biên bản 05/12/2026 14.30.txt": a name Windows accepts.</summary>
	public string FileName
	{
		get
		{
			string title = Title.Replace('/', '-').Replace(':', '.');
			return $"Biên bản {title}.txt";
		}
	}

	public Meeting CopyDeep() => new Meeting
	{
		Id = Id,
		Started = Started,
		Lines = new List<Line>(Lines),
		Summary = Summary,
		Cost = Cost == null ? null : new CostMeter(Cost.Dollars),
		Topic = Topic,
		SpeakerNames = SpeakerNames == null ? null : new Dictionary<string, string>(SpeakerNames, StringComparer.Ordinal),
	};

	public JsonObject ToJson()
	{
		var lines = new JsonArray();
		foreach (Line l in Lines)
		{
			var o = new JsonObject
			{
				["at"] = l.At,
				["mine"] = l.Mine,
				["language"] = l.Language,
				["text"] = l.Text,
				["translation"] = l.Translation,
				["target"] = l.Target,
			};
			if (l.Speaker != null) o["speaker"] = l.Speaker;
			lines.Add(o);
		}
		var json = new JsonObject
		{
			["id"] = Id,
			["started"] = Started,
			["lines"] = lines,
			["summary"] = Summary,
			["cost"] = Cost == null ? null : JsonValue.Create(Cost.Dollars),
		};
		if (Topic != null) json["topic"] = Topic;
		if (SpeakerNames is { Count: > 0 })
		{
			var names = new JsonObject();
			foreach (KeyValuePair<string, string> pair in SpeakerNames.OrderBy(pair => pair.Key, StringComparer.Ordinal)) names[pair.Key] = pair.Value;
			json["speakerNames"] = names;
		}
		return json;
	}

	public static Meeting? FromJson(JsonObject o)
	{
		static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) ? s : null;
		static long? Long(JsonNode? n) => n is JsonValue v && v.TryGetValue(out long l) ? l : (n is JsonValue w && w.TryGetValue(out double d) ? (long)d : null);
		string? id = Str(o["id"]);
		long? started = Long(o["started"]);
		if (!ValidId(id) || started == null) return null;
		var lines = new List<Line>();
		if (o["lines"] is JsonArray array)
		{
			foreach (JsonNode? element in array)
			{
				if (element is not JsonObject l) continue;
				long? at = Long(l["at"]);
				if (at == null) continue;
				bool mine = l["mine"] is JsonValue m && m.TryGetValue(out bool b) && b;
				lines.Add(new Line(at.Value, mine, Str(l["language"]) ?? "", Str(l["text"]) ?? "", Str(l["translation"]) ?? "", Str(l["target"]) ?? "", Str(l["speaker"])));
			}
		}
		double? cost = o["cost"] is JsonValue c && c.TryGetValue(out double dollars) ? dollars : null;
		// A saved file can be edited: a name is kept only for a number, and only as CleanName leaves it.
		Dictionary<string, string>? names = null;
		if (o["speakerNames"] is JsonObject given)
		{
			foreach (KeyValuePair<string, JsonNode?> pair in given)
			{
				string name = CleanName(Str(pair.Value));
				if (name.Length == 0 || pair.Key.Length == 0 || pair.Key.Length > 4 || !pair.Key.All(char.IsAsciiDigit)) continue;
				(names ??= new Dictionary<string, string>(StringComparer.Ordinal))[pair.Key] = name;
			}
		}
		return new Meeting
		{
			Id = id,
			Started = started.Value,
			Lines = lines,
			Summary = Str(o["summary"]),
			Cost = cost == null ? null : new CostMeter(cost.Value),
			Topic = Str(o["topic"]),
			SpeakerNames = names,
		};
	}

	// Saved files can be edited or copied in from another computer. An id is a file name,
	// never a path supplied by the contents of that file.
	internal static bool ValidId(string? id) => !string.IsNullOrWhiteSpace(id) &&
		id != "." && id != ".." && id.Length <= 100 &&
		id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_');
}

/// <summary>
/// Meetings are files in MSTrans's own folder, one JSON file each, written as the meeting goes so
/// nothing is lost when the app is closed.
/// </summary>
public sealed class MeetingStore
{
	private readonly string _folder;
	private readonly object _gate = new object();
	private Task _tail = Task.CompletedTask;
	public event Action? StorageFailed;
	public string? LastError { get; private set; }

	public MeetingStore(string folder)
	{
		_folder = folder;
	}

	public static string DefaultFolder => Path.Combine(AppDataPaths.RootDirectory, "Meetings");

	private void Enqueue(Action work)
	{
		lock (_gate)
		{
			_tail = _tail.ContinueWith(_ =>
			{
				try { work(); } catch (Exception error) when (error is IOException or UnauthorizedAccessException)
				{
					ReportStorageFailure();
				}
			}, TaskScheduler.Default);
		}
	}

	private void ReportStorageFailure()
	{
		LastError = "Không lưu hoặc cập nhật được biên bản trên máy. Hãy chép hoặc xuất tệp để giữ nội dung, rồi kiểm tra dung lượng và quyền ghi thư mục.";
		// UI observers cannot prevent later queued disk operations from completing.
		if (StorageFailed is { } observers)
			foreach (Action observer in observers.GetInvocationList())
				try { observer(); } catch { }
	}

	/// <summary>Written off the UI thread, in order.</summary>
	public void Save(Meeting meeting)
	{
		if (!Meeting.ValidId(meeting.Id)) throw new ArgumentException("Mã biên bản không hợp lệ.", nameof(meeting));
		if (meeting.Lines.Count == 0) return;
		string snapshot = meeting.CopyDeep().ToJson().ToJsonString();
		string id = meeting.Id;
		Enqueue(() =>
		{
			Directory.CreateDirectory(_folder);
			string file = Path.Combine(_folder, id + ".json");
			string temp = Path.Combine(_folder, id + ".json.tmp");
			File.WriteAllText(temp, snapshot, new UTF8Encoding(false));
			File.Move(temp, file, overwrite: true);
		});
	}

	/// <summary>Waits for what is being written.</summary>
	public void Flush()
	{
		Task tail;
		lock (_gate) tail = _tail;
		tail.Wait();
	}

	/// <summary>Newest first.</summary>
	public List<Meeting> All()
	{
		Flush();
		if (!Directory.Exists(_folder)) return new List<Meeting>();
		var meetings = new List<Meeting>();
		string[] files;
		try { files = Directory.GetFiles(_folder, "*.json"); }
		catch (Exception error) when (error is IOException or UnauthorizedAccessException)
		{
			ReportStorageFailure();
			return meetings;
		}
		foreach (string file in files)
		{
			try
			{
				if (JsonNode.Parse(File.ReadAllText(file)) is JsonObject o && Meeting.FromJson(o) is Meeting m) meetings.Add(m);
			}
			catch
			{
			}
		}
		return meetings.OrderByDescending(m => m.Started).ToList();
	}

	public void Delete(Meeting meeting)
	{
		if (!Meeting.ValidId(meeting.Id)) throw new ArgumentException("Mã biên bản không hợp lệ.", nameof(meeting));
		string id = meeting.Id;
		Enqueue(() => File.Delete(Path.Combine(_folder, id + ".json")));
	}
}

/// <summary>
/// What Hội thoại spends with OpenAI and Soniox, estimated from what was sent and what OpenAI
/// reports (their prices of October 2026, in US dollars). Windows' own voice costs nothing.
/// </summary>
public sealed class CostMeter
{
	/// <summary>gpt-transcribe, per minute of sound sent (only speech is sent, not the pauses).</summary>
	public const double TranscribePerMinute = 0.0045;
	/// <summary>gpt-4o-mini-tts, per minute of voice made.</summary>
	public const double VoicePerMinute = 0.015;
	/// <summary>gpt-realtime-translate, per minute of sound sent to one session.</summary>
	public const double LivePerMinute = 0.034;
	/// <summary>Soniox's live recognition with translation, per minute of sound sent.</summary>
	public const double SonioxPerMinute = 0.003;

	private readonly object _gate = new object();
	private double _dollars;

	public CostMeter(double dollars = 0.0)
	{
		_dollars = dollars;
	}

	public double Dollars
	{
		get { lock (_gate) return _dollars; }
	}

	private void Add(double value)
	{
		lock (_gate) _dollars += value;
	}

	public void Transcribed(double seconds) => Add(Math.Max(0.0, seconds) / 60 * TranscribePerMinute);

	public void Voiced(double seconds) => Add(Math.Max(0.0, seconds) / 60 * VoicePerMinute);

	/// <summary>Sound sent to a live session: OpenAI's, or Soniox's.</summary>
	public void Streamed(double seconds, bool soniox = false) => Add(Math.Max(0.0, seconds) / 60 * (soniox ? SonioxPerMinute : LivePerMinute));

	/// <summary>US dollars per million tokens: input, input read from OpenAI's cache, output.</summary>
	public static (double Input, double Cached, double Output) Price(string model) =>
		model == AppSettings.LunaModel ? (0.1, 0.01, 0.5) : (2.0, 0.1, 10.0);

	/// <summary>A translation or a summary, by the tokens OpenAI counted.</summary>
	public void Used(TokenUsage? usage, string model)
	{
		if (usage == null) return;
		var (input, cached, output) = Price(model);
		int fresh = Math.Max(0, usage.Input - usage.CachedInput);
		Add((fresh * input + usage.CachedInput * cached + usage.Output * output) / 1_000_000);
	}

	/// <summary>
	/// Per hour of people speaking, for the choices made: about 12 sentences a minute, each about 750
	/// tokens in and 60 out (160 with Sol's reasoning). Soniox is paid by the hour of meeting.
	/// </summary>
	public static double PerHour(bool live, bool soniox, string model, bool readAloud, bool openAIVoice, bool translatesAgain = false)
	{
		var (input, _, output) = Price(model);
		double sentence = (750 * input + (model == AppSettings.LunaModel ? 60 : 160) * output) / 1_000_000;
		double again = translatesAgain ? 720 * sentence : 0.0;
		var (lunaInput, _, lunaOutput) = Price(AppSettings.LunaModel);
		double ahead = translatesAgain ? 720 * (750 * lunaInput + 60 * lunaOutput) / 1_000_000 : 0.0;
		if (soniox) return 60 * SonioxPerMinute + again + ahead + (readAloud && openAIVoice ? 60 * VoicePerMinute : 0.0);
		if (live) return 60 * LivePerMinute + again;
		double hour = 60 * TranscribePerMinute + 720 * sentence;
		if (readAloud && openAIVoice) hour += 60 * VoicePerMinute;
		return hour;
	}

	/// <summary>"khoảng 0,03 USD", "dưới 0,01 USD".</summary>
	public static string Text(double dollars)
	{
		if (dollars < 0.01) return "dưới 0,01 USD";
		string rounded = dollars < 1 ? dollars.ToString("0.00", CultureInfo.InvariantCulture) : dollars.ToString("0.0", CultureInfo.InvariantCulture);
		return "khoảng " + rounded.Replace(".", ",") + " USD";
	}
}
