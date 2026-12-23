using System.Collections.Generic;
using System.Threading.Tasks;

namespace TransLinguaWindows;

public sealed record AssistantResult(string Result, string DetectedLanguage, IReadOnlyList<string> Suggestions)
{
	// "Nghĩa" (as on the phones): an outgoing translation translated back into Vietnamese, so the user sees what the
	// partner will read. Streamed answers return as soon as Result is whole; the meaning comes after it and may be
	// lost (null) without costing the translation. Null too when not asked for.
	public Task<string?> Meaning { get; init; } = Task.FromResult<string?>(null);

	// The meaning as it is being written (streamed answers only), for the column beside the translation: null when
	// the answer came whole. Its last text is not the result; Meaning is.
	public LiveText? MeaningLive { get; init; }
}

// Text that grows while an answer streams in. Changed is raised on the thread that reads the stream.
public sealed class LiveText
{
	private string _latest = "";

	public string Latest => System.Threading.Volatile.Read(ref _latest);

	public event System.Action<string>? Changed;

	public void Report(string text)
	{
		System.Threading.Volatile.Write(ref _latest, text);
		try
		{
			Changed?.Invoke(text);
		}
		catch
		{
			// A listener's trouble never costs the answer.
		}
	}
}
