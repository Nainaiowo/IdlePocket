using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Lumina.Excel.Sheets;

namespace IdlePocket;

public sealed partial class Plugin
{
    sealed record DanceContext(int Race, string Dir, string Root, Guid Collection, Dance[] Catalog);
    sealed record DanceLibrary(Source[] Sources, Dictionary<Dance, (LiveDance Live, string Original)> Active);

    DanceContext? danceContext;
    DanceLibrary? danceLibrary;
    Task<DanceLibrary>? danceScan;
    Task<ExpressionOptions>? danceRead;
    Source? danceSource;
    Pick? dancePick;
    ExpressionOptions? danceOptions;
    readonly HashSet<string> danceChoices = [];
    string danceSearch = "", danceFilter = "", danceMessage = "", danceIssue = "";
    bool otherLoops, refreshDances, danceSettingsChanged, dancesStale = true;

    unsafe int PlayingTimeline()
    {
        var me = objects.LocalPlayer;
        return me == null || me.Address == 0 ? 0 : ((Character*)me.Address)->Timeline.TimelineSequencer.TimelineIds[0];
    }

    Guid DanceCollection()
    {
        var (valid, _, current) = pi.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(0);
        if (!valid || current.Item1 == Guid.Empty) throw new IOException("Check your active Penumbra collection.");
        return current.Item1;
    }

    string[] DancePaths(string[] routes)
        => pi.GetIpcSubscriber<string[], string[], (string[], string[][])>("Penumbra.ResolvePlayerPaths")
            .InvokeFunc(routes, Array.Empty<string>()).Item1;

    void ScanDances()
    {
        var cached = danceSettingsChanged && !refreshDances ? danceLibrary : null;
        var previous = danceContext;
        danceSettingsChanged = refreshDances = false;
        danceLibrary = null;
        danceContext = null;
        danceOptions = null;
        danceChoices.Clear();
        danceIssue = "";
        var (id, dir) = Who();
        if (!pi.GetIpcSubscriber<bool>("Penumbra.GetEnabledState").InvokeFunc()
            || pi.GetIpcSubscriber<(int, int)>("Penumbra.ApiVersion.V5").InvokeFunc() is not (5, >= 19))
            throw new IOException("Enable Penumbra with API 5.19 or newer in the 5.x series, then refresh.");
        var path = Root();
        var mods = Mods();
        if (previous == null || previous.Race != id || previous.Dir != dir || previous.Root != path) cached = null;
        // A face switch only changes which files win. Keep the library and variant list until a manual refresh.
        var catalog = cached == null
            ? Dance.Catalog(data.GetExcelSheet<Emote>(), data.GetExcelSheet<ActionTimeline>(), id, route => data.FileExists(route), otherLoops)
            : previous!.Catalog;
        if (catalog.Length == 0) throw new IOException("The game reported no dance emotes.");
        var routes = catalog.SelectMany(d => d.Routes()).ToArray();
        var winners = LiveDance.Decode(catalog, path, mods, DancePaths(routes));
        danceContext = new(id, dir, path, DanceCollection(), catalog);
        danceScan = Task.Run(() =>
        {
            var available = cached?.Sources ?? Library.Scan(path, mods, id, catalog).Where(m => m.Choices.Count > 0).ToArray();
            var active = new Dictionary<Dance, (LiveDance, string)>();
            foreach (var row in winners)
            {
                try
                {
                    var target = row.Target(path);
                    string original = ExpressionOptions.Managed(target.Loop)
                        ? new ExpressionOptions(target).Target.Loop : target.Loop;
                    active.Add(row.Dance, (row, original));
                }
                catch (Exception e)
                {
                    log.Warning(e, "Could not resolve the source of {Dance}", row.Dance.Name);
                }
            }
            return new DanceLibrary(available, active);
        });
    }

    LiveDance? ActiveDance(Pick pick)
    {
        if (danceContext == null || danceLibrary == null) return null;
        var dance = danceContext.Catalog[pick.Slot];
        return danceLibrary.Active.TryGetValue(dance, out var match) && match.Live.Owns(pick, dance, match.Original)
            ? match.Live : null;
    }

    FaceTarget CurrentDanceTarget()
    {
        if (danceContext is not { } ctx || dancePick == null || ActiveDance(dancePick) is not { } active)
            throw new IOException("Select an active dance and refresh first.");
        if (Who() != (ctx.Race, ctx.Dir) || Root() != ctx.Root || DanceCollection() != ctx.Collection
            || !pi.GetIpcSubscriber<bool>("Penumbra.GetEnabledState").InvokeFunc())
            throw new IOException("Character or Penumbra settings changed. Refresh first.");
        active.CheckCurrent(DancePaths(active.Dance.Routes()));
        return active.Target(ctx.Root);
    }

    void PickDance(Source? source, Pick? pick)
    {
        danceSource = source;
        dancePick = pick;
        danceOptions = null;
        danceChoices.Clear();
        danceIssue = "";
        if (pick == null || ActiveDance(pick) is not { } active) return;
        var context = danceContext!;
        danceRead = Task.Run(() => new ExpressionOptions(active.Target(context.Root)));
    }

    void UpdateDances()
    {
        try
        {
            if (danceScan is { IsCompleted: true } scanTask)
            {
                danceScan = null;
                danceLibrary = scanTask.GetAwaiter().GetResult();
                var available = danceLibrary.Sources;
                var timeline = PlayingTimeline();
                var previous = available.FirstOrDefault(m => m.Dir == danceSource?.Dir);
                var current = available.SelectMany(m => m.Choices)
                    .FirstOrDefault(p => ActiveDance(p)?.Dance.Timelines.Contains(timeline) == true);
                var source = previous ?? available.FirstOrDefault(m => m.Dir == current?.Directory)
                    ?? available.FirstOrDefault(m => m.Choices.Any(p => ActiveDance(p) != null)) ?? available.FirstOrDefault();
                var selection = source?.Choices.FirstOrDefault(p => p == dancePick)
                    ?? source?.Choices.FirstOrDefault(p => p == current)
                    ?? source?.Choices.FirstOrDefault(p => ActiveDance(p) != null) ?? source?.Choices.FirstOrDefault();
                PickDance(source, selection);
            }
            if (danceRead is { IsCompleted: true } readTask)
            {
                danceRead = null;
                danceOptions = readTask.GetAwaiter().GetResult();
            }
            if ((refreshDances || danceSettingsChanged) && danceScan == null && danceRead == null && !faceBusy && build == null)
                ScanDances();
        }
        catch (Exception e)
        {
            danceIssue = e.GetBaseException().Message;
            log.Warning(e, "Could not read dance expressions");
        }
    }

    static string DanceLabel(string name) => name.Replace("##", "＃＃");

    void DancePanel()
    {
        var mint = new Vector4(.49f, .91f, .8f, 1);
        if (dancesStale) { refreshDances = true; dancesStale = false; }
        if (build != null || faceBusy) { ImGui.TextWrapped(faceBusy ? "Preparing the expression choices…" : status); return; }
        var timeline = PlayingTimeline();
        var playing = danceContext?.Catalog.FirstOrDefault(d => d.Timelines.Contains(timeline));
        ImGui.TextColored(mint, "CURRENT DANCE");
        ImGui.SameLine();
        if (playing == null) ImGui.TextDisabled("No dance playing");
        else ImGui.TextUnformatted(playing.Name);
        if (refreshDances || danceScan != null || danceSettingsChanged) { ImGui.TextDisabled("Checking dance mods…"); return; }
        if (danceRead != null) { ImGui.TextDisabled("Reading the selected dance…"); return; }
        if (ImGui.Button("Refresh##dances")) { refreshDances = true; danceMessage = ""; }
        ImGui.SameLine();
        if (ImGui.Checkbox("Include other looping emotes", ref otherLoops))
        {
            dancePick = null;
            danceMessage = "";
            refreshDances = true;
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Include mods that put dances on other emotes, such as Cheer Jump.");
        if (refreshDances) return;
        if (danceLibrary == null || danceContext == null) { ImGui.TextWrapped(danceIssue); return; }
        var sources = danceLibrary.Sources;
        ImGui.SameLine();
        ImGui.TextDisabled($"{sources.Length} mods   •   c{danceContext.Race:0000}");
        if (sources.Length == 0)
        {
            ImGui.TextWrapped("No dance mods found for this model. Install one in Penumbra or include other looping emotes.");
            return;
        }
        ImGui.Separator();
        ImGui.TextColored(mint, "DANCE MOD");
        ImGui.SameLine();
        if (playing != null && ImGui.SmallButton("Select playing"))
        {
            var current = sources.SelectMany(m => m.Choices).FirstOrDefault(p => ActiveDance(p)?.Dance.Timelines.Contains(timeline) == true);
            if (current == null) danceMessage = "No installed mod supplies this dance. Check Penumbra and refresh.";
            else
            {
                danceMessage = danceSearch = danceFilter = "";
                PickDance(sources.First(m => m.Dir == current.Directory), current);
            }
        }
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##danceSearch", "Search mod name or folder", ref danceSearch, 160);
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##danceMods", DanceLabel(danceSource?.Title ?? "Select a dance mod")))
        {
            try
            {
                int n = 0;
                foreach (var source in sources)
                {
                    if (!source.Title.Contains(danceSearch, StringComparison.OrdinalIgnoreCase)
                        && !source.Dir.Contains(danceSearch, StringComparison.OrdinalIgnoreCase)) continue;
                    var active = source.Choices.FirstOrDefault(p => ActiveDance(p) != null);
                    var label = (active != null ? "Active   •   " : "") + DanceLabel(source.Title);
                    if (ImGui.Selectable(label + "###danceMod" + n++, source == danceSource))
                    {
                        danceMessage = danceFilter = "";
                        PickDance(source, active ?? source.Choices[0]);
                    }
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip(source.Dir);
                }
                if (n == 0) ImGui.TextDisabled("No matches.");
            }
            finally { ImGui.EndCombo(); }
        }
        if (danceSource == null || dancePick == null) return;
        if (danceSource.Choices.Count > 9)
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##danceFilter", "Filter dance or variant", ref danceFilter, 160);
        }
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##danceVariants", DanceLabel(dancePick.Variant)))
        {
            try
            {
                int n = 0;
                foreach (var pick in danceSource.Choices)
                {
                    if (!pick.Variant.Contains(danceFilter, StringComparison.OrdinalIgnoreCase)) continue;
                    var label = (ActiveDance(pick) != null ? "Active   •   " : "") + DanceLabel(pick.Variant);
                    if (ImGui.Selectable(label + "###danceVariant" + n++, pick == dancePick))
                    {
                        danceMessage = "";
                        PickDance(danceSource, pick);
                    }
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip(pick.Loop);
                }
                if (n == 0) ImGui.TextDisabled("No matches.");
            }
            finally { ImGui.EndCombo(); }
        }
        ImGui.Separator();
        if (danceMessage.Length > 0) ImGui.TextWrapped(danceMessage);
        if (danceRead != null) { ImGui.TextDisabled("Reading the selected dance…"); return; }
        if (danceIssue.Length > 0) { ImGui.TextWrapped(danceIssue); return; }
        if (danceOptions == null)
        {
            if (danceLibrary.Active.TryGetValue(danceContext.Catalog[dancePick.Slot], out var winner))
                ImGui.TextWrapped("Active in Penumbra   " + winner.Live.Loop.Title);
            ImGui.TextWrapped("This variant is inactive. Enable it in Penumbra and refresh to add expressions.");
            return;
        }
        ImGui.TextColored(mint, "ACTIVE   •   " + danceOptions.Target.Dance!.Name);
        ImGui.SameLine();
        ImGui.TextDisabled($"c{danceOptions.Target.Race:0000}");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(danceOptions.Target.Loop);
        ExpressionControls(danceOptions, danceChoices, ref danceMessage, mint);
    }
}
