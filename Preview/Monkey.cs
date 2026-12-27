using System.Numerics;
using Dalamud.Bindings.ImGui;
using IdlePocket;

// Clicks around at random on copies of a few mods. Afterwards every change must be possible to undo.
internal static class Monkey
{
    static Dictionary<string, byte[]> Tree(string root) => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(root, f), File.ReadAllBytes);

    internal static void Run(Canvas canvas, FakeGame game, string source, string[] mods, int seed, int clicks)
    {
        var temp = Directory.CreateTempSubdirectory("IdlePocket-monkey-");
        try
        {
            string root = Path.Combine(temp.FullName, "mods");
            foreach (var mod in mods)
                foreach (var file in Directory.EnumerateFiles(Path.Combine(source, mod), "*", SearchOption.AllDirectories).Where(f => f.EndsWith(".pap") || Path.GetFileName(f) == "meta.json"))
                {
                    string to = Path.Combine(root, mod, Path.GetRelativePath(Path.Combine(source, mod), file));
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(file, to);
                }
            var before = Tree(root);
            var penumbra = new FakePenumbra(root);
            penumbra.Discover();
            penumbra.Enable(penumbra.Main, mods[0], true);
            var random = new Random(seed);
            // A second collection that no click can reach, with choices of its own.
            foreach (var (mod, meta) in penumbra.Loaded.ToArray())
            {
                penumbra.Own(penumbra.Other, mod, true);
                penumbra.Rank(penumbra.Other, mod, random.Next(-2, 9));
                if (random.Next(2) == 0) penumbra.Enable(penumbra.Other, mod, true);
                foreach (var group in meta.Groups.ToArray())
                {
                    int options = ModMeta.Options(group).Count();
                    if (options > 0) penumbra.Pick(penumbra.Other, mod, ModMeta.Get(group, "Name"), ModMeta.Get(group, "Type") == "Single" ? (ulong)random.Next(options) : (ulong)random.NextInt64(1L << Math.Min(options, 40)));
                }
            }
            // Who wore a look that was deleted is back to the original for good, so choices of looks do not count.
            string Others() => string.Join(" / ", mods.Select(m => penumbra.Saved(penumbra.Other, m, penumbra.Loaded[m].Groups.Where(LookFiles.IsLookGroup).Select(g => ModMeta.Get(g, "Name")).ToArray())));
            string others = Others();
            using var pocket = new Pocket(game, penumbra, Settings.Load(Path.Combine(temp.FullName, "settings.json")));
            var view = new MainView(pocket);
            pocket.Visible = true;
            void Frame() { game.Time += .02; game.PlayTime = (float)(game.Time * 30 % 200); pocket.Tick(); canvas.Frame(view.Draw); }
            void Settle() { for (int i = 0; i < 4000 && (pocket.Working != null || pocket.Loading || i < 5); i++) { Frame(); Thread.Sleep(1); } Test(pocket.Working == null, "a job never ended"); }
            void Test(bool ok, string what) { if (!ok) throw new InvalidOperationException($"Seed {seed}: {what}. {string.Join(" / ", game.Problems)}"); }
            Settle();
            int done = 0;
            for (int i = 0; done < clicks && i < clicks * 40; i++)
            {
                var at = new Vector2(random.Next(canvas.Width), random.Next(28, canvas.Height));
                canvas.Mouse(at, false, random.Next(12) == 0 ? random.Next(-3, 4) : 0);
                Frame();
                Frame();
                var cursor = ImGui.GetMouseCursor();
                if (cursor == ImGuiMouseCursor.Arrow && random.Next(25) != 0) continue;
                done++;
                canvas.Mouse(at, true);
                Frame();
                if (random.Next(5) == 0) for (int k = 0; k < 4; k++) { at += new Vector2(random.Next(-60, 61), random.Next(-5, 6)); canvas.Mouse(at, true); Frame(); }
                canvas.Mouse(at, false);
                Frame();
                if (cursor == ImGuiMouseCursor.TextInput && random.Next(2) == 0) { ImGui.GetIO().AddInputCharacter("aeö# &%"[random.Next(7)]); Frame(); }
                if (random.Next(40) == 0) game.Posture = (Kind)random.Next(4);
                if (random.Next(3) == 0) Settle();
                Test(pocket.Ready || pocket.Loading, pocket.Problem);
            }
            Settle();
            view.Close();
            pocket.StopTrying();
            Settle();
            foreach (var x in pocket.Live.Values.Where(l => l.Variant != null)) Test(File.Exists(Path.Combine(root, x.Variant!.Mod, x.Loop.File)) || x.Variant.IsGame, "a missing file behind " + x.Slot.Title);
            // The set made on the way is the only thing that stays.
            int count = pocket.History.Length;
            while (pocket.History.FirstOrDefault(h => h.Undoable) is { } last) { pocket.Undo(last); Settle(); Test(pocket.Notice is not { Tone: Tone.Bad }, "undo: " + pocket.Notice?.Text); }
            Test(Others() == others && !penumbra.Leftovers, "another collection lost a setting: " + others + " became " + Others());
            var after = Tree(root).Where(f => !f.Key.StartsWith(PoseSet.Prefix)).ToDictionary();
            Test(before.Count == after.Count && before.All(f => after.TryGetValue(f.Key, out var b) && b.AsSpan().SequenceEqual(f.Value)), "undoing everything did not bring the mods back");
            Console.WriteLine($"Seed {seed}: {done} clicks, {count} changes, all undone. Messages from the background: {(game.Problems.Count == 0 ? "none" : string.Join(" / ", game.Problems.Distinct()))}");
            game.Problems.Clear();
        }
        finally { temp.Delete(true); }
    }
}
