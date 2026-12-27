using System.Text.Json;
using System.Text.Json.Nodes;
using IdlePocket;
using static Test;

// A set of poses taken from other mods, in any slot of the same kind.
internal static class PoseChecks
{
    internal static void Run(Test t)
    {
        var dir = Directory.CreateTempSubdirectory("IdlePocket-poses-");
        try { Run(t, dir.FullName).GetAwaiter().GetResult(); }
        finally { dir.Delete(true); }
    }

    static async Task Run(Test t, string temp)
    {
        int moved = 0;
        foreach (int race in new[] { 101, 801, 1201, 1401 })
        {
            // Every pose of the game in every slot of its kind.
            var all = t.Slots(race).Where(s => s.IsPose).ToArray();
            string source = Path.Combine(temp, "game" + race, "Vanilla");
            Directory.CreateDirectory(source);
            foreach (var path in all.SelectMany(s => new[] { s.Loop, s.Intro }).OfType<string>().Distinct())
                File.WriteAllBytes(Path.Combine(source, Name(path)), t.File(path));
            foreach (var from in all) foreach (var to in all.Where(s => s.Kind == from.Kind))
            {
                var variant = new Variant("Vanilla", "Vanilla", from, "", "", "", Name(from.Loop), from.Intro == null ? null : Name(from.Intro));
                foreach (var (route, bytes) in PoseSet.Fit(Path.GetDirectoryName(source)!, variant, to, t.Find))
                {
                    var (pap, game) = (new Pap(bytes), new Pap(t.File(route)));
                    Check(pap.Main == game.Main && pap.Tracks.Length == game.Tracks.Length && pap.Tracks[pap.Main].Name == game.Tracks[game.Main].Name, $"{from.Title} as {to.Title}");
                    Check(Timeline.Entries(pap.Tracks[pap.Main].Data).Any(e => e.Code == "C009" && Timeline.Link(pap.Tracks[pap.Main].Data, e.At, 20) == game.Tracks[game.Main].Name), "the motion has the slot's name");
                    var (a, b) = (new Motion(pap.Motion).Parts, new Motion(new Pap(t.File(route == to.Loop ? from.Loop : from.Intro ?? to.Intro!)).Motion).Parts);
                    Check(a[^1].Values.AsSpan().SequenceEqual(b[^1].Values), "the motion itself is untouched");
                    moved++;
                }
            }
        }

        string root = Path.Combine(temp, "mods"), data = Path.Combine(temp, "data"), name = PoseSet.Name(1234, 801);
        var slots = t.Slots(801);
        Slot Pose(Kind kind, int i) => slots.Single(s => s.Kind == kind && s.Index == i);
        string mod = Path.Combine(root, "Poses");
        Directory.CreateDirectory(mod);
        foreach (var s in new[] { Pose(Kind.Standing, 0), Pose(Kind.Standing, 2), Pose(Kind.Chair, 1) }) File.WriteAllBytes(Path.Combine(mod, Name(s.Loop)), t.File(s.Loop));
        File.WriteAllBytes(Path.Combine(mod, "meta.json"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            FileVersion = 4, Identifier = Guid.NewGuid(), Name = "Poses", Groups = Array.Empty<object>(),
            DefaultData = new { Files = new[] { Pose(Kind.Standing, 0), Pose(Kind.Standing, 2), Pose(Kind.Chair, 1) }.ToDictionary(s => s.Loop, s => Name(s.Loop)) }
        }));
        // A set as version 1 wrote it.
        string folder = Path.Combine(root, name), home = Path.Combine(data, name);
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(home);
        var five = Pose(Kind.Standing, 5);
        foreach (var path in new[] { five.Loop, five.Intro! }) File.WriteAllBytes(Path.Combine(folder, Path.GetFileName(path)), t.File(path));
        File.WriteAllBytes(Path.Combine(folder, "meta.json"), JsonSerializer.SerializeToUtf8Bytes(new
        {
            FileVersion = 4, Identifier = Guid.NewGuid(), Name = "Idle Pocket • 123456", Groups = Array.Empty<object>(),
            DefaultData = new { Files = new[] { five.Loop, five.Intro! }.ToDictionary(p => p, p => Path.GetFileName(p)!) }
        }));
        File.WriteAllText(Path.Combine(home, "picks.json"), JsonSerializer.Serialize(new { Assignments = new object?[] { null, null, null, null, null, new { Directory = "Lift", Title = "Lift idle", Variant = "Pose 4 · Lifts" }, null } }));

        var changes = new Changes(data);
        Task Apply(Change c) => changes.Apply(c, () => Task.CompletedTask, () => Task.CompletedTask);
        PoseSet Open() => new(root, name, data, slots);
        Check(Open() is { Exists: true } old && old.Poses.Single().Value is { Title: "Lift idle", Mod: "Lift" }, "a set from version 1");
        var variants = new Library().Scan(root, new Dictionary<string, string> { ["Poses"] = "Poses", [name] = "Set" }, slots).Single().Variants;
        Check(variants.Length == 3, "the set itself is not offered");
        async Task Put(Slot to, Variant from) => await Apply(Open().Put(to, from, PoseSet.Fit(root, from, to, t.Find), "Idle Pocket"));
        var original = File.ReadAllBytes(Path.Combine(folder, "meta.json"));
        await Put(Pose(Kind.Standing, 0), variants.Single(v => v.Slot.Index == 2));
        await Put(Pose(Kind.Standing, 3), variants.Single(v => v.Slot == Pose(Kind.Standing, 0)));
        await Put(Pose(Kind.Chair, 2), variants.Single(v => v.Slot.Kind == Kind.Chair));
        var set = Open();
        Check(set.Poses.Count == 4 && set.Poses[Pose(Kind.Chair, 2).Loop] is { Title: "Poses", From: "Chair pose 1" }, "poses from other slots");
        await FailsAsync(() => Put(Pose(Kind.Chair, 2), variants.Single(v => v.Slot.Kind == Kind.Chair)), "the same pose again");

        // A look on a pose survives changes to other poses, and leaves together with its own pose.
        LookBook Book() { var m = ModMeta.Read(folder); return new(folder, Pose(Kind.Standing, 3), ModMeta.Map(m.Root["DefaultData"], Pose(Kind.Standing, 3).Loop)!, ModMeta.Map(m.Root["DefaultData"], Pose(Kind.Standing, 3).Intro!), new(null, null, null)); }
        var book = Book();
        Check(book.Intros.Count == 1 && book.Group == "Standing pose 3 look", "a pose with its entry");
        await Apply(book.Save(new("Smile", new(book.Timing!.Frames, true, "smile", []), book.Intros[0].Original with { Base = "smile", Blocks = [] }, []), null));
        await Put(Pose(Kind.Standing, 0), variants.Single(v => v.Slot == Pose(Kind.Standing, 0)));
        Check(Book().Looks.Single().Name == "Smile", "the look stays");
        await Apply(Open().Take(Pose(Kind.Standing, 3)));
        Check(Open().Poses.Count == 3 && !Directory.Exists(Path.Combine(folder, LookFiles.Folder)) && !ModMeta.Read(folder).Groups.Any(), "the look leaves with its pose");
        await Put(five, variants.Single(v => v.Slot.Index == 2));
        Check(!File.Exists(Path.Combine(folder, "pose05_loop.pap")) && Open().Poses[five.Loop].Title == "Poses", "a pose from version 1 is replaced");
        while (changes.List(root).FirstOrDefault(h => h.Undoable) is { } last) await changes.Undo(last, root, () => Task.CompletedTask);
        Check(File.ReadAllBytes(Path.Combine(folder, "meta.json")).AsSpan().SequenceEqual(original) && Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length == 3, "everything can be undone");

        // A brand-new set.
        string fresh = PoseSet.Name(99, 801);
        var first = new PoseSet(root, fresh, data, slots);
        Check(!first.Exists, "no set yet");
        var from2 = variants.Single(v => v.Slot.Index == 2);
        var create = first.Put(Pose(Kind.Standing, 1), from2, PoseSet.Fit(root, from2, Pose(Kind.Standing, 1), t.Find), "My set");
        await FailsAsync(() => changes.Apply(create, () => throw new IOException("simulated"), () => Task.CompletedTask), "a set Penumbra rejects");
        Check(!Directory.Exists(Path.Combine(root, fresh)), "nothing is left of it");
        await Apply(create);
        Check(new PoseSet(root, fresh, data, slots).Poses.Count == 1 && ModMeta.Read(Path.Combine(root, fresh)).Name == "My set", "new set");
        Console.WriteLine($"Poses: {moved} game poses moved between slots, a set from version 1, new sets, looks on poses and undo.");
    }

    static string Name(string route) => route[44..].Replace('/', '-');
}
