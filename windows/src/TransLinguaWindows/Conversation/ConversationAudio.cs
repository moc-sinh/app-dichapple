using System;

namespace TransLinguaWindows.Conversation;

/// <summary>
/// The microphone and the speaker, as Windows gives them (the phones' AudioPort). Sound is 24 kHz mono
/// PCM16 both ways.
/// </summary>
public interface IConversationAudio : IDisposable
{
	/// <summary>24 kHz mono samples, on the audio thread, a tenth of a second or less at a time.</summary>
	Action<short[]>? OnSamples { get; set; }

	/// <summary>The microphone stopped working while listening (unplugged, taken by another app): on any thread, with a message the user can read.</summary>
	Action<string>? OnFailure { get; set; }

	/// <summary>
	/// The computer's own voice is taken out of what the microphone hears (as the phones' echo
	/// cancelling). When it is not, Hội thoại sends the room silence while the computer speaks, and reads
	/// the others' words in the room's pauses.
	/// </summary>
	bool CancelsEcho { get; }

	/// <summary>Starts listening; throws <see cref="ConversationAudioException"/> with a message the user can read. Listening already: nothing changes.</summary>
	void Start(bool echoCancelling);

	/// <summary>Đọc to switched while listening: the microphone with echo cancelling or without it.</summary>
	void SetEchoCancelling(bool on);

	void Stop();

	/// <summary>Runs `block` on the audio thread, after the sound already taken.</summary>
	void OnAudioThread(Action block);

	/// <summary>
	/// Plays 24 kHz mono PCM16 after what is already playing, without a gap. `done` (on any thread) once
	/// it has been heard, or dropped by <see cref="StopPlayback"/>.
	/// </summary>
	void Play(byte[] pcm, Action done);

	/// <summary>Seconds of sound queued to play and not yet heard (as made, before <see cref="SetRate"/>).</summary>
	double Backlog { get; }

	/// <summary>How fast what is played is read: 1 as made, up to 1.35 while catching up. The pitch stays.</summary>
	void SetRate(float rate);

	void StopPlayback();

	/// <summary>Plays with the microphone off (Đọc lại after listening stopped); `done` on any thread.</summary>
	void PlayAlone(byte[] pcm, Action done);

	void StopAlone();
}

/// <summary>A local audio error with a message safe to show in the conversation window.</summary>
public sealed class ConversationAudioException(string message, Exception? cause = null) : InvalidOperationException(message, cause);
