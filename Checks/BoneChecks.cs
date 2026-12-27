using System.Collections.Concurrent;
using System.Numerics;
using IdlePocket;
using static Test;

// The game's own animations are healthy. Broken on purpose, each one is noticed and repaired.
internal static class BoneChecks
{
    internal static void Run(Test t)
    {
        var body = new Body(t.Find);
        var files = Races.SelectMany(t.Slots).SelectMany(s => new[] { s.Loop, s.Intro }).OfType<string>().Distinct().Select(p => (Path: p, Bytes: t.Find(p))).Where(f => f.Bytes != null).ToArray();
        int healthy = 0, broken = 0, exact = 0;
        float most = 0;
        var gate = new object();
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 4 }, (file, _, n) =>
        {
            int race = Slots.RaceOf(file.Path);
            var pap = new Pap(file.Bytes!);
            var motion = new Motion(pap.Motion);
            var check = body.Check(motion, pap.Main, race);
            Check(check != null && check.Made == race && check.Faults.All(f => f.Off < 2), "a healthy body: " + file.Path);
            float off = check!.Faults.Select(f => f.Off).DefaultIfEmpty(0).Max();
            var random = new Random((int)n);
            var picked = Body.Joints.Where(j => j.Key is not ("waist" or "head" or "fingers") && random.Next(6) == 0).Take(3).ToArray();
            if (picked.Length > 0)
            {
                // Longer or shorter by 5 to 15 cm, which is stored in the axis that every animation has.
                var wrong = check.Rest.ToDictionary();
                float by = (5 + 10 * random.NextSingle()) / 100 * (random.Next(2) == 0 ? 1 : -1);
                foreach (int bone in picked.SelectMany(j => j.Bones)) wrong[bone] += new Vector3(by, 0, 0);
                var keys = picked.Select(j => j.Key).ToHashSet();
                var bad = new Motion(Body.Mend(motion, pap.Main, wrong, keys));
                var found = body.Check(bad, pap.Main, race)!;
                Check(found.Made == race && found.Faults.Where(f => f.Off >= Body.Broken).Select(f => f.Joint.Key).ToHashSet().SetEquals(keys) && found.Faults.Where(f => keys.Contains(f.Joint.Key)).All(f => f.Fixable && Math.Abs(f.Off - Math.Abs(by) * 100) < 1),
                    $"broken {string.Join(", ", keys)} by {by * 100:0.0} cm in {file.Path}: found {string.Join(", ", found.Faults.Select(f => f.Label))}");
                var good = Body.Mend(bad, pap.Main, found.Rest, keys);
                Check(good.Length == motion.Data.Length && !Body.Faults(new(good), pap.Main, found.Rest).Any(f => keys.Contains(f.Joint.Key)), "repaired: " + file.Path);
                // A healthy file only differs from the repaired one by rounding.
                bool same = good.AsSpan().SequenceEqual(motion.Data);
                lock (gate) { broken++; if (same) exact++; }
            }
            lock (gate) { healthy++; most = Math.Max(most, off); }
        });
        Check(broken > 500 && healthy > 3000, "enough animations");
        Fails(() => Body.Mend(new(new Pap(files.First(f => f.Path.Contains("dance")).Bytes!).Motion), 9, [], new HashSet<string> { "waist" }), "an animation that is not there");
        Console.WriteLine($"Bones: {healthy} game animations are healthy (at most {most:0.0} cm off). {broken} broken on purpose, all noticed and repaired, {exact} of them to the exact same bytes.");
    }
}
