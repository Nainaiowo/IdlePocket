using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace IdlePocket;

internal sealed partial class MainView
{
    // A mod with several dances is one line that opens.
    readonly record struct Line(ModEntry Mod, Variant? Variant, int Count, bool Lit);

    string danceSearch = "", danceState = "";
    bool onlyOn, onlyStars, emotes;
    Slot? emote;
    readonly HashSet<string> open = [];
    Line[] lines = [];
    Slot[] usedEmotes = [];
    Variant? dance;

    void DancesPage()
    {
        if (Kit.Segments("danceKind", ["Dances", "Other emotes"], emotes ? 1 : 0, out int kind)) { emotes = kind == 1; emote = null; dance = null; danceState = ""; }
        Kit.Beside(10);
        ImGui.SetNextItemWidth(Kit.Px(190));
        if (ImGui.BeginCombo("##emote", emote == null ? "Any emote" : Kit.Plain(emote.Name)))
        {
            if (ImGui.Selectable("Any emote", emote == null)) (emote, danceState) = (null, "");
            foreach (var s in usedEmotes) if (ImGui.Selectable(Kit.Plain(s.Name) + "##" + s.Emote, s == emote)) (emote, danceState) = (s, "");
            ImGui.EndCombo();
        }
        var room = ImGui.GetContentRegionAvail();
        float side = Math.Min(Kit.Px(320), room.X * .46f);
        using (Kit.Child("dances", new(side, room.Y), Kit.Panel, 8, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (Kit.Search("danceSearch", "Search your mods", ref danceSearch, -1)) danceState = "";
            if (Kit.Chip("on", "On", Symbol.Off, onlyOn, "Only what plays now")) (onlyOn, danceState) = (!onlyOn, "");
            Kit.Beside(6);
            if (Kit.Chip("stars", "Favorites", Symbol.Star, onlyStars, "Only your favorites")) (onlyStars, danceState) = (!onlyStars, "");
            Arrange();
            using (Kit.Child("danceList", ImGui.GetContentRegionAvail()))
            {
                if (lines.Length == 0) Kit.Empty(Symbol.Music, "Nothing found", onlyStars ? "Press the star on a dance to keep it here." : onlyOn ? "None of these are turned on." : "Try another word or another emote.");
                Rows(lines.Length, i =>
                {
                    var (mod, v, count, lit) = lines[i];
                    if (v == null)
                    {
                        bool shown = open.Contains(mod.Dir) || danceSearch != "";
                        if (Kit.Row("mod" + i, mod.Variants.First(x => Fits(x.Slot)).Slot.Icon, mod.Title, count + (emotes ? " emotes" : " dances"), false, lit, shown ? Symbol.Down : Symbol.Right)) { if (!open.Remove(mod.Dir)) open.Add(mod.Dir); danceState = ""; }
                    }
                    else if (Kit.Row("variant" + i, v.Slot.Icon, count == 1 ? v.Title : v.Option == "" ? v.Slot.Name : v.Option, count > 1 && v.Option == "" ? "" : v.Slot.Name + (count == 1 && v.Option != "" ? "  ·  " + v.Option : count > 1 && v.Group != "" && !v.Option.StartsWith(v.Group, StringComparison.OrdinalIgnoreCase) ? "  ·  " + v.Group : ""), v == dance, lit, indent: count > 1 ? 16 : 0, tip: v.Label.Length > 24 ? v.Label : "")) dance = v;
                });
            }
        }
        ImGui.SameLine(0, Kit.Px(12));
        using (Kit.Child("dance", new(0, room.Y)))
        {
            if (dance == null) Kit.Empty(Symbol.Music, emotes ? "Pick an emote" : "Pick a dance", "Play it before you turn it on, and give it any face you like.");
            else Animation(dance.Slot, dance, false);
        }
    }

    bool Fits(Slot s) => s.Kind == (emotes ? Kind.Emote : Kind.Dance) && (emote == null || s == emote);

    void Arrange()
    {
        string state = $"{pocket.Mods.GetHashCode()}|{pocket.Live.GetHashCode()}|{pocket.Settings.Stars.Count}";
        if (danceState == state) return;
        danceState = state;
        usedEmotes = pocket.Mods.SelectMany(m => m.Variants).Select(v => v.Slot).Where(s => s.Kind == (emotes ? Kind.Emote : Kind.Dance)).Distinct().OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var result = new List<Line>();
        foreach (var mod in pocket.Mods)
        {
            var found = mod.Variants.Where(v => Fits(v.Slot) && Matches(v, danceSearch) && (!onlyOn || pocket.On(v)) && (!onlyStars || pocket.Settings.Starred(v))).ToArray();
            if (found.Length == 0) continue;
            if (found.Length == 1) { result.Add(new(mod, found[0], 1, pocket.On(found[0]))); continue; }
            result.Add(new(mod, null, found.Length, found.Any(pocket.On)));
            if (open.Contains(mod.Dir) || danceSearch != "") result.AddRange(found.Select(v => new Line(mod, v, found.Length, pocket.On(v))));
        }
        lines = result.ToArray();
        // Follow the same animation through a refresh, and start with the one playing.
        if (dance != null) dance = pocket.Mods.FirstOrDefault(m => m.Dir == dance.Mod)?.Variants.FirstOrDefault(v => v.Slot == dance.Slot && v.OptionId == dance.OptionId && Paths.Same.Equals(v.Loop, dance.Loop));
        dance ??= pocket.Playing is { } now && Fits(now) && pocket.Live.GetValueOrDefault(now)?.Variant is { IsGame: false } v0 && !pocket.Mine(v0) ? v0 : null;
    }

    internal void Show(Variant v)
    {
        (Page, emotes, emote, dance, danceState) = (Page.Dances, v.Slot.Kind == Kind.Emote, null, v, "");
        open.Add(v.Mod);
    }
}
