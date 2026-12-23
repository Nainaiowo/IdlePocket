using System.Text.Json;
namespace IdlePocket;

internal record Pick(string Directory, string Title, string Variant, int Slot, string Loop, string? Start, string Face = "", string Id = "")
{
    public string Summary => $"{Title}  /  {Variant}";
}
internal record Source(string Dir, string Title, List<Pick> Choices, string Issue = "");
internal static class Library
{
    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    internal static string Label(int slot) => slot == 0 ? "Default" : $"Pose {slot}";
    internal static string Safe(string parent, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':')) throw new IOException("Invalid relative mod path.");
        string dest = Path.GetFullPath(parent);
        foreach (var part in relative.Split('/', '\\'))
        {
            if (part is "" or "." or ".." || part.TrimEnd(' ', '.') != part) throw new IOException("Invalid relative mod path.");
            dest = Path.Combine(dest, part);
            if ((File.Exists(dest) || Directory.Exists(dest)) && (File.GetAttributes(dest) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked mod files cannot be copied.");
        }
        return dest;
    }
    internal static Source Read(string root, string dir, string title, int race, Dance[]? dances = null)
    {
        var found = new List<Pick>();
        try
        {
            string folder = Safe(root, dir);
            var path = Safe(folder, "meta.json");
            if (!File.Exists(path)) return new(dir, title, found, "No Penumbra metadata found.");
            byte[] b = File.ReadAllBytes(path);
            if (dances == null && b.AsSpan().IndexOf("pose0"u8) < 0 && b.AsSpan().IndexOf("idle.pap"u8) < 0) return new(dir, title, found);
            if (dances != null && b.AsSpan().IndexOf("emote"u8) < 0 && b.AsSpan().IndexOf("Emote"u8) < 0 && b.AsSpan().IndexOf("EMOTE"u8) < 0) return new(dir, title, found);
            using var doc = JsonDocument.Parse(b.AsMemory(b.AsSpan().StartsWith(new byte[] { 239, 187, 191 }) ? 3 : 0));
            var meta = doc.RootElement;
            var routes = new Dictionary<string, (int slot, bool entry)>(StringComparer.OrdinalIgnoreCase);
            for (int slot = 0; slot < (dances?.Length ?? 7); slot++)
            {
                if (dances == null)
                {
                    routes[Pap.Route(race, slot, false)] = (slot, false);
                    if (slot > 0) routes[Pap.Route(race, slot, true)] = (slot, true);
                }
                else
                {
                    var dance = dances[slot];
                    routes[dance.Route()] = (slot, false);
                    if (dance.StartKey != null) routes[dance.Route(true)] = (slot, true);
                }
            }
            var hits = new List<(string group, string label, string id, int slot, bool entry, string file)>();
            void Visit(JsonElement op, string group, string name)
            {
                if (!op.TryGetProperty("Files", out var files) || files.ValueKind != JsonValueKind.Object) return;
                foreach (var file in files.EnumerateObject())
                {
                    if (!routes.TryGetValue(file.Name.Replace('\\', '/'), out var r)) continue;
                    string? v = file.Value.GetString();
                    if (v != null && !ExpressionOptions.Managed(v) && File.Exists(Safe(folder, v))) hits.Add((group, name, op.TryGetProperty("Id", out var id) ? id.ToString() : "base", r.slot, r.entry, v));
                }
            }
            if (meta.TryGetProperty("DefaultData", out var def) && def.ValueKind == JsonValueKind.Object) Visit(def, "", "Base");
            if (meta.TryGetProperty("Groups", out var groups)) foreach (var g in groups.EnumerateArray())
                {
                    string heading = g.GetProperty("Name").ToString();
                    if (!g.TryGetProperty("Options", out var opts)) continue;
                    foreach (var o in opts.EnumerateArray()) Visit(o, heading, heading + " / " + o.GetProperty("Name"));
                }
            foreach (var h in hits.Where(x => !x.entry))
            {
                var entries = hits.Where(x => x.entry && x.slot == h.slot).ToArray();
                var matching = entries.FirstOrDefault(x => x.id == h.id).file;
                matching ??= entries.FirstOrDefault(x => x.id == "base").file;
                if (matching == null && entries.Select(x => x.file).Distinct().Count() == 1) matching = entries[0].file;
                string label = dances == null ? Label(h.slot) : dances[h.slot].Name;
                found.Add(new(dir, title, label + "  ·  " + h.label, h.slot, h.file, matching, "", h.id));
            }
            return new(dir, title, found, found.Count == 0 ? (dances == null ? "No matching standing loops for this character model." : "No matching dances for this character model.") : "");
        }
        catch (Exception ex) { return new(dir, title, [], ex.Message); }
    }
    internal static Source[] Scan(string root, Dictionary<string, string> mods, int race, Dance[]? dances = null)
    {
        return mods.Where(x => !x.Key.StartsWith("IdlePocket_", StringComparison.OrdinalIgnoreCase))
            .AsParallel().WithDegreeOfParallelism(3).Select(x => Read(root, x.Key, x.Value, race, dances))
            .OrderBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
internal record Sheet(Guid Id, Pick?[] Assignments)
{
    internal static Sheet Empty() => new(Guid.NewGuid(), new Pick?[7]);
}
internal record Package(string Stage, string Folder, string Name, Sheet Sheet, int Race);
internal static class Builder
{
    internal static Package Build(string root, string parent, string folder, Sheet sheet, int race, Dictionary<string, byte[]> vanilla)
    {
        if (sheet.Assignments.Length != 7 || !sheet.Assignments.Any(p => p != null)) throw new InvalidOperationException("Choose a standing idle first.");
        string stage = Path.Combine(parent, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(stage);
        var files = new Dictionary<string, string>(); var lines = new List<string>();
        string title = "Idle Pocket • " + folder[^6..];
        Pap? resident = sheet.Assignments[0] is { Slot: > 0 } ? new Pap(vanilla[Pap.Route(race, 0, false)]) : null;
        for (int slot = 0; slot < 7; slot++)
        {
            var pick = sheet.Assignments[slot]; if (pick == null) continue;
            try
            {
                var current = Library.Read(root, pick.Directory, pick.Title, race).Choices;
                if (!current.Contains(pick with { Face = "" })) throw new IOException("Rescan and reselect this variant. Its source changed or was removed.");
                string src = Library.Safe(root, pick.Directory);
                foreach (bool start in slot == 0 ? new[] { false } : new[] { false, true })
                {
                    string route = Pap.Route(race, slot, start);
                    string? asset = start ? pick.Start : pick.Loop;
                    byte[] data;
                    if (asset == null)
                    {
                        data = vanilla[route];
                        if (pick.Face != "") data = new Pap(data).MoveTo(slot, slot, true, pick.Face, null);
                    }
                    else
                    {
                        var file = Library.Safe(src, asset);
                        if (new FileInfo(file).Length > 128L * 1024 * 1024) throw new IOException("Animation is larger than 128 MB.");
                        data = new Pap(File.ReadAllBytes(file)).MoveTo(pick.Slot, slot, start, pick.Face, resident);
                    }
                    var dst = Path.GetFileName(route);
                    File.WriteAllBytes(Path.Combine(stage, dst), data); files.Add(route, dst);
                }
                lines.Add(Library.Label(slot) + "  ·  " + pick.Summary + "  ·  " + Pap.Faces[pick.Face]);
            }
            catch (Exception ex) { throw new InvalidDataException(Library.Label(slot) + " — " + pick.Title + " — " + ex.Message, ex); }
        }
        var meta = new
        {
            FileVersion = 4,
            Identifier = sheet.Id,
            LastWrite = DateTime.UtcNow,
            Name = title,
            Author = "Chocomisu",
            Version = "1.0.0",
            Description = "Standing idles chosen in Idle Pocket. Original animations by their respective creators.\n\n" + string.Join("\n", lines),
            DefaultData = new { Files = files },
            Groups = Array.Empty<object>()
        };
        File.WriteAllText(Path.Combine(stage, "meta.json"), JsonSerializer.Serialize(meta, Library.Json));
        string previous = Library.Safe(root, folder);
        var home = Path.GetDirectoryName(parent);
        if (Directory.Exists(previous) && !string.IsNullOrEmpty(home) && File.Exists(Library.Safe(home, "picks.json")))
            ExpressionOptions.CarryForward(previous, stage, race, Output.Load(home), sheet);
        return new(stage, folder, title, sheet, race);
    }
}
