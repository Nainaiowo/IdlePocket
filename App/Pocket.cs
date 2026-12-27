namespace IdlePocket;

// Who supplies a file. Mod is null for the game itself and for anything outside the mod folder.
internal sealed record Owner(string? Mod, string Title, string File, bool Game = false);

// What Penumbra plays for a slot now. Look is the name of the look in use, if any.
internal sealed record Live(Slot Slot, Owner Loop, Owner? Intro, Variant? Variant, string Look);

internal enum Tone { Good, Info, Bad }
internal sealed record Notice(string Text, Tone Tone, HistoryEntry? Undo, double Until);

// Something that plays for a moment without changing any setting. Put means it was tried for the player's own set.
internal sealed record Trial(string Title, Slot Slot, Variant? Variant, bool Draft, bool Put, Guid Collection);

// An animation on screen, with its looks once they are read.
internal sealed class Subject(Variant variant)
{
    internal readonly Variant Variant = variant;
    internal LookBook? Book;
    internal string Problem = "";
    internal int Version = -1;
    internal bool Loading;
}

internal sealed record OldBackup(string Folder, int Count);

// Everything the interface shows and does. It lives on the game's main thread and hands slow work to the background.
internal sealed class Pocket : IDisposable
{
    const string TestingFolder = "mod testing", Refused = "Penumbra did not accept the change, so it was taken back.";
    // No folder can have a colon in its name, so these never belong to a real mod.
    const string Aside = "Idle Pocket: put aside", Nothing = "Idle Pocket: nothing";
    readonly IGame game;
    readonly IPenumbra penumbra;
    readonly MainThread main = new();
    readonly Stage stage;
    readonly Library library = new();
    readonly Dictionary<string, Subject> subjects = new(Paths.Same);
    Changes? changes;
    Task reading = Task.CompletedTask;
    readonly Lazy<Body> body;
    int version, lastPlaying = -1;
    bool loading, again, visible, started;
    double changedAt = -1, checkedAt;

    internal readonly Settings Settings;
    internal Player? Player { get; private set; }
    // Why there is nothing to show, or an empty string.
    internal string Problem { get; private set; } = "Getting ready…";
    internal bool Ready => Problem == "";
    internal bool Loading => loading;
    internal string Root { get; private set; } = "";
    internal string Collection { get; private set; } = "";
    internal string Home => changes?.Home ?? "";
    internal Slot[] Slots { get; private set; } = [];
    internal ModEntry[] Mods { get; private set; } = [];
    internal Dictionary<Slot, Live> Live { get; private set; } = [];
    internal PoseSet? Set { get; private set; }
    internal HistoryEntry[] History { get; private set; } = [];
    // The looks switched on in the player's collection, as mod, group and name.
    internal HashSet<(string, string, string)> Worn { get; private set; } = [];
    internal OldBackup[] OldBackups { get; private set; } = [];
    // The task running now, for the interface to show.
    internal string? Working { get; private set; }
    internal Notice? Notice { get; private set; }
    internal Trial? Trial { get; private set; }
    // The slot on the character's body now, and the one it returns to.
    internal Slot? Playing { get; private set; }
    internal Slot? Current => Playing ?? (game.Posture is { } kind ? Slots.FirstOrDefault(s => s.Kind == kind && s.Index == game.Pose(kind)) : null);
    internal double Now => game.Now;
    // Opens the look editor for this slot as soon as its looks are read.
    internal Slot? EditNext;

    internal Pocket(IGame game, IPenumbra penumbra, Settings settings)
    {
        (this.game, this.penumbra, Settings) = (game, penumbra, settings);
        stage = new(game, penumbra);
        body = new(() => new(game.File));
        penumbra.Changed += OnChanged;
    }

    public void Dispose()
    {
        penumbra.Changed -= OnChanged;
        main.Stop();
        StopTrial(false);
    }

    void OnChanged() => changedAt = game.Now;

    internal bool Visible
    {
        set
        {
            if (visible == value) return;
            visible = value;
            if (value) Refresh();
            // Nothing should keep playing in secret.
            else StopTrying();
        }
    }

    internal void Refresh() => main.Run(() => _ = Load());

    internal void Tick()
    {
        main.Tick();
        stage.Tick();
        // Plugins load on another thread, so the first look at the game waits for the first tick.
        if (!started) { started = true; Refresh(); }
        if (Notice is { } n && game.Now > n.Until) Notice = null;
        if (game.Playing is var id && id != lastPlaying)
        {
            lastPlaying = id;
            Playing = Slots.FirstOrDefault(s => s.Plays(id));
        }
        if (game.Now - checkedAt > 1)
        {
            checkedAt = game.Now;
            if (visible && (game.Who(out _) != Player || penumbra.Problem == null != Ready)) OnChanged();
        }
        // Penumbra reports each changed setting, so wait for the last one.
        if (visible && changedAt >= 0 && game.Now - changedAt > .35 && Working == null && !loading) Refresh();
    }

    // Follows the playing animation for the timeline. Returns the lane that plays now.
    internal Lane? Follow(LookEditor editor)
    {
        var slot = editor.Book.Slot;
        var lane = slot.Timelines.Contains(game.Playing) ? editor.Loop : slot.IntroTimelines.Contains(game.Playing) ? editor.Intro : null;
        lane?.Clock.Tick(slot.Loop, game.PlayTime, game.Now);
        return lane;
    }

    // ---- Reading ----

    // One read at a time. Asking again while it runs makes it start over at the end.
    Task Load()
    {
        if (!loading) return reading = ReadAll();
        again = true;
        return reading;
    }

    async Task ReadAll()
    {
        loading = true;
        try
        {
            do
            {
                again = false;
                changedAt = -1;
                await Read();
            } while (again);
        }
        catch (Exception e)
        {
            Problem = "Something went wrong while reading your mods. " + e.GetBaseException().Message;
            game.Report(e, "Could not read the mods");
        }
        finally { loading = false; }
    }

    async Task Read()
    {
        var who = game.Who(out string problem);
        if (who == null || (problem = penumbra.Problem ?? "") != "") { (Player, Problem) = (null, problem); return; }
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(penumbra.Root));
        var mods = penumbra.Mods();
        var (_, collection) = penumbra.Collection();
        var slots = Slots;
        if (Player?.Race != who.Race || slots.Length == 0) slots = await Task.Run(() => game.Slots(who.Race));
        // A preview would be mistaken for a setting, so the last known state stays until it ends.
        var routes = slots.SelectMany(s => new[] { s.Loop, s.Intro }).OfType<string>().Distinct().ToArray();
        var resolving = Trial == null ? penumbra.Resolve(routes) : null;
        var changes = new Changes(Path.Combine(Path.GetDirectoryName(root) ?? root, "Idle Pocket Data"));
        string own = PoseSet.Name(who.Id, who.Race);
        var scan = Task.Run(() => (Mods: library.Scan(root, mods, slots), Set: new PoseSet(root, own, changes.Home, slots), History: changes.List(root), Old: Backups(changes.Home)));
        var files = resolving == null ? null : await resolving;
        var read = await scan;
        var live = Live;
        if (files != null)
        {
            var owners = routes.Zip(files).ToDictionary(x => x.First, x => Own(x.Second, x.First, root, mods));
            live = await Task.Run(() => Decode(slots, owners, root, read.Mods, read.Set));
            // Several options can share a file. The one that is switched on is the one playing.
            foreach (var x in live.Values.Where(l => l.Variant is { IsGame: false }).ToArray())
            {
                var same = read.Mods.FirstOrDefault(m => m.Dir == x.Variant!.Mod)?.Variants.Where(v => v.Slot == x.Slot && Paths.Same.Equals(v.Loop, x.Variant!.Loop)).ToArray();
                if (same is not { Length: > 1 } || penumbra.State(penumbra.Collection().Id, x.Variant!.Mod) is not { } state) continue;
                if (same.FirstOrDefault(v => state.Options.TryGetValue(v.Group, out var on) && on.Contains(v.Option)) is { } match) live[x.Slot] = x with { Variant = match };
            }
        }
        var worn = read.Mods.Where(m => m.Looks.Length > 0).SelectMany(m => penumbra.State(penumbra.Collection().Id, m.Dir) is { Enabled: true } state
            ? state.Options.SelectMany(o => o.Value.Select(name => (m.Dir, o.Key, name))) : []).ToHashSet();
        if (Mods.Length == 0) game.Note($"Found {read.Mods.Sum(m => m.Variants.Length)} animations in {read.Mods.Length} mods.");
        this.changes = changes;
        (Player, Problem, Root, Collection, Slots, Mods, Live, Set, History, OldBackups, Worn) = (who, "", root, collection, slots, read.Mods, live, read.Set, read.History, read.Old, worn);
        Playing = Slots.FirstOrDefault(s => s.Plays(game.Playing));
        // Another change can come after the one a message offers to undo.
        if (Notice is { Undo: { } offer } n && !History.Any(h => h.Path == offer.Path && h.Undoable)) Notice = n with { Undo = null };
        version++;
        if (subjects.Count > 24) subjects.Clear();
    }

    static OldBackup[] Backups(string home) => !Directory.Exists(home) ? [] : Directory.GetDirectories(home, PoseSet.Prefix + "*")
        .Select(d => Path.Combine(d, "Expression backups")).Where(Directory.Exists).Select(d => new OldBackup(d, Directory.GetDirectories(d).Length)).Where(b => b.Count > 0).ToArray();

    static Owner Own(string file, string route, string root, IReadOnlyDictionary<string, string> mods)
    {
        if (string.IsNullOrWhiteSpace(file) || file.Replace('\\', '/').Equals(route, StringComparison.OrdinalIgnoreCase)) return new(null, Variant.GameTitle, route, true);
        string full = file.Replace('/', '\\'), prefix = root + "\\";
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return new(null, Path.IsPathRooted(full) ? "another plugin" : "another game animation", full);
        string rel = full[prefix.Length..];
        int slash = rel.IndexOf('\\');
        if (slash <= 0) return new(null, "a loose file", full);
        // Penumbra may spell the folder differently than its own list.
        string dir = mods.Keys.FirstOrDefault(m => Paths.Same.Equals(m, rel[..slash])) ?? rel[..slash];
        return new(dir, mods.GetValueOrDefault(dir) is { Length: > 0 } title ? title : dir, rel[(slash + 1)..]);
    }

    static Dictionary<Slot, Live> Decode(Slot[] slots, Dictionary<string, Owner> owners, string root, ModEntry[] mods, PoseSet set)
    {
        var metas = new Dictionary<string, ModMeta?>(Paths.Same);
        ModMeta? Meta(string mod)
        {
            if (metas.TryGetValue(mod, out var meta)) return meta;
            try { meta = ModMeta.Read(Path.Combine(root, mod)); }
            catch (Exception e) when (Pap.IsDamage(e) || e is System.Text.Json.JsonException or UnauthorizedAccessException) { }
            return metas[mod] = meta;
        }
        var library = mods.ToDictionary(m => m.Dir, Paths.Same);
        var result = new Dictionary<Slot, Live>();
        foreach (var slot in slots)
        {
            var loop = owners[slot.Loop];
            var intro = slot.Intro == null ? null : owners[slot.Intro];
            Variant? variant = loop.Game ? Variant.Game(slot) : null;
            string look = "", file = loop.File;
            if (loop.Mod is { } mod)
            {
                bool changed = LookFiles.Managed(file), entry = intro?.Mod != null && Paths.Same.Equals(intro.Mod, mod) && LookFiles.Managed(intro.File);
                if ((changed || entry) && Meta(mod) is { } meta)
                    try
                    {
                        file = LookFiles.SourceOf(meta, slot.Loop, file);
                        if (changed) look = LookFiles.NameOf(meta, loop.File);
                        else if (LookFiles.GroupOf(intro!.File) == LookFiles.GroupId(meta, slot.Loop, file).ToString("N")) look = LookFiles.NameOf(meta, intro.File);
                    }
                    catch (IOException) { }
                if (Paths.Same.Equals(mod, set.Dir))
                {
                    var from = set.Poses.GetValueOrDefault(slot.Loop);
                    variant = new(set.Dir, from?.Title ?? "Saved pose", slot, "", from?.Label ?? "", "", file, intro != null && Paths.Same.Equals(intro.Mod, mod) && !LookFiles.Managed(intro.File) ? intro.File : null);
                }
                else variant = library.GetValueOrDefault(mod)?.Variants.FirstOrDefault(v => v.Slot == slot && Paths.Same.Equals(v.Loop, Paths.Canon(file)));
            }
            result[slot] = new(slot, loop, intro, variant, look);
        }
        return result;
    }

    internal bool Mine(Variant v) => Set != null && Paths.Same.Equals(v.Mod, Set.Dir);
    internal bool On(Variant v) => Live.GetValueOrDefault(v.Slot)?.Variant is { } on && on.Mod == v.Mod && on.OptionId == v.OptionId && Paths.Same.Equals(on.Loop, v.Loop);

    // The animation with its looks. They are read in the background, so the last known ones show meanwhile.
    internal Subject About(Variant variant)
    {
        string key = $"{variant.Mod}|{variant.Slot.Loop}|{variant.OptionId}|{variant.Loop}";
        if (!subjects.TryGetValue(key, out var subject)) subjects[key] = subject = new(variant);
        if (subject.Version != version && !subject.Loading && !variant.IsGame && Ready) main.Run(() => _ = Open(subject));
        return subject;
    }

    async Task Open(Subject subject)
    {
        subject.Loading = true;
        int at = version;
        var (variant, slot) = (subject.Variant, subject.Variant.Slot);
        var live = On(variant) ? Live[slot] : null;
        string folder = Path.Combine(Root, variant.Mod);
        try
        {
            subject.Book = await Task.Run(() =>
            {
                var own = slot is { Intro: { } route, PlaysIntro: true } ? game.File(route) : null;
                if (live == null) return new LookBook(folder, slot, variant.Loop, variant.Intro, new(own, null, body.Value));
                bool same = live.Intro?.Mod != null && Paths.Same.Equals(live.Intro.Mod, variant.Mod);
                return new LookBook(folder, slot, live.Loop.File, same ? live.Intro!.File : null, new(own, live.Intro is { Game: false } other && !same ? other.Title : null, body.Value));
            });
            subject.Problem = "";
        }
        catch (Exception e)
        {
            subject.Book = null;
            subject.Problem = e.GetBaseException().Message;
            if (!Pap.IsDamage(e)) game.Report(e, "Could not read an animation");
        }
        (subject.Version, subject.Loading) = (at, false);
    }

    // ---- Doing ----

    internal void Say(string text, Tone tone = Tone.Good, HistoryEntry? undo = null) => Notice = new(text, tone, undo, game.Now + (tone == Tone.Bad ? 20 : undo != null ? 14 : 8));
    internal void Dismiss() => Notice = null;

    void Do(string working, Func<Task> work)
    {
        if (Working != null) return;
        // An editor that still waits to open would get in the way of what comes next.
        (Working, EditNext) = (working, null);
        main.Run(async () =>
        {
            try { await work(); }
            catch (Exception e)
            {
                game.Report(e, working);
                var reason = e is IOException ? e : e.GetBaseException();
                Say(reason is FileNotFoundException or DirectoryNotFoundException ? "This animation is not there anymore. The list is up to date now." : reason.Message, Tone.Bad);
                await Load();
            }
            finally { Working = null; }
        });
    }

    internal void Play(Slot slot)
    {
        try { if (stage.Play(slot) is { } hint) Say(hint, Tone.Info); }
        catch (Exception e) { game.Report(e, "Could not play " + slot.Title); Say("The game did not accept that. " + e.GetBaseException().Message, Tone.Bad); }
    }

    // Shows a change on the character when that is wanted. Returns a hint for what to do otherwise.
    string Show(Slot slot)
    {
        if (!Settings.Replay) return slot.IsPose ? " Move a step to see it." : " Start it again to see it.";
        return stage.Play(slot) is { } hint ? " " + hint : "";
    }

    internal void TurnOn(Variant variant) => Do("Turning it on…", async () =>
    {
        string note = await Switch(variant, null);
        await Load();
        // Penumbra goes by names, so it always picks the first of two options that are called the same.
        if (Live.GetValueOrDefault(variant.Slot)?.Variant is not { } now || now.Mod != variant.Mod || !Paths.Same.Equals(now.Loop, variant.Loop))
            throw new IOException("Penumbra plays another option of this mod. Check the mod's settings in Penumbra.");
        Say($"{variant.Slot.Title} now plays {variant.Title}.{note}{Show(variant.Slot)}");
    });

    // Makes an animation win, with as few changes to the settings as possible.
    async Task<string> Switch(Variant v, Dictionary<string, string[]>? extra)
    {
        StopTrial(false);
        var collection = penumbra.Collection().Id;
        string note = "";
        if (Mine(v))
        {
            if (penumbra.State(collection, v.Mod) is not { Enabled: true }) penumbra.Enable(collection, v.Mod, true);
            foreach (var (group, options) in extra ?? []) penumbra.Choose(collection, v.Mod, group, options);
            note = await Win(collection, v);
            Share(v.Mod);
            return note;
        }
        if (Set?.Poses.ContainsKey(v.Slot.Loop) == true)
        {
            await Apply((await Task.Run(Own)).Take(v.Slot));
            note = " It replaced the one in your own set.";
        }
        var state = penumbra.State(collection, v.Mod);
        var (now, want) = await Task.Run(() =>
        {
            var meta = ModMeta.Read(Path.Combine(Root, v.Mod));
            return (meta.Settle(state?.Options), meta.SettingsFor(v.Slot.Loop, v.OptionId, state?.Options));
        });
        foreach (var (group, options) in extra ?? []) want[group] = options;
        if (state is not { Enabled: true }) penumbra.Enable(collection, v.Mod, true);
        foreach (var (group, options) in want)
            if (!now.TryGetValue(group, out var old) || !old.ToHashSet().SetEquals(options)) penumbra.Choose(collection, v.Mod, group, options);
        note += await Win(collection, v);
        Share(v.Mod);
        return note;
    }

    // Sync plugins look at a character again when a mod is switched on or off, but not when one of its options changes.
    // Without this, other players would keep seeing the old version until something else about the character changes.
    void Share(string mod)
    {
        var collection = penumbra.Collection().Id;
        // Only settings of the collection itself, because switching would replace inherited ones.
        if (!Settings.Share || penumbra.State(collection, mod, false) is not { Enabled: true }) return;
        // Settings locked by another plugin cannot be switched, and then nothing has to be sent either.
        try { penumbra.Enable(collection, mod, false); }
        catch (IOException) { return; }
        penumbra.Enable(collection, mod, true);
    }

    PoseSet Own() => new(Root, PoseSet.Name(Player!.Id, Player.Race), Home, Slots);

    // Another enabled mod can still be in front. Raise the priority just enough to pass it.
    async Task<string> Win(Guid collection, Variant v)
    {
        string beaten = "";
        Owner owner = new(null, "", "");
        for (int i = 0; i < 6; i++)
        {
            owner = Own((await penumbra.Resolve([v.Slot.Loop]))[0], v.Slot.Loop, Root, penumbra.Mods());
            if (owner.Mod != null && Paths.Same.Equals(owner.Mod, v.Mod)) return beaten == "" ? "" : $" Its priority is now above {beaten}.";
            if (owner.Mod is { } rival)
            {
                int top = Math.Max(penumbra.State(collection, rival)?.Priority ?? 0, penumbra.State(collection, v.Mod)?.Priority ?? 0);
                penumbra.Rank(collection, v.Mod, top + 1);
                beaten = owner.Title;
            }
            await Task.Delay(120);
        }
        throw new IOException(owner.Game ? "Penumbra does not play this animation yet. Check the mod's settings in Penumbra." : $"Penumbra still plays {owner.Title} here. Check the priorities in Penumbra.");
    }

    internal void TurnOff(Variant v)
    {
        if (Mine(v)) { TakeOut(v.Slot); return; }
        Do("Turning it off…", async () =>
        {
            StopTrial(false);
            var collection = penumbra.Collection().Id;
            var state = penumbra.State(collection, v.Mod);
            var off = v.Option == "" ? null : await Task.Run(() => ModMeta.Read(Path.Combine(Root, v.Mod)).Without(v.Slot.Loop, v.OptionId, state?.Options));
            if (off is { } change) penumbra.Choose(collection, v.Mod, change.Group, change.Options);
            else penumbra.Enable(collection, v.Mod, false);
            if (off != null) Share(v.Mod);
            await Load();
            string now = Live.GetValueOrDefault(v.Slot) is { Loop: { } loop } ? $" {v.Slot.Title} now plays {(loop.Game ? "the game's own animation" : loop.Title)}." : "";
            Say((off != null ? $"Switched off \"{v.Option}\"." : $"Turned off {v.Title}.") + now + Show(v.Slot));
        });
    }

    // The list can be a moment behind, so the mod is read again before a look is used.
    static async Task<LookBook> Fresh(Subject subject, string key)
    {
        var book = await Task.Run(subject.Book!.Again);
        if (key != "" && book.Looks.All(l => l.Key != key)) throw new IOException("This look is not there anymore. The list is up to date now.");
        return book;
    }

    internal void UseLook(Subject subject, string key) => Do("Changing the look…", async () =>
    {
        var v = subject.Variant;
        var book = await Fresh(subject, key);
        string name = book.NameOf(key);
        await Switch(v, book.Looks.Count > 0 ? new() { [book.Group] = [name] } : null);
        await Load();
        Say((key == "" ? $"{v.Slot.Title} is back to the original." : $"{v.Slot.Title} now uses \"{name}\".") + Show(v.Slot));
    });

    internal void Save(LookEditor editor, bool use, Action done) => Do("Saving the look…", async () =>
    {
        var (book, v, draft) = (editor.Book, editor.Variant, editor.Draft);
        StopTrial(false);
        await Apply(await Task.Run(() => (book = book.Again()).Save(draft, editor.Key)));
        done();
        string note = "";
        if (use) note = await Switch(v, new() { [book.Group] = [draft.Name] });
        await Load();
        Say($"Saved \"{draft.Name}\"." + (use ? note + Show(v.Slot) : ""), undo: Last());
    });

    internal void Delete(Subject subject, Look look) => Do("Deleting the look…", async () =>
    {
        StopTrial(false);
        var book = await Fresh(subject, look.Key);
        var change = await Task.Run(() => book.Delete(look.Key));
        await Apply(change);
        Share(subject.Variant.Mod);
        await Load();
        Say($"Deleted \"{look.Name}\".", undo: Last());
    });

    // Looks can be in many mods. Every mod is one change, so each can be undone.
    internal void Remove(IReadOnlyCollection<(ModEntry Mod, Made Look)> looks) => Do("Removing the looks…", async () =>
    {
        StopTrial(false);
        var mods = looks.GroupBy(l => l.Mod.Dir, l => l.Look.Mark).ToArray();
        foreach (var mod in mods)
        {
            await Apply(await Task.Run(() => LookFiles.Remove(Paths.Safe(Root, mod.Key), mod.ToHashSet())));
            Share(mod.Key);
        }
        await Load();
        string what = looks.Count == 1 ? $"\"{looks.First().Look.Name}\"" : looks.Count + " looks";
        if (mods.Length == 1) Say($"Removed {what} from {looks.First().Mod.Title}.", undo: Last());
        else Say($"Removed {what} from {mods.Length} mods. History can bring them back.");
    });

    // Adds a look with the broken joints put back, on top of the look in use.
    internal void Mend(Subject subject) => Do("Fixing the bones…", async () =>
    {
        var v = subject.Variant;
        StopTrial(false);
        var book = await Fresh(subject, "");
        var worn = book.Looks.Find(l => l.Key == book.Active);
        var fixes = book.Wrong.Where(f => f.Fixable).Select(f => f.Joint.Key).ToArray();
        if (fixes.Length == 0) throw new IOException("The bones of this animation are fine now.");
        string name = book.FreeName(worn == null ? "Fixed bones" : (worn.Name.Length > 40 ? worn.Name[..40].Trim() : worn.Name) + ", fixed bones", null);
        await Apply(await Task.Run(() => book.Save(new(name, worn?.Faces, worn?.Intro, fixes.Union(worn?.Fixes ?? []).ToArray()), null)));
        string note = await Switch(v, new() { [book.Group] = [name] });
        await Load();
        Say($"Added \"{name}\" and switched to it.{note}{Show(v.Slot)}", undo: Last());
    });

    // Copies an animation into the character's own set.
    internal void Put(Slot slot, Variant from, bool edit = false) => Do("Putting it in your set…", async () =>
    {
        StopTrial(false);
        var collection = penumbra.Collection().Id;
        var set = await Task.Run(Own);
        var change = await Task.Run(() => set.Put(slot, from, PoseSet.Fit(Root, from, slot, game.File), "Idle Pocket • " + set.Dir[^6..]));
        await Apply(change);
        if (!set.Exists) penumbra.Rank(collection, set.Dir, 1000);
        if (penumbra.State(collection, set.Dir) is not { Enabled: true }) penumbra.Enable(collection, set.Dir, true);
        string note = await Win(collection, new(set.Dir, "", slot, "", "", "", "", null));
        Share(set.Dir);
        await Load();
        if (edit) EditNext = slot;
        else Say($"{slot.Title} is now {from.Title}.{note}{Show(slot)}", undo: Last());
    });

    internal void TakeOut(Slot slot) => Do("Taking it out…", async () =>
    {
        StopTrial(false);
        await Apply((await Task.Run(Own)).Take(slot));
        Share(Set!.Dir);
        await Load();
        Say($"Took {slot.Title} out of your set.{Show(slot)}", undo: Last());
    });

    internal void Undo(HistoryEntry entry) => Do("Undoing…", async () =>
    {
        StopTrial(false);
        await Task.Run(() =>
        {
            var (before, after) = Changes.Versions(entry);
            return changes!.Undo(entry, Root, Reader(entry.Mod, after, before));
        });
        Share(entry.Mod);
        await Load();
        Say("Undone: " + entry.What + ".");
    });

    HistoryEntry? Last() => History.FirstOrDefault() is { Undoable: true } last ? last : null;

    // Writes a change and lets Penumbra read it. Everything is put back when Penumbra does not list the result.
    async Task Apply(Change change)
    {
        string mod = Path.GetFileName(change.Folder);
        var expected = ModMeta.Rows(ModMeta.Parse(change.After)["Groups"]).Where(LookFiles.IsLookGroup)
            .ToDictionary(g => ModMeta.Get(g, "Name"), g => ModMeta.Options(g).Select(o => ModMeta.Get(o, "Name")).ToArray());
        await Task.Run(() => changes!.Apply(change, change.Before != null ? Reader(mod, change.Before, change.After) : () => main.Call(() =>
        {
            penumbra.Add(mod, $"{TestingFolder}/{change.Title}");
            return Task.CompletedTask;
        }), () => main.Call(async () =>
        {
            for (int i = 0; ; i++)
            {
                var groups = penumbra.Groups(mod);
                if (penumbra.Mods().ContainsKey(mod) && expected.All(e => groups.TryGetValue(e.Key, out var now) && now.SequenceEqual(e.Value))) return;
                if (i == 20) throw new IOException(Refused);
                await Task.Delay(100);
            }
        })));
    }

    // Lets Penumbra read a changed mod, with every collection's settings as they were before the first try.
    Func<Task> Reader(string mod, byte[] from, byte[] to)
    {
        var renamed = LookFiles.Renamed(from, to);
        Dictionary<Guid, ModState>? kept = null;
        var aside = new List<Guid>();
        return async () =>
        {
            var groups = ModMeta.Read(Path.Combine(Root, mod)).Groups.Select(g => ModMeta.Get(g, "Name")).ToArray();
            await main.Call(() =>
            {
                kept ??= Keep(mod);
                try
                {
                    try { Reread(mod, groups, kept.Keys, aside); }
                    finally { Restore(mod, kept, renamed); }
                }
                catch (Exception e) when (e is not IOException) { throw new IOException(Refused, e); }
                return Task.CompletedTask;
            });
        };
    }

    // Penumbra keeps choices by the place of their group. When a group is gone or another one sits in its place, a reload
    // mixes them up or fails halfway, and then the mod is missing in the game. So its settings are put aside meanwhile,
    // where they go by the names of the groups. A collection that could not take them back stays in the list for the next try.
    void Reread(string mod, string[] groups, IEnumerable<Guid> collections, List<Guid> aside)
    {
        var known = penumbra.Groups(mod).Keys;
        Exception? trouble = null;
        try
        {
            if (!groups.Take(known.Count).SequenceEqual(known))
                foreach (var id in collections.Except(aside).ToArray())
                {
                    penumbra.Copy(id, mod, Aside);
                    aside.Add(id);
                }
            foreach (var id in aside) penumbra.Own(id, mod, false);
            penumbra.Reload(mod);
        }
        finally
        {
            foreach (var id in aside.ToArray())
                try
                {
                    penumbra.Copy(id, Aside, mod);
                    aside.Remove(id);
                    penumbra.Copy(id, Nothing, Aside);
                    penumbra.Own(id, mod, true);
                }
                catch (Exception e) { trouble ??= e; }
        }
        if (trouble != null) throw new IOException(Refused, trouble);
    }

    Dictionary<Guid, ModState> Keep(string mod)
    {
        var result = new Dictionary<Guid, ModState>();
        foreach (var id in penumbra.Collections().Keys)
            if (penumbra.State(id, mod, false) is { } state) result[id] = state;
        return result;
    }

    // Adding or removing an option can shift what a collection had chosen in its group, so that is put back by name.
    void Restore(string mod, Dictionary<Guid, ModState> kept, Dictionary<(string Group, string Name), string> renamed)
    {
        var groups = penumbra.Groups(mod);
        foreach (var (collection, before) in kept)
        {
            var now = penumbra.State(collection, mod, false);
            foreach (var (group, chosen) in before.Options)
            {
                if (!groups.TryGetValue(group, out var options)) continue;
                var want = chosen.Select(o => renamed.TryGetValue((group, o), out var name) && options.Contains(name) ? name : o).Where(options.Contains).ToArray();
                if (want.Length == 0 && chosen.Count > 0 && options.Contains(LookFiles.Original)) want = [LookFiles.Original];
                if (want.Length < chosen.Count && want.Length == 0) continue;
                if (now?.Options.GetValueOrDefault(group) is { } have && have.ToHashSet().SetEquals(want)) continue;
                penumbra.Choose(collection, mod, group, want);
            }
        }
    }

    // ---- Trying ----

    internal void Try(Variant variant, Slot? slot = null)
    {
        bool move = slot != null || variant.IsGame;
        slot ??= variant.Slot;
        Do("Getting it ready…", async () =>
        {
            var state = move ? null : penumbra.State(penumbra.Collection().Id, variant.Mod);
            var files = await Task.Run(() =>
            {
                if (move) return Stash(PoseSet.Fit(Root, variant, slot, game.File));
                string folder = Paths.Safe(Root, variant.Mod);
                var meta = ModMeta.Read(folder);
                return Full(folder, meta.Files(meta.SettingsFor(slot.Loop, variant.OptionId, state?.Options)));
            });
            Begin(new(variant.Title, slot, variant, false, move, penumbra.Collection().Id), files);
        });
    }

    internal void Preview(LookEditor editor) => Do("Getting it ready…", async () =>
    {
        var (book, v, draft) = (editor.Book, editor.Variant, editor.Draft);
        var state = penumbra.State(penumbra.Collection().Id, v.Mod);
        bool on = On(v);
        var files = await Task.Run(() =>
        {
            var all = Full(book.Folder, book.Files(state?.Options, v.OptionId));
            // What is switched on already plays with everything that belongs to it.
            if (on) all = all.Where(f => Paths.Same.Equals(f.Key, book.Slot.Loop) || Paths.Same.Equals(f.Key, book.Slot.Intro)).ToDictionary();
            foreach (var (route, file) in Stash(book.Render(draft, editor.Key))) all[route] = file;
            return all;
        });
        Begin(new(draft.Name, book.Slot, v, true, false, penumbra.Collection().Id), files);
    });

    void Begin(Trial trial, Dictionary<string, string> files)
    {
        StopTrial(false);
        penumbra.Try(trial.Collection, files);
        Trial = trial;
        Notice = null;
        if (stage.Play(trial.Slot) is { } hint) Say(hint, Tone.Info);
    }

    internal void StopTrying() => main.Run(() => { if (Trial != null) { StopTrial(true); _ = Load(); } });

    void StopTrial(bool redraw)
    {
        if (Trial is not { } trial) return;
        Trial = null;
        try
        {
            penumbra.StopTrying(trial.Collection);
            if (redraw && trial.Slot.IsPose && Playing == trial.Slot) penumbra.Redraw();
        }
        // It is over anyway when Penumbra was closed or the collection is gone.
        catch (Exception e) { game.Report(e, "Could not end the preview"); }
    }

    static Dictionary<string, string> Full(string folder, Dictionary<string, string> files) => files.ToDictionary(f => f.Key, f => Paths.Safe(folder, f.Value));

    // The game keeps files open, so every preview gets a folder of its own and old ones go when they can.
    Dictionary<string, string> Stash(Dictionary<string, byte[]> files)
    {
        string all = Path.Combine(Home, "Preview"), folder = Path.Combine(all, Guid.NewGuid().ToString("N")[..12]);
        if (Directory.Exists(all))
            foreach (var old in Directory.GetDirectories(all))
                try { Directory.Delete(old, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Directory.CreateDirectory(folder);
        var result = new Dictionary<string, string>();
        foreach (var (route, bytes) in files) File.WriteAllBytes(result[route] = Path.Combine(folder, Path.GetFileName(route)), bytes);
        return result;
    }

    internal void ShowInPenumbra(string mod)
    {
        try { penumbra.Show(mod); }
        catch (Exception e) { game.Report(e, "Could not open Penumbra"); Say("Penumbra did not open. " + e.GetBaseException().Message, Tone.Bad); }
    }

    internal void OpenFolder(string folder)
    {
        try { game.OpenFolder(folder); }
        catch (Exception e) { Say("The folder could not be opened. " + e.Message, Tone.Bad); }
    }
}
