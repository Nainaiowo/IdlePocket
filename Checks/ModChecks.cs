using System.Collections.Concurrent;
using System.Diagnostics;
using IdlePocket;
using static Test;

// Reads every installed animation the way the plugin would. Never writes to a mod.
internal static class ModChecks
{
    internal static void Run(Test t, string root, int part, int parts)
    {
        var mods = Directory.GetDirectories(root).Select(d => Path.GetFileName(d)!).ToDictionary(d => d, d => d);
        foreach (int race in part == 1 ? new[] { 801, 1401 } : [801])
        {
            var slots = t.Slots(race);
            var library = new Library();
            var watch = Stopwatch.StartNew();
            var found = library.Scan(root, mods, slots);
            long first = watch.ElapsedMilliseconds;
            watch.Restart();
            library.Scan(root, mods, slots);
            var variants = found.SelectMany(m => m.Variants).ToArray();
            Console.WriteLine($"{Slots.Race(race)}: {found.Length} of {mods.Count} mods, {variants.Length} animations ({string.Join(", ", variants.GroupBy(v => v.Slot.Kind).OrderBy(g => g.Key).Select(g => $"{g.Count()} {Slots.Label(g.Key).ToLowerInvariant()}"))}). First scan {first} ms, next {watch.ElapsedMilliseconds} ms.");
            if (race != 801) continue;
            var problems = new ConcurrentDictionary<string, ConcurrentBag<string>>();
            int books = 0, looks = 0, saves = 0, fits = 0, bones = 0, borrowed = 0;
            var wrong = new ConcurrentDictionary<string, int>();
            var body = new Body(t.Find);
            Parallel.ForEach(variants.DistinctBy(v => v.Mod + "|" + v.Loop + "|" + v.Slot.Loop).Where((_, i) => i % parts == part - 1), new ParallelOptions { MaxDegreeOfParallelism = 4 }, v =>
            {
                void Try(string what, System.Action action)
                {
                    try { action(); }
                    catch (Exception e) when (Pap.IsDamage(e)) { problems.GetOrAdd(what + ": " + e.Message, _ => []).Add(v.Mod + " | " + v.Slot.Title); }
                }
                Try("open", () =>
                {
                    var game = v.Slot is { Intro: { } i, PlaysIntro: true } ? t.Find(i) : null;
                    var book = new LookBook(Path.Combine(root, v.Mod), v.Slot, v.Loop, v.Intro, new(game, null, body));
                    Interlocked.Increment(ref books);
                    Interlocked.Add(ref looks, book.Looks.Count);
                    foreach (var look in book.Looks) Check(!look.Broken, "saved look " + look.Name + " in " + v.Mod);
                    if (book.MadeOn != null) Interlocked.Increment(ref borrowed);
                    var fixes = book.Wrong.Where(f => f.Fixable).Select(f => f.Joint.Key).ToArray();
                    if (fixes.Length > 0)
                    {
                        Interlocked.Increment(ref bones);
                        wrong.AddOrUpdate(v.Title, 1, (_, n) => n + 1);
                        var mended = new Pap(book.Render(new("", null, null, fixes))[v.Slot.Loop]);
                        Check(body.Check(new(mended.Motion), mended.Main, Slots.RaceOf(v.Slot.Loop))!.Faults.All(f => !fixes.Contains(f.Joint.Key)), "mended bones in " + v.Mod);
                    }
                    if (book.Problem != null) { problems.GetOrAdd("faces: " + book.Problem, _ => []).Add(v.Mod + " | " + v.Slot.Title); return; }
                    if (book.Timing == null) { problems.GetOrAdd("no length", _ => []).Add(v.Mod + " | " + v.Slot.Title); return; }
                    var intro = book.Intros.FirstOrDefault()?.Original;
                    var change = book.Save(new(book.FreeName("Check", null), new(book.Timing.Frames, true, "wink", []), intro == null ? null : intro with { Base = "wink", Blocks = [] }, fixes), null);
                    Check(change.Files.Count == (intro == null ? 1 : 2) || intro is { Base: "wink" }, "files of a look");
                    Interlocked.Increment(ref saves);
                });
                if (v.Slot.IsPose) Try("move", () =>
                {
                    foreach (var to in slots.Where(s => s.Kind == v.Slot.Kind)) { PoseSet.Fit(root, v, to, t.Find); Interlocked.Increment(ref fits); }
                });
            });
            Console.WriteLine($"  {books} opened with {looks} saved looks, {saves} new looks prepared, {fits} pose moves. {bones} have bones that are clearly off, {borrowed} were made on another body.");
            Console.WriteLine("  Bones off: " + string.Join(", ", wrong.OrderByDescending(w => w.Value).Select(w => $"{w.Key} ({w.Value})")));
            foreach (var (what, list) in problems.OrderByDescending(p => p.Value.Count)) Console.WriteLine($"  {list.Count} × {what}   e.g. {list.First()}");
        }
    }
}
