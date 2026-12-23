namespace IdlePocket;

internal sealed record IdleOwner(string Title, string? DirectoryName, string File, bool Vanilla = false);
internal sealed record LivePose(IdleOwner Loop, IdleOwner? Start)
{
    public bool Split => Start != null && !(Start.Vanilla && Loop.Vanilla)
        && (Start.DirectoryName == null || !string.Equals(Start.DirectoryName, Loop.DirectoryName, StringComparison.OrdinalIgnoreCase));
}
internal static class LiveIdles
{
    // Penumbra resolves all paths using the local player's effective collection in one call.
    public static string[] Routes(int race) => Enumerable.Range(0, 7)
        .SelectMany(i => i == 0 ? new[] { Pap.Route(race, 0, false) } :
            new[] { Pap.Route(race, i, false), Pap.Route(race, i, true) }).ToArray();

    public static LivePose[] Decode(string root, IReadOnlyDictionary<string, string> mods, string[] routes, string[] resolved)
    {
        if (routes.Length != 13 || resolved.Length != routes.Length)
            throw new InvalidDataException("Penumbra returned an incomplete idle list.");
        var owners = Resolve(root, mods, routes, resolved);
        LivePose[] result = new LivePose[7];
        result[0] = new(owners[0], null);
        for (int i = 1; i < 7; i++) result[i] = new(owners[i * 2 - 1], owners[i * 2]);
        return result;
    }

    internal static IdleOwner[] Resolve(string root, IReadOnlyDictionary<string, string> mods, string[] routes, string[] resolved)
    {
        if (routes.Length != resolved.Length) throw new InvalidDataException("Penumbra returned an incomplete animation list.");
        var names = new Dictionary<string, string>(mods, StringComparer.OrdinalIgnoreCase);
        string prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        IdleOwner Owner(int k)
        {
            string file = resolved[k];
            if (string.IsNullOrWhiteSpace(file)) return new("Unresolved", null, routes[k]);
            if (file.Replace('\\', '/').Equals(routes[k], StringComparison.OrdinalIgnoreCase))
                return new("Vanilla", null, routes[k], true);
            if (!Path.IsPathFullyQualified(file))
                return new(file.StartsWith("chara/", StringComparison.OrdinalIgnoreCase) ? "Game file swap" : "Other redirect", null, file);
            string full = Path.GetFullPath(file);
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return new("External file", null, file);
            string rel = full[prefix.Length..];
            int slash = rel.IndexOf(Path.DirectorySeparatorChar);
            if (slash <= 0) return new("Other redirect", null, full);
            var folder = rel[..slash];
            return new(names.TryGetValue(folder, out var title) && !string.IsNullOrWhiteSpace(title) ? title : folder, folder, full);
        }

        return Enumerable.Range(0, routes.Length).Select(Owner).ToArray();
    }
}
