using System.Security.Cryptography;
using System.Text.Json;

namespace IdlePocket;

// One edit to a mod folder. New files always get a folder of their own, so nothing the game
// has open is ever overwritten. Before is null when the mod does not exist yet.
internal sealed record Change(string Folder, string Title, string What, byte[]? Before, byte[] After,
    Dictionary<string, byte[]> Files, string[] Retired);

internal sealed record HistoryEntry(string Path, string Mod, string Title, string What, DateTime When, bool Undoable, bool Undone);

// Applies edits, keeps what they replaced, and can put it back.
internal sealed class Changes(string home)
{
    sealed record Added(string Path, string Hash);
    sealed record Note(string Mod, string Title, string What, DateTime When, Added[] Added, string[] Retired, bool Created, bool Undone = false);

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    const string Unreadable = "The saved copy of this change could not be read.",
        Lost = "The change was taken back, but Penumbra could not read the mod again. Press Rediscover Mods in Penumbra.",
        Stuck = "Penumbra did not accept the change, and something else was using the mod, so it could not be taken back. Press Rediscover Mods in Penumbra and look at the mod there.";
    internal readonly string Home = home;
    string Log => Path.Combine(Home, "History");

    static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    static bool Trouble(Exception e) => e is IOException or UnauthorizedAccessException;

    static void Swap(string folder, byte[] meta)
    {
        string next = Path.Combine(folder, ".idlepocket-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(next, meta);
            Paths.Replace(Path.Combine(folder, "meta.json"), next);
        }
        finally { Drop(folder, [next]); }
    }

    // Puts the metadata back as long as nothing else has changed it in the meantime.
    static bool Back(string folder, byte[] from, byte[] to)
    {
        try
        {
            if (!ModMeta.Equal(Paths.Read(Path.Combine(folder, "meta.json")), from)) return false;
            Swap(folder, to);
            return true;
        }
        catch (Exception e) when (Trouble(e)) { return false; }
    }

    // Clears up behind an edit. What is still in use stays behind, which is harmless.
    static void Drop(string folder, IEnumerable<string> files)
    {
        foreach (string file in files)
            try { File.Delete(file); Prune(folder, file); } catch (Exception e) when (Trouble(e)) { }
    }

    static void Prune(string folder, string file)
    {
        for (var dir = Path.GetDirectoryName(file)!; dir.Length > folder.Length && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any(); dir = Path.GetDirectoryName(dir)!)
            Directory.Delete(dir);
    }

    // reload makes Penumbra read the mod again, verify throws when the result is not what was asked for.
    internal async Task Apply(Change change, Func<Task> reload, Func<Task> verify)
    {
        string folder = change.Folder, meta = Path.Combine(folder, "meta.json");
        bool created = change.Before == null;
        void Match() { if (!Paths.Read(meta).AsSpan().SequenceEqual(change.Before)) throw new IOException("This mod was changed somewhere else in the meantime. Try again."); }
        if (!created) Match();
        else if (Directory.Exists(folder)) throw new IOException("A folder with this name already exists: " + folder);
        string note = Path.Combine(Log, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff") + "-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(note);
        if (!created) File.WriteAllBytes(Path.Combine(note, "before.json"), change.Before!);
        File.WriteAllBytes(Path.Combine(note, "after.json"), change.After);
        void Done(string[] retired) => Save(note, new(Path.GetFileName(folder), change.Title, change.What, DateTime.UtcNow,
            change.Files.Select(f => new Added(f.Key, Hash(f.Value))).ToArray(), retired, created));
        var written = new List<string>();
        bool swapped = false;
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var (rel, bytes) in change.Files)
            {
                string path = Paths.Safe(folder, rel);
                if (File.Exists(path))
                {
                    if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) throw new IOException("Another file is in the way: " + rel);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                written.Add(path);
                stream.Write(bytes);
            }
            if (!created) Match();
            Swap(folder, change.After);
            swapped = true;
            await reload();
            await verify();
        }
        catch (Exception e)
        {
            bool back = !swapped || created || Back(folder, change.After, change.Before!);
            if (back)
            {
                // Take back only what this edit did. Anything else that is there now stays.
                Drop(folder, created ? written.Append(meta) : written);
                try
                {
                    if (created && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
                    Directory.Delete(note, true);
                }
                catch (Exception busy) when (Trouble(busy)) { }
            }
            // It stays in the mod, so it needs its files and belongs in the history.
            else Done([]);
            if (swapped && !created) await Again(reload, back, e);
            throw;
        }
        Done(change.Retired.Where(rel => Retire(folder, rel, Path.Combine(note, "files"))).ToArray());
    }

    // Whatever is in the file now has to be read as well. Until then the mod can be missing in the game.
    static async Task Again(Func<Task> reload, bool back, Exception why)
    {
        var trouble = new List<Exception> { why };
        try { await reload(); }
        catch (Exception e) { trouble.Add(e); }
        if (!back || trouble.Count > 1) throw new IOException(back ? Lost : Stuck, new AggregateException(trouble));
    }

    // Keeps a replaced file with the metadata that used it. One that is still in use stays behind, which is harmless.
    static bool Retire(string folder, string rel, string to)
    {
        try
        {
            string from = Paths.Safe(folder, rel), saved = Paths.Safe(to, rel);
            if (!File.Exists(from)) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
            File.Copy(from, saved, true);
            File.Delete(from);
            Prune(folder, from);
            return true;
        }
        catch (Exception e) when (Trouble(e)) { return false; }
    }

    static void Save(string note, Note value) => File.WriteAllText(Path.Combine(note, "change.json"), JsonSerializer.Serialize(value, Json));
    static Note? Load(string note)
    {
        try { return JsonSerializer.Deserialize<Note>(File.ReadAllText(Path.Combine(note, "change.json"))); }
        catch (Exception e) when (Trouble(e) || e is JsonException) { return null; }
    }

    // Newest first. An edit can be undone while its mod is still exactly as the edit left it.
    internal HistoryEntry[] List(string root)
    {
        if (!Directory.Exists(Log)) return [];
        var current = new Dictionary<string, byte[]?>(Paths.Same);
        var result = new List<HistoryEntry>();
        foreach (var note in Directory.GetDirectories(Log).OrderDescending(StringComparer.Ordinal))
        {
            if (Load(note) is not { } n) continue;
            bool can = false;
            if (!n.Undone && !n.Created)
                try
                {
                    if (!current.TryGetValue(n.Mod, out var now))
                        current[n.Mod] = now = File.ReadAllBytes(Path.Combine(Paths.Safe(root, n.Mod), "meta.json"));
                    can = now != null && ModMeta.Equal(now, File.ReadAllBytes(Path.Combine(note, "after.json")));
                }
                catch (Exception e) when (Trouble(e)) { current[n.Mod] = null; }
            result.Add(new(note, n.Mod, n.Title, n.What, n.When.ToLocalTime(), can, n.Undone));
        }
        return result.ToArray();
    }

    // The metadata of a mod before and after a change.
    internal static (byte[] Before, byte[] After) Versions(HistoryEntry entry)
    {
        try { return (File.ReadAllBytes(Path.Combine(entry.Path, "before.json")), File.ReadAllBytes(Path.Combine(entry.Path, "after.json"))); }
        catch (Exception e) when (Trouble(e)) { throw new IOException(Unreadable, e); }
    }

    internal async Task Undo(HistoryEntry entry, string root, Func<Task> reload)
    {
        var note = Load(entry.Path) ?? throw new IOException(Unreadable);
        string folder = Paths.Safe(root, note.Mod), kept = Path.Combine(entry.Path, "files");
        var (before, after) = Versions(entry);
        var now = Paths.Read(Path.Combine(folder, "meta.json"));
        if (note.Undone || note.Created || !ModMeta.Equal(now, after)) throw new IOException("This mod has changed since then. Undo the newer changes first.");
        var missing = note.Retired.Where(rel => !File.Exists(Paths.Safe(folder, rel))).ToArray();
        if (missing.Any(rel => !File.Exists(Paths.Safe(kept, rel)))) throw new IOException(Unreadable);
        var restored = new List<string>();
        bool swapped = false;
        try
        {
            foreach (var rel in missing)
            {
                string to = Paths.Safe(folder, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                restored.Add(to);
                File.Copy(Paths.Safe(kept, rel), to);
            }
            Swap(folder, before);
            swapped = true;
            await reload();
        }
        catch (Exception e)
        {
            bool back = !swapped || Back(folder, before, now);
            if (back) Drop(folder, restored);
            else Save(entry.Path, note with { Undone = true });
            if (swapped) await Again(reload, back, e);
            throw;
        }
        foreach (var added in note.Added)
            try
            {
                string path = Paths.Safe(folder, added.Path);
                if (File.Exists(path) && Hash(File.ReadAllBytes(path)) == added.Hash) Retire(folder, added.Path, Path.Combine(entry.Path, "undone"));
            }
            catch (Exception e) when (Trouble(e)) { }
        Save(entry.Path, note with { Undone = true });
    }
}
