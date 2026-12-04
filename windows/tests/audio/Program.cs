using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using TransLinguaWindows;

// Contracts that can be checked in CI without a microphone, speakers, account or API call.
using var audio = new WindowsConversationAudio();
using var canceled = new CancellationTokenSource();
canceled.Cancel();
await Expect<OperationCanceledException>(() => audio.PlayAsync(new byte[2], canceled.Token));
await Expect<OperationCanceledException>(() => audio.SpeakAsync("Kiểm thử", "vi", canceled.Token));
await Expect<ArgumentException>(() => audio.PlayAsync(new byte[1], CancellationToken.None));
audio.StopCapture();
audio.StopPlayback();
await audio.PlayAsync(Array.Empty<byte>(), CancellationToken.None);
await audio.SpeakAsync("", "vi", CancellationToken.None);
await CheckQueue(audio);
audio.Dispose();
audio.Dispose();
await Expect<ObjectDisposedException>(() => audio.PlayAsync(new byte[2], CancellationToken.None));
Console.WriteLine("Windows conversation audio contracts passed (no devices opened).");

WindowChecks.Run();
Console.WriteLine("Windows conversation WPF and credential contracts passed (fake services, no devices opened).");

static async Task CheckQueue(WindowsConversationAudio audio)
{
    // Use the two playback entry points' shared scheduling path with fake work instead of speakers.
    MethodInfo queue = typeof(WindowsConversationAudio).GetMethod("PlaySeriallyAsync", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new Exception("The shared playback scheduling path is missing.");
    Task Enqueue(Action<CancellationToken> operation) => (Task)queue.Invoke(audio, new object[] { operation, CancellationToken.None })!;
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    Task playing = Enqueue(cancel =>
    {
        started.SetResult();
        cancel.WaitHandle.WaitOne(3000);
        cancel.ThrowIfCancellationRequested();
    });
    await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
    Task waiting = Enqueue(_ => throw new InvalidOperationException("Canceled queued audio should never reach the speaker."));
    audio.StopPlayback();
    await Expect<OperationCanceledException>(() => playing.WaitAsync(TimeSpan.FromSeconds(3)));
    await Expect<OperationCanceledException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(3)));
    await audio.PlayAsync(Array.Empty<byte>(), CancellationToken.None);
}

static async Task Expect<T>(Func<Task> action) where T : Exception
{
    try
    {
        await action();
    }
    catch (T)
    {
        return;
    }
    throw new Exception($"Expected {typeof(T).Name}.");
}
