using System.Diagnostics;
using IdlePocket;
using Lumina;
using Lumina.Excel.Sheets;

// Usage: Checks <game/sqpack> <files|tracks|bones|looks|poses|app|groups|trouble|order|mods|all> [Penumbra mod folder] [part] [parts]
// Everything except "mods" only needs the game. "mods" reads installed mods and never writes to them.
// It can be split into parts that run side by side.
if (args.Length < 2) throw new ArgumentException("Pass the game's sqpack directory and the checks to run.");
var watch = Stopwatch.StartNew();
Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
using var game = new GameData(args[0], new LuminaOptions { LoadMultithreaded = false });
var t = new Test(game);
foreach (var name in args[1] == "all" ? ["files", "tracks", "bones", "looks", "poses", "app", "groups", "trouble", "order"] : args[1].Split(','))
{
    switch (name)
    {
        case "files": FileChecks.Run(t); break;
        case "tracks": TrackChecks.Run(t); break;
        case "bones": BoneChecks.Run(t); break;
        case "looks": LookChecks.Run(t); break;
        case "poses": PoseChecks.Run(t); break;
        case "app": PocketChecks.Run(t); break;
        case "groups": GroupChecks.Scenes(t); break;
        case "trouble": GroupChecks.Trouble(t); break;
        case "order": GroupChecks.Order(t); break;
        case "mods": ModChecks.Run(t, args[2], args.Length > 4 ? int.Parse(args[3]) : 1, args.Length > 4 ? int.Parse(args[4]) : 1); break;
        default: throw new ArgumentException("Unknown checks: " + name);
    }
}
Console.WriteLine($"Done in {watch.Elapsed.TotalSeconds:0.0} s.");

internal sealed class Test(GameData game)
{
    internal static int[] Races => IdlePocket.Slots.Races;
    internal static readonly string[] Keys = Faces.All.Select(f => f.Key).ToArray();

    internal bool Exists(string path) => game.FileExists(path);
    internal byte[]? Find(string path) => game.FileExists(path) ? game.GetFile(path)?.Data : null;
    internal byte[] File(string path) => Find(path) ?? throw new InvalidOperationException("The game has no " + path);
    internal Slot[] Slots(int race) => IdlePocket.Slots.All(race, game.GetExcelSheet<Emote>()!, game.GetExcelSheet<ActionTimeline>()!, game.FileExists);

    internal static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException("Failed: " + what); }
    internal static void Fails(System.Action action, string what)
    {
        try { action(); }
        catch (Exception e) when (Pap.IsDamage(e)) { return; }
        throw new InvalidOperationException("Accepted: " + what);
    }
    internal static async Task FailsAsync(Func<Task> action, string what)
    {
        try { await action(); }
        catch (Exception e) when (Pap.IsDamage(e)) { return; }
        throw new InvalidOperationException("Accepted: " + what);
    }
}
