using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using TransLinguaWindows.Conversation;

namespace TransLinguaWindows;

/// <summary>
/// Windows' default microphone and speaker for Hội thoại (winmm), as the phones' audio. The microphone is
/// read on a thread of its own as Windows fills each buffer, so a busy moment loses nothing; what it hears,
/// and what the model asks to run there, goes one thing at a time, in order, to the audio thread. The
/// translations play one after another on a speaker kept open, without a gap, read faster (the pitch
/// kept) while behind. Windows' microphone does not take the computer's voice out (<see cref="CancelsEcho"/>
/// is false). The others can be heard from the computer's own sound instead (<see cref="ComputerSound"/>: a
/// call, a video), the microphone kept open beside it for the user's turns; where Windows leaves MSTrans's
/// voice out of that sound, it is as good as cancelled. Construction opens no device and starts no thread.
/// </summary>
public sealed class WindowsConversationAudio : IConversationAudio
{
	private const uint WaveMapper = uint.MaxValue;
	private const uint CallbackEvent = 0x0005_0000;
	private const uint HeaderDone = 1;
	private const uint NoError = 0;
	private const uint InvalidHandle = 5;
	private static readonly uint HeaderSize = (uint)Marshal.SizeOf<WaveHeader>();

	private readonly object _gate = new();
	private readonly BlockingCollection<Action> _work = new();
	private Thread? _worker;
	private readonly Player _player = new("MSTrans loa");
	private readonly Player _alone = new("MSTrans loa đọc lại");
	private Capture? _capture;
	private ComputerSound? _computer;
	private volatile ConversationSource _source;
	/// <summary>The others are heard from the computer's sound (this session); the microphone only during the user's turns.</summary>
	private volatile bool _hearsComputer;
	private volatile bool _apart;
	private volatile string? _talkProblem;
	// On the audio thread only: the user's turn, the moment after it, and the microphone's last moments before it.
	private bool _turn;
	private long _turnEnds;
	private readonly SampleBuffer _lead = new();
	private const int LeadSamples = Pcm.Rate * 3 / 10;
	private volatile Action<short[]>? _onSamples;
	private volatile Action<string>? _onFailure;
	private bool _disposed;

	public Action<short[]>? OnSamples
	{
		get => _onSamples;
		set => _onSamples = value;
	}

	public Action<string>? OnFailure
	{
		get => _onFailure;
		set => _onFailure = value;
	}

	/// <summary>Only the computer's own sound, taken without MSTrans's voice in it, is free of what the computer says.</summary>
	public bool CancelsEcho => _apart;

	public bool LeavesOwnVoiceOut => _apart;

	public string? TalkProblem => _hearsComputer ? _talkProblem : null;

	public void SetSource(ConversationSource source)
	{
		lock (_gate)
		{
			_source = source;
			// Not listening: what the last session heard no longer says anything about the next.
			if (_capture == null && _computer == null)
			{
				_apart = false;
				_hearsComputer = false;
			}
		}
	}

	public void SetTalking(bool talking, int tailMilliseconds = 0) => Hand(() =>
	{
		if (!talking)
		{
			if (_turn) _turnEnds = Stopwatch.GetTimestamp() + Math.Max(0, tailMilliseconds) * Stopwatch.Frequency / 1000;
			_turn = false;
			return;
		}
		if (_turn) return;
		bool continued = Stopwatch.GetTimestamp() < _turnEnds;
		_turn = true;
		// What the microphone heard just before the button: the first word, whole.
		if (_hearsComputer && _talkProblem == null && !continued)
		{
			for (int from = 0; from < _lead.Size; from += Pcm.Rate / 10)
				_onSamples?.Invoke(_lead.ToArray(from, Math.Min(_lead.Size, from + Pcm.Rate / 10)));
		}
		_lead.Clear();
	});

	public double Backlog => _player.Backlog;

	public void Start(bool echoCancelling)
	{
		lock (_gate)
		{
			ObjectDisposedException.ThrowIf(_disposed, this);
			if (_capture != null || _computer != null) return;
			StartWorker();
			Hand(() =>
			{
				_turn = false;
				_turnEnds = 0;
				_lead.Clear();
			});
			if (_source == ConversationSource.Computer)
			{
				var computer = new ComputerSound(HeardComputer, ComputerFailed);
				computer.Open();
				_computer = computer;
				_apart = computer.LeavesOwnVoiceOut;
				_hearsComputer = true;
				// The user's turns: the microphone, open from now so a turn loses no first word. Without one, the
				// computer is heard all the same, and Tôi nói says why it cannot be.
				try
				{
					var turns = new Capture(this);
					turns.Open();
					_capture = turns;
					_talkProblem = null;
				}
				catch (ConversationAudioException error)
				{
					_talkProblem = error.Message;
					DiagnosticLog.Info("conversation.computer_sound", "no microphone for the user's turns");
				}
				return;
			}
			_hearsComputer = false;
			_apart = false;
			_talkProblem = null;
			var capture = new Capture(this);
			capture.Open();
			_capture = capture;
		}
	}

	/// <summary>Windows' microphone has no echo cancelling to turn on or off.</summary>
	public void SetEchoCancelling(bool on)
	{
	}

	/// <summary>The microphone closes once the sound it had is read and handed on (the audio thread gets it before anything asked after).</summary>
	public void Stop()
	{
		Capture? capture;
		ComputerSound? computer;
		lock (_gate)
		{
			capture = _capture;
			_capture = null;
			computer = _computer;
			_computer = null;
		}
		computer?.Stop();
		capture?.Stop();
	}

	public void OnAudioThread(Action block)
	{
		lock (_gate)
		{
			if (_disposed) return;
			StartWorker();
		}
		Hand(block);
	}

	public void Play(byte[] pcm, Action done) => _player.Play(pcm, done);

	public void SetRate(float rate) => _player.SetRate(rate);

	public void StopPlayback() => _player.Stop();

	public void PlayAlone(byte[] pcm, Action done)
	{
		_alone.Stop();
		_alone.Play(pcm, done);
	}

	public void StopAlone() => _alone.Stop();

	public void Dispose()
	{
		Capture? capture;
		ComputerSound? computer;
		Thread? worker;
		lock (_gate)
		{
			if (_disposed) return;
			_disposed = true;
			capture = _capture;
			_capture = null;
			computer = _computer;
			_computer = null;
			worker = _worker;
		}
		computer?.Stop();
		capture?.Stop();
		_player.Dispose();
		_alone.Dispose();
		_work.CompleteAdding();
		if (worker != null && worker != Thread.CurrentThread) worker.Join(TimeSpan.FromSeconds(1));
	}

	private void StartWorker()
	{
		if (_worker != null) return;
		_worker = new Thread(Work) { IsBackground = true, Name = "MSTrans âm thanh" };
		_worker.Start();
	}

	private void Work()
	{
		foreach (Action action in _work.GetConsumingEnumerable())
		{
			try
			{
				action();
			}
			catch (Exception error)
			{
				DiagnosticLog.Error("conversation.audio", error);
			}
		}
	}

	private void Hand(Action action)
	{
		try
		{
			_work.Add(action);
		}
		catch (InvalidOperationException)
		{
			// Closed: nothing more runs.
		}
	}

	/// <summary>
	/// The microphone's sound, to whoever listens at the time it gets there. Beside the computer's sound, only
	/// during the user's turn; otherwise its last moments are kept for the turn to come.
	/// </summary>
	private void Heard(short[] samples) => Hand(() =>
	{
		if (!_hearsComputer || InTurn())
		{
			_onSamples?.Invoke(samples);
			return;
		}
		_lead.Append(samples);
		if (_lead.Size > LeadSamples) _lead.RemoveFirst(_lead.Size - LeadSamples);
	});

	/// <summary>The computer's sound: the others, but for the user's turn.</summary>
	private void HeardComputer(short[] samples) => Hand(() =>
	{
		if (!InTurn()) _onSamples?.Invoke(samples);
	});

	/// <summary>On the audio thread: the microphone is the one heard now (and there is one).</summary>
	private bool InTurn() => _talkProblem == null && (_turn || Stopwatch.GetTimestamp() < _turnEnds);

	private void ComputerFailed(ComputerSound computer, string message)
	{
		Capture? capture;
		lock (_gate)
		{
			if (_computer != computer) return;
			_computer = null;
			capture = _capture;
			_capture = null;
		}
		capture?.Stop();
		try
		{
			_onFailure?.Invoke(message);
		}
		catch (Exception error)
		{
			DiagnosticLog.Error("conversation.computer_sound", error);
		}
	}

	private void Failed(Capture capture, string message)
	{
		lock (_gate)
		{
			if (_capture != capture) return;
			_capture = null;
			if (_computer != null)
			{
				// Only the user's turns are lost: the computer's sound goes on, and Tôi nói says why it cannot be heard.
				_talkProblem = message;
				return;
			}
		}
		try
		{
			_onFailure?.Invoke(message);
		}
		catch (Exception error)
		{
			DiagnosticLog.Error("conversation.capture", error);
		}
	}

	private static string CaptureProblem(uint result) => result switch
	{
		2 or 6 => "Không thấy micrô. Cắm micrô (hoặc bật micrô trong Cài đặt Windows › Âm thanh) rồi bấm Nghe.",
		4 => "Micrô đang được ứng dụng khác dùng riêng. Đóng ứng dụng đó rồi bấm Nghe.",
		_ => $"Không mở được micrô (mã Windows {result}). Kiểm tra micrô và quyền micrô của ứng dụng máy tính trong Cài đặt Windows › Quyền riêng tư › Micrô.",
	};

	/// <summary>The microphone, open: twelve buffers of 40 ms, given back to Windows as soon as read.</summary>
	private sealed class Capture
	{
		private const int BufferSamples = Pcm.Rate / 25;
		private const int Buffers = 12;
		private static readonly TimeSpan Silent = TimeSpan.FromSeconds(3);
		private static readonly TimeSpan LastWait = TimeSpan.FromMilliseconds(120);

		private readonly WindowsConversationAudio _owner;
		private readonly AutoResetEvent _event = new(false);
		private readonly Queue<WaveBuffer> _ring = new();
		private readonly List<WaveBuffer> _all = new();
		private nint _handle;
		private Thread? _thread;
		private volatile bool _stopping;

		public Capture(WindowsConversationAudio owner)
		{
			_owner = owner;
		}

		public void Open()
		{
			WaveFormat format = WaveFormat.Pcm24k;
			uint opened = waveInOpen(out nint handle, WaveMapper, ref format, _event.SafeWaitHandle.DangerousGetHandle(), 0, CallbackEvent);
			if (opened != NoError) throw new ConversationAudioException(CaptureProblem(opened));
			_handle = handle;
			try
			{
				for (int index = 0; index < Buffers; index++)
				{
					var buffer = new WaveBuffer(BufferSamples * sizeof(short));
					_all.Add(buffer);
					Queue(buffer);
				}
				Check(waveInStart(_handle));
			}
			catch
			{
				Close();
				throw;
			}
			_thread = new Thread(Run) { IsBackground = true, Name = "MSTrans micrô", Priority = ThreadPriority.AboveNormal };
			_thread.Start();
		}

		public void Stop()
		{
			_stopping = true;
			_event.Set();
			Thread? thread = _thread;
			if (thread != null && thread != Thread.CurrentThread) thread.Join(TimeSpan.FromSeconds(2));
		}

		private void Run()
		{
			string? failure = null;
			long last = Stopwatch.GetTimestamp();
			try
			{
				while (!_stopping)
				{
					_event.WaitOne(100);
					if (Collect(requeue: !_stopping)) last = Stopwatch.GetTimestamp();
					else if (!_stopping && Stopwatch.GetElapsedTime(last) > Silent)
					{
						failure = "Micrô đã ngắt kết nối hoặc ngừng gửi âm thanh. Kiểm tra thiết bị rồi bấm Nghe để thử lại.";
						break;
					}
				}
				if (failure == null)
				{
					// Stopping: the buffer being filled comes back with what it has (the empty ones stay), and
					// what was heard goes on before anything asked after.
					waveInStop(_handle);
					long stoppedAt = Stopwatch.GetTimestamp();
					while (_ring.Count > 0 && !_ring.Peek().IsDone && Stopwatch.GetElapsedTime(stoppedAt) < LastWait) _event.WaitOne(10);
					Collect(requeue: false);
				}
			}
			catch (Exception error)
			{
				DiagnosticLog.Error("conversation.capture", error);
				failure = error is ConversationAudioException ? error.Message
					: "Micrô đã ngắt kết nối. Kiểm tra thiết bị rồi bấm Nghe để thử lại.";
			}
			finally
			{
				Close();
			}
			if (failure != null && !_stopping) _owner.Failed(this, failure);
		}

		/// <summary>Hands on what the filled buffers hold, in order; true when there was sound.</summary>
		private bool Collect(bool requeue)
		{
			bool heard = false;
			while (_ring.Count > 0 && _ring.Peek().IsDone)
			{
				WaveBuffer buffer = _ring.Dequeue();
				int count = Math.Min((int)buffer.BytesRecorded / sizeof(short), BufferSamples);
				if (count > 0)
				{
					var samples = new short[count];
					Marshal.Copy(buffer.Data, samples, 0, count);
					_owner.Heard(samples);
					heard = true;
				}
				if (requeue) Queue(buffer);
			}
			return heard;
		}

		/// <summary>The buffer, emptied, back to Windows to fill.</summary>
		private void Queue(WaveBuffer buffer)
		{
			if (buffer.Prepared && waveInUnprepareHeader(_handle, buffer.Header, HeaderSize) == NoError) buffer.Prepared = false;
			buffer.Reset(BufferSamples * sizeof(short));
			Check(waveInPrepareHeader(_handle, buffer.Header, HeaderSize));
			buffer.Prepared = true;
			Check(waveInAddBuffer(_handle, buffer.Header, HeaderSize));
			_ring.Enqueue(buffer);
		}

		private void Close()
		{
			if (_handle == 0) return;
			waveInReset(_handle);
			bool released = true;
			foreach (WaveBuffer buffer in _all)
			{
				if (buffer.Prepared && waveInUnprepareHeader(_handle, buffer.Header, HeaderSize) == NoError) buffer.Prepared = false;
				released &= !buffer.Prepared;
			}
			uint closed = waveInClose(_handle);
			_handle = 0;
			// A failing driver may still hold a buffer: only what it gave back is freed.
			if (released && closed is NoError or InvalidHandle)
			{
				foreach (WaveBuffer buffer in _all) buffer.Free();
			}
			_all.Clear();
			_ring.Clear();
		}

		private static void Check(uint result)
		{
			if (result != NoError) throw new ConversationAudioException(CaptureProblem(result));
		}
	}

	/// <summary>
	/// A speaker that plays what it is given one after another, without a gap: a tenth of a second at a
	/// time, three ahead, through <see cref="SpeechStretcher"/> at the rate asked. Opened when there is
	/// something to play, closed after a few quiet seconds.
	/// </summary>
	private sealed class Player : IDisposable
	{
		private const int BufferSamples = Pcm.Rate / 10;
		private const int Ahead = 3;
		private const int Pool = Ahead + 1;
		private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(5);
		private static readonly TimeSpan Retry = TimeSpan.FromSeconds(2);

		private sealed class Item(short[] samples, Action done, long end)
		{
			public short[] Samples { get; } = samples;
			public Action Done { get; } = done;
			/// <summary>Where it ends among all the samples given to play.</summary>
			public long End { get; } = end;
			public int Read;
		}

		private readonly string _name;
		private readonly object _gate = new();
		private readonly AutoResetEvent _wake = new(false);
		// Shared, under _gate.
		private readonly Queue<Item> _items = new();
		private readonly List<Item> _playing = new();
		private readonly List<Item> _dropped = new();
		private long _queuedEnd;
		private long _heardEnd;
		private long _stopAt;
		private bool _stopRequested;
		private float _rate = 1f;
		private bool _disposed;
		private Thread? _thread;
		// The speaker's thread only.
		private readonly SpeechStretcher _stretcher = new();
		private readonly List<short> _out = new();
		private readonly short[] _chunk = new short[BufferSamples];
		/// <summary>Once the sound made reaches `Output`, what was given to play has been heard up to `Input`.</summary>
		private readonly Queue<(long Output, long Input)> _marks = new();
		private readonly WaveBuffer?[] _buffers = new WaveBuffer?[Pool];
		private readonly Queue<WaveBuffer> _queued = new();
		private long _written;
		private long _writtenInput;
		private nint _handle;
		private long _quietSince;
		private long _failedAt;
		private uint _lastFailure;

		public Player(string name)
		{
			_name = name;
		}

		/// <summary>Seconds given to play and not heard yet (as made).</summary>
		public double Backlog
		{
			get
			{
				lock (_gate) return (_queuedEnd - _heardEnd) / (double)Pcm.Rate;
			}
		}

		public void SetRate(float rate)
		{
			lock (_gate) _rate = float.IsFinite(rate) ? Math.Clamp(rate, 1f, 1.35f) : 1f;
		}

		public void Play(byte[] pcm, Action done)
		{
			short[] samples = Pcm.Samples(pcm, pcm.Length / 2 * 2);
			bool closed;
			lock (_gate)
			{
				closed = _disposed;
				if (!closed)
				{
					_queuedEnd += samples.Length;
					_items.Enqueue(new Item(samples, done, _queuedEnd));
					if (_thread == null)
					{
						_thread = new Thread(Run) { IsBackground = true, Name = _name, Priority = ThreadPriority.AboveNormal };
						_thread.Start();
					}
				}
			}
			if (closed) ThreadPool.QueueUserWorkItem(_ => Call(done));
			else _wake.Set();
		}

		/// <summary>What is playing stops, and what waits to play is let go of (each told it is done).</summary>
		public void Stop()
		{
			bool running;
			lock (_gate)
			{
				if (_disposed) return;
				_dropped.AddRange(_playing);
				_dropped.AddRange(_items);
				_items.Clear();
				_playing.Clear();
				_stopAt = _queuedEnd;
				_heardEnd = Math.Max(_heardEnd, _stopAt);
				_stopRequested = true;
				running = _thread != null;
			}
			if (running) _wake.Set();
		}

		public void Dispose()
		{
			Thread? thread;
			lock (_gate)
			{
				if (_disposed) return;
				_disposed = true;
				_dropped.AddRange(_playing);
				_dropped.AddRange(_items);
				_items.Clear();
				_playing.Clear();
				thread = _thread;
			}
			_wake.Set();
			if (thread != null && thread != Thread.CurrentThread) thread.Join(TimeSpan.FromSeconds(1));
		}

		private void Run()
		{
			while (true)
			{
				_wake.WaitOne(_queued.Count > 0 ? 40 : _handle != 0 ? 250 : Timeout.Infinite);
				List<Item>? dropped = null;
				bool stop;
				bool disposed;
				long stopAt;
				float rate;
				lock (_gate)
				{
					disposed = _disposed;
					stop = _stopRequested;
					_stopRequested = false;
					stopAt = _stopAt;
					if (_dropped.Count > 0)
					{
						dropped = new List<Item>(_dropped);
						_dropped.Clear();
					}
					rate = _rate;
				}
				if (disposed)
				{
					try
					{
						Close();
					}
					catch (Exception error)
					{
						DiagnosticLog.Error("conversation.playback", error);
					}
					Done(dropped);
					return;
				}
				try
				{
					if (stop) Silence(stopAt);
					Done(dropped);
					Reap();
					Fill(rate);
					Complete();
					CloseWhenQuiet();
				}
				catch (Exception error)
				{
					DiagnosticLog.Error("conversation.playback", error);
					Fail();
				}
			}
		}

		/// <summary>The speaker stops at once; nothing it held is heard, and what is given next begins at `stopAt`.</summary>
		private void Silence(long stopAt)
		{
			if (_handle != 0) waveOutReset(_handle);
			while (_queued.Count > 0) Unprepare(_queued.Dequeue());
			_out.Clear();
			_marks.Clear();
			_stretcher.Reset(stopAt);
			_written = 0;
			_writtenInput = stopAt;
		}

		/// <summary>The parts the speaker has played: what ends in them has been heard.</summary>
		private void Reap()
		{
			long heard = -1;
			while (_queued.Count > 0 && _queued.Peek().IsDone)
			{
				WaveBuffer buffer = _queued.Dequeue();
				heard = buffer.InputEnd;
				Unprepare(buffer);
			}
			if (heard < 0) return;
			lock (_gate) _heardEnd = Math.Max(_heardEnd, heard);
		}

		/// <summary>Each sound given to play that has been heard to its end is told so.</summary>
		private void Complete()
		{
			List<Item>? done = null;
			lock (_gate)
			{
				for (int index = 0; index < _playing.Count; index++)
				{
					if (_playing[index].End > _heardEnd) continue;
					(done ??= new List<Item>()).Add(_playing[index]);
					_playing.RemoveAt(index--);
				}
			}
			Done(done);
		}

		/// <summary>Up to three parts ahead in the speaker, from what is given to play, at the rate asked.</summary>
		private void Fill(float rate)
		{
			_stretcher.Tempo = rate;
			while (_queued.Count < Ahead)
			{
				while (_out.Count < BufferSamples && Take(out ArraySegment<short> piece))
				{
					_stretcher.Push(piece);
					_stretcher.Process(_out);
					Mark();
				}
				bool more;
				lock (_gate) more = _items.Count > 0 && !_stopRequested;
				// Nothing more given for now: what the stretcher holds goes out before the speaker runs dry.
				if (_out.Count < BufferSamples && !more && _stretcher.Held > 0 && _queued.Count <= 1)
				{
					_stretcher.Flush(_out);
					Mark();
				}
				if (_out.Count == 0) break;
				// A short part only when the speaker would otherwise run dry.
				if (_out.Count < BufferSamples && _queued.Count > 1) break;
				if (!Write(Math.Min(BufferSamples, _out.Count))) break;
			}
		}

		/// <summary>The next piece given to play (a fifth of a second at most); none while a stop waits to be done.</summary>
		private bool Take(out ArraySegment<short> piece)
		{
			lock (_gate)
			{
				while (!_stopRequested && !_disposed && _items.Count > 0)
				{
					Item item = _items.Peek();
					int left = item.Samples.Length - item.Read;
					if (left <= 0)
					{
						_playing.Add(_items.Dequeue());
						continue;
					}
					int count = Math.Min(left, BufferSamples * 2);
					piece = new ArraySegment<short>(item.Samples, item.Read, count);
					item.Read += count;
					if (item.Read >= item.Samples.Length) _playing.Add(_items.Dequeue());
					return true;
				}
			}
			piece = default;
			return false;
		}

		/// <summary>The sound made so far reaches this far into what was given to play.</summary>
		private void Mark() => _marks.Enqueue((_written + _out.Count, _stretcher.Rendered));

		private bool Write(int count)
		{
			if (!OpenIfNeeded()) return false;
			WaveBuffer? buffer = Array.Find(_buffers, candidate => candidate is { Prepared: false });
			if (buffer == null) return false;
			_out.CopyTo(0, _chunk, 0, count);
			_out.RemoveRange(0, count);
			_written += count;
			while (_marks.Count > 0 && _marks.Peek().Output <= _written) _writtenInput = _marks.Dequeue().Input;
			buffer.InputEnd = _writtenInput;
			Marshal.Copy(_chunk, 0, buffer.Data, count);
			buffer.Reset(count * sizeof(short));
			CheckPlayback(waveOutPrepareHeader(_handle, buffer.Header, HeaderSize));
			buffer.Prepared = true;
			uint written = waveOutWrite(_handle, buffer.Header, HeaderSize);
			if (written != NoError)
			{
				Unprepare(buffer);
				CheckPlayback(written);
			}
			_queued.Enqueue(buffer);
			_quietSince = Stopwatch.GetTimestamp();
			return true;
		}

		private bool OpenIfNeeded()
		{
			if (_handle != 0) return true;
			if (_failedAt != 0 && Stopwatch.GetElapsedTime(_failedAt) < Retry)
			{
				// No speaker a moment ago: what was given is let go of rather than kept waiting.
				DropAll();
				return false;
			}
			WaveFormat format = WaveFormat.Pcm24k;
			uint opened = waveOutOpen(out nint handle, WaveMapper, ref format, _wake.SafeWaitHandle.DangerousGetHandle(), 0, CallbackEvent);
			if (opened != NoError)
			{
				if (opened != _lastFailure) DiagnosticLog.Warn("conversation.playback", $"{_name}: waveOutOpen {opened}");
				_lastFailure = opened;
				_failedAt = Stopwatch.GetTimestamp();
				DropAll();
				return false;
			}
			_failedAt = 0;
			_lastFailure = 0;
			_handle = handle;
			_quietSince = Stopwatch.GetTimestamp();
			for (int index = 0; index < _buffers.Length; index++) _buffers[index] ??= new WaveBuffer(BufferSamples * sizeof(short));
			return true;
		}

		private void CloseWhenQuiet()
		{
			if (_handle == 0 || _queued.Count > 0 || _out.Count > 0 || _stretcher.Held > 0) return;
			lock (_gate)
			{
				if (_items.Count > 0) return;
			}
			if (Stopwatch.GetElapsedTime(_quietSince) > Quiet) Close();
		}

		private void Close()
		{
			if (_handle == 0) return;
			waveOutReset(_handle);
			while (_queued.Count > 0) Unprepare(_queued.Dequeue());
			uint closed = waveOutClose(_handle);
			_handle = 0;
			for (int index = 0; index < _buffers.Length; index++)
			{
				WaveBuffer? buffer = _buffers[index];
				_buffers[index] = null;
				// A buffer a failing driver may still hold is left to it rather than freed.
				if (buffer != null && !buffer.Prepared && closed is NoError or InvalidHandle) buffer.Free();
			}
		}

		private void Unprepare(WaveBuffer buffer)
		{
			if (buffer.Prepared && _handle != 0 && waveOutUnprepareHeader(_handle, buffer.Header, HeaderSize) == NoError) buffer.Prepared = false;
		}

		/// <summary>The speaker failed: it is closed, and what was given to play is let go of (the next sentence opens it again).</summary>
		private void Fail()
		{
			try
			{
				Close();
			}
			catch (Exception error)
			{
				DiagnosticLog.Error("conversation.playback", error);
			}
			_failedAt = Stopwatch.GetTimestamp();
			DropAll();
		}

		/// <summary>Everything given to play is let go of, each told it is done; what is given next begins after it.</summary>
		private void DropAll()
		{
			var dropped = new List<Item>();
			long stopAt;
			lock (_gate)
			{
				dropped.AddRange(_dropped);
				dropped.AddRange(_playing);
				dropped.AddRange(_items);
				_dropped.Clear();
				_playing.Clear();
				_items.Clear();
				stopAt = _stopAt = _queuedEnd;
				_heardEnd = Math.Max(_heardEnd, stopAt);
				_stopRequested = false;
			}
			Silence(stopAt);
			Done(dropped);
		}

		private static void Done(List<Item>? items)
		{
			if (items == null) return;
			foreach (Item item in items) Call(item.Done);
		}

		private static void Call(Action done)
		{
			try
			{
				done();
			}
			catch (Exception error)
			{
				DiagnosticLog.Error("conversation.playback", error);
			}
		}

		private static void CheckPlayback(uint result)
		{
			if (result != NoError) throw new ConversationAudioException($"Không phát được âm thanh (mã Windows {result}). Kiểm tra loa mặc định.");
		}
	}

	private sealed class WaveBuffer
	{
		private static readonly int FlagsAt = (int)Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.Flags));
		private static readonly int RecordedAt = (int)Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.BytesRecorded));
		private readonly int _capacity;
		private bool _freed;

		public WaveBuffer(int bytes)
		{
			_capacity = bytes;
			Data = Marshal.AllocHGlobal(bytes);
			Header = Marshal.AllocHGlobal((int)HeaderSize);
			Reset(bytes);
		}

		public nint Data { get; }
		public nint Header { get; }
		public bool Prepared { get; set; }
		/// <summary>Played: how far into what was given to play its sound reaches.</summary>
		public long InputEnd { get; set; }

		public bool IsDone => ((uint)Marshal.ReadInt32(Header, FlagsAt) & HeaderDone) != 0;

		public uint BytesRecorded => (uint)Marshal.ReadInt32(Header, RecordedAt);

		/// <summary>A fresh header for `bytes` of the buffer (flags cleared: only for a header not prepared).</summary>
		public void Reset(int bytes) =>
			Marshal.StructureToPtr(new WaveHeader { Data = Data, BufferLength = (uint)Math.Min(bytes, _capacity) }, Header, false);

		public void Free()
		{
			if (_freed) return;
			_freed = true;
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
			Format = 1,
			Channels = 1,
			SamplesPerSecond = Pcm.Rate,
			BytesPerSecond = Pcm.Rate * sizeof(short),
			BlockAlignment = sizeof(short),
			BitsPerSample = 16,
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
	private static extern uint waveInStop(nint handle);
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
