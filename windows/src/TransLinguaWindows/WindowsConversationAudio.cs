using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using TransLinguaWindows.Conversation;

namespace TransLinguaWindows;

/// <summary>Default Windows microphone and speakers. Construction does not open a device.</summary>
public sealed class WindowsConversationAudio : IConversationAudio
{
    private const uint DefaultDevice = uint.MaxValue;
    private const int FrameSamples = Pcm.Rate / 25;
    private const int FrameBytes = FrameSamples * sizeof(short);
    private const uint HeaderDone = 1;
    private const uint InvalidHandle = 5;
    private static readonly uint HeaderSize = (uint)Marshal.SizeOf<WaveHeader>();

    private readonly object _gate = new();
    private readonly object _deliveryGate = new();
    private readonly SemaphoreSlim _speaker = new(1, 1);
    private CancellationTokenSource _playback = new();
    private Capture? _capture;
    private int _captureGeneration;
    private bool _disposed;

    public event Action<short[]>? Samples;
    public event Action? CaptureFailed;

    public void StartCapture()
    {
        lock (_deliveryGate)
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_capture != null)
                return;
            WaveFormat format = WaveFormat.Pcm24k;
            CheckCapture(waveInOpen(out nint handle, DefaultDevice, ref format, 0, 0, 0));
            var capture = new Capture(handle, ++_captureGeneration);
            try
            {
                for (int index = 0; index < 6; index++)
                {
                    var buffer = new WaveBuffer(FrameBytes);
                    capture.Buffers.Enqueue(buffer);
                    CheckCapture(waveInPrepareHeader(handle, buffer.Header, HeaderSize));
                    buffer.Prepared = true;
                    CheckCapture(waveInAddBuffer(handle, buffer.Header, HeaderSize));
                }
                CheckCapture(waveInStart(handle));
                _capture = capture;
                _ = Task.Run(() => ReadMicrophoneAsync(capture));
                _ = Task.Run(() => DeliverFramesAsync(capture));
            }
            catch
            {
                if (_capture == capture)
                    _capture = null;
                capture.Release();
                throw;
            }
        }
    }

    public void StopCapture()
    {
        lock (_gate)
        {
            _captureGeneration++;
            ReleaseCapture();
        }
    }

    private void ReleaseCapture()
    {
        Capture? capture = _capture;
        _capture = null;
        capture?.Release();
    }

    private async Task ReadMicrophoneAsync(Capture capture)
    {
        long lastFrame = Stopwatch.GetTimestamp();
        while (true)
        {
            await Task.Delay(16).ConfigureAwait(false);
            lock (_gate)
            {
                if (_capture != capture)
                    return;

                try
                {
                    // Read in driver order, including when completions wrap around the ring.
                    while (capture.Buffers.TryPeek(out WaveBuffer? buffer) && buffer.IsDone)
                    {
                        int count = checked((int)buffer.Value.BytesRecorded) / sizeof(short);
                        if (count > FrameSamples)
                            throw new InvalidOperationException("Windows trả về khung âm thanh không hợp lệ.");
                        if (count > 0)
                        {
                            var samples = new short[count];
                            Marshal.Copy(buffer.Data, samples, 0, count);
                            if (!capture.Frames.Writer.TryWrite(samples))
                                throw new InvalidOperationException("Ứng dụng không theo kịp âm thanh từ micrô.");
                            lastFrame = Stopwatch.GetTimestamp();
                        }
                        CheckCapture(waveInAddBuffer(capture.Handle, buffer.Header, HeaderSize));
                        capture.Buffers.Enqueue(capture.Buffers.Dequeue());
                    }

                    if (Stopwatch.GetElapsedTime(lastFrame) > TimeSpan.FromSeconds(3))
                        throw new InvalidOperationException("Micrô ngừng gửi âm thanh.");
                }
                catch (Exception error)
                {
                    DiagnosticLog.Error("conversation.capture", error);
                    ReleaseCapture();
                    break;
                }
            }
        }

        if (capture.Generation == Volatile.Read(ref _captureGeneration))
            CaptureFailed?.Invoke();
    }

    private async Task DeliverFramesAsync(Capture capture)
    {
        await foreach (short[] frame in capture.Frames.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            lock (_deliveryGate)
            {
                if (capture.Closed || capture.Generation != Volatile.Read(ref _captureGeneration))
                    return;
                // A new capture waits out the previous frame delivery. StopCapture only takes _gate.
                Samples?.Invoke(frame);
            }
        }
    }

    public Task PlayAsync(byte[] pcm, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        if (pcm.Length % sizeof(short) != 0)
            throw new ArgumentException("Âm thanh phải đủ mẫu PCM 16 bit.", nameof(pcm));
        return PlaySeriallyAsync(cancel => PlayPcm(pcm, cancel), token);
    }

    public Task SpeakAsync(string text, string language, CancellationToken token) =>
        PlaySeriallyAsync(cancel => Speak(text, language, cancel), token);

    private async Task PlaySeriallyAsync(Action<CancellationToken> play, CancellationToken token)
    {
        CancellationTokenSource linked;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            linked = CancellationTokenSource.CreateLinkedTokenSource(token, _playback.Token);
        }
        using (linked)
        {
            // Native PCM and SAPI share one output lane. Cancellation drops queued audio as well.
            await _speaker.WaitAsync(linked.Token).ConfigureAwait(false);
            try
            {
                await Task.Run(() => play(linked.Token), linked.Token).ConfigureAwait(false);
            }
            finally
            {
                _speaker.Release();
            }
        }
    }

    public void StopPlayback()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _playback.Cancel();
            _playback.Dispose();
            _playback = new CancellationTokenSource();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _captureGeneration++;
            ReleaseCapture();
            _playback.Cancel();
            _playback.Dispose();
        }
    }

    private static void PlayPcm(byte[] pcm, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (pcm.Length == 0)
            return;
        WaveFormat format = WaveFormat.Pcm24k;
        CheckPlayback(waveOutOpen(out nint handle, DefaultDevice, ref format, 0, 0, 0));
        WaveBuffer? buffer = null;
        try
        {
            buffer = new WaveBuffer(pcm.Length);
            Marshal.Copy(pcm, 0, buffer.Data, pcm.Length);
            CheckPlayback(waveOutPrepareHeader(handle, buffer.Header, HeaderSize));
            buffer.Prepared = true;
            CheckPlayback(waveOutWrite(handle, buffer.Header, HeaderSize));
            long started = Stopwatch.GetTimestamp();
            TimeSpan deadline = TimeSpan.FromSeconds(Pcm.Seconds(pcm) + 5);
            while (!buffer.IsDone)
            {
                token.ThrowIfCancellationRequested();
                if (Stopwatch.GetElapsedTime(started) > deadline)
                    throw new ConversationAudioException("Loa Windows ngừng phát âm thanh. Kiểm tra thiết bị đầu ra rồi thử lại.");
                token.WaitHandle.WaitOne(15);
            }
            token.ThrowIfCancellationRequested();
        }
        finally
        {
            waveOutReset(handle);
            bool unprepared = buffer == null || !buffer.Prepared || waveOutUnprepareHeader(handle, buffer.Header, HeaderSize) == 0;
            uint closed = waveOutClose(handle);
            if (unprepared || closed == 0 || closed == InvalidHandle)
                buffer?.Free();
        }
    }

    private static void Speak(string text, string language, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(text))
            return;

        const int AsyncSpeak = 1;
        const int Purge = 2;
        const int PlainText = 16;
        Type? type = Type.GetTypeFromProgID("SAPI.SpVoice");
        if (type == null)
            throw new ConversationAudioException("Windows chưa có bộ giọng đọc. Cài giọng nói trong Cài đặt Windows hoặc đổi giọng đọc.");
        object? voiceObject = null;
        object? voices = null;
        object? selected = null;
        try
        {
            voiceObject = Activator.CreateInstance(type)!;
            dynamic voice = voiceObject;
            voices = voice.GetVoices("", "");
            dynamic installed = voices;
            int best = 0;
            for (int index = 0; index < (int)installed.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                object candidate = installed.Item(index);
                try
                {
                    string languages;
                    try { languages = (string)((dynamic)candidate).GetAttribute("Language"); }
                    catch (COMException) { continue; }
                    int fit = VoiceMatch(language, languages);
                    if (fit > best)
                    {
                        ReleaseCom(selected);
                        selected = candidate;
                        candidate = null;
                        best = fit;
                    }
                }
                finally
                {
                    ReleaseCom(candidate);
                }
            }
            if (selected == null)
                throw new ConversationAudioException($"Windows chưa có giọng đọc cho {ConversationLanguage.DisplayName(language)}. Cài giọng nói trong Cài đặt Windows hoặc đổi giọng đọc.");

            voice.Voice = selected;
            token.ThrowIfCancellationRequested();
            voice.Speak(text, AsyncSpeak | Purge | PlainText);
            long started = Stopwatch.GetTimestamp();
            TimeSpan deadline = TimeSpan.FromSeconds(Math.Clamp(text.Length / 6.0 + 8, 15, 120));
            bool finished = false;
            try
            {
                while (!(bool)voice.WaitUntilDone(45))
                {
                    token.ThrowIfCancellationRequested();
                    if (Stopwatch.GetElapsedTime(started) > deadline)
                        throw new ConversationAudioException("Giọng Windows dừng giữa chừng. Kiểm tra loa hoặc thử giọng đọc khác.");
                }
                finished = true;
                token.ThrowIfCancellationRequested();
            }
            finally
            {
                if (!finished || token.IsCancellationRequested)
                {
                    try { voice.Speak("", AsyncSpeak | Purge | PlainText); }
                    catch (COMException) { }
                }
            }
        }
        catch (COMException error)
        {
            throw new ConversationAudioException("Windows không phát được giọng đọc. Kiểm tra loa hoặc đổi giọng đọc.", error);
        }
        finally
        {
            ReleaseCom(selected);
            ReleaseCom(voices);
            ReleaseCom(voiceObject);
        }
    }

    private static int VoiceMatch(string requested, string languageIds)
    {
        int best = 0;
        foreach (string id in languageIds.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int lcid))
                continue;
            CultureInfo culture;
            try { culture = CultureInfo.GetCultureInfo(lcid); }
            catch (CultureNotFoundException) { continue; }

            if (culture.Name.Equals(requested, StringComparison.OrdinalIgnoreCase))
                return 3;
            string root = requested.Split('-')[0];
            if (!culture.TwoLetterISOLanguageName.Equals(root, StringComparison.OrdinalIgnoreCase))
                continue;
            if (root.Equals("zh", StringComparison.OrdinalIgnoreCase))
            {
                bool wantsTraditional = requested.Contains("Hant", StringComparison.OrdinalIgnoreCase) || requested is "zh-TW" or "zh-HK" or "zh-MO";
                bool hasTraditional = culture.Parent.Name == "zh-Hant" || culture.Name is "zh-Hant" or "zh-TW" or "zh-HK" or "zh-MO";
                if (wantsTraditional != hasTraditional)
                    continue;
            }
            best = Math.Max(best, culture.Parent.Name.Equals(requested, StringComparison.OrdinalIgnoreCase) ? 2 : 1);
        }
        return best;
    }

    private static void ReleaseCom(object? value)
    {
        if (value != null && Marshal.IsComObject(value))
            Marshal.ReleaseComObject(value);
    }

    private static void CheckCapture(uint result)
    {
        if (result != 0)
            throw new ConversationAudioException($"Không mở hoặc đọc được micrô (mã Windows {result}). Kiểm tra micrô và quyền truy cập của ứng dụng desktop.");
    }

    private static void CheckPlayback(uint result)
    {
        if (result != 0)
            throw new ConversationAudioException($"Không phát được âm thanh (mã Windows {result}). Kiểm tra loa mặc định.");
    }

    private sealed class Capture(nint handle, int generation)
    {
        public nint Handle { get; } = handle;
        public int Generation { get; } = generation;
        public Queue<WaveBuffer> Buffers { get; } = new();
        public Channel<short[]> Frames { get; } = Channel.CreateBounded<short[]>(new BoundedChannelOptions(16)
        {
            SingleReader = true,
            SingleWriter = true
        });
        public volatile bool Closed;

        public void Release()
        {
            if (Closed)
                return;
            Closed = true;
            Frames.Writer.TryComplete();
            waveInReset(Handle);
            foreach (WaveBuffer buffer in Buffers)
            {
                if (buffer.Prepared && waveInUnprepareHeader(Handle, buffer.Header, HeaderSize) == 0)
                    buffer.Prepared = false;
            }
            uint closed = waveInClose(Handle);
            foreach (WaveBuffer buffer in Buffers)
            {
                // A failing driver may still own a prepared buffer. Only release memory it returned.
                if (!buffer.Prepared || closed == 0 || closed == InvalidHandle)
                    buffer.Free();
            }
        }
    }

    private sealed class WaveBuffer
    {
        public nint Data { get; }
        public nint Header { get; }
        public bool Prepared { get; set; }
        public WaveHeader Value => Marshal.PtrToStructure<WaveHeader>(Header);
        public bool IsDone => (Value.Flags & HeaderDone) != 0;

        public WaveBuffer(int bytes)
        {
            Data = Marshal.AllocHGlobal(bytes);
            try
            {
                Header = Marshal.AllocHGlobal((int)HeaderSize);
                Marshal.StructureToPtr(new WaveHeader { Data = Data, BufferLength = checked((uint)bytes) }, Header, false);
            }
            catch
            {
                Marshal.FreeHGlobal(Header);
                Marshal.FreeHGlobal(Data);
                throw;
            }
        }

        public void Free()
        {
            Marshal.FreeHGlobal(Header);
            Marshal.FreeHGlobal(Data);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Format;
        public ushort Channels;
        public uint SamplesPerSecond;
        public uint BytesPerSecond;
        public ushort BlockAlignment;
        public ushort BitsPerSample;
        public ushort ExtraBytes;

        public static WaveFormat Pcm24k => new()
        {
            Format = 1, Channels = 1, SamplesPerSecond = Pcm.Rate,
            BytesPerSecond = Pcm.Rate * sizeof(short), BlockAlignment = sizeof(short), BitsPerSample = 16
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public nint Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public nuint User;
        public uint Flags;
        public uint Loops;
        public nint Next;
        public nuint Reserved;
    }

    [DllImport("winmm.dll")]
    private static extern uint waveInOpen(out nint handle, uint device, ref WaveFormat format, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")]
    private static extern uint waveInPrepareHeader(nint handle, nint header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveInUnprepareHeader(nint handle, nint header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveInAddBuffer(nint handle, nint header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveInStart(nint handle);
    [DllImport("winmm.dll")]
    private static extern uint waveInReset(nint handle);
    [DllImport("winmm.dll")]
    private static extern uint waveInClose(nint handle);
    [DllImport("winmm.dll")]
    private static extern uint waveOutOpen(out nint handle, uint device, ref WaveFormat format, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")]
    private static extern uint waveOutPrepareHeader(nint handle, nint header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveOutUnprepareHeader(nint handle, nint header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveOutWrite(nint handle, nint header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveOutReset(nint handle);
    [DllImport("winmm.dll")]
    private static extern uint waveOutClose(nint handle);
}
