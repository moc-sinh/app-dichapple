using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using TransLinguaWindows;

// 1.12.0 core checks, run on any OS (dotnet run): the phones' translation rules, the streamed answer that returns
// with its translation before its meaning check, the owner's key, the owner's approval (AccessService) against a
// fake server, "Tự động theo đối tác" and the settings. No real OpenAI or Apps Script request is made.

// An answer that stops after its first part until the test lets it go on (or breaks it there).
sealed class GatedStream : Stream
{
	private readonly byte[] _first;
	private readonly byte[] _rest;
	private readonly Task<bool> _gate;
	private int _position;
	private bool _opened;

	public GatedStream(string first, string rest, Task<bool> gate)
	{
		_first = Encoding.UTF8.GetBytes(first);
		_rest = Encoding.UTF8.GetBytes(rest);
		_gate = gate;
	}

	public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
	{
		if (!_opened && _position >= _first.Length)
		{
			bool go = await _gate.WaitAsync(token);
			if (!go)
			{
				throw new IOException("connection dropped");
			}
			_opened = true;
			_position = 0;
		}
		byte[] source = _opened ? _rest : _first;
		int count = Math.Min(buffer.Length, source.Length - _position);
		source.AsMemory(_position, count).CopyTo(buffer);
		_position += count;
		return count;
	}

	public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) => ReadAsync(buffer.AsMemory(offset, count), token).AsTask();
	public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();
	public override bool CanRead => true;
	public override bool CanSeek => false;
	public override bool CanWrite => false;
	public override long Length => throw new NotSupportedException();
	public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
	public override void Flush() { }
	public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
	public override void SetLength(long value) => throw new NotSupportedException();
	public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

sealed class Handler : HttpMessageHandler
{
	public readonly List<(string Auth, string Body)> Requests = new();
	public readonly Queue<Func<HttpResponseMessage>> Replies = new();

	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
	{
		string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(token);
		Requests.Add((request.Headers.Authorization?.ToString() ?? "", body));
		return Replies.Dequeue()();
	}

	public void Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
		Replies.Enqueue(() => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });

	public void Fail() => Replies.Enqueue(() => throw new HttpRequestException("offline"));

	public void Stream(Stream stream) => Replies.Enqueue(delegate
	{
		StreamContent content = new StreamContent(stream);
		content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/event-stream");
		return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
	});
}

sealed class Collect : IProgress<string>
{
	public readonly List<string> Seen = new();
	public void Report(string value) { lock (Seen) Seen.Add(value); }
}

static class P
{
	static int failures;
	static int passes;

	static void Check(bool ok, string name)
	{
		Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
		if (ok) passes++; else failures++;
	}

	static string Sse(IEnumerable<object> events) => string.Concat(events.Select(e => "data: " + JsonSerializer.Serialize(e) + "\n\n"));

	static IEnumerable<object> Deltas(string text, int size = 7)
	{
		for (int i = 0; i < text.Length; i += size)
			yield return new { type = "response.output_text.delta", delta = text.Substring(i, Math.Min(size, text.Length - i)) };
	}

	static object Completed(string output) => new { type = "response.completed", response = new { status = "completed", output_text = output, usage = new { input_tokens = 100, output_tokens = 20 } } };

	static JsonObject Body(Handler handler, int index = -1) => (JsonObject)JsonNode.Parse(handler.Requests[index < 0 ? handler.Requests.Count + index : index].Body)!;

	static string[] SchemaKeys(JsonObject body) => body["text"]!["format"]!["schema"]!["properties"]!.AsObject().Select(x => x.Key).ToArray();

	static string Instructions(AppSettings settings, AssistantRequest request) => AssistantClient.DirectBody(settings, request, stream: true)["instructions"]!.GetValue<string>();

	static AppSettings WithKey(Action<AppSettings>? change = null)
	{
		AppSettings settings = new AppSettings { ProtectedOpenAiKey = "sk-user" };
		change?.Invoke(settings);
		return settings;
	}

	static AssistantRequest Out(string text = "Anh gửi em báo giá nhé", string target = "zh-Hans", string tone = "polite") =>
		new AssistantRequest("translate", text, "auto", target, "auto", tone, ChatContextSnapshot.Empty, "outgoing");

	static AssistantRequest In(string text = "请发报价") =>
		new AssistantRequest("translate", text, "auto", "vi", "auto", "polite", ChatContextSnapshot.Empty, "incoming");

	static async Task<int> Main()
	{
		Environment.SetEnvironmentVariable("MSTRANS_TEST_MODE", "1");
		Environment.SetEnvironmentVariable("MSTRANS_TEST_DATA_DIR", Path.Combine(Path.GetTempPath(), "mstrans-core-" + Guid.NewGuid().ToString("N")));
		ConversationPartsChecks.Run(Check);
		ConversationPortChecks.Run(Check);
		// The language Windows is told for a text, so Han characters come from one font.
		Check(TextScript.Tag("老板，我们今天下午4点前把报价单发给您。") == "zh-Hans" && TextScript.Tag("好的 OK 12.5", "zh") == "zh-Hans", "text language: Chinese is simplified Chinese unless told otherwise");
		Check(TextScript.Tag("請您今天下午四點前回覆", "zh-Hant") == "zh-Hant" && TextScript.Tag("請回覆", "zh-TW") == "zh-Hant" && TextScript.Tag("請回覆", "yue") == "zh-Hant", "text language: traditional Chinese when the language says so");
		Check(TextScript.Tag("本日中に見積書をお送りします") == "ja" && TextScript.Tag("見積書", "ja") == "ja" && TextScript.Tag("견적서를 보내 드리겠습니다") == "ko" && TextScript.Tag("見積書", "ko") == "ko", "text language: Japanese by its kana, Korean by its hangul, or as told for Han alone");
		Check(TextScript.Tag("Anh gửi giúp em bảng báo giá nhé.") == null && TextScript.Tag("สวัสดีครับ", "th") == null && TextScript.Tag("") == null && TextScript.Tag(null) == null, "text language: nothing to tell for other scripts");
		Settings();
		Prompts();
		Mentions();
		Partner();
		await Streaming();
		await NotStreaming();
		await Access();
		Console.WriteLine($"{passes} passed, {failures} failed");
		return failures == 0 ? 0 : 1;
	}

	static void Mentions()
	{
		Check(MentionText.PlanFor("@Elena Smith Tôi muốn hỏi", "@Elena Smith I'd like to ask") is { Kept: "@Elena Smith ", Tail: "Tôi muốn hỏi", NewTail: "I'd like to ask", Lost: 0 },
			"copied name followed by a capitalized Vietnamese sentence");
		Check(MentionText.PlanFor("@Elena Smith\u00a0tôi muốn hỏi", "@Elena Smith I'd like to ask") is { Kept: "@Elena Smith\u00a0", Tail: "tôi muốn hỏi", NewTail: "I'd like to ask", Lost: 0 },
			"host NBSP belongs to the original tag even when the translation has a normal space");
		Check(MentionText.SelfTest(), "mentions: whole names, punctuation, Unicode and emails");
		Check(MentionText.HasMention("@👩‍💼 Alice, gửi giúp tôi") && MentionText.HasMention("@🌸Lan gửi giúp tôi") && MentionText.HasMention("\uFFFC gửi giúp tôi") && !MentionText.HasMention("alice@example.com"),
			"mentions: emoji names and opaque native objects cannot bypass protected replacement");
		Check(MentionText.HasMention("你好@王总 请确认") && MentionText.HasMention("cảm ơn@Nam gửi lại") && MentionText.HasMention("hello@Nam please resend"),
			"mentions: tags adjacent to Chinese, Vietnamese or ASCII prose stay protected");
		Check(MentionText.HasMention("Hi @john.smith") && MentionText.HasMention("send to @minh.nguyen") && !MentionText.HasMention("gửi <alice.smith+orders@example.co.uk>, cảm ơn"),
			"mentions: dotted handles are protected and only adjacent complete ASCII email tokens are exempt");
		Check(MentionText.PlanFor("你好@王总, 请确认", "Hello @王总, please confirm") is { Head: "你好", NewHead: "Hello ", Kept: "@王总, ", Lost: 0 }
			&& MentionText.PlanFor("cảm ơn@Nam gửi lại", "thanks @Nam please resend") is { Head: "cảm ơn", NewHead: "thanks ", Kept: "@Nam ", Lost: 0 }
			&& MentionText.PlanFor("你好@王总 请确认", "Hello, please confirm") == null,
			"mentions: edit plans retain adjacent tags and refuse translations that omit them");
		Check(MentionText.PlanFor("@👩‍💼 Alice, gửi giúp tôi", "@👩‍💼 Alice, please send it") is { Kept: "@👩‍💼 Alice, " } && MentionText.PlanFor("\uFFFC gửi giúp tôi", "please send it") == null && MentionText.PlanFor("@👩‍💼 gửi tôi", "@👩 send it") == null,
			"mentions: complete emoji tag stays, opaque or partial-grapheme boundaries are refused");
		Check(MentionText.PlanFor("@Olga Kashparova Tôi muốn dịch", "@Olga I want to translate") == null,
			"mentions: matching first name cannot authorize replacing the rest of a native display name");
		Check(MentionText.PlanFor("@Olga Kashparova, tôi chưa chốt giá", "@Olga Kashparova, I haven't finalized the price") is { Kept: "@Olga Kashparova, ", Lost: 0 },
			"mentions: full multiword native tag and delimiter stay outside the edited suffix");
		Check(MentionText.PlanFor("@王总 @Alice gửi giúp 12 thùng", "@王总 @Alice please send 12 cartons") is { Kept: "@王总 @Alice ", Lost: 0 },
			"mentions: multiple Chinese/English tags stay together");
		Check(MentionText.PlanFor("@王 小明 gửi giúp tôi", "@王 please send it") == null,
			"mentions: a partial uncased Chinese display name is not a safe tag boundary");
		Check(MentionText.PlanFor("@Olga chào chị @Alice cảm ơn", "@Olga hello @Alice thanks") is { Lost: 1 },
			"mentions: scattered tags cannot use a single replacement suffix");
	}

	static void Settings()
	{
		AppSettings fresh = new AppSettings();
		fresh.Normalize();
		Check(fresh.Model == AppSettings.SolModel && fresh.Tone == "polite" && fresh.WriteTarget == "auto" && fresh.MeaningCheckEnabled && fresh.LastPartnerLanguage == "zh-Hans", "settings: phone defaults (Sol, Lịch sự, Tự động theo đối tác, Nghĩa on)");
		AppSettings old = new AppSettings { Tone = "natural", WriteTarget = "en", Model = "gpt-5", LastPartnerLanguage = "vi", Gender = 7 };
		old.Normalize();
		Check(old.Tone == "polite" && old.WriteTarget == "en" && old.Model == AppSettings.SolModel && old.LastPartnerLanguage == "zh-Hans" && old.Gender == 2, "settings: 1.11 values carried over");
		AppSettings casual = new AppSettings { Tone = "casual", WriteTarget = "auto" };
		casual.Normalize();
		Check(casual.Tone == "friendly" && casual.WriteTarget == "auto", "settings: Thân mật kept, auto allowed");
		AppSettings bad = new AppSettings { WriteTarget = "xx", ReadTarget = "auto" };
		bad.Normalize();
		Check(bad.WriteTarget == "auto" && bad.ReadTarget == "vi", "settings: unknown targets fixed (read never auto)");
		AppSettings full = new AppSettings { Model = AppSettings.LunaModel, Profile = "p", Addressing = "a", Gender = 1, MeaningCheckEnabled = false, LastPartnerLanguage = "km", Tone = "formal" };
		AppSettings copy = full.Clone();
		Check(copy.Model == full.Model && copy.Profile == "p" && copy.Addressing == "a" && copy.Gender == 1 && !copy.MeaningCheckEnabled && copy.LastPartnerLanguage == "km" && copy.Tone == "formal", "settings: Clone copies the new fields");
		AppSettings round = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(full))!;
		Check(round.Model == AppSettings.LunaModel && round.Profile == "p" && round.Gender == 1, "settings: saved and loaded");
	}

	static void Prompts()
	{
		AppSettings settings = WithKey();
		string incoming = Instructions(settings, In());
		string outgoing = Instructions(settings, Out());
		int shared = 0;
		while (shared < Math.Min(incoming.Length, outgoing.Length) && incoming[shared] == outgoing[shared]) shared++;
		Check(shared >= 4000 && outgoing.Substring(0, shared).Contains("chân gà | 鸡爪"), $"prompt: one long cached prefix with the trade terms ({shared} chars)");
		Check(incoming.Contains("5万 = 50 nghìn") && incoming.Contains("Hán Việt") && incoming.Contains("Viêng Chăn") && incoming.Contains("The partner wrote it to the user") && !incoming.Contains("How Vietnamese chat"), "prompt: into Vietnamese (amounts, Hán Việt, Thai/Lao/Khmer)");
		Check(outgoing.Contains("1 triệu = 100万") && outgoing.Contains("How Vietnamese chat says things") && outgoing.Contains("chưa is \"not yet\"") && outgoing.Contains("polite and warm") && outgoing.Contains("translation_back_vi") && !outgoing.Contains("notes field"), "prompt: out of Vietnamese (Sol, polite, meaning)");
		Check(Instructions(settings, Out(tone: "formal")).Contains("formal and respectful") && Instructions(settings, Out(tone: "friendly")).Contains("friendly and casual") && Instructions(settings, Out(tone: "natural")).Contains("polite and warm"), "prompt: three tones");
		Check(!incoming.Contains("polite and warm") && !incoming.Contains("friendly and casual"), "prompt: tone only for outgoing");
		Check(Instructions(settings, Out(target: "th")).Contains("ครับ") && Instructions(settings, Out(target: "lo")).Contains("ອ້າຍ") && Instructions(settings, Out(target: "km")).Contains("បង") && Instructions(settings, Out(target: "km")).Contains("ordinary digits"), "prompt: Thai, Lao, Khmer");
		Check(Instructions(settings, Out(target: "ja")).Contains("keigo when the tone is formal") && Instructions(settings, Out(target: "ko")).Contains("반말"), "prompt: Japanese, Korean");
		AppSettings about = WithKey(s => { s.Gender = 2; s.Addressing = "tôi xưng em, gọi đối tác là anh"; s.Profile = "phụ trách mua hàng"; });
		string aboutOut = Instructions(about, Out());
		Check(aboutOut.Contains("The user is female.") && aboutOut.Contains("tôi xưng em") && aboutOut.Contains("About the user: phụ trách mua hàng") && Instructions(about, In()).Contains("The user is female."), "prompt: Về bạn both ways");
		Check(!Instructions(WithKey(s => s.TradeTermsEnabled = false), In()).Contains("鸡爪"), "prompt: trade terms can be off");
		string luna = Instructions(WithKey(s => s.Model = AppSettings.LunaModel), Out());
		Check(!luna.Contains("notes field comes first") && luna.Contains("negation scope") && luna.Contains("not finalized yet"), "prompt: Luna preserves intent with native reasoning, no artificial notes");
		Check(!Instructions(WithKey(s => s.MeaningCheckEnabled = false), Out()).Contains("translation_back_vi"), "prompt: no meaning when off");
		// 12/2026: close to the words as typed, each in the exactly right word (the owner's "IELTS 9.0" standard), in
		// the same words as the phones and the Mac.
		Check(incoming.Contains("Stay as close as possible to what the partner wrote. Translate sentence by sentence and phrase by phrase, in the same order") && incoming.Contains("with the command of an expert writer of Vietnamese") && outgoing.Contains("Stay as close as possible to what the user typed.") && outgoing.Contains("an IELTS band 9 writer") && outgoing.Contains("Precision, not ornament") && outgoing.Contains("expert writer of Simplified Chinese") && !incoming.Contains("word for word") && !outgoing.Contains("word for word"), "prompt: close to the source wording, exact word choice, both ways");
		Check(outgoing.Contains("- Register: polite and warm") && outgoing.Contains("never by adding sentences, compliments or pleasantries; keep the message as long, as direct and as firm as the user made it"), "prompt: the tone is carried by the words, never by more of them");
		string intoEnglish = Instructions(settings, new AssistantRequest("translate", "请发报价", "auto", "en", "auto", "polite", ChatContextSnapshot.Empty, "incoming"));
		Check(intoEnglish.Contains("Stay as close as possible to what the partner wrote.") && intoEnglish.Contains("expert writer of English") && intoEnglish.Contains("Keep the writer's tone, politeness and degree of certainty, in correct, natural English"), "prompt: an incoming message into another language follows the same rule");
		Check(outgoing.IndexOf("Stay as close as possible", StringComparison.Ordinal) > outgoing.IndexOf("鸡爪", StringComparison.Ordinal) && Instructions(settings, Out(target: "en")).StartsWith(outgoing.Substring(0, outgoing.IndexOf("鸡爪", StringComparison.Ordinal)), StringComparison.Ordinal), "prompt: the rule that names the language comes after the prefix every request shares");
		Check(outgoing.Contains("never copy, reuse or tidy up selected_message") && outgoing.Contains("must show that difference"), "prompt: the back-translation mirrors the translation, not the original");
		string said = TransLinguaWindows.Conversation.SpokenPrompt.Instructions(TransLinguaWindows.Conversation.ConversationLanguage.Vietnamese, new TransLinguaWindows.Conversation.SpokenContext("Người 1", Array.Empty<TransLinguaWindows.Conversation.SpokenContext.Line>()), TransLinguaWindows.Conversation.SpokenProfile.Of(settings));
		Check(said.Contains("an IELTS band 9 writer") && said.Contains("Stay as close as possible to what the speaker said.") && said.Contains("with the exact terms of their trade") && !said.Contains("word for word") && !said.Contains("notes field"), "prompt: speech follows the same standard");
		JsonObject sol = AssistantClient.DirectBody(settings, Out(), stream: true);
		Check(sol["model"]!.GetValue<string>() == "gpt-6.1-sol" && sol["reasoning"]!["effort"]!.GetValue<string>() == "low" && sol["max_output_tokens"]!.GetValue<int>() == 16000 && !sol["store"]!.GetValue<bool>() && sol["stream"]!.GetValue<bool>(), "body: Sol, low effort, 16000 tokens, not stored");
		Check(SchemaKeys(sol).SequenceEqual(new[] { "detected_language", "result", "translation_back_vi" }), "body: outgoing schema order (meaning after result)");
		JsonObject lunaBody = AssistantClient.DirectBody(WithKey(s => s.Model = AppSettings.LunaModel), Out(), stream: false);
		Check(lunaBody["model"]!.GetValue<string>() == "gpt-6-luna" && lunaBody["reasoning"]!["effort"]!.GetValue<string>() == "high" && lunaBody["max_output_tokens"]!.GetValue<int>() == 16000 && SchemaKeys(lunaBody).SequenceEqual(new[] { "detected_language", "result", "translation_back_vi" }) && lunaBody["stream"] == null, "body: Luna high, reasoning budget retained, no extra notes");
		JsonObject inBody = AssistantClient.DirectBody(WithKey(s => s.Model = AppSettings.LunaModel), In(), stream: true);
		Check(SchemaKeys(inBody).SequenceEqual(new[] { "detected_language", "result" }), "body: incoming has no notes, no meaning");
		string input = sol["input"]!.GetValue<string>();
		Check(input.StartsWith("{\"glossary\"", StringComparison.Ordinal) && input.Contains("\"selected_message\":\"Anh g"), "body: input layout kept (glossary first, message last)");
		Check(JsonSerializer.Serialize(sol["text"]!["format"]!["schema"]).Contains("\"additionalProperties\":false"), "body: strict schema");
		// The same expressions as RuntimeSelfCheck (which needs Windows for its OCR part).
		Check(StreamingJson.TryReadStringProperty("{\"detected_language\":\"vi\",\"result\":\"好\",\"translation_back_vi\":\"Tố", "result", out bool whole) == "好" && whole && StreamingJson.TryReadStringProperty("{\"result\":\"好的", "result", out bool part) == "好的" && !part, "self-check: streaming_json");
		AppSettings about2 = new AppSettings { Gender = 2, Addressing = "tôi xưng em", Profile = "phụ trách mua hàng" };
		Check(Instructions(about2, Out()).Contains("The user is female.") && Instructions(about2, Out()).Contains("tôi xưng em") && Instructions(about2, In()).Contains("About the user: phụ trách mua hàng") && !Instructions(new AppSettings(), In()).Contains("About the user"), "self-check: about_user");
		Check(SchemaKeys(AssistantClient.DirectBody(new AppSettings { MeaningCheckEnabled = false }, Out(), stream: false)).SequenceEqual(new[] { "detected_language", "result" }), "self-check: answer_shape without meaning");
		Check(AccessService.Accepted(AccessService.BuiltInUrl) == AccessService.BuiltInUrl, "self-check: access_url");
	}

	static ChatContextSnapshot Context(bool reliable, params (string Speaker, string Text)[] messages) =>
		new ChatContextSnapshot(messages.Select(x => new ChatContextMessage(x.Speaker, x.Text)).ToArray(), "uia_messages", "high", reliable);

	static void Partner()
	{
		(string Text, string? Code)[] cases =
		{
			("你好，请问这个价格多少？", "zh-Hans"),
			("請問這個價格多少？運費怎麼算", "zh-Hant"),
			("こんにちは、価格を教えてください", "ja"),
			("안녕하세요 가격이 얼마예요", "ko"),
			("สวัสดีครับ ราคาเท่าไหร่", "th"),
			("ສະບາຍດີ ລາຄາເທົ່າໃດ", "lo"),
			("សួស្តី តម្លៃប៉ុន្មាន", "km"),
			("Привет, какая цена?", "ru"),
			("Hello, could you send the price please", "en"),
			("Anh gửi em báo giá nhé", "vi"),
			("anh gui em bao gia nhe", "vi"),
			("Terima kasih, harga barang sudah dikirim", "id"),
			("Bonjour, merci pour votre message", "fr"),
			("x", null)
		};
		foreach ((string text, string? code) in cases)
		{
			string? detected = PartnerLanguage.Detect(text);
			Check(detected == code, $"partner: {text} → {code ?? "none"} (got {detected ?? "none"})");
		}
		Check(PartnerLanguage.Language("Anh gửi em báo giá nhé") == null, "partner: Vietnamese is never the partner's");
		Check(PartnerLanguage.FromContext(Context(true, ("me", "Chào anh"), ("them", "你好"), ("them", "价格多少"), ("me", "Em gửi ngay"))) == "zh-Hans", "partner: their messages when speakers are known");
		Check(PartnerLanguage.FromContext(Context(false, ("unknown", "Anh gửi giá nhé"), ("unknown", "Hello, please confirm the order"))) == "en", "partner: non-Vietnamese messages when speakers are unknown");
		Check(PartnerLanguage.Target("auto", ChatContextSnapshot.Empty, "km") == "km" && PartnerLanguage.Target("auto", null, "vi") == "zh-Hans" && PartnerLanguage.Target("en", Context(true, ("them", "你好")), "km") == "en", "partner: target falls back to the last seen, a fixed choice wins");
		Check(LanguageCatalog.All.Any(x => x.Code == "lo") && LanguageCatalog.All.Any(x => x.Code == "km") && LanguageCatalog.TargetName("auto") == "Tự động theo đối tác" && LanguageCatalog.EnglishName("km").StartsWith("Khmer"), "languages: Lao, Khmer, auto target");
	}

	static async Task Streaming()
	{
		const string full = "{\"detected_language\":\"vi\",\"result\":\"请发报价给我\",\"translation_back_vi\":\"Vui lòng gửi báo giá cho tôi\"}";
		int cut = full.IndexOf("\"translation_back_vi\"", StringComparison.Ordinal);
		string first = Sse(Deltas(full.Substring(0, cut)));
		string rest = Sse(Deltas(full.Substring(cut)).Append(Completed(full)));

		// The translation returns while the meaning is still on its way.
		TaskCompletionSource<bool> gate = new TaskCompletionSource<bool>();
		Handler handler = new Handler();
		handler.Stream(new GatedStream(first, rest, gate.Task));
		Collect partial = new Collect();
		Task<AssistantResult> call = AssistantClient.SendStreamingAsync(WithKey(), Out(), partial, new HttpClient(handler), CancellationToken.None);
		bool early = await Task.WhenAny(call, Task.Delay(5000)) == call;
		Check(early, "stream: translation returns before the meaning check is written");
		if (!early)
		{
			gate.TrySetResult(true);
			return;
		}
		AssistantResult result = await call;
		Check(result.Result == "请发报价给我" && result.DetectedLanguage == "vi" && !result.Meaning.IsCompleted, "stream: whole translation, meaning pending");
		Check(partial.Seen.All(x => "请发报价给我".StartsWith(x, StringComparison.Ordinal)) && partial.Seen.Count > 0, "stream: partial shows only the translation");
		Check(handler.Requests[0].Auth == "Bearer sk-user" && Body(handler)["model"]!.GetValue<string>() == "gpt-6.1-sol", "stream: user's key, Sol");
		gate.SetResult(true);
		bool came = await Task.WhenAny(result.Meaning, Task.Delay(5000)) == result.Meaning;
		Check(came && result.Meaning.Result == "Vui lòng gửi báo giá cho tôi", "stream: meaning comes after");

		// Broken after the translation: only the meaning is lost.
		TaskCompletionSource<bool> broken = new TaskCompletionSource<bool>();
		handler.Stream(new GatedStream(first, rest, broken.Task));
		AssistantResult kept = await AssistantClient.SendStreamingAsync(WithKey(), Out(), new Collect(), new HttpClient(handler), CancellationToken.None);
		broken.SetResult(false);
		string? lost = await kept.Meaning.WaitAsync(TimeSpan.FromSeconds(5));
		Check(kept.Result == "请发报价给我" && lost == null, "stream: dropped connection after the translation costs only the meaning");

		// Broken before the translation is whole: an error, no half translation.
		TaskCompletionSource<bool> early2 = new TaskCompletionSource<bool>();
		handler.Stream(new GatedStream(Sse(Deltas(full.Substring(0, full.IndexOf("报价", StringComparison.Ordinal)))), rest, early2.Task));
		Task<AssistantResult> half = AssistantClient.SendStreamingAsync(WithKey(), Out(), new Collect(), new HttpClient(handler), CancellationToken.None);
		early2.SetResult(false);
		string error = "";
		try { await half; } catch (InvalidOperationException e) { error = e.Message; }
		Check(error.Contains("Mất kết nối"), "stream: dropped before the translation is whole is an error");

		// Into Vietnamese: no meaning, the whole answer is read.
		const string incoming = "{\"detected_language\":\"zh-Hans\",\"result\":\"Gửi báo giá cho tôi\"}";
		handler.Stream(new GatedStream(Sse(Deltas(incoming).Append(Completed(incoming))), "", Task.FromResult(true)));
		AssistantResult read = await AssistantClient.SendStreamingAsync(WithKey(), In(), new Collect(), new HttpClient(handler), CancellationToken.None);
		Check(read.Result == "Gửi báo giá cho tôi" && read.DetectedLanguage == "zh-Hans" && read.Meaning.IsCompleted && read.Meaning.Result == null, "stream: incoming read whole, no meaning");

		// Older answers containing notes remain parseable but notes are never requested or shown.
		const string withNotes = "{\"notes\":\"I = em (user), you = anh. Asks for a quote.\",\"detected_language\":\"vi\",\"result\":\"请给我报价\",\"translation_back_vi\":\"Xin gửi báo giá cho tôi\"}";
		handler.Stream(new GatedStream(Sse(Deltas(withNotes).Append(Completed(withNotes))), "", Task.FromResult(true)));
		Collect seen = new Collect();
		AssistantResult notes = await AssistantClient.SendStreamingAsync(WithKey(s => s.Model = AppSettings.LunaModel), Out(), seen, new HttpClient(handler), CancellationToken.None);
		string? notesMeaning = await notes.Meaning.WaitAsync(TimeSpan.FromSeconds(5));
		Check(notes.Result == "请给我报价" && notesMeaning == "Xin gửi báo giá cho tôi" && seen.Seen.All(x => !x.Contains("user")), "stream: Luna notes hidden, translation and meaning kept");
		// Closed translation JSON is still provisional until Luna high confirms response.completed.
		var highGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		handler.Stream(new GatedStream(first, rest, highGate.Task));
		var highCall = AssistantClient.SendStreamingAsync(WithKey(s => s.Model = AppSettings.LunaModel), Out(), new Collect(), new HttpClient(handler), CancellationToken.None);
		await Task.Delay(60);
		Check(!highCall.IsCompleted, "stream: Luna high cannot insert a closed result before terminal completion");
		highGate.SetResult(true);
		Check((await highCall).Result == "请发报价给我", "stream: Luna high returns the complete translation and meaning in one request");
		foreach (bool disconnect in new[] { false, true })
		{
			var failedGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			string incomplete = Sse(new object[] { new { type = "response.incomplete", response = new { status = "incomplete" } } });
			handler.Stream(new GatedStream(Sse(Deltas(full)), incomplete, failedGate.Task));
			var failedHigh = AssistantClient.SendStreamingAsync(WithKey(s => s.Model = AppSettings.LunaModel), Out(), new Collect(), new HttpClient(handler), CancellationToken.None);
			failedGate.SetResult(!disconnect);
			bool refused = false;
			try { await failedHigh; } catch (InvalidOperationException) { refused = true; }
			Check(refused, disconnect ? "stream: Luna high disconnect after closed JSON cannot replace the draft" : "stream: Luna high incomplete after closed JSON cannot replace the draft");
		}

	}

	static async Task NotStreaming()
	{
		Handler handler = new Handler();
		handler.Json(JsonSerializer.Serialize(new { status = "completed", output_text = "{\"detected_language\":\"vi\",\"result\":\"Please send the quote\",\"translation_back_vi\":\"Vui lòng gửi báo giá\"}" }));
		AssistantResult result = await AssistantClient.SendAsync(WithKey(), Out(target: "en"), new HttpClient(handler), CancellationToken.None);
		Check(result.Result == "Please send the quote" && result.Meaning.IsCompleted && result.Meaning.Result == "Vui lòng gửi báo giá", "request: meaning from a whole answer");

		// The owner's key when the user has none; never when access is gone.
		try
		{
			AssistantClient.OwnerKey = () => "sk-owner";
			AppSettings none = new AppSettings();
			handler.Json(JsonSerializer.Serialize(new { status = "completed", output_text = "{\"detected_language\":\"zh-Hans\",\"result\":\"Gửi báo giá\"}" }));
			await AssistantClient.SendAsync(none, In(), new HttpClient(handler), CancellationToken.None);
			Check(AssistantClient.HasKey(none) && handler.Requests[^1].Auth == "Bearer sk-owner", "key: owner's key used when the user has none");
			handler.Json(JsonSerializer.Serialize(new { status = "completed", output_text = "{\"detected_language\":\"zh-Hans\",\"result\":\"Gửi báo giá\"}" }));
			await AssistantClient.SendAsync(WithKey(), In(), new HttpClient(handler), CancellationToken.None);
			Check(handler.Requests[^1].Auth == "Bearer sk-user", "key: the user's own key wins");
			AssistantClient.OwnerKey = () => null;
			string error = "";
			try { await AssistantClient.SendAsync(none, In(), new HttpClient(handler), CancellationToken.None); } catch (InvalidOperationException e) { error = e.Message; }
			Check(!AssistantClient.HasKey(none) && error == AssistantClient.NoKeyMessage, "key: none without access");
		}
		finally
		{
			AssistantClient.OwnerKey = () => null;
		}

		handler.Json("{\"error\":{\"code\":\"model_not_found\"}}", HttpStatusCode.NotFound);
		string missing = "";
		try { await AssistantClient.SendAsync(WithKey(), In(), new HttpClient(handler), CancellationToken.None); } catch (InvalidOperationException e) { missing = e.Message; }
		Check(missing.Contains("Chuẩn nhất (GPT-6.1 Sol)") && missing.Contains("Kết nối AI"), "request: missing model names the one chosen");
	}

	static async Task Access()
	{
		string path = Path.Combine(Path.GetTempPath(), "mstrans-access-" + Guid.NewGuid().ToString("N") + ".json");
		long now = 1_800_000_000_000;
		Handler handler = new Handler();
		Func<string, string> protect = s => "P:" + s;
		Func<string, string> unprotect = s => s != null && s.StartsWith("P:", StringComparison.Ordinal) ? s.Substring(2) : "";
		AccessService Make() => new AccessService(path, "https://script.google.com/macros/s/TEST/exec", () => now, new HttpClient(handler), protect, unprotect);
		AccessService access = Make();
		Check(access.Configured && !access.Active && access.Current == AccessService.State.None && access.OwnerOpenAiKey == null, "access: nothing until asked");

		handler.Json("{\"ok\":true,\"status\":\"verify\"}");
		AccessService.Answer asked = await access.RequestAsync(" Lan ", "Lan@Example.com", "Windows 22631 · PC", "Windows 1.12.0");
		JsonObject request = Body(handler);
		string device = request["device"]!.GetValue<string>();
		string secret = request["secret"]!.GetValue<string>();
		Check(asked.Ok == AccessService.State.Verify && access.Email == "lan@example.com" && access.Name == "Lan" && request["action"]!.GetValue<string>() == "request" && request["name"]!.GetValue<string>() == "Lan" && request["platform"]!.GetValue<string>().StartsWith("Windows") && Guid.TryParse(device, out _) && secret.Length == 43, "access: request sends name, email, a new identity");

		handler.Json("{\"ok\":false,\"error\":\"wrong_code\",\"left\":2}");
		AccessService.Answer wrong = await access.VerifyAsync("12 34 56");
		JsonObject verify = Body(handler);
		Check(wrong.Failed == "Mã chưa đúng. Còn 2 lần nhập." && verify["code"]!.GetValue<string>() == "123456" && verify["device"]!.GetValue<string>() == device && verify["secret"]!.GetValue<string>() == secret, "access: wrong code, same identity, digits only");

		handler.Json("{\"ok\":true,\"status\":\"pending\"}");
		await access.VerifyAsync("123456");
		Check(access.Current == AccessService.State.Pending && !access.Active, "access: pending is not active");

		handler.Json("{\"ok\":true,\"status\":\"approved\",\"leaseDays\":2,\"keys\":{\"openai\":\" sk-owner-1 \",\"soniox\":\" so-owner-1 \",\"google\":\"g-owner-1\"}}");
		await access.RefreshAsync("Windows 1.12.0");
		Check(Body(handler)["action"]!.GetValue<string>() == "status" && access.Active && access.OwnerOpenAiKey == "sk-owner-1", "access: approved, owner's key handed out");
		Check(access.OwnerSonioxKey == "so-owner-1" && access.OwnerGoogleKey == "g-owner-1" && File.ReadAllText(path).Contains("P:so-owner-1") && !File.ReadAllText(path).Contains("\"g-owner-1"), "access: Soniox and Google keys handed out, stored protected");
		string stored = File.ReadAllText(path);
		Check(stored.Contains("P:sk-owner-1") && !stored.Contains("\"sk-owner-1") && stored.Contains("P:" + secret), "access: key and secret stored only protected");
		Check(Make().Active && Make().OwnerOpenAiKey == "sk-owner-1", "access: survives a restart");

		now += AccessServiceDays(1);
		Check(access.Active && access.Due(TimeSpan.FromMinutes(30)), "access: works on offline within the lease, asks again when due");
		now += AccessServiceDays(1) + 1;
		Check(!access.Active && access.Expired && access.OwnerOpenAiKey == null, "access: lease over without an answer");
		handler.Fail();
		AccessService.Answer offline = await access.RefreshAsync("Windows 1.12.0");
		Check(offline.Failed != null && offline.Failed.Contains("Không kết nối") && access.Current == AccessService.State.Approved && !access.Active, "access: no network keeps what was known");
		handler.Json("{\"ok\":true,\"status\":\"approved\",\"leaseDays\":3,\"keys\":{\"openai\":\"sk-owner-2\"}}");
		await access.RefreshAsync("Windows 1.12.0");
		Check(access.Active && access.OwnerOpenAiKey == "sk-owner-2", "access: one answer renews the lease and the key");
		Check(access.OwnerSonioxKey == null && access.OwnerGoogleKey == null, "access: Soniox and Google keys gone when no longer handed out");
		now -= 60 * 60 * 1000;
		Check(!access.Active, "access: a clock set back does not stretch the lease");
		now += 60 * 60 * 1000;

		handler.Json("{\"ok\":true,\"status\":\"revoked\"}");
		await access.RefreshAsync("Windows 1.12.0");
		Check(!access.Active && access.Current == AccessService.State.Revoked && access.OwnerOpenAiKey == null && !File.ReadAllText(path).Contains("sk-owner"), "access: revoked stops at once and wipes the key");
		Check(access.OwnerSonioxKey == null && !File.ReadAllText(path).Contains("so-owner"), "access: revoked wipes the Soniox key");

		handler.Json("{\"ok\":false,\"error\":\"not_yours\"}");
		AccessService.Answer notYours = await access.VerifyAsync("111111");
		handler.Json("{\"ok\":true,\"status\":\"verify\"}");
		await access.RequestAsync("Lan", "lan@example.com", "Windows", "Windows 1.12.0");
		Check(notYours.Failed == "Máy này cần xin quyền lại từ đầu." && Body(handler)["device"]!.GetValue<string>() != device, "access: not_yours starts over with a new identity");

		handler.Json("<html>Sign in</html>");
		AccessService.Answer page = await access.RefreshAsync("Windows 1.12.0");
		Check(page.Failed != null && page.Failed.Contains("chưa mở cho mọi người dùng"), "access: a sign-in page is explained");

		int before = handler.Requests.Count;
		AccessService open = new AccessService(path + ".none", "", () => now, new HttpClient(handler), protect, unprotect);
		AccessService.Answer none = await open.RefreshAsync("Windows 1.12.0");
		Check(!open.Configured && open.Active && none.Ok == AccessService.State.None && handler.Requests.Count == before, "access: a build without the address asks no one");

		Check(AccessService.Accepted(" https://script.google.com/macros/s/abc/exec ") == "https://script.google.com/macros/s/abc/exec" && AccessService.Accepted("https://example.com/exec") == "" && AccessService.Accepted("http://script.google.com/x") == "" && AccessService.Accepted("https://script.google.com/a b") == "", "access: only an Apps Script address is built in");
		Check(AccessService.EmailPattern.IsMatch("lan@example.com") && !AccessService.EmailPattern.IsMatch("lan@example") && !AccessService.EmailPattern.IsMatch("lan example@x.com"), "access: email check");

		// Invite codes: typed loosely or pasted with the whole Zalo message; letters easy to confuse are not in them.
		Check(AccessService.InviteCode("MS-7K3P-Q9XD") == "MS-7K3P-Q9XD" && AccessService.InviteCode(" ms 7k3p q9xd ") == "MS-7K3P-Q9XD" && AccessService.InviteCode("7k3pq9xd") == "MS-7K3P-Q9XD" && AccessService.InviteCode("Chào Lan, đây là mã mở khoá MSTrans của bạn: MS-7K3P-Q9XD\nMở app MSTrans…") == "MS-7K3P-Q9XD", "access: invite code read loosely");
		Check(AccessService.InviteCode("MS-0OI1-ABCD") == "" && AccessService.InviteCode("MS-7K3P") == "" && AccessService.InviteCode("") == "" && AccessService.InviteCode(null) == "", "access: not an invite code");
		AccessService invited = new AccessService(path + ".invite", "https://script.google.com/macros/s/TEST/exec", () => now, new HttpClient(handler), protect, unprotect);
		int sent = handler.Requests.Count;
		AccessService.Answer badCode = await invited.RedeemAsync("MS-12", "Windows", "Windows 1.12.0");
		Check(badCode.Failed == "Mã mời có dạng MS-7K3P-Q9XD. Kiểm tra lại." && handler.Requests.Count == sent, "access: a malformed code is not sent");
		handler.Json("{\"ok\":false,\"error\":\"invite_used_up\",\"devices\":1}");
		AccessService.Answer usedUp = await invited.RedeemAsync("ms-7k3p-q9xd", "Windows 22631 · PC", "Windows 1.12.0");
		JsonObject redeem = Body(handler);
		Check(usedUp.Failed == "Mã này đã dùng đủ 1 máy. Nhờ chủ app tạo mã mới." && redeem["action"]!.GetValue<string>() == "redeem" && redeem["code"]!.GetValue<string>() == "MS-7K3P-Q9XD" && redeem["platform"]!.GetValue<string>() == "Windows 22631 · PC" && redeem["secret"]!.GetValue<string>().Length == 43, "access: redeem sends the code read, used up explained");
		foreach ((string error, string said) in new[] { ("unknown_code", "Mã mời không đúng, hoặc chủ app đã huỷ. Kiểm tra lại từng chữ."), ("invite_expired", "Mã mời đã quá hạn. Nhờ chủ app tạo mã mới."), ("too_many_codes", "Nhập sai mã quá nhiều lần. Thử lại sau một giờ."), ("bad_request", "Máy chủ của chủ app chưa nhận mã mời. Nhờ chủ app cập nhật, hoặc bấm Xin quyền bằng email.") })
		{
			handler.Json("{\"ok\":false,\"error\":\"" + error + "\"}");
			AccessService.Answer refused = await invited.RedeemAsync("MS-7K3P-Q9XD", "Windows", "Windows 1.12.0");
			Check(refused.Failed == said && invited.Current == AccessService.State.None, "access: redeem " + error);
		}
		handler.Json("{\"ok\":true,\"status\":\"approved\",\"name\":\"Lan – kho\",\"email\":\"\",\"leaseDays\":3,\"keys\":{\"openai\":\"sk-invite\"}}");
		AccessService.Answer unlocked = await invited.RedeemAsync("MS-7K3P-Q9XD", "Windows", "Windows 1.12.0");
		Check(unlocked.Ok == AccessService.State.Approved && invited.Active && invited.Name == "Lan – kho" && invited.OwnerOpenAiKey == "sk-invite", "access: an invite unlocks at once with the owner's key");
		foreach (string file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*"))
		{
			File.Delete(file);
		}
	}

	static long AccessServiceDays(int days) => days * 24L * 60 * 60 * 1000;
}
