using System;
using System.Linq;
using System.Text.Json.Serialization;

namespace TransLinguaWindows;

// 1.11.0 dropped the settings of removed features (Smart Translate, conversation window, gateway, contact memory,
// pre-translation, meaning check, economy mode, extra chat apps) and the switches that were always on. Older
// settings files still load: unknown properties are ignored.
// 1.12.0 brought the phones' translation settings: model, three tones, "Về bạn", the meaning check and the target
// that follows the partner's language ("auto" as WriteTarget).
public sealed class AppSettings
{
	public const string SolModel = "gpt-6.1-sol";

	public const string LunaModel = "gpt-6-luna";

	public int SchemaVersion { get; set; }

	public string ProtectedOpenAiKey { get; set; } = "";

	public string ProtectedSonioxKey { get; set; } = "";

	public string ProtectedGoogleKey { get; set; } = "";

	public string ConversationEngine { get; set; } = "Accurate";

	public string ConversationPartner { get; set; } = "auto";

	public bool ConversationReadAloud { get; set; }

	public string ConversationVoice { get; set; } = "Windows";

	public bool ConversationTrade { get; set; } = true;

	public double ConversationSilence { get; set; } = 0.8;

	// How the others' words are translated in Hội thoại: "Economy" (Tiết kiệm, Luna) or "Best" (Chuẩn nhất, Sol).
	public string ConversationQuality { get; set; } = "Economy";

	// Where Hội thoại hears the others from: "Microphone" (a room) or "Computer" (what the computer plays: a call, a video).
	public string ConversationSource { get; set; } = "Microphone";

	public string ReadTarget { get; set; } = "vi";

	// A language code, or "auto" (LanguageCatalog.Partner) to write in the partner's language.
	public string WriteTarget { get; set; } = "auto";

	// The partner language seen most recently, used by "auto" when the chat shows none yet.
	public string LastPartnerLanguage { get; set; } = "zh-Hans";

	// SolModel (Chuẩn nhất, as on the phones) or LunaModel (Nhanh).
	public string Model { get; set; } = SolModel;

	public string SourceLanguage { get; set; } = "auto";

	public string? ReadSourceLanguage { get; set; }

	public string WriteSourceLanguage { get; set; } = "auto";

	// polite (Lịch sự), formal (Trang trọng) or friendly (Thân mật): outgoing messages only.
	public string Tone { get; set; } = "polite";

	// "Về bạn": the user's work, how they address partners, and 0 not given / 1 male / 2 female.
	public string Profile { get; set; } = "";

	public string Addressing { get; set; } = "";

	public int Gender { get; set; }

	// "Nghĩa": an outgoing translation comes back with its meaning in Vietnamese.
	public bool MeaningCheckEnabled { get; set; } = true;

	public ShortcutBinding ReadShortcut { get; set; } = ShortcutBinding.ReadDefault();

	public ShortcutBinding WriteShortcut { get; set; } = ShortcutBinding.WriteDefault();

	public bool FastReplaceOutgoing { get; set; }

	public bool SelectionButtonEnabled { get; set; } = true;

	public bool AutoCopyQuickResult { get; set; } = true;

	public bool ContextEnabled { get; set; } = true;

	public int ContextMessageLimit { get; set; } = 12;

	public int ContextMaxCharacters { get; set; } = 4000;

	public bool BackgroundContextEnabled { get; set; } = true;

	public bool NumberCheckEnabled { get; set; } = true;

	public bool DraftTranslateEnabled { get; set; } = true;

	public bool TradeTermsEnabled { get; set; } = true;

	public string GlossaryText { get; set; } = "";

	public bool CompactMode { get; set; } = true;

	public double CompactWidth { get; set; } = 470.0;

	public double CompactHeight { get; set; } = 680.0;

	public double? Left { get; set; }

	public double? Top { get; set; }

	public double Width { get; set; } = 575.0;

	public double Height { get; set; } = 720.0;

	[JsonIgnore]
	public string OpenAiKey => TransLinguaWindows.SecretProtector.Unprotect(ProtectedOpenAiKey);

	[JsonIgnore]
	public string SonioxKey => TransLinguaWindows.SecretProtector.Unprotect(ProtectedSonioxKey);

	[JsonIgnore]
	public string GoogleKey => TransLinguaWindows.SecretProtector.Unprotect(ProtectedGoogleKey);

	[JsonIgnore]
	public bool IsConfigured => !string.IsNullOrWhiteSpace(OpenAiKey);

	public AppSettings Clone()
	{
		return new AppSettings
		{
			SchemaVersion = SchemaVersion,
			ProtectedOpenAiKey = ProtectedOpenAiKey,
			ProtectedSonioxKey = ProtectedSonioxKey,
			ProtectedGoogleKey = ProtectedGoogleKey,
			ConversationEngine = ConversationEngine,
			ConversationPartner = ConversationPartner,
			ConversationReadAloud = ConversationReadAloud,
			ConversationVoice = ConversationVoice,
			ConversationTrade = ConversationTrade,
			ConversationSilence = ConversationSilence,
			ConversationQuality = ConversationQuality,
			ConversationSource = ConversationSource,
			ReadTarget = ReadTarget,
			WriteTarget = WriteTarget,
			LastPartnerLanguage = LastPartnerLanguage,
			Model = Model,
			SourceLanguage = SourceLanguage,
			ReadSourceLanguage = ReadSourceLanguage,
			WriteSourceLanguage = WriteSourceLanguage,
			Tone = Tone,
			Profile = Profile,
			Addressing = Addressing,
			Gender = Gender,
			MeaningCheckEnabled = MeaningCheckEnabled,
			ReadShortcut = (ReadShortcut ?? ShortcutBinding.ReadDefault()).Clone(),
			WriteShortcut = (WriteShortcut ?? ShortcutBinding.WriteDefault()).Clone(),
			FastReplaceOutgoing = FastReplaceOutgoing,
			SelectionButtonEnabled = SelectionButtonEnabled,
			AutoCopyQuickResult = AutoCopyQuickResult,
			ContextEnabled = ContextEnabled,
			ContextMessageLimit = ContextMessageLimit,
			ContextMaxCharacters = ContextMaxCharacters,
			BackgroundContextEnabled = BackgroundContextEnabled,
			NumberCheckEnabled = NumberCheckEnabled,
			DraftTranslateEnabled = DraftTranslateEnabled,
			TradeTermsEnabled = TradeTermsEnabled,
			GlossaryText = GlossaryText,
			CompactMode = CompactMode,
			CompactWidth = CompactWidth,
			CompactHeight = CompactHeight,
			Left = Left,
			Top = Top,
			Width = Width,
			Height = Height
		};
	}

	public void Normalize()
	{
		if (SchemaVersion <= 4)
		{
			SchemaVersion = 4;
		}
		ProtectedOpenAiKey ??= "";
		ProtectedSonioxKey ??= "";
		ProtectedGoogleKey ??= "";
		ConversationEngine = ConversationEngine is "Live" or "Soniox" ? ConversationEngine : "Accurate";
		ConversationVoice = ConversationVoice is "OpenAi" or "OpenAiMale" or "GoogleFemale" or "GoogleMale" ? ConversationVoice : "Windows";
		ConversationQuality = ConversationQuality == "Best" ? "Best" : "Economy";
		ConversationSource = ConversationSource == "Computer" ? "Computer" : "Microphone";
		ConversationPartner = Conversation.ConversationLanguage.Named(ConversationPartner)?.Code ?? "auto";
		ConversationSilence = double.IsFinite(ConversationSilence) ? Math.Clamp(ConversationSilence, 0.4, 1.4) : 0.8;
		ReadShortcut ??= ShortcutBinding.ReadDefault();
		WriteShortcut ??= ShortcutBinding.WriteDefault();
		ReadTarget = (LanguageCatalog.All.Any((Language x) => x.Code == ReadTarget) ? ReadTarget : "vi");
		WriteTarget = ((WriteTarget == "auto" || LanguageCatalog.All.Any((Language x) => x.Code == WriteTarget)) ? WriteTarget : "auto");
		LastPartnerLanguage = ((LastPartnerLanguage != "vi" && LanguageCatalog.All.Any((Language x) => x.Code == LastPartnerLanguage)) ? LastPartnerLanguage : "zh-Hans");
		Model = ((Model == LunaModel) ? LunaModel : SolModel);
		ReadSourceLanguage ??= SourceLanguage;
		ReadSourceLanguage = LanguageCatalog.Find(ReadSourceLanguage ?? "auto").Code;
		WriteSourceLanguage = LanguageCatalog.Find(WriteSourceLanguage ?? "auto").Code;
		Tone = Tone switch
		{
			"formal" => "formal",
			"friendly" => "friendly",
			"casual" => "friendly",
			_ => "polite"
		};
		Profile = Trimmed(Profile, 600);
		Addressing = Trimmed(Addressing, 300);
		Gender = Math.Clamp(Gender, 0, 2);
		ContextMessageLimit = Math.Clamp(ContextMessageLimit, 0, 60);
		ContextMaxCharacters = Math.Clamp(ContextMaxCharacters, 400, 20000);
		GlossaryText ??= "";
		if (GlossaryText.Length > 6000)
		{
			GlossaryText = GlossaryText.Substring(0, 6000);
		}
		CompactWidth = (double.IsFinite(CompactWidth) ? Math.Clamp(CompactWidth, 450.0, 850.0) : 470.0);
		CompactHeight = (double.IsFinite(CompactHeight) ? Math.Clamp(CompactHeight, 500.0, 1100.0) : 680.0);
		if (Left.HasValue && !double.IsFinite(Left.GetValueOrDefault()))
		{
			Left = null;
		}
		if (Top.HasValue && !double.IsFinite(Top.GetValueOrDefault()))
		{
			Top = null;
		}
		Width = (double.IsFinite(Width) ? Math.Clamp(Width, 510.0, 1200.0) : 575.0);
		Height = (double.IsFinite(Height) ? Math.Clamp(Height, 560.0, 1200.0) : 720.0);
	}

	private static string Trimmed(string? value, int max)
	{
		string text = (value ?? "").Trim();
		return text.Length > max ? text.Substring(0, max) : text;
	}
}
