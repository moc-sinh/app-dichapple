using System;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// Runs on the audio thread: cuts what the others say into sentences, keeps what the user says while
/// the Tôi nói button is down, and with a live engine passes the sound on as it comes. Everything it
/// reports goes to the model's thread through `post`. (Ported from Android.)
/// </summary>
public sealed class Listener
{
	private const int RecentSamples = Pcm.Rate * 3 / 10;
	/// <summary>A live engine is sent the sound as soon as there is this much of it (a fiftieth of a second).</summary>
	private const int SmallestChunk = Pcm.Rate / 50;
	/// <summary>A turn longer than this goes on as it is said, a piece at a time (cut at a breath).</summary>
	private const int LongestPiece = Pcm.Rate * 20;

	private readonly Action<Action> _post;
	// Ten seconds at most: a room that talks on is translated as it goes, not 15 s late.
	private readonly SpeechSegmenter _segmenter;
	/// <summary>The last moments of sound, so the user's first syllable is kept.</summary>
	private readonly SampleBuffer _recent = new();
	private SampleBuffer? _mine;
	private int _minePieces;
	private readonly SampleBuffer _chunk = new();
	private int _sinceLevel;

	public Listener(double silence, bool streams, Action<Action> post)
	{
		_segmenter = new SpeechSegmenter(silence, maxLength: 10.0);
		Streams = streams;
		_post = post;
	}

	public bool Streams { get; }

	public Action<SpeechSegmenter.Utterance>? OnUtterance { get; set; }

	/// <summary>What the user said while holding the button: the whole turn, or a long turn piece by piece (samples, first, last).</summary>
	public Action<short[], bool, bool>? OnMine { get; set; }

	/// <summary>The level of the sound just heard (dBFS), and whether someone is speaking.</summary>
	public Action<double, bool>? OnLevel { get; set; }

	/// <summary>
	/// The sound just heard (a fiftieth of a second or more, as PCM16), whether someone is speaking in it,
	/// and whether a sound some way above the room's noise is (a far or quiet voice).
	/// </summary>
	public Action<byte[], bool, bool>? OnChunk { get; set; }

	public void Take(short[] samples)
	{
		SampleBuffer? held = _mine;
		if (held != null)
		{
			held.Append(samples);
			if (held.Size >= LongestPiece) GiveMine(last: false);
		}
		else
		{
			foreach (SpeechSegmenter.Utterance utterance in _segmenter.Push(samples)) Deliver(utterance);
		}
		_recent.Append(samples);
		if (_recent.Size > RecentSamples) _recent.RemoveFirst(_recent.Size - RecentSamples);
		if (Streams)
		{
			_chunk.Append(samples);
			if (_chunk.Size >= SmallestChunk)
			{
				byte[] data = Pcm.Data(_chunk.Array, 0, _chunk.Size);
				_chunk.Clear();
				bool speech = _mine != null || _segmenter.Speaking;
				bool audible = _segmenter.Audible;
				_post(() => OnChunk?.Invoke(data, speech, audible));
			}
		}
		_sinceLevel += samples.Length;
		if (_sinceLevel >= Pcm.Rate / 10)
		{
			_sinceLevel = 0;
			int from = Math.Max(0, samples.Length - Pcm.Rate / 10);
			double level = Pcm.Dbfs(samples, from, samples.Length);
			bool speaking = _mine != null || _segmenter.Speaking;
			_post(() => OnLevel?.Invoke(level, speaking));
		}
	}

	/// <summary>
	/// The button went down: what the others were saying goes out, and from now on the sound is the user's.
	/// `withRecent`: the last moments heard are the user's too (one microphone for everyone); not when the
	/// others are heard from the computer's own sound.
	/// </summary>
	public void BeginMine(bool withRecent = true)
	{
		if (_mine != null) return;
		bool phoneSpoke = _segmenter.Muted;
		if (_segmenter.Flush() is { } utterance) Deliver(utterance);
		var mine = new SampleBuffer();
		if (withRecent && !phoneSpoke) mine.Append(_recent);
		_mine = mine;
		_minePieces = 0;
	}

	public void EndMine() => GiveMine(last: true);

	/// <summary>The turn so far: all of it at the end, otherwise up to its last breath.</summary>
	private void GiveMine(bool last)
	{
		SampleBuffer? held = _mine;
		if (held == null) return;
		int split = last ? held.Size : SpeechSegmenter.Split(held.Array, held.Size);
		short[] piece = held.ToArray(0, split);
		if (last)
		{
			_mine = null;
		}
		else
		{
			var rest = new SampleBuffer();
			rest.Append(held.Array, split, held.Size);
			_mine = rest;
		}
		bool first = _minePieces == 0;
		_minePieces += 1;
		_post(() => OnMine?.Invoke(piece, first, last));
	}

	public void Mute()
	{
		if (_segmenter.Mute() is { } utterance) Deliver(utterance);
	}

	public void Unmute() => _segmenter.Unmute();

	public void SetSilence(double seconds) => _segmenter.Silence = seconds;

	public void Flush()
	{
		EndMine();
		if (_segmenter.Flush() is { } utterance) Deliver(utterance);
		// The last moment of sound goes too: it may end the last word.
		if (Streams && _chunk.Size > 0)
		{
			byte[] data = Pcm.Data(_chunk.Array, 0, _chunk.Size);
			_post(() => OnChunk?.Invoke(data, false, false));
		}
		_chunk.Clear();
	}

	private void Deliver(SpeechSegmenter.Utterance utterance) => _post(() => OnUtterance?.Invoke(utterance));
}
