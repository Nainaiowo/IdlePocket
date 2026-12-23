using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace IdlePocket;

public sealed partial class Plugin : IDalamudPlugin
{
    readonly IDalamudPluginInterface pi;
    readonly IObjectTable objects;
    readonly ICommandManager commands;
    readonly IPlayerState player;
    readonly IPluginLog log;
    readonly IDataManager data;
    readonly IFramework framework;
    const string Cmd = "/idlepocket";
    const string Alias = "/ip";
    readonly bool aliasRegistered;
    bool open, all, enable, dirty, error, rescan;
    int slot, race;
    bool refresh;
    LivePose[]? live;
    Sheet? liveSheet;
    string liveFolder = "", liveStatus = "Checking active idles…";
    string root = "", folder = "", home = "", status = "", search = "", filter = "";
    Guid collection;
    Source[] sources = [];
    Source? selected;
    Sheet sheet = Sheet.Empty();
    Task<Source[]>? scan;
    Task<Package>? build;
    bool Busy => scan != null || build != null || faceBusy;
    public Plugin(IDalamudPluginInterface pi, IObjectTable objects, ICommandManager commands, IPlayerState player, IPluginLog log, IDataManager data, IFramework framework)
    {
        this.pi = pi; this.objects = objects; this.commands = commands; this.player = player; this.log = log; this.data = data; this.framework = framework;
        if (!commands.AddHandler(Cmd, new CommandInfo((_, _) => Open()) { HelpMessage = "Build a personal set of standing idles in Penumbra." })) throw new InvalidOperationException("Command /idlepocket is already taken.");
        aliasRegistered = commands.AddHandler(Alias, new CommandInfo((_, _) => Open()) { HelpMessage = "Open Idle Pocket." });
        if (!aliasRegistered) log.Warning("The /ip shortcut is already in use. Open Idle Pocket with /idlepocket.");
        pi.UiBuilder.OpenMainUi += Open; pi.UiBuilder.OpenConfigUi += Open; pi.UiBuilder.Draw += Draw; framework.Update += Update;
        log.Information("Idle Pocket {Version} loaded with Idle builder, Expressions and Dances.", typeof(Plugin).Assembly.GetName().Version);
    }
    public void Dispose()
    {
        framework.Update -= Update; pi.UiBuilder.Draw -= Draw; pi.UiBuilder.OpenMainUi -= Open; pi.UiBuilder.OpenConfigUi -= Open;
        if (faceBuild is { } pending)
            _ = pending.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) ExpressionOptions.ClearStage(t.Result.Stage, t.Result.Edit.Files.Count);
                else _ = t.Exception;
            }, TaskScheduler.Default);
        if (aliasRegistered) commands.RemoveHandler(Alias);
        commands.RemoveHandler(Cmd);
    }
    void Open() { open = true; refresh = true; dancesStale = true; if (!Busy && !dirty) rescan = true; }
    void Message(string text, bool failed = false) { status = text; error = failed; }
    void Fail(Exception e) { log.Error(e, "Idle Pocket"); Message(e.GetBaseException().Message, true); }
    Dictionary<string, string> Mods() => pi.GetIpcSubscriber<Dictionary<string, string>>("Penumbra.GetModList").InvokeFunc();
    string Root() => Path.TrimEndingDirectorySeparator(Path.GetFullPath(pi.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc()));
    unsafe (int, string) Who()
    {
        if (!player.IsLoaded || player.ContentId == 0 || objects.LocalPlayer is not { } me || me.Address == 0) throw new InvalidOperationException("Sign in and click Rescan.");
        var draw = ((GameObject*)me.Address)->DrawObject;
        if (draw == null || draw->GetObjectType() != ObjectType.CharacterBase || ((CharacterBase*)draw)->GetModelType() != CharacterBase.ModelType.Human)
            throw new InvalidOperationException("Wait for a normal player model and rescan.");
        int id = ((Human*)draw)->RaceSexId;
        if (id < 101 || id > 1801 || id % 100 != 1) throw new InvalidOperationException("Unsupported player model.");
        string suffix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"IdlePocket/{player.ContentId}/{id}")))[..12];
        return (id, "IdlePocket_" + suffix);
    }
    (Guid Id, string Name) Collection()
    {
        var (valid, _, c) = pi.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(0);
        var general = pi.GetIpcSubscriber<byte, (Guid, string)?>("Penumbra.GetCollection").InvokeFunc(224);
        if (!valid || c.Item1 == Guid.Empty || general == null || general.Value.Item1 == c.Item1)
            throw new InvalidOperationException("Use a personal collection to enable automatically, or uncheck Enable and enable the new mod yourself.");
        return c;
    }
    void Scan()
    {
        var (id, dir) = Who();
        var version = pi.GetIpcSubscriber<(int, int)>("Penumbra.ApiVersion.V5").InvokeFunc();
        if (version is not (5, >= 19)) throw new InvalidOperationException("Enable Penumbra with API 5.19 or newer in the 5.x series.");
        var path = Root(); var mods = Mods();
        var baseDir = Path.GetDirectoryName(path) ?? throw new IOException("A dedicated Penumbra directory is required.");
        var h = Library.Safe(baseDir, "Idle Pocket Data/" + dir);
        if (folder != dir || root != path) { sheet = Output.Load(h); slot = 0; dirty = false; enable = false; }
        root = path; folder = dir; race = id; home = h; sources = []; selected = null; filter = "";
        Message("Checking installed mods for standing animations…");
        scan = Task.Run(() => Library.Scan(path, mods, id));
    }
    void CheckPlayer()
    {
        if (Who() != (race, folder) || Root() != root) throw new InvalidOperationException("Character or mod directory changed. Rescan before building.");
    }
    void StartBuild()
    {
        CheckPlayer();
        collection = enable ? Collection().Id : Guid.Empty;
        var files = new Dictionary<string, byte[]>();
        for (int k = 0; k < 7; k++)
        {
            var pick = sheet.Assignments[k]; if (pick == null) continue;
            if (k == 0 && pick.Slot > 0 || k > 0 && pick.Start == null)
            {
                string path = Pap.Route(race, k, k != 0);
                files[path] = data.GetFile(path)?.Data ?? throw new IOException("Missing game animation " + path);
            }
        }
        string stage = Library.Safe(home, "Staging");
        var picks = new Sheet(sheet.Id, sheet.Assignments.ToArray());
        Message("Building and checking the new animation files…");
        build = Task.Run(() => Builder.Build(root, stage, folder, picks, race, files));
    }
    static void Check(int result, string op)
    {
        if (result is not (0 or 1)) throw new InvalidOperationException($"{op} failed. Penumbra returned {result}.");
    }
    void Reload() => Check(pi.GetIpcSubscriber<string, string, int>("Penumbra.ReloadMod.V5").InvokeFunc(folder, ""), "Reload");
    void Install(Package pkg)
    {
        CheckPlayer();
        if (enable && Collection().Id != collection) throw new InvalidOperationException("Your active collection changed. Build again.");
        bool registered = Mods().ContainsKey(folder);
        if (registered && !Directory.Exists(Path.Combine(root, folder))) throw new IOException("Rediscover mods in Penumbra, then try again.");
        Output.Publish(root, home, pkg, old =>
        {
            if (registered) Reload();
            else Check(pi.GetIpcSubscriber<string, int>("Penumbra.AddMod.V5").InvokeFunc(folder), "Add mod");
            if (!Mods().ContainsKey(folder)) throw new InvalidOperationException("Penumbra did not register the generated copy.");
            if (!registered)
            {
                var paths = pi.GetIpcSubscriber<string, string, (int, string, bool, bool)>("Penumbra.GetModPath.V5");
                string want = "mod testing/" + pkg.Name;
                if (paths.InvokeFunc(folder, "").Item2 != want)
                    Check(pi.GetIpcSubscriber<string, string, string, int>("Penumbra.SetModPath.V5").InvokeFunc(folder, "", want), "Move to mod testing");
                if (paths.InvokeFunc(folder, "").Item2 != want) throw new InvalidOperationException("Could not verify the mod testing folder.");
            }
        }, old =>
        {
            if (registered && old) Reload();
            else if (!old && Mods().ContainsKey(folder) && !Directory.Exists(Path.Combine(root, folder)))
                pi.GetIpcSubscriber<string, string, int>("Penumbra.DeleteMod.V5").InvokeFunc(folder, "");
        });
        dirty = false;
        string message = "Built " + pkg.Name + ". ";
        if (!enable) { Message(message + "Manage the copy in Penumbra. Existing enable and priority settings were preserved."); return; }
        try
        {
            if (!registered) Check(pi.GetIpcSubscriber<Guid, string, string, int, int>("Penumbra.TrySetModPriority.V5").InvokeFunc(collection, folder, "", 1000), "Priority");
            Check(pi.GetIpcSubscriber<Guid, string, string, bool, int>("Penumbra.TrySetMod.V5").InvokeFunc(collection, folder, "", true), "Enable");
            var check = pi.GetIpcSubscriber<string, int, string>("Penumbra.ResolveGameObjectPath");
            var missed = new List<string>();
            for (int i = 0; i < 7; i++) if (sheet.Assignments[i] != null)
                {
                    foreach (bool e in i == 0 ? new[] { false } : new[] { false, true })
                    {
                        string path = Pap.Route(race, i, e), actual = check.InvokeFunc(path, 0);
                        if (!string.Equals(actual, Path.Combine(root, folder, Path.GetFileName(path)), StringComparison.OrdinalIgnoreCase))
                        {
                            missed.Add(Library.Label(i)); break;
                        }
                    }
                }
            if (missed.Count > 0) Message(message + "Check priority in Penumbra for " + string.Join(", ", missed) + ".", true);
            else Message(message + "Enabled and verified. Move a few steps or use /cpose to enter the idle.");
        }
        catch (Exception ex) { Message(message + "Check the copy in Penumbra. " + ex.Message, true); }
    }
    void RefreshLive()
    {
        live = null;
        faces = null;
        faceStatus = "Waiting for active idles.";
        liveContext = null;
        liveSheet = null;
        try
        {
            var (id, dir) = Who();
            if (!pi.GetIpcSubscriber<bool>("Penumbra.GetEnabledState").InvokeFunc())
            {
                liveStatus = "Penumbra is disabled. Enable it and click Refresh.";
                return;
            }
            string path = Root();
            var routes = LiveIdles.Routes(id);
            var (resolved, _) = pi.GetIpcSubscriber<string[], string[], (string[], string[][])>("Penumbra.ResolvePlayerPaths")
                .InvokeFunc(routes, Array.Empty<string>());
            live = LiveIdles.Decode(path, Mods(), routes, resolved);
            liveStatus = $"c{id:0000}   •   {DateTime.Now:HH:mm:ss}";
            liveFolder = dir;
            liveContext = (id, dir, path, resolved);
            if (folder == dir && path == root && home.Length > 0 && live.Any(l => IsBundle(l.Loop)))
            {
                try { liveSheet = Output.Load(home); }
                catch (Exception ex) { log.Warning(ex, "Could not read saved Idle Pocket labels"); }
            }
        }
        catch (Exception ex)
        {
            liveStatus = "Refresh failed. " + ex.GetBaseException().Message;
            log.Warning(ex, "Idle refresh failed");
        }
    }
    bool IsBundle(IdleOwner o) => string.Equals(o.DirectoryName, liveFolder, StringComparison.OrdinalIgnoreCase);
    string LiveLabel(IdleOwner o, int i)
        => IsBundle(o) && liveSheet?.Assignments[i] is { } saved ? $"Pocket · {saved.Title}" : o.Title;

    void PoseList(Vector4 mint)
    {
        ImGui.TextColored(mint, "STANDING IDLES");
        ImGui.SameLine();
        if (ImGui.Button("Refresh")) refresh = true;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Check Penumbra’s current standing idle files for your character. Your draft stays unchanged.");
        if (live != null) { ImGui.SameLine(); ImGui.TextDisabled(liveStatus); }
        else ImGui.TextWrapped(liveStatus);
        if (!ImGui.BeginTable("##poses", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.Resizable)) return;
        try
        {
            ImGui.TableSetupColumn("Slot", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("Default  ").X);
            ImGui.TableSetupColumn("Active in Penumbra", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Draft", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();
            for (int i = 0; i < 7; i++)
            {
                var pick = sheet.Assignments[i];
                var current = live?[i];
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if (ImGui.Selectable($"{Library.Label(i)}###row{i}", i == slot, ImGuiSelectableFlags.SpanAllColumns)) Switch(i);
                bool hover = ImGui.IsItemHovered();
                ImGui.TableNextColumn();
                if (current == null) ImGui.TextDisabled("Unavailable");
                else
                {
                    if (current.Split) { ImGui.TextColored(new Vector4(1f, .8f, .43f, 1), "Split"); ImGui.SameLine(); }
                    ImGui.TextUnformatted(LiveLabel(current.Loop, i));
                }
                ImGui.TableNextColumn();
                if (pick == null) ImGui.TextDisabled("Unassigned");
                else ImGui.TextUnformatted(pick.Title + "  /  " + Pap.Faces[pick.Face]);
                if (hover)
                {
                    ImGui.BeginTooltip();
                    try
                    {
                        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 35);
                        if (current != null)
                        {
                            ImGui.TextColored(mint, "Loop");
                            ImGui.TextUnformatted(current.Loop.Title + "\n" + current.Loop.File);
                            if (IsBundle(current.Loop) && liveSheet?.Assignments[i] is { } saved)
                                ImGui.TextUnformatted(saved.Summary + "  /  " + Pap.Faces[saved.Face]);
                            if (current.Start is { } entry)
                            {
                                ImGui.TextColored(mint, "Entry");
                                ImGui.TextUnformatted(entry.Title + "\n" + entry.File);
                            }
                        }
                        if (pick != null) { ImGui.TextColored(mint, "Draft"); ImGui.TextUnformatted(pick.Summary + "  /  " + Pap.Faces[pick.Face]); }
                        ImGui.PopTextWrapPos();
                    }
                    finally { ImGui.EndTooltip(); }
                }
            }
        }
        finally { ImGui.EndTable(); }
        if (live?[slot] is { Split: true, Start: { } start } split)
            ImGui.TextWrapped($"Entry   {LiveLabel(start, slot)}\nLoop   {LiveLabel(split.Loop, slot)}");
    }

    void Update(IFramework _)
    {
        if (scan is { IsCompleted: true } job)
        {
            scan = null;
            try { sources = job.GetAwaiter().GetResult(); Message($"{sources.Count(x => x.Choices.Count != 0)} compatible mods  •  {sources.Sum(x => x.Choices.Count)} variants  •  c{race:0000}"); }
            catch (Exception e) { Fail(e); }
        }
        if (build is { IsCompleted: true } task)
        {
            build = null; refresh = true;
            try { Install(task.GetAwaiter().GetResult()); } catch (Exception e) { Fail(e); }
        }
        if (rescan && !Busy) { rescan = false; refresh = true; try { Scan(); } catch (Exception e) { Fail(e); } }
        UpdateExpressions();
        UpdateDances();
    }
    void Switch(int i)
    {
        slot = i; selected = sources.FirstOrDefault(s => s.Dir == sheet.Assignments[i]?.Directory);
        filter = ""; search = "";
    }
    void Set(Pick? p) { sheet.Assignments[slot] = p; dirty = true; }
    void Draw()
    {
        if (!open) return;
        ImGui.SetNextWindowSize(new Vector2(795, 628), ImGuiCond.FirstUseEver);
        bool display = ImGui.Begin("Idle Pocket###idlepocket", ref open);
        try { if (display) Panel(); } catch (Exception e) { Fail(e); open = false; } finally { ImGui.End(); }
    }
    void Panel()
    {
        if (!ImGui.BeginTabBar("##idlePocketTabs")) return;
        try
        {
            if (ImGui.BeginTabItem("Idle builder"))
            {
                try { BuilderPanel(); } finally { ImGui.EndTabItem(); }
            }
            if (ImGui.BeginTabItem("Expressions"))
            {
                try { ExpressionPanel(); } finally { ImGui.EndTabItem(); }
            }
            if (ImGui.BeginTabItem("Dances"))
            {
                try { DancePanel(); } finally { ImGui.EndTabItem(); }
            }
        }
        finally { ImGui.EndTabBar(); }
    }
    void BuilderPanel()
    {
        var mint = new Vector4(.49f, .91f, .8f, 1);
        if (Busy) { ImGui.TextWrapped(status); return; }
        PoseList(mint);
        ImGui.Separator();
        ImGui.TextColored(mint, "ASSIGN  /  " + Library.Label(slot));
        ImGui.SameLine(); if (ImGui.SmallButton("Clear slot")) { Set(null); selected = null; }
        ImGui.SameLine(); if (ImGui.SmallButton("Rescan library")) rescan = true;
        ImGui.SameLine(); ImGui.Checkbox("Show all mods", ref all);
        ImGui.SetNextItemWidth(-1); ImGui.InputTextWithHint("##filter", "Search mod name or folder", ref search, 160);
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##mods", selected?.Title ?? "Select a source mod"))
        {
            try
            {
                int count = 0;
                foreach (var x in sources)
                {
                    if (!all && x.Choices.Count == 0) continue;
                    if (!x.Title.Contains(search, StringComparison.OrdinalIgnoreCase) && !x.Dir.Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
                    if (ImGui.Selectable(x.Title.Replace("##", "＃＃") + "###src" + count++, x == selected))
                    {
                        selected = x; filter = "";
                        if (x.Choices.Count == 1) Set(x.Choices[0]);
                    }
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip(x.Dir);
                }
                if (count == 0) ImGui.TextDisabled("No matches. Try Show all mods.");
            }
            finally { ImGui.EndCombo(); }
        }
        var p = sheet.Assignments[slot];
        if (selected != null && selected.Choices.Count == 0) ImGui.TextWrapped(selected.Issue.Length > 0 ? selected.Issue : "No standing idle for this character model.");
        if (selected is { Choices.Count: > 0 } src)
        {
            if (src.Choices.Count > 9) { ImGui.SetNextItemWidth(-1); ImGui.InputTextWithHint("##variant", "Filter variants", ref filter, 120); }
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##variants", p?.Directory == src.Dir ? p.Variant : "Choose the source pose and variant"))
            {
                try
                {
                    int n = 0;
                    foreach (var choice in src.Choices)
                    {
                        if (!choice.Variant.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                        if (ImGui.Selectable(choice.Variant.Replace("##", "＃＃") + "###var" + n++, choice.Id == p?.Id && choice.Slot == p?.Slot)) { Set(choice); p = choice; }
                    }
                }
                finally { ImGui.EndCombo(); }
            }
        }
        if (p != null)
        {
            ImGui.SetNextItemWidth(250);
            if (ImGui.BeginCombo("Expression", Pap.Faces[p.Face]))
            {
                try { foreach (var f in Pap.Faces) if (ImGui.Selectable(f.Value, p.Face == f.Key)) Set(p with { Face = f.Key }); }
                finally { ImGui.EndCombo(); }
            }
            if (slot > 0 && p.Start == null) ImGui.TextDisabled("Uses the vanilla entry transition.");
            if (p.Face != "") ImGui.TextWrapped("A face override replaces the source timeline and may remove extra effects.");
        }
        ImGui.Separator();
        ImGui.Checkbox("Enable the copy in my current collection", ref enable);
        if (enable) ImGui.TextWrapped("Shared collections affect other characters too. New copies use priority 1000.");
        if (ImGui.Button("Build / update combined mod")) { try { StartBuild(); } catch (Exception ex) { Fail(ex); } }
        ImGui.SameLine(); if (ImGui.Button("Reset draft") && home.Length > 0) { sheet = Output.Load(home); dirty = false; Switch(slot); Message("Restored saved assignments."); }
        if (dirty) { ImGui.SameLine(); ImGui.TextDisabled("Unsaved"); }
        ImGui.PushStyleColor(ImGuiCol.Text, error ? new Vector4(1f, .65f, .47f, 1) : mint);
        try { ImGui.TextWrapped(status); } finally { ImGui.PopStyleColor(); }
    }
}
