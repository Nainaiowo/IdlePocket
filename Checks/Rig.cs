using System.Text.Json;
using IdlePocket;

// The whole plugin with a stand-in for the game and Penumbra, and what a check needs to click through it.
internal sealed class Rig : IDisposable
{
    internal readonly FakeGame Game;
    internal readonly FakePenumbra Penumbra;
    internal readonly Pocket Pocket;

    internal Rig(Test t, Slot[] slots, string temp)
    {
        Game = new FakeGame(_ => slots, t.Find) { Known = slots };
        Penumbra = new FakePenumbra(Root(temp));
        Penumbra.Discover();
        Pocket = new Pocket(Game, Penumbra, Settings.Load(Path.Combine(temp, "settings.json")));
    }

    public void Dispose() => Pocket.Dispose();

    internal static string Root(string temp) => Path.Combine(temp, "mods");

    // Writes a mod the way Penumbra stores it.
    internal static void Mod(string temp, string name, Dictionary<string, byte[]> files, object data, params object[] groups)
    {
        string folder = Path.Combine(Root(temp), name);
        Directory.CreateDirectory(folder);
        foreach (var (file, bytes) in files) File.WriteAllBytes(Path.Combine(folder, file), bytes);
        File.WriteAllBytes(Path.Combine(folder, "meta.json"), JsonSerializer.SerializeToUtf8Bytes(new { FileVersion = 4, Identifier = Guid.NewGuid(), Name = name, DefaultData = new { Files = data }, Groups = groups }));
    }
    internal static object Option(string name, Dictionary<string, string> files) => new { Id = Guid.NewGuid().ToString(), Name = name, Files = files };

    // Lets time pass until something is done.
    internal void Until(Func<bool> done, string what)
    {
        for (int i = 0; i < 3000; i++)
        {
            Pocket.Tick();
            Game.Time += .02;
            if (done()) return;
            Thread.Sleep(1);
        }
        throw new InvalidOperationException($"Timed out: {what}. {Pocket.Problem} {Pocket.Notice?.Text} {string.Join(" / ", Game.Problems)}");
    }
    internal void Settle(string what) => Until(() => Pocket.Working == null && !Pocket.Loading, what);
    internal void Fine(string what) { Settle(what); Test.Check(Pocket.Notice is not { Tone: Tone.Bad }, what + ": " + Pocket.Notice?.Text); }

    internal Variant Find(string mod, string option, Slot slot) => Pocket.Mods.Single(m => m.Dir == mod).Variants.Single(v => v.Option == option && v.Slot == slot);
    internal Subject Read(Variant v)
    {
        Until(() => { var s = Pocket.About(v); return !s.Loading && (s.Book != null || s.Problem != "") && !Pocket.Loading; }, "reading " + v.Title);
        Settle("reading");
        Pocket.About(v);
        Until(() => !Pocket.About(v).Loading, "reading");
        return Pocket.About(v);
    }
    // Every file of a mod.
    internal Dictionary<string, byte[]> Tree(string mod)
    {
        string folder = Path.Combine(Penumbra.Root, mod);
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(folder, f), File.ReadAllBytes, Paths.Same);
    }
    internal bool Same(Dictionary<string, byte[]> before, string mod)
    {
        var now = Tree(mod);
        return now.Count == before.Count && before.All(f => now.TryGetValue(f.Key, out var bytes) && bytes.AsSpan().SequenceEqual(f.Value));
    }
    internal string[] Chosen(Guid collection, string mod, string group) => Penumbra.State(collection, mod)?.Options.GetValueOrDefault(group)?.ToArray() ?? [];

    // Adds a look with one face.
    internal void Look(Variant v, string face, bool use)
    {
        var editor = new LookEditor(Read(v).Book!, v, null);
        editor.Wear(face);
        Pocket.Save(editor, use, () => { });
        Fine("a look with " + face);
    }
}
