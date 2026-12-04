using System;
using System.Threading;
using System.Threading.Tasks;

namespace TransLinguaWindows.Conversation;

/// <summary>Explicit microphone capture and serial playback of mono, little-endian PCM16 at 24 kHz.</summary>
public interface IConversationAudio : IDisposable
{
	event Action<short[]>? Samples;
	event Action? CaptureFailed;
	void StartCapture();
	void StopCapture();
	Task PlayAsync(byte[] pcm, CancellationToken token);
	Task SpeakAsync(string text, string language, CancellationToken token);
	void StopPlayback();
}

/// <summary>A local audio error with a message safe to show in the conversation window.</summary>
public sealed class ConversationAudioException(string message, Exception? cause = null) : InvalidOperationException(message, cause);
