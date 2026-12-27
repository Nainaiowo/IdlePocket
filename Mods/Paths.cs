namespace IdlePocket;

internal static class Paths
{
    internal static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;

    // Penumbra writes mod files with either slash.
    internal static string Canon(string path) => path.Replace('/', '\\');

    // Joins a path from a mod to its folder without ever leaving it or following a link.
    internal static string Safe(string parent, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':')) throw new IOException("This mod contains an invalid file path.");
        string path = Path.GetFullPath(parent);
        foreach (var part in relative.Split('/', '\\'))
        {
            if (part is "" or "." or ".." || part.TrimEnd(' ', '.') != part) throw new IOException("This mod contains an invalid file path.");
            path = Path.Combine(path, part);
            if ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("This mod uses linked files, which Idle Pocket leaves alone.");
        }
        return path;
    }

    // Penumbra packs files after writing them and virus scanners look at them, and meanwhile nobody else gets in.
    // Both of these wait up to two seconds for that, so they are only for work in the background.
    internal static byte[] Read(string file)
    {
        byte[] bytes = [];
        Wait(() => bytes = File.ReadAllBytes(file), false);
        return bytes;
    }

    // Windows says "denied" when the file to replace is open.
    internal static void Replace(string file, string with) => Wait(() => File.Move(with, file, true), true);

    static void Wait(Action step, bool denied)
    {
        for (int i = 0; ; i++)
            try { step(); return; }
            catch (Exception e) when ((e.HResult & 0xffff) is 32 or 33 || denied && e is UnauthorizedAccessException)
            {
                if (i == 40) throw new IOException("Another program is using this mod right now. Try again in a moment.", e);
                Thread.Sleep(50);
            }
    }
}
