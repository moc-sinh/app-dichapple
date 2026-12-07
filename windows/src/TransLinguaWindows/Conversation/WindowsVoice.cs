using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// Windows' own voice (SAPI): free, made on the computer, turned into 24 kHz mono PCM16 so it is played
/// like the others, one sentence after another without a gap (the phones' own voice). The voices of
/// Windows' language packs (OneCore) are looked for too, after the classic ones.
/// </summary>
public static class WindowsVoice
{
	/// <summary>Windows has no voice for the language.</summary>
	public sealed class Missing(string message) : Exception(message);

	/// <summary>Windows' voice could not read the sentence; the message says what to do.</summary>
	public sealed class Failure(string message, Exception? cause = null) : Exception(message, cause);

	private const int SpeakAsync = 1;
	private const int PurgeBeforeSpeak = 2;
	private const int IsNotXml = 16;
	/// <summary>SAFT24kHz16BitMono.</summary>
	private const int Format24kHz16BitMono = 26;
	private const string OneCoreVoices = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech_OneCore\Voices";

	/// <summary>`text` read in `language` ("vi", "zh", "zh-Hant", "en"…) as 24 kHz mono PCM16.</summary>
	public static Task<byte[]> PcmAsync(string text, string language, CancellationToken cancel)
	{
		var done = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
		// SAPI's objects live on a thread of their own (a single-threaded apartment, as COM wants).
		var thread = new Thread(() =>
		{
			try { done.TrySetResult(Make(text, language, cancel)); }
			catch (OperationCanceledException) when (cancel.IsCancellationRequested) { done.TrySetCanceled(cancel); }
			catch (Exception error) { done.TrySetException(error); }
		})
		{ IsBackground = true, Name = "MSTrans giọng Windows" };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		return done.Task;
	}

	private static byte[] Make(string text, string language, CancellationToken cancel)
	{
		cancel.ThrowIfCancellationRequested();
		if (string.IsNullOrWhiteSpace(text)) return Array.Empty<byte>();
		Type? voiceType = Type.GetTypeFromProgID("SAPI.SpVoice");
		Type? streamType = Type.GetTypeFromProgID("SAPI.SpMemoryStream");
		if (voiceType == null || streamType == null)
			throw new Missing("Windows chưa có bộ giọng đọc. Cài giọng nói trong Cài đặt Windows, hoặc chọn giọng OpenAI.");
		object? voiceObject = null;
		object? streamObject = null;
		object? token = null;
		try
		{
			voiceObject = Activator.CreateInstance(voiceType)!;
			streamObject = Activator.CreateInstance(streamType)!;
			dynamic voice = voiceObject;
			dynamic stream = streamObject;
			token = FindVoice(voice, language, cancel);
			if (token == null)
				throw new Missing($"Windows chưa có giọng đọc {ConversationLanguage.DisplayName(language)}. Cài giọng nói trong Cài đặt Windows › Thời gian và ngôn ngữ › Giọng nói, hoặc chọn giọng OpenAI.");
			stream.Format.Type = Format24kHz16BitMono;
			voice.AllowAudioOutputFormatChangesOnNextSet = false;
			voice.AudioOutputStream = stream;
			voice.Voice = token;
			voice.Speak(text, SpeakAsync | PurgeBeforeSpeak | IsNotXml);
			long started = Stopwatch.GetTimestamp();
			TimeSpan deadline = TimeSpan.FromSeconds(Math.Clamp(text.Length / 4.0 + 8, 15, 120));
			bool finished = false;
			try
			{
				while (!(bool)voice.WaitUntilDone(40))
				{
					cancel.ThrowIfCancellationRequested();
					if (Stopwatch.GetElapsedTime(started) > deadline)
						throw new Failure("Giọng Windows dừng giữa chừng. Thử giọng đọc khác.");
				}
				finished = true;
			}
			finally
			{
				if (!finished)
				{
					try { voice.Speak("", SpeakAsync | PurgeBeforeSpeak | IsNotXml); } catch (COMException) { }
				}
			}
			byte[] data = (byte[])stream.GetData();
			dynamic wave = stream.Format.GetWaveFormatEx();
			return ToPcm24kMono(data, (int)wave.SamplesPerSec, (int)wave.BitsPerSample, (int)wave.Channels);
		}
		catch (COMException error)
		{
			throw new Failure("Giọng Windows không đọc được câu này. Thử giọng đọc khác.", error);
		}
		catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException error)
		{
			throw new Failure("Giọng Windows không đọc được câu này. Thử giọng đọc khác.", error);
		}
		finally
		{
			Release(token);
			Release(streamObject);
			Release(voiceObject);
		}
	}

	/// <summary>The voice for `language`: Windows' classic voices first, then its language packs'.</summary>
	private static object? FindVoice(dynamic voice, string language, CancellationToken cancel)
	{
		object? best = Best(voice.GetVoices("", ""), language, cancel);
		if (best != null) return best;
		Type? categoryType = Type.GetTypeFromProgID("SAPI.SpObjectTokenCategory");
		if (categoryType == null) return null;
		object? category = null;
		try
		{
			category = Activator.CreateInstance(categoryType)!;
			dynamic tokens = category;
			tokens.SetId(OneCoreVoices, false);
			return Best(tokens.EnumerateTokens("", ""), language, cancel);
		}
		catch (Exception error) when (error is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
		{
			return null;
		}
		finally
		{
			Release(category);
		}
	}

	private static object? Best(object? list, string language, CancellationToken cancel)
	{
		if (list == null) return null;
		object? selected = null;
		int best = 0;
		try
		{
			dynamic installed = list;
			int count = (int)installed.Count;
			for (int index = 0; index < count; index++)
			{
				cancel.ThrowIfCancellationRequested();
				object? candidate = installed.Item(index);
				try
				{
					string languages;
					try { languages = (string)((dynamic)candidate!).GetAttribute("Language"); }
					catch (COMException) { continue; }
					int fit = Match(language, languages);
					if (fit > best)
					{
						Release(selected);
						selected = candidate;
						candidate = null;
						best = fit;
					}
				}
				finally
				{
					Release(candidate);
				}
			}
			return selected;
		}
		catch
		{
			Release(selected);
			throw;
		}
		finally
		{
			Release(list);
		}
	}

	/// <summary>How well a voice's languages (hexadecimal LCIDs, "409;9") fit `requested`: 0 not at all, 3 exactly.</summary>
	internal static int Match(string requested, string languageIds)
	{
		string wanted = requested == "zh" ? "zh-CN" : requested == "zh-Hant" ? "zh-TW" : requested;
		int best = 0;
		foreach (string id in languageIds.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			if (!int.TryParse(id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int lcid)) continue;
			CultureInfo culture;
			try { culture = CultureInfo.GetCultureInfo(lcid); }
			catch (CultureNotFoundException) { continue; }
			if (culture.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return 3;
			string root = wanted.Split('-')[0];
			if (!culture.TwoLetterISOLanguageName.Equals(root, StringComparison.OrdinalIgnoreCase)) continue;
			if (root.Equals("zh", StringComparison.OrdinalIgnoreCase))
			{
				bool wantsTraditional = wanted is "zh-TW" or "zh-HK" or "zh-MO";
				bool hasTraditional = culture.Parent.Name == "zh-Hant" || culture.Name is "zh-Hant" or "zh-TW" or "zh-HK" or "zh-MO";
				if (wantsTraditional != hasTraditional) continue;
			}
			best = Math.Max(best, culture.Parent.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase) ? 2 : 1);
		}
		return best;
	}

	/// <summary>PCM as SAPI made it (normally 24 kHz mono already) as 24 kHz mono PCM16.</summary>
	internal static byte[] ToPcm24kMono(byte[] data, int rate, int bits, int channels)
	{
		if (bits != 16 && bits != 8) throw new Failure("Giọng Windows trả về âm thanh lạ. Thử giọng đọc khác.");
		channels = Math.Max(1, channels);
		int bytesPerSample = bits / 8;
		int frames = data.Length / (bytesPerSample * channels);
		var mono = new short[frames];
		for (int frame = 0; frame < frames; frame++)
		{
			int sum = 0;
			for (int channel = 0; channel < channels; channel++)
			{
				int at = (frame * channels + channel) * bytesPerSample;
				sum += bits == 16 ? (short)(data[at] | (data[at + 1] << 8)) : (data[at] - 128) << 8;
			}
			mono[frame] = (short)(sum / channels);
		}
		if (rate == Pcm.Rate || rate <= 0) return Pcm.Data(mono);
		int length = (int)((long)frames * Pcm.Rate / rate);
		var resampled = new short[length];
		for (int i = 0; i < length; i++)
		{
			double position = (double)i * rate / Pcm.Rate;
			int left = Math.Min((int)position, frames - 1);
			int right = Math.Min(left + 1, frames - 1);
			double weight = position - left;
			resampled[i] = (short)Math.Round(mono[left] * (1 - weight) + mono[right] * weight);
		}
		return Pcm.Data(resampled);
	}

	private static void Release(object? value)
	{
		if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
	}
}
