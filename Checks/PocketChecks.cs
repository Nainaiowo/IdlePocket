using IdlePocket;
using static Test;

// Everything a player can click, from the first scan to the last undo, with a stand-in for the game and Penumbra.
internal static class PocketChecks
{
    internal static void Run(Test t)
    {
        var dir = Directory.CreateTempSubdirectory("IdlePocket-app-");
        try { Run(t, dir.FullName); }
        finally { dir.Delete(true); }
    }

    static void Run(Test t, string temp)
    {
        string root = Rig.Root(temp);
        var slots = t.Slots(801);
        Slot song = slots.Single(s => s.Name == "Songbird"), bee = slots.Single(s => s.Name == "Bee's Knees");
        Slot Pose(Kind k, int i) => slots.Single(s => s.Kind == k && s.Index == i);
        var (one, two) = (Pose(Kind.Standing, 1), Pose(Kind.Standing, 2));
        byte[] loop = t.File(song.Loop), start = t.File(song.Intro!);
        Rig.Mod(temp, "Calm", new() { ["a.pap"] = loop }, new Dictionary<string, string> { [song.Loop] = "a.pap" });
        Rig.Mod(temp, "Party", new() { ["x.pap"] = loop, ["y.pap"] = loop, ["s.pap"] = start, ["bee.pap"] = t.File(bee.Loop) }, new Dictionary<string, string> { [bee.Loop] = "bee.pap" },
            new { Name = "Dance", Type = "Single", Priority = 0, Options = new[] { Rig.Option("Off", []), Rig.Option("X", new() { [song.Loop] = "x.pap", [song.Intro!] = "s.pap" }), Rig.Option("Y", new() { [song.Loop] = "y.pap" }) } });
        Rig.Mod(temp, "Stand", new() { ["p1.pap"] = t.File(one.Loop), ["p1s.pap"] = t.File(one.Intro!) }, new Dictionary<string, string> { [one.Loop] = "p1.pap", [one.Intro!] = "p1s.pap" });

        Rig.Mod(temp, "Twins", new() { ["one.pap"] = loop, ["two.pap"] = loop }, new Dictionary<string, string>(),
            new { Name = "Dance", Type = "Single", Priority = 0, Options = new[] { Rig.Option("Off", []), Rig.Option("Same", new() { [song.Loop] = "one.pap" }), Rig.Option("Same", new() { [song.Loop] = "two.pap" }) } });
        Rig.Mod(temp, "Broken", new() { ["loop.pap"] = new Pap(loop).WithMotion(LookChecks.Interleaved(.06f)).Save() }, new Dictionary<string, string> { [song.Loop] = "loop.pap" });

        using var rig = new Rig(t, slots, temp);
        var (game, penumbra, pocket) = (rig.Game, rig.Penumbra, rig.Pocket);
        penumbra.Enable(penumbra.Main, "Calm", true);
        penumbra.Rank(penumbra.Main, "Calm", 5);
        penumbra.Enable(penumbra.Other, "Party", true);

        pocket.Visible = true;
        rig.Until(() => pocket.Ready && !pocket.Loading, "the first scan");
        Check(pocket.Mods.Length == 5 && pocket.Live[song].Variant?.Mod == "Calm" && pocket.Live[bee].Variant is { IsGame: true } && pocket.Set is { Exists: false }, "what plays now");
        Check(pocket.Current == Pose(Kind.Standing, 0), "the current pose");

        // Turning on an option beats the mod in front of it and changes nothing else.
        var x = rig.Find("Party", "X", song);
        pocket.TurnOn(x);
        rig.Fine("turn on");
        Check(pocket.On(x) && penumbra.State(penumbra.Main, "Party") is { Enabled: true, Priority: 6 } && rig.Chosen(penumbra.Main, "Party", "Dance").SequenceEqual(["X"]), "the option wins");
        Check(rig.Chosen(penumbra.Other, "Party", "Dance").SequenceEqual(["Off"]) && game.Commands.Last() == "/songbird motion" && pocket.Notice!.Text.Contains("above Calm"), "other collections stay, and it plays: " + pocket.Notice!.Text);

        // Trying never touches a setting.
        var y = rig.Find("Party", "Y", song);
        pocket.Try(y);
        rig.Fine("try");
        Check(pocket.Trial?.Variant == y && penumbra.Temporary![song.Loop].EndsWith("y.pap") && rig.Chosen(penumbra.Main, "Party", "Dance").SequenceEqual(["X"]) && pocket.On(x), "trying");
        pocket.StopTrying();
        rig.Settle("stop");
        Check(penumbra.Temporary == null && pocket.Trial == null && pocket.On(x), "stopped");

        pocket.Try(y);
        rig.Fine("try again");
        Check(pocket.Trial is { Put: false }, "a dance is kept by turning it on");
        pocket.StopTrying();
        rig.Settle("stop again");
        pocket.Try(rig.Find("Stand", "", one), two);
        rig.Fine("try a pose elsewhere");
        Check(pocket.Trial is { Put: true } && penumbra.Temporary!.Count == 2 && !Directory.Exists(Path.Combine(root, PoseSet.Name(1234, 801))), "a pose is kept by putting it in the set");
        pocket.StopTrying();
        rig.Settle("stop the pose");

        // A new look, its preview and its name.
        var subject = rig.Read(x);
        var editor = new LookEditor(subject.Book!, x, null);
        Check(editor is { Mode: FaceMode.One, Changed: false, Issue: "Pick a face first." }, "an empty look");
        editor.Wear("smile");
        Check(editor is { Name: "Smile", Changed: true, Issue: null }, "it names itself");
        editor.SkipIntro = true;
        editor.Rename();
        Check(editor.Name == "Smile, no intro" && editor.Draft.Intro is { Off: true, Base: "smile" }, "a skipped intro");
        pocket.Preview(editor);
        rig.Fine("preview");
        Check(pocket.Trial is { Draft: true } && penumbra.Temporary!.Count == 2 && !Directory.Exists(Path.Combine(root, "Party", LookFiles.Folder)), "a preview leaves the mod alone");
        bool closed = false;
        pocket.Save(editor, true, () => closed = true);
        rig.Fine("save");
        Check(closed && pocket.Trial == null && pocket.Live[song] is { Look: "Smile, no intro" } && pocket.On(x) && pocket.Notice is { Undo: not null }, "saved and in use");
        subject = rig.Read(x);
        Check(subject.Book!.NameOf(subject.Book.Active) == "Smile, no intro", "the active look");
        // The button goes away when the mod has changed since.
        string party = Path.Combine(root, "Party", "meta.json");
        var saved = File.ReadAllBytes(party);
        var edited = ModMeta.Parse(saved);
        edited["Description"] = "edited";
        File.WriteAllBytes(party, ModMeta.Write(edited));
        pocket.Refresh();
        rig.Fine("an edit from outside");
        Check(pocket.Notice is { Undo: null }, "nothing to undo anymore");
        File.WriteAllBytes(party, saved);

        // Another look, used by the other collection only.
        editor = new(subject.Book, x, null);
        editor.Use(FaceMode.Several);
        Check(editor.Intro != null && editor.CanTime, "a timeline");
        editor.Loop!.Track = editor.Loop.Track with { Blocks = [] };
        editor.Loop.Spot = 30;
        editor.Wear("wink");
        Check(editor.Loop is { Picked: 0, Spot: null } && editor.Worn == "wink", "a face at a spot");
        editor.Loop.Picked = -1;
        editor.Wear("bow");
        Check(editor.Loop.Track.Base == "bow" && editor.Name == "Shut Eyes & Wink (Right)", "the rest of the time: " + editor.Name);
        pocket.Save(editor, false, () => { });
        rig.Fine("save another");
        string group = subject.Book.Group;
        penumbra.Choose(penumbra.Other, "Party", "Dance", ["X"]);
        penumbra.Choose(penumbra.Other, "Party", group, ["Shut Eyes & Wink (Right)"]);
        Check(pocket.Live[song].Look == "Smile, no intro", "saving alone changes nothing");
        subject = rig.Read(x);
        var smile = subject.Book!.Looks[0];
        editor = new(subject.Book, x, smile.Key);
        Check(editor is { Mode: FaceMode.One, One: "smile", SkipIntro: true, Changed: false, Issue: "Nothing changed yet." }, "it opens as it was saved");
        (editor.Name, editor.Named) = ("Happy", true);
        editor.Wear("happysmile");
        pocket.Save(editor, true, () => { });
        rig.Fine("change");
        Check(pocket.Live[song].Look == "Happy" && rig.Chosen(penumbra.Other, "Party", group).SequenceEqual(["Shut Eyes & Wink (Right)"]), "renamed in use");

        // Deleting the first look must not move the other collection to a different one.
        subject = rig.Read(x);
        pocket.Delete(subject, subject.Book!.Looks[0]);
        rig.Fine("delete");
        Check(pocket.Live[song].Look == "" && rig.Chosen(penumbra.Main, "Party", group).SequenceEqual(["Original"]) && rig.Chosen(penumbra.Other, "Party", group).SequenceEqual(["Shut Eyes & Wink (Right)"]), "deleting keeps other choices");
        pocket.Undo(pocket.Notice!.Undo!);
        rig.Fine("undo");
        Check(rig.Read(x).Book!.Looks.Count == 2 && rig.Chosen(penumbra.Other, "Party", group).SequenceEqual(["Shut Eyes & Wink (Right)"]), "undone");
        penumbra.Noticed.Clear();
        pocket.UseLook(rig.Read(x), rig.Read(x).Book!.Looks[1].Key);
        rig.Fine("use");
        Check(penumbra.Noticed.Count == 2 && penumbra.Noticed[1].StartsWith("Party on") && penumbra.Noticed[1].Contains("Shut Eyes & Wink (Right)"), "a sync plugin notices another look: " + string.Join(" / ", penumbra.Noticed));
        Check(pocket.Live[song].Look == "Shut Eyes & Wink (Right)", "another look");

        // A list that is a moment behind must not touch anything.
        subject = rig.Read(x);
        var gone = subject.Book!.Looks[0];
        var behind = new Subject(x) { Book = subject.Book };
        pocket.Delete(subject, gone);
        rig.Fine("delete once");
        var after = File.ReadAllBytes(Path.Combine(root, "Party", "meta.json"));
        foreach (var late in new System.Action[] { () => pocket.UseLook(behind, gone.Key), () => pocket.Delete(behind, gone) })
        {
            late();
            rig.Settle("late");
            Check(pocket.Notice is { Tone: Tone.Bad } n && n.Text.StartsWith("This look is not there") && pocket.Live[song].Look == "Shut Eyes & Wink (Right)", "a look that is gone: " + pocket.Notice?.Text);
            Check(File.ReadAllBytes(Path.Combine(root, "Party", "meta.json")).AsSpan().SequenceEqual(after), "nothing changes for a look that is gone");
        }
        pocket.Undo(pocket.History[0]);
        rig.Fine("bring it back");

        // Penumbra refusing a change leaves no trace.
        var before = File.ReadAllBytes(Path.Combine(root, "Party", "meta.json"));
        editor = new(rig.Read(x).Book!, x, null);
        editor.Wear("cry");
        penumbra.Refuse = true;
        pocket.Save(editor, true, () => throw new InvalidOperationException("the editor must stay open"));
        rig.Settle("refused");
        penumbra.Refuse = false;
        Check(pocket.Notice is { Tone: Tone.Bad } && File.ReadAllBytes(Path.Combine(root, "Party", "meta.json")).AsSpan().SequenceEqual(before), "a refused change is taken back");

        pocket.Settings.Share = false;
        penumbra.Noticed.Clear();
        pocket.TurnOff(x);
        rig.Fine("turn off");
        Check(penumbra.Noticed.Count == 0 && penumbra.State(penumbra.Main, "Party")!.Enabled, "without sharing the mod is not switched");
        pocket.Settings.Share = true;
        Check(rig.Chosen(penumbra.Main, "Party", "Dance").SequenceEqual(["Off"]) && pocket.Live[song].Variant?.Mod == "Calm", "off again");
        pocket.TurnOff(rig.Find("Calm", "", song));
        rig.Fine("turn off a mod");
        Check(penumbra.State(penumbra.Main, "Calm") is { Enabled: false } && pocket.Live[song].Variant is { IsGame: true }, "a mod without options is disabled");

        // Poses, starting without a set.
        var stand = rig.Find("Stand", "", one);
        pocket.Put(two, stand);
        rig.Fine("put");
        string set = PoseSet.Name(1234, 801);
        Check(penumbra.State(penumbra.Main, set) is { Enabled: true, Priority: 1000 } && penumbra.Places[set].StartsWith("mod testing/") && pocket.Live[two].Variant is { Title: "Stand" } mine && pocket.Mine(mine), "a pose in the set");
        rig.Until(() => game.Pose(Kind.Standing) == 2, "it walks through the poses");
        Check(game.Commands.Count(c => c == "/changepose") == 2, "only as often as needed");
        int redraws = penumbra.Redraws;
        pocket.Put(two, Variant.Game(Pose(Kind.Standing, 4)));
        rig.Fine("a game pose");
        Check(penumbra.Redraws == redraws + 1 && pocket.Live[two].Variant!.Title == Variant.GameTitle, "a pose of the game in another slot");
        pocket.Put(one, stand);
        rig.Fine("put again");
        pocket.TurnOn(stand);
        rig.Fine("the whole mod instead");
        Check(pocket.On(stand) && !pocket.Set!.Poses.ContainsKey(one.Loop) && pocket.Set.Poses.ContainsKey(two.Loop) && penumbra.State(penumbra.Main, "Stand")!.Priority == 0, "the set gives way without a priority fight");

        // The editor can stay open while its pose goes away.
        var copy = pocket.Live[two].Variant!;
        editor = new(rig.Read(copy).Book!, copy, null);
        editor.Wear("smile");
        pocket.TakeOut(two);
        rig.Fine("take it out while editing");
        foreach (var late in new System.Action[] { () => pocket.Preview(editor), () => pocket.Save(editor, true, () => throw new InvalidOperationException("saved a pose that is gone")) })
        {
            late();
            rig.Settle("late editor");
            Check(pocket.Notice is { Tone: Tone.Bad } n && n.Text.StartsWith("This animation is not ") && !n.Text.Contains(root) && pocket.Trial == null, "a pose that is gone: " + pocket.Notice?.Text);
        }
        pocket.Undo(pocket.History[0]);
        rig.Fine("bring the pose back");
        Check(pocket.Mine(pocket.Live[two].Variant!), "the pose is back");

        // The game's own dance gets a look through the set.
        pocket.Put(bee, Variant.Game(bee), true);
        rig.Fine("adopt");
        Check(pocket.EditNext == bee && pocket.Live[bee].Variant is { } own && pocket.Mine(own), "the game's own dance");
        editor = new(rig.Read(pocket.Live[bee].Variant!).Book!, pocket.Live[bee].Variant!, null);
        editor.Wear("wink_l");
        pocket.Save(editor, true, () => { });
        rig.Fine("save on the game's dance");
        Check(pocket.Live[bee].Look == "Wink (Left)" && pocket.EditNext == null, "a look on the game's own dance, and nothing else waits to open");
        pocket.TakeOut(bee);
        rig.Fine("take out");
        Check(pocket.Live[bee].Variant is { Mod: "Party" }, "taken out, so the mod behind it plays again");

        // Automatic names follow the faces, typed ones stay until they are reset.
        pocket.TurnOn(x);
        rig.Fine("on again");
        editor = new(rig.Read(x).Book!, x, null);
        editor.Wear("smile");
        pocket.Save(editor, true, () => { });
        rig.Fine("an automatic name");
        string Loaded(string name) => rig.Read(x).Book!.Looks.Single(l => l.Name == name).Key;
        int count = rig.Read(x).Book!.Looks.Count;
        editor = new(rig.Read(x).Book!, x, Loaded("Smile"));
        Check(editor is { Named: false, CanReset: false }, "a name from the choices is not a typed one");
        editor.Wear("wink_l");
        Check(editor is { Name: "Wink (Left)", Changed: true, Issue: null }, "the name follows an edit: " + editor.Name);
        pocket.Save(editor, true, () => { });
        rig.Fine("save over it");
        Check(rig.Read(x).Book!.Looks.Count == count && pocket.Live[song].Look == "Wink (Left)", "the edited look replaced the old one");
        editor = new(rig.Read(x).Book!, x, null);
        editor.Wear("smile");
        pocket.Save(editor, false, () => { });
        rig.Fine("the first name again");
        editor = new(rig.Read(x).Book!, x, Loaded("Happy"));
        Check(editor.Named, "a typed name");
        editor.Wear("cry");
        Check(editor is { Name: "Happy", CanReset: true }, "a typed name stays");
        editor.ResetName();
        Check(editor is { Named: false, Changed: true, Issue: null } && editor.Name.StartsWith(Faces.Label("cry")), "back to the automatic name: " + editor.Name);
        editor.Wear("bow");
        Check(editor.Name.StartsWith(Faces.Label("bow")), "and it follows again: " + editor.Name);

        // Bones that are far off get a fix of their own, on top of the look in use.
        var broken = rig.Find("Broken", "", song);
        Check(rig.Read(broken).Book!.Wrong.Single().Joint.Key == "waist" && !pocket.Settings.Ignores(broken), "a broken waist");
        pocket.TurnOn(broken);
        rig.Fine("the broken dance");
        pocket.Mend(rig.Read(broken));
        rig.Fine("mend");
        Check(pocket.Live[song].Look == "Fixed bones" && rig.Read(broken).Book!.Looks.Single() is { Fixes: ["waist"], Faces: null }, "the fix is a look and in use");
        editor = new(rig.Read(broken).Book!, broken, null);
        Check(editor.Fixes.SetEquals(["waist"]) && editor.Issue == "Pick a face first.", "a new look keeps the bones fixed");
        editor.Wear("smile");
        Check(editor.Name == "Smile, fixed bones" && editor.Draft.Fixes.Length == 1, "and says so: " + editor.Name);
        pocket.Undo(pocket.History[0]);
        rig.Fine("undo the fix");
        Check(pocket.Live[song].Look == "" && rig.Read(broken).Book!.Looks.Count == 0, "the original again");
        pocket.Settings.Ignore(broken);
        Check(Settings.Load(Path.Combine(temp, "settings.json")).Ignores(broken), "ignoring is remembered");
        pocket.TurnOn(x);
        rig.Fine("back to the party");

        // Several looks in two mods go at once.
        var calm = rig.Find("Calm", "", song);
        editor = new(rig.Read(calm).Book!, calm, null);
        editor.Wear("smile");
        pocket.Save(editor, false, () => { });
        rig.Fine("a look in another mod");
        var made = pocket.Mods.SelectMany(m => m.Looks.Select(l => (Mod: m, Look: l))).ToArray();
        Check(made.Single(m => pocket.Worn.Contains((m.Mod.Dir, m.Look.Group, m.Look.Name))) is { Mod.Dir: "Party" } worn && worn.Look.Name == pocket.Live[song].Look, "only the look in use is marked");
        Check(made.Length == count + 2 && made.All(m => m.Look.Where == "Songbird"), "all looks are listed");
        pocket.Remove(made.Where(m => m.Mod.Dir == "Party" && m.Look.Name != pocket.Live[song].Look).ToArray());
        rig.Fine("remove the unused ones");
        Check(pocket.Mods.Single(m => m.Dir == "Party").Looks.Single().Name == pocket.Live[song].Look && pocket.Notice!.Undo != null, "the one in use stays");
        pocket.Undo(pocket.Notice!.Undo!);
        rig.Fine("bring them back");
        Check(pocket.Mods.Single(m => m.Dir == "Party").Looks.Length == count + 1, "all back at once");
        pocket.Remove(pocket.Mods.SelectMany(m => m.Looks.Select(l => (m, l))).ToArray());
        rig.Fine("remove every look");
        Check(!Directory.Exists(Path.Combine(root, "Party", LookFiles.Folder)) && pocket.Mods.All(m => m.Looks.Length == 0) && pocket.Live[song] is { Look: "", Variant.Mod: "Party" }, "every look removed");
        // Penumbra always picks the first of two options with the same name.
        foreach (var twin in pocket.Mods.Single(m => m.Dir == "Twins").Variants)
        {
            pocket.TurnOn(twin);
            rig.Settle("turn on a twin");
            Check(twin.Loop == "one.pap" ? pocket.On(twin) && pocket.Notice is { Tone: Tone.Good } : pocket.Notice is { Tone: Tone.Bad } n && n.Text.Contains("another option"), "two options with one name: " + pocket.Notice?.Text);
        }
        // A preview that Penumbra has already forgotten is no reason to stop.
        pocket.Try(y);
        rig.Fine("one more try");
        penumbra.Gone = true;
        pocket.TurnOn(x);
        rig.Fine("turn on without ending the preview");
        Check(pocket.Trial == null && pocket.On(x), "the preview is over");
        penumbra.Gone = false;
        game.Posture = Kind.Chair;
        pocket.Play(one);
        Check(pocket.Notice!.Text == "Stand still to see it.", "a hint when the game cannot show it");
        game.Player = null;
        rig.Until(() => !pocket.Ready, "logging out");
        Check(pocket.Problem == "Log in first.", "logged out");
        Check(game.Problems.Count == 7, "only the problems made on purpose: " + string.Join(" / ", game.Problems));
        Console.WriteLine($"App: {pocket.History.Length} changes through turning on and off, trying, saving, renaming, deleting, undoing, bones, sharing, poses and refusals.");
    }
}
