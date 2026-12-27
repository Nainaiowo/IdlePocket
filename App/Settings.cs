using System.Text.Json;

namespace IdlePocket;

internal sealed class Settings
{
    // Show a change right away by playing the animation again.
    public bool Replay { get; set; } = true;
    // Let sync plugins send a change to others right away.
    public bool Share { get; set; } = true;
    public HashSet<string> Stars { get; set; } = [];
    // Animations whose bones are fine the way they are.
    public HashSet<string> Ignored { get; set; } = [];

    string file = "";

    internal static Settings Load(string file)
    {
        Settings? result = null;
        try { if (File.Exists(file)) result = JsonSerializer.Deserialize<Settings>(File.ReadAllText(file)); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        result ??= new();
        result.Stars ??= [];
        result.Ignored ??= [];
        result.file = file;
        return result;
    }

    internal void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(this));
            File.Move(file + ".tmp", file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    internal bool Starred(Variant v) => Stars.Contains(Mark(v));
    internal void Toggle(Variant v)
    {
        if (!Stars.Remove(Mark(v))) Stars.Add(Mark(v));
        Save();
    }
    internal bool Ignores(Variant v) => Ignored.Contains(Mark(v));
    internal void Ignore(Variant v) { Ignored.Add(Mark(v)); Save(); }
    static string Mark(Variant v) => v.Mod + "|" + v.Slot.Loop + "|" + v.Loop;
}
