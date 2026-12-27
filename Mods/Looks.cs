using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using static IdlePocket.ModMeta;

namespace IdlePocket;

// A look is one way to play an animation: its faces, its intro and its fixes. Looks are options of the mod itself,
// in a group whose first choice is always the original, so they work without this plugin.
internal static class LookFiles
{
    internal const string Folder = "IdlePocketFaces", Original = "Original", Prefix = "timeline-";

    internal static bool Managed(string file) => Paths.Canon(file).StartsWith(Folder + "\\", StringComparison.OrdinalIgnoreCase);
    // The name of the look a file belongs to.
    internal static string NameOf(ModMeta meta, string file)
        => meta.Groups.SelectMany(Options).FirstOrDefault(o => (o["Files"] as JsonObject)?.Any(f => f.Value != null && Paths.Same.Equals(Paths.Canon(f.Value.ToString()), Paths.Canon(file))) == true) is { } option ? Get(option, "Name") : "";

    // Every look a mod carries. where names the animation that a game path belongs to.
    internal static Made[] All(ModMeta meta, Func<string, string?> where)
        => meta.Groups.Where(IsLookGroup).SelectMany(g => Options(g).Skip(1).Select(o => new Made(Mark(g, o), Get(g, "Name"), Get(o, "Name"),
            (o["Files"] as JsonObject)?.Select(f => where(f.Key)).FirstOrDefault(w => w != null) ?? Get(g, "Name")))).ToArray();
    static string Mark(JsonObject group, JsonObject option) => $"{Get(group, "Id")}/{Get(option, "Id")}/{Get(option, "Name")}";

    // Takes these looks out of a mod again. An animation without any left loses its group too.
    internal static Change Remove(string folder, IReadOnlySet<string> marks)
    {
        var meta = ModMeta.Read(folder);
        var root = (JsonObject)meta.Root.DeepClone();
        var groups = root["Groups"]!.AsArray();
        var (files, names) = (new List<string>(), new List<string>());
        foreach (var group in Rows(groups).Where(IsLookGroup).ToArray())
        {
            foreach (var option in Options(group).Skip(1).Where(o => marks.Contains(Mark(group, o))).ToArray())
            {
                files.AddRange((option["Files"] as JsonObject)?.Select(f => Paths.Canon(f.Value?.ToString() ?? "")).Where(Managed) ?? []);
                names.Add(Get(option, "Name"));
                group["Options"]!.AsArray().Remove(option);
            }
            if (Options(group).Count() < 2) groups.Remove(group);
        }
        if (names.Count == 0) throw new IOException("These looks are not there anymore. The list is up to date now.");
        root["LastWrite"] = DateTime.UtcNow;
        return new(folder, meta.Name, names.Count == 1 ? $"Removed \"{names[0]}\"" : $"Removed {names.Count} looks", meta.Bytes, Write(root), [], Unused(root, files.Distinct(Paths.Same)));
    }

    // Looks that have another name than before. An edited look keeps its identity, so whoever wears it can follow it.
    internal static Dictionary<(string Group, string Name), string> Renamed(byte[] from, byte[] to)
    {
        static ILookup<string, (string Group, string Name)> Looks(byte[] meta) => Rows(Parse(meta)["Groups"]).Where(IsLookGroup)
            .SelectMany(g => Options(g).Where(o => Get(o, "Id") != "").Select(o => (Group: g, Option: o)))
            .ToLookup(x => Get(x.Group, "Id") + "/" + Get(x.Option, "Id"), x => (Get(x.Group, "Name"), Get(x.Option, "Name")), Paths.Same);
        var (before, after) = (Looks(from), Looks(to));
        var result = new Dictionary<(string, string), string>();
        // Two options with one identity cannot be told apart, so those stay with their names.
        foreach (var look in before)
            if (look.ToArray() is [var old] && after[look.Key].ToArray() is [var now] && now.Name != old.Name) result[old] = now.Name;
        return result;
    }

    // Files that nothing in the mod uses. A copied option may still use the same ones.
    internal static string[] Unused(JsonObject root, IEnumerable<string> files)
    {
        var used = Rows(root["Groups"]).SelectMany(g => Options(g).Concat(Rows(g["Containers"]))).Append(root["DefaultData"] as JsonObject)
            .SelectMany(o => (o?["Files"] as JsonObject)?.Select(f => Paths.Canon(f.Value?.ToString() ?? "")) ?? []).ToHashSet(Paths.Same);
        return files.Where(f => !used.Contains(f)).ToArray();
    }

    // Generated files are stored as folder, group, look, file name.
    internal static string KeyOf(string? file) => file != null && Paths.Canon(file).Split('\\') is { Length: 4 } part && Managed(file) ? part[2] : "";
    internal static string GroupOf(string file) => Paths.Canon(file).Split('\\') is { Length: 4 } part && Managed(file) ? part[1] : "";
    internal static bool IsLookGroup(JsonObject group)
        => Options(group).Skip(1).Any(o => o["Files"] is JsonObject files && files.Any(f => f.Value != null && Managed(f.Value.ToString())));
    // These names must never change: they connect saved looks to their animation.
    internal static Guid Id(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes("IdlePocket.Face.v1/" + name))[..16]);
    internal static Guid GroupId(ModMeta meta, string route, string file) => Id(meta.Id + "/" + route + "/" + Paths.Canon(file).ToLowerInvariant());

    // The mod's own animation behind a file that is playing.
    internal static string SourceOf(ModMeta meta, string route, string file)
        => !Managed(file) ? Paths.Canon(file)
            : meta.Sources(route).Select(s => s.File).OfType<string>().Distinct(Paths.Same).FirstOrDefault(f => GroupId(meta, route, f).ToString("N") == GroupOf(file))
                ?? throw new IOException("The animation behind this look is gone from the mod.");
}

// A look as it stands in a mod's file, for lists that do not need the animation. Mark tells it apart from all others in the mod.
internal sealed record Made(string Mark, string Group, string Name, string Where);

// An animation that can play once before the loop. The game's own has no file.
internal sealed record IntroChoice(string File, string Label, string Source, FaceTrack Original);

// What the mod itself does not know: the game's intro, a mod that supplies the intro instead, and what a healthy body looks like.
internal sealed record Around(byte[]? Intro, string? OtherMod, Body? Body);

// Fixes holds the joints a look puts back in place.
internal sealed record Look(string Key, string Name, FaceTrack? Faces, FaceTrack? Intro, string[] Fixes, bool Broken = false);

// What to put into a look. Null faces and a null intro keep what the animation came with.
internal sealed record LookDraft(string Name, FaceTrack? Faces, FaceTrack? Intro, string[] Fixes);

// All looks of one animation in one mod.
internal sealed class LookBook
{
    readonly ModMeta meta;
    readonly Guid groupId;
    readonly JsonObject? existing;
    readonly List<Source> sources;
    readonly Pap original;
    readonly byte[]? gameIntro;
    readonly Checkup? checkup;
    readonly Func<LookBook> again;
    bool introKnown;

    internal readonly string Folder, Mod, Loop, Group, Option;
    internal readonly Slot Slot;
    internal readonly List<Look> Looks = [];
    internal readonly Timing? Timing;
    // Joints the animation pulls out of place. Wrong are the ones that are hard to miss.
    internal Fault[] Faults => checkup?.Faults ?? [];
    internal IEnumerable<Fault> Wrong => Faults.Where(f => f.Off >= Body.Broken);
    // Set when the animation was made on the body of another race.
    internal int? MadeOn => checkup is { } c && c.Made != Slots.RaceOf(Slot.Loop) ? c.Made : null;
    internal readonly string? Problem;
    // The key of the look that is playing, or an empty string for the original.
    internal readonly string Active = "";
    // The first intro is the one playing now, unless a look has replaced it.
    internal readonly List<IntroChoice> Intros = [];
    internal string IntroNote { get; private set; } = "";

    // loop and intro are the files Penumbra plays now, relative to the mod folder.
    internal LookBook(string folder, Slot slot, string loop, string? intro, Around around)
    {
        (Folder, Slot, Mod) = (folder, slot, Path.GetFileName(folder));
        again = () => new(folder, slot, loop, intro, around);
        meta = ModMeta.Read(folder);
        sources = meta.Sources(slot.Loop);
        loop = Paths.Canon(loop);
        Loop = LookFiles.SourceOf(meta, slot.Loop, loop);
        var source = sources.FirstOrDefault(s => Paths.Same.Equals(s.File, Loop)) ?? throw new IOException("This animation is not part of the mod's options any more.");
        Option = source.Label;
        groupId = LookFiles.GroupId(meta, slot.Loop, Loop);
        existing = meta.Groups.SingleOrDefault(g => Get(g, "Id").Equals(groupId.ToString(), StringComparison.OrdinalIgnoreCase));
        Group = existing != null ? Get(existing, "Name") : NewName(source);
        original = Pap.Read(folder, Loop);
        try { checkup = around.Body?.Check(new(original.Motion), original.Main, Slots.RaceOf(slot.Loop)); }
        catch (Exception e) when (Pap.IsDamage(e)) { }
        try
        {
            _ = original.Timeline;
            Timing = original.Timing(slot.Loops ? "" : Convert.ToHexStringLower(SHA256.HashData(original.Motion))[..12]);
        }
        catch (Exception e) when (Pap.IsDamage(e)) { Problem = e.Message; }

        gameIntro = around.Intro;
        var playing = intro == null ? null : Paths.Canon(intro);
        Active = LookFiles.GroupOf(loop) is { Length: > 0 } ? LookFiles.KeyOf(loop)
            : playing != null && LookFiles.GroupOf(playing) == groupId.ToString("N") ? LookFiles.KeyOf(playing) : "";
        try { FindIntros(around, playing); }
        catch (IOException e) { Intros.Clear(); IntroNote = e.Message; }
        if (existing == null) return;
        var options = Options(existing).ToList();
        if (Get(existing, "Type") != "Single" || options.Count == 0 || Get(options[0], "Name") != LookFiles.Original || Map(options[0], slot.Loop) != null)
            throw new IOException("The looks of this animation were rearranged in Penumbra. Put \"Original\" back as the first choice to edit them here.");
        foreach (var option in options.Skip(1)) Looks.Add(Reopen(option));
        // While a look plays its own intro, Penumbra cannot say which one it replaced. The look itself can.
        if (!introKnown && Looks.Find(l => l.Key == Active)?.Intro is { } worn && Intros.FindIndex(i => i.Source == worn.Source) is > 0 and var at)
        {
            var first = Intros[at];
            Intros.RemoveAt(at);
            Intros.Insert(0, first);
        }
    }

    // The mod's settings and files with one of these looks, or the original, in place.
    internal Dictionary<string, string> Files(IReadOnlyDictionary<string, List<string>>? chosen, string optionId)
    {
        var settings = meta.SettingsFor(Slot.Loop, optionId, chosen);
        if (existing != null) settings[Group] = [LookFiles.Original];
        return meta.Files(settings);
    }

    // The same animation, read once more. Penumbra or the player may have changed the mod since.
    internal LookBook Again() => again();

    string NewName(Source source)
    {
        var taken = meta.Groups.Select(g => Get(g, "Name")).ToHashSet(Paths.Same);
        string name = Slot.Title + " look";
        string[] choices = [name, source.Label == "" ? name : name + " · " + source.Label, name + " · " + Slots.Race(Slots.RaceOf(Slot.Loop)), name + " · " + groupId.ToString("N")[..6]];
        return choices.First(c => !taken.Contains(c));
    }

    byte[] IntroBytes(string file) => file == "" ? gameIntro! : File.ReadAllBytes(Paths.Safe(Folder, file));

    void FindIntros(Around around, string? playing)
    {
        if (Slot.Intro == null) return;
        if (!Slot.PlaysIntro) { IntroNote = "The game never plays an intro for this emote."; return; }
        if (around.OtherMod != null) { IntroNote = "The intro comes from another mod: " + around.OtherMod; return; }
        bool ours = playing != null && LookFiles.Managed(playing);
        var entries = meta.Sources(Slot.Intro);
        // An intro that follows the same options as the loop is the only one that fits.
        string? matched = playing == null ? null : ours
            ? entries.FirstOrDefault(e => e.Signature == sources.First(s => Paths.Same.Equals(s.File, Loop)).Signature)?.File ?? entries.LastOrDefault(e => e.When == null)?.File
            : playing;
        if (matched != null && !Follows(entries, matched)) matched = null;
        var found = matched != null ? [(File: matched, Label: "The mod's intro")]
            : entries.Where(s => s.File != null).Select(s => (File: s.File!, Label: s.Label == "" ? "The mod's intro" : s.Label)).DistinctBy(s => s.File, Paths.Same).ToList();
        if (matched == null)
        {
            if (playing == null && gameIntro == null)
            {
                IntroNote = found.Count > 0 ? "The mod's intro is switched off in its settings." : "This animation has no intro.";
                return;
            }
            if (gameIntro != null) found.Add(("", "The game's intro"));
        }
        string current = matched ?? (ours ? "" : playing ?? "");
        introKnown = matched != null || !ours;
        foreach (var (file, label) in found.OrderByDescending(f => introKnown && Paths.Same.Equals(f.File, current)).Take(40))
        {
            try
            {
                var bytes = IntroBytes(file);
                string source = Convert.ToHexStringLower(SHA256.HashData(bytes))[..12];
                var pap = new Pap(bytes);
                if (pap.Timeline.Skipped)
                {
                    if (!introKnown || !Paths.Same.Equals(file, current)) continue;
                    IntroNote = "This mod already skips the intro.";
                    return;
                }
                if (Intros.All(i => i.Source != source) && pap.Timing(source) is { } timing) Intros.Add(new(file, label, source, timing.Original));
            }
            catch (Exception e) when (Pap.IsDamage(e)) { }
        }
        // Never offer a different animation in place of a playing one that cannot be changed.
        if (Intros.Count == 0 || introKnown && !Paths.Same.Equals(Intros[0].File, current)) { Intros.Clear(); IntroNote = "This intro is made in a way that cannot be changed."; }
    }

    bool Follows(List<Source> entries, string entry)
    {
        if (entries.Count == 0) return false;
        if (entries[^1].When == null && entries.All(x => Paths.Same.Equals(x.File, entry))) return true;
        return sources.Select(s => s.Signature).SequenceEqual(entries.Select(s => s.Signature))
            && sources.Zip(entries).Where(x => Paths.Same.Equals(x.First.File, Loop)).All(x => Paths.Same.Equals(x.Second.File, entry));
    }

    Look Reopen(JsonObject option)
    {
        string? loop = Map(option, Slot.Loop), intro = Slot.Intro == null ? null : Map(option, Slot.Intro);
        string name = Get(option, "Name"), key = LookFiles.KeyOf(loop) is { Length: > 0 } k ? k : LookFiles.KeyOf(intro);
        if (key == "") return new("?" + Get(option, "Id"), name, null, null, [], true);
        try
        {
            FaceTrack? faces = null, start = null;
            string[] fixes = [];
            if (loop != null)
            {
                var pap = Pap.Read(Folder, loop);
                // Looks from the first versions only stored the finished cues.
                if (!pap.Tracks[pap.Main].Data.AsSpan().SequenceEqual(original.Tracks[original.Main].Data)) faces = pap.Timeline.Saved() ?? pap.Timing()?.Original;
                if (Faults.Length > 0)
                {
                    var left = Body.Faults(new(pap.Motion), pap.Main, checkup!.Rest).Select(f => f.Joint.Key).ToHashSet();
                    fixes = Faults.Select(f => f.Joint.Key).Where(k => !left.Contains(k)).ToArray();
                }
            }
            if (intro != null)
            {
                var pap = Pap.Read(Folder, intro);
                start = pap.Timeline.Saved() ?? (Intros.Count > 0 ? pap.Timing(Intros[0].Source)?.Original : null);
            }
            return new(key, name, faces, start, fixes);
        }
        catch (Exception e) when (Pap.IsDamage(e)) { return new(key, name, null, null, [], true); }
    }

    internal string NameOf(string key) => key == "" ? LookFiles.Original : Looks.Find(l => l.Key == key)?.Name ?? key;

    internal string? NameIssue(string name, string? replace)
    {
        name = name.Trim();
        if (name.Length == 0) return "Give the look a name.";
        if (name.Length > 60 || name.Any(char.IsControl)) return "Use a name of up to 60 characters.";
        return Looks.Where(l => l.Key != replace).Select(l => l.Name).Append(LookFiles.Original).Contains(name, Paths.Same)
            ? "This animation already has a look with that name." : null;
    }

    internal string FreeName(string name, string? replace)
    {
        if (NameIssue(name, replace) == null) return name;
        for (int i = 2; ; i++) if (NameIssue(name + " " + i, replace) == null) return name + " " + i;
    }

    // Without changes the original intro keeps playing and still follows the mod's own options.
    internal bool KeepsIntro(FaceTrack? intro, string? replace)
        => intro == null || Intros.Count > 0 && intro.Recipe == Intros[0].Original.Recipe && (introKnown || Looks.Find(l => l.Key == replace) is { Intro: null });

    // The finished files of a look, by game path.
    internal Dictionary<string, byte[]> Render(LookDraft draft, string? replace = null)
    {
        var files = new Dictionary<string, byte[]>();
        if (draft.Faces != null || draft.Fixes.Length > 0)
        {
            var loop = original;
            if (draft.Faces != null) loop = loop.WithTimeline(loop.Timeline.Wear(draft.Faces));
            if (draft.Fixes.Length > 0) loop = loop.WithMotion(Body.Mend(new(loop.Motion), loop.Main, checkup!.Rest, draft.Fixes.ToHashSet()));
            files[Slot.Loop] = loop.Save();
        }
        if (!KeepsIntro(draft.Intro, replace))
        {
            var from = Intros.Find(i => i.Source == draft.Intro!.Source) ?? throw new IOException("The intro has changed. Open the look again.");
            var intro = new Pap(IntroBytes(from.File));
            files[Slot.Intro!] = intro.WithTimeline(intro.Timeline.Wear(draft.Intro!)).Save();
        }
        return files.Count > 0 ? files : throw new IOException("This look is the same as the original. Pick a face or a fix first.");
    }

    (JsonObject Root, JsonObject Group) Edit()
    {
        var root = (JsonObject)meta.Root.DeepClone();
        var groups = root["Groups"]!.AsArray();
        JsonObject group;
        if (existing == null)
        {
            group = new JsonObject
            {
                ["Type"] = "Single",
                ["Id"] = groupId.ToString(),
                ["Name"] = Group,
                ["Description"] = "Made with Idle Pocket. Original plays the animation as it came.",
                ["Priority"] = Math.Max(Rows(groups).Select(g => Number(g, "Priority")).DefaultIfEmpty(0).Max(), 1),
                ["Page"] = sources.First(s => Paths.Same.Equals(s.File, Loop)).Page,
                ["DefaultSettings"] = 0,
                ["Options"] = new JsonArray(new JsonObject { ["Name"] = LookFiles.Original, ["Id"] = LookFiles.Id(groupId + "/original").ToString() })
            };
            groups.Add(group);
        }
        else group = Rows(groups).Single(g => Get(g, "Id").Equals(groupId.ToString(), StringComparison.OrdinalIgnoreCase));
        if (Condition(sources, Loop) is { } condition) group["Condition"] = condition;
        else group.Remove("Condition");
        root["LastWrite"] = DateTime.UtcNow;
        return (root, group);
    }

    // The option keeps its identity and place, which leaves collections that already use it alone.
    internal Change Save(LookDraft draft, string? replace)
    {
        string name = draft.Name.Trim();
        if (NameIssue(name, replace) is { } issue) throw new IOException(issue);
        var rendered = Render(draft, replace);
        string key = LookFiles.Prefix + Convert.ToHexStringLower(SHA256.HashData([.. Encoding.UTF8.GetBytes(name + "\0"), .. rendered.Values.SelectMany(b => SHA256.HashData(b))]))[..12];
        if (Looks.Any(l => l.Key == key)) throw new IOException("Nothing changed since the last save.");
        var (root, group) = Edit();
        var options = group["Options"]!.AsArray();
        var files = new Dictionary<string, byte[]>(Paths.Same);
        var mappings = new JsonObject();
        foreach (var (route, bytes) in rendered)
        {
            string rel = Path.Combine(LookFiles.Folder, groupId.ToString("N"), key, Path.GetFileName(route));
            mappings[route] = rel;
            files.Add(rel, bytes);
        }
        if (replace == null)
        {
            // An edited look keeps its identity, so the one that belongs to this content can be taken.
            var taken = Options(group).Select(o => Get(o, "Id").ToLowerInvariant()).ToHashSet();
            var id = Enumerable.Range(0, taken.Count + 1).Select(i => LookFiles.Id(groupId + "/" + key + (i == 0 ? "" : "/" + i)).ToString()).First(i => !taken.Contains(i));
            options.Add(new JsonObject { ["Id"] = id, ["Name"] = name, ["Files"] = mappings });
            return new(Folder, meta.Name, $"Added \"{name}\" to {Slot.Title}", meta.Bytes, Write(root), files, []);
        }
        var option = Find(group, replace);
        var old = Owned(option, replace);
        option["Name"] = name;
        option["Files"] = mappings;
        return new(Folder, meta.Name, $"Changed \"{name}\" on {Slot.Title}", meta.Bytes, Write(root), files, LookFiles.Unused(root, old));
    }

    internal Change Delete(string key)
    {
        var (root, group) = Edit();
        var option = Find(group, key);
        string name = Get(option, "Name");
        var old = Owned(option, key);
        group["Options"]!.AsArray().Remove(option);
        if (Options(group).Count() < 2) root["Groups"]!.AsArray().Remove(group);
        return new(Folder, meta.Name, $"Deleted \"{name}\" from {Slot.Title}", meta.Bytes, Write(root), [], LookFiles.Unused(root, old));
    }

    JsonObject Find(JsonObject group, string key)
        => Options(group).Skip(1).FirstOrDefault(o => LookFiles.KeyOf(Map(o, Slot.Loop)) == key || LookFiles.KeyOf(Map(o, Slot.Intro)) == key || "?" + Get(o, "Id") == key)
            ?? throw new IOException("This look is gone from the mod.");

    static string[] Owned(JsonObject option, string key)
        => (option["Files"] as JsonObject)?.Select(f => Paths.Canon(f.Value?.ToString() ?? "")).Where(f => LookFiles.KeyOf(f) == key).ToArray() ?? [];

    internal string[] OptionNames(byte[] metadata)
        => Rows(Parse(metadata)["Groups"]).Where(g => Get(g, "Name") == Group).SelectMany(Options).Select(o => Get(o, "Name")).ToArray();
}
