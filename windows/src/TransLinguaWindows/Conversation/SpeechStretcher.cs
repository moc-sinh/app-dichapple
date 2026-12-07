using System;
using System.Collections.Generic;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// Reads speech faster without raising its voice (as the phones' playback rate with the pitch kept), by
/// WSOLA: pieces of 40 ms are taken from the sound a little further apart than they are put back together,
/// each joined to the one before where the two sound most alike. At 1× the sound goes through untouched,
/// and going from one rate to the other leaves no seam. Positions count the samples pushed, from the
/// first (or from where <see cref="Reset"/> said).
/// </summary>
public sealed class SpeechStretcher
{
	/// <summary>A piece (40 ms), the join between two (8 ms), and how far a join may move to match (±7,5 ms).</summary>
	public const int Sequence = Pcm.Rate / 25;
	public const int Overlap = Pcm.Rate / 125;
	public const int Seek = Pcm.Rate * 15 / 1000;
	/// <summary>The sound given out per piece.</summary>
	private const int Step = Sequence - Overlap;
	private const float Fastest = 1.5f;

	private float[] _input = new float[Pcm.Rate];
	private int _count;
	/// <summary>Where `_input[0]` is, and where what was pushed ends.</summary>
	private long _start;
	private long _end;
	/// <summary>At 1×: the next sample to give out.</summary>
	private long _next;
	/// <summary>Stretching: the end of the last piece, not yet given out, and where it was taken from.</summary>
	private readonly float[] _mid = new float[Overlap];
	private bool _active;
	private long _midAt;
	/// <summary>Where the next piece would begin if every join fell where it should.</summary>
	private double _ideal;
	/// <summary>How far into what was pushed the sound given out has come.</summary>
	private long _rendered;
	private float _tempo = 1f;

	/// <summary>How much faster than made: 1 to 1,5 (Hội thoại uses up to 1,35).</summary>
	public float Tempo
	{
		get => _tempo;
		set => _tempo = float.IsFinite(value) ? Math.Clamp(value, 1f, Fastest) : 1f;
	}

	/// <summary>Samples pushed whose sound has not been given out yet.</summary>
	public int Held => (int)(_end - _rendered);

	/// <summary>How far into what was pushed the sound given out has come.</summary>
	public long Rendered => _rendered;

	public void Push(ReadOnlySpan<short> samples)
	{
		if (samples.IsEmpty) return;
		Reserve(_count + samples.Length);
		for (int i = 0; i < samples.Length; i++) _input[_count + i] = samples[i];
		_count += samples.Length;
		_end += samples.Length;
	}

	/// <summary>Gives out the sound it can (at 1×, all of it); returns how many of the samples pushed that came to.</summary>
	public int Process(List<short> output)
	{
		long before = _rendered;
		while (true)
		{
			if (!_active)
			{
				if (_tempo <= 1.0005f)
				{
					// As made.
					for (long position = _next; position < _end; position++) output.Add(ToShort(At(position)));
					_next = _end;
					_rendered = Math.Max(_rendered, _end);
					DropBefore(_end);
					break;
				}
				// Faster from the next sample on: its first piece goes out as it is.
				DropBefore(_next);
				if (_end - _next < Sequence) break;
				long first = _next;
				for (int i = 0; i < Step; i++) output.Add(ToShort(At(first + i)));
				TakeMid(first + Step);
				_ideal = first + _tempo * Step;
				_active = true;
				RenderTo(_ideal);
				continue;
			}
			if (_tempo <= 1.0005f)
			{
				// Back to 1×: the end of the last piece goes out, and the sound goes on from just after it.
				for (int i = 0; i < Overlap; i++) output.Add(ToShort(_mid[i]));
				_next = _midAt + Overlap;
				_active = false;
				RenderTo(_next);
				continue;
			}
			long center = (long)Math.Round(_ideal);
			long high = center + Seek / 2;
			if (high + Sequence > _end) break;
			Join(Best(center, Math.Max(_start, center - Seek / 2), high), output);
			_ideal += _tempo * Step;
			RenderTo(_ideal);
			DropUnneeded();
		}
		return (int)(_rendered - before);
	}

	/// <summary>Nothing more is coming for now: what it holds goes out too, and it begins anew after it.</summary>
	public int Flush(List<short> output)
	{
		long before = _rendered;
		Process(output);
		long realEnd = _end;
		if (_active)
		{
			// Silence after the sound lets the last pieces be taken, until they reach its end.
			var silence = new short[Sequence + Seek];
			while (_midAt + Overlap < realEnd)
			{
				long center = (long)Math.Round(_ideal);
				long high = center + Seek / 2;
				while (high + Sequence > _end) Push(silence);
				Join(Best(center, Math.Max(_start, center - Seek / 2), high), output);
				_ideal += _tempo * Step;
				DropUnneeded();
			}
			for (int i = 0; i < Overlap; i++) output.Add(ToShort(_mid[i]));
		}
		else
		{
			// Too little to read faster: the rest goes out as it is.
			for (long position = _next; position < realEnd; position++) output.Add(ToShort(At(position)));
		}
		Reset(realEnd);
		return (int)(_rendered - before);
	}

	/// <summary>Lets go of everything; the next sample pushed is at `position`.</summary>
	public void Reset(long position)
	{
		_count = 0;
		_start = _end = _next = position;
		_rendered = position;
		_active = false;
		_ideal = position;
	}

	private void RenderTo(double position) => _rendered = Math.Max(_rendered, Math.Min(_end, (long)Math.Floor(position)));

	/// <summary>Where, between `low` and `high`, the sound best goes on from the end of the last piece (the nearest to `center` when alike).</summary>
	private long Best(long center, long low, long high)
	{
		long best = Math.Clamp(center, low, high);
		double bestScore = Score(best);
		for (int distance = 1; distance <= Seek / 2; distance++)
		{
			Consider(center - distance);
			Consider(center + distance);
		}
		return best;

		void Consider(long candidate)
		{
			if (candidate < low || candidate > high || candidate == best) return;
			double score = Score(candidate);
			if (score <= bestScore) return;
			bestScore = score;
			best = candidate;
		}
	}

	/// <summary>How alike the end of the last piece and the sound at `position` are (normalised cross-correlation).</summary>
	private double Score(long position)
	{
		int at = (int)(position - _start);
		double product = 0, energy = 0;
		for (int i = 0; i < Overlap; i++)
		{
			float sample = _input[at + i];
			product += _mid[i] * sample;
			energy += sample * sample;
		}
		return energy <= 1e-6 ? 0 : product / Math.Sqrt(energy);
	}

	/// <summary>The end of the last piece fades into the piece at `position`, which goes out, all but its own end.</summary>
	private void Join(long position, List<short> output)
	{
		for (int i = 0; i < Overlap; i++)
		{
			float weight = (float)i / Overlap;
			output.Add(ToShort(_mid[i] * (1 - weight) + At(position + i) * weight));
		}
		for (long sample = position + Overlap; sample < position + Step; sample++) output.Add(ToShort(At(sample)));
		TakeMid(position + Step);
	}

	private void TakeMid(long position)
	{
		Array.Copy(_input, (int)(position - _start), _mid, 0, Overlap);
		_midAt = position;
	}

	private float At(long position) => _input[(int)(position - _start)];

	/// <summary>
	/// Keeps what the next join may take (from half the search before where it should fall) and the sound
	/// right after the last piece (where 1× goes on from).
	/// </summary>
	private void DropUnneeded() => DropBefore(Math.Min(_midAt + Overlap, (long)Math.Floor(_ideal) - Seek / 2 - 1));

	private void DropBefore(long position)
	{
		int drop = (int)Math.Clamp(position - _start, 0, _count);
		if (drop == 0) return;
		Array.Copy(_input, drop, _input, 0, _count - drop);
		_count -= drop;
		_start += drop;
	}

	private void Reserve(int size)
	{
		if (size <= _input.Length) return;
		Array.Resize(ref _input, Math.Max(size, _input.Length * 2));
	}

	private static short ToShort(float value) => (short)Math.Clamp(MathF.Round(value), short.MinValue, short.MaxValue);
}
