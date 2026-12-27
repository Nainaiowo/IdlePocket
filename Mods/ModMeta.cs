using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IdlePocket;

// A mod's Penumbra metadata. Only format 4 has the conditions that looks rely on.
internal sealed class ModMeta
{
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    internal readonly byte[] Bytes;
    internal readonly JsonObject Root;

    internal ModMeta(byte[] bytes)
    {
        Bytes = bytes;
        Root = Parse(bytes);
        if (Number(Root, "FileVersion") != 4 || !Guid.TryParse(Get(Root, "Identifier"), out _))
            throw new IOException("This mod uses an older Penumbra format. Open and save it once in Penumbra, then try again.");
        Root["Groups"] ??= new JsonArray();
    }

    internal static ModMeta Read(string folder) => new(Paths.Read(Paths.Safe(folder, "meta.json")));
    internal static JsonObject Parse(byte[] bytes)
        => JsonNode.Parse(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')) as JsonObject ?? throw new JsonException("This mod's meta.json is damaged.");
    internal static byte[] Write(JsonNode node) => JsonSerializer.SerializeToUtf8Bytes(node, Indented);

    internal string Id => Get(Root, "Identifier").ToLowerInvariant();
    internal string Name => Get(Root, "Name");
    internal IEnumerable<JsonObject> Groups => Rows(Root["Groups"]);

    internal static string Get(JsonNode? node, string key) => node?[key]?.ToString() ?? "";
    internal static int Number(JsonNode? node, string key) => node?[key] is JsonValue v && v.TryGetValue(out int n) ? n : 0;
    internal static IEnumerable<JsonObject> Rows(JsonNode? node) => node is JsonArray a ? a.OfType<JsonObject>() : [];
    internal static IEnumerable<JsonObject> Options(JsonObject group) => Rows(group["Options"]);

    internal static string? Map(JsonNode? option, string? route, string key = "Files")
    {
        if (route != null && option?[key] is JsonObject files)
            foreach (var (path, file) in files)
                if (Paths.Same.Equals(Paths.Canon(path), Paths.Canon(route))) return file == null ? null : Paths.Canon(file.ToString());
        return null;
    }

    // Whether two versions of the metadata mean the same. Penumbra may touch the time when it saves.
    internal static bool Equal(byte[] a, byte[] b)
    {
        if (a.AsSpan().SequenceEqual(b)) return true;
        try
        {
            JsonObject x = Parse(a), y = Parse(b);
            x.Remove("LastWrite"); y.Remove("LastWrite");
            return JsonNode.DeepEquals(x, y);
        }
        // A name that is there twice only shows up when the object is used.
        catch (Exception e) when (e is JsonException or ArgumentException) { return false; }
    }

    // An option that supplies a file for a route, and the settings under which it does.
    internal sealed record Source(string? File, JsonNode? When, string Group, string Option, string Id, int Page)
    {
        internal string Label => Option == "" ? "" : Group is "" || Group == Option ? Option : Group + " / " + Option;
        internal string Signature => When?.ToJsonString() ?? "base";
    }

    // Everything that supplies a route, strongest first. Penumbra visits higher group priorities first and later
    // groups win ties. Within Multi groups, higher option priorities win and earlier options win ties.
    internal List<Source> Sources(string route)
    {
        var result = new List<Source>();
        foreach (var group in Groups.Reverse().OrderByDescending(g => Number(g, "Priority")))
        {
            foreach (var option in Options(group).OrderByDescending(o => Get(group, "Type") == "Multi" ? Number(o, "Priority") : 0))
            {
                string? file = Map(option, route);
                if (file != null && LookFiles.Managed(file)) continue;
                if (file == null && Map(option, route, "FileSwaps") == null) continue;
                if (Get(group, "Type") is not ("Single" or "Multi") || !Guid.TryParse(Get(option, "Id"), out var id) || id == Guid.Empty)
                    throw new IOException("This mod switches the animation in a way Idle Pocket does not support, so it was left alone.");
                JsonNode? when = new JsonObject { ["Type"] = "Setting", ["Setting"] = id.ToString() };
                when = Join("And", new[] { when, group["Condition"], option["Condition"] }.OfType<JsonNode>());
                result.Add(new(file, when, Get(group, "Name"), Get(option, "Name"), id.ToString(), Number(group, "Page")));
            }
            if (Rows(group["Containers"]).Any(o => Map(o, route) != null || Map(o, route, "FileSwaps") != null))
                throw new IOException("This mod combines options for this animation, which Idle Pocket cannot change safely.");
        }
        if (Map(Root["DefaultData"], route) is { } file0 && !LookFiles.Managed(file0)) result.Add(new(file0, null, "", "", "", 0));
        return result;
    }

    internal static JsonNode? Join(string type, IEnumerable<JsonNode> terms)
    {
        var nodes = terms.Select(n => n.DeepClone()).ToArray();
        return nodes.Length switch { 0 => null, 1 => nodes[0], _ => new JsonObject { ["Type"] = type, ["Conditions"] = new JsonArray(nodes) } };
    }

    // When this file is the one that plays. A stronger enabled option with another file must still win.
    internal static JsonNode? Condition(List<Source> sources, string file)
    {
        // Group competing settings at one level. A nested And per option exceeds the
        // JSON depth limit for large dance packs with dozens of competing variants.
        var winners = new List<JsonNode>();
        var blockers = new List<JsonNode>();
        foreach (var s in sources)
        {
            if (!Paths.Same.Equals(s.File, file))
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

    internal static bool Met(JsonNode? condition, IReadOnlySet<string> options) => Get(condition, "Type") switch
    {
        "" => true,
        "Setting" => options.Contains(Get(condition, "Setting").ToLowerInvariant()),
        "Not" => !Met(condition!["Condition"], options),
        "And" => Rows(condition!["Conditions"]).All(c => Met(c, options)),
        "Or" => Rows(condition!["Conditions"]).Any(c => Met(c, options)),
        _ => false
    };

    // The chosen options of every group. Groups without a choice use the mod's own default.
    internal Dictionary<string, string[]> Settle(IReadOnlyDictionary<string, List<string>>? chosen)
    {
        var result = new Dictionary<string, string[]>();
        foreach (var group in Groups)
        {
            var names = Options(group).Select(o => Get(o, "Name")).ToArray();
            string name = Get(group, "Name");
            if (chosen != null && chosen.TryGetValue(name, out var picked)) { result[name] = picked.Where(names.Contains).ToArray(); continue; }
            ulong start = group["DefaultSettings"] is JsonValue v && v.TryGetValue(out ulong d) ? d : 0;
            result[name] = Get(group, "Type") == "Multi" ? names.Where((_, i) => i < 64 && (start & 1ul << i) != 0).ToArray() : names.Skip((int)Math.Min(start, int.MaxValue)).Take(1).ToArray();
        }
        return result;
    }

    // The settings that make one option's animation win inside its mod. Rival options are switched off where possible.
    internal Dictionary<string, string[]> SettingsFor(string route, string optionId, IReadOnlyDictionary<string, List<string>>? chosen)
    {
        var settings = Settle(chosen);
        foreach (var group in Groups)
        {
            string name = Get(group, "Name");
            var options = Options(group).ToArray();
            bool Rival(string option) => options.Any(o => Get(o, "Name") == option && Get(o, "Id") != optionId && (Map(o, route) ?? Map(o, route, "FileSwaps")) is { } f && !LookFiles.Managed(f));
            var wanted = options.FirstOrDefault(o => Get(o, "Id").Equals(optionId, StringComparison.OrdinalIgnoreCase));
            bool multi = Get(group, "Type") == "Multi";
            var now = settings[name];
            if (wanted != null) settings[name] = multi ? now.Where(o => !Rival(o)).Append(Get(wanted, "Name")).Distinct().ToArray() : [Get(wanted, "Name")];
            else if (now.Any(Rival))
            {
                if (multi) settings[name] = now.Where(o => !Rival(o)).ToArray();
                else if (options.Select(o => Get(o, "Name")).FirstOrDefault(o => !Rival(o)) is { } free) settings[name] = [free];
            }
        }
        return settings;
    }

    // The choice that switches one option off and nothing else on for the route. Null when only turning off the mod helps.
    internal (string Group, string[] Options)? Without(string route, string optionId, IReadOnlyDictionary<string, List<string>>? chosen)
    {
        foreach (var group in Groups)
        {
            var options = Options(group).ToArray();
            if (options.FirstOrDefault(o => Get(o, "Id").Equals(optionId, StringComparison.OrdinalIgnoreCase)) is not { } on) continue;
            string name = Get(group, "Name");
            if (Get(group, "Type") == "Multi") return (name, Settle(chosen)[name].Where(o => o != Get(on, "Name")).ToArray());
            return options.FirstOrDefault(o => Map(o, route) == null && Map(o, route, "FileSwaps") == null) is { } free ? (name, [Get(free, "Name")]) : null;
        }
        return null;
    }

    // Every file the mod supplies with these settings.
    internal Dictionary<string, string> Files(IReadOnlyDictionary<string, string[]> settings)
    {
        var on = Groups.SelectMany(g => Options(g).Where(o => settings.GetValueOrDefault(Get(g, "Name"), []).Contains(Get(o, "Name")))).Select(o => Get(o, "Id").ToLowerInvariant()).ToHashSet();
        var result = new Dictionary<string, string>(Paths.Same);
        void Add(JsonNode? option)
        {
            if (option?["Files"] is JsonObject files)
                foreach (var (path, file) in files) if (file != null) result[path.Replace('\\', '/')] = file.ToString();
        }
        Add(Root["DefaultData"]);
        foreach (var group in Groups.OrderBy(g => Number(g, "Priority")).Where(g => Met(g["Condition"], on)))
            foreach (var option in Options(group).Reverse().OrderBy(o => Get(group, "Type") == "Multi" ? Number(o, "Priority") : 0))
                if (on.Contains(Get(option, "Id").ToLowerInvariant()) && Met(option["Condition"], on)) Add(option);
        return result;
    }
}
