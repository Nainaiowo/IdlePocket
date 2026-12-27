using IdlePocket;
using static Test;

// The game's own animations, changed and read back.
internal static class FileChecks
{
    internal static void Run(Test t)
    {
        var slots = t.Slots(801);
        Check(slots.Count(s => s.Kind == Kind.Standing) == 7 && slots.Count(s => s.Kind == Kind.Chair) == 5
            && slots.Count(s => s.Kind == Kind.Ground) == 4 && slots.Count(s => s.Kind == Kind.Sleep) == 3, "every pose is found");
        Check(slots.Select(s => s.Loop).Distinct().Count() == slots.Length, "one entry per animation");
        var song = slots.Single(s => s.Name == "Songbird");
        Check(song is { Kind: Kind.Dance, PlaysIntro: true, Loops: true } && song.Loop.Contains("c0801"), "Songbird");
        var step = slots.Single(s => s.Name == "Step Dance");
        Check(step.Loop.Contains("c0101") && step.PlaysIntro && step.Command == "/stepdance", "Step Dance borrows the shared file");
        Check(slots.Single(s => s.Name == "Bee's Knees") is { PlaysIntro: false } bee && bee.Plays(7392), "Bee's Knees never plays an intro");
        Check(slots.Any(s => s is { Kind: Kind.Emote, Loops: false }), "emotes that play once");
        foreach (int race in Races)
        {
            var own = t.Slots(race);
            Check(own.Count(s => s.IsPose) == 19 && own.All(s => t.Exists(s.Loop)), "poses and files for " + race);
            // The game's own data must agree on which animations have an intro.
            foreach (var s in own.Where(s => s.Intro != null && !s.IsPose))
                Check(s.PlaysIntro == Races.Any(r => t.Exists(Slots.Route(r, s.Intro![44..^4]))), $"intro of {s.Name}");
        }

        int files = 0, changed = 0;
        var problems = new List<string>();
        foreach (var path in Races.SelectMany(t.Slots).SelectMany(s => new[] { s.Loop, s.Intro }).OfType<string>().Distinct())
        {
            if (t.Find(path) is not { } raw) continue;
            var pap = new Pap(raw);
            Check(new Pap(pap.Save()).Save().AsSpan().SequenceEqual(pap.Save()), "stable copy");
            Timeline original;
            try { original = pap.Timeline; }
            catch (InvalidDataException) { problems.Add(Path.GetFileNameWithoutExtension(path)); continue; }
            files++;
            // Every face on the player's own race, one on all others.
            foreach (var key in path.Contains("c0801") || path.Contains("c0101/") && step.Loop == path ? Keys : [Keys[files % Keys.Length]])
            {
                var next = new Pap(pap.WithTimeline(original.Wear(new(60, false, key, []))).Save());
                Check(next.Timeline.Cues.SequenceEqual([new FaceCue(key, 0, -1)]), "one face");
                Check(next.Motion.AsSpan().SequenceEqual(pap.Motion) && next.Tracks.Length == pap.Tracks.Length && next.Main == pap.Main, "motion");
                for (int i = 0; i < pap.Tracks.Length; i++)
                {
                    var (old, now) = (pap.Tracks[i], next.Tracks[i]);
                    Check(old.Header.AsSpan().SequenceEqual(now.Header) && (i == pap.Main || old.Data.AsSpan().SequenceEqual(now.Data)), "other animations");
                    int at = Timeline.Entries(old.Data).First(x => x.Code.StartsWith('C')).At;
                    Check(now.Data.AsSpan().IndexOf(old.Data.AsSpan(at)) >= 0, "events and their data");
                }
                changed++;
            }
        }
        Check(problems.Distinct().Count() < 6, "readable animations: " + string.Join(", ", problems.Distinct()));
        Console.WriteLine($"Files: {files} game animations, {changed} face changes. Left alone: {(problems.Count == 0 ? "none" : string.Join(", ", problems.Distinct()))}.");
    }
}
