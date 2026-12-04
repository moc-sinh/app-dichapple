using System;
using System.Collections.Generic;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// Cuts the microphone's sound into utterances: from just before the first syllable to the pause
/// that ends the sentence. Each utterance is transcribed and translated on its own, so a meeting
/// is translated sentence by sentence, whoever speaks.
///
/// Speech is sound well above the room's own noise, and a set pause ends a turn (0.4–1.4 s). The
/// noise level is the quiet end of the last few seconds, so it follows a noisy room.
/// (Ported from the Android core.)
/// </summary>
public sealed class SpeechSegmenter
{
	public sealed class Utterance
	{
		public short[] Samples { get; }

		/// <summary>Seconds since listening began, at the first sample.</summary>
		public double Start { get; }

		public double Duration => Samples.Length / (double)Pcm.Rate;

		public Utterance(short[] samples, double start)
		{
			Samples = samples;
			Start = start;
		}
	}

	public const int Frame = Pcm.Rate / 50;
	private const double FrameSeconds = 0.02;
	private const int PrerollFrames = 15;
	private const int TailFrames = 10;
	private const double MinimumSpeech = 0.3;
	private const double MinimumSpeechDb = -52.0;
	private const int HistoryFrames = 250;

	/// <summary>Quiet this long ends an utterance.</summary>
	public double Silence { get; set; }

	/// <summary>Longer speech is cut at its quietest moment, so a long talk is translated as it goes.</summary>
	public double MaxLength { get; set; }

	/// <summary>Someone is speaking now.</summary>
	public bool Speaking { get; private set; }

	/// <summary>Sound some way above the room's noise, if not as loud as an utterance must begin: a far or quiet voice.</summary>
	public bool Audible { get; private set; }

	/// <summary>The microphone is not listened to while the computer speaks a translation aloud.</summary>
	public bool Muted { get; private set; }

	private int _audibleFrames;
	private int _audibleHold;
	private readonly double[] _history = new double[HistoryFrames];
	private int _historyCount;
	private int _historyNext;
	private double _floorDb = -65.0;
	private int _framesSinceFloor;
	private int _confirm;
	private int _quietFrames;
	private readonly SampleBuffer _current = new SampleBuffer();
	private int _currentStart;
	private int _lead;
	private readonly SampleBuffer _preroll = new SampleBuffer();
	private readonly SampleBuffer _pending = new SampleBuffer();
	private int _position;
	private int _steadyFrames;
	private double _steadyDb;

	public SpeechSegmenter(double silence = 0.7, double maxLength = 15.0)
	{
		Silence = silence;
		MaxLength = maxLength;
	}

	/// <summary>
	/// Where long speech is split: after the quietest 20 ms of its last six seconds (a breath
	/// between sentences, usually), never in its first half.
	/// </summary>
	public static int Split(short[] samples, int count = -1)
	{
		if (count < 0) count = samples.Length;
		int frames = count / Frame;
		int earliest = Math.Max(frames / 2, frames - 300);
		int quietest = frames;
		double quietestDb = double.PositiveInfinity;
		for (int index = earliest; index < frames; index++)
		{
			int start = index * Frame;
			double db = Pcm.Dbfs(samples, start, start + Frame);
			if (db < quietestDb)
			{
				quietestDb = db;
				quietest = index;
			}
		}
		return Math.Min(count, (quietest + 1) * Frame);
	}

	/// <summary>Takes the next samples (24 kHz); returns the utterances they ended.</summary>
	public List<Utterance> Push(short[] samples)
	{
		_pending.Append(samples);
		var ended = new List<Utterance>();
		int offset = 0;
		while (_pending.Size - offset >= Frame)
		{
			Utterance? u = Process(_pending.Array, offset);
			if (u != null) ended.Add(u);
			offset += Frame;
		}
		_pending.RemoveFirst(offset);
		return ended;
	}

	/// <summary>Listening stops: what was being said goes out as it is.</summary>
	public Utterance? Flush()
	{
		try
		{
			if (!Speaking) return null;
			return Finish();
		}
		finally
		{
			Speaking = false;
			_current.Clear();
			_preroll.Clear();
			_pending.Clear();
			_confirm = 0;
			_quietFrames = 0;
		}
	}

	/// <summary>The computer starts speaking: what was being said goes out, and nothing is heard until Unmute.</summary>
	public Utterance? Mute()
	{
		Muted = true;
		Utterance? utterance = Speaking ? Finish() : null;
		Speaking = false;
		_current.Clear();
		_preroll.Clear();
		_confirm = 0;
		return utterance;
	}

	public void Unmute()
	{
		Muted = false;
		_preroll.Clear();
		_confirm = 0;
		_quietFrames = 0;
	}

	private Utterance? Process(short[] frame, int from)
	{
		_position += Frame;
		if (Muted) return null;
		double db = Pcm.Dbfs(frame, from, from + Frame);
		if (_steadyFrames == 0 || Math.Abs(db - _steadyDb) > 1.5)
		{
			_steadyDb = db;
			_steadyFrames = 1;
		}
		else _steadyFrames = Math.Min(_steadyFrames + 1, 75);
		Remember(db);
		// A fan present at startup can pass the initial onset threshold. A sustained,
		// almost unchanging level is room noise, not an endless spoken sentence.
		if (_steadyFrames >= 75 && db > MinimumSpeechDb - 6 && db > _floorDb + 5)
		{
			_floorDb = Math.Clamp(db, -90, -25);
			Speaking = Audible = false;
			_confirm = _quietFrames = _audibleFrames = _audibleHold = 0;
			_current.Clear();
			_preroll.Clear();
			return null;
		}
		// Three frames in a row (a click is one), and a moment after.
		_audibleFrames = db >= Math.Max(MinimumSpeechDb - 6, _floorDb + 6) ? _audibleFrames + 1 : 0;
		_audibleHold = _audibleFrames >= 3 ? 15 : Math.Max(0, _audibleHold - 1);
		Audible = _audibleHold > 0;
		double onset = Math.Max(MinimumSpeechDb, _floorDb + 10);
		double release = Math.Max(MinimumSpeechDb - 6, _floorDb + 5);

		if (!Speaking)
		{
			_preroll.Append(frame, from, from + Frame);
			if (_preroll.Size > PrerollFrames * Frame) _preroll.RemoveFirst(_preroll.Size - PrerollFrames * Frame);
			// Two loud frames in a row: a click is one.
			_confirm = db >= onset ? _confirm + 1 : 0;
			if (_confirm >= 2)
			{
				Speaking = true;
				_confirm = 0;
				_quietFrames = 0;
				_current.Clear();
				_current.Append(_preroll);
				_currentStart = _position - _preroll.Size;
				_lead = _preroll.Size;
				_preroll.Clear();
			}
			return null;
		}

		_current.Append(frame, from, from + Frame);
		_quietFrames = db < release ? _quietFrames + 1 : 0;
		double said = (_current.Size - _lead - _quietFrames * Frame) / (double)Pcm.Rate;
		if (_quietFrames * FrameSeconds >= Pause(said)) return Finish();
		if (_current.Size >= MaxLength * Pcm.Rate) return Cut();
		return null;
	}

	/// <summary>
	/// The pause that ends an utterance `said` seconds long: the one set, for a sentence of up to three
	/// seconds; shorter as it goes on, down to 0.35 s at eight.
	/// </summary>
	public double Pause(double said)
	{
		double shortest = Math.Min(Silence, 0.35);
		return Silence - (Silence - shortest) * Math.Clamp((said - 3) / 5, 0.0, 1.0);
	}

	/// <summary>The noise level: the quiet end (10th percentile) of the last five seconds.</summary>
	private void Remember(double db)
	{
		if (_historyCount < HistoryFrames)
		{
			_history[_historyCount++] = db;
		}
		else
		{
			_history[_historyNext] = db;
			_historyNext = (_historyNext + 1) % HistoryFrames;
		}
		_framesSinceFloor++;
		// At startup someone may already be speaking. Let onset detection use the
		// initial room estimate, and never learn a raised noise floor from that speech.
		if (_historyCount < 20 || _framesSinceFloor < 10) return;
		_framesSinceFloor = 0;
		var sorted = _history.AsSpan(0, _historyCount).ToArray();
		System.Array.Sort(sorted);
		double candidate = Math.Clamp(sorted[sorted.Length / 10], -90.0, -25.0);
		if (!Speaking || candidate < _floorDb) _floorDb = candidate;
	}

	private Utterance? Finish()
	{
		Speaking = false;
		int trailing = Math.Max(0, _quietFrames - TailFrames) * Frame;
		int keptEnd = _current.Size - Math.Min(trailing, _current.Size);
		double speech = (_current.Size - _lead - _quietFrames * Frame) / (double)Pcm.Rate;
		_preroll.Clear();
		int tail = PrerollFrames * Frame;
		_preroll.Append(_current.Array, Math.Max(0, _current.Size - tail), _current.Size);
		_quietFrames = 0;
		Utterance? utterance = speech >= MinimumSpeech ? new Utterance(_current.ToArray(0, keptEnd), _currentStart / (double)Pcm.Rate) : null;
		_current.Clear();
		return utterance;
	}

	/// <summary>Splits a long speech where it is quietest.</summary>
	private Utterance Cut()
	{
		int splitAt = Split(_current.Array, _current.Size);
		var utterance = new Utterance(_current.ToArray(0, splitAt), _currentStart / (double)Pcm.Rate);
		_current.RemoveFirst(splitAt);
		_currentStart += splitAt;
		_lead = 0;
		_quietFrames = 0;
		return utterance;
	}
}
