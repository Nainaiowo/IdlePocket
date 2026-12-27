using System.Diagnostics;
using System.Globalization;
using IdlePocket;
using Lumina;
using Lumina.Excel.Sheets;

// Usage: Preview <game/sqpack> <Penumbra mod folder> <output folder> [scale] [mods]
//        Preview <game/sqpack> <Penumbra mod folder> clicks <first seed> <rounds> <mods>
// Draws every page with the installed mods, or clicks around at random on copies of some. It only reads the originals.
// Mods are folder names with | between them. The pictures show the first one playing, and pick some without any names.
Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
using var game = new GameData(args[0], new LuminaOptions { LoadMultithreaded = false });
bool clicks = args[2] == "clicks";
float scale = args.Length > 3 && !clicks ? float.Parse(args[3], CultureInfo.InvariantCulture) : 1;
var canvas = new Canvas(game, (int)(940 * scale), (int)(680 * scale), scale);
Kit.Art = canvas;
var fake = new FakeGame(race => Slots.All(race, game.GetExcelSheet<Emote>()!, game.GetExcelSheet<ActionTimeline>()!, game.FileExists), p => game.FileExists(p) ? game.GetFile(p)?.Data : null);
if (clicks)
{
    fake.Trace = true;
    for (int i = 0; i < int.Parse(args[4]); i++) Monkey.Run(canvas, fake, args[1], args[5].Split('|'), int.Parse(args[3]) + i, 250);
    return;
}

string output = args[2];
Directory.CreateDirectory(output);
var penumbra = new FakePenumbra(args[1]);
penumbra.Discover();
using var pocket = new Pocket(fake, penumbra, Settings.Load(Path.Combine(output, "settings.json")));
var view = new MainView(pocket);
int shot = 0;
void Frames(int n) { for (int i = 0; i < n; i++) { fake.Time += .016; pocket.Tick(); canvas.Frame(view.Draw); } }
void Wait(Func<bool> done) { for (int i = 0; i < 2000 && !done(); i++) { Frames(1); Thread.Sleep(4); } if (!done()) throw new InvalidOperationException("Timed out. " + pocket.Problem + string.Join(" / ", fake.Problems)); }
void Settle() => Wait(() => pocket.Working == null && !pocket.Loading);
void Shot(string name) { canvas.Mouse(new(-100), false); Frames(6); canvas.Save(Path.Combine(output, $"{++shot:00} {name}.png")); }
Subject Read(Variant v) { Wait(() => pocket.About(v) is { Loading: false } s && (s.Book != null || s.Problem != "")); return pocket.About(v); }
Subject Open(Variant v) { view.Show(v); Frames(2); return Read(v); }

pocket.Visible = true;
Shot("starting");
Wait(() => pocket.Ready && !pocket.Loading);

// A few mods are on, and a dance of the first one plays with a look if it has any.
var mods = args.Length > 4 ? args[4].Split('|').Select(d => pocket.Mods.Single(m => m.Dir == d)).ToArray()
    : pocket.Mods.Where(m => m.Variants.Any(v => v.Slot.Kind == Kind.Dance)).OrderByDescending(m => m.Looks.Length).ThenBy(m => m.Variants.Length).Take(3).ToArray();
for (int i = 0; i < mods.Length; i++) { penumbra.Enable(penumbra.Main, mods[i].Dir, true); penumbra.Rank(penumbra.Main, mods[i].Dir, mods.Length - i); }
pocket.Refresh();
Settle();
var dances = mods[0].Variants.Where(v => v.Slot.Kind == Kind.Dance).ToArray();
var dance = dances.FirstOrDefault(v => Read(v).Book is { Looks.Count: > 0, Timing: not null }) ?? dances.First(v => Read(v).Book?.Timing != null);
if (Read(dance).Book!.Looks.FirstOrDefault() is { } look) pocket.UseLook(Read(dance), look.Key);
else pocket.TurnOn(dance);
Settle();
pocket.Dismiss();
fake.Playing = 3;
Shot("now");
fake.Playing = dance.Slot.Timelines[0];
Frames(2);
Read(dance);
Shot("now dancing");
view.Page = Page.Poses; Shot("poses");
view.OpenPicker(); Shot("choose a pose");
view.Page = Page.Dances; Shot("dances");

var watch = Stopwatch.StartNew();
Frames(300);
double frame = watch.Elapsed.TotalMilliseconds / 300;
var reads = Enumerable.Range(0, 20).Select(_ =>
{
    pocket.Refresh();
    double worst = 0;
    do { var one = Stopwatch.StartNew(); pocket.Tick(); worst = Math.Max(worst, one.Elapsed.TotalMilliseconds); fake.Time += .02; Thread.Sleep(1); } while (pocket.Loading);
    return worst;
}).Order().ToArray();
Console.WriteLine($"Reading everything again holds the game for {reads[10]:0.0} ms, at most {reads[^1]:0.0} ms. The dance page takes {frame:0.00} ms a frame.");

var off = pocket.Mods.SelectMany(m => m.Variants).First(v => v.Slot.Kind == Kind.Dance && v.Option != "" && !pocket.On(v));
pocket.Try(off);
Settle();
pocket.Say("Saved \"Smile, no intro\".", undo: new("", "", "", "", DateTime.Now, true, false));
Shot("messages");
pocket.StopTrying();
pocket.Dismiss();
Settle();
Open(dance); Shot("dance on");
Open(off); Shot("dance off");
var book = Open(dance).Book!;
view.Edit(book, dance, null); Shot("new look");
view.Editing!.Look.Wear("smile"); Shot("one face");
if (view.Editing.Look.CanTime)
{
    view.Editing.Look.Use(FaceMode.Several);
    var loop = view.Editing.Look.Loop!;
    loop.Track = loop.Track with { Blocks = [] };
    foreach (var (face, at) in new[] { ("wink_l", .15f), ("laugh_st", .45f), ("kiss", .8f) }) { loop.Picked = -1; loop.Spot = (int)(loop.Track.Length * at); view.Editing.Look.Wear(face); }
    fake.PlayTime = loop.Track.Length * .6f;
    Shot("several faces");
}
if (book.Looks.FirstOrDefault() is { } saved) { view.Edit(book, dance, saved.Key); Shot("edit look"); }
(view.Editing.Look.Name, view.Editing.Look.Named) = ("My own name", true); Shot("typed name");
view.Close();
// An animation with bones that are off and no fix yet, if one turns up soon enough.
watch.Restart();
var crooked = mods.Concat(pocket.Mods).Distinct().SelectMany(m => m.Variants).TakeWhile(_ => watch.Elapsed.TotalSeconds < 20).FirstOrDefault(v => Read(v).Book is { } b && b.Wrong.Any(f => f.Fixable) && b.Looks.All(l => l.Fixes.Length == 0));
if (crooked != null)
{
    Open(crooked); Shot("bones off");
    view.Edit(Read(crooked).Book!, crooked, null, true); Shot("choose bones");
    view.Close();
}
view.Page = Page.Looks; Shot("looks");
view.Page = Page.History; Shot("history");
view.Page = Page.Settings; Shot("settings");
fake.Player = null; pocket.Refresh(); Wait(() => !pocket.Ready); Shot("logged out");
Console.WriteLine($"{shot} pictures. {string.Join(" / ", fake.Problems)}");
