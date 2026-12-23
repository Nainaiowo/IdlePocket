using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IdlePocket;

// All routing is native to the owning Penumbra mod. No temporary or collection-wide overrides.
internal sealed record FaceTarget(string Folder, int Race, int Slot, string Loop, string? Start, Dance? Dance = null);
internal sealed record FaceEdit(FaceTarget Target, byte[] Before, byte[] After, string Group,
    Dictionary<string, byte[]> Files, string[] Options);
internal sealed class ExpressionOptions
{
    const string Prefix = "IdlePocketFaces";
    static readonly StringComparer Eq = StringComparer.OrdinalIgnoreCase;
    static string Canon(string s) => s.Replace('/', '\\');
    static Guid Id(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes("IdlePocket.Face.v1/" + name))[..16]);
    static string Get(JsonNode? node, string key) => node?[key]?.ToString() ?? "";
    static int Number(JsonNode? n, string key) => n?[key]?.GetValue<int>() ?? 0;
    static IEnumerable<JsonObject> Rows(JsonNode? n) => n is JsonArray a ? a.OfType<JsonObject>() : [];
    static string? Map(JsonNode? op, string route, string key = "Files")
    {
        if (op?[key] is JsonObject files)
            foreach (var kv in files)
                if (Eq.Equals(Canon(kv.Key), Canon(route))) return Canon(kv.Value!.GetValue<string>());
        return null;
    }
    internal static bool Managed(string value) => Canon(value).StartsWith(Prefix + "\\", StringComparison.OrdinalIgnoreCase);
    static byte[] Read(string folder, string rel)
    {
        string path = Library.Safe(folder, rel);
        if (new FileInfo(path).Length > 128L * 1024 * 1024) throw new IOException("Animation is too large.");
        return File.ReadAllBytes(path);
    }
    static JsonObject Load(byte[] bytes)
    {
        var m = JsonNode.Parse(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'))!.AsObject();
        if (Number(m, "FileVersion") != 4 || !Guid.TryParse(Get(m, "Identifier"), out _))
            throw new IOException("This mod needs Penumbra v4 metadata.");
        m["Groups"] ??= new JsonArray();
        return m;
    }
    sealed record SourceRoute(string? File, JsonNode? When, string Label, int Page);
    // Penumbra visits higher group priorities first, later groups win ties.
    // Within Multi, higher option priorities win and earlier options win ties.
    static List<SourceRoute> Sources(JsonObject m, string route)
    {
        var result = new List<SourceRoute>();
        foreach (var group in Rows(m["Groups"]).Reverse().OrderByDescending(g => Number(g, "Priority")))
        {
            foreach (var option in Rows(group["Options"]).OrderByDescending(o => Get(group, "Type") == "Multi" ? Number(o, "Priority") : 0))
            {
                string? file = Map(option, route);
                if (file != null && Managed(file)) continue;
                if (file == null && Map(option, route, "FileSwaps") == null) continue;
                if (Get(group, "Type") is not ("Single" or "Multi") || !Guid.TryParse(Get(option, "Id"), out var id) || id == Guid.Empty)
                    throw new IOException("Unsupported animation option. The mod was left alone.");
                JsonNode? when = new JsonObject { ["Type"] = "Setting", ["Setting"] = id.ToString() };
                when = Join("And", new[] { when, group["Condition"], option["Condition"] }.OfType<JsonNode>());
                result.Add(new(file, when, Get(option, "Name"), Number(group, "Page")));
            }
            if (Rows(group["Containers"]).Any(o => Map(o, route) != null || Map(o, route, "FileSwaps") != null))
                throw new IOException("Combined animation groups cannot safely be changed.");
        }
        if (Map(m["DefaultData"], route) is { } baseFile) result.Add(new(baseFile, null, "", 0));
        return result;
    }
    static JsonNode? Join(string type, IEnumerable<JsonNode> terms)
    {
        var nodes = terms.Select(n => n.DeepClone()).ToArray();
        return nodes.Length switch { 0 => null, 1 => nodes[0], _ => new JsonObject { ["Type"] = type, ["Conditions"] = new JsonArray(nodes) } };
    }
    // If an earlier enabled option supplies a different file, it must still win.
    static JsonNode? Condition(List<SourceRoute> sources, string file)
    {
        // Group competing settings at one level. A nested And per option exceeds the
        // JSON depth limit for large dance packs with dozens of competing variants.
        var winners = new List<JsonNode>();
        var blockers = new List<JsonNode>();
        foreach (var s in sources)
        {
            if (!Eq.Equals(s.File, file))
            {
                if (s.When != null) blockers.Add(s.When);
                continue;
            }
            var any = Join("Or", blockers);
            var none = any == null ? null : new JsonObject { ["Type"] = "Not", ["Condition"] = any };
            var branch = Join("And", new[] { s.When, none }.OfType<JsonNode>());
            if (branch == null) return null;
            winners.Add(branch);
        }
        return Join("Or", winners);
    }
    static string Signature(SourceRoute s) => s.When?.ToJsonString() ?? "base";
    static bool EntryMatches(List<SourceRoute> loops, List<SourceRoute> entries, string loop, string entry)
    {
        if (entries.Count == 0) return false;
        if (entries.Last().When == null && entries.All(x => Eq.Equals(x.File, entry))) return true;
        return loops.Select(Signature).SequenceEqual(entries.Select(Signature))
            && loops.Zip(entries).Where(x => Eq.Equals(x.First.File, loop)).All(x => Eq.Equals(x.Second.File, entry));
    }

    readonly byte[] before;
    readonly JsonObject meta;
    readonly Guid groupId;
    readonly string route, entryRoute;
    readonly JsonObject? existing;
    readonly List<SourceRoute> sources;
    internal readonly FaceTarget Target;
    internal readonly string Active, Group, Variant, Native;
    internal readonly List<string> Added = [];
    internal readonly long PairBytes;

    internal ExpressionOptions(FaceTarget input)
    {
        before = Read(input.Folder, "meta.json");
        meta = Load(before);
        route = input.Dance?.Route() ?? Pap.Route(input.Race, input.Slot, false);
        entryRoute = input.Dance is { StartKey: null } ? "" : input.Dance?.Route(true) ?? Pap.Route(input.Race, input.Slot, true);
        sources = Sources(meta, route);
        var loop = Canon(input.Loop);
        Active = "";
        if (Managed(loop))
        {
            var owner = Rows(meta["Groups"]).Single(g => Rows(g["Options"]).Any(o => Eq.Equals(Map(o, route), loop)));
            Active = Pap.Faces.Single(f => f.Value == Get(Rows(owner["Options"]).Single(o => Eq.Equals(Map(o, route), loop)), "Name")).Key;
            loop = sources.Select(x => x.File).OfType<string>().Distinct(Eq).Single(f => GroupId(f).ToString() == Get(owner, "Id").ToLowerInvariant());
        }
        var src = sources.FirstOrDefault(x => Eq.Equals(x.File, loop)) ?? throw new IOException("This file is not owned by a supported animation option. Refresh and try again.");
        loop = src.File!;
        groupId = GroupId(loop);
        existing = Rows(meta["Groups"]).SingleOrDefault(x => Get(x, "Id").Equals(groupId.ToString(), StringComparison.OrdinalIgnoreCase));
        Variant = src.Label;
        var same = Rows(meta["Groups"]).Select(g => Get(g, "Name")).ToHashSet(Eq);
        Group = "Expression · " + (input.Dance?.Name ?? Library.Label(input.Slot)) + " · c" + input.Race.ToString("0000");
        if (Variant.Length > 0) Group += " · " + Variant;
        if (existing != null)
        {
            Group = Get(existing, "Name");
            var opts = Rows(existing["Options"]).ToList();
            if (Get(existing, "Type") != "Single" || opts.Count < 2 || Get(opts[0], "Name") != "Original" || Map(opts[0], route) != null)
                throw new IOException("The expression group was manually changed. Check its options.");
            foreach (var option in opts.Skip(1))
            {
                var key = Pap.Faces.Single(f => f.Value == Get(option, "Name")).Key;
                if (key == "" || !Managed(Map(option, route) ?? "")) throw new IOException("Unexpected expression option.");
                Added.Add(key);
            }
        }
        else if (same.Contains(Group)) Group += " · " + groupId.ToString("N")[..6];
        var entry = input.Dance is { StartKey: null } || input.Slot == 0 ? null : input.Start;
        if (entry != null && Managed(entry)) entry = Sources(meta, entryRoute).FirstOrDefault(x => Signature(x) == Signature(src))?.File
            ?? Map(meta["DefaultData"], entryRoute);
        if (entry != null && !EntryMatches(sources, Sources(meta, entryRoute), loop, Canon(entry))) entry = null;
        var pap = Read(input.Folder, loop);
        Native = input.Dance == null ? new Pap(pap).OriginalExpression() : new Pap(pap).DanceFace();
        if (entry != null && input.Dance != null)
        {
            // An entry can be a prop-only timeline without its own body motion.
            try { _ = new Pap(Read(input.Folder, entry)).DanceFace(); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException)
            {
                entry = null;
            }
        }
        Target = input with { Loop = loop, Start = entry };
        PairBytes = pap.Length + (entry == null ? 0 : new FileInfo(Library.Safe(input.Folder, entry)).Length);
    }
    Guid GroupId(string file) => Id(Get(meta, "Identifier").ToLowerInvariant() + "/" + route + "/" + Canon(file).ToLowerInvariant());
    internal FaceEdit Prepare(IEnumerable<string> choices)
    {
        var add = choices.Distinct().Except(Added).ToList();
        if (add.Count == 0 || add.Any(f => f == "" || !Pap.Faces.ContainsKey(f))) throw new IOException("Choose a new expression first.");
        if (PairBytes * add.Count > 512L * 1024 * 1024) throw new IOException("Add fewer expressions at once for this large animation.");
        var dst = (JsonObject)meta.DeepClone();
        var groups = dst["Groups"]!.AsArray();
        JsonObject g;
        if (existing == null)
        {
            var priority = Rows(groups).Select(x => Number(x, "Priority")).DefaultIfEmpty(0).Max();
            g = new JsonObject
            {
                ["Type"] = "Single",
                ["Id"] = groupId.ToString(),
                ["Name"] = Group,
                ["Priority"] = Math.Max(priority, 1),
                ["Page"] = sources.First(x => Eq.Equals(x.File, Target.Loop)).Page,
                ["DefaultSettings"] = 0,
                ["Options"] = new JsonArray(new JsonObject { ["Name"] = "Original", ["Id"] = Id(groupId + "/original").ToString() })
            };
            if (Target.Dance == null) g["Description"] = "Choose a face for this standing idle. Original keeps the authored expression.";
            groups.Add(g);
        }
        else g = Rows(groups).Single(x => Get(x, "Name") == Group);
        if (Condition(sources, Target.Loop) is { } condition) g["Condition"] = condition;
        else g.Remove("Condition");
        var opts = g["Options"]!.AsArray();
        var files = new Dictionary<string, byte[]>(Eq);
        var loop = new Pap(Read(Target.Folder, Target.Loop));
        var start = Target.Start == null ? null : new Pap(Read(Target.Folder, Target.Start));
        foreach (var key in add)
        {
            var mappings = new JsonObject();
            void Add(string path, Pap p)
            {
                var output = Target.Dance == null ? p.WithExpression(key) : p.WithDanceExpression(key);
                string rel = Path.Combine(Prefix, groupId.ToString("N"), key, Path.GetFileName(path));
                mappings[path] = rel; files.Add(rel, output);
            }
            Add(route, loop); if (start != null) Add(entryRoute, start);
            opts.Add(new JsonObject { ["Id"] = Id(groupId + "/" + key).ToString(), ["Name"] = Pap.Faces[key], ["Files"] = mappings });
        }
        dst["LastWrite"] = DateTime.UtcNow;
        return new(Target, before, JsonSerializer.SerializeToUtf8Bytes(dst, Library.Json), Group, files, Rows(opts).Select(o => Get(o, "Name")).ToArray());
    }
    // A builder rebuild replaces its directory. Only migrate choices for the very same assignment.
    internal static void CarryForward(string previous, string stage, int race, Sheet oldSheet, Sheet next)
    {
        if (oldSheet.Id != next.Id || !Directory.Exists(Library.Safe(previous, Prefix))) return;
        for (int slot = 0; slot < 7; slot++)
        {
            if (next.Assignments[slot] is not { } pick || oldSheet.Assignments[slot] is not { } old ||
                (pick with { Face = "" }) != (old with { Face = "" })) continue;
            var loop = Path.GetFileName(Pap.Route(race, slot, false));
            var target = new FaceTarget(previous, race, slot, loop, slot == 0 ? null : Path.GetFileName(Pap.Route(race, slot, true)));
            var saved = new ExpressionOptions(target);
            if (saved.Added.Count == 0) continue;
            var clean = new ExpressionOptions(target with { Folder = stage });
            foreach (var key in saved.Added)
            {
                var edit = clean.Prepare([key]);
                foreach (var (rel, bytes) in edit.Files)
                {
                    var f = Library.Safe(stage, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(f)!);
                    File.WriteAllBytes(f, bytes);
                }
                File.WriteAllBytes(Library.Safe(stage, "meta.json"), edit.After);
                clean = new ExpressionOptions(target with { Folder = stage });
            }
        }
    }

    // Prepare the larger PAPs off the game thread. Publishing only needs same-volume renames.
    internal static string Stage(FaceEdit edit, string home)
    {
        var stage = Library.Safe(home, "Staging/Expressions-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            int i = 0;
            foreach (var b in edit.Files.Values) File.WriteAllBytes(Path.Combine(stage, (i++).ToString()), b);
            return stage;
        }
        catch { ClearStage(stage, edit.Files.Count); throw; }
    }
    internal static void ClearStage(string stage, int count)
    {
        for (int i = 0; i < count; i++) File.Delete(Library.Safe(stage, i.ToString()));
        Directory.Delete(stage);
    }
    internal static void Publish(FaceEdit edit, string home, Action reload, Action verify, string? stage = null)
    {
        var mod = edit.Target.Folder;
        var path = Library.Safe(mod, "meta.json");
        void Match(byte[] expected)
        {
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(expected)) throw new IOException("Mod metadata changed during the edit. Refresh first.");
        }
        Match(edit.Before);
        var backup = Library.Safe(home, "Expression backups/" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(backup);
        File.WriteAllBytes(Path.Combine(backup, "meta.json"), edit.Before);
        File.WriteAllText(Path.Combine(backup, "changes.json"), JsonSerializer.Serialize(new { mod, edit.Group, Files = edit.Files.Keys }, Library.Json));
        var created = new List<string>();
        var tmp = Library.Safe(mod, ".ip-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool published = false;
        try
        {
            int index = 0;
            foreach (var (rel, bytes) in edit.Files)
            {
                string? staged = stage == null ? null : Library.Safe(stage, (index++).ToString());
                var f = Library.Safe(mod, rel);
                if (File.Exists(f))
                {
                    if (!File.ReadAllBytes(f).AsSpan().SequenceEqual(bytes)) throw new IOException("Expression path already occupied.");
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(f)!);
                if (staged != null)
                {
                    File.Move(staged, f); created.Add(f); continue;
                }
                using var stream = new FileStream(f, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                created.Add(f); stream.Write(bytes);
            }
            File.WriteAllBytes(tmp, edit.After);
            Match(edit.Before); File.Move(tmp, path, true); published = true;
            reload(); verify();
        }
        catch
        {
            if (published)
            {
                Match(edit.After);
                File.WriteAllBytes(tmp, edit.Before); File.Move(tmp, path, true);
            }
            foreach (string f in created) File.Delete(f);
            if (published) reload();
            throw;
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}

