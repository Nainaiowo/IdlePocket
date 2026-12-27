using System.Text.Json;
using System.Text.Json.Nodes;
using IdlePocket;
using static Test;

// Making, changing, deleting and undoing looks in temporary copies of a mod.
internal static class LookChecks
{
    static readonly Around Nothing = new(null, null, null);

    internal static void Run(Test t)
    {
        var dir = Directory.CreateTempSubdirectory("IdlePocket-looks-");
        try { Run(t, dir.FullName).GetAwaiter().GetResult(); }
        finally { dir.Delete(true); }
    }

    static object Group(string name, string type, int priority, params (string Name, Dictionary<string, string>? Files)[] options) => new
    {
        Name = name, Type = type, Priority = priority,
        Options = options.Select(o => new { Id = Guid.NewGuid().ToString(), o.Name, Files = o.Files ?? [] }).ToArray()
    };

    static string Mod(string root, string name, Dictionary<string, byte[]> files, params object[] groups)
    {
        string folder = Path.Combine(root, name);
        Directory.CreateDirectory(folder);
        foreach (var (file, bytes) in files) File.WriteAllBytes(Path.Combine(folder, file), bytes);
        File.WriteAllBytes(Path.Combine(folder, "meta.json"), JsonSerializer.SerializeToUtf8Bytes(new { FileVersion = 4, Identifier = Guid.NewGuid(), Name = name, Groups = groups }));
        return folder;
    }

    static Dictionary<string, byte[]> Tree(string folder)
        => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(folder, f), File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);
    static bool Same(Dictionary<string, byte[]> a, Dictionary<string, byte[]> b) => a.Count == b.Count && a.All(f => b.TryGetValue(f.Key, out var x) && x.AsSpan().SequenceEqual(f.Value));

    static async Task Run(Test t, string temp)
    {
        string root = Path.Combine(temp, "mods");
        var changes = new Changes(Path.Combine(temp, "data"));
        Task Apply(Change c) => changes.Apply(c, () => Task.CompletedTask, () => Task.CompletedTask);
        var slots = t.Slots(801);
        var song = slots.Single(s => s.Name == "Songbird");
        byte[] loop = t.File(song.Loop), start = t.File(song.Intro!);
        var library = new Library();
        ModEntry[] Scan() => library.Scan(root, Directory.GetDirectories(root).ToDictionary(d => Path.GetFileName(d)!, d => Path.GetFileName(d)!), slots);

        // A pack with 96 competing options in three groups.
        Dictionary<string, string> Both(string file) => new() { [song.Loop] = file, [song.Intro!] = "start.pap" };
        var groups = Enumerable.Range(0, 3).Select(g => Group("Group " + g, "Multi", 3 - g, Enumerable.Range(0, 32).Select(i => ($"Option {g}.{i}", (Dictionary<string, string>?)Both(g == 2 && i == 31 ? "loop.pap" : "other.pap"))).ToArray())).ToArray();
        string pack = Mod(root, "Pack", new() { ["loop.pap"] = loop, ["other.pap"] = loop, ["start.pap"] = start }, groups);
        var before = Tree(pack);
        Check(Scan().Single().Variants.Length == 96, "every option is listed");
        var chosen = Scan().Single().Variants.Single(v => v.Loop == "loop.pap");
        Check(chosen is { Intro: "start.pap", Label: "Group 2 / Option 2.31" }, "matching intro and label");

        LookBook Open(string file = "loop.pap", string? intro = "start.pap") => new(pack, song, file, intro, Nothing);
        var book = Open();
        Check(book is { Active: "", Problem: null, Looks.Count: 0, Faults.Length: 0 } && book.Group == "Songbird look" && book.Intros.Single().Label == "The mod's intro", "a fresh animation");
        int frames = book.Timing!.Frames;
        Check(book.NameIssue(" original ", null) != null && book.NameIssue(" ", null) != null && book.NameIssue(new('x', 61), null) != null && book.NameIssue("Pop", null) == null, "names");
        Fails(() => book.Save(new("Same", null, null, []), null), "a look without changes");
        Fails(() => book.Save(new("Same", null, book.Intros[0].Original, []), null), "an untouched intro is no change");

        var plain = new FaceTrack(frames, true, "smile", []);
        var change = book.Save(new("Smile", plain, book.Intros[0].Original with { Base = "smile", Blocks = [] }, []), null);
        // A failed update leaves everything as it was.
        await FailsAsync(() => changes.Apply(change, () => Task.CompletedTask, () => throw new IOException("simulated")), "a failed check");
        Check(Same(before, Tree(pack)) && changes.List(root).Length == 0, "a failed update is taken back");
        await Apply(change);
        var made = JsonNode.Parse(File.ReadAllBytes(Path.Combine(pack, "meta.json")))!["Groups"]!.AsArray().Last()!.AsObject();
        var ids = groups.SelectMany(g => JsonSerializer.SerializeToNode(g)!["Options"]!.AsArray()).Select(o => o!["Id"]!.ToString().ToLowerInvariant()).ToArray();
        Check(ModMeta.Met(made["Condition"], new HashSet<string> { ids[^1] }) && !ModMeta.Met(made["Condition"], new HashSet<string>()), "offered while its animation plays");
        foreach (var rival in ids.SkipLast(1)) Check(!ModMeta.Met(made["Condition"], new HashSet<string> { rival, ids[^1] }), "a stronger option still wins");
        Check(made["Options"]!.AsArray().Count == 2 && made["Options"]![0]!["Files"] == null && made["Priority"]!.GetValue<int>() == 3, "Original comes first");
        Check(Scan().Single().Variants.Length == 96, "looks stay out of the library");

        string[] Playing(string name) => JsonNode.Parse(File.ReadAllBytes(Path.Combine(pack, "meta.json")))!["Groups"]!.AsArray().Last()!["Options"]!.AsArray().Single(o => o!["Name"]!.ToString() == name)!["Files"]!.AsObject().Select(f => f.Value!.ToString()).ToArray();
        var files = Playing("Smile");
        book = Open(files[0], files[1]);
        Check(book.NameOf(book.Active) == "Smile" && book.Loop == "loop.pap" && book.Looks.Single() is { Faces.Base: "smile", Intro.Base: "smile", Fixes.Length: 0 }, "the playing look is recognised");
        Check(book.Intros.Single().Source == Open().Intros.Single().Source, "a saved intro leads back to its source");

        // Several faces, a skipped intro and the original face with only the intro skipped.
        var mix = new FaceTrack(frames, true, "smile", [new("wink_l", 30, 20), new("bow", frames - 5, 25)]);
        await Apply(book.Save(new("Pop", mix, book.Intros[0].Original with { Off = true }, []), null));
        await Apply(Open().Save(new("No intro", null, Open().Intros[0].Original with { Off = true }, []), null));
        book = Open();
        Check(book.Looks.Select(l => l.Name).SequenceEqual(["Smile", "Pop", "No intro"]) && book.Looks[1].Faces!.Recipe == mix.Recipe && book.Looks[1].Intro is { Off: true } && book.Looks[2] is { Faces: null, Intro.Off: true }, "every kind of look reopens");
        Check(Playing("No intro").Length == 1, "an unchanged loop is not copied");
        Check(Open("loop.pap", Playing("No intro")[0]) is { } quiet && quiet.NameOf(quiet.Active) == "No intro", "a look that only changes the intro is recognised");
        Fails(() => book.Save(new("pop", plain, null, []), null), "a name twice");
        Fails(() => book.Save(new("Pop", mix, book.Intros[0].Original with { Off = true }, []), book.Looks[1].Key), "saving without a change");

        // Editing keeps the option and moves its old files to the backup.
        var (old, key) = (Playing("Pop"), book.Looks[1].Key);
        string id = OptionId("Pop");
        string OptionId(string name) => JsonNode.Parse(File.ReadAllBytes(Path.Combine(pack, "meta.json")))!["Groups"]!.AsArray().Last()!["Options"]!.AsArray().Single(o => o!["Name"]!.ToString() == name)!["Id"]!.ToString();
        var saved = Tree(pack);
        await Apply(book.Save(new("Pop 2", mix.Remove(0), null, []), key));
        book = Open();
        Check(book.Looks[1] is { Name: "Pop 2", Intro: null, Faces.Blocks.Length: 1 } && OptionId("Pop 2") == id && old.All(f => !File.Exists(Path.Combine(pack, f))), "edited in place");
        var history = changes.List(root);
        Check(history.Length == 4 && history[0] is { Undoable: true, Mod: "Pack" } && history.Skip(1).All(h => !h.Undoable), "only the newest change can be undone");
        await changes.Undo(history[0], root, () => Task.CompletedTask);
        Check(Same(saved, Tree(pack)), "undo restores every file");
        history = changes.List(root);
        Check(history[0].Undone && history[1].Undoable, "the change before it is next");
        await Apply(Open().Delete(Open().Looks[0].Key));
        Check(Open().Looks.Select(l => l.Name).SequenceEqual(["Pop", "No intro"]), "deleted");
        await Apply(Open().Delete(Open().Looks[0].Key));
        await Apply(Open().Delete(Open().Looks[0].Key));
        Check(!Directory.Exists(Path.Combine(pack, LookFiles.Folder)) && ModMeta.Read(pack).Groups.Count() == 3, "the last deletion leaves no trace");
        while (changes.List(root).FirstOrDefault(h => h.Undoable) is { } last) await changes.Undo(last, root, () => Task.CompletedTask);
        Check(Same(before, Tree(pack)), "undoing everything returns the original mod");
        // An edit from outside ends the chain instead of being lost.
        await Apply(Open().Save(new("Smile", plain, null, []), null));
        var touched = JsonNode.Parse(File.ReadAllBytes(Path.Combine(pack, "meta.json")))!;
        touched["LastWrite"] = DateTime.UtcNow;
        File.WriteAllBytes(Path.Combine(pack, "meta.json"), ModMeta.Write(touched));
        Check(changes.List(root)[0].Undoable, "a new save time alone is fine");
        touched["Description"] = "edited";
        File.WriteAllBytes(Path.Combine(pack, "meta.json"), ModMeta.Write(touched));
        Check(changes.List(root).All(h => !h.Undoable), "a real edit is respected");
        await FailsAsync(() => changes.Undo(changes.List(root)[0], root, () => Task.CompletedTask), "undo over an edit");
        await FailsAsync(() => Apply(change), "a change based on an old version");
        // A damaged file has no animations and nothing to undo, and never gets in the way of other mods.
        foreach (var junk in new[] { "", "null", "[]", "{", "{\"Name\":1,\"Name\":2}", "{\"Groups\":\"bt_common IdlePocketFaces\"}" })
        {
            File.WriteAllText(Path.Combine(pack, "meta.json"), junk);
            Check(changes.List(root) is { Length: > 0 } list && list.All(h => !h.Undoable) && Scan().Length == 0, "a damaged file: " + junk);
            await FailsAsync(() => changes.Undo(changes.List(root)[0], root, () => Task.CompletedTask), "undo in a damaged file: " + junk);
        }
        File.WriteAllBytes(Path.Combine(pack, "meta.json"), ModMeta.Write(touched));

        Older(t, root, song, loop, start, mix);
        Separate(t, root, song, loop, start, mix, Apply);
        Settings(root, song, loop, start);
        await Bones(t, root, loop, Apply, song);
        await Many(root, loop, Apply, song, slots);
        Console.WriteLine("Looks: 96 competing options, one or several faces, intros, editing, deleting, history, undo and failed updates.");
    }

    // Choices written by 1.0 to 1.5 have to stay readable and editable.
    static void Older(Test t, string root, Slot song, byte[] loop, byte[] start, FaceTrack mix)
    {
        string folder = Mod(root, "Older", new() { ["loop.pap"] = loop }, Group("Style", "Single", 0, ("On", new() { [song.Loop] = "loop.pap" })));
        var meta = ModMeta.Read(folder);
        var group = LookFiles.GroupId(meta, song.Loop, "loop.pap");
        string Put(string key, byte[] bytes)
        {
            string rel = Path.Combine(LookFiles.Folder, group.ToString("N"), key, "sp05_loop.pap");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, rel))!);
            File.WriteAllBytes(Path.Combine(folder, rel), bytes);
            return rel;
        }
        var pap = new Pap(loop);
        string single = Put("smile", new Pap(loop).WithTimeline(pap.Timeline.Wear(new(60, false, "smile", []))).Save()), timed = Put("timeline-0123456789ab", pap.WithTimeline(pap.Timeline.Wear(mix)).Save());
        meta.Root["Groups"]!.AsArray().Add(new JsonObject
        {
            ["Type"] = "Single", ["Id"] = group.ToString(), ["Name"] = "Expression · Songbird · c0801", ["Priority"] = 1,
            ["Options"] = new JsonArray(new JsonObject { ["Name"] = "Original", ["Id"] = Guid.NewGuid().ToString() },
                new JsonObject { ["Name"] = "Smile", ["Id"] = Guid.NewGuid().ToString(), ["Files"] = new JsonObject { [song.Loop] = single } },
                new JsonObject { ["Name"] = "Pop", ["Id"] = Guid.NewGuid().ToString(), ["Files"] = new JsonObject { [song.Loop] = timed } })
        });
        File.WriteAllBytes(Path.Combine(folder, "meta.json"), ModMeta.Write(meta.Root));
        var book = new LookBook(folder, song, timed, null, Nothing);
        Check(book.Group == "Expression · Songbird · c0801" && book.NameOf(book.Active) == "Pop" && book.Looks[0] is { Faces.Base: "smile" } && book.Looks[1].Faces!.Recipe == mix.Recipe, "choices from earlier versions");
        Check(book.OptionNames(book.Save(new("Grin", new(60, true, "smile_st", []), null, []), book.Looks[0].Key).After).SequenceEqual(["Original", "Grin", "Pop"]), "earlier choices can be edited");
    }

    // Many dances switch their intro in a group of its own, apart from the dance itself.
    static void Separate(Test t, string root, Slot song, byte[] loop, byte[] start, FaceTrack mix, Func<Change, Task> apply)
    {
        var game = new Pap(start);
        var calm = game.WithTimeline(game.Timeline.Wear(new(60, false, "base", []))).Save();
        string folder = Mod(root, "Separate", new() { ["loop.pap"] = loop, ["startup.pap"] = calm },
            Group("Style", "Single", 0, ("Off", null), ("On", new() { [song.Loop] = "loop.pap" })), Group("Startup", "Single", 0, ("Off", null), ("On", new() { [song.Intro!] = "startup.pap" })));
        var vanilla = new Around(start, null, null);
        LookBook Open(string? intro, Around? around = null, Slot? slot = null, string file = "loop.pap") => new(folder, slot ?? song, file, intro, around ?? vanilla);
        Check(Open("startup.pap").Intros.Select(i => i.Label).SequenceEqual(["Startup / On", "The game's intro"]), "the playing intro comes first");
        Check(Open(null).Intros.Select(i => i.Label).SequenceEqual(["The game's intro", "Startup / On"]), "the game's intro comes first when the option is off");
        Check(Open(null, Nothing) is { Intros.Count: 0 } off && off.IntroNote.Contains("switched off"), "nothing plays before the loop");
        Check(Open(null, new(start, "Other mod", null)) is { Intros.Count: 0 } other && other.IntroNote.Contains("Other mod"), "another mod's intro is left alone");
        Check(Open("startup.pap", slot: song with { PlaysIntro = false }) is { Intros.Count: 0 } none && none.IntroNote.Contains("never plays"), "no intro for a placeholder");
        var book = Open("startup.pap");
        var (startup, standard) = (book.Intros[0].Original, book.Intros[1].Original);
        Check(book.KeepsIntro(startup, null) && !book.KeepsIntro(standard, null) && book.KeepsIntro(null, null), "only the playing intro can stay");
        apply(book.Save(new("A", mix, startup, []), null)).GetAwaiter().GetResult();
        apply(Open("startup.pap").Save(new("B", mix, startup with { Base = "smile" }, []), null)).GetAwaiter().GetResult();
        apply(Open("startup.pap").Save(new("C", mix, standard with { Base = "cry" }, []), null)).GetAwaiter().GetResult();
        var made = ModMeta.Read(folder).Groups.Last();
        Check(ModMeta.Number(made, "Priority") > 0 && ModMeta.Options(made).Skip(1).Select(o => o["Files"]!.AsObject().Count).SequenceEqual([1, 2, 2]), "looks outrank the startup option");
        var used = ModMeta.Options(made).Last()["Files"]!.AsObject().Select(f => f.Value!.ToString()).ToArray();
        book = Open(used[1], file: used[0]);
        Check(book.NameOf(book.Active) == "C" && book.Intros[0].Label == "The game's intro" && book.Looks[2].Intro!.Base == "cry", "the playing look knows its intro");
        // Penumbra cannot say what C replaced, so only a look that never had an intro may go without one.
        Check(!book.KeepsIntro(standard, null) && book.KeepsIntro(standard, book.Looks[0].Key) && !book.KeepsIntro(standard, book.Looks[2].Key), "unknown original");
        File.WriteAllBytes(Path.Combine(folder, "startup.pap"), new Pap(calm).WithTimeline(game.Timeline.Wear(startup with { Off = true })).Save());
        Check(Open("startup.pap") is { Intros.Count: 0 } skipped && skipped.IntroNote.Contains("already skips"), "an intro the mod skips itself");
        Fails(() => Open(null).Save(new("E", mix, startup with { Source = "0123456789ab" }, []), null), "an unknown intro");
        Check(File.ReadAllBytes(Path.Combine(folder, "loop.pap")).AsSpan().SequenceEqual(loop), "source untouched");
    }

    // Switching a variant on has to choose the right options and nothing else.
    static void Settings(string root, Slot song, byte[] loop, byte[] start)
    {
        string folder = Mod(root, "Options", new() { ["a.pap"] = loop, ["b.pap"] = loop, ["c.pap"] = loop, ["prop.avfx"] = [1], ["hat.avfx"] = [2] },
            Group("Dance", "Single", 0, ("None", null), ("A", new() { [song.Loop] = "a.pap", ["vfx/prop.avfx"] = "prop.avfx" }), ("B", new() { [song.Loop] = "b.pap" })),
            Group("Extra", "Multi", 5, ("Hat", new() { ["vfx/hat.avfx"] = "hat.avfx" }), ("C", new() { [song.Loop] = "c.pap" })));
        var meta = ModMeta.Read(folder);
        string id = meta.Groups.SelectMany(ModMeta.Options).Single(o => ModMeta.Get(o, "Name") == "A")["Id"]!.ToString();
        var now = new Dictionary<string, List<string>> { ["Dance"] = ["B"], ["Extra"] = ["Hat", "C"] };
        var settings = meta.SettingsFor(song.Loop, id, now);
        Check(settings["Dance"].SequenceEqual(["A"]) && settings["Extra"].SequenceEqual(["Hat"]), "rivals off, the rest stays");
        var files = meta.Files(settings);
        Check(files[song.Loop] == "a.pap" && files["vfx/prop.avfx"] == "prop.avfx" && files.ContainsKey("vfx/hat.avfx"), "props come along");
        Check(meta.Files(meta.Settle(now))[song.Loop] == "c.pap", "the stronger group wins otherwise");
        Check(meta.Settle(null)["Dance"].SequenceEqual(["None"]), "defaults");
    }

    // A dance whose chest floats above the hips gets its waist back and nothing else changes.
    static async Task Bones(Test t, string root, byte[] loop, Func<Change, Task> apply, Slot song)
    {
        var body = new Body(t.Find);
        var motion = Interleaved(0.05f);
        var pap = new Pap(loop).WithMotion(motion).Save();
        string folder = Mod(root, "Waist", new() { ["loop.pap"] = pap }, Group("Style", "Single", 0, ("On", new() { [song.Loop] = "loop.pap" })));
        LookBook Open() => new(folder, song, "loop.pap", null, new(null, null, body));
        var book = Open();
        Check(book.Wrong.Single() is { Joint.Key: "waist", Fixable: true } wrong && Math.Abs(wrong.Off - 5) < .01f && book.MadeOn == null, "a stretched waist is noticed");
        await apply(book.Save(new("Waist", null, null, ["waist"]), null));
        await apply(Open().Save(new("Both", new(book.Timing!.Frames, true, "smile", []), null, ["waist"]), null));
        book = Open();
        Check(book.Looks[0] is { Faces: null, Fixes: ["waist"] } && book.Looks[1] is { Faces.Base: "smile", Fixes: ["waist"] }, "the fix is remembered");
        var repaired = new Motion(new Pap(book.Render(new("", null, null, ["waist"]))[song.Loop]).Motion);
        Check(body.Check(repaired, 0, 801)!.Faults.Length == 0 && repaired.Data.Length == motion.Length && repaired.Data.Zip(motion).Count(b => b.First != b.Second) is > 0 and <= 12 * 40, "only the chest position moved");
        var small = new LookBook(Mod(root, "Small", new() { ["loop.pap"] = new Pap(loop).WithMotion(Interleaved(.02f)).Save() }, Group("Style", "Single", 0, ("On", new() { [song.Loop] = "loop.pap" }))), song, "loop.pap", null, new(null, null, body));
        Check(!small.Wrong.Any() && small.Faults.Length == 1, "a small shift is not worth a warning");
        Check(new LookBook(Mod(root, "Fine", new() { ["loop.pap"] = loop }, Group("Style", "Single", 0, ("On", new() { [song.Loop] = "loop.pap" }))), song, "loop.pap", null, new(null, null, body)).Faults.Length == 0, "the game's own dance is fine");
        // A dance for a much taller body is not broken, it was only made for someone else.
        string tall = Slots.Route(901, song.Loop[44..^4]);
        if (t.Find(tall) is { } roe)
            Check(new LookBook(Mod(root, "Tall", new() { ["loop.pap"] = roe }, Group("Style", "Single", 0, ("On", new() { [song.Loop] = "loop.pap" }))), song, "loop.pap", null, new(null, null, body)) is { MadeOn: 901, Faults.Length: 0 }, "a dance made on another body");
    }

    // Many looks in two animations, taken out together. An edited look must not lend its identity to a new one.
    static async Task Many(string root, byte[] loop, Func<Change, Task> apply, Slot song, Slot[] slots)
    {
        var bee = slots.Single(s => s.Name == "Bee's Knees");
        string folder = Mod(root, "Many", new() { ["a.pap"] = loop, ["b.pap"] = loop }, Group("Style", "Single", 0, ("On", new() { [song.Loop] = "a.pap", [bee.Loop] = "b.pap" })));
        LookBook Open(Slot slot) => new(folder, slot, slot == song ? "a.pap" : "b.pap", null, Nothing);
        LookDraft Draft(Slot slot, string name, string face) => new(name, new(Open(slot).Timing!.Frames, true, face, []), null, []);
        var before = Tree(folder);
        foreach (var slot in new[] { song, bee }) foreach (var face in new[] { "smile", "wink", "cry" }) await apply(Open(slot).Save(Draft(slot, face, face), null));
        await apply(Open(song).Save(Draft(song, "bow", "bow"), Open(song).Looks[0].Key));
        await apply(Open(song).Save(Draft(song, "smile", "smile"), null));
        var all = LookFiles.All(ModMeta.Read(folder), path => path == song.Loop ? "Songbird" : path == bee.Loop ? "Bee's Knees" : null);
        Check(all.Length == 7 && all.Select(m => m.Mark).Distinct().Count() == 7 && all.Count(m => m.Where == "Songbird") == 4, "every look is listed once");
        Check(ModMeta.Read(folder).Groups.SelectMany(ModMeta.Options).Select(o => ModMeta.Get(o, "Id")) is var ids && ids.Distinct().Count() == ids.Count(), "no two options share an identity");
        await apply(LookFiles.Remove(folder, all.Where(m => m.Name is "smile" or "cry").Select(m => m.Mark).ToHashSet()));
        Check(Open(song).Looks.Select(l => l.Name).SequenceEqual(["bow", "wink"]) && Open(bee).Looks.Single().Name == "wink", "only the ticked ones are gone");
        Fails(() => LookFiles.Remove(folder, new HashSet<string> { all[^1].Mark + "x" }), "looks that are not there");
        await apply(LookFiles.Remove(folder, all.Select(m => m.Mark).ToHashSet()));
        Check(Tree(folder).Keys.ToHashSet().SetEquals(before.Keys) && ModMeta.Read(folder).Groups.Count() == 1, "taking all of them out leaves the mod as it came");
    }

    // A small uncompressed animation in the game's container: 40 frames, 5 bones, chest above the hips.
    internal static byte[] Interleaved(float gap)
    {
        using var file = new MemoryStream();
        void Bytes(params byte[] b) => file.Write(b);
        void Num(int n) { uint x = (uint)(n * 2); while (x > 127) { file.WriteByte((byte)(x | 128)); x >>= 7; } file.WriteByte((byte)x); }
        void Str(string s) { Num(s.Length); Bytes(System.Text.Encoding.ASCII.GetBytes(s)); }
        Bytes(30, 13, 176, 202, 206, 250, 17, 208); Num(1); Num(3);
        void Class(string name) { Num(2); Str(name); Num(0); Num(0); Num(0); }
        foreach (var name in new[] { "hkRootLevelContainer", "hkRootLevelContainerNamedVariant", "hkBaseObject", "hkReferencedObject", "hkaAnimationContainer", "hkaAnimation", "hkaInterleavedUncompressedAnimation", "hkaAnimationBinding" }) Class(name);
        Bytes(8, 2, 1, 2, 7); Str("Merged Animation Container"); Str("hkaAnimationContainer"); Num(2); Num(4); Num(5); Bytes(6 << 2);
        Num(1); Num(4); Num(1); Num(3);
        Num(4); Num(8); Bytes(7 << 2); Str("skeleton"); Num(4); Num(0);
        Num(4); Num(7); int bits = 1 | 2 | 4 | 64; Bytes((byte)(bits << 2), (byte)(bits << 2 >> 8));
        Num(1); Bytes(BitConverter.GetBytes(39 / 30f)); Num(5); Num(200);
        for (int f = 0; f < 40; f++) for (int b = 0; b < 5; b++)
        {
            float[] row = [0, 1 + f * .01f + (b == 4 ? gap : 0), 0, 0, 0, 0, 0, 1, 1, 1, 1, 0];
            foreach (float v in row) Bytes(BitConverter.GetBytes(v));
        }
        Num(7);
        return file.ToArray();
    }
}
