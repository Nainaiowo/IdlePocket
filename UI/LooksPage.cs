using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace IdlePocket;

// Every look in every mod, to take out the ones that are not needed anymore.
internal sealed partial class MainView
{
    // The mod to show first, when the page was opened from one of its animations.
    string looksOf = "", lookSearch = "";
    readonly HashSet<(string Mod, string Mark)> ticked = [];

    void LooksPage()
    {
        Kit.Heading("Your looks");
        var mods = pocket.Mods.Where(m => m.Looks.Length > 0).ToArray();
        // Looks can disappear in a refresh or an undo.
        ticked.RemoveWhere(t => !mods.Any(m => m.Dir == t.Mod && m.Looks.Any(l => l.Mark == t.Mark)));
        if (mods.Length == 0) { Kit.Empty(Symbol.Smile, "No looks yet", "Pick a pose or a dance and press New look. All of them show up here."); return; }
        Kit.Wrapped("Tick the ones you do not need and remove them together. The mod's own options are never touched.", Kit.Dim);
        if (Kit.Search("lookSearch", "Search looks, dances and mods", ref lookSearch, Math.Min(Kit.Px(320), ImGui.GetContentRegionAvail().X))) looksOf = "";
        if (looksOf != "")
        {
            Kit.Beside();
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Kit.Px(2));
            if (Kit.Chip("allMods", "Show all mods", Symbol.Close, false)) looksOf = "";
        }
        if (looksOf != "" && mods.All(m => m.Dir != looksOf)) looksOf = "";
        bool Fits(ModEntry mod, Made look) => (looksOf == "" || mod.Dir == looksOf)
            && lookSearch.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => mod.Title.Contains(w, StringComparison.OrdinalIgnoreCase) || look.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || look.Where.Contains(w, StringComparison.OrdinalIgnoreCase));
        var shown = mods.Select(m => (Mod: m, Looks: m.Looks.Where(l => Fits(m, l)).ToArray())).Where(m => m.Looks.Length > 0).ToArray();
        float foot = Kit.ButtonHeight + Kit.Px(24);
        using (Kit.Child("looks", new(0, ImGui.GetContentRegionAvail().Y - foot - Kit.Px(8))))
        {
            if (shown.Length == 0) Kit.Label("Nothing found.", Kit.Faint);
            foreach (var (mod, looks) in shown)
                Kit.Card("looksOf" + mod.Dir, () =>
                {
                    bool all = looks.All(l => ticked.Contains((mod.Dir, l.Mark)));
                    string label = all ? "Untick" : "Tick all";
                    float button = Kit.ButtonWidth(label), top = ImGui.GetCursorPosY(), room = ImGui.GetContentRegionAvail().X;
                    ImGui.SetCursorPosY(top + (Kit.ButtonHeight - Kit.Em) / 2);
                    Kit.Label(Kit.Fit(mod.Title, room - button - Kit.Px(12)));
                    ImGui.SetCursorPos(new(ImGui.GetWindowWidth() - Kit.Px(10) - button, top));
                    if (Kit.Button("all" + mod.Dir, label, look: ButtonLook.Quiet))
                        foreach (var look in looks) { if (all) ticked.Remove((mod.Dir, look.Mark)); else ticked.Add((mod.Dir, look.Mark)); }
                    ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(Kit.Px(4), Kit.Px(3)));
                    foreach (var look in looks)
                    {
                        var key = (mod.Dir, look.Mark);
                        bool on = ticked.Contains(key), used = pocket.Worn.Contains((mod.Dir, look.Group, look.Name));
                        if (Kit.Row("made" + mod.Dir + look.Mark, 0, look.Name, look.Where + (used ? "  ·  in use" : ""), on, used, picture: (min, side) => Tick(on, min, side)) && !ticked.Remove(key)) ticked.Add(key);
                    }
                    ImGui.PopStyleVar();
                }, pad: 10);
        }
        using (Kit.Child("lookFoot", new(0, foot), Kit.Panel, 12, ImGuiWindowFlags.NoScrollbar))
        {
            string label = ticked.Count switch { 0 => "Remove", 1 => "Remove 1 look", var n => $"Remove {n} looks" };
            float button = Kit.ButtonWidth(label, Symbol.Trash);
            ImGui.SetCursorPosY(Kit.Px(12) + (Kit.ButtonHeight - Kit.Em) / 2);
            Kit.Label(ticked.Count == 0 ? "Nothing ticked." : "You can undo this in History.", Kit.Dim);
            ImGui.SetCursorPos(new(ImGui.GetWindowWidth() - Kit.Px(12) - button, Kit.Px(12)));
            if (Kit.Button("removeLooks", label, Symbol.Trash, ButtonLook.Danger, ticked.Count > 0 && pocket.Working == null))
                pocket.Remove(mods.SelectMany(m => m.Looks.Where(l => ticked.Contains((m.Dir, l.Mark))).Select(l => (m, l))).ToArray());
        }
    }

    static void Tick(bool on, Vector2 min, float side)
    {
        float size = Kit.Px(20);
        min += new Vector2((side - size) / 2);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, min + new Vector2(size), on ? Kit.U(Kit.Mint) : Kit.U(Kit.Raised), Kit.Px(5));
        if (!on) { draw.AddRect(min, min + new Vector2(size), Kit.U(Kit.Faint), Kit.Px(5)); return; }
        using (Kit.Art.Symbols()) { var s = ImGui.CalcTextSize(Symbol.Check) * .8f; draw.AddText(ImGui.GetFont(), ImGui.GetFontSize() * .8f, min + (new Vector2(size) - s) / 2, Kit.U(Kit.Ink), Symbol.Check, 0); }
    }
}
