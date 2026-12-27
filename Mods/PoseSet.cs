using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static IdlePocket.ModMeta;

namespace IdlePocket;

// Where a pose in the set came from.
internal sealed record PoseSource(string Mod, string Title, string Label, string From);

// The character's own mod. It holds a pose from any other mod, or from the game, in any slot of the same kind.
// Everything about it is stored in the mod itself, so there is no draft that could get out of step.
internal sealed class PoseSet
{
    internal const string Prefix = "IdlePocket_";
    const string Files = "poses", About = "source.json";
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    readonly ModMeta? meta;
    internal readonly string Folder;
    internal readonly Dictionary<string, PoseSource> Poses = new(Paths.Same);
    internal bool Exists => meta != null;
    internal string Dir => Path.GetFileName(Folder);

    internal static string Name(ulong character, int race)
        => Prefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"IdlePocket/{character}/{race}")))[..12];

    internal PoseSet(string root, string dir, string data, Slot[] slots)
    {
        Folder = Paths.Safe(root, dir);
        if (!File.Exists(Path.Combine(Folder, "meta.json"))) return;
        meta = ModMeta.Read(Folder);
        foreach (var slot in slots)
        {
            if (Map(meta.Root["DefaultData"], slot.Loop) is not { } file) continue;
            Poses[slot.Loop] = Source(Path.GetDirectoryName(file)!) ?? Earlier(data, dir, slot) ?? new("", "Saved pose", "", "");
        }
    }

    PoseSource? Source(string folder)
    {
        if (folder == "") return null;
        try { return JsonSerializer.Deserialize<PoseSource>(File.ReadAllText(Paths.Safe(Folder, Path.Combine(folder, About)))); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    // Sets from before 2.0 kept their list outside the mod.
    static PoseSource? Earlier(string data, string dir, Slot slot)
    {
        if (slot.Kind != Kind.Standing) return null;
        try
        {
            var pick = JsonNode.Parse(File.ReadAllText(Path.Combine(data, dir, "picks.json")))?["Assignments"]?[slot.Index];
            return pick == null ? null : new(Get(pick, "Directory"), Get(pick, "Title"), Get(pick, "Variant"), "");
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { return null; }
    }

    // A pose from another slot has to carry this slot's animation name.
    internal static Dictionary<string, byte[]> Fit(string root, Variant from, Slot to, Func<string, byte[]?> game)
    {
        string folder = from.IsGame ? "" : Paths.Safe(root, from.Mod);
        byte[] Game(string path) => game(path) ?? throw new IOException("The game has no animation for this pose.");
        var vanilla = new Pap(Game(to.Loop));
        Pap Open(string file) => from.IsGame ? new(Game(file)) : Pap.Read(folder, file);
        var files = new Dictionary<string, byte[]> { [to.Loop] = Open(from.Loop).Rename(vanilla.Tracks[vanilla.Main].Name, vanilla).Save() };
        // Most emotes name an intro the game does not have.
        if (to.Intro == null || !to.PlaysIntro) return files;
        var entry = Game(to.Intro);
        var start = new Pap(entry);
        // Without an entry of its own the pose uses the game's, so no other mod's entry plays before it.
        files[to.Intro] = from.Intro == null ? entry : Open(from.Intro).Rename(start.Tracks[start.Main].Name, start).Save();
        return files;
    }

    internal Change Put(Slot to, Variant from, IReadOnlyDictionary<string, byte[]> converted, string title)
    {
        var (root, map, retired) = Without(to);
        string hash = Convert.ToHexStringLower(SHA256.HashData(converted.Values.SelectMany(b => SHA256.HashData(b)).ToArray()))[..12];
        string folder = Path.Combine(Files, Path.GetFileNameWithoutExtension(to.Loop) + "-" + hash);
        var source = new PoseSource(from.Mod, from.Title, from.Label, from.Slot.Title);
        var files = new Dictionary<string, byte[]>(Paths.Same) { [Path.Combine(folder, About)] = JsonSerializer.SerializeToUtf8Bytes(source, Json) };
        foreach (var (route, bytes) in converted)
        {
            string rel = Path.Combine(folder, Path.GetFileName(route));
            files[rel] = bytes;
            map[route] = rel;
        }
        if (retired.Contains(files.Keys.Skip(1).First(), Paths.Same)) throw new IOException("This pose is already in place.");
        root["Name"] ??= title;
        Describe(root, to, source);
        return new(Folder, Get(root, "Name"), $"{to.Title} is now {from.Title}", meta?.Bytes, Write(root), files, retired);
    }

    internal Change Take(Slot slot)
    {
        if (!Poses.ContainsKey(slot.Loop)) throw new IOException("This pose is not in your set.");
        var (root, _, retired) = Without(slot);
        Describe(root, slot, null);
        return new(Folder, Get(root, "Name"), $"Took {slot.Title} out of your poses", meta!.Bytes, Write(root), [], retired);
    }

    // The set without one pose and without the looks made for it.
    (JsonObject Root, JsonObject Map, string[] Retired) Without(Slot slot)
    {
        var root = meta != null ? (JsonObject)meta.Root.DeepClone() : new JsonObject
        {
            ["FileVersion"] = 4,
            ["Identifier"] = Guid.NewGuid().ToString(),
            ["Author"] = "Chocomisu",
            ["Version"] = "1.0.0",
            ["Groups"] = new JsonArray()
        };
        root["LastWrite"] = DateTime.UtcNow;
        if (root["DefaultData"] is not JsonObject data) root["DefaultData"] = data = [];
        if (data["Files"] is not JsonObject map) data["Files"] = map = [];
        var retired = new List<string>();
        if (meta != null && Map(data, slot.Loop) is { } loop)
        {
            string id = LookFiles.GroupId(meta, slot.Loop, loop).ToString();
            foreach (var group in Rows(root["Groups"]).Where(g => Get(g, "Id").Equals(id, StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                retired.AddRange(Options(group).SelectMany(o => (o["Files"] as JsonObject)?.Select(f => Paths.Canon(f.Value!.ToString())) ?? []));
                root["Groups"]!.AsArray().Remove(group);
            }
            if (Path.GetDirectoryName(loop) is { Length: > 0 } folder) retired.Add(Path.Combine(folder, About));
        }
        foreach (var route in new[] { slot.Loop, slot.Intro }.OfType<string>())
        {
            if (Map(data, route) is { } file) retired.Add(file);
            foreach (var name in map.Select(f => f.Key).Where(k => Paths.Same.Equals(Paths.Canon(k), Paths.Canon(route))).ToArray()) map.Remove(name);
        }
        return (root, map, retired.Distinct(Paths.Same).ToArray());
    }

    void Describe(JsonObject root, Slot changed, PoseSource? source)
    {
        var lines = Poses.Where(p => !Paths.Same.Equals(p.Key, changed.Loop)).Select(p => (p.Key, p.Value)).ToList();
        if (source != null) lines.Add((changed.Loop, source));
        root["Description"] = "Poses chosen in Idle Pocket. Original animations by their respective creators.\n\n"
            + string.Join("\n", lines.OrderBy(l => l.Key, StringComparer.Ordinal).Select(l => Path.GetFileNameWithoutExtension(l.Key) + "  ·  " + l.Value.Title + (l.Value.Label == "" ? "" : "  ·  " + l.Value.Label)));
    }
}
