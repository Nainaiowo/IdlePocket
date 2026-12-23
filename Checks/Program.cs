using IdlePocket;
using Lumina;
using Lumina.Excel.Sheets;
using System.Text.Json;
using System.Text.Json.Nodes;

if (args.Length != 1) throw new ArgumentException("Pass the game's sqpack directory.");
using var game = new GameData(args[0], new LuminaOptions { LoadMultithreaded = false });
static void Check(bool ok, string test)
{
    if (!ok) throw new InvalidOperationException(test);
}
static bool Enabled(JsonNode? condition, HashSet<string> ids) => condition?["Type"]?.ToString() switch
{
    null => true,
    "Setting" => ids.Contains(condition["Setting"]!.ToString()),
    "Not" => !Enabled(condition["Condition"], ids),
    "And" => condition["Conditions"]!.AsArray().All(c => Enabled(c, ids)),
    "Or" => condition["Conditions"]!.AsArray().Any(c => Enabled(c, ids)),
    _ => throw new InvalidDataException()
};
var emotes = game.GetExcelSheet<Emote>()!;
var timelines = game.GetExcelSheet<ActionTimeline>()!;
const int race = 801;
var dances = Dance.Catalog(emotes, timelines, race, game.FileExists, false);
var song = dances.Single(d => d.Key == "emote_sp/sp05_loop" && d.Model == race);
Check(dances.Any(d => d.Key == "emote/dance04_loop" && d.Model == 101), "shared dance");
Check(dances.Any(d => d.Key == "emote/dance16_loop" && d.Timelines.Contains(7392)), "current dance");
Check(Dance.Catalog(emotes, timelines, race, game.FileExists, true).Length > dances.Length, "other emotes");
var keys = Pap.Faces.Keys.Where(k => k != "").ToArray();
int files = 0;
foreach (string path in dances.SelectMany(d => d.Routes()).Distinct())
{
    if (game.GetFile(path)?.Data is not { } raw) continue;
    var original = new Pap(raw);
    foreach (var key in keys)
    {
        var changed = new Pap(original.WithDanceExpression(key));
        Check(changed.DanceFace() == Pap.Faces[key], "face name");
        Check(original.Hkx.AsSpan().SequenceEqual(changed.Hkx), "dance motion");
        Check(original.Tracks.Count == changed.Tracks.Count, "track count");
        for (int i = 0; i < original.Tracks.Count; i++)
        {
            var old = original.Tracks[i];
            var next = changed.Tracks[i];
            Check(old.Header.SequenceEqual(next.Header), "PAP header");
            if (i > 0) Check(old.Timeline.SequenceEqual(next.Timeline), "secondary timeline");
            int pos = Pap.Entries(old.Timeline).First(x => x.code.StartsWith('C')).pos;
            Check(next.Timeline.AsSpan().IndexOf(old.Timeline.AsSpan(pos)) >= 0, "event block and relative data");
        }
    }
    files++;
}
Console.WriteLine($"Passed {files} game animations × {keys.Length} faces, including events and motion.");
var dir = Directory.CreateTempSubdirectory("IdlePocket-check-");
try
{
    string root = Path.Combine(dir.FullName, "mods");
    string folder = Path.Combine(root, "Test");
    string home = Path.Combine(dir.FullName, "backups");
    Directory.CreateDirectory(folder);
    var mods = new Dictionary<string, string> { ["Test"] = "Test dance" };
    var routes = song.Routes();
    var paths = new[] { "loop.pap", "start.pap" };
    var resolved = paths.Select(p => Path.Combine(folder, p)).ToArray();
    for (int i = 0; i < paths.Length; i++) File.WriteAllBytes(resolved[i], game.GetFile(routes[i])!.Data);
    var ids = Enumerable.Range(0, 96).Select(_ => Guid.NewGuid().ToString()).ToArray();
    var groups = ids.Chunk(32).Select((chunk, g) => new
    {
        Name = "Group " + g, Type = "Multi", Priority = 3 - g,
        Options = chunk.Select((id, i) => new
        {
            Id = id, Name = $"Option {g}.{i}",
            Files = new Dictionary<string, string> { [routes[0]] = id == ids.Last() ? paths[0] : "other.pap", [routes[1]] = paths[1] }
        })
    });
    var metadata = JsonSerializer.SerializeToUtf8Bytes(new { FileVersion = 4, Identifier = Guid.NewGuid(), Groups = groups });
    var metaPath = Path.Combine(folder, "meta.json");
    File.WriteAllBytes(metaPath, metadata);
    var installed = Library.Scan(root, mods, race, [song]).Single();
    var choice = installed.Choices.Single();
    Check(!Library.Read(root, "Test", "Test", race).Choices.Any(), "dance omitted from idle list");
    Check(!LiveDance.Decode([song], root, mods, routes).Any(), "vanilla read-only");
    var live = LiveDance.Decode([song], root, mods, resolved).Single();
    Check(live.Owns(choice, song, paths[0]), "matching mod variant");
    var split = LiveDance.Decode([song], root, mods, [resolved[0], routes[1]]).Single();
    Check(split.Target(root).Start == null, "separate entry untouched");
    try { live.CheckCurrent(routes); throw new Exception("Changed selection accepted"); } catch (IOException) { }
    var target = live.Target(root);
    var options = new ExpressionOptions(target);
    var edit = options.Prepare(["wink", "smile"]);
    Check(edit.Files.Count == 4 && edit.Options[0] == "Original", "entry and loop");
    var group = JsonNode.Parse(edit.After)!["Groups"]!.AsArray().Last()!;
    var rule = group["Condition"];
    Check(Enabled(rule, [ids.Last()]) && !Enabled(rule, []), "active choice");
    foreach (var earlier in ids.SkipLast(1)) Check(!Enabled(rule, [earlier, ids.Last()]), "higher priority wins");
    Check(group["Options"]![0]!["Files"] == null, "Original has no redirects");
    try
    {
        ExpressionOptions.Publish(edit, home, () => { }, () => throw new IOException("simulated failure"));
        throw new Exception("Verification failure ignored");
    }
    catch (IOException e) when (e.Message == "simulated failure") { }
    Check(File.ReadAllBytes(metaPath).SequenceEqual(metadata) && edit.Files.Keys.All(k => !File.Exists(Path.Combine(folder, k))), "rollback");
    string stage = ExpressionOptions.Stage(edit, home);
    try { ExpressionOptions.Publish(edit, home, () => { }, () => { }, stage); }
    finally { ExpressionOptions.ClearStage(stage, edit.Files.Count); }
    var current = new ExpressionOptions(target with { Loop = edit.Files.Keys.First(), Start = edit.Files.Keys.ElementAt(1) });
    Check(current.Active == "wink" && current.Target == target, "active expression resolves to source");
    Check(current.Prepare(["bow"]).Options.Length == 4, "append expression");
    Check(Library.Scan(root, mods, race, [song]).Single().Choices.Count == 1, "no generated variants in library");
    for (int i = 0; i < paths.Length; i++) Check(File.ReadAllBytes(resolved[i]).SequenceEqual(game.GetFile(routes[i])!.Data), "source preserved");
    Check(new ExpressionOptions(target).Active == "", "Original selectable");
    Check(Directory.EnumerateFiles(home, "changes.json", SearchOption.AllDirectories).Any(), "backup");
    Console.WriteLine("Passed library, active variant, 96 competing options, split entry, staging, rollback, append and Original.");
}
finally
{
    dir.Delete(true);
}
foreach (var route in LiveIdles.Routes(race))
{
    var pap = new Pap(game.GetFile(route)!.Data);
    foreach (var key in keys) Check(new Pap(pap.WithExpression(key)).OriginalExpression() == Pap.Faces[key], "standing idle");
}
Console.WriteLine("Passed all 13 standing-idle routes × 29 faces.");
