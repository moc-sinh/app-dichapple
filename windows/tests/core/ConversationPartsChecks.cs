using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using TransLinguaWindows.Conversation;

static class ConversationPartsChecks
{
    public static void Run(Action<bool,string> check)
    {
        short[] samples = { short.MinValue, -1, 0, 1, short.MaxValue };
        check(Pcm.Samples(Pcm.Data(samples)).SequenceEqual(samples), "conversation PCM: signed little-endian extremes round trip");
        check(Pcm.BodyOfWav(Pcm.Wav(samples)).SequenceEqual(Pcm.Data(samples)), "conversation WAV: header stripped without changing samples");
        byte[] streamingWav = Pcm.Wav(new byte[] { 1, 2, 3, 4 });
        BitConverter.GetBytes(int.MaxValue).CopyTo(streamingWav, 40);
        bool safeWav = false;
        try { safeWav = Pcm.BodyOfWav(streamingWav).SequenceEqual(new byte[] { 1, 2, 3, 4 }); } catch { }
        check(safeWav, "conversation WAV: oversized streaming length cannot overflow");
        check(Pcm.Dbfs(new short[100]) == -100 && Math.Abs(Pcm.Seconds(48000) - 1) < .001, "conversation PCM: silence level and 24 kHz duration");
        var segmenter = new SpeechSegmenter(.4);
        var utterances = new List<SpeechSegmenter.Utterance>();
        for (int i = 0; i < 30; i++) utterances.AddRange(segmenter.Push(new short[480]));
        check(utterances.Count == 0 && segmenter.Flush() == null, "conversation segmenter: silence creates no paid request");
        for (int i = 0; i < 35; i++) utterances.AddRange(segmenter.Push(Enumerable.Repeat((short)4000, 480).ToArray()));
        for (int i = 0; i < 30; i++) utterances.AddRange(segmenter.Push(new short[480]));
        check(utterances.Count == 1 && utterances[0].Duration >= .5 && segmenter.Flush() == null, "conversation segmenter: one sentence ends once after a pause");
        var cold = new SpeechSegmenter(.4);
        var firstSentence = new List<SpeechSegmenter.Utterance>();
        for (int i = 0; i < 35; i++) firstSentence.AddRange(cold.Push(Enumerable.Repeat((short)4000, 480).ToArray()));
        for (int i = 0; i < 30; i++) firstSentence.AddRange(cold.Push(new short[480]));
        check(firstSentence.Count == 1, "conversation segmenter: immediate speech is not mistaken for ambient noise");
        var fan = new SpeechSegmenter(.4, 10);
        var noiseCuts = new List<SpeechSegmenter.Utterance>();
        for (int i = 0; i < 650; i++) noiseCuts.AddRange(fan.Push(Enumerable.Repeat((short)150, 480).ToArray()));
        check(noiseCuts.Count == 0 && !fan.Speaking && fan.Flush() == null, "conversation segmenter: stationary fan cannot cause endless paid speech uploads");
        var voice = new SpeechSegmenter(.4, 10);
        var voiceCuts = new List<SpeechSegmenter.Utterance>();
        for (int i = 0; i < 200; i++) voiceCuts.AddRange(voice.Push(Enumerable.Repeat((short)(i % 8 < 4 ? 2500 : 4000), 480).ToArray()));
        for (int i = 0; i < 30; i++) voiceCuts.AddRange(voice.Push(new short[480]));
        check(voiceCuts.Count == 1 && voiceCuts[0].Duration >= 3.8, "conversation segmenter: changing speech energy is retained through a long sentence");
        segmenter.Mute();
        for (int i = 0; i < 40; i++) utterances.AddRange(segmenter.Push(Enumerable.Repeat((short)4000, 480).ToArray()));
        check(utterances.Count == 1 && segmenter.Flush() == null, "conversation segmenter: playback is never transcribed");
        check(TranscriptFilter.IsNoise("Cảm ơn các bạn đã theo dõi", 8) && !TranscriptFilter.IsNoise("Giá FOB là 12,5 đô một ký", 4), "conversation filter: phantom captions rejected, trade sentence retained");
        var echo = new EchoGuard(); echo.Spoke("Giá mười hai đô một ký", 10); echo.Stopped(13);
        check(echo.IsEcho("Giá mười hai đô một ký", 11, 14) && !echo.IsEcho("Giá mười hai đô một ký", 20, 23), "conversation echo: only matching voice within playback window");
        var meeting = new Meeting { Topic = "Đơn hàng thử", Summary = "Gửi báo giá", Cost = new CostMeter(.1) };
        meeting.Lines.Add(new Meeting.Line(meeting.Started, false, "zh", "价格十二美元", "Giá 12 đô", "vi", "2"));
        var roundTrip = Meeting.FromJson(meeting.ToJson());
        check(roundTrip != null && roundTrip.Lines.Count == 1 && roundTrip.Topic == meeting.Topic && roundTrip.Summary == meeting.Summary && roundTrip.Transcript.Contains("Người 2"), "conversation meeting: bilingual text, speaker, topic and summary survive JSON");
        // The names the user gave the room's voices: kept with the meeting, shown in the minutes.
        var named = new Meeting { SpeakerNames = new Dictionary<string, string> { ["2"] = "Anh Vương" } };
        named.Lines.Add(new Meeting.Line(named.Started, false, "zh", "价格十二美元", "Giá 12 đô", "vi", "2"));
        named.Lines.Add(new Meeting.Line(named.Started + 1000, false, "zh", "好的", "Được", "vi", "3"));
        named.Lines.Add(new Meeting.Line(named.Started + 2000, true, "vi", "Vâng", "好", "zh"));
        var namedBack = Meeting.FromJson(JsonNode.Parse(named.ToJson().ToJsonString())!.AsObject());
        check(namedBack?.NameOf("2") == "Anh Vương" && namedBack.NameOf("3") == null && namedBack.NameOf(null) == null
            && namedBack.Who(namedBack.Lines[0]).StartsWith("Anh Vương · ") && namedBack.Who(namedBack.Lines[1]).StartsWith("Người 3 · ") && namedBack.Who(namedBack.Lines[2]) == "Tôi"
            && namedBack.Transcript.Contains("] Anh Vương · ") && namedBack.Transcript.Contains("] Người 3 · ") && namedBack.CopyDeep().NameOf("2") == "Anh Vương",
            "conversation meeting: a voice's name is kept, copied and written in the minutes");
        check(Meeting.CleanName("  Anh <Vương>\n\"Lý\": →&  ") == "Anh VươngLý" && Meeting.CleanName(new string('a', 40)).Length == 24 && Meeting.CleanName(null) == "",
            "conversation meeting: a name is one short line without the characters of GPT's tags");
        var edited = Meeting.FromJson(new JsonObject { ["id"] = "edited", ["started"] = named.Started,
            ["speakerNames"] = new JsonObject { ["2"] = "Chị <Lý>", ["x"] = "ai đó", ["3"] = "  ", ["4"] = 5 } });
        check(edited?.SpeakerNames?.Count == 1 && edited.NameOf("2") == "Chị Lý" && !named.CopyDeep().ToJson().ContainsKey("nothing")
            && !new Meeting().ToJson().ContainsKey("speakerNames"), "conversation meeting: names in an edited file are cleaned, and none are written when there are none");
        string folder = Path.Combine(Path.GetTempPath(), "mstrans-parts-" + Guid.NewGuid().ToString("N"));
        var store = new MeetingStore(Path.Combine(folder, "Meetings"));
        store.Save(meeting); store.Flush();
        check(store.All().Single().Id == meeting.Id, "conversation meeting: atomic save and reload");
        string outside = Path.Combine(folder, "outside.json"); File.WriteAllText(outside, "keep");
        var bad = new Meeting { Id = "../outside" }; bad.Lines.Add(meeting.Lines[0]);
        bool saveRejected = false, deleteRejected = false;
        try { store.Save(bad); store.Flush(); } catch (ArgumentException) { saveRejected = true; }
        try { store.Delete(bad); store.Flush(); } catch (ArgumentException) { deleteRejected = true; }
        check(saveRejected && deleteRejected && File.Exists(outside) && File.ReadAllText(outside) == "keep", "conversation meeting: malformed id cannot overwrite or delete outside its folder");
        check(Meeting.FromJson(new JsonObject { ["id"] = "../outside", ["started"] = meeting.Started }) == null, "conversation meeting: malformed id in saved JSON is ignored");
        store.Delete(meeting); store.Flush();
        check(store.All().Count == 0, "conversation meeting: delete completes in write order");
        string blockedFolder = Path.Combine(folder, "not-a-folder"); File.WriteAllText(blockedFolder, "keep");
        var blockedStore = new MeetingStore(blockedFolder);
        blockedStore.Save(meeting); blockedStore.Flush();
        var errorProperty = typeof(MeetingStore).GetProperty("LastError");
        check(errorProperty?.GetValue(blockedStore) is string error && error.Length > 0, "conversation meeting: failed disk write is reported instead of silently lost");
        var cache = new VoiceCache(8); cache.Put("a", new byte[6]); cache.Put("b", new byte[6]);
        check(cache.Get("a") == null && cache.Get("b")?.Length == 6, "conversation voice cache: memory bound evicts old audio");
    }
}
