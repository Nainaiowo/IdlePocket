using IdlePocket;
using static Test;

// Random edits must always leave a playable track that shows the right face at the right time.
internal static class TrackChecks
{
    const string Origin = "0123456789ab";
    static readonly Random random = new(20261225);

    static FaceTrack Shuffle(int length, int edits, string source = "")
    {
        var track = new FaceTrack(length, source == "", random.Next(4) == 0 ? "" : Keys[random.Next(Keys.Length)], [], source);
        for (int i = 0; i < edits; i++)
        {
            int n = track.Blocks.Length, at = n == 0 ? 0 : random.Next(n), by = random.Next(-length, length);
            track = random.Next(6) switch
            {
                0 or 1 => track.Add(Keys[random.Next(Keys.Length)], random.Next(length), random.Next(1, 90)) ?? track,
                2 when n > 0 => track.Move(at, by),
                3 when n > 0 => track.Resize(at, random.Next(2) == 0, by),
                4 when n > 0 => track.Wear(at, Keys[random.Next(Keys.Length)]),
                5 when n > 3 => track.Remove(at),
                _ => track
            };
            Check(track.Valid || track.Base == "" && track.Blocks.Length == 0, "an edit keeps the track valid");
            Check(!track.Once || track.Blocks.All(b => b.Start + b.Length <= track.Length), "nothing crosses the end of an intro");
        }
        return track.Valid ? track : track with { Base = "smile" };
    }

    static void Plays(FaceTrack track, bool endless)
    {
        var lanes = track.Cues(endless);
        int loops = track.Loops(endless), span = loops * track.Length;
        foreach (var lane in lanes)
            for (int i = 0; i + 1 < lane.Length; i++) Check(lane[i].Length > 0 && lane[i].Start + lane[i].Length <= lane[i + 1].Start, "no overlap within a lane");
        var shown = new string[span];
        Array.Fill(shown, "");
        foreach (var cue in lanes.SelectMany(l => l).OrderBy(c => c.Start))
        {
            Check(cue.Start >= 0 && (cue.Length == -1 || cue.Start + cue.Length <= span), "inside the timeline");
            for (int i = cue.Start; i < (cue.Length < 0 ? span : cue.Start + cue.Length); i++) shown[i] = cue.Face;
        }
        for (int i = 0; i < span; i++)
        {
            string want = track.FaceAt(i);
            // The base may begin its fade during the last ten frames of a face, or of the last loop it takes over from.
            if (shown[i] != want) Check(shown[i] == track.Base && Enumerable.Range(1, 10).Any(k => track.FaceAt(i + k) == track.Base || endless && i + k >= span), "right face at every frame");
        }
        if (track.Once && track.FaceAt(track.Length - 1) is var final && final != "")
            Check(lanes.SelectMany(l => l).Where(c => c.Length == -1).Select(c => c.Face).SequenceEqual([final]), "last face of an intro stays");
        if (!track.Once && endless && track.Base != "" && track.Blocks.Length > 0 && track.Blocks[0].Length < track.Length)
            Check(lanes.SelectMany(l => l).Count(c => c.Length == -1 && c.Face == track.Base) == 1, "base stays after the last loop");
        Check(FaceTrack.Parse(track.Recipe) is { } copy && copy.Recipe == track.Recipe, "recipe");
    }

    internal static void Run(Test t)
    {
        for (int i = 0; i < 3000; i++)
        {
            var track = Shuffle(random.Next(FaceTrack.MinLength, 700), random.Next(1, 25));
            Plays(track, false);
            if (i % 10 == 0) Plays(track, true);
            Plays(Shuffle(random.Next(FaceTrack.MinLength, 700), random.Next(1, 25), Origin), i % 2 == 0);
        }
        var once = new FaceTrack(240, false, "smile", [new("wink", 200, 40)], Origin);
        Check(once.Move(0, 30).Blocks[0].Start == 200 && once.Move(0, -500).Blocks[0].Start == 0 && once.Resize(0, false, 9).Blocks[0].Length == 40, "stops at the end of an intro");
        Check(once.Add("bow", 0)!.Blocks[1] is { Start: 0, Length: 30 } && once.Add("bow", 190)!.Blocks[1] is { Start: 190, Length: 10 }, "free space in an intro");
        Check(FaceTrack.FromCues([new("smile", 9, 230), new("wink", 0, 14), new("wink", 234, 6)], 240, Origin) is { Base: "smile", Once: true, Blocks: [{ Start: 0, Length: 9 }, { Start: 234, Length: 6 }] }, "authored intro faces");
        var seam = new FaceTrack(240, true, "smile", [new("wink", 234, 20)]);
        Check(seam.FaceAt(236) == "wink" && seam.FaceAt(10) == "wink" && seam.FaceAt(14) == "smile", "face across the loop point");
        Check(seam.Cues(false).SelectMany(c => c).Count(c => c.Face == "wink") == 2, "split at the loop point");
        Check(seam.Add("bow", 5) == null && seam.Resize(200) == null && seam.Resize(300) != null, "occupied space");
        Check(FaceTrack.FromCues([new("smile", 9, 230), new("wink", 0, 14), new("wink", 234, 6)], 240) is { Base: "smile", Blocks: [{ Face: "wink", Start: 234, Length: 15 }] }, "authored faces");
        foreach (var bad in new[] { "", "IPT1|", "IPT1|240|1|smile|wink,0", "IPT1|240|1|smile|wink,0,30;bow,20,30", "IPT1|240|1|../x|", "IPT1|9|1|smile|", "IPT1|240|0|smile||", "IPT1|240|0|smile||../x",
            "IPT1|240|0|smile|wink,234,20|" + Origin, "IPT1|240|0|smile|wink,0,30;bow,20,30|" + Origin, $"IPT1|240|0|smile||{Origin}|on", $"IPT1|240|0|smile||{Origin}|off|", "IPT1|240|1|smile|||off" })
            Check(FaceTrack.Parse(bad) == null, "bad recipe");

        int loops = 0, intros = 0;
        foreach (var slot in t.Slots(801))
        {
            var pap = new Pap(t.File(slot.Loop));
            try { _ = pap.Timeline; } catch (InvalidDataException) { continue; }
            if (pap.Timing() is not { } timing) continue;
            Check(timing.Original.Valid && timing.Original.Length == timing.Frames && pap.Timeline.Saved() == null, "authored track of " + slot.Name);
            for (int i = 0; i < 6; i++)
            {
                var track = i == 0 ? timing.Original : Shuffle(timing.Frames, 12);
                var next = new Pap(pap.WithTimeline(pap.Timeline.Wear(track)).Save());
                Check(next.Timeline.Saved()?.Recipe == track.Recipe && next.Timing()?.Frames == timing.Frames, "reopens as saved");
                // Editing a saved file again starts from clean cues.
                var again = new Pap(next.WithTimeline(next.Timeline.Wear(seam with { Length = Math.Max(260, timing.Frames) })).Save());
                Check(again.Timeline.Saved()?.Blocks.Single().Face == "wink", "replaces earlier faces");
                loops++;
            }
            if (!slot.PlaysIntro || slot.Intro == null || t.Find(slot.Intro) is not { } entry) continue;
            var start = new Pap(entry);
            if (start.Timing(Origin) is not { } length) continue;
            for (int i = 0; i < 6; i++)
            {
                var track = i == 0 ? length.Original : Shuffle(length.Frames, 12, Origin);
                var next = new Pap(start.WithTimeline(start.Timeline.Wear(track)).Save());
                Check(next.Timeline.Saved() is { Once: true } copy && copy.Recipe == track.Recipe, "intro reopens as saved");
                // Skipping leaves only the motion, with every length at zero.
                var off = new Pap(start.WithTimeline(start.Timeline.Wear(track with { Off = true })).Save());
                Check(off.Timeline.Skipped && !start.Timeline.Skipped && !next.Timeline.Skipped, "skipped intro");
                Check(Timeline.Entries(off.Tracks[off.Main].Data).Select(e => e.Code).SequenceEqual(["TMDH", "TMAL", "TMAC", "TMTR", "C009"]), "nothing else plays");
                Check(off.Timeline.Saved() is { Off: true } kept && (kept with { Off = false }).Recipe == track.Recipe, "a skipped intro keeps its faces");
                intros++;
            }
        }

        var clock = new PlayClock();
        double now = 0;
        void Play(string name, double seconds, float rate, float restart)
        {
            float at = 0;
            for (double end = now + seconds; now < end; now += 1 / 60.0) { clock.Tick(name, at, now); at += rate / 60; if (at >= restart) at -= restart; }
        }
        Play("a", 20, 30, 240);
        Check(clock.Restart is >= 238 and <= 240, "restart in frames");
        Play("b", 20, 1, 8);
        Check(clock.Restart is >= 238 and <= 240 && clock.Frame is >= 0 and <= 240, "restart in seconds");
        Play("c", 20, 30, 1e6f);
        Check(clock.Restart == null && clock.Frame > 590, "endless dance");
        Play("d", 3, 30, 1e6f); Play("d", 5, 30, 1e6f); Play("d", 1, 30, 1e6f);
        Check(clock.Restart == null, "starting the emote again is not a loop");
        Console.WriteLine($"Tracks: 6000 random tracks, {loops} written into loops and {intros} into intros, and the clock.");
    }
}
