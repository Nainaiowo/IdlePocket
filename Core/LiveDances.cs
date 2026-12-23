using Lumina.Excel.Sheets;

namespace IdlePocket;

internal sealed record Dance(string Name, string Key, string? StartKey, int[] Timelines, int Model)
{
    internal string Route(bool entry = false)
        => $"chara/human/c{Model:0000}/animation/a0001/bt_common/{(entry ? StartKey : Key)}.pap";

    internal string[] Routes() => StartKey == null ? [Route()] : [Route(), Route(true)];

    internal static Dance[] Catalog(IEnumerable<Emote> emotes, IEnumerable<ActionTimeline> timelines,
        int race, Func<string, bool> exists, bool otherLoops)
    {
        var keys = timelines.Where(a => a.RowId is > 0 and <= ushort.MaxValue).ToDictionary(a => a.RowId, a => a.Key.ToString());
        var ids = keys.ToLookup(a => a.Value, a => (int)a.Key);
        var result = new List<Dance>();
        var seen = new HashSet<string>();
        foreach (var row in emotes)
        {
            if (row.ActionTimeline.Count == 0) continue;
            var key = keys.GetValueOrDefault(row.ActionTimeline[0].RowId, "");
            // Songbird, Hum, Wasshoi and Little Ladies' Dance do not use the dance prefix.
            if (!key.StartsWith("emote/dance", StringComparison.Ordinal) && row.RowId is not (149 or 187 or 210 or 250)
                && !(otherLoops && key.EndsWith("_loop", StringComparison.Ordinal)
                    && (key.StartsWith("emote_sp/sp", StringComparison.Ordinal) || key.StartsWith("emote/loop_emot", StringComparison.Ordinal)))) continue;
            string name = row.Name.ToString();
            if (name.Length == 0 || !seen.Add(key)) continue;
            string? start = row.ActionTimeline.Count > 1 ? keys.GetValueOrDefault(row.ActionTimeline[1].RowId) : null;
            if (start == null || !start.EndsWith("_start", StringComparison.Ordinal)) start = null;
            var all = start == null ? ids[key].ToArray() : ids[key].Concat(ids[start]).Distinct().ToArray();
            var dance = new Dance(name, key, start, all, race);
            result.Add(dance);
            // Many emotes are shared. Keep exact model overrides as well as the game's shared route.
            if (race != 101 && !exists(dance.Route()))
            {
                int fallback = race == 1201 && exists((dance with { Model = 1101 }).Route()) ? 1101 : 101;
                var shared = dance with { Model = fallback, Name = $"{name} (shared)" };
                if (exists(shared.Route())) result.Add(shared);
            }
        }
        return result.OrderBy(d => d.Name).ToArray();
    }
}

internal sealed record LiveDance(Dance Dance, IdleOwner Loop, IdleOwner? Start)
{
    internal static LiveDance[] Decode(Dance[] catalog, string root, IReadOnlyDictionary<string, string> mods, string[] resolved)
    {
        var routes = catalog.SelectMany(d => d.Routes()).ToArray();
        var owners = LiveIdles.Resolve(root, mods, routes, resolved);
        var result = new List<LiveDance>();
        int i = 0;
        foreach (var dance in catalog)
        {
            var loop = owners[i++];
            var start = dance.StartKey == null ? null : owners[i++];
            if (loop.DirectoryName is { } dir && mods.ContainsKey(dir))
                result.Add(new(dance, loop, start));
        }
        return result.ToArray();
    }

    internal FaceTarget Target(string root)
    {
        var folder = Library.Safe(root, Loop.DirectoryName ?? throw new IOException("Select a modded dance first."));
        string? start = Start != null && string.Equals(Loop.DirectoryName, Start.DirectoryName, StringComparison.OrdinalIgnoreCase)
            ? Path.GetRelativePath(folder, Start.File) : null;
        return new(folder, Dance.Model, -1, Path.GetRelativePath(folder, Loop.File), start, Dance);
    }

    internal void CheckCurrent(string[] resolved)
    {
        string[] expected = Start == null ? [Loop.File] : [Loop.File, Start.File];
        if (resolved.Length != Dance.Routes().Length || !resolved.SequenceEqual(expected, StringComparer.OrdinalIgnoreCase))
            throw new IOException("The dance or its entry changed. Refresh and select it again.");
    }

    internal bool Owns(Pick pick, Dance dance, string original)
        => Dance == dance && string.Equals(Loop.DirectoryName, pick.Directory, StringComparison.OrdinalIgnoreCase)
            && string.Equals(original.Replace('/', '\\'), pick.Loop.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase);
}
