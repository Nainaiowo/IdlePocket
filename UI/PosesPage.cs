using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace IdlePocket;

internal sealed partial class MainView
{
    Kind poseKind;
    Slot? poseSlot;
    string poseSearch = "", poseFor = "";
    bool sameOnly;
    Variant? picked;
    Variant[] choices = [];

    void PosesPage()
    {
        if (Kit.Segments("kind", Slots.Poses.Select(Slots.Label).ToArray(), (int)poseKind, out int kind)) { poseKind = (Kind)kind; poseSlot = null; picking = false; }
        var slots = pocket.Slots.Where(s => s.Kind == poseKind).ToArray();
        poseSlot = slots.FirstOrDefault(s => s == poseSlot) ?? slots.FirstOrDefault(s => s == pocket.Current) ?? slots.FirstOrDefault();
        if (poseSlot is not { } slot) return;
        var room = ImGui.GetContentRegionAvail();
        float side = Math.Min(Kit.Px(270), room.X * .4f);
        using (Kit.Child("slots", new(side, room.Y), Kit.Panel, 8))
        {
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, Kit.Px(3)));
            foreach (var s in slots)
            {
                var live = pocket.Live.GetValueOrDefault(s);
                string from = live?.Variant is { } v ? v.IsGame ? "The game's own" : v.Title : live?.Loop.Title ?? "";
                if (Kit.Row("slot" + s.Index, 0, s.Name, live?.Look is { Length: > 0 } look ? from + "  ·  " + look : from, s == slot, s == pocket.Current, picture: (at, size) => Kit.Number(s.Index, at, size, s == slot), tip: s == pocket.Current ? "Your character is in this pose." : "")) { poseSlot = s; picking = false; }
            }
            ImGui.PopStyleVar();
        }
        ImGui.SameLine(0, Kit.Px(12));
        using (Kit.Child("pose", new(0, room.Y)))
        {
            if (picking) Picker(slot);
            else Animation(slot, pocket.Live.GetValueOrDefault(slot)?.Variant, true);
        }
    }

    // Any pose of the same kind fits into any of its slots.
    void Picker(Slot slot)
    {
        if (Kit.Button("back", "", Symbol.Back, ButtonLook.Quiet, tip: "Back")) { picking = false; return; }
        Kit.Beside(4);
        ImGui.BeginGroup();
        using (Kit.Art.Title()) Kit.Label("Choose for " + slot.Title.ToLowerInvariant());
        ImGui.EndGroup();
        float chip = Kit.ButtonWidth("Made for this pose") + Kit.Px(4);
        bool changed = Kit.Search("poseSearch", "Search your mods", ref poseSearch, ImGui.GetContentRegionAvail().X - chip);
        Kit.Beside();
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Kit.Px(2));
        if (Kit.Chip("same", "Made for this pose", "", sameOnly, "Every pose can go anywhere of the same kind. This hides the ones made for another number.")) { sameOnly = !sameOnly; changed = true; }
        string state = slot.Loop + pocket.Mods.GetHashCode();
        if (changed || poseFor != state)
        {
            poseFor = state;
            choices = pocket.Slots.Where(s => s.Kind == slot.Kind).Select(Variant.Game).Concat(pocket.Mods.SelectMany(m => m.Variants).Where(v => v.Slot.Kind == slot.Kind))
                .Where(v => (!sameOnly || v.Slot == slot) && Matches(v, poseSearch)).ToArray();
        }
        float foot = picked == null ? 0 : Kit.ButtonHeight + Kit.Px(28) + Kit.Em;
        using (Kit.Child("choices", new(0, ImGui.GetContentRegionAvail().Y - (foot == 0 ? 0 : foot + Kit.Px(8))), Kit.Panel, 8))
        {
            if (choices.Length == 0) Kit.Empty(Symbol.Search, "Nothing found", "Try another word or show the poses made for other numbers too.");
            Rows(choices.Length, i =>
            {
                var v = choices[i];
                if (Kit.Row("choice" + i, 0, v.IsGame ? v.Slot.Title : v.Title, v.IsGame ? "The game's own" : (v.Option == "" ? "" : v.Option + "  ·  ") + "made for " + v.Slot.Title.ToLowerInvariant(), v == picked, pocket.On(v), picture: (at, size) => Kit.Number(v.Slot.Index, at, size, v == picked), tip: v.Label)) picked = v;
            });
        }
        if (picked is not { } from) return;
        using (Kit.Child("chosen", new(0, foot), Kit.Panel, 10, ImGuiWindowFlags.NoScrollbar))
        {
            bool idle = pocket.Working == null;
            Kit.Label(Kit.Fit(from.IsGame ? from.Slot.Title : from.Title + (from.Label == "" ? "" : "  ·  " + from.Label), ImGui.GetContentRegionAvail().X));
            if (Kit.Button("useHere", "Use it here", Symbol.Check, ButtonLook.Primary, idle, "Puts a copy in your own set. The rest of that mod stays off.")) { pocket.Put(slot, from); picking = false; }
            Kit.Beside();
            if (Kit.Button("tryHere", "Play", Symbol.Play, enabled: idle, tip: "See it on your character. Nothing is changed.")) pocket.Try(from, slot);
            if (from.IsGame || from.Slot != slot) return;
            Kit.Beside();
            if (Kit.Button("whole", "Turn on the whole mod", Symbol.Off, enabled: idle, tip: "Better for poses with props or effects. Its other poses come along.")) { pocket.TurnOn(from); picking = false; }
        }
    }

    static bool Matches(Variant v, string search) => search.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .All(w => v.Title.Contains(w, StringComparison.OrdinalIgnoreCase) || v.Label.Contains(w, StringComparison.OrdinalIgnoreCase) || v.Slot.Title.Contains(w, StringComparison.OrdinalIgnoreCase) || v.Mod.Contains(w, StringComparison.OrdinalIgnoreCase));

    // Long lists only draw what is on screen.
    static unsafe void Rows(int count, Action<int> row)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, Kit.Px(3)));
        var clipper = new ImGuiListClipper();
        clipper.Begin(count, Kit.RowHeight + Kit.Px(3));
        while (clipper.Step()) for (int i = clipper.DisplayStart; i < clipper.DisplayEnd; i++) row(i);
        clipper.End();
        ImGui.PopStyleVar();
    }
}
