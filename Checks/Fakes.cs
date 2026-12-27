using System.Text.Json.Nodes;
using IdlePocket;

// Stand-ins for the game and Penumbra, close enough to run the whole plugin without either.
internal sealed class FakeGame(Func<int, Slot[]> slots, Func<string, byte[]?> files) : IGame
{
    internal Player? Player = new(1234, 801);
    internal readonly List<string> Commands = [];
    internal readonly List<string> Problems = [];
    internal Slot[] Known = [];
    internal double Time;
    internal readonly Dictionary<Kind, int> Poses = [];
    public int Playing { get; set; } = 3;
    public float PlayTime { get; set; }
    public double Now => Time;
    public Kind? Posture { get; set; } = Kind.Standing;
    public int Pose(Kind kind) => Poses.GetValueOrDefault(kind);
    public Player? Who(out string problem) { problem = Player == null ? "Log in first." : ""; return Player; }
    public Slot[] Slots(int race) => Known = slots(race);
    public byte[]? File(string path) => files(path);
    public bool Unlocked(uint emote) => emote != 999;
    public void Report(Exception e, string what) => Problems.Add(what + ": " + e.Message + (Trace ? "\n" + e.StackTrace : ""));
    internal bool Trace { get; set; }
    public void Note(string text) { }
    public void OpenFolder(string folder) { }
    public void Run(string command)
    {
        Commands.Add(command);
        if (command == "/changepose")
        {
            var kind = Posture!.Value;
            int count = Known.Count(s => s.Kind == kind);
            Poses[kind] = (Pose(kind) + 1) % count;
            Playing = Known.First(s => s.Kind == kind && s.Index == Pose(kind)).Timelines[0];
        }
        else if (Known.FirstOrDefault(s => s.Command + " motion" == command) is { } slot) Playing = slot.Timelines[0];
    }
}

// Keeps settings and trips over changed groups the way Penumbra 1.7 does.
internal sealed class FakePenumbra(string root) : IPenumbra
{
    // Settings of a mod in the list have a number per group, in the order of the groups.
    sealed record Numbers(bool Enabled, int Priority, ulong[] Choices);
    // Settings of a folder that is not in the list go by the names of the groups.
    sealed record Names(bool Enabled, int Priority, Dictionary<string, ulong> Choices);

    // Child follows Main until it gets settings of its own.
    internal readonly Guid Main = Guid.NewGuid(), Other = Guid.NewGuid(), Child = Guid.NewGuid();
    readonly Dictionary<(Guid, string), Numbers> own = [];
    readonly Dictionary<(Guid, string), Names> unused = [];
    // In the list, but missing in the game since a reload stopped halfway.
    readonly HashSet<string> stuck = [];
    internal readonly Dictionary<string, string> Places = [];
    internal readonly Dictionary<string, ModMeta> Loaded = [];
    internal Dictionary<string, string>? Temporary;
    internal int Redraws;
    // What a sync plugin gets to see: only mods that are switched on or off.
    internal readonly List<string> Noticed = [];
    // Refuse turns every reload down, and Gone means that a preview is forgotten already. The others happen that many
    // times: something else in Penumbra fails during a reload, a mod cannot be read and leaves the list, and a collection
    // fails while settings are copied to a mod. Meanwhile runs once in the middle of a reload that fails.
    internal bool Refuse { get; set; }
    internal bool Gone { get; set; }
    internal int Trip, Blind, Stumble;
    internal Action? Meanwhile { get; set; }
    public event Action? Changed;
    public string? Problem { get; set; }
    public string Root => root;

    // Reads every folder anew, as at the start of the game or with Rediscover Mods. It never writes.
    internal void Discover()
    {
        foreach (var mod in Loaded.Keys.ToArray()) Drop(mod);
        foreach (var dir in Directory.GetDirectories(root)) Take(Path.GetFileName(dir)!);
    }

    bool Load(string mod)
    {
        try { Loaded[mod] = ModMeta.Read(Path.Combine(root, mod)); return true; }
        catch (Exception e) when (Pap.IsDamage(e) || e is System.Text.Json.JsonException) { return false; }
    }

    void Take(string mod)
    {
        if (Loaded.ContainsKey(mod) || !Load(mod)) return;
        foreach (var key in unused.Keys.Where(k => k.Item2 == mod).ToArray())
            if (unused.Remove(key, out var saved)) own[key] = Numbered(mod, saved);
    }

    void Drop(string mod)
    {
        foreach (var key in own.Keys.Where(k => k.Item2 == mod).ToArray()) { unused[key] = Named(mod, own[key]); own.Remove(key); }
        Loaded.Remove(mod);
        stuck.Remove(mod);
    }

    static string Name(JsonNode node) => ModMeta.Get(node, "Name");
    static string[] Options(JsonObject group) => ModMeta.Options(group).Select(Name).ToArray();
    static bool Single(JsonObject group) => ModMeta.Get(group, "Type") == "Single";
    static ulong Default(JsonObject group) => group["DefaultSettings"] is JsonValue v && v.TryGetValue(out ulong d) ? d : 0;
    static ulong Fix(JsonObject group, ulong value)
    {
        int count = Options(group).Length;
        return !Single(group) ? value & ((1ul << (count & 63)) - 1) : count == 0 ? 0 : Math.Min(value, (ulong)count - 1);
    }
    static List<string> Chosen(JsonObject group, ulong value)
        => Options(group).Where((_, i) => Single(group) ? (ulong)i == value : (value & 1ul << i) != 0).ToList();

    Names Named(string mod, Numbers s) => new(s.Enabled, s.Priority, Loaded[mod].Groups.Zip(s.Choices).ToDictionary(x => Name(x.First), x => x.Second));
    Numbers Numbered(string mod, Names s) => new(s.Enabled, s.Priority, Loaded[mod].Groups.Select(g => s.Choices.TryGetValue(Name(g), out var c) ? Fix(g, c) : Default(g)).ToArray());
    Numbers Fresh(string mod) => new(false, 0, Loaded[mod].Groups.Select(Default).ToArray());
    Numbers? Now(Guid collection, string mod) => own.GetValueOrDefault((collection, mod)) ?? (collection == Child ? own.GetValueOrDefault((Main, mod)) : null);

    public Dictionary<string, string> Mods() => Loaded.ToDictionary(m => m.Key, m => m.Value.Name);
    public (Guid Id, string Name) Collection() => (Main, "Main");
    public Dictionary<Guid, string> Collections() => new() { [Main] = "Main", [Other] = "Other", [Child] = "Child" };
    public ModState? State(Guid collection, string mod, bool inherited = true)
        => Loaded.TryGetValue(mod, out var meta) && (inherited ? Now(collection, mod) : own.GetValueOrDefault((collection, mod))) is { } s
            ? new(s.Enabled, s.Priority, meta.Groups.Zip(s.Choices).ToDictionary(x => Name(x.First), x => Chosen(x.First, x.Second))) : null;
    public Dictionary<string, string[]> Groups(string mod) => Loaded.TryGetValue(mod, out var meta) ? meta.Groups.ToDictionary(Name, Options) : [];

    // Everything a collection has saved, the way Penumbra writes it. Two options can have the same name, so it shows numbers.
    internal string Saved(Guid collection, string mod, params string[] without)
        => own.GetValueOrDefault((collection, mod)) is not { } s ? "nothing"
            : $"{(s.Enabled ? "on" : "off")} {s.Priority} {string.Join(", ", Named(mod, s).Choices.Where(c => !without.Contains(c.Key)).Select(c => c.Key + "=" + c.Value))}";
    internal bool Leftovers => unused.Count > 0;
    internal bool Plays(string mod) => Now(Main, mod) is { Enabled: true } && Loaded.ContainsKey(mod) && !stuck.Contains(mod);

    // A change that changes nothing is none. The first real one gives a collection settings of its own.
    void Edit(Guid collection, string mod, Func<Numbers, Numbers> edit)
    {
        if (!Loaded.ContainsKey(mod)) throw new IOException("Penumbra does not know " + mod);
        var now = Now(collection, mod) ?? Fresh(mod);
        var next = edit(now);
        if (now.Enabled == next.Enabled && now.Priority == next.Priority && now.Choices.SequenceEqual(next.Choices)) return;
        own[(collection, mod)] = next;
        if (now.Enabled != next.Enabled) Noticed.Add($"{mod} {(next.Enabled ? "on" : "off")} {string.Join(", ", State(collection, mod)!.Options.SelectMany(o => o.Value))}");
        Changed?.Invoke();
    }
    public void Enable(Guid collection, string mod, bool on) => Edit(collection, mod, s => s with { Enabled = on });
    public void Rank(Guid collection, string mod, int priority) => Edit(collection, mod, s => s with { Priority = priority });
    public void Choose(Guid collection, string mod, string group, IReadOnlyList<string> options)
    {
        var target = Loaded.GetValueOrDefault(mod)?.Groups.FirstOrDefault(g => Name(g) == group);
        var known = target == null ? [] : Options(target);
        if (target == null || options.Any(o => !known.Contains(o)) || Single(target) && options.Count == 0) throw new IOException($"Penumbra does not know {group} / {string.Join(", ", options)}");
        Pick(collection, mod, group, Single(target) ? (ulong)Array.IndexOf(known, options[^1]) : options.Aggregate(0ul, (all, o) => all | 1ul << Array.IndexOf(known, o)));
    }
    // A click on an option in Penumbra's window.
    internal void Pick(Guid collection, string mod, string group, ulong value)
    {
        int at = Loaded[mod].Groups.ToList().FindIndex(g => Name(g) == group);
        Edit(collection, mod, s => s with { Choices = s.Choices.Select((c, i) => i == at ? value : c).ToArray() });
    }

    public void Own(Guid collection, string mod, bool on)
    {
        if (!Loaded.ContainsKey(mod)) throw new IOException("Penumbra does not know " + mod);
        if (on == own.ContainsKey((collection, mod))) return;
        if (on) own[(collection, mod)] = Now(collection, mod) ?? Fresh(mod);
        else own.Remove((collection, mod));
        Changed?.Invoke();
    }

    public void Copy(Guid collection, string from, string to)
    {
        var saved = !Loaded.ContainsKey(from) ? unused.GetValueOrDefault((collection, from)) : own.TryGetValue((collection, from), out var s) ? Named(from, s) : null;
        if (!Loaded.TryGetValue(to, out var meta))
        {
            if (saved != null) unused[(collection, to)] = saved;
            else unused.Remove((collection, to));
        }
        else if (saved == null) Own(collection, to, false);
        else
        {
            var next = Numbered(to, saved);
            Enable(collection, to, next.Enabled);
            if (Stumble > 0) { Stumble--; throw new InvalidOperationException("simulated"); }
            Rank(collection, to, next.Priority);
            foreach (var (group, value) in meta.Groups.Zip(next.Choices).ToArray()) Pick(collection, to, Name(group), value);
        }
    }

    public Task<string[]> Resolve(string[] routes)
    {
        var active = Loaded.Where(m => Plays(m.Key)).Select(m => (m.Key, Meta: m.Value, State: State(Main, m.Key)!)).OrderByDescending(m => m.State.Priority)
            .Select(m => (Folder: Path.Combine(root, m.Key), Files: m.Meta.Files(m.Meta.Settle(m.State.Options)))).ToArray();
        return Task.FromResult(routes.Select(r =>
        {
            if (Temporary?.GetValueOrDefault(r) is { } now) return now;
            foreach (var (folder, files) in active) if (files.TryGetValue(r, out var file)) return Path.Combine(folder, file);
            return r;
        }).ToArray());
    }

    // The mod leaves the game, is read, and comes back once every collection has gone through its numbers again.
    // They stay at their place whatever group is there now. A number too many ends it there and then.
    public void Reload(string mod)
    {
        if (Refuse) throw new IOException("simulated");
        if (!Loaded.ContainsKey(mod)) throw new IOException("Penumbra does not know " + mod);
        stuck.Add(mod);
        bool read = Blind == 0 && Load(mod);
        if (Blind > 0) Blind--;
        if (!read) { Drop(mod); return; }
        var groups = Loaded[mod].Groups.ToArray();
        foreach (var key in own.Keys.Where(k => k.Item2 == mod).ToArray())
        {
            var s = own[key];
            if (s.Choices.Length > groups.Length) throw new NullReferenceException();
            own[key] = s with { Choices = groups.Select((g, i) => i < s.Choices.Length ? Fix(g, s.Choices[i]) : Default(g)).ToArray() };
        }
        if (Trip > 0)
        {
            Trip--;
            Meanwhile?.Invoke();
            Meanwhile = null;
            throw new NullReferenceException();
        }
        stuck.Remove(mod);
        Changed?.Invoke();
    }
    public void Add(string mod, string place) { if (Refuse) throw new IOException("simulated"); Take(mod); Places[mod] = place; Changed?.Invoke(); }
    public void Try(Guid collection, Dictionary<string, string> files) => Temporary = files;
    public void StopTrying(Guid collection)
    {
        Temporary = null;
        if (Gone) throw new IOException("simulated");
    }
    public void Redraw() => Redraws++;
    public void Show(string mod) { }
}
