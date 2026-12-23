using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using TransLinguaWindows;
using TransLinguaWindows.Conversation;

/// <summary>The phones' checks of Hội thoại's parts (android ConversationPartsTest), run on the Windows port.</summary>
static class ConversationPortChecks
{
	private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

	public static void Run(Action<bool, string> check)
	{
		LiveCaptionsChecks(check);
		LiveGateAndCost(check);
		SonioxChecks(check);
		StretcherChecks(check);
	}

	private static void LiveCaptionsChecks(Action<bool, string> c)
	{
		var captions = new LiveCaptions();
		c(captions.Heard("这个价格", 0.0) == null && captions.Heard("可以便宜一点吗？", 3.2) == null &&
			captions.Current?.Text == "这个价格可以便宜一点吗？", "live: a caption grows as it is said");
		c(captions.Translated("Giá này", 3.5) == 1 && captions.Current?.Translation == "Giá này", "live: its translation too");
		var ended = captions.Heard("我们", 4.0);
		c(ended?.Text == "这个价格可以便宜一点吗？" && captions.Current?.Text == "我们", "live: the next words after a full stop: a new caption");
		c(captions.Translated(" có bớt được không?", 4.3) == 1 && captions.TakeReleased().Count == 0,
			"live: the rest of its translation goes to the caption it belongs to");
		c(captions.Translated("Chúng tôi", 4.6) == 2 && captions.Current?.Translation == "Chúng tôi",
			"live: once it has as many sentence ends as was said, pieces go to the next");
		c(captions.TakeReleased().Select(x => x.Translation).SequenceEqual(new[] { "Giá này có bớt được không?" }), "live: and the first is done");
		c(captions.Tick(6.0) == null && captions.Tick(7.2)?.Text == "我们", "live: a quiet moment ends the caption");
		c(captions.TakeReleased().Count == 0 && captions.Tick(10.5) == null && captions.TakeReleased().Select(x => x.Number).SequenceEqual(new[] { 2 }),
			"live: its translation is done when no more of it comes");

		var stopped = new LiveCaptions();
		stopped.Heard("好的，下周一确认。", 0.0);
		c(stopped.Tick(0.5) == null && stopped.Tick(0.9)?.Text == "好的，下周一确认。", "live: after a full stop, a short quiet moment ends the caption");

		var shortOne = new LiveCaptions();
		shortOne.Heard("好的。", 0.0);
		c(shortOne.Heard("那我们", 1.0) == null && shortOne.Current?.Text == "好的。那我们", "live: a short caption is not cut at its full stop");

		var talk = new LiveCaptions();
		var cut = new List<string>();
		for (int second = 0; second < 35; second++)
		{
			if (talk.Heard(second == 12 ? "四，" : "四", second) is { } piece) cut.Add(piece.Text);
		}
		c(cut.Count == 2 && cut[0].Length == 14 && cut[0].EndsWith("，") && cut[1].Length == 20,
			"live: a long speech is cut after a comma, and anywhere once very long: " + string.Join(",", cut.Select(x => x.Length)));
		c(talk.Translated("x", 35.0) == 2, "live: a piece long after is not given to the caption before");
		var last = talk.FinishAll(36.0);
		c(last != null && talk.Current == null && talk.Awaiting.Count == 0 && talk.TakeReleased().Count == 3, "live: listening stops: everything ends as it is");
		c(LiveCaptions.Ends("Hello... OK? Yes!") == 3 && LiveCaptions.Ends("没有") == 0, "live: sentence ends counted");
	}

	private static void LiveGateAndCost(Action<bool, string> c)
	{
		var gate = new LiveGate();
		static byte[] Chunk(int n, double seconds = 0.1) => Enumerable.Repeat((byte)n, (int)(seconds * 48_000)).ToArray();
		var sent = new List<byte[]>();
		for (int n = 0; n < 20; n++) sent.AddRange(gate.Feed(Chunk(n), false));
		c(sent.Count == 0, "gate: a quiet room is not sent");
		var opened = gate.Feed(Chunk(100), true);
		c(opened.Select(x => (int)x[0]).SequenceEqual(new[] { 15, 16, 17, 18, 19, 100 }), "gate: speech goes with the half second before it");
		int after = 0;
		for (int i = 0; i < 100; i++) after += gate.Feed(Chunk(0), false).Count;
		c(after == 30, $"gate: three seconds after the last word, then nothing, got {after} tenths");
		c(gate.Feed(Chunk(7), true).Count == 6, "gate: the next words open it again");
		gate.Feed(Chunk(1), true);
		gate.Reset();
		c(gate.Feed(Chunk(2), false).Count == 0, "gate: reset closes it");
		gate.Reset();
		for (int n = 0; n < 30; n++) gate.Feed(Chunk(n, 0.05), false);
		var halves = gate.Feed(Chunk(200, 0.05), true);
		c(halves.Count == 11 && halves.Take(halves.Count - 1).Sum(x => x.Length) == 24_000, $"gate: half a second before, in twentieths: {halves.Count}");
		after = 0;
		for (int i = 0; i < 100; i++) after += gate.Feed(Chunk(0, 0.05), false).Count;
		c(after == 60, $"gate: three seconds after, in twentieths: {after}");

		static bool Near(double a, double b) => Math.Abs(a - b) < 1e-9;
		var meter = new CostMeter();
		meter.Transcribed(60.0);
		c(Near(meter.Dollars, 0.0045), "cost: a minute recognised");
		meter = new CostMeter();
		meter.Used(new TokenUsage(1_000, 200, 100), AppSettings.SolModel);
		c(Near(meter.Dollars, (1_600 + 20 + 1_000) / 1_000_000.0), "cost: Sol tokens, cached ones cheaper");
		meter = new CostMeter();
		meter.Used(new TokenUsage(1_000, 0, 100), AppSettings.LunaModel);
		double luna = 150 / 1_000_000.0;
		c(Near(meter.Dollars, luna), "cost: Luna tokens");
		meter.Used(null, AppSettings.SolModel);
		meter.Voiced(60.0);
		meter.Streamed(60.0);
		c(Near(meter.Dollars, luna + 0.015 + 0.034), "cost: voice and live by the minute");
		c(CostMeter.Text(0.004) == "dưới 0,01 USD" && CostMeter.Text(0.034) == "khoảng 0,03 USD" && CostMeter.Text(2.04) == "khoảng 2,0 USD",
			$"cost: in Vietnamese ({CostMeter.Text(0.004)} / {CostMeter.Text(0.034)} / {CostMeter.Text(2.04)})");
		double economy = CostMeter.PerHour(false, false, AppSettings.LunaModel, false, true);
		double best = CostMeter.PerHour(false, false, AppSettings.SolModel, false, true);
		double voice = CostMeter.PerHour(false, false, AppSettings.LunaModel, true, true);
		double free = CostMeter.PerHour(false, false, AppSettings.LunaModel, true, false);
		double live = CostMeter.PerHour(true, false, AppSettings.LunaModel, true, true);
		c(economy > 0.3 && economy < 0.4, $"cost: Tiết kiệm about 0.35 USD an hour, got {economy}");
		c(best > 2 && best < 3, $"cost: Sol about 2.5 USD an hour, got {best}");
		c(Near(voice - economy, 0.9) && Near(free, economy), "cost: OpenAI's voice adds 0.9 an hour, a free voice nothing");
		c(Near(live, 2.04), $"cost: Dịch liền 2.04 USD an hour, got {live}");
		var usage = JsonNode.Parse("""{"usage":{"input_tokens":812,"input_tokens_details":{"cached_tokens":0},"output_tokens":57}}""")!;
		c(TokenUsage.From(usage["usage"]) == new TokenUsage(812, 0, 57), "cost: usage read from OpenAI's answer");
		c(TokenUsage.From(JsonNode.Parse("{}")!["usage"]) == null, "cost: no usage, no cost");

		var soniox = new CostMeter();
		soniox.Streamed(3_600.0, soniox: true);
		c(Math.Abs(soniox.Dollars - 0.18) < 1e-9, "cost: Soniox about 0.18 USD an hour sent");
		double sonioxHour = CostMeter.PerHour(true, true, AppSettings.LunaModel, true, false);
		c(Math.Abs(sonioxHour - 0.18) < 1e-9 && sonioxHour < CostMeter.PerHour(true, false, AppSettings.LunaModel, true, false) / 10,
			"cost: Soniox over ten times cheaper than Dịch liền");
		double checkedAgain = CostMeter.PerHour(true, true, AppSettings.LunaModel, true, false, translatesAgain: true);
		c(Math.Abs(checkedAgain - 0.18 - 2 * 0.0756) < 1e-9, $"cost: each sentence translated again by Luna, and once ahead, got {checkedAgain}");
	}

	private static SonioxToken Token(string text, bool final = true, bool translation = false, string language = "zh") =>
		new(text, final, translation, translation ? "vi" : language);

	private static SonioxToken Spoken(string text, string speaker, string language = "zh", bool final = true) =>
		new(text, final, false, language, speaker);

	private static SonioxTranscript.Sentence S(string text, string translation = "", string language = "zh", string speaker = "") =>
		new(text, translation, language, speaker);

	private static SonioxToken[] T(params SonioxToken[] tokens) => tokens;

	private static bool Same(IEnumerable<SonioxEvent> got, params SonioxEvent[] wanted)
	{
		var list = got.ToList();
		if (list.Count != wanted.Length) return false;
		for (int i = 0; i < list.Count; i++)
		{
			if (list[i] is SonioxEvent.Tokens a && wanted[i] is SonioxEvent.Tokens b)
			{
				if (!a.Items.SequenceEqual(b.Items)) return false;
			}
			else if (!Equals(list[i], wanted[i])) return false;
		}
		return true;
	}

	private static string Texts(IEnumerable<SonioxTranscript.Sentence> sentences) => string.Join(" | ", sentences.Select(x => x.ToString()));

	private static void SonioxChecks(Action<bool, string> c)
	{
		string message = """{"tokens":[{"text":"你好","is_final":true,"language":"zh","translation_status":"original"},""" +
			"""{"text":"Xin chào","is_final":false,"language":"vi","translation_status":"translation"},{"text":"<end>","is_final":true}],""" +
			"\"final_audio_proc_ms\":760,\"total_audio_proc_ms\":880}";
		c(Same(SonioxEvent.Parse(message), new SonioxEvent.Processed(760, 880), new SonioxEvent.Tokens(new[] { Token("你好"),
			Token("Xin chào", final: false, translation: true), Token("<end>", language: "") })), "soniox: tokens read; and how far Soniox has heard, first");
		c(Same(SonioxEvent.Parse("""{"tokens":[],"finished":true}"""), new SonioxEvent.Finished()), "soniox: finished");
		c(Same(SonioxEvent.Parse("""{"error_code":401,"error_message":"Invalid API key."}"""), new SonioxEvent.Failed(401, "Invalid API key.")), "soniox: a wrong key");
		c(Same(SonioxEvent.Parse("""{"tokens":[],"total_audio_proc_ms":100}"""), new SonioxEvent.Tokens(Array.Empty<SonioxToken>())) &&
			SonioxEvent.Parse("not json").Count == 0, "soniox: an empty list is told, garbage is not");

		var config = JsonNode.Parse(SonioxEvent.ConfigMessage("k", "stt-rt-v6", "vi", new[] { "zh", "vi" }, new[] { "报价" }, new[] { ("报价", "báo giá") }))!;
		c((string)config["audio_format"]! == "pcm_s16le" && (int)config["sample_rate"]! == 24_000 && (int)config["num_channels"]! == 1,
			"soniox: the sound as the microphone gives it");
		c((string)config["translation"]!["type"]! == "one_way" && (string)config["translation"]!["target_language"]! == "vi", "soniox: translated into Vietnamese");
		c((bool)config["enable_endpoint_detection"]! && (int)config["max_endpoint_delay_ms"]! == 500, "soniox: a sentence ends half a second after the speaker stops");
		c(config["context"]!.ToJsonString(Plain).Contains("""
			"translation_terms":[{"source":"报价","target":"báo giá"}]
			"""), "soniox: the glossary goes along: " + config["context"]!.ToJsonString(Plain));
		c(SonioxEvent.LanguageCode("zh-Hant") == "zh" && SonioxEvent.LanguageCode("vi") == "vi", "soniox: language codes");
		c(Same(SonioxEvent.Parse("""{"tokens":[{"text":"好","is_final":true,"language":"zh","speaker":"2","start_ms":1700,"end_ms":1840}]}"""),
			new SonioxEvent.Tokens(new[] { new SonioxToken("好", true, false, "zh", "2", 1700, 1840) })), "soniox: who said it, and when, is read");
		var room = JsonNode.Parse(SonioxEvent.ConfigMessage("k", "stt-rt-v6", "vi", new[] { "zh", "vi" }, Array.Empty<string>(),
			Array.Empty<(string, string)>(), speakers: true, about: new[] { ("setting", "Business meeting"), ("topic", "báo giá máy CNC") }))!;
		c((bool)room["enable_speaker_diarization"]!, "soniox: each word says who said it");
		c(!(bool)room["enable_endpoint_detection"]! && room["max_endpoint_delay_ms"] == null,
			"soniox: continuous meetings keep speaker context instead of forcing endpoints");
		c(room["api_key"] == null && !(bool)room["language_hints_strict"]! && room["language_hints"]!.AsArray().Select(x => (string)x!).SequenceEqual(new[] { "zh", "vi", "en" }),
			"soniox: bearer-only authentication, English/Chinese/Vietnamese as nonstrict hints");
		c(SonioxEvent.Parse("""{"type":"pong","id":1}""").Count == 0 && SonioxEvent.Parse("""{"final_audio_proc_ms":10,"total_audio_proc_ms":20}""").All(e => e is not SonioxEvent.Tokens),
			"soniox: pongs and processed-only frames do not retract provisional words");
		c(room["context"]!.ToJsonString(Plain) == """{"general":[{"key":"setting","value":"Business meeting"},{"key":"topic","value":"báo giá máy CNC"}]}""",
			"soniox: what the meeting is about goes to Soniox's general context: " + room["context"]!.ToJsonString(Plain));
		string alone = SonioxEvent.ConfigMessage("k", "stt-rt-v6", "zh", new[] { "vi" }, Array.Empty<string>(), Array.Empty<(string, string)>());
		c(!alone.Contains("diarization") && !alone.Contains("context"), "soniox: the user's turn is one person, no glossary sent empty");

		string glossary = "báo giá = 报价\nMộc Sinh = Mộc Sinh\nFOB = giá FOB\n\n";
		var into = SonioxEvent.Glossary(glossary, intoVietnamese: true);
		var from = SonioxEvent.Glossary(glossary, intoVietnamese: false);
		c(into.Terms.Contains("报价") && into.Terms.Contains("FOB"), "soniox: every term is a word to hear right");
		c(into.Pairs.Select(x => $"{x.Source}>{x.Target}").SequenceEqual(new[] { "报价>báo giá", "FOB>giá FOB" }), "soniox: glossary into Vietnamese");
		c(from.Pairs.Select(x => $"{x.Source}>{x.Target}").SequenceEqual(new[] { "báo giá>报价", "giá FOB>FOB" }), "soniox: glossary from Vietnamese");

		c(Trade.Terms.Select(x => x.Vietnamese).Distinct().Count() == Trade.Terms.Count && Trade.Terms.Select(x => x.Chinese).Distinct().Count() == Trade.Terms.Count &&
			Trade.Terms.All(x => x.Vietnamese.Length > 0 && x.Chinese.Length > 0), "trade: each term once, in Vietnamese and Chinese");
		c(Trade.Prompt.Contains("\n冻品 / frozen goods = hàng đông lạnh") && Trade.Prompt.Contains("\n浦寨 = Pò Chài (đối diện Tân Thanh)") &&
			Trade.Prompt.Split('\n').Length == Trade.Terms.Count + 4, "trade: GPT gets every term, one a line");
		c(Trade.Pairs("zh").Count == Trade.Terms.Count && Trade.Pairs("en").All(x => x.Other.Length > 0) &&
			Trade.Pairs("en").Count < Trade.Terms.Count && Trade.Pairs("ja").Count == 0, "trade: Soniox gets the terms of the partners' language");
		var roomTerms = SonioxEvent.Glossary(glossary, intoVietnamese: true, extra: Trade.Pairs("zh"));
		c(roomTerms.Pairs[0] == ("报价", "báo giá") && roomTerms.Pairs.Count(x => x.Source == "报价") == 1 &&
			roomTerms.Pairs.Contains(("冻品", "hàng đông lạnh")) && roomTerms.Pairs.Count == Trade.Terms.Count + 1,
			$"trade: the room's session: the user's glossary first, then every trade term not in it: {roomTerms.Pairs.Count}");
		c(roomTerms.Terms.Contains("榴莲") && !roomTerms.Terms.Contains("sầu riêng"), "trade: the partners' words to hear in the room");
		var mineTerms = SonioxEvent.Glossary(glossary, intoVietnamese: false, extra: Trade.Pairs("zh"));
		c(mineTerms.Pairs.Contains(("sầu riêng", "榴莲")) && mineTerms.Terms.Contains("sầu riêng"), "trade: the user's session: their Vietnamese to hear, and into Chinese");
		var about = new[] { ("setting", new string('x', 90)), Trade.About, ("topic", string.Concat(Enumerable.Repeat("chủ đề ", 28))), ("user", new string('u', 300)) };
		foreach (var extra in new[] { Trade.Pairs("zh"), Trade.Pairs("en") })
		{
			foreach (bool intoVietnamese in new[] { true, false })
			{
				var full = SonioxEvent.Glossary(glossary, intoVietnamese, extra);
				string whole = SonioxEvent.ConfigMessage("k", "stt-rt-v6", "vi", new[] { "zh", "vi" }, full.Terms, full.Pairs, true, about);
				var sources = full.Pairs.Select(x => x.Source).ToHashSet();
				// Each term in every way it is said ("cấp đông rời (IQF)": "cấp đông rời" and "IQF").
				c(whole.Length < 8_000 && extra.All(x => SonioxEvent.SpokenForms(intoVietnamese ? x.Other : x.Vietnamese).All(sources.Contains)),
					$"trade: the whole trade fits: {whole.Length} characters");
			}
		}
		// A term is listened for, and translated, the way it is said: never with its brackets.
		c(SonioxEvent.SpokenForms("cấp đông rời (IQF)").SequenceEqual(new[] { "cấp đông rời", "IQF" }) &&
			SonioxEvent.SpokenForms("chanh leo (chanh dây)").SequenceEqual(new[] { "chanh leo", "chanh dây" }) &&
			SonioxEvent.SpokenForms("Pò Chài (đối diện Tân Thanh)").SequenceEqual(new[] { "Pò Chài" }) &&
			SonioxEvent.SpokenForms("na (mãng cầu)").SequenceEqual(new[] { "mãng cầu" }) && SonioxEvent.SpokenForms("tôm nõn (PD)").SequenceEqual(new[] { "tôm nõn" }) &&
			SonioxEvent.SpokenForms("报价（quotation）").SequenceEqual(new[] { "报价", "quotation" }) && SonioxEvent.SpokenForms("冻品").SequenceEqual(new[] { "冻品" }) &&
			SonioxEvent.SpokenForms("sầu riêng").SequenceEqual(new[] { "sầu riêng" }), "soniox: a term as it is said: the name, and another name in its brackets");
		c(mineTerms.Pairs.Contains(("cấp đông rời", "单冻")) && mineTerms.Pairs.Contains(("IQF", "单冻")) &&
			!mineTerms.Pairs.Any(x => x.Source.Contains('(')) && !mineTerms.Terms.Any(x => x.Contains('(')) &&
			mineTerms.Terms.Contains("cấp đông rời") && mineTerms.Terms.Contains("IQF"),
			"soniox: the user's session: a bracketed term is heard and translated either way it is said");
		c(roomTerms.Pairs.Contains(("单冻", "cấp đông rời (IQF)")) && roomTerms.Pairs.Contains(("浦寨", "Pò Chài (đối diện Tân Thanh)")),
			"soniox: the room's session: the user reads the Vietnamese term whole");
		var bracketed = SonioxEvent.Glossary("báo giá (quotation) = 报价 (bao jia)\n12/2026 = 2026年12月\n500 = 500", intoVietnamese: false);
		c(bracketed.Pairs.Select(x => $"{x.Source}>{x.Target}").SequenceEqual(new[] { "báo giá>报价", "quotation>报价" }) &&
			!bracketed.Terms.Contains("500") && !bracketed.Terms.Contains("12/2026") && bracketed.Terms.Contains("2026年12月"),
			"soniox: the user's own glossary: the partners read no brackets, a bare number is no word to listen for: " +
			string.Join(" | ", bracketed.Pairs.Select(x => $"{x.Source}>{x.Target}")) + " ; " + string.Join(" | ", bracketed.Terms));
		// What Soniox is told about the talk: short labels in `general`, the longer background in `text`.
		{
			var brief = SonioxEvent.About(trade: true, topic: " báo giá\nmáy CNC ", profile: "");
			c(brief.General.Select(x => x.Key).SequenceEqual(new[] { "setting", "domain", "topic" }) && brief.General[^1].Value == "báo giá máy CNC" && brief.Text.Length == 0,
				"soniox: a short topic is a label");
			var lengthy = SonioxEvent.About(trade: false, topic: string.Concat(Enumerable.Repeat("đàm phán giá sầu riêng ", 6)),
				profile: " Tôi là Minh, công ty Mộc Sinh,\nxuất khẩu sầu riêng. ");
			c(lengthy.General.Select(x => x.Key).SequenceEqual(new[] { "setting" }) && lengthy.Text.StartsWith("Chủ đề cuộc họp: đàm phán giá sầu riêng") &&
				lengthy.Text.EndsWith("\nNgười dùng: Tôi là Minh, công ty Mộc Sinh, xuất khẩu sầu riêng."),
				"soniox: a long topic and who the user is are background: " + lengthy.Text);
			var told = JsonNode.Parse(SonioxEvent.ConfigMessage("k", "stt-rt-v6", "vi", new[] { "zh", "vi" }, Array.Empty<string>(),
				Array.Empty<(string, string)>(), speakers: true, about: lengthy.General, background: lengthy.Text))!;
			c((string?)told["context"]!["text"] == lengthy.Text && told["context"]!["general"]!.AsArray().Count == 1,
				"soniox: the background goes to Soniox's text context");
			string bare = SonioxEvent.ConfigMessage("k", "stt-rt-v6", "vi", new[] { "zh", "vi" }, Array.Empty<string>(),
				Array.Empty<(string, string)>(), speakers: true, about: brief.General);
			c(!bare.Contains("\"text\""), "soniox: no background, no text context");
			var most = SonioxEvent.About(trade: true, topic: new string('x', 600), profile: new string('u', 900));
			c(most.Text.Length <= 500 + 300 + 40, $"soniox: the background is bounded: {most.Text.Length}");
		}
		string longGlossary = string.Join("\n", Enumerable.Range(1, 400).Select(i => $"thuật ngữ số {i} = 术语{i}"));
		var crowded = SonioxEvent.Glossary(longGlossary, intoVietnamese: true, extra: Trade.Pairs("en"));
		string crowdedConfig = SonioxEvent.ConfigMessage("k", "stt-rt-v6", "vi", new[] { "en", "vi" }, crowded.Terms, crowded.Pairs, true, about);
		c(crowdedConfig.Length < 8_500 && crowded.Pairs[0].Source == "术语1" && crowded.Terms[0] == "thuật ngữ số 1",
			$"soniox: a very long glossary: its first lines kept, under Soniox's limit: {crowdedConfig.Length} characters");

		var transcript = new SonioxTranscript("vi");
		c(transcript.Take(T(Token("这个", final: false))).Count == 0 && transcript.Current.Text == "这个", "transcript: the guess shows at once");
		c(transcript.Take(T(Token("这个"), Token("价格", final: false))).Count == 0 && transcript.Current.Text == "这个价格", "transcript: settled words, then the guess");
		c(transcript.Take(T(Token("价格"), Token("Giá", translation: true), Token(" này", final: false, translation: true))).Count == 0 &&
			transcript.Current.Translation == "Giá này", "transcript: its translation comes as it goes");
		var finished = transcript.Take(T(Token(" này", translation: true), Token("<end>", language: "")));
		c(finished.SequenceEqual(new[] { S("这个价格", "Giá này") }), "transcript: finished at its end: " + Texts(finished));
		c(transcript.Current.IsEmpty && !transcript.Ended, "transcript: the next starts empty");
		c(transcript.Take(T(Token("好"), Token("<end>", language: ""))).Count == 0 && transcript.Ended, "transcript: waits for the translation");
		c(transcript.Take(T(Token("Được", translation: true))).SequenceEqual(new[] { S("好", "Được") }), "transcript: the late translation finishes it");
		transcript.Take(T(Token("谢谢"), Token("<end>", language: "")));
		var next = transcript.Take(T(Token("再见", final: false)));
		c(next.SequenceEqual(new[] { S("谢谢") }) && transcript.Current.Text == "再见", "transcript: the next sentence begins: the last ends as it is");
		var vietnamese = new SonioxTranscript("vi");
		var said = vietnamese.Take(T(Token("Chào anh", language: "vi"), Token("<fin>", language: "")));
		c(said.SequenceEqual(new[] { S("Chào anh", language: "vi") }), "transcript: Vietnamese needs no translation");
		c(vietnamese.Take(T(Token("<end>", language: ""))).Count == 0 && vietnamese.Finish() == null, "transcript: an end with nothing said is nothing");

		var split = new SonioxTranscript("vi") { Splits = true };
		c(split.Take(T(Spoken("这个价格", "1"), Spoken("可以吗？", "1"))).Count == 0, "split: a short question goes on until its end");
		split.Take(T(Token("Giá này", translation: true), Token(" được không?", final: false, translation: true)));
		c(split.Current.Translation == "Giá này được không?", "split: Soniox's translation shows on the sentence being said");
		var first = split.Take(T(Token(" được không?", translation: true), Spoken("Được anh", "2", "vi")));
		c(first.SequenceEqual(new[] { S("这个价格可以吗？", "Giá này được không?", speaker: "1") }) && split.Current.Text == "Được anh" &&
			split.Current.Speaker == "2" && split.Current.Translation.Length == 0, "split: another speaker: the first sentence ends, with its translation: " + Texts(first));
		var longOne = split.Take(T(Spoken("那我们下周一确认订单", "3"), Spoken("因为这个月比较忙。", "3")));
		c(longOne.SequenceEqual(new[] { S("Được anh", language: "vi", speaker: "2"), S("那我们下周一确认订单因为这个月比较忙。", speaker: "3") }),
			"split: a third speaker, whose long speech is cut at its full stop: " + Texts(longOne));
		split.Take(T(Token("Vậy thứ Hai tuần sau chúng ta xác nhận đơn hàng", translation: true)));
		c(split.Previews.Select(x => x.Translation).SequenceEqual(new[] { "Vậy thứ Hai tuần sau chúng ta xác nhận đơn hàng" }) && split.Current.Translation.Length == 0,
			"split: the translation after a cut at a full stop is the cut sentence's");
		split.Take(T(Token(" vì tháng này", final: false, translation: true), Spoken("另外", "3", final: false), Token("Ngoài ra", final: false, translation: true)));
		c(split.Previews.FirstOrDefault()?.Translation == "Vậy thứ Hai tuần sau chúng ta xác nhận đơn hàng vì tháng này" &&
			split.Current.Translation == "Ngoài ra", "split: guessed pieces: before the next guessed words, the cut sentence's; after them, the one being said");
		split.Take(T(Token(" vì tháng này khá bận.", translation: true), Spoken("另外", "3")));
		c(split.Previews.Select(x => x.Translation).SequenceEqual(new[] { "Vậy thứ Hai tuần sau chúng ta xác nhận đơn hàng vì tháng này khá bận." }) &&
			split.Current.Text == "另外", "split: its last piece still shows with the next words settling");
		split.Take(T(Token("Ngoài ra", translation: true)));
		c(split.Previews.Count == 0 && split.Current.Translation == "Ngoài ra", "split: after them, every piece is the new sentence's");
		var english = split.Take(T(Spoken("我觉得没问题。", "3"), Spoken("Sounds", "3", "en"), Spoken(" good", "3", "en")));
		c(english.Count == 1 && english[0].Text == "另外我觉得没问题。" && split.Current.Text == "Sounds good" && split.Current.Language == "en",
			"split: another language after a sentence: " + Texts(english));
		c(split.Take(T(Spoken("<end>", ""))).Count == 0 && split.Ended, "split: an end without a full stop is a pause");
		split.Take(T(Token("Nghe được đấy.", translation: true)));
		c(split.Current.Translation == "Nghe được đấy." && split.Previews.Count == 0, "split: its translation, after the pause, is its own");
		c(Equals(split.Finish(), S("Sounds good", "Nghe được đấy.", "en", "3")), "split: ended after a quiet moment, translation and all");
		var done = split.Take(T(Spoken("好的。", "1"), Spoken("<end>", "")));
		c(done.SequenceEqual(new[] { S("好的。", speaker: "1") }), "split: a full stop, then the end: finished at once");
		split.Take(T(Token("Được.", translation: true)));
		c(split.Previews.FirstOrDefault()?.Translation == "Được." && split.Current.IsEmpty, "split: its translation, after the end, is its own");

		var pause = new SonioxTranscript("vi") { Splits = true };
		c(pause.Take(T(Spoken("如果订五百台，", "1"), Spoken("<end>", ""))).Count == 0 && pause.Ended, "pause: a pause after a comma waits");
		c(pause.Take(T(Spoken("便宜一点吗？", "1"))).Count == 0 && !pause.Ended && pause.Current.Text == "如果订五百台，便宜一点吗？", "pause: the speaker goes on: the same sentence");
		c(pause.Take(T(Spoken("<end>", ""))).Select(x => x.Text).SequenceEqual(new[] { "如果订五百台，便宜一点吗？" }), "pause: and ends at its question mark");
		pause.Take(T(Spoken("那个", "1"), Spoken("<end>", "")));
		var other = pause.Take(T(Spoken("好", "2"), Spoken("的", "2")));
		c(other.Select(x => x.Text).SequenceEqual(new[] { "那个" }) && pause.Current.Text == "好的" && pause.Current.Speaker == "2",
			"pause: someone else after a pause: the paused sentence ends at once");
		pause.Take(T(Spoken("<end>", "")));
		c(pause.Ended && pause.Take(T(Spoken("<fin>", ""))).Select(x => x.Text).SequenceEqual(new[] { "好的" }), "pause: a turn ended on purpose ends it");

		var over = new SonioxTranscript("vi") { Splits = true };
		c(over.Take(T(Spoken("这个价格", "1"), Spoken("可以", "2"))).SequenceEqual(new[] { S("这个价格", speaker: "1") }) && over.Current.Text == "可以" && over.Current.Speaker == "2",
			"speakers: a confirmed two-syllable interruption belongs to speaker two");
		c(over.Take(T(Spoken("便宜吗？", "1"))).SequenceEqual(new[] { S("可以", speaker: "2") }), "speakers: the previous speaker resumes as a separate turn");
		c(over.Take(T(Spoken("<end>", ""))).SequenceEqual(new[] { S("便宜吗？", speaker: "1") }), "speakers: no short response is merged into someone else's sentence");
		var shortTurn = over.Take(T(Spoken("这个型号", "1"), Spoken("好的", "2")));
		var theirs = over.Take(T(Spoken("没问题", "2")));
		c(shortTurn.SequenceEqual(new[] { S("这个型号", speaker: "1") }) && theirs.Count == 0 && over.Current.Text == "好的没问题" && over.Current.Speaker == "2",
			"speakers: the next confirmed words extend their own turn");

		var four = new SonioxTranscript("vi") { Splits = true };
		var turns = four.Take(T(Spoken("Please confirm", "1", "en"), Spoken("好的", "2"), Spoken("Wait", "3", "en"), Spoken("明天", "4")));
		c(turns.Select(x => x.Speaker).SequenceEqual(new[] { "1", "2", "3" }) && four.Current.Speaker == "4" && four.Current.Text == "明天",
			"speakers: four alternating English/Chinese speakers keep even one-word replies");
		four.Take(T(new SonioxToken("Vui lòng xác nhận", false, true, "vi", "1"), new SonioxToken("Được", false, true, "vi", "2")));
		c(four.Previews.Any(x => x.Speaker == "1" && x.Translation == "Vui lòng xác nhận") && four.Previews.Any(x => x.Speaker == "2" && x.Translation == "Được") && four.Current.Translation.Length == 0,
			"speakers: delayed provisional translations for two earlier speakers do not leak to speaker four");
		four.Take(T(new SonioxToken("Xin xác nhận", true, true, "vi", "1"), new SonioxToken("Được rồi", true, true, "vi", "2"), new SonioxToken("Chờ", true, true, "vi", "3"), new SonioxToken("Ngày mai", true, true, "vi", "4")));
		c(four.Previews.Any(x => x.Speaker == "1" && x.Translation == "Xin xác nhận") && four.Previews.Any(x => x.Speaker == "2" && x.Translation == "Được rồi") && four.Previews.Any(x => x.Speaker == "3" && x.Translation == "Chờ") && four.Current.Translation == "Ngày mai",
			"speakers: final translations replace guesses and return to their own retained turns");
		four.Take(T(Spoken("Again", "1", "en")));
		four.Take(T(new SonioxToken("Lại nữa", true, true, "vi", "1", SourceLanguage: "en")));
		c(four.Current.Translation == "Lại nữa", "speakers: a returning speaker's untranslated turn continues instead of being dropped");
		var repeated = new SonioxTranscript("vi") { Splits = true };
		bool allRounds = true;
		for (int turn = 0; turn < 24; turn++)
		{
			string speaker = (turn % 4 + 1).ToString();
			string language = turn % 2 == 0 ? "en" : "zh";
			repeated.Take(T(Spoken("Turn " + turn, speaker, language)));
			repeated.Take(T(new SonioxToken("Lượt " + turn, true, true, "vi", speaker, SourceLanguage: language)));
			allRounds &= repeated.Current.Translation == "Lượt " + turn;
		}
		c(allRounds, "speakers: 24 alternating turns across four speakers keep translations after the retention limit");
		var unresolved = new SonioxTranscript("vi") { Splits = true };
		unresolved.Take(T(Spoken("First", "1", "en"), Spoken("好", "2"), Spoken("Again", "1", "en")));
		unresolved.Take(T(new SonioxToken("Ambiguous", true, true, "vi", "1", SourceLanguage: "en")));
		c(unresolved.Current.Translation.Length == 0, "speakers: truly ambiguous untranslated same-speaker turns do not receive guessed text");
		var retract = new SonioxTranscript("vi") { Splits = true };
		retract.Take(T(Spoken("First", "1", "en"), Spoken("好", "2")));
		retract.Take(T(new SonioxToken("Một", false, true, "vi", "1", SourceLanguage: "en")));
		retract.Take(Array.Empty<SonioxToken>());
		c(retract.Previews.Any(sentence => sentence.Speaker == "1" && sentence.Translation.Length == 0), "speakers: empty replacement tails retract an older turn's provisional translation");
		four.Take(T(Spoken("unknown", "", "en")));
		c(four.Current.Speaker.Length == 0, "speakers: missing identity is kept unknown");
		var provisional = new SonioxTranscript("vi") { Splits = true };
		provisional.Take(T(Spoken("Please", "1", "en"), Spoken("yes", "2", "en", final: false)));
		c(provisional.Current.Text == "Please" && provisional.Current.Speaker == "1", "speakers: provisional identity cannot relabel confirmed words");

		var lead = new SonioxTranscript("vi") { Splits = true };
		var mostly = lead.Take(T(Spoken("Dạ, ", "1", "vi"), Spoken("王总，我们下周一确认订单。", "1"), Spoken("<end>", "")));
		c(mostly.FirstOrDefault()?.Language == "zh", "language: a Vietnamese word, then Chinese: Chinese");
		c(lead.Take(T(Spoken("OK，", "2", "en"), Spoken("那我们下周一确认", "2"))).Count == 0 && lead.Current.Language == "zh", "language: an English word, then Chinese: Chinese");

		var twice = new SonioxTranscript("vi") { Splits = true };
		var endedOne = twice.Take(T(Spoken("好的。", "1"), Spoken("<end>", ""), Token("Được", final: false, translation: true)));
		c(endedOne.Select(x => x.Text).SequenceEqual(new[] { "好的。" }) && twice.Previews.Select(x => x.Translation).SequenceEqual(new[] { "Được" }), "guess: its guessed translation shows");
		twice.Take(T(Token("Được rồi.", translation: true)));
		c(twice.Previews.Select(x => x.Translation).SequenceEqual(new[] { "Được rồi." }), "guess: settled, it replaces the guess");

		var reach = new SonioxTranscript("vi") { Splits = true };
		static SonioxToken At(string text, int start, bool final = true) => new(text, final, false, "zh", "1", start, start + 400);
		reach.Take(T(At("这个月的订单", 0), At("我们已经", 500, final: false)));
		c(reach.Current.CoveredMs == null && reach.Current.EndMs == 900, "reach: words without a translation yet: none of them reached");
		reach.Take(T(Token("Đơn hàng tháng này", translation: true), At("我们已经", 500, final: false)));
		c(reach.Current.CoveredMs == 400, $"reach: a settled piece reaches the words settled before it: {reach.Current.CoveredMs}");
		reach.Take(T(At("我们已经", 500), At("安排生产了，", 1000, final: false), Token(" chúng tôi đã", final: false, translation: true)));
		c(reach.Current.CoveredMs == 1400, $"reach: a guessed piece reaches the guessed words before it: {reach.Current.CoveredMs}");
		reach.Take(T(At("安排生产了，", 1000), Token(" chúng tôi đã sắp xếp sản xuất,", translation: true)));
		c(reach.Current.CoveredMs == 1400, "reach: settled, as far");
		var longSpeech = reach.Take(T(At("预计下周三可以发货。", 1500)));
		c(longSpeech.Count == 1 && reach.Previews.FirstOrDefault()?.CoveredMs == 1400, "reach: a long speech cut at its full stop: its translation still to come");
		reach.Take(T(Token(" dự kiến thứ Tư tuần sau giao hàng.", translation: true)));
		c(reach.Previews.FirstOrDefault()?.CoveredMs == 1900, $"reach: its last piece reaches its last word: {reach.Previews.FirstOrDefault()?.CoveredMs}");

		// The meeting's own numbers for the room's voices (the phones' Tests/Conversation).
		{
			static SonioxToken Said(string text, string speaker, bool final = true) => new SonioxToken(text, final, false, "zh", speaker);
			static string Numbers(List<SonioxToken> tokens) => string.Join(",", tokens.Select(token => token.Speaker));
			var roster = new SpeakerRoster();
			// The user's own voice was Soniox's "1" and taken out before: the first partner kept is Người 1.
			c(Numbers(roster.Number(T(Said("你好", "2"), Said("好", "3", final: false)))) == "1,2", "roster: numbered as they are first heard; a guess shows under the number it would get");
			c(roster.Count == 1, "roster: a guess takes no number");
			c(Numbers(roster.Number(T(Said("好的", "5"), Said("", "")))) == "2,", "roster: the guess was taken back: no gap");
			c(Numbers(roster.Number(T(Said("嗯", "3", final: false), Said("对", "4", final: false), Said("是", "2")))) == "3,4,1", "roster: two guessed voices at once are not one; a known voice keeps its number");
			c(roster.Number(T(new SonioxToken("Vâng", true, true, "vi", "5")))[0].Speaker == "2", "roster: the translation carries its speaker's number");
			roster.NewSession();
			c(Numbers(roster.Number(T(Said("我们", "1"), Said("可以", "2"), Said("吗", "1")))) == "3,4,3", "roster: a new session numbers its voices anew: none takes a number someone had");
			c(new SpeakerRoster(6).Number(T(Said("好", "1")))[0].Speaker == "7", "roster: a meeting taken up again goes on from its last number");
			c(SpokenContext.SpeakerOf(false, "2", "Anh Vương") == "Người 2 (Anh Vương)" && SpokenContext.SpeakerOf(false, "2") == "Người 2"
				&& SpokenContext.SpeakerOf(true, "2", "x") == "User" && SpokenContext.SpeakerOf(false, "", "x") == "Participant", "roster: who GPT is told spoke, with the user's name for them");
			// A colour for each voice told apart; a person named again under a new number keeps theirs.
			var two = new Dictionary<string, string> { ["2"] = "Chị Lý", ["4"] = "Chị Lý" };
			c(VoicePalette.Index("1") == 0 && VoicePalette.Index("2") == 1 && VoicePalette.Index("9") == 0 && VoicePalette.Index("") == null
				&& VoicePalette.Index(null) == null && VoicePalette.Index("x") == null && VoicePalette.Index("0") == null, "voices: a colour for each voice told apart, none for the others");
			c(VoicePalette.Index("4", two) == 1 && VoicePalette.Index("4", new Dictionary<string, string> { ["2"] = "Chị Lý" }) == 3 && VoicePalette.Index("2", two) == 1,
				"voices: a person named again under a new number keeps their colour");
			static double Luminance(string hex)
			{
				static double Channel(int value) { double c = value / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
				int rgb = Convert.ToInt32(hex.TrimStart('#'), 16);
				return 0.2126 * Channel((rgb >> 16) & 255) + 0.7152 * Channel((rgb >> 8) & 255) + 0.0722 * Channel(rgb & 255);
			}
			c(VoicePalette.Inks.Count == 8 && VoicePalette.Inks.Distinct().Count() == 8 && VoicePalette.Inks.All(ink => 1.05 / (Luminance(ink) + 0.05) >= 4.5),
				"voices: every ink reads at 4.5:1 or better on white");
			c(SpokenPrompt.Spoken("Vietnamese").Contains("the same name is the same person") && SpokenPrompt.SummaryInstructions.Contains("or the name the user gave that person"), "roster: GPT is told what the names mean");
		}
		var voices = new MyVoiceFilter();
		static SonioxToken Voiced(string text, string speaker, string language, double at) =>
			new(text, true, false, language, speaker, (int)(at * 1000), (int)(at * 1000) + 300);
		c(voices.Filter(T(Voiced("这个价格", "1", "zh", 1.0)), 0.0).Count == 1, "my voice: before any turn, everything passes");
		voices.Began(10.0);
		var inTurn = voices.Filter(T(Voiced("Anh gửi", "2", "vi", 10.2), Voiced("OK", "2", "en", 11.0), Token("Được", translation: true),
			Voiced("等一下", "1", "zh", 11.5), Token("Đợi chút", translation: true), Voiced("hello", "3", "en", 12.0)), 0.0);
		c(inTurn.Select(x => x.Text).SequenceEqual(new[] { "等一下", "Đợi chút" }),
			"my voice: in a turn the user's words go, a partner's voice stays, an unknown one goes: " + string.Join(",", inTurn.Select(x => x.Text)));
		voices.Filter(T(Voiced("của tôi", "2", "vi", 12.2)), 0.0);
		var delayedVoice = voices.Filter(T(new SonioxToken("Đối tác nói", true, true, "vi", "1"), new SonioxToken("Lời của tôi", true, true, "zh", "2")), 0.0);
		c(delayedVoice.Select(x => x.Text).SequenceEqual(new[] { "Đối tác nói" }), "my voice: delayed partner translation follows its speaker, not the most recent user utterance");
		voices.Ended(13.0);
		c(voices.Filter(T(Voiced("好的", "3", "zh", 13.2)), 0.0).Count == 0, "my voice: a moment after the turn, still the user's");
		c(voices.Filter(T(Voiced("好的", "3", "zh", 14.0)), 0.0).Count == 1, "my voice: after it, everyone passes");
		c(voices.Filter(T(Voiced("vâng", "2", "vi", 1.5)), 0.0).Count == 1 && voices.Filter(T(Voiced("vâng", "2", "vi", 1.5)), 10.0).Count == 0,
			"my voice: a session opened again counts its times from where its sound begins");
		var vang = new MyVoiceFilter();
		vang.Filter(T(Voiced("这个价格可以吗", "1", "zh", 1.0), Voiced("OK", "5", "en", 3.0)), 0.0);
		vang.Began(10.0);
		vang.Filter(T(Voiced("vâng", "1", "vi", 10.2)), 0.0);
		c(vang.Filter(T(Voiced("等一下", "1", "zh", 11.0)), 0.0).Count == 1, "my voice: a partner's 'vâng' in a turn: still a partner");
		c(vang.Filter(T(Voiced("deal", "5", "en", 11.5)), 0.0).Count == 0, "my voice: one English word outside the turns: not yet a partner");
		vang.Ended(12.0);
		vang.Began(20.0);
		c(vang.Filter(T(Voiced("价格不能再低了", "1", "zh", 21.0)), 0.0).Count == 1, "my voice: in a later turn too");
		vang.Filter(T(Voiced("Dạ bên em đồng ý với giá này", "1", "vi", 22.0)), 0.0);
		c(vang.Filter(T(Voiced("OK", "1", "en", 23.0)), 0.0).Count == 0, "my voice: the user's own voice, whatever number it had");
		vang.NewSession();
		vang.Filter(T(Voiced("好的", "3", "zh", 1.0)), 30.0);
		vang.Began(35.0);
		c(vang.Filter(T(Voiced("等一下", "1", "zh", 6.0)), 30.0).Count == 0, "my voice: after it is opened again, numbers known before mean nothing");

		var resumed = new SonioxTranscript("vi") { Splits = true };
		resumed.Take(T(Spoken("如果你们订五百台，", "1"), Spoken("<end>", "")));
		c(!resumed.HasGuess, "guess: paused, nothing guessed");
		resumed.Take(T(Spoken("我们可以", "1", final: false)));
		c(resumed.Ended && resumed.HasGuess && resumed.ShowsGuess, "guess: the speaker goes on: guessed");
		c(resumed.Take(T(Spoken("我们可以便宜。", "1"), Spoken("<end>", ""))).Select(x => x.Text).SequenceEqual(new[] { "如果你们订五百台，我们可以便宜。" }), "guess: settled: one sentence");
		resumed.Take(T(Spoken("嗯", "2", final: false)));
		c(resumed.Take(Array.Empty<SonioxToken>()).Count == 0 && resumed.Current.IsEmpty && !resumed.ShowsGuess, "guess: a guess taken back is gone");

		var pressed = new SonioxTranscript("vi") { Splits = true };
		pressed.Take(T(Spoken("这个价格可以吗？", "1")));
		c(pressed.EndHere().Select(x => x.Text).SequenceEqual(new[] { "这个价格可以吗？" }), "turn: a question ends as the user begins to speak");
		pressed.Take(T(Spoken("那个", "2")));
		c(pressed.EndHere().Count == 0 && pressed.Ended, "turn: without a full stop: a pause");
		var stillGuessed = new SonioxTranscript("vi") { Splits = true };
		stillGuessed.Take(T(Spoken("这个价格", "1"), Spoken("可以吗？", "1", final: false)));
		c(stillGuessed.EndHere().Count == 0 && !stillGuessed.Ended, "turn: words still guessed: they settle first");
		var shortPhrase = new SonioxTranscript("vi") { Splits = true };
		shortPhrase.Take(T(Spoken("好", "1"), Spoken("OK", "1", "en"), Spoken("的", "1")));
		c(shortPhrase.Current.Text == "好OK的", "language: a word of English in a short phrase stays in it");
		var cutShort = new SonioxTranscript("vi") { Splits = true };
		cutShort.Take(T(Spoken("我们这个价格", "1")));
		cutShort.Take(T(Token("Giá này của chúng tôi", translation: true)));
		var cutOff = cutShort.Take(T(Spoken("好的", "2")));
		c(cutOff.Count == 1, "speakers: short replies split immediately on confirmed identity");
		cutShort.Take(T(Token("Được", translation: true)));
		cutShort.Take(T(Spoken("没问题", "2")));
		cutShort.Take(T(Token(", không vấn đề", translation: true)));
		c(cutOff.FirstOrDefault()?.Translation == "Giá này của chúng tôi" && cutShort.Current.Translation == "Được, không vấn đề" && cutShort.Previews.Count == 0,
			"speakers: the next speaker's translation is theirs");
		var timed = new SonioxTranscript("vi");
		timed.Take(T(new SonioxToken("好", true, false, "zh", StartMs: 1700, EndMs: 1840), new SonioxToken("的", false, false, "zh", StartMs: 1900, EndMs: 2100)));
		c(timed.Current.StartMs == 1700 && timed.Current.EndMs == 2100, "transcript: a sentence says where its words begin and end");
		var monologue = new SonioxTranscript("vi") { Splits = true };
		var clause = monologue.Take(T(Spoken(string.Concat(Enumerable.Repeat("我们", 20)) + "，", "1"), Spoken("然后", "1")));
		c(clause.Count == 1 && clause[0].Text.EndsWith("，") && monologue.Current.Text == "然后", "split: a very long speech is cut at a comma");
		c(monologue.Take(T(Spoken("我们，", "1"))).Count == 0, "split: a short one is not");
		var mixed = new SonioxTranscript("zh") { Splits = true };
		var quote = mixed.Take(T(Spoken("Anh gửi giúp em cái", "", "vi"), Spoken(" quotation", "", "en"), Spoken(" nhé", "", "vi")));
		c(quote.Count == 0 && mixed.Current.Text == "Anh gửi giúp em cái quotation nhé", "language: an English word inside a Vietnamese sentence stays in it");
	}

	/// <summary>The voice read faster while it is behind: shorter, the pitch kept, without clicks.</summary>
	private static void StretcherChecks(Action<bool, string> c)
	{
		static short[] Tone(int samples, double hertz = 200, int start = 0) => Enumerable.Range(start, samples)
			.Select(i => (short)Math.Round(10_000 * Math.Sin(2 * Math.PI * hertz * i / Pcm.Rate))).ToArray();
		static int Crossings(IReadOnlyList<short> s)
		{
			int n = 0;
			for (int i = 1; i < s.Count; i++) if ((s[i - 1] < 0) != (s[i] < 0)) n++;
			return n;
		}
		static int Jump(IReadOnlyList<short> s)
		{
			int most = 0;
			for (int i = 1; i < s.Count; i++) most = Math.Max(most, Math.Abs(s[i] - s[i - 1]));
			return most;
		}

		short[] second = Tone(Pcm.Rate);
		var plain = new SpeechStretcher();
		var same = new List<short>();
		plain.Push(second);
		plain.Process(same);
		c(same.SequenceEqual(second) && plain.Rendered == Pcm.Rate && plain.Held == 0, "stretch: at normal speed the sound passes as it is");

		var fast = new SpeechStretcher { Tempo = 1.35f };
		var quick = new List<short>();
		short[] twoSeconds = Tone(2 * Pcm.Rate);
		fast.Push(twoSeconds);
		fast.Process(quick);
		fast.Flush(quick);
		double expected = twoSeconds.Length / 1.35;
		c(Math.Abs(quick.Count - expected) < expected * 0.05, $"stretch: at 1.35× two seconds last {quick.Count / (double)Pcm.Rate:0.00} s");
		double pitch = Crossings(quick) / (double)quick.Count / (Crossings(twoSeconds) / (double)twoSeconds.Length);
		c(Math.Abs(pitch - 1) < 0.03, $"stretch: the pitch is kept ({pitch:0.000})");
		c(fast.Held == 0 && fast.Rendered == twoSeconds.Length, "stretch: everything given is rendered once flushed");
		c(Jump(quick) < 2_000, $"stretch: no clicks at 1.35× (largest step {Jump(quick)})");

		var changing = new SpeechStretcher();
		var changed = new List<short>();
		int at = 0;
		foreach (float tempo in new[] { 1f, 1.35f, 1.2f, 1f, 1.35f, 1f })
		{
			changing.Tempo = tempo;
			for (int piece = 0; piece < 5; piece++)
			{
				changing.Push(Tone(2_400, start: at));
				at += 2_400;
				changing.Process(changed);
			}
		}
		changing.Flush(changed);
		c(Jump(changed) < 2_000 && changing.Rendered == at && changing.Held == 0, $"stretch: speeds changed on the way, no clicks (largest step {Jump(changed)})");

		var whole = new SpeechStretcher { Tempo = 1.2f };
		var wholeOut = new List<short>();
		whole.Push(twoSeconds);
		whole.Process(wholeOut);
		whole.Flush(wholeOut);
		var pieces = new SpeechStretcher { Tempo = 1.2f };
		var piecesOut = new List<short>();
		for (int i = 0; i < twoSeconds.Length; i += 777)
		{
			pieces.Push(twoSeconds.AsSpan(i, Math.Min(777, twoSeconds.Length - i)));
			pieces.Process(piecesOut);
		}
		pieces.Flush(piecesOut);
		c(wholeOut.SequenceEqual(piecesOut), "stretch: given in pieces, the same sound as given whole");

		var tail = new SpeechStretcher { Tempo = 1.35f };
		var tailOut = new List<short>();
		tail.Push(Tone(300));
		tail.Process(tailOut);
		tail.Flush(tailOut);
		c(tailOut.Count == 300 && tail.Held == 0, "stretch: a scrap too short to stretch is played as it is");

		var dropped = new SpeechStretcher { Tempo = 1.35f };
		dropped.Push(Tone(5_000));
		dropped.Process(new List<short>());
		dropped.Reset(10_000);
		var afterReset = new List<short>();
		dropped.Flush(afterReset);
		c(afterReset.Count == 0 && dropped.Held == 0 && dropped.Rendered == 10_000, "stretch: stopped, nothing held is played");

		var clamp = new SpeechStretcher { Tempo = 2f };
		bool tooFast = Math.Abs(clamp.Tempo - 1.5f) < 1e-6;
		clamp.Tempo = float.NaN;
		c(tooFast && clamp.Tempo == 1f, "stretch: speed kept within bounds");
	}
}
