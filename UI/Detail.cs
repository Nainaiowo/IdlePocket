using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace IdlePocket;

// One animation with everything that can be done to it. Shared by every page.
internal sealed partial class MainView
{
    bool picking;

    void NowPage()
    {
        Kit.Heading("Playing now");
        if (pocket.Current is not { } slot) { Kit.Wrapped("Your character is moving. Stand still, sit down or start a dance and it shows up here.", Kit.Dim); Kit.Gap(6); }
        else Animation(slot, pocket.Live.GetValueOrDefault(slot)?.Variant, slot.IsPose);
        if (pocket.History.Length == 0) return;
        Kit.Gap(6);
        Kit.Heading("Recent changes");
        foreach (var entry in pocket.History.Take(3)) HistoryRow(entry);
    }

    static string Where(Variant v, Slot slot) => v.Label == "" ? slot.Title : $"{slot.Title}  ·  {v.Label}";

    // The full pane for a slot and the animation chosen for it. Null means something Idle Pocket cannot read plays there.
    void Animation(Slot slot, Variant? v, bool choose)
    {
        var live = pocket.Live.GetValueOrDefault(slot);
        bool on = v != null && pocket.On(v), mine = v != null && pocket.Mine(v), idle = pocket.Working == null;
        Kit.Card("animation", () =>
        {
            Kit.Icon(slot.Icon, 52);
            Kit.Beside(14);
            ImGui.BeginGroup();
            float room = ImGui.GetContentRegionAvail().X;
            using (Kit.Art.Title()) Kit.Label(Kit.Fit(v == null ? live?.Loop.Title ?? "Unknown" : v.Title, room));
            Kit.Label(Kit.Fit(v == null ? slot.Title : Where(v, slot), room), Kit.Dim);
            if (v is { IsGame: false }) Kit.Tip((v.Label == "" ? "" : v.Label + "\n") + v.Loop + (pocket.About(v).Book?.MadeOn is { } race ? $"\nMade on the body of {Slots.Race(race)}." : ""));
            ImGui.EndGroup();
            Kit.Gap(6);
            if (v == null) { Kit.Wrapped("This comes from outside your mod list, so it can only be changed where it was made.", Kit.Dim); }
            else
            {
                // One button plays it, whether it is turned on or not.
                bool kept = on || v.IsGame;
                if (pocket.Trial is { Draft: false } t && t.Variant == v) { if (Kit.Button("stop", "Stop", Symbol.Stop, ButtonLook.Primary, idle)) pocket.StopTrying(); }
                else if (Kit.Button("play", "Play", Symbol.Play, ButtonLook.Primary, idle, kept ? slot.IsPose ? "Take this pose." : "Do this emote." : "See it on your character. Nothing is changed."))
                {
                    if (kept) pocket.Play(slot);
                    else pocket.Try(v);
                }
                if (!v.IsGame)
                {
                    Kit.Beside();
                    if (mine) { if (Kit.Button("out", "Take out of my set", Symbol.Close, enabled: idle, tip: "Whatever was behind it plays again.")) pocket.TakeOut(slot); }
                    else if (on) { if (Kit.Button("off", "Turn off", Symbol.Off, enabled: idle, tip: v.Option == "" ? "Turns this mod off in Penumbra." : "Switches off this option of the mod.")) pocket.TurnOff(v); }
                    else if (Kit.Button("on", "Turn on", Symbol.Off, enabled: idle, tip: "Switches this on in Penumbra and makes sure it wins.")) pocket.TurnOn(v);
                }
            }
            if (choose)
            {
                Kit.Beside();
                if (Kit.Button("swap", "Change animation", Symbol.Swap, v == null ? ButtonLook.Primary : ButtonLook.Normal, idle)) { (Page, poseKind, poseSlot, picking, picked) = (Page.Poses, slot.Kind, slot, true, null); }
            }
            if (v is { IsGame: false } && !mine)
            {
                Kit.Beside();
                if (Kit.Button("star", "", Symbol.Star, ButtonLook.Quiet, tip: pocket.Settings.Starred(v) ? "Remove from favorites" : "Add to favorites")) pocket.Settings.Toggle(v);
                if (pocket.Settings.Starred(v)) ImGui.GetWindowDrawList().AddCircleFilled(ImGui.GetItemRectMax() - new Vector2(Kit.Px(7), Kit.ButtonHeight - Kit.Px(7)), Kit.Px(3.5f), Kit.U(Kit.Amber));
                Kit.Beside(2);
                if (Kit.Button("penumbra", "", Symbol.Link, ButtonLook.Quiet, tip: "Show this mod in Penumbra")) pocket.ShowInPenumbra(v.Mod);
            }
            if (v is { IsGame: false }) Kit.Wrapped(on ? "Turned on. Friends you sync with get it too." : "Play is a quick look just for you. Turn it on to keep it and sync it.", Kit.Dim);
            if (v is { IsGame: false } && !on && live != null)
                Kit.Wrapped("Turned on there now: " + (live.Variant is { } w ? w.Title + (w.Label == "" ? "" : "  ·  " + w.Label) : live.Loop.Title), Kit.Faint);
        });
        if (v != null) Kit.Card("looks", () => LookList(slot, v, on));
    }

    void LookList(Slot slot, Variant v, bool on)
    {
        bool idle = pocket.Working == null;
        using (Kit.Art.Title()) Kit.Label("Looks");
        if (v.IsGame)
        {
            Kit.Wrapped("Give the game's own animation a different face. Idle Pocket keeps a copy in your own set, so the game stays untouched.", Kit.Dim);
            if (Kit.Button("adopt", "Add a look", Symbol.Plus, enabled: idle)) pocket.Put(slot, v, true);
            return;
        }
        var subject = pocket.About(v);
        if (subject.Book is not { } book)
        {
            Kit.Wrapped(subject.Problem != "" ? subject.Problem : "Reading…", Kit.Dim);
            return;
        }
        Look original = new("", LookFiles.Original, null, null, []);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(Kit.Px(4), Kit.Px(4)));
        foreach (var look in book.Looks.Prepend(original))
        {
            bool active = on && look.Key == book.Active, own = look.Key != "";
            float tools = own ? Kit.ButtonHeight * 2 + Kit.Px(14) : 0;
            var at = ImGui.GetCursorScreenPos();
            float width = ImGui.GetContentRegionAvail().X;
            if (Kit.Row("look" + look.Key, 0, look.Name, Describe(look), active, active, active ? Symbol.Check : "", 0, tools, (min, side) => Portrait(look, min, side), active ? "In use" : on ? "Use this look" : "Turn it on with this look")
                && idle && !active) pocket.UseLook(subject, look.Key);
            if (!own) continue;
            var next = ImGui.GetCursorScreenPos();
            ImGui.SetCursorScreenPos(new(at.X + width - tools + Kit.Px(4), at.Y + (Kit.RowHeight - Kit.ButtonHeight) / 2));
            if (Kit.Button("edit" + look.Key, "", Symbol.Pen, ButtonLook.Quiet, idle, "Edit")) Edit(book, v, look.Key);
            Kit.Beside(2);
            if (Kit.Button("delete" + look.Key, "", Symbol.Trash, ButtonLook.Quiet, idle, "Remove it from the mod. You can undo this.")) pocket.Delete(subject, look);
            ImGui.SetCursorScreenPos(next);
        }
        Bones(book, subject, idle);
        ImGui.PopStyleVar();
        if (Kit.Button("new", "New look", Symbol.Plus, enabled: idle, tip: "Pick faces or skip the intro.")) Edit(book, v, null);
        if (book.Looks.Count > 1 && !pocket.Mine(v))
        {
            Kit.Beside();
            if (Kit.Button("tidy", "Remove several", Symbol.Trash, enabled: idle, tip: "Pick the looks you do not need anymore.")) { Page = Page.Looks; looksOf = v.Mod; }
        }
        if (book.Problem != null && !book.Wrong.Any() && book.Intros.Count == 0) Kit.Wrapped("Its file is built in an unusual way, so its faces cannot be changed.", Kit.Dim);
    }

    // Offers a fix as one more line of the list when the bones are badly out of place. Ignoring it hides the line for good.
    void Bones(LookBook book, Subject subject, bool idle)
    {
        var v = subject.Variant;
        var wrong = book.Wrong.Where(f => f.Fixable).OrderByDescending(f => f.Off).ToArray();
        if (wrong.Length == 0 || book.Looks.Any(l => l.Fixes.Length > 0) || pocket.Settings.Ignores(v)) return;
        float tools = Kit.ButtonWidth("Fix", Symbol.Magic) + Kit.ButtonWidth("Ignore") + Kit.Px(16);
        var at = ImGui.GetCursorScreenPos();
        float width = ImGui.GetContentRegionAvail().X;
        if (Kit.Row("bones", 0, "Bones are off", string.Join(", ", wrong.Select(f => f.Label)), false, right: tools,
            picture: (min, side) => Badge(Symbol.Warning, Kit.Amber, min, side), tip: "This is how far the mod pulls these from their place:\n" + string.Join("\n", wrong.Select(f => f.Label)) + "\n\nClick to choose which ones to fix.") && idle) Edit(book, v, null, true);
        var next = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(new(at.X + width - tools + Kit.Px(4), at.Y + (Kit.RowHeight - Kit.ButtonHeight) / 2));
        if (Kit.Button("fixBones", "Fix", Symbol.Magic, enabled: idle, tip: "Adds a look with the bones put back and switches to it. The original stays.")) pocket.Mend(subject);
        Kit.Beside(4);
        if (Kit.Button("ignoreBones", "Ignore", look: ButtonLook.Quiet, tip: "It is meant to look like this. Do not mention it again.")) pocket.Settings.Ignore(v);
        ImGui.SetCursorScreenPos(next);
    }

    static string Describe(Look look)
    {
        if (look.Key == "") return "As the animation came";
        if (look.Broken) return "This look cannot be read";
        var parts = new List<string>();
        if (look.Faces is { } f)
        {
            int count = f.Blocks.Select(b => b.Face).Append(f.Base).Where(x => x != "").Distinct().Count();
            parts.Add(count > 1 ? count + " faces" : Faces.Label(f.Base != "" ? f.Base : f.Blocks[0].Face) + " the whole time");
        }
        else if (look.Fixes.Length == 0) parts.Add("Original faces");
        if (look.Intro is { Off: true }) parts.Add("no intro");
        if (look.Fixes.Length > 0) parts.Add(string.Join(", ", Body.Joints.Where(j => look.Fixes.Contains(j.Key)).Select((j, i) => i == 0 && parts.Count == 0 ? j.Name : j.Name.ToLowerInvariant())) + " fixed");
        return string.Join("  ·  ", parts);
    }

    // Up to four of the faces a look wears.
    static void Portrait(Look look, Vector2 min, float side)
    {
        var faces = look.Faces is { } f ? f.Blocks.OrderByDescending(b => b.Length).Select(b => b.Face).Prepend(f.Base).Where(x => x != "").Distinct().Take(4).Select(x => Faces.Find(x)?.Icon ?? 0).ToArray() : [];
        float size = side / Kit.Art.Scale;
        if (faces.Length == 1) { Kit.Icon(faces[0], size, min); return; }
        if (faces.Length > 1)
        {
            float half = side / 2;
            for (int i = 0; i < faces.Length; i++) Kit.Icon(faces[i], size / 2 - 1, min + new Vector2(i % 2 * half, faces.Length == 2 ? half / 2 : i / 2 * half));
            return;
        }
        Badge(look.Fixes.Length > 0 ? Symbol.Magic : look.Intro is { Off: true } ? Symbol.Play : look.Broken ? Symbol.Warning : Symbol.Smile, Kit.Dim, min, side);
    }

    static void Badge(string symbol, Vector4 color, Vector2 min, float side)
    {
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, min + new Vector2(side), Kit.U(Kit.Raised), Kit.Px(7));
        using (Kit.Art.Symbols()) { var s = ImGui.CalcTextSize(symbol); draw.AddText(min + (new Vector2(side) - s) / 2, Kit.U(color), symbol); }
    }
}
