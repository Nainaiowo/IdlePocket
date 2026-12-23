using System.Text.Json;
namespace IdlePocket;

internal static class Output
{
    public static Sheet Load(string home)
    {
        string f = Library.Safe(home, "picks.json");
        if (!File.Exists(f)) return Sheet.Empty();
        var s = JsonSerializer.Deserialize<Sheet>(File.ReadAllText(f));
        return s is { Assignments.Length: 7 } && s.Id != Guid.Empty ? s : throw new IOException("The saved idle list could not be read.");
    }

    public static void Publish(string root, string home, Package p, Action<bool> register, Action<bool> undo)
    {
        string dst = Library.Safe(root, p.Folder);
        string history = Library.Safe(home, "History/" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(history);
        var old = Directory.Exists(dst);
        string plan = Library.Safe(home, "picks.json");
        string saved = Path.Combine(history, "picks.json");
        string prior = Path.Combine(history, "previous");
        if (old)
        {
            string meta = Library.Safe(dst, "meta.json");
            if (!File.Exists(plan) || !File.Exists(meta)) throw new IOException("Existing folder is unmanaged. Left it untouched.");
            using var doc = JsonDocument.Parse(File.ReadAllBytes(meta));
            if (Load(home).Id != p.Sheet.Id || doc.RootElement.GetProperty("Identifier").GetGuid() != p.Sheet.Id)
                throw new IOException("That folder belongs to a different mod. Left it untouched.");
            foreach (var file in Directory.EnumerateFileSystemEntries(dst))
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new IOException("Refusing to replace linked files.");
            }
        }
        string tmp = Path.Combine(history, "next.json");
        File.WriteAllText(tmp, JsonSerializer.Serialize(p.Sheet, Library.Json));
        if (File.Exists(plan)) File.Copy(plan, saved);
        bool placed = false, started = false, wrote = false;
        try
        {
            if (old) Directory.Move(dst, prior);
            Directory.Move(p.Stage, dst); placed = true;
            File.Move(tmp, plan, true); wrote = true;
            started = true; register(old);
        }
        catch
        {
            if (placed) Directory.Move(dst, Path.Combine(history, "failed"));
            if (old && Directory.Exists(prior)) Directory.Move(prior, dst);
            if (wrote)
            {
                if (File.Exists(saved)) File.Copy(saved, plan, true);
                else File.Move(plan, Path.Combine(history, "failed.json"));
            }
            if (started) undo(old);
            throw;
        }
    }
}
