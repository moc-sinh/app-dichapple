using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using TransLinguaWindows;
using TransLinguaWindows.Conversation;

// Real sound, asked for by hand: a quiet tone played, or the computer's own sound heard for a few seconds.
if (args.Length > 0 && args[0] == "--tone") return ComputerSoundChecks.Tone(args);
if (args.Length > 0 && args[0] == "--hear-computer") return ComputerSoundChecks.Hear(args);

// Windows' sound for Hội thoại: only silence is played (inaudible), and the microphone is opened only
// beside the computer's own sound (a second of it, kept nowhere), so the checks pass with or without a
// speaker or a microphone.
int failed = 0;
void Check(bool ok, string name)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failed++;
}

static bool Within(Func<bool> condition, int milliseconds)
{
    var clock = Stopwatch.StartNew();
    while (!condition() && clock.ElapsedMilliseconds < milliseconds) Thread.Sleep(10);
    return condition();
}

using (var audio = new WindowsConversationAudio())
{
    Check(!audio.CancelsEcho, "no echo cancelling: the room is muted while the computer speaks");

    var order = new List<int>();
    int caller = Environment.CurrentManagedThreadId;
    int? worker = null;
    var all = new ManualResetEventSlim();
    for (int i = 0; i < 5; i++)
    {
        int n = i;
        audio.OnAudioThread(() =>
        {
            lock (order) order.Add(n);
            worker ??= Environment.CurrentManagedThreadId;
            if (n == 4) all.Set();
        });
    }
    Check(all.Wait(2000) && string.Join(",", order) == "0,1,2,3,4" && worker != caller, "work for the audio thread runs in order, off the caller's thread");

    var heard = new ManualResetEventSlim();
    audio.Play(new byte[Pcm.Rate / 2 * 2], heard.Set);
    Check(heard.Wait(4000), "half a second of silence is heard (or let go of without a speaker)");
    Check(Within(() => audio.Backlog < 0.01, 1000), $"nothing left to hear: {audio.Backlog:0.00} s");

    var dropped = new ManualResetEventSlim();
    audio.Play(new byte[Pcm.Rate * 2 * 10], dropped.Set);
    Thread.Sleep(150);
    audio.StopPlayback();
    Check(audio.Backlog < 0.01, $"stopped: nothing counted as waiting ({audio.Backlog:0.00} s)");
    Check(dropped.Wait(1500), "stopped: ten seconds of sound are let go of at once");

    var afterStop = new ManualResetEventSlim();
    audio.Play(new byte[4_800], afterStop.Set);
    Check(afterStop.Wait(3000), "sound given right after a stop is still played");

    audio.SetRate(5f);
    audio.SetRate(float.NaN);
    audio.SetRate(1.35f);
    var faster = new ManualResetEventSlim();
    var odd = new ManualResetEventSlim();
    audio.Play(new byte[Pcm.Rate], faster.Set);
    audio.Play(new byte[3], odd.Set);
    audio.Play(Array.Empty<byte>(), () => { });
    Check(faster.Wait(3000) && odd.Wait(3000), "faster, an odd byte, nothing at all: each is heard and told");
    audio.SetRate(1f);

    var alone = new ManualResetEventSlim();
    audio.PlayAlone(new byte[Pcm.Rate * 2 * 5], alone.Set);
    Thread.Sleep(100);
    audio.StopAlone();
    Check(alone.Wait(1500), "Đọc lại stopped: told at once");

    audio.Stop();
    audio.SetEchoCancelling(true);
    audio.Dispose();
    var late = new ManualResetEventSlim();
    audio.Play(new byte[960], late.Set);
    Check(late.Wait(1000), "after closing, sound given is told as done (never left waiting)");
    bool refused = false;
    try { audio.Start(false); }
    catch (ObjectDisposedException) { refused = true; }
    catch (ConversationAudioException) { refused = true; }
    Check(refused, "after closing, the microphone is not opened");
    audio.Dispose();
}

ComputerSoundChecks.Run(Check);

try
{
    WindowChecks.Run();
    Check(true, "the Hội thoại tab: Space, Tôi nói, other tabs, Escape, hiding, closing while the microphone opens, access lost (fake services)");
}
catch (Exception error)
{
    Check(false, "the Hội thoại tab: " + error.Message);
}

Console.WriteLine($"{(failed == 0 ? "all" : failed + " failed")}");
return failed == 0 ? 0 : 1;
