using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using System.Numerics;

namespace IdlePocket;

public sealed partial class Plugin
{
    int faceSlot = -1;
    ExpressionOptions? faces;
    string faceStatus = "", faceMessage = "";
    readonly HashSet<string> faceChoices = [];
    (int Race, string Dir, string Root, string[] Paths)? liveContext;
    Task<(FaceEdit Edit, string Stage, string Home)>? faceBuild;
    bool savingDance;
    bool faceBusy => faceBuild != null;

    FaceTarget CurrentTarget(bool check)
    {
        if (liveContext is not { } ctx || live == null || faceSlot < 0)
            throw new IOException("Refresh the active standing idles first.");
        if (check)
        {
            if (Who() != (ctx.Race, ctx.Dir) || Root() != ctx.Root || !pi.GetIpcSubscriber<bool>("Penumbra.GetEnabledState").InvokeFunc())
                throw new IOException("Character or Penumbra changed. Refresh and select the idle again.");
            var paths = pi.GetIpcSubscriber<string[], string[], (string[], string[][])>("Penumbra.ResolvePlayerPaths")
                .InvokeFunc(LiveIdles.Routes(ctx.Race), Array.Empty<string>()).Item1;
            int k = faceSlot == 0 ? 0 : faceSlot * 2 - 1;
            if (!paths.Skip(k).Take(k == 0 ? 1 : 2).SequenceEqual(ctx.Paths.Skip(k).Take(k == 0 ? 1 : 2), StringComparer.OrdinalIgnoreCase))
                throw new IOException("The active idle changed. Refresh before editing.");
        }
        var pose = live[faceSlot];
        string dir = pose.Loop.DirectoryName ?? throw new IOException("Select a standing idle supplied by an installed mod.");
        string mod = Library.Safe(ctx.Root, dir);
        return new(mod, ctx.Race, faceSlot, Path.GetRelativePath(mod, pose.Loop.File),
            pose.Start != null && !pose.Split ? Path.GetRelativePath(mod, pose.Start.File) : null);
    }
    void SelectFaceSlot(int index)
    {
        faces = null; faceChoices.Clear(); faceStatus = ""; faceSlot = index;
        try { faces = new ExpressionOptions(CurrentTarget(false)); }
        catch (Exception e) { faceStatus = e.GetBaseException().Message; }
    }
    void AddExpressions(ExpressionOptions options, HashSet<string> choices)
    {
        savingDance = options.Target.Dance != null;
        if (savingDance) CurrentDanceTarget();
        else CurrentTarget(true);
        var keys = Pap.Faces.Keys.Where(choices.Contains).ToArray();
        var (path, dir) = savingDance ? (danceContext!.Root, danceContext.Dir) : (liveContext!.Value.Root, liveContext.Value.Dir);
        string save = Library.Safe(Path.GetDirectoryName(path)!, "Idle Pocket Data/" + dir);
        faceBuild = Task.Run(() =>
        {
            var edit = options.Prepare(keys);
            return (edit, ExpressionOptions.Stage(edit, save), save);
        });
    }
    void UpdateExpressions()
    {
        if (faceBuild is { IsCompleted: true } t)
        {
            faceBuild = null;
            ref string message = ref (savingDance ? ref danceMessage : ref faceMessage);
            try
            {
                var (edit, stage, save) = t.GetAwaiter().GetResult();
                try
                {
                    var target = savingDance ? CurrentDanceTarget() : CurrentTarget(true);
                    var selected = savingDance ? danceOptions : faces;
                    if (selected?.Target != edit.Target || target.Folder != edit.Target.Folder) throw new IOException("Selection changed. Refresh first.");
                    string owner = Path.GetFileName(target.Folder);
                    ExpressionOptions.Publish(edit, save,
                        () => Check(pi.GetIpcSubscriber<string, string, int>("Penumbra.ReloadMod.V5").InvokeFunc(owner, ""), "Reload"),
                        () =>
                        {
                            var groups = pi.GetIpcSubscriber<string, string, IReadOnlyDictionary<string, (string[], int)>?>("Penumbra.GetAvailableModSettings.V5").InvokeFunc(owner, "");
                            if (groups == null || !groups.TryGetValue(edit.Group, out var group) || !group.Item1.SequenceEqual(edit.Options))
                                throw new IOException("Penumbra did not report the new expression choices.");
                        }, stage);
                }
                finally { ExpressionOptions.ClearStage(stage, edit.Files.Count); }
                message = "Saved in " + Path.GetFileName(edit.Target.Folder) + ". Choose a face here or in Penumbra, then " +
                    (savingDance ? "restart the dance." : "re-enter the pose.");
            }
            catch (Exception e) { message = e.GetBaseException().Message; log.Warning(e, "Expression update failed"); }
            if (savingDance) danceSettingsChanged = true;
            else refresh = true;
        }
        if (refresh && build == null && !faceBusy)
        {
            refresh = false; RefreshLive();
            if (faceSlot >= 0) SelectFaceSlot(faceSlot);
        }
    }
    string UseExpression(ExpressionOptions item, string key)
    {
        bool dance = item.Target.Dance != null;
        var target = dance ? CurrentDanceTarget() : CurrentTarget(true);
        var group = item.Group;
        string owner = Path.GetFileName(target.Folder);
        var (valid, _, current) = pi.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(0);
        if (!valid || current.Item1 == Guid.Empty) throw new IOException("Check your active Penumbra collection.");
        string label = key == "" ? "Original" : Pap.Faces[key];
        Check(pi.GetIpcSubscriber<Guid, string, string, string, string, int>("Penumbra.TrySetModSetting.V5")
            .InvokeFunc(current.Item1, owner, "", group, label), "Expression selection");
        if (dance) danceSettingsChanged = true;
        else refresh = true;
        return "Selected " + label + " in " + current.Item2 + (dance ? ". Restart the dance." : ". Re-enter the pose to see the change.");
    }
    void ExpressionPanel()
    {
        var mint = new Vector4(.49f, .91f, .8f, 1);
        CurrentIdle(in mint);
        if (build != null || faceBusy) { ImGui.TextWrapped(faceBusy ? "Preparing the expression choices…" : status); return; }
        ImGui.TextColored(mint, "ACTIVE STANDING IDLES");
        ImGui.SameLine();
        if (ImGui.Button("Refresh##faces")) { refresh = true; faceMessage = ""; }
        ImGui.SameLine(); ImGui.TextDisabled(liveStatus);
        if (live == null) return;
        if (faceSlot < 0) SelectFaceSlot(Array.FindIndex(live, p => p.Loop.DirectoryName != null));
        if (ImGui.BeginTable("##expressionOwners", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV))
        {
            try
            {
                ImGui.TableSetupColumn("Pose", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("Default    ").X);
                ImGui.TableSetupColumn("Mod currently providing the idle", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableHeadersRow();
                for (int i = 0; i < live.Length; i++)
                {
                    var o = live[i].Loop;
                    ImGui.TableNextRow(); ImGui.TableNextColumn();
                    bool locked = o.DirectoryName == null;
                    if (ImGui.Selectable(Library.Label(i) + "###active" + i, i == faceSlot, ImGuiSelectableFlags.SpanAllColumns | (locked ? ImGuiSelectableFlags.Disabled : 0)))
                    { faceMessage = ""; SelectFaceSlot(i); }
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip(o.Title + "\n" + o.File);
                    ImGui.TableNextColumn();
                    if (locked) ImGui.TextDisabled(o.Title);
                    else ImGui.TextUnformatted(LiveLabel(o, i));
                }
            }
            finally { ImGui.EndTable(); }
        }
        ImGui.Separator();
        if (faceMessage.Length > 0) ImGui.TextWrapped(faceMessage);
        if (faces is not { } item) { ImGui.TextWrapped(faceSlot < 0 ? "No modded standing idles are active. Enable one in Penumbra and refresh." : faceStatus); return; }
        ImGui.TextColored(mint, Library.Label(faceSlot) + "   /   " + live[faceSlot].Loop.Title);
        ExpressionControls(item, faceChoices, ref faceMessage, mint);
    }

    void ExpressionControls(ExpressionOptions item, HashSet<string> choices, ref string message, Vector4 mint)
    {
        var dance = item.Target.Dance;
        if (dance == null && item.Variant.Length > 0) ImGui.TextWrapped("Variant   " + item.Variant);
        bool single = dance is { StartKey: null };
        ImGui.TextUnformatted("Original   " + item.Native + "     •     " + (single ? "One-shot" : item.Target.Start != null ? "Entry and loop" : "Loop only"));
        if (!single && item.Target.Slot != 0 && item.Target.Start == null) ImGui.TextDisabled("The separate or unsupported entry stays untouched.");
        if (item.Added.Count > 0)
        {
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 15);
            if (ImGui.BeginCombo("Current collection", item.Active == "" ? "Original" : Pap.Faces[item.Active]))
            {
                try
                {
                    foreach (var f in item.Added.Prepend(""))
                        if (ImGui.Selectable(f == "" ? "Original" : Pap.Faces[f], item.Active == f))
                        { try { message = UseExpression(item, f); } catch (Exception e) { message = e.GetBaseException().Message; } }
                }
                finally { ImGui.EndCombo(); }
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Changes the mod setting for everyone sharing the current collection.");
        }
        var available = Pap.Faces.Keys.Where(f => f != "" && !item.Added.Contains(f)).ToArray();
        if (available.Length == 0) { ImGui.TextDisabled("All 29 expressions are available in this mod."); return; }
        ImGui.Spacing(); ImGui.TextColored(mint, "ADD TO THIS MOD");
        ImGui.SameLine(); if (ImGui.SmallButton("Select all")) choices.UnionWith(available);
        ImGui.SameLine(); if (ImGui.SmallButton("Clear")) choices.Clear();
        if (ImGui.BeginTable("##faces", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY, new Vector2(0, ImGui.GetFrameHeightWithSpacing() * 4.6f)))
        {
            try
            {
                foreach (var key in available)
                {
                    ImGui.TableNextColumn();
                    bool selected = choices.Contains(key);
                    if (ImGui.Checkbox(Pap.Faces[key], ref selected)) { if (selected) choices.Add(key); else choices.Remove(key); }
                }
            }
            finally { ImGui.EndTable(); }
        }
        ImGui.TextWrapped(dance == null ? "Adds choices to this mod for the current character model. Original stays available. An override can omit extra timeline effects."
            : "Adds choices to the selected mod. Shared paths can affect multiple models. Select Original to restore the authored face, then restart the dance.");
        if (choices.Count == 0) { ImGui.TextDisabled("Check one or more faces to add."); return; }
        if (item.PairBytes * choices.Count > 512L * 1024 * 1024) { ImGui.TextDisabled("Over 512 MiB. Select fewer expressions at once."); return; }
        if (ImGui.Button("Add selected to mod"))
        { try { AddExpressions(item, choices); } catch (Exception e) { message = e.GetBaseException().Message; } }
        ImGui.SameLine(); ImGui.TextDisabled($"{choices.Count} selected   •   about {item.PairBytes * choices.Count / 1048576.0:0.00} MiB");
    }

    // The default idle, pose transitions and loops can each have several timeline IDs.
    static int IdleSlot(int timeline) => timeline switch
    {
        3 or 4 or 5 or 6 or 783 or 9082 or 9084 => 0,
        1052 or 3123 or 3124 => 1,
        1053 or 3125 or 3126 => 2,
        1054 or 3181 or 3182 => 3,
        1055 or 3183 or 3184 => 4,
        7404 or 7405 => 5,
        7406 or 7407 => 6,
        _ => -1
    };

    string IdleName(int index)
    {
        if (live is { } poses && index < poses.Length)
            return Library.Label(index) + "   /   " + LiveLabel(poses[index].Loop, index);
        return Library.Label(index);
    }

    unsafe void CurrentIdle(in Vector4 mint)
    {
        ImGui.TextColored(mint, "CURRENT IDLE");
        ImGui.SameLine();
        var me = objects.LocalPlayer;
        if (me == null || me.Address == 0)
        {
            ImGui.TextDisabled("No character loaded.");
            return;
        }

        // The playing timeline can differ from the /cpose selection during movement or a delay.
        int playing = IdleSlot(((Character*)me.Address)->Timeline.TimelineSequencer.TimelineIds[0]);
        var state = PlayerState.Instance();
        int selected = state == null ? 0 : state->CurrentPose(EmoteController.PoseType.Idle);
        if (selected > 6) selected = 0;
        if (playing < 0)
        {
            ImGui.TextDisabled("Not in a standing idle.   Selected: " + IdleName(selected));
            return;
        }

        ImGui.TextUnformatted(IdleName(playing));
        if (playing == 0 && selected > 0)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("(" + Library.Label(selected) + " selected)");
        }
    }
}
