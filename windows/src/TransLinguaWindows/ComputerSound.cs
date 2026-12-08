using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using TransLinguaWindows.Conversation;

namespace TransLinguaWindows;

/// <summary>
/// What the computer itself plays (a call, a video), as Windows mixes it for the speaker (WASAPI
/// loopback), at 24 kHz, its left and right halved into one. Asked first without MSTrans's own sound, so the voice that reads the
/// translations is never heard as someone speaking (<see cref="LeavesOwnVoiceOut"/>); where Windows
/// cannot leave it out, the whole mix of the speaker in use is taken, MSTrans's voice in it, and the
/// speaker is followed when it changes. Windows gives nothing while nothing plays: silence is given
/// then, by the clock, so a sentence ends as it does in a room. One thread opens, reads and closes.
/// </summary>
public sealed class ComputerSound
{
	private const int Chunk = Pcm.Rate / 10;
	private static readonly TimeSpan OpenPatience = TimeSpan.FromSeconds(8);
	private static readonly TimeSpan Pace = TimeSpan.FromMilliseconds(20);
	private static readonly TimeSpan Look = TimeSpan.FromSeconds(2);
	private static readonly TimeSpan Again = TimeSpan.FromMilliseconds(500);
	private static readonly TimeSpan Lost = TimeSpan.FromSeconds(6);

	private const string NoSpeaker = "Máy tính chưa có loa hay tai nghe nào đang bật, nên không có tiếng máy tính để nghe. Cắm loa hoặc tai nghe rồi bấm Nghe.";
	private const string Gone = "Tiếng máy tính đã ngắt (loa hoặc tai nghe vừa đổi). Bấm Nghe để nghe lại.";

	private readonly Action<short[]> _heard;
	private readonly Action<ComputerSound, string> _failed;
	private readonly bool _wholeMixOnly;
	private readonly ManualResetEvent _stop = new(false);
	// Windows signals it when sound is ready; the sound is read at a steady pace instead.
	private readonly AutoResetEvent _ready = new(false);
	private readonly ManualResetEventSlim _opened = new(false);
	private Thread? _thread;
	private volatile bool _stopping;
	private volatile ConversationAudioException? _openFailure;
	private volatile bool _leavesOwnVoiceOut;

	/// <summary>
	/// `heard`: 24 kHz mono, a tenth of a second or less at a time, on this object's thread. `failed`: the
	/// sound stopped for good, with a message the user can read. `wholeMixOnly`: MSTrans's own sound is
	/// not asked to be left out (a check of the older way).
	/// </summary>
	public ComputerSound(Action<short[]> heard, Action<ComputerSound, string> failed, bool wholeMixOnly = false)
	{
		_heard = heard;
		_failed = failed;
		_wholeMixOnly = wholeMixOnly;
	}

	/// <summary>MSTrans's own sound is not in what is heard (known once open).</summary>
	public bool LeavesOwnVoiceOut => _leavesOwnVoiceOut;

	/// <summary>Starts hearing; throws <see cref="ConversationAudioException"/> with a message the user can read.</summary>
	public void Open()
	{
		var thread = new Thread(Run) { IsBackground = true, Name = "MSTrans tiếng máy tính", Priority = ThreadPriority.AboveNormal };
		thread.SetApartmentState(ApartmentState.MTA);
		_thread = thread;
		thread.Start();
		if (!_opened.Wait(OpenPatience))
		{
			_stopping = true;
			_stop.Set();
			throw new ConversationAudioException("Windows chưa trả lời khi mở tiếng máy tính. Bấm Nghe để thử lại, hoặc đổi Nguồn nghe sang Micrô.");
		}
		if (_openFailure is { } failure) throw failure;
	}

	/// <summary>What Windows still holds is handed on, then the sound is closed.</summary>
	public void Stop()
	{
		_stopping = true;
		_stop.Set();
		Thread? thread = _thread;
		if (thread != null && thread != Thread.CurrentThread) thread.Join(TimeSpan.FromSeconds(2));
	}

	private void Run()
	{
		Tap? tap = null;
		string? failure = null;
		try
		{
			try
			{
				tap = Connect(first: true);
			}
			catch (Exception error)
			{
				DiagnosticLog.Error("conversation.computer_sound", error, "open");
				_openFailure = error as ConversationAudioException ?? new ConversationAudioException(Problem(error), error);
				return;
			}
			finally
			{
				_opened.Set();
			}
			DiagnosticLog.Info("conversation.computer_sound", _leavesOwnVoiceOut ? "open apart" : "open whole-mix");
			var clock = new SilenceClock(Pcm.Rate);
			var sound = new SampleBuffer();
			long started = Stopwatch.GetTimestamp();
			long looked = started;
			long lostAt = 0;
			long tried = 0;
			while (!_stop.WaitOne(Pace))
			{
				sound.Clear();
				if (tap != null)
				{
					try
					{
						tap.Read(sound);
						if (!_leavesOwnVoiceOut && Stopwatch.GetElapsedTime(looked) > Look)
						{
							looked = Stopwatch.GetTimestamp();
							if (tap.SpeakerChanged()) throw new SpeakerGone();
						}
					}
					catch (Exception error) when (error is SpeakerGone or COMException or InvalidCastException)
					{
						// The speaker left, or Windows uses another now: its sound is taken up below.
						if (error is not SpeakerGone) DiagnosticLog.Error("conversation.computer_sound", error, "read");
						tap.Close();
						tap = null;
						lostAt = Stopwatch.GetTimestamp();
						tried = 0;
					}
				}
				else if (tried == 0 || Stopwatch.GetElapsedTime(tried) > Again)
				{
					tried = Stopwatch.GetTimestamp();
					try
					{
						tap = Connect(first: false);
						looked = Stopwatch.GetTimestamp();
						DiagnosticLog.Info("conversation.computer_sound", "reopened");
					}
					catch (Exception error) when (error is SpeakerGone or ConversationAudioException or COMException or InvalidCastException or TimeoutException)
					{
						if (Stopwatch.GetElapsedTime(lostAt) > Lost)
						{
							DiagnosticLog.Error("conversation.computer_sound", error, "reopen");
							failure = error is ConversationAudioException ? error.Message : Gone;
							break;
						}
					}
				}
				Give(sound);
				GiveSilence(clock.Owed(Stopwatch.GetElapsedTime(started), sound.Size));
			}
			if (failure == null && tap != null)
			{
				// Stopping: what Windows still holds goes on before anything asked after.
				sound.Clear();
				try
				{
					tap.Read(sound);
				}
				catch (Exception error) when (error is SpeakerGone or COMException or InvalidCastException)
				{
				}
				Give(sound);
			}
		}
		catch (Exception error)
		{
			DiagnosticLog.Error("conversation.computer_sound", error);
			failure = Gone;
		}
		finally
		{
			tap?.Close();
		}
		if (failure != null && !_stopping) _failed(this, failure);
	}

	/// <summary>
	/// First without MSTrans's own sound, else the speaker's whole mix. Opened again later (the speaker
	/// changed), only the way already in use: the model was told whether MSTrans's voice is in it.
	/// </summary>
	private Tap Connect(bool first)
	{
		nint signal = _ready.SafeWaitHandle.DangerousGetHandle();
		if (first ? !_wholeMixOnly : _leavesOwnVoiceOut)
		{
			try
			{
				Tap apart = Tap.WithoutThisApp(signal);
				_leavesOwnVoiceOut = true;
				return apart;
			}
			catch (Exception error) when (first && error is SpeakerGone or COMException or InvalidCastException or TimeoutException
				or EntryPointNotFoundException or DllNotFoundException or ConversationAudioException)
			{
				// An older Windows: the whole mix instead.
				DiagnosticLog.Error("conversation.computer_sound", error, "apart unavailable");
			}
		}
		_leavesOwnVoiceOut = false;
		return Tap.WholeMix(signal);
	}

	private void Give(SampleBuffer sound)
	{
		for (int from = 0; from < sound.Size; from += Chunk) _heard(sound.ToArray(from, Math.Min(sound.Size, from + Chunk)));
	}

	private void GiveSilence(int samples)
	{
		for (; samples > 0; samples -= Chunk) _heard(new short[Math.Min(samples, Chunk)]);
	}

	private static string Problem(Exception error) => error switch
	{
		SpeakerGone => NoSpeaker,
		_ => $"Không nghe được tiếng máy tính (mã Windows 0x{error.HResult:X8}). Bấm Nghe để thử lại, hoặc đổi Nguồn nghe sang Micrô.",
	};

	private sealed class SpeakerGone : Exception
	{
	}

	/// <summary>One open stream of the computer's sound; made, read and closed on the same thread.</summary>
	private sealed class Tap
	{
		private const uint Loopback = 0x0002_0000;
		private const uint EventCallback = 0x0004_0000;
		private const uint AutoConvertPcm = 0x8000_0000;
		private const uint DefaultQuality = 0x0800_0000;
		private const uint Silent = 0x2;
		private const long BufferTime = 4_000_000; // 0.4 s, in units of 100 ns
		private const int NotFound = unchecked((int)0x8007_0490);
		private const int DeviceInvalidated = unchecked((int)0x8889_0004);
		private const int ServiceNotRunning = unchecked((int)0x8889_0010);
		private const int ResourcesInvalidated = unchecked((int)0x8889_0026);
		private const int BufferEmpty = 0x0889_0001;
		private const int ClsCtxAll = 23;

		private IAudioClient? _client;
		private IAudioCaptureClient? _capture;
		private readonly string? _speaker;
		private short[] _packet = new short[Chunk * 2];

		private Tap(IAudioClient client, IAudioCaptureClient capture, string? speaker)
		{
			_client = client;
			_capture = capture;
			_speaker = speaker;
		}

		/// <summary>Everything Windows plays except what this process and the ones it started play (Windows 10 2004 and later).</summary>
		public static Tap WithoutThisApp(nint signal) => Begin(ActivateWithoutThisApp, null, signal);

		/// <summary>Everything the speaker in use plays.</summary>
		public static Tap WholeMix(nint signal)
		{
			string speaker = DefaultSpeaker(out IMMDevice device);
			try
			{
				return Begin(() =>
				{
					Guid iid = typeof(IAudioClient).GUID;
					Check(device.Activate(ref iid, ClsCtxAll, 0, out object activated));
					return (IAudioClient)activated;
				}, speaker, signal);
			}
			finally
			{
				Release(device);
			}
		}

		/// <summary>
		/// 24 kHz stereo asked of Windows itself (it converts from whatever the speaker uses); left and right
		/// are halved into one here, so loud sound on both never clips. Told by event as Windows documents
		/// for this; where that is refused, without.
		/// </summary>
		private static Tap Begin(Func<IAudioClient> activate, string? speaker, nint signal)
		{
			int refused = 0;
			foreach (bool byEvent in new[] { true, false })
			{
				IAudioClient client = activate();
				bool kept = false;
				try
				{
					WaveFormatEx format = WaveFormatEx.Pcm24kStereo;
					uint flags = Loopback | AutoConvertPcm | DefaultQuality | (byEvent ? EventCallback : 0);
					int initialized = client.Initialize(0, flags, BufferTime, 0, ref format, 0);
					if (initialized < 0)
					{
						refused = initialized;
						if (IsGone(initialized)) break;
						continue;
					}
					if (byEvent) Check(client.SetEventHandle(signal));
					Guid iid = typeof(IAudioCaptureClient).GUID;
					Check(client.GetService(ref iid, out object service));
					var capture = (IAudioCaptureClient)service;
					try
					{
						Check(client.Start());
					}
					catch
					{
						Release(capture);
						throw;
					}
					kept = true;
					return new Tap(client, capture, speaker);
				}
				finally
				{
					if (!kept) Release(client);
				}
			}
			if (IsGone(refused)) throw new SpeakerGone();
			throw new COMException("The computer's sound could not be opened.", refused);
		}

		private static IAudioClient ActivateWithoutThisApp()
		{
			// AUDIOCLIENT_ACTIVATION_PARAMS { process loopback, this process, all but its tree }, in a PROPVARIANT blob.
			const int ParametersSize = 12;
			nint parameters = Marshal.AllocHGlobal(ParametersSize);
			nint variant = Marshal.AllocHGlobal(24);
			try
			{
				Marshal.WriteInt32(parameters, 0, 1);
				Marshal.WriteInt32(parameters, 4, Environment.ProcessId);
				Marshal.WriteInt32(parameters, 8, 1);
				for (int offset = 0; offset < 24; offset += 8) Marshal.WriteInt64(variant, offset, 0);
				Marshal.WriteInt16(variant, 0, 65);
				Marshal.WriteInt32(variant, 8, ParametersSize);
				Marshal.WriteIntPtr(variant, 8 + IntPtr.Size, parameters);
				var handler = new Activation();
				Guid iid = typeof(IAudioClient).GUID;
				Check(ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, variant, handler, out IActivateAudioInterfaceAsyncOperation operation));
				try
				{
					if (!handler.Done.Wait(TimeSpan.FromSeconds(4))) throw new TimeoutException("Windows did not answer the request for the computer's sound.");
				}
				finally
				{
					Release(operation);
				}
				Check(handler.Result);
				return handler.Activated as IAudioClient ?? throw new InvalidCastException("No audio client was given.");
			}
			finally
			{
				Marshal.FreeHGlobal(variant);
				Marshal.FreeHGlobal(parameters);
			}
		}

		private static string DefaultSpeaker(out IMMDevice device)
		{
			var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
			try
			{
				int found = enumerator.GetDefaultAudioEndpoint(0, 0, out device);
				if (found == NotFound || (found >= 0 && device == null)) throw new SpeakerGone();
				Check(found);
				Check(device.GetId(out string id));
				return id;
			}
			finally
			{
				Release(enumerator);
			}
		}

		/// <summary>All Windows holds now, added to `into`.</summary>
		public void Read(SampleBuffer into)
		{
			IAudioCaptureClient capture = _capture ?? throw new SpeakerGone();
			while (true)
			{
				Check(capture.GetNextPacketSize(out uint waiting));
				if (waiting == 0) return;
				int got = capture.GetBuffer(out nint data, out uint frames, out uint flags, out _, out _);
				if (got == BufferEmpty) return;
				Check(got);
				try
				{
					int count = (int)frames;
					if (count > 0)
					{
						if (_packet.Length < count * 2) _packet = new short[count * 2];
						if ((flags & Silent) != 0 || data == 0)
						{
							Array.Clear(_packet, 0, count);
						}
						else
						{
							Marshal.Copy(data, _packet, 0, count * 2);
							for (int frame = 0; frame < count; frame++) _packet[frame] = (short)((_packet[frame * 2] + _packet[frame * 2 + 1]) / 2);
						}
						into.Append(_packet, 0, count);
					}
				}
				finally
				{
					capture.ReleaseBuffer(frames);
				}
			}
		}

		/// <summary>Windows plays through another speaker now (headphones plugged in): this one has gone quiet.</summary>
		public bool SpeakerChanged()
		{
			if (_speaker == null) return false;
			try
			{
				string now = DefaultSpeaker(out IMMDevice device);
				Release(device);
				return !string.Equals(now, _speaker, StringComparison.OrdinalIgnoreCase);
			}
			catch (SpeakerGone)
			{
				return true;
			}
		}

		public void Close()
		{
			IAudioClient? client = _client;
			IAudioCaptureClient? capture = _capture;
			_client = null;
			_capture = null;
			try
			{
				client?.Stop();
			}
			catch (Exception error) when (error is COMException or InvalidCastException)
			{
			}
			Release(capture);
			Release(client);
		}

		private static bool IsGone(int result) => result is DeviceInvalidated or ServiceNotRunning or ResourcesInvalidated;

		private static void Check(int result)
		{
			if (result >= 0) return;
			if (IsGone(result)) throw new SpeakerGone();
			throw new COMException("Windows refused a request for the computer's sound.", result);
		}

		private static void Release(object? com)
		{
			if (com == null || !Marshal.IsComObject(com)) return;
			try
			{
				Marshal.ReleaseComObject(com);
			}
			catch (Exception error) when (error is COMException or InvalidComObjectException)
			{
			}
		}

		/// <summary>Told by Windows, on a thread of its own, that the audio client is ready (or why not).</summary>
		private sealed class Activation : IActivateAudioInterfaceCompletionHandler, IAgileObject
		{
			public readonly ManualResetEventSlim Done = new(false);
			public volatile int Result = unchecked((int)0x8000_4005);
			public volatile object? Activated;

			public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
			{
				try
				{
					int asked = operation.GetActivateResult(out int result, out object? activated);
					Result = asked < 0 ? asked : result;
					Activated = activated;
				}
				catch (Exception error)
				{
					Result = error.HResult < 0 ? error.HResult : unchecked((int)0x8000_4005);
				}
				Done.Set();
				return 0;
			}
		}

		[StructLayout(LayoutKind.Sequential, Pack = 1)]
		private struct WaveFormatEx
		{
			public ushort Format;
			public ushort Channels;
			public uint SamplesPerSecond;
			public uint BytesPerSecond;
			public ushort BlockAlignment;
			public ushort BitsPerSample;
			public ushort ExtraBytes;

			public static WaveFormatEx Pcm24kStereo => new()
			{
				Format = 1,
				Channels = 2,
				SamplesPerSecond = Pcm.Rate,
				BytesPerSecond = Pcm.Rate * 2 * sizeof(short),
				BlockAlignment = 2 * sizeof(short),
				BitsPerSample = 16,
			};
		}

		[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
		private class MMDeviceEnumerator
		{
		}

		[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
		private interface IMMDeviceEnumerator
		{
			[PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out nint devices);
			[PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
		}

		[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
		private interface IMMDevice
		{
			[PreserveSig] int Activate(ref Guid iid, int context, nint activationParameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
			[PreserveSig] int OpenPropertyStore(int access, out nint properties);
			[PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
			[PreserveSig] int GetState(out int state);
		}

		[ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
		private interface IAudioClient
		{
			[PreserveSig] int Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, ref WaveFormatEx format, nint session);
			[PreserveSig] int GetBufferSize(out uint frames);
			[PreserveSig] int GetStreamLatency(out long latency);
			[PreserveSig] int GetCurrentPadding(out uint frames);
			[PreserveSig] int IsFormatSupported(int shareMode, ref WaveFormatEx format, out nint closest);
			[PreserveSig] int GetMixFormat(out nint format);
			[PreserveSig] int GetDevicePeriod(out long usual, out long shortest);
			[PreserveSig] int Start();
			[PreserveSig] int Stop();
			[PreserveSig] int Reset();
			[PreserveSig] int SetEventHandle(nint handle);
			[PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
		}

		[ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
		private interface IAudioCaptureClient
		{
			[PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, out ulong devicePosition, out ulong clockPosition);
			[PreserveSig] int ReleaseBuffer(uint frames);
			[PreserveSig] int GetNextPacketSize(out uint frames);
		}

		[ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
		private interface IActivateAudioInterfaceCompletionHandler
		{
			[PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
		}

		[ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
		private interface IActivateAudioInterfaceAsyncOperation
		{
			[PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object? activated);
		}

		[ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
		private interface IAgileObject
		{
		}

		[DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = true)]
		private static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string device, ref Guid iid, nint activationParameters,
			IActivateAudioInterfaceCompletionHandler handler, out IActivateAudioInterfaceAsyncOperation operation);
	}
}

/// <summary>
/// Windows gives no sound of the computer while nothing plays. Told what came in each time it is looked
/// at, this tells how much silence to give after it so that sound goes on at the clock's pace: none while
/// sound comes in, then what the clock has run since, less a moment kept back for sound still on its way.
/// A long stop of the clock (the computer slept) is not made up for.
/// </summary>
public sealed class SilenceClock
{
	private readonly int _rate;
	private readonly int _slack;
	private long _given;

	public SilenceClock(int rate, double slack = 0.15)
	{
		_rate = rate;
		_slack = (int)(rate * slack);
	}

	/// <summary>`elapsed`: since the sound was opened; `received`: samples that came in since the last call. The silent samples to give after them.</summary>
	public int Owed(TimeSpan elapsed, int received)
	{
		_given += received;
		if (received > 0) return 0;
		long due = (long)(elapsed.TotalSeconds * _rate) - _slack;
		long owed = due - _given;
		if (owed <= 0) return 0;
		_given = due;
		return (int)Math.Min(owed, _rate);
	}
}
