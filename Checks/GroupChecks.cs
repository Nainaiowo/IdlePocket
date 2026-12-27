using System.Text.Json.Nodes;
using IdlePocket;
using static Test;

// Looks that come and go take a whole option group with them. Penumbra keeps choices by the place of their group, so
// every collection has to come out of it with what it had chosen, and the mod has to stay in the game.
internal sealed class GroupChecks : IDisposable
{
    readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("IdlePocket-groups-");
    readonly Slot[] slots;
    readonly Slot song, bee;
    readonly Rig rig;
    readonly FakePenumbra penumbra;
    readonly Pocket pocket;
    readonly Guid[] all;
    // The metadata of the mod, two of its options, and the settings its collections start with.
    readonly string file, start;
    readonly Variant x, b;

    internal static void Scenes(Test t) { using var c = new GroupChecks(t); c.Scenes(); c.Poses(); }
    internal static void Trouble(Test t) { using var c = new GroupChecks(t); c.Sorted(); c.Failures(); c.Locks(); }
    internal static void Order(Test t) { using var c = new GroupChecks(t); c.Sorted(); c.AnyOrder(); }

    GroupChecks(Test t)
    {
        slots = t.Slots(801);
        (song, bee) = (slots.Single(s => s.Name == "Songbird"), slots.Single(s => s.Name == "Bee's Knees"));
        byte[] loop = t.File(song.Loop);
        Rig.Mod(temp.FullName, "Pack", new() { ["x.pap"] = loop, ["y.pap"] = loop, ["bee.pap"] = t.File(bee.Loop) }, new Dictionary<string, string>(),
            new { Name = "Size", Type = "Single", Options = new[] { Rig.Option("Same", []), Rig.Option("Same", []), Rig.Option("Tall", []) } },
            new { Name = "Dance", Type = "Single", Options = new[] { Rig.Option("Off", []), Rig.Option("X", new() { [song.Loop] = "x.pap" }), Rig.Option("Y", new() { [song.Loop] = "y.pap" }) } },
            new { Name = "Steps", Type = "Multi", DefaultSettings = 1, Options = new[] { Rig.Option("Bee", new() { [bee.Loop] = "bee.pap" }), Rig.Option("Slow", []), Rig.Option("Loud", []) } });
        Rig.Mod(temp.FullName, "Stand", new() { ["p1.pap"] = t.File(Pose(1).Loop) }, new Dictionary<string, string> { [Pose(1).Loop] = "p1.pap" });
        file = Path.Combine(Rig.Root(temp.FullName), "Pack", "meta.json");

        rig = new Rig(t, slots, temp.FullName);
        (penumbra, pocket) = (rig.Penumbra, rig.Pocket);
        all = [penumbra.Main, penumbra.Other, penumbra.Child];
        // Three collections that want different things, one of them switched off.
        foreach (var (id, on, rank, size, dance, steps) in new[] { (all[0], true, 3, 2ul, 1ul, 5ul), (all[1], false, 7, 1ul, 2ul, 0ul), (all[2], true, 0, 1ul, 1ul, 3ul) })
        {
            penumbra.Own(id, "Pack", true);
            penumbra.Enable(id, "Pack", on);
            penumbra.Rank(id, "Pack", rank);
            foreach (var (group, value) in new[] { ("Size", size), ("Dance", dance), ("Steps", steps) }) penumbra.Pick(id, "Pack", group, value);
        }
        start = Saved();
        Check(start == "on 3 Size=2, Dance=1, Steps=5 | off 7 Size=1, Dance=2, Steps=0 | on 0 Size=1, Dance=1, Steps=3", "the settings to keep: " + start);
        pocket.Visible = true;
        rig.Until(() => pocket.Ready && !pocket.Loading, "the first scan");
        (x, b) = (rig.Find("Pack", "X", song), rig.Find("Pack", "Bee", bee));
    }

    public void Dispose()
    {
        rig.Dispose();
        // A check that fails can leave a file locked, and should say what failed instead of that.
        try { temp.Delete(true); }
        catch (IOException) { }
    }

    Slot Pose(int i) => slots.Single(s => s.Kind == Kind.Standing && s.Index == i);
    string Saved(params string[] without) => string.Join(" | ", all.Select(id => penumbra.Saved(id, "Pack", without)));
    string[] Groups() => penumbra.Groups("Pack").Keys.ToArray();
    JsonObject[] LookGroups() => penumbra.Loaded["Pack"].Groups.Where(LookFiles.IsLookGroup).ToArray();
    static string Name(JsonNode node) => ModMeta.Get(node, "Name");
    string GroupOf(Variant v) => rig.Read(v).Book!.Group;
    bool Choose(string group, string a, string b, string c) => all.Zip(new[] { a, b, c }).All(w => rig.Chosen(w.First, "Pack", group).SequenceEqual([w.Second]));

    void Same(string before, string what, params string[] without)
    {
        Check(Saved(without) == before, $"{what} changed a setting.\n  before {before}\n  after  {Saved(without)}");
        Check(penumbra.Plays("Pack") && !penumbra.Leftovers, what + " leaves the mod in the game and nothing behind");
    }

    // Only files that something uses are left in the mod, and all of them are there.
    HashSet<string> Used() => ModMeta.Read(Path.GetDirectoryName(file)!).Groups.SelectMany(ModMeta.Options).SelectMany(o => o["Files"] as JsonObject ?? []).Select(f => Paths.Canon(f.Value!.ToString())).Append("meta.json").ToHashSet(Paths.Same);
    void Tidy(string what) => Check(Used().SetEquals(rig.Tree("Pack").Keys), what + " leaves exactly the files that are used");

    void Delete(Variant v, int look = 0) => pocket.Delete(rig.Read(v), rig.Read(v).Book!.Looks[look]);
    void Add(string face)
    {
        var editor = new LookEditor(rig.Read(x).Book!, x, null);
        editor.Wear(face);
        pocket.Save(editor, false, () => { });
    }

    // ---- One thing after another ----

    void Scenes()
    {
        // The first look adds a group, and undoing it takes the group away again.
        rig.Look(x, "smile", true);
        string songs = GroupOf(x);
        Check(Groups().SequenceEqual(["Size", "Dance", "Steps", songs]) && pocket.Live[song].Look == "Smile", "a look in a group of its own");
        Same(start, "the first look", songs);

        // The stand-in has to trip over the same thing as Penumbra, or the rest would prove nothing.
        var with = File.ReadAllBytes(file);
        var fewer = ModMeta.Parse(with);
        fewer["Groups"]!.AsArray().RemoveAt(3);
        File.WriteAllBytes(file, ModMeta.Write(fewer));
        bool tripped = false;
        try { penumbra.Reload("Pack"); }
        catch (NullReferenceException) { tripped = true; }
        Check(tripped && !penumbra.Plays("Pack"), "a plain reload loses the mod");
        File.WriteAllBytes(file, with);
        penumbra.Reload("Pack");
        Same(start, "putting the file back", songs);

        // A look with an automatic name is renamed by every edit. Whoever wears it keeps wearing it, also after an undo.
        var again = new LookEditor(rig.Read(x).Book!, x, rig.Read(x).Book!.Looks[0].Key);
        again.Wear("grin");
        pocket.Save(again, true, () => { });
        rig.Fine("another face");
        Check(pocket.Live[song].Look == Faces.Label("grin"), "the new face: " + pocket.Live[song].Look);
        pocket.Undo(pocket.Notice!.Undo!);
        rig.Fine("undo the other face");
        Check(pocket.Live[song].Look == "Smile", "the first face is back on, not: " + pocket.Live[song].Look);
        Same(start, "undoing an edit", songs);

        pocket.Undo(pocket.History.First(h => h.Undoable));
        rig.Fine("undo the first look");
        Check(!Groups().Contains(songs) && pocket.Live[song] is { Look: "", Variant.Mod: "Pack" }, "the group is gone and the dance still plays");
        Same(start, "undoing the first look");

        // Deleting the only look, and bringing it back.
        rig.Look(x, "smile", true);
        penumbra.Noticed.Clear();
        Delete(x);
        rig.Fine("delete the only look");
        Check(!Groups().Contains(songs) && pocket.Live[song] is { Look: "", Variant.Mod: "Pack" } && penumbra.Noticed.Last().StartsWith("Pack on"), "deleted, and the dance still plays");
        Same(start, "deleting the only look");
        pocket.Undo(pocket.Notice!.Undo!);
        rig.Fine("bring it back");
        Check(Choose(songs, "Original", "Original", "Original"), "it is back, but nobody wears it");
        Same(start, "bringing it back", songs);

        // A group in the middle, with choices behind it that must not slip into its place.
        rig.Look(b, "wink_l", false);
        rig.Look(b, "bow", false);
        string bees = GroupOf(b);
        Check(Groups().SequenceEqual(["Size", "Dance", "Steps", songs, bees]), "two groups with looks");
        penumbra.Pick(all[0], "Pack", bees, 1);
        penumbra.Pick(all[1], "Pack", bees, 2);
        penumbra.Pick(all[2], "Pack", songs, 1);
        string two = Saved(songs);
        pocket.Refresh();
        rig.Fine("other choices");
        Delete(x);
        rig.Fine("delete from the middle");
        Same(two, "a group from the middle");
        Check(pocket.Live[bee].Look == Faces.Label("wink_l"), "the other look stays on");
        pocket.Undo(pocket.Notice!.Undo!);
        rig.Fine("back in the middle");
        Check(Groups().SequenceEqual(["Size", "Dance", "Steps", songs, bees]) && Choose(songs, "Original", "Original", "Original"), "back at its place without a choice of its own");
        Same(two, "a group back in the middle", songs);

        // Several looks at once: the last one of the song, and the first of two for the other dance.
        Sort();
        penumbra.Pick(all[1], "Pack", songs, 1);
        string rest = Saved(songs, bees), bow = Faces.Label("bow");
        pocket.Refresh();
        rig.Fine("after sorting");
        var made = pocket.Mods.Single(m => m.Dir == "Pack");
        pocket.Remove(made.Looks.Where(l => l.Name != bow).Select(l => (made, l)).ToArray());
        rig.Fine("remove several");
        Check(Groups().SequenceEqual([bees, "Size", "Dance", "Steps"]), "only the empty group goes");
        Check(Choose(bees, "Original", bow, "Original"), "who wore a look that is gone is back to the original");
        Same(rest, "removing several looks", bees);
        pocket.Undo(pocket.Notice!.Undo!);
        rig.Fine("bring all back");
        Check(Choose(bees, "Original", bow, "Original") && Choose(songs, "Original", "Original", "Original"), "each choice is at its own group");
        Same(rest, "bringing several back", songs, bees);
        Tidy("bringing several back");
        Console.WriteLine("Groups: looks added, edited, deleted, brought back, sorted and removed at once in three collections.");
    }

    // Puts the groups of the looks in front of the mod's own, as after sorting them in Penumbra.
    void Sort()
    {
        var sorted = ModMeta.Parse(File.ReadAllBytes(file));
        var groups = sorted["Groups"]!.AsArray();
        foreach (int at in new[] { 3, 4 }) { var group = groups[at]!; groups.RemoveAt(at); groups.Insert(0, group); }
        File.WriteAllBytes(file, ModMeta.Write(sorted));
        penumbra.Discover();
        Check(Groups()[2..].SequenceEqual(["Size", "Dance", "Steps"]), "sorted differently");
    }

    // The worst case for everything that goes wrong: every other group moves when a look comes or goes.
    void Sorted()
    {
        rig.Look(x, "smile", false);
        rig.Look(b, "wink_l", false);
        rig.Look(b, "bow", false);
        Sort();
        penumbra.Pick(all[1], "Pack", GroupOf(b), 2);
        foreach (int i in new[] { 0, 2 }) penumbra.Pick(all[i], "Pack", GroupOf(x), 1);
        pocket.Refresh();
        rig.Fine("after sorting");
    }

    // A pose that is replaced or taken out of the set loses its looks as well.
    void Poses()
    {
        var stand = rig.Find("Stand", "", Pose(1));
        string set = PoseSet.Name(1234, 801);
        foreach (int i in new[] { 1, 2, 3 })
        {
            pocket.Put(Pose(i), stand);
            rig.Fine("put pose " + i);
            rig.Look(pocket.Live[Pose(i)].Variant!, "smile", true);
        }
        Check(penumbra.Groups(set).Count == 3 && penumbra.Saved(all[0], set) == "on 1000 " + string.Join(", ", penumbra.Groups(set).Keys.Select(g => g + "=1")), "three poses with a look each");
        pocket.Put(Pose(1), Variant.Game(Pose(4)));
        rig.Fine("another pose in the first slot");
        Check(penumbra.Groups(set).Count == 2 && pocket.Live[Pose(1)].Variant!.Title == Variant.GameTitle && pocket.Live[Pose(2)].Look == "Smile" && pocket.Live[Pose(3)].Look == "Smile", "the others keep their look");
        pocket.TakeOut(Pose(2));
        rig.Fine("take the second out");
        Check(penumbra.Groups(set).Count == 1 && pocket.Live[Pose(3)].Look == "Smile", "the last one keeps its look");
        while (pocket.History.FirstOrDefault(h => h.Undoable && h.Mod == set) is { } last) { pocket.Undo(last); rig.Fine("undo " + last.What); }
        Check(penumbra.Groups(set).Count == 0 && penumbra.Saved(all[0], set) == "on 1000 " && penumbra.Plays(set), "back to the first pose");
        Check(rig.Game.Problems.Count == 0, "no problems: " + string.Join(" / ", rig.Game.Problems));
    }

    // ---- Trouble ----

    // Keeps the metadata to itself for a moment, as Penumbra does while it packs it.
    void Hold(int time)
    {
        var busy = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
        _ = Task.Delay(time).ContinueWith(_ => busy.Dispose());
    }

    void Rewrite(string? text)
    {
        var root = ModMeta.Parse(File.ReadAllBytes(file));
        root["LastWrite"] = DateTime.UtcNow;
        if (text != null) root["Description"] = text;
        File.WriteAllText(file, root.ToJsonString());
    }

    // Whatever goes wrong on the way, the mod ends up as it was: in its files, in the game and in every collection.
    void Failures()
    {
        // A change that leaves every group in place copies no settings, so nothing can fail there.
        void Try(string what, bool moves, Action act)
        {
            pocket.Refresh();
            rig.Fine("before " + what);
            var untouched = rig.Tree("Pack");
            string everything = Saved();
            foreach (var (how, trip, stumble, blind, lost, meanwhile) in new (string, int, int, int, bool, Action?)[]
            {
                ("a reload that fails halfway", 1, 0, 0, false, null), ("a collection that fails", 0, 1, 0, false, null), ("two reloads that fail", 2, 0, 0, true, null), ("a mod that cannot be read", 0, 0, 1, true, null),
                ("a file that is busy", 1, 0, 0, false, () => Hold(300)), ("a file that Penumbra saved again", 1, 0, 0, false, () => Rewrite(null))
            }.Where(f => moves || f.Item3 == 0))
            {
                act();
                (penumbra.Trip, penumbra.Stumble, penumbra.Blind, penumbra.Meanwhile) = (trip, stumble, blind, meanwhile);
                rig.Settle(what);
                Check((penumbra.Trip, penumbra.Stumble, penumbra.Blind, penumbra.Meanwhile) == (0, 0, 0, null), $"{what} runs into {how}");
                Check(pocket.Notice is { Tone: Tone.Bad } n && n.Text.Contains(lost ? "Press Rediscover Mods in Penumbra" : "taken back"), $"{what} with {how}: {pocket.Notice?.Text}");
                Check(rig.Same(untouched, "Pack"), $"{what} with {how} leaves the mod as it was");
                if (lost) penumbra.Discover();
                Same(everything, $"{what} with {how}");
                pocket.Dismiss();
                pocket.Refresh();
                rig.Fine("after " + how);
            }
        }
        string rest = Saved(GroupOf(x));
        Try("deleting", true, () => Delete(x));
        Try("renaming", false, () => pocket.Save(new(rig.Read(x).Book!, x, rig.Read(x).Book!.Looks[0].Key) { Name = "Happy", Named = true }, false, () => { }));
        string songs = GroupOf(x);
        Delete(x);
        rig.Fine("delete it after all");
        Try("undoing", true, () => pocket.Undo(pocket.History[0]));
        pocket.Undo(pocket.History[0]);
        rig.Fine("undo it after all");
        Same(rest, "undoing after all", songs);
        Tidy("undoing after all");
        Check(rig.Game.Problems.Count == 17, "only the problems made on purpose: " + string.Join(" / ", rig.Game.Problems));
        Console.WriteLine("Trouble: 17 changes that failed in Penumbra left everything as it was.");
    }

    // The file is in use by something else, for a moment or for good.
    void Locks()
    {
        string songs = GroupOf(x), rest = Saved(songs);
        var plain = rig.Tree("Pack");
        Hold(300);
        Add("cry");
        rig.Fine("add with a busy file");
        Hold(300);
        pocket.Undo(pocket.Notice!.Undo!);
        rig.Fine("undo with a busy file");
        Check(rig.Same(plain, "Pack"), "a busy file is waited for");
        Same(rest, "a busy file", songs);

        // What cannot be taken back is complete, and never at the cost of someone else's work.
        void Stuck(string what, Action act, Action meanwhile)
        {
            act();
            (penumbra.Trip, penumbra.Meanwhile) = (1, meanwhile);
            rig.Settle(what);
            Check(pocket.Notice is { Tone: Tone.Bad } n && n.Text.Contains("could not be taken back"), what + ": " + pocket.Notice?.Text);
            Same(rest, what, songs);
            Check(Used().IsSubsetOf(rig.Tree("Pack").Keys), what + " leaves every file that is used");
            pocket.Dismiss();
            pocket.Refresh();
            rig.Fine("after " + what);
        }
        FileStream? held = null;
        void Lock() => held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        int Looks() => rig.Read(x).Book!.Looks.Count;
        Stuck("a file that stays locked", () => Add("cry"), Lock);
        Check(Looks() == 2 && pocket.History[0].Undoable, "the new look is there, and can be undone");
        var full = rig.Tree("Pack");
        pocket.Undo(pocket.History[0]);
        rig.Settle("undo it too early");
        Check(pocket.Notice is { Tone: Tone.Bad } early && early.Text.StartsWith("Another program is using this mod") && rig.Same(full, "Pack"), "not while the file is locked: " + pocket.Notice?.Text);
        held!.Dispose();
        pocket.Undo(pocket.History[0]);
        rig.Fine("undo it once the file is free");
        Check(rig.Same(plain, "Pack"), "a locked file loses nothing");
        Add("cry");
        rig.Fine("add it again");
        Stuck("undoing with a file that stays locked", () => pocket.Undo(pocket.History[0]), Lock);
        held.Dispose();
        Check(Looks() == 1 && pocket.History[0].Undone, "the undo went through all the same");
        Stuck("an edit from outside", () => Add("cry"), () => Rewrite("edited"));
        Check(Looks() == 2 && ModMeta.Get(ModMeta.Parse(File.ReadAllBytes(file)), "Description") == "edited" && pocket.History[0] is { Undoable: false, Undone: false }, "both edits are there");
        Delete(x, 1);
        rig.Fine("delete it instead");
        Tidy("deleting it instead");
        Check(rig.Game.Problems.Count == 21, "only the problems made on purpose: " + string.Join(" / ", rig.Game.Problems));
        Console.WriteLine("Locks: a busy file is waited for, and one that stays locked or is edited meanwhile loses nothing.");
    }

    // ---- Any order of changes, with a failure now and then ----

    void AnyOrder()
    {
        // An edited look is the same one with another name, so everyone keeps wearing it.
        Dictionary<(string Group, string Name), string> Ids() => LookGroups().SelectMany(g => ModMeta.Options(g).Select(o => ((Name(g), Name(o)), ModMeta.Get(o, "Id")))).ToDictionary();
        var random = new Random(1);
        var y = rig.Find("Pack", "Y", song);
        int changed = 0, failed = 0, went = 0, followed = 0;
        for (int n = 0; n < 120; n++)
        {
            foreach (var id in all)
                foreach (var g in LookGroups())
                    if (random.Next(3) == 0) penumbra.Pick(id, "Pack", Name(g), (ulong)random.Next(ModMeta.Options(g).Count()));
            string[] looks = LookGroups().Select(Name).ToArray();
            string whole = Saved(), others = Saved(looks);
            var worn = all.Select(id => penumbra.State(id, "Pack")!.Options).ToArray();
            var ids = Ids();
            var v = new[] { x, y, b }[random.Next(3)];
            var book = rig.Read(v).Book!;
            var look = book.Looks.Count == 0 ? null : book.Looks[random.Next(book.Looks.Count)];
            var last = pocket.History.FirstOrDefault(h => h.Undoable);
            int what = random.Next(8);
            if (what < 2 || look == null && what < 7 || last == null && what == 7)
            {
                var editor = new LookEditor(book, v, null) { Named = true };
                editor.Wear(Faces.All[random.Next(Faces.All.Length)].Key);
                editor.Name = "Look " + n;
                pocket.Save(editor, false, () => { });
            }
            else if (what == 2) pocket.Save(new(book, v, look!.Key) { Name = "Look " + n, Named = true }, false, () => { });
            else if (what < 7) pocket.Delete(rig.Read(v), look!);
            else pocket.Undo(last!);
            bool fails = random.Next(4) == 0;
            if (fails) penumbra.Trip = 1;
            rig.Settle("change " + n);
            fails &= penumbra.Trip == 0;
            penumbra.Trip = 0;
            Check(pocket.Notice is { Tone: Tone.Bad } == fails, $"change {n}: {pocket.Notice?.Text}");
            pocket.Dismiss();
            Tidy("change " + n);
            if (fails) { failed++; Same(whole, "failed change " + n); continue; }
            changed++;
            var after = Ids();
            string[] now = LookGroups().Select(Name).ToArray();
            if (looks.Except(now).Any()) went++;
            Same(others, "change " + n, looks.Union(now).ToArray());
            for (int i = 0; i < all.Length; i++)
                foreach (var group in now)
                {
                    string old = worn[i].GetValueOrDefault(group)?.Single() ?? LookFiles.Original;
                    string want = after.FirstOrDefault(a => a.Key.Group == group && a.Value == ids.GetValueOrDefault((group, old))).Key.Name ?? LookFiles.Original;
                    if (want != old && want != LookFiles.Original) followed++;
                    Check(rig.Chosen(all[i], "Pack", group).SequenceEqual([want]), $"change {n}: {group} of collection {i} wore {old} and now wears {string.Join(", ", rig.Chosen(all[i], "Pack", group))} instead of {want}");
                }
        }
        Check(changed > 60 && failed > 10 && went > 8 && followed > 8, $"enough of everything: {changed} changed, {failed} failed, {went} groups went, {followed} followed a new name");
        Check(rig.Game.Problems.Count == failed, "only the problems made on purpose: " + string.Join(" / ", rig.Game.Problems));
        Console.WriteLine($"Order: {changed} changes in any order and {failed} that failed. {went} took a group along, and {followed} times a worn look got a new name.");
    }
}
