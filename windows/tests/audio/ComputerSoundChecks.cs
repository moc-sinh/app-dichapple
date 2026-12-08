using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using TransLinguaWindows;
using TransLinguaWindows.Conversation;

/// <summary>
/// The computer's own sound (WASAPI loopback). The checks that run everywhere need no sound device; the
/// real ones (`--tone`, `--hear-computer`) play a tone too quiet to notice and look for it in what is heard.
/// </summary>
static class ComputerSoundChecks
{
    /// <summary>What must hold on any machine, with or without a speaker.</summary>
    public static void Run(Action<bool, string> check)
    {
        // Nothing plays: silence at the clock's pace, a moment behind it.
        var clock = new SilenceClock(24_000, slack: 0.15);
        int given = 0;
        for (int ms = 20; ms <= 1_000; ms += 20) given += clock.Owed(TimeSpan.FromMilliseconds(ms), 0);
        check(given == 24_000 - 3_600, $"nothing plays: a second of the clock gives its silence, less the moment kept back ({given} samples)");

        // Sound comes in: none is added, however the clock stands.
        clock = new SilenceClock(24_000, slack: 0.15);
        int added = 0;
        for (int ms = 20; ms <= 1_000; ms += 20) added += clock.Owed(TimeSpan.FromMilliseconds(ms), 470);
        check(added == 0, "sound comes in (a little slower than the clock): no silence is put into it");

        // It stops: silence takes over after the moment kept back, and the two together keep the clock's pace.
        int total = 50 * 470;
        for (int ms = 1_020; ms <= 2_000; ms += 20)
        {
            int owed = clock.Owed(TimeSpan.FromMilliseconds(ms), 0);
            total += owed;
        }
        check(total == 48_000 - 3_600, $"the sound stops: silence goes on from there at the clock's pace ({total} samples in two seconds)");

        // The computer slept an hour: a second of silence at most, then on from now.
        int afterSleep = clock.Owed(TimeSpan.FromHours(1), 0);
        int next = clock.Owed(TimeSpan.FromHours(1) + TimeSpan.FromMilliseconds(20), 0);
        check(afterSleep == 24_000 && next == 480, $"the clock jumped an hour: a second of silence, not an hour of it ({afterSleep}, then {next})");

        // Opening either works or says why in words the user can read; then closing leaves nothing behind.
        int heard = 0;
        string? failure = null;
        var sound = new ComputerSound(samples => Interlocked.Add(ref heard, samples.Length), (_, message) => failure = message);
        bool opened = false;
        string? refusal = null;
        try
        {
            sound.Open();
            opened = true;
        }
        catch (ConversationAudioException error)
        {
            refusal = error.Message;
        }
        if (opened)
        {
            Thread.Sleep(1_000);
            sound.Stop();
            int got = Volatile.Read(ref heard);
            check(failure == null && got is > 24_000 * 6 / 10 and < 24_000 * 14 / 10,
                $"the computer's sound, open for a second: about a second of sound or silence ({got} samples, MSTrans's own voice {(sound.LeavesOwnVoiceOut ? "left out" : "in it")})");
            int after = Volatile.Read(ref heard);
            Thread.Sleep(200);
            check(Volatile.Read(ref heard) == after, "closed: nothing more is heard");
        }
        else
        {
            check(refusal is { Length: > 20 } && refusal.Contains("máy tính", StringComparison.Ordinal),
                "no sound device here: opening the computer's sound says so in words (" + refusal + ")");
        }

        // The whole of it through the audio a meeting uses: the others from the computer, the user's turn apart.
        using var audio = new WindowsConversationAudio();
        long samples = 0;
        audio.OnSamples = block => Interlocked.Add(ref samples, block.Length);
        audio.SetSource(ConversationSource.Computer);
        bool started = false;
        try
        {
            audio.Start(false);
            started = true;
        }
        catch (ConversationAudioException)
        {
        }
        if (started)
        {
            Thread.Sleep(600);
            audio.SetTalking(true);
            Thread.Sleep(300);
            audio.SetTalking(false, 100);
            Thread.Sleep(400);
            audio.Stop();
            long got = Interlocked.Read(ref samples);
            // 1.3 s of the clock, plus at most 0.3 s of the microphone's last moments before the turn.
            check(got is > 24_000 * 8 / 10 and < 24_000 * 20 / 10,
                $"a meeting on the computer's sound with one turn of the user's: sound all the way ({got} samples in 1.3 s, " +
                (audio.TalkProblem == null ? "microphone open for turns" : "no microphone: " + audio.TalkProblem) + ")");
            check(audio.CancelsEcho == audio.LeavesOwnVoiceOut, "MSTrans's voice left out of the computer's sound counts as echo cancelled");
            audio.SetSource(ConversationSource.Microphone);
            check(!audio.CancelsEcho && audio.TalkProblem == null, "back to the microphone: nothing of the computer's sound is assumed");
        }
        else
        {
            check(!audio.CancelsEcho, "no sound device here: the computer's sound did not start, nothing is assumed of it");
        }
    }

    /// <summary>`--tone hz seconds [dbfs]`: plays a quiet tone through MSTrans's own speaker path.</summary>
    public static int Tone(string[] args)
    {
        double hz = args.Length > 1 ? double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : OthersTone;
        double seconds = args.Length > 2 ? double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : 6;
        double dbfs = args.Length > 3 ? double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture) : -60;
        using var audio = new WindowsConversationAudio();
        var done = new ManualResetEventSlim();
        audio.Play(Pcm.Data(Sine(hz, seconds, dbfs)), done.Set);
        bool played = done.Wait(TimeSpan.FromSeconds(seconds + 5));
        Console.WriteLine($"tone {hz:0} Hz {dbfs:0} dBFS {seconds:0.0} s: {(played ? "played" : "not played")}");
        return played ? 0 : 1;
    }

    /// <summary>
    /// `--hear-computer [seconds] [--whole]`: what the computer plays, for a few seconds, with this process
    /// playing a quiet 8900 Hz tone of its own meanwhile. Tells how much sound came, and how loud 7300 Hz
    /// (another process's `--tone`) and 8900 Hz (this one's) are in it.
    /// </summary>
    public static int Hear(string[] args)
    {
        double seconds = 4;
        bool whole = false;
        bool quiet = false;
        string? save = null;
        foreach (string arg in args[1..])
        {
            if (arg == "--whole") whole = true;
            else if (arg == "--quiet") quiet = true;
            else if (arg.StartsWith("--save=", StringComparison.Ordinal)) save = arg["--save=".Length..];
            else seconds = double.Parse(arg, System.Globalization.CultureInfo.InvariantCulture);
        }
        var heard = new List<short>();
        string? failure = null;
        var sound = new ComputerSound(samples => { lock (heard) heard.AddRange(samples); }, (_, message) => failure = message, wholeMixOnly: whole);
        var clock = Stopwatch.StartNew();
        try
        {
            sound.Open();
        }
        catch (ConversationAudioException error)
        {
            Console.WriteLine("NOT OPENED: " + error.Message);
            return 2;
        }
        Console.WriteLine($"opened in {clock.ElapsedMilliseconds} ms | MSTrans's own voice: {(sound.LeavesOwnVoiceOut ? "left out" : "in the mix")}");
        using var own = new WindowsConversationAudio();
        if (!quiet) own.Play(Pcm.Data(Sine(OwnTone, seconds, -60)), () => { });
        clock.Restart();
        Thread.Sleep(TimeSpan.FromSeconds(seconds));
        sound.Stop();
        double took = clock.Elapsed.TotalSeconds;
        short[] all;
        lock (heard) all = heard.ToArray();
        if (save != null) System.IO.File.WriteAllBytes(save, Pcm.Wav(all));
        Console.WriteLine($"heard {all.Length} samples in {took:0.00} s ({all.Length / (double)Pcm.Rate:0.00} s of sound){(failure == null ? "" : " · FAILED: " + failure)}");
        // The middle of it: the tones are steady there.
        int from = Math.Min(all.Length, Pcm.Rate / 2);
        int to = Math.Max(from, all.Length - Pcm.Rate / 2);
        Console.WriteLine($"level {Pcm.Dbfs(all, from, to):0.0} dBFS overall");
        double others = Level(all, from, to, OthersTone);
        double own8 = Level(all, from, to, OwnTone);
        // What is there anyway around the two tones (whatever the computer is playing): the loudest of a few frequencies nobody plays.
        double floor = -120;
        foreach (double hz in new[] { 6_900.0, 7_700.0, 8_100.0, 8_500.0, 9_300.0 }) floor = Math.Max(floor, Level(all, from, to, hz));
        Console.WriteLine($"  another process's tone ({OthersTone:0} Hz): {others:0.0} dBFS");
        Console.WriteLine($"  this process's tone ({OwnTone:0} Hz): {own8:0.0} dBFS");
        Console.WriteLine($"  nobody's (the loudest of five frequencies between them): {floor:0.0} dBFS");
        Console.WriteLine($"  => another process is {(others > floor + 10 ? "HEARD" : "not heard")}, this process is {(own8 > floor + 10 ? "HEARD" : "not heard")}");
        return 0;
    }

    /// <summary>High, where speech and most music leave room, and far too quiet to notice at -60 dBFS.</summary>
    private const double OthersTone = 7_300;
    private const double OwnTone = 8_900;

    public static short[] Sine(double hz, double seconds, double dbfs)
    {
        var samples = new short[(int)(seconds * Pcm.Rate)];
        double amplitude = short.MaxValue * Math.Pow(10, dbfs / 20);
        for (int i = 0; i < samples.Length; i++) samples[i] = (short)Math.Round(amplitude * Math.Sin(2 * Math.PI * hz * i / Pcm.Rate));
        return samples;
    }

    /// <summary>How loud one frequency is in the samples (Goertzel), as the dBFS of a sine that loud.</summary>
    public static double Level(short[] samples, int from, int to, double hz)
    {
        int count = to - from;
        if (count <= 0) return -120;
        double w = 2 * Math.PI * hz / Pcm.Rate;
        double coefficient = 2 * Math.Cos(w);
        double s1 = 0, s2 = 0;
        for (int i = from; i < to; i++)
        {
            double s = samples[i] + coefficient * s1 - s2;
            s2 = s1;
            s1 = s;
        }
        double power = s1 * s1 + s2 * s2 - coefficient * s1 * s2;
        double amplitude = 2 * Math.Sqrt(Math.Max(power, 0)) / count;
        return amplitude <= 0 ? -120 : Math.Max(-120, 20 * Math.Log10(amplitude / short.MaxValue));
    }
}
