using System.Collections.Generic;
using System.Threading.Tasks;

namespace TransLinguaWindows;

public sealed record AssistantResult(string Result, string DetectedLanguage, IReadOnlyList<string> Suggestions)
{
	// "Nghĩa" (as on the phones): an outgoing translation translated back into Vietnamese, so the user sees what the
	// partner will read. Streamed answers return as soon as Result is whole; the meaning comes after it and may be
	// lost (null) without costing the translation. Null too when not asked for.
	public Task<string?> Meaning { get; init; } = Task.FromResult<string?>(null);
}
