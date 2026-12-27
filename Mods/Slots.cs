using Lumina.Excel.Sheets;

namespace IdlePocket;

internal enum Kind { Standing, Chair, Ground, Sleep, Dance, Emote }

// One thing the character can do: a pose for /cpose, or an emote.
// Loop and Intro are the files the game really loads for this character.
internal sealed record Slot(Kind Kind, int Index, string Name, string Loop, string? Intro, bool PlaysIntro, bool Loops,
    int[] Timelines, int[] IntroTimelines, uint Icon = 0, uint Emote = 0, string Command = "")
{
    internal bool IsPose => Kind <= Kind.Sleep;
    internal string Title => Kind switch
    {
        Kind.Standing => Index == 0 ? "Default standing pose" : "Standing pose " + Index,
        Kind.Chair => Index == 0 ? "Default chair pose" : "Chair pose " + Index,
        Kind.Ground => Index == 0 ? "Default ground pose" : "Ground pose " + Index,
        Kind.Sleep => Index == 0 ? "Default sleeping pose" : "Sleeping pose " + Index,
        _ => Name
    };
    internal bool Plays(int timeline) => Timelines.Contains(timeline) || IntroTimelines.Contains(timeline);
    public bool Equals(Slot? other) => other != null && other.Loop == Loop;
    public override int GetHashCode() => Loop.GetHashCode();
}

internal static class Slots
{
    internal static readonly Kind[] Poses = [Kind.Standing, Kind.Chair, Kind.Ground, Kind.Sleep];
    internal static string Label(Kind kind) => kind switch { Kind.Standing => "Standing", Kind.Chair => "Chair", Kind.Ground => "Ground", Kind.Sleep => "Sleeping", Kind.Dance => "Dances", _ => "Emotes" };

    internal static readonly int[] Races = [101, 201, 301, 401, 501, 601, 701, 801, 901, 1001, 1101, 1201, 1301, 1401, 1501, 1601, 1701, 1801];
    internal static string Race(int race) => race switch
    {
        101 => "Midlander ♂", 201 => "Midlander ♀", 301 => "Highlander ♂", 401 => "Highlander ♀", 501 => "Elezen ♂", 601 => "Elezen ♀",
        701 => "Miqo'te ♂", 801 => "Miqo'te ♀", 901 => "Roegadyn ♂", 1001 => "Roegadyn ♀", 1101 => "Lalafell ♂", 1201 => "Lalafell ♀",
        1301 => "Au Ra ♂", 1401 => "Au Ra ♀", 1501 => "Hrothgar ♂", 1601 => "Hrothgar ♀", 1701 => "Viera ♂", 1801 => "Viera ♀", _ => $"c{race:0000}"
    };

    // The icons of Change Pose, Sit, Sit on Ground and Sleep.
    internal static uint PoseIcon(Kind kind) => kind switch { Kind.Standing => 246268, Kind.Chair => 246256, Kind.Ground => 246254, _ => 246325 };

    internal static string Route(int race, string key) => $"chara/human/c{race:0000}/animation/a0001/bt_common/{key}.pap";
    internal static int RaceOf(string route) => route.Length > 17 && int.TryParse(route.AsSpan(13, 4), out int race) ? race : 0;

    static int Parent(int race) => race switch
    {
        101 => 0,
        201 => 101,
        1201 => 1101,
        1501 => 901,
        1601 => 1001,
        _ => race / 100 % 2 == 0 ? 201 : 101
    };

    // Races without their own file borrow one from the race they are based on.
    internal static string? Find(int race, string key, Func<string, bool> exists)
    {
        for (int r = race; r != 0; r = Parent(r))
            if (Route(r, key) is var route && exists(route)) return route;
        return null;
    }

    internal static Slot[] All(int race, IEnumerable<Emote> emotes, IEnumerable<ActionTimeline> timelines, Func<string, bool> exists)
    {
        var rows = timelines.Where(t => t.RowId is > 0 and <= ushort.MaxValue).Select(t => (Id: (int)t.RowId, Key: t.Key.ToString(), Animated: t.ActionTimelineIDMode == 1)).ToArray();
        var keys = rows.ToDictionary(t => t.Id, t => t.Key);
        var animated = rows.Where(t => t.Animated).Select(t => t.Id).ToHashSet();
        var ids = rows.ToLookup(t => t.Key, t => t.Id);
        var result = new List<Slot>();
        var seen = new HashSet<string>();

        void Pose(Kind kind, int index, string key, string sheet, string? start)
        {
            if (Find(race, key, exists) is not { } loop) return;
            string? intro = start == null ? null : Find(race, start, exists);
            seen.Add(sheet);
            result.Add(new(kind, index, index == 0 ? "Default" : "Pose " + index, loop, intro, intro != null, true,
                // The default stance also has three fidgets that play now and then.
                ids[sheet].Concat(sheet == "normal/idle" ? [.. ids[sheet + "_inactive1"], .. ids[sheet + "_inactive2"], .. ids[sheet + "_inactive3"]] : []).ToArray(),
                start == null ? [] : ids[start].ToArray(), PoseIcon(kind)));
        }
        Pose(Kind.Standing, 0, "resident/idle", "normal/idle", null);
        Pose(Kind.Chair, 0, "emote/sit", "emote/sit", null);
        Pose(Kind.Ground, 0, "emote/jmn", "emote/jmn", null);
        Pose(Kind.Sleep, 0, "emote/bed_liedown_loop", "emote/bed_liedown_loop", "emote/bed_liedown_start");
        foreach (var (kind, prefix) in new[] { (Kind.Standing, ""), (Kind.Chair, "s_"), (Kind.Ground, "j_"), (Kind.Sleep, "l_") })
            for (int i = 1; i < 10; i++)
                Pose(kind, i, $"emote/{prefix}pose{i:00}_loop", $"emote/{prefix}pose{i:00}_loop", $"emote/{prefix}pose{i:00}_start");

        foreach (var emote in emotes)
        {
            string name = emote.Name.ToString();
            if (name.Length == 0 || emote.ActionTimeline.Count == 0) continue;
            var key = keys.GetValueOrDefault((int)emote.ActionTimeline[0].RowId, "");
            if (!key.StartsWith("emote/", StringComparison.Ordinal) && !key.StartsWith("emote_sp/", StringComparison.Ordinal)
                || seen.Contains(key) || Find(race, key, exists) is not { } loop) continue;
            seen.Add(key);
            // Every dance names an intro, but most only have an empty placeholder. The game never loads
            // an animation for those, even when a mod supplies one.
            int startId = emote.ActionTimeline.Count > 1 ? (int)emote.ActionTimeline[1].RowId : 0;
            string start = keys.GetValueOrDefault(startId, "");
            bool has = start.EndsWith("_start", StringComparison.Ordinal);
            // Songbird, Hum, Wasshoi and Little Ladies' Dance do not use the dance prefix.
            bool dance = key.StartsWith("emote/dance", StringComparison.Ordinal) || emote.RowId is 149 or 187 or 210 or 250;
            result.Add(new(dance ? Kind.Dance : Kind.Emote, 0, name, loop,
                has ? Find(race, start, exists) ?? Route(RaceOf(loop), start) : null, has && animated.Contains(startId),
                key.EndsWith("_loop", StringComparison.Ordinal), ids[key].ToArray(), has ? ids[start].ToArray() : [],
                emote.Icon, emote.RowId, emote.TextCommand.ValueNullable?.Command.ToString() ?? ""));
        }
        return result.OrderBy(s => s.IsPose ? (int)s.Kind : 9).ThenBy(s => s.IsPose ? s.Index.ToString("00") : s.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
