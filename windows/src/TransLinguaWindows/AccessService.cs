using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace TransLinguaWindows;

// The owner's approval (server/MSTransAccess.gs), as on the phones (Access.kt). With its address built in at build
// time (MSTRANS_ACCESS_URL), MSTrans works on this PC only once the owner has approved it, and stops when he takes it
// back. Without one, nothing is asked: the app works as before.
//
// The PC asks with a name and an email; a 6-digit code sent to that email proves it is the asker's own; then the
// owner approves or refuses. The answer is asked for again when MSTrans opens and every half hour: approved, MSTrans
// works on for the days the owner set without asking (no network); revoked, refused or removed from the Sheet, it
// stops at once and the key the owner handed out is wiped.
//
// The PC is known by a random id and a secret made here, never shown: the server keeps only the secret's hash. The
// secret and the owner's key are encrypted by Windows for this Windows account (SecretProtector), in access.json.
public sealed class AccessService
{
	public enum State
	{
		None,
		Verify,
		Pending,
		Approved,
		Rejected,
		Revoked
	}

	// What the server answered: the PC's state, or why there is no answer.
	public sealed record Answer(State? Ok, string? Failed)
	{
		public static Answer Success(State state) => new Answer(state, null);

		public static Answer Error(string message) => new Answer(null, message);
	}

	private sealed class Data
	{
		public string Device { get; set; } = "";

		public string ProtectedSecret { get; set; } = "";

		public string State { get; set; } = "none";

		public string Name { get; set; } = "";

		public string Email { get; set; } = "";

		// Unix milliseconds: until when an approval holds without asking again, and when the server last answered.
		public long Until { get; set; }

		public long Checked { get; set; }

		public string ProtectedOwnerOpenAiKey { get; set; } = "";

		public string ProtectedOwnerSonioxKey { get; set; } = "";

		public string ProtectedOwnerGoogleKey { get; set; } = "";
	}

	private const long DayMs = 24L * 60 * 60 * 1000;

	private const long ClockSlackMs = 10L * 60 * 1000;

	private static readonly Lazy<AccessService> SharedInstance = new Lazy<AccessService>(() => new AccessService(Path.Combine(AppDataPaths.RootDirectory, "access.json"), BuiltInUrl));

	private static readonly HttpClient DefaultClient = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(25.0)
	};

	private readonly object _lock = new object();

	private readonly string _path;

	private readonly Func<long> _clock;

	private readonly HttpClient _client;

	private readonly Func<string, string> _protect;

	private readonly Func<string, string> _unprotect;

	private Data _data;

	public static AccessService Shared => SharedInstance.Value;

	public string Url { get; }

	public AccessService(string path, string url, Func<long>? clock = null, HttpClient? client = null, Func<string, string>? protect = null, Func<string, string>? unprotect = null)
	{
		_path = path;
		Url = url ?? "";
		_clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
		_client = client ?? DefaultClient;
		_protect = protect ?? SecretProtector.Protect;
		_unprotect = unprotect ?? SecretProtector.Unprotect;
		_data = Load(path);
	}

	// The address built in (MSBuild: MSTRANS_ACCESS_URL), only an Apps Script web app's. A test run may point at a
	// local fake server instead.
	public static string BuiltInUrl
	{
		get
		{
			if (AppDataPaths.IsTestMode)
			{
				string? test = Environment.GetEnvironmentVariable("MSTRANS_TEST_ACCESS_URL");
				if (!string.IsNullOrWhiteSpace(test) && test.StartsWith("http://127.0.0.1:", StringComparison.Ordinal))
				{
					return test.Trim();
				}
			}
			foreach (AssemblyMetadataAttribute attribute in typeof(AccessService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
			{
				if (attribute.Key == "MSTransAccessUrl")
				{
					return Accepted(attribute.Value);
				}
			}
			return "";
		}
	}

	public static string Accepted(string? url)
	{
		string value = (url ?? "").Trim();
		return value.StartsWith("https://script.google.com/", StringComparison.Ordinal) && !value.Any(char.IsWhiteSpace) ? value : "";
	}

	public bool Configured => Url.Length > 0;

	public State Current
	{
		get
		{
			lock (_lock)
			{
				return Parse(_data.State);
			}
		}
	}

	public string Name
	{
		get
		{
			lock (_lock)
			{
				return _data.Name;
			}
		}
	}

	public string Email
	{
		get
		{
			lock (_lock)
			{
				return _data.Email;
			}
		}
	}

	// MSTrans may be used: no access address built in, or approved and confirmed within its days. A clock set back
	// before the last answer does not stretch them (a few minutes are let through: a clock corrected by the network).
	public bool Active
	{
		get
		{
			if (!Configured)
			{
				return true;
			}
			lock (_lock)
			{
				long now = _clock();
				return Parse(_data.State) == State.Approved && now >= _data.Checked - ClockSlackMs && now < _data.Until;
			}
		}
	}

	// Approved, but not confirmed for too long (no network): one answer from the server is enough.
	public bool Expired => Configured && Current == State.Approved && !Active;

	// The last answer is older than maxAge (or there is none): time to ask again.
	public bool Due(TimeSpan maxAge)
	{
		if (!Configured)
		{
			return false;
		}
		lock (_lock)
		{
			long age = _clock() - _data.Checked;
			return age < 0 || age >= (long)maxAge.TotalMilliseconds;
		}
	}

	// The key the owner handed out with the approval; null when there is none or MSTrans may not be used.
	public string? OwnerOpenAiKey => OwnerKey(d => d.ProtectedOwnerOpenAiKey);

	// The owner's Soniox key (Hội thoại's cheapest live translation), handed out like the OpenAI one.
	public string? OwnerSonioxKey => OwnerKey(d => d.ProtectedOwnerSonioxKey);

	// The owner's Google Cloud key (Google voices in Hội thoại), handed out like the OpenAI one.
	public string? OwnerGoogleKey => OwnerKey(d => d.ProtectedOwnerGoogleKey);

	private string? OwnerKey(Func<Data, string> protectedKey)
	{
		if (!Configured || !Active)
		{
			return null;
		}
		string key;
		lock (_lock)
		{
			key = _unprotect(protectedKey(_data)).Trim();
		}
		return key.Length == 0 ? null : key;
	}

	// Asks for access: a code goes to email. Asked again, a new code goes.
	public async Task<Answer> RequestAsync(string name, string email, string platform, string app, CancellationToken token = default)
	{
		(string device, string secret) = Identity();
		JsonObject body = new JsonObject
		{
			["action"] = "request",
			["device"] = device,
			["secret"] = secret,
			["name"] = name.Trim(),
			["email"] = email.Trim(),
			["platform"] = platform,
			["app"] = app
		};
		Answer answer = await CallAsync(body, token);
		if (answer.Ok.HasValue)
		{
			Update(delegate(Data d)
			{
				d.Name = name.Trim();
				d.Email = email.Trim().ToLowerInvariant();
			});
		}
		return answer;
	}

	// The code from the email.
	public async Task<Answer> VerifyAsync(string code, CancellationToken token = default)
	{
		lock (_lock)
		{
			if (_data.Device.Length == 0)
			{
				return Answer.Success(State.None);
			}
		}
		(string device, string secret) = Identity();
		JsonObject body = new JsonObject
		{
			["action"] = "verify",
			["device"] = device,
			["secret"] = secret,
			["code"] = new string(code.Where(char.IsDigit).ToArray())
		};
		return await CallAsync(body, token);
	}

	// An invite code the owner made in the Sheet (MS-XXXX-XXXX): approved at once, under the name he gave.
	public async Task<Answer> RedeemAsync(string code, string platform, string app, CancellationToken token = default)
	{
		string read = InviteCode(code);
		if (read.Length == 0)
		{
			return Answer.Error(Message("bad_code"));
		}
		(string device, string secret) = Identity();
		JsonObject body = new JsonObject
		{
			["action"] = "redeem",
			["device"] = device,
			["secret"] = secret,
			["code"] = read,
			["platform"] = platform,
			["app"] = app
		};
		return await CallAsync(body, token);
	}

	private const string InviteLetters = "2-9A-HJ-NP-Z";

	private static readonly Regex InviteInText = new Regex(@"MS[\s-]*([" + InviteLetters + @"]{4})[\s-]*([" + InviteLetters + "]{4})(?![0-9A-Z])", RegexOptions.Compiled | RegexOptions.CultureInvariant);

	private static readonly Regex InviteLettersOnly = new Regex("^[" + InviteLetters + "]{8}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

	// The code in what was typed or pasted (a whole Zalo message too), as the server reads it: MS-XXXX-XXXX, or "".
	// Case, spaces and dashes do not matter, nor a missing "MS". No 0/O, no 1/I in a code.
	public static string InviteCode(string? text)
	{
		string upper = (text ?? "").ToUpperInvariant();
		Match found = InviteInText.Match(upper);
		string letters = found.Success ? found.Groups[1].Value + found.Groups[2].Value : new string(upper.Where(c => c is >= '0' and <= '9' or >= 'A' and <= 'Z').ToArray());
		if (!found.Success && letters.Length == 10 && letters.StartsWith("MS", StringComparison.Ordinal))
		{
			letters = letters.Substring(2);
		}
		return InviteLettersOnly.IsMatch(letters) ? "MS-" + letters.Substring(0, 4) + "-" + letters.Substring(4) : "";
	}

	// Asks whether this PC may still be used. Without an answer, what was known stays.
	public async Task<Answer> RefreshAsync(string app, CancellationToken token = default)
	{
		bool asked;
		lock (_lock)
		{
			asked = _data.Device.Length > 0;
		}
		if (!Configured || !asked)
		{
			return Answer.Success(Current);
		}
		(string device, string secret) = Identity();
		JsonObject body = new JsonObject
		{
			["action"] = "status",
			["device"] = device,
			["secret"] = secret,
			["app"] = app
		};
		return await CallAsync(body, token);
	}

	// Back to the start: a new request (another email), the approval and the owner's key gone.
	public void Reset()
	{
		Update(delegate(Data d)
		{
			Apply(d, State.None, null);
			d.Until = 0;
		});
	}

	public static string Platform()
	{
		return "Windows " + Environment.OSVersion.Version.Build + " · " + Environment.MachineName;
	}

	public static string AppName()
	{
		return "Windows " + AppIdentity.DisplayVersion;
	}

	public static string Message(string error, int? left = null, int? devices = null)
	{
		return error switch
		{
			"bad_code" => "Mã mời có dạng MS-7K3P-Q9XD. Kiểm tra lại.",
			"unknown_code" => "Mã mời không đúng, hoặc chủ app đã huỷ. Kiểm tra lại từng chữ.",
			"invite_expired" => "Mã mời đã quá hạn. Nhờ chủ app tạo mã mới.",
			"invite_used_up" => devices.HasValue ? $"Mã này đã dùng đủ {devices.Value} máy. Nhờ chủ app tạo mã mới." : "Mã này đã dùng đủ số máy. Nhờ chủ app tạo mã mới.",
			"too_many_codes" => "Nhập sai mã quá nhiều lần. Thử lại sau một giờ.",
			"no_invites" => "Máy chủ của chủ app chưa nhận mã mời. Nhờ chủ app cập nhật, hoặc bấm Xin quyền bằng email.",
			"bad_email" => "Email chưa đúng. Kiểm tra lại.",
			"bad_name" => "Nhập tên của bạn.",
			"too_many" => "Đã xin quá nhiều lần. Thử lại sau một giờ.",
			"busy" => "Hôm nay máy chủ đã gửi quá nhiều email. Thử lại ngày mai.",
			"wrong_code" => (left.HasValue && left.Value > 0) ? $"Mã chưa đúng. Còn {left.Value} lần nhập." : "Mã chưa đúng.",
			"too_many_tries" => "Nhập sai mã quá nhiều lần. Bấm Gửi lại mã.",
			"code_expired" => "Mã đã hết hạn. Bấm Gửi lại mã.",
			"not_yours" => "Máy này cần xin quyền lại từ đầu.",
			"bad_request" => "App gửi yêu cầu chưa đúng. Cập nhật MSTrans rồi thử lại.",
			_ => "Máy chủ cấp quyền đang lỗi. Thử lại sau."
		};
	}

	public static readonly Regex EmailPattern = new Regex("^[^\\s@]+@[^\\s@]+\\.[^\\s@]+$", RegexOptions.Compiled);

	private (string Device, string Secret) Identity()
	{
		lock (_lock)
		{
			string secret = _unprotect(_data.ProtectedSecret);
			if (_data.Device.Length > 0 && secret.Length > 0)
			{
				return (_data.Device, secret);
			}
			// A secret Windows cannot open (another Windows account) cannot pass for this PC: a new identity.
			byte[] bytes = RandomNumberGenerator.GetBytes(32);
			secret = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
			_data.Device = Guid.NewGuid().ToString();
			_data.ProtectedSecret = _protect(secret);
			Save();
			return (_data.Device, secret);
		}
	}

	private async Task<Answer> CallAsync(JsonObject body, CancellationToken token)
	{
		if (!Configured)
		{
			return Answer.Error("Bản MSTrans này chưa có máy chủ cấp quyền.");
		}
		int status;
		string text;
		try
		{
			// Apps Script answers a POST by sending the app to the answer's address (a redirect, followed).
			using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, Url)
			{
				Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
			};
			using HttpResponseMessage response = await _client.SendAsync(request, token);
			status = (int)response.StatusCode;
			text = await response.Content.ReadAsStringAsync(token);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception error) when (error is HttpRequestException || error is TaskCanceledException || error is IOException)
		{
			DiagnosticLog.Warn("access.call", "failed=" + error.GetType().Name);
			return Answer.Error("Không kết nối được máy chủ cấp quyền. Kiểm tra mạng rồi thử lại.");
		}
		JsonObject? json = null;
		try
		{
			json = JsonNode.Parse(text) as JsonObject;
		}
		catch (JsonException)
		{
		}
		if (status != 200 || json == null)
		{
			DiagnosticLog.Warn("access.call", $"status={status} json={json != null}");
			// A sign-in page instead of the answer: the web app is not open to anyone.
			return Answer.Error((status == 200 || status == 401 || status == 403) ? "Máy chủ cấp quyền chưa mở cho mọi người dùng. Báo chủ app kiểm tra." : $"Máy chủ cấp quyền đang lỗi ({status}). Thử lại sau.");
		}
		if (!Bool(json["ok"]))
		{
			string error = Str(json["error"]);
			if (error == "not_yours")
			{
				// Another PC's id (a copy of this one's data): this one asks anew under its own.
				Update(delegate(Data d)
				{
					d.Device = "";
					d.ProtectedSecret = "";
					Apply(d, State.None, null);
					d.Until = 0;
				});
			}
			// A server from before invite codes knows no "redeem".
			if (error == "bad_request" && Str(body["action"]) == "redeem")
			{
				error = "no_invites";
			}
			int? left = (json["left"] is JsonValue value && value.TryGetValue(out int number)) ? number : null;
			int? devices = (json["devices"] is JsonValue many && many.TryGetValue(out int count)) ? count : null;
			DiagnosticLog.Info("access.answer", "error=" + error);
			return Answer.Error(Message(error, left, devices));
		}
		State state = Parse(Str(json["status"]));
		Update(delegate(Data d)
		{
			Apply(d, state, json);
		});
		DiagnosticLog.Info("access.answer", "status=" + Wire(state));
		return Answer.Success(state);
	}

	private void Apply(Data d, State state, JsonObject? json)
	{
		d.State = Wire(state);
		if (json != null)
		{
			string name = Str(json["name"]);
			if (name.Length > 0)
			{
				d.Name = name;
			}
			string email = Str(json["email"]);
			if (email.Length > 0)
			{
				d.Email = email;
			}
			d.Checked = _clock();
		}
		if (state == State.Approved && json != null)
		{
			int days = (json["leaseDays"] is JsonValue value && value.TryGetValue(out int number)) ? number : 3;
			d.Until = d.Checked + Math.Clamp(days, 1, 30) * DayMs;
			JsonObject? keys = json["keys"] as JsonObject;
			string Protected(string name)
			{
				string key = (keys != null) ? Str(keys[name]).Trim() : "";
				return (key.Length == 0) ? "" : _protect(key);
			}
			d.ProtectedOwnerOpenAiKey = Protected("openai");
			d.ProtectedOwnerSonioxKey = Protected("soniox");
			d.ProtectedOwnerGoogleKey = Protected("google");
		}
		else if (state != State.Approved)
		{
			d.Until = 0;
			d.ProtectedOwnerOpenAiKey = "";
			d.ProtectedOwnerSonioxKey = "";
			d.ProtectedOwnerGoogleKey = "";
		}
	}

	private void Update(Action<Data> change)
	{
		lock (_lock)
		{
			change(_data);
			Save();
		}
	}

	private void Save()
	{
		try
		{
			string? directory = Path.GetDirectoryName(_path);
			if (!string.IsNullOrEmpty(directory))
			{
				Directory.CreateDirectory(directory);
			}
			string temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
			File.WriteAllText(temp, JsonSerializer.Serialize(_data));
			File.Move(temp, _path, overwrite: true);
		}
		catch (Exception error)
		{
			DiagnosticLog.Error("access.save", error);
		}
	}

	private static Data Load(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				return JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) ?? new Data();
			}
		}
		catch (Exception error)
		{
			DiagnosticLog.Error("access.load", error);
		}
		return new Data();
	}

	private static State Parse(string wire)
	{
		return wire switch
		{
			"verify" => State.Verify,
			"pending" => State.Pending,
			"approved" => State.Approved,
			"rejected" => State.Rejected,
			"revoked" => State.Revoked,
			_ => State.None
		};
	}

	private static string Wire(State state)
	{
		return state.ToString().ToLowerInvariant();
	}

	private static string Str(JsonNode? node)
	{
		return (node is JsonValue value && value.TryGetValue(out string? text)) ? (text ?? "") : "";
	}

	private static bool Bool(JsonNode? node)
	{
		return node is JsonValue value && value.TryGetValue(out bool flag) && flag;
	}
}
