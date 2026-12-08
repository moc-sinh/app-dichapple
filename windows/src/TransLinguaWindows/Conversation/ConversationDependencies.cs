using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

public enum ConversationEngine { Accurate, Live, Soniox }

/// <summary>Who reads the translations aloud: Windows' own voice (free), OpenAI's (Marin, Cedar) or Google's (Aoede, Charon).</summary>
public enum ConversationVoice { Windows, OpenAi, OpenAiMale, GoogleFemale, GoogleMale }

/// <summary>How the others' words are translated (the user's own always use the app's translation model), as on the phones.</summary>
public enum ConversationQuality { Economy, Best }

/// <summary>
/// Where the others are heard from: the microphone (people around the computer), or what the computer
/// itself plays (a call on Zalo or Zoom, a video), with the user's own turns still from the microphone.
/// </summary>
public enum ConversationSource { Microphone, Computer }

/// <summary>Preview: heard live, still being said (the phones' Hearing).</summary>
public enum ConversationEntryState { Recognizing, Translating, Preview, Done, Failed }

public sealed record ConversationOptions(ConversationEngine Engine = ConversationEngine.Accurate, string PartnerCode = "auto",
	bool ReadAloud = false, ConversationVoice Voice = ConversationVoice.Windows, bool Trade = true, double Silence = 0.8,
	ConversationQuality Quality = ConversationQuality.Economy, ConversationSource Source = ConversationSource.Microphone);

public sealed record ConversationEntry(string Id, long At, bool Mine, string Language, string Text, string Translation,
	string Target, string? Speaker, ConversationEntryState State, string? Problem = null, bool Retryable = false);

public sealed record ConversationViewState(ConversationOptions Options, bool Running, bool Starting, bool Talking,
	bool Speaking, bool Summarizing, double Level, string? Problem, string? DetectedPartner, IReadOnlyList<ConversationEntry> Entries,
	Meeting Meeting, double Spent, bool CanStartNewMeeting, bool Settling, bool Listening, bool AccessActive);

public sealed record ConversationKeys(string OpenAi, string Soniox, string Google)
{
	internal static ConversationKeys FromSettings(AppSettings settings)
	{
		static string Pick(string own, Func<string?> owner) => string.IsNullOrWhiteSpace(own) ? owner()?.Trim() ?? "" : own.Trim();
		return new ConversationKeys(AssistantClient.ApiKey(settings), Pick(settings.SonioxKey, () => AccessService.Shared.OwnerSonioxKey),
			Pick(settings.GoogleKey, () => AccessService.Shared.OwnerGoogleKey));
	}
}

/// <summary>The calls to OpenAI, Soniox, Google and Windows' voice, replaceable in a test.</summary>
public sealed record ConversationDependencies
{
	public Func<bool> HasAccess { get; init; } = () => AccessService.Shared.Active;

	public Func<AppSettings, ConversationKeys> Keys { get; init; } = ConversationKeys.FromSettings;

	/// <summary>key, WAV, prompt.</summary>
	public Func<string, byte[], string, CancellationToken, Task<SpeechServices.Transcript>> Transcribe { get; init; } =
		(key, wav, prompt, cancel) => new SpeechServices(key).TranscribeAsync(wav, prompt, cancel);

	/// <summary>
	/// GPT's translation of a spoken sentence: key, text, into, the meeting so far, who the user is, model, and
	/// `spare` (asked again while the first request hangs, on a connection of its own).
	/// </summary>
	public Func<string, string, ConversationLanguage, SpokenContext, SpokenProfile, string, bool, CancellationToken, Task<SpokenTranslation>> Translate { get; init; } =
		(key, text, target, context, user, model, spare, cancel) => new SpokenTranslator(key, model, spare).TranslateAsync(text, target, context, user, cancel);

	/// <summary>A text written by GPT (the minutes): key, model, instructions, input.</summary>
	public Func<string, string, string, string, CancellationToken, Task<SpokenTranslation>> Write { get; init; } =
		(key, model, instructions, input, cancel) => new SpokenTranslator(key, model).WriteAsync(instructions, input, cancel);

	/// <summary>OpenAI's voice: key, text, voice ("marin", "cedar"), language, and `heard`, which gets the sound as it is made.</summary>
	public Func<string, string, string, ConversationLanguage, Action<byte[]>, CancellationToken, Task<byte[]>> OpenAiVoice { get; init; } =
		(key, text, voice, language, heard, cancel) => new SpeechServices(key).SpeakAsync(text, voice, language, heard, cancel);

	/// <summary>Google's voice: key, text, voice name, language code.</summary>
	public Func<string, string, string, string, CancellationToken, Task<byte[]>> GoogleVoice { get; init; } =
		(key, text, name, language, cancel) => new GoogleVoice(key).SpeakAsync(text, name, language, cancel);

	/// <summary>Tells at once whether a Google key works (null: it does).</summary>
	public Func<string, CancellationToken, Task<GoogleVoice.Failure?>> GoogleWarmUp { get; init; } =
		(key, cancel) => new GoogleVoice(key).WarmUpAsync(cancel);

	/// <summary>Windows' own voice: text, language code; throws <see cref="Conversation.WindowsVoice.Missing"/> when Windows has none for it.</summary>
	public Func<string, string, CancellationToken, Task<byte[]>> WindowsVoice { get; init; } = global::TransLinguaWindows.Conversation.WindowsVoice.PcmAsync;

	/// <summary>Opens the connection to OpenAI before a sentence needs it (every 45 s at most).</summary>
	public Action WarmUp { get; init; } = () => SpokenTranslator.WarmUp();

	public SocketLink.Connector Connect { get; init; } = SocketLink.Default;

	public string LiveUrl { get; init; } = LiveSession.Url;

	public string SonioxUrl { get; init; } = SonioxSession.Url;

	/// <summary>Keeps the computer and its screen awake while listening (true), or lets them sleep again.</summary>
	public Action<bool> KeepAwake { get; init; } = Awake.Set;
}

/// <summary>Windows is told not to sleep, nor to turn the screen off, while a meeting is listened to.</summary>
internal static class Awake
{
	private const uint Continuous = 0x80000000;
	private const uint SystemRequired = 0x00000001;
	private const uint DisplayRequired = 0x00000002;

	[DllImport("kernel32.dll")]
	private static extern uint SetThreadExecutionState(uint flags);

	public static void Set(bool on)
	{
		try
		{
			SetThreadExecutionState(on ? Continuous | SystemRequired | DisplayRequired : Continuous);
		}
		catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
		{
		}
	}
}
