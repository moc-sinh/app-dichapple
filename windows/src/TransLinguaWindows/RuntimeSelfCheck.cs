using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TransLinguaWindows.Conversation;

namespace TransLinguaWindows;

public static class RuntimeSelfCheck
{
	public static async Task<bool> RunAsync()
	{
		Dictionary<string, bool> checks = new Dictionary<string, bool>();
		string errorType = null;
		try
		{
			checks["version"] = AppIdentity.DisplayVersion == "1.17.0";
			// @mentions: the block kept in the chat box, the pieces replaced around it, caret stops per piece.
			checks["mentions"] = MentionText.SelfTest();
			// Number warning: Chinese 万/亿 and Vietnamese triệu are the same amount; numbers against Chinese characters
			// count; a unit note in brackets and container codes do not.
			checks["numbers"] = MeaningCheck.Compare("价格5万一吨", "giá 50 nghìn một tấn").IsEmpty && MeaningCheck.Compare("订500台", "đặt 500 chiếc").IsEmpty && MeaningCheck.Compare("Giá 50 triệu", "价格5000万").IsEmpty && MeaningCheck.Compare("40斤", "40 cân (20 kg)").IsEmpty && MeaningCheck.Compare("giá 2,5 triệu", "price 2.5 million").IsEmpty && !MeaningCheck.Compare("giá 2,5 triệu", "price 25 million").IsEmpty && MeaningCheck.Compare("50千克", "50 kg").IsEmpty && MeaningCheck.Compare("cont CRSU6124767", "container CRSU6124767").IsEmpty;
			// Rules from the mobile apps: number writing per target, how Vietnamese chat says things, the tone, Thai/Lao/Khmer,
			// trade terms in one long fixed prefix.
			string incoming = Instructions(new AppSettings(), new AssistantRequest("translate", "价格5万", "auto", "vi", "auto", "polite", ChatContextSnapshot.Empty, "incoming"));
			string outgoing = Instructions(new AppSettings(), new AssistantRequest("translate", "giá 5 triệu", "auto", "zh-Hans", "auto", "polite", ChatContextSnapshot.Empty, "outgoing"));
			int shared = 0;
			while (shared < Math.Min(incoming.Length, outgoing.Length) && incoming[shared] == outgoing[shared])
			{
				shared++;
			}
			checks["prompt_rules"] = incoming.Contains("5万 = 50 nghìn") && incoming.Contains("Hán Việt") && incoming.Contains("chân gà | 鸡爪") && incoming.Contains("Viêng Chăn") && !incoming.Contains("How Vietnamese chat says things") && outgoing.Contains("1 triệu = 100万") && outgoing.Contains("How Vietnamese chat says things") && outgoing.Contains("polite and warm") && shared >= 4000 && !Instructions(new AppSettings { TradeTermsEnabled = false }, new AssistantRequest("translate", "x", "auto", "vi", "auto", "polite", ChatContextSnapshot.Empty, "incoming")).Contains("鸡爪");
			// Answer shape: native Luna high reasoning, no artificial notes, optional meaning after the translation.
			AssistantRequest send = new AssistantRequest("translate", "giá 5 triệu", "auto", "zh-Hans", "auto", "polite", ChatContextSnapshot.Empty, "outgoing");
			AssistantRequest read = new AssistantRequest("translate", "价格5万", "auto", "vi", "auto", "polite", ChatContextSnapshot.Empty, "incoming");
			checks["answer_shape"] = SchemaKeys(new AppSettings(), send).SequenceEqual(new string[3] { "detected_language", "result", "translation_back_vi" }) && SchemaKeys(new AppSettings { Model = AppSettings.LunaModel }, send).SequenceEqual(new string[3] { "detected_language", "result", "translation_back_vi" }) && AssistantClient.DirectBody(new AppSettings { Model = AppSettings.LunaModel }, send, stream: false)["reasoning"]?["effort"]?.GetValue<string>() == "high" && SchemaKeys(new AppSettings { Model = AppSettings.LunaModel }, read).SequenceEqual(new string[2] { "detected_language", "result" }) && SchemaKeys(new AppSettings { MeaningCheckEnabled = false }, send).SequenceEqual(new string[2] { "detected_language", "result" });
			// "Về bạn" reaches the AI both ways.
			AppSettings about = new AppSettings { Gender = 2, Addressing = "tôi xưng em", Profile = "phụ trách mua hàng" };
			checks["about_user"] = Instructions(about, send).Contains("The user is female.") && Instructions(about, send).Contains("tôi xưng em") && Instructions(about, read).Contains("About the user: phụ trách mua hàng") && !incoming.Contains("About the user");
			// "Tự động theo đối tác": the partner's language from what they wrote, never Vietnamese.
			checks["partner_language"] = PartnerLanguage.Detect("请问价格多少") == "zh-Hans" && PartnerLanguage.Detect("請問價格多少") == "zh-Hant" && PartnerLanguage.Detect("สวัสดีครับ") == "th" && PartnerLanguage.Detect("ສະບາຍດີ") == "lo" && PartnerLanguage.Detect("សួស្តី") == "km" && PartnerLanguage.Language("Anh gửi em báo giá nhé") == null && PartnerLanguage.Target("auto", ChatContextSnapshot.Empty, "km") == "km" && PartnerLanguage.Target("en", ChatContextSnapshot.Empty, "km") == "en";
			// Streamed answers: the translation is read before the meaning check is finished.
			checks["streaming_json"] = StreamingJson.TryReadStringProperty("{\"detected_language\":\"vi\",\"result\":\"好\",\"translation_back_vi\":\"Tố", "result", out bool whole) == "好" && whole && StreamingJson.TryReadStringProperty("{\"result\":\"好的", "result", out bool part) == "好的" && !part;
			// The owner's approval: only an Apps Script address is ever built in.
			checks["access_url"] = AccessService.Accepted(AccessService.BuiltInUrl) == AccessService.BuiltInUrl && AccessService.Accepted("https://example.com/exec") == "" && AccessService.Accepted("https://script.google.com/macros/s/x/exec") != "";
			short[] sound = { short.MinValue, -1, 0, 1, short.MaxValue };
			byte[] wav = Pcm.Wav(sound);
			BitConverter.GetBytes(int.MaxValue).CopyTo(wav, 40);
			checks["conversation_pcm"] = Pcm.Samples(Pcm.Data(sound)).SequenceEqual(sound) && Pcm.BodyOfWav(wav).SequenceEqual(Pcm.Data(sound));
			var segmenter = new SpeechSegmenter(.4);
			var utterances = new List<SpeechSegmenter.Utterance>();
			for (int i = 0; i < 35; i++) utterances.AddRange(segmenter.Push(Enumerable.Repeat((short)4000, SpeechSegmenter.Frame).ToArray()));
			for (int i = 0; i < 30; i++) utterances.AddRange(segmenter.Push(new short[SpeechSegmenter.Frame]));
			checks["conversation_segmenter"] = utterances.Count == 1 && segmenter.Flush() == null;
			var echo = new EchoGuard();
			echo.Spoke("Giá mười hai đô một ký", 10); echo.Stopped(13);
			checks["conversation_filter"] = TranscriptFilter.IsNoise("Cảm ơn các bạn đã theo dõi", 8) && !TranscriptFilter.IsNoise("Giá FOB là 12,5 đô một ký", 4) && echo.IsEcho("Giá mười hai đô một ký", 11, 14);
			var meeting = new Meeting { Topic = "Thử nghiệm", Summary = "Gửi báo giá" };
			meeting.Lines.Add(new Meeting.Line(meeting.Started, false, "zh", "价格十二美元", "Giá 12 đô", "vi", "2"));
			Meeting? restored = Meeting.FromJson(meeting.ToJson());
			checks["conversation_meeting"] = restored?.Lines.Count == 1 && restored.Topic == meeting.Topic && restored.Summary == meeting.Summary && restored.Transcript.Contains("Người 2");
			checks["conversation_languages"] = ConversationLanguage.Named("lo") != null && ConversationLanguage.Named("km") != null && !SonioxSession.Hears("lo") && !SonioxSession.Hears("km") && LiveSession.OutputCode("zh-Hant") == "zh" && LiveSession.OutputCode("lo") == null;
			checks["conversation_voice"] = GoogleVoice.Locale("vi") == "vi-VN" && GoogleVoice.Locale("lo") == null && System.Text.Json.Nodes.JsonNode.Parse(GoogleVoice.RequestBody("Xin chào", GoogleVoice.Female, "vi-VN"))?["audioConfig"]?["sampleRateHertz"]?.GetValue<int>() == Pcm.Rate;
			// Zalo screen reader: message column found by colour, bubbles grouped and sided without the chat app.
			checks["zalo_screen"] = ChatScreen.SelfTest();
			// WhatsApp selection: end icons dropped, bounds are the union of line rects; an inline image, a range
			// outside the chat pane or an empty one gives null (Ctrl+C fallback).
			PixelRect pane = new PixelRect(100, 0, 600, 500);
			checks["whatsapp_selection"] = WhatsAppWebReader.Selected("Hẹn mai\n\uFFFC\n", new double[8] { 120.0, 200.0, 50.0, 20.0, 120.0, 220.0, 80.5, 20.0 }, pane) == new WhatsAppWebReader.Selection("Hẹn mai", new PixelRect(120, 200, 201, 240)) && WhatsAppWebReader.Selected("ok \uFFFC nhé", new double[4] { 120.0, 200.0, 50.0, 20.0 }, pane) == null && WhatsAppWebReader.Selected("ok", new double[4] { 10.0, 200.0, 50.0, 20.0 }, pane) == null && WhatsAppWebReader.Selected("", Array.Empty<double>(), pane) == null;
			// WhatsApp row text: label and time stripped, a time inside the message kept, rows without a time dropped.
			checks["whatsapp_rows"] = WhatsAppWebReader.Body("Bạn:\nHẹn 9:30 nhé\nmai gặp\n10:30\n\uFFFC\n\uFFFC", "Bạn:") == "Hẹn 9:30 nhé\nmai gặp" && WhatsAppWebReader.Body("HÔM NAY", "") == "" && WhatsAppWebReader.Body("ok\n9:05 SA\nĐã chỉnh sửa", "") == "ok";
			// Cache layout: glossary first, the message last; model and store=false unchanged.
			using (JsonDocument body = JsonDocument.Parse(JsonSerializer.Serialize(AssistantClient.DirectBody(new AppSettings(), new AssistantRequest("translate", "hello", "auto", "vi", "auto", "polite", ChatContextSnapshot.Empty, "incoming"), stream: true))))
			{
				string input = body.RootElement.GetProperty("input").GetString() ?? "";
				checks["prompt_layout"] = input.StartsWith("{\"glossary\"", StringComparison.Ordinal) && input.EndsWith("\"direction\":\"incoming\",\"selected_message\":\"hello\"}", StringComparison.Ordinal) && body.RootElement.GetProperty("model").GetString() == "gpt-6.1-sol" && body.RootElement.GetProperty("reasoning").GetProperty("effort").GetString() == "low" && !body.RootElement.GetProperty("store").GetBoolean();
			}
			checks["languages"] = (from x in LanguageCatalog.All.Take(4)
				select x.Code).SequenceEqual(new string[4] { "en", "zh-Hans", "zh-Hant", "vi" });
			checks["standalone_function_keys"] = Enumerable.Range(1, 11).All((int i) => new ShortcutBinding
			{
				Ctrl = false,
				Alt = false,
				MainKey = "F" + i
			}.TryGetNative(out uint modifiers, out uint _, out string _) && modifiers == 16384);
			using Bitmap bitmap = new Bitmap(1000, 300);
			using (Graphics graphics = Graphics.FromImage(bitmap))
			{
				using Font font = new Font("Segoe UI", 24f);
				using Font font2 = new Font("Microsoft YaHei", 24f);
				graphics.Clear(Color.FromArgb(20, 25, 30));
				graphics.DrawString("Invoice INV-2048 USD 12,500", font, Brushes.White, 30f, 25f);
				graphics.DrawString("Vui lòng kiểm tra hóa đơn.", font, Brushes.White, 30f, 90f);
				graphics.DrawString("请确认收到文件。", font2, Brushes.White, 30f, 155f);
			}
			using MemoryStream stream = new MemoryStream();
			bitmap.Save(stream, ImageFormat.Png);
			ConversationSnapshot conversationSnapshot = await VisibleConversationCapture.ReadOcrAsync(stream.ToArray(), "eng+vie+chi_sim+chi_tra", CancellationToken.None);
			checks["ocr_english_code"] = conversationSnapshot.Lines.Any((string x) => x.Contains("INV-2048"));
			checks["ocr_vietnamese"] = conversationSnapshot.Lines.Any((string x) => x.Contains("hóa"));
			checks["ocr_chinese"] = conversationSnapshot.Lines.Any((string x) => x.Contains("确认"));
			checks["native_dependencies"] = conversationSnapshot.Lines.Count >= 3;
		}
		catch (Exception ex)
		{
			errorType = ex.GetType().Name + "/" + ex.GetBaseException().GetType().Name;
		}
		bool flag = errorType == null && checks.Count == 25 && checks.Values.All((bool x) => x);
		Directory.CreateDirectory(AppDataPaths.RootDirectory);
		File.WriteAllText(Path.Combine(AppDataPaths.RootDirectory, "self-check.json"), JsonSerializer.Serialize(new
		{
			pass = flag,
			version = AppIdentity.DisplayVersion,
			checks = checks,
			errorType = errorType,
			accessConfigured = AccessService.BuiltInUrl.Length > 0,
			apiRequests = 0,
			productionSettingsRead = false
		}, new JsonSerializerOptions
		{
			WriteIndented = true
		}));
		return flag;
	}

	private static string[] SchemaKeys(AppSettings settings, AssistantRequest request)
	{
		using JsonDocument body = JsonDocument.Parse(JsonSerializer.Serialize(AssistantClient.DirectBody(settings, request, stream: false)));
		return (from x in body.RootElement.GetProperty("text").GetProperty("format").GetProperty("schema").GetProperty("properties").EnumerateObject()
			select x.Name).ToArray();
	}

	private static string Instructions(AppSettings settings, AssistantRequest request)
	{
		using JsonDocument body = JsonDocument.Parse(JsonSerializer.Serialize(AssistantClient.DirectBody(settings, request, stream: true)));
		return body.RootElement.GetProperty("instructions").GetString() ?? "";
	}
}
