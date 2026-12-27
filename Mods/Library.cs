using System.Collections.Concurrent;
using System.Text.Json;

namespace IdlePocket;

// One animation a mod offers for a slot. A mod can offer many, each behind its own option.
internal sealed record Variant(string Mod, string Title, Slot Slot, string Group, string Option, string OptionId, string Loop, string? Intro)
{
    internal const string GameTitle = "Final Fantasy XIV";
    // The game's own animation, which has no mod.
    internal static Variant Game(Slot slot) => new("", GameTitle, slot, "", "", "", slot.Loop, slot.PlaysIntro ? slot.Intro : null);
    internal bool IsGame => Mod == "";
    internal string Label => Option == "" ? "" : Group == "" || Option.StartsWith(Group, StringComparison.OrdinalIgnoreCase) ? Option : Group + " / " + Option;
}

// Looks are the ones made here.
internal sealed record ModEntry(string Dir, string Title, Variant[] Variants, Made[] Looks);

// Finds every pose and emote in the installed mods. Unchanged mods are remembered between scans.
internal sealed class Library
{
    readonly ConcurrentDictionary<string, (DateTime Time, long Size, string Title, ModEntry Entry)> known = new(Paths.Same);
    Slot[]? slots;
    string root = "";

    internal ModEntry[] Scan(string root, IReadOnlyDictionary<string, string> mods, Slot[] slots)
    {
        if (this.root != root || !ReferenceEquals(this.slots, slots)) { known.Clear(); this.root = root; this.slots = slots; }
        var routes = new Dictionary<string, (Slot Slot, bool Intro)>(Paths.Same);
        foreach (var slot in slots)
        {
            routes[slot.Loop] = (slot, false);
            if (slot.Intro != null) routes.TryAdd(slot.Intro, (slot, true));
        }
        return mods.Where(m => !m.Key.StartsWith(PoseSet.Prefix, StringComparison.OrdinalIgnoreCase))
            .AsParallel().WithDegreeOfParallelism(3).Select(m => Read(root, m.Key, m.Value, routes)).OfType<ModEntry>()
            .Where(m => m.Variants.Length > 0).OrderBy(m => m.Title, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    ModEntry? Read(string root, string dir, string title, Dictionary<string, (Slot Slot, bool Intro)> routes)
    {
        try
        {
            string folder = Paths.Safe(root, dir);
            var file = new FileInfo(Path.Combine(folder, "meta.json"));
            if (!file.Exists) return null;
            if (known.TryGetValue(dir, out var old) && old.Time == file.LastWriteTimeUtc && old.Size == file.Length && old.Title == title) return old.Entry;
            var bytes = Paths.Read(file.FullName);
            var looks = bytes.AsSpan().IndexOf("IdlePocketFaces"u8) < 0 ? [] : LookFiles.All(new(bytes), path => routes.TryGetValue(path.Replace('\\', '/'), out var at) ? at.Slot.Title : null);
            var entry = new ModEntry(dir, title, Find(folder, dir, title, bytes, routes), looks);
            known[dir] = (file.LastWriteTimeUtc, file.Length, title, entry);
            return entry;
        }
        // A broken mod is simply not offered. Penumbra reports those itself.
        catch (Exception e) when (Pap.IsDamage(e) || e is JsonException or UnauthorizedAccessException) { return null; }
    }

    static Variant[] Find(string folder, string dir, string title, byte[] bytes, Dictionary<string, (Slot Slot, bool Intro)> routes)
    {
        if (bytes.AsSpan().IndexOf("bt_common"u8) < 0) return [];
        using var json = JsonDocument.Parse(bytes.AsMemory(bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[239, 187, 191]) ? 3 : 0));
        var hits = new List<(string Group, string Option, string Id, Slot Slot, bool Intro, string File)>();
        void Visit(JsonElement option, string group, string name, string id)
        {
            if (!option.TryGetProperty("Files", out var files) || files.ValueKind != JsonValueKind.Object) return;
            foreach (var file in files.EnumerateObject())
                if (routes.TryGetValue(file.Name.Replace('\\', '/'), out var at) && file.Value.GetString() is { } path && !LookFiles.Managed(path) && File.Exists(Paths.Safe(folder, path)))
                    hits.Add((group, name, id, at.Slot, at.Intro, Paths.Canon(path)));
        }
        if (json.RootElement.TryGetProperty("DefaultData", out var basic) && basic.ValueKind == JsonValueKind.Object) Visit(basic, "", "", "");
        if (json.RootElement.TryGetProperty("Groups", out var groups) && groups.ValueKind == JsonValueKind.Array)
            foreach (var group in groups.EnumerateArray())
                if (group.TryGetProperty("Options", out var options) && options.ValueKind == JsonValueKind.Array)
                    foreach (var option in options.EnumerateArray())
                        Visit(option, Name(group), Name(option), option.TryGetProperty("Id", out var id) ? id.ToString() : "");
        var intros = hits.Where(h => h.Intro).ToLookup(h => h.Slot);
        return hits.Where(h => !h.Intro).Select(h =>
        {
            // The intro of the same option fits best, then the mod's base files, then the only one there is.
            var near = intros[h.Slot].ToArray();
            string? intro = near.FirstOrDefault(i => i.Id == h.Id && i.Option == h.Option).File ?? near.FirstOrDefault(i => i.Option == "").File;
            if (intro == null && near.Select(i => i.File).Distinct(Paths.Same).Count() == 1) intro = near[0].File;
            return new Variant(dir, title, h.Slot, h.Group, h.Option, h.Id, h.File, intro);
        }).ToArray();
    }
    static string Name(JsonElement e) => e.TryGetProperty("Name", out var name) ? name.ToString() : "";
}
