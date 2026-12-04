using System;
using System.IO;
using System.Text;

namespace TransLinguaWindows.Conversation;

/// <summary>Sound as OpenAI's speech services take and give it: 24 kHz, mono, 16-bit little-endian PCM.</summary>
public static class Pcm
{
	public const int Rate = 24_000;

	public static byte[] Data(short[] samples, int from = 0, int to = -1)
	{
		if (to < 0) to = samples.Length;
		var output = new byte[(to - from) * 2];
		int j = 0;
		for (int i = from; i < to; i++)
		{
			int v = samples[i];
			output[j++] = (byte)(v & 0xFF);
			output[j++] = (byte)((v >> 8) & 0xFF);
		}
		return output;
	}

	public static short[] Samples(byte[] data, int length = -1)
	{
		if (length < 0) length = data.Length;
		var output = new short[length / 2];
		for (int i = 0; i < output.Length; i++)
		{
			output[i] = (short)(data[2 * i] | (data[2 * i + 1] << 8));
		}
		return output;
	}

	/// <summary>A WAV file around the samples, for the transcription upload.</summary>
	public static byte[] Wav(short[] samples, int rate = Rate) => Wav(Data(samples), rate);

	/// <summary>A WAV file around PCM16 bytes.</summary>
	public static byte[] Wav(byte[] pcm, int rate = Rate)
	{
		using var header = new MemoryStream(44 + pcm.Length);
		void Put(string text) { byte[] b = Encoding.ASCII.GetBytes(text); header.Write(b, 0, b.Length); }
		void Put32(int value) { header.WriteByte((byte)(value & 0xFF)); header.WriteByte((byte)((value >> 8) & 0xFF)); header.WriteByte((byte)((value >> 16) & 0xFF)); header.WriteByte((byte)((value >> 24) & 0xFF)); }
		void Put16(int value) { header.WriteByte((byte)(value & 0xFF)); header.WriteByte((byte)((value >> 8) & 0xFF)); }
		Put("RIFF"); Put32(36 + pcm.Length); Put("WAVE");
		Put("fmt "); Put32(16); Put16(1); Put16(1); Put32(rate); Put32(rate * 2); Put16(2); Put16(16);
		Put("data"); Put32(pcm.Length);
		header.Write(pcm, 0, pcm.Length);
		return header.ToArray();
	}

	/// <summary>
	/// The PCM16 bytes in a WAV file (its "data" chunk), as Google sends its voices; bytes that are
	/// not a WAV file are taken as PCM16 already.
	/// </summary>
	public static byte[] BodyOfWav(byte[] file)
	{
		bool Tag(int at, string s)
		{
			if (at + 4 > file.Length) return false;
			for (int k = 0; k < 4; k++) if (file[at + k] != (byte)s[k]) return false;
			return true;
		}
		if (file.Length < 12 || !Tag(0, "RIFF") || !Tag(8, "WAVE")) return file.AsSpan(0, file.Length / 2 * 2).ToArray();
		int offset = 12;
		while (offset + 8 <= file.Length)
		{
			int size = file[offset + 4] | (file[offset + 5] << 8) | (file[offset + 6] << 16) | (file[offset + 7] << 24);
			int start = offset + 8;
			if (Tag(offset, "data"))
			{
				// A file written as it was made may give no length, or one past its end.
				int end = (size <= 0 || size > file.Length - start) ? file.Length : start + size;
				return file.AsSpan(start, (end - start) / 2 * 2).ToArray();
			}
			if (size < 0 || size > file.Length - start) break;
			offset = start + size + size % 2;
		}
		return Array.Empty<byte>();
	}

	public static double Seconds(byte[] pcm) => Seconds(pcm.Length);

	public static double Seconds(int bytes) => (bytes / 2) / (double)Rate;

	/// <summary>Loudness in dB below full scale; -100 for silence.</summary>
	public static double Dbfs(short[] samples, int from = 0, int to = -1)
	{
		if (to < 0) to = samples.Length;
		if (to <= from) return -100.0;
		double sum = 0;
		for (int i = from; i < to; i++)
		{
			double v = samples[i] / 32768.0;
			sum += v * v;
		}
		double rms = Math.Sqrt(sum / (to - from));
		return rms > 0 ? Math.Max(-100.0, 20 * Math.Log10(rms)) : -100.0;
	}
}

/// <summary>A growable list of samples without boxing.</summary>
public sealed class SampleBuffer
{
	public short[] Array { get; private set; }

	public int Size { get; private set; }

	public SampleBuffer(int capacity = 4096)
	{
		Array = new short[capacity];
	}

	public void Append(short[] samples, int from = 0, int to = -1)
	{
		if (to < 0) to = samples.Length;
		int n = to - from;
		Ensure(Size + n);
		System.Array.Copy(samples, from, Array, Size, n);
		Size += n;
	}

	public void Append(SampleBuffer other) => Append(other.Array, 0, other.Size);

	/// <summary>Drops the first n samples.</summary>
	public void RemoveFirst(int n)
	{
		int k = Math.Min(n, Size);
		System.Array.Copy(Array, k, Array, 0, Size - k);
		Size -= k;
	}

	public void Clear() => Size = 0;

	public short[] ToArray(int from = 0, int to = -1)
	{
		if (to < 0) to = Size;
		return Array.AsSpan(from, to - from).ToArray();
	}

	private void Ensure(int n)
	{
		if (n <= Array.Length) return;
		var bigger = new short[Math.Max(n, Array.Length * 2)];
		System.Array.Copy(Array, bigger, Size);
		Array = bigger;
	}
}
