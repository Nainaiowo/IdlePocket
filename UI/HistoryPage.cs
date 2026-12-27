using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace IdlePocket;

internal sealed partial class MainView
{
    void HistoryRow(HistoryEntry entry)
    {
        bool idle = pocket.Working == null;
        Kit.Card("change" + entry.Path, () =>
        {
            float button = Kit.ButtonWidth("Undo", Symbol.Undo) + Kit.Px(12), top = ImGui.GetCursorPosY(), room = ImGui.GetContentRegionAvail().X;
            ImGui.BeginGroup();
            Kit.Label(Kit.Fit(entry.What, room - button), entry.Undone ? Kit.Faint : Kit.Text);
            Kit.Label(Kit.Fit(entry.Title + "  ·  " + Ago(entry.When), room - button), Kit.Dim);
            ImGui.EndGroup();
            float right = ImGui.GetWindowWidth() - Kit.Px(12);
            if (entry.Undoable)
            {
                ImGui.SetCursorPos(new(right - button + Kit.Px(12), top + (Kit.Em * 2 + ImGui.GetStyle().ItemSpacing.Y - Kit.ButtonHeight) / 2));
                if (Kit.Button("undo" + entry.Path, "Undo", Symbol.Undo, enabled: idle)) pocket.Undo(entry);
            }
            else if (entry.Undone)
            {
                ImGui.SetCursorPos(new(right - ImGui.CalcTextSize("Undone").X - Kit.Px(4), top + Kit.Em / 2 + Kit.Px(4)));
                Kit.Label("Undone", Kit.Faint);
            }
        }, pad: 10);
    }

    static string Ago(DateTime when)
    {
        var past = DateTime.Now - when;
        return past.TotalMinutes < 1 ? "just now" : past.TotalMinutes < 60 ? $"{past.TotalMinutes:0} min ago" : when.Date == DateTime.Today ? $"today at {when:HH:mm}" : when.Date == DateTime.Today.AddDays(-1) ? $"yesterday at {when:HH:mm}" : when.ToString("d MMM yyyy, HH:mm");
    }

    void HistoryPage()
    {
        using var scroll = Kit.Child("history", ImGui.GetContentRegionAvail());
        Kit.Heading("History");
        Kit.Wrapped("Everything Idle Pocket changed in your mods. Undo starts with the newest change of each mod.", Kit.Dim);
        if (pocket.History.Length == 0) Kit.Label("Nothing yet.", Kit.Faint);
        foreach (var entry in pocket.History.Take(100)) HistoryRow(entry);
        if (pocket.OldBackups.Length == 0) return;
        Kit.Gap(8);
        Kit.Heading("Backups from earlier versions");
        foreach (var old in pocket.OldBackups)
            if (Kit.Button("old" + old.Folder, $"Open {old.Count} {(old.Count == 1 ? "backup" : "backups")}", Symbol.Folder, tip: old.Folder)) pocket.OpenFolder(old.Folder);
    }

    void SettingsPage()
    {
        Kit.Heading("Settings");
        Kit.Card("replay", () =>
        {
            if (Kit.Toggle("replayNow", "Show changes right away", pocket.Settings.Replay)) { pocket.Settings.Replay = !pocket.Settings.Replay; pocket.Settings.Save(); }
            Kit.Wrapped("Your character plays the animation again after every change. Other players see the emote too.", Kit.Dim);
        });
        Kit.Card("share", () =>
        {
            if (Kit.Toggle("shareNow", "Sync changes right away", pocket.Settings.Share)) { pocket.Settings.Share = !pocket.Settings.Share; pocket.Settings.Save(); }
            Kit.Wrapped("Sync plugins only notice when a mod is switched on or off. So after a change, Idle Pocket quickly switches that mod off and on again.", Kit.Dim);
        });
        Kit.Card("data", () =>
        {
            Kit.Label("Your data");
            Kit.Wrapped("Everything needed for undo is kept here: " + pocket.Home, Kit.Dim);
            if (Kit.Button("folder", "Open folder", Symbol.Folder, enabled: Directory.Exists(pocket.Home))) pocket.OpenFolder(pocket.Home);
        });
        Kit.Card("about", () =>
        {
            Kit.Label("Good to know");
            Kit.Wrapped("Looks are saved inside the mod as normal Penumbra options. They keep working when Idle Pocket is off, and you can switch them in Penumbra too.", Kit.Dim);
        });
    }
}
