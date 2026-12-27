using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace IdlePocket;

// Makes or changes a look: which faces, whether the intro plays, and which bones to put back.
internal sealed class EditorView(Pocket pocket, LookEditor look, Action close)
{
    enum Grab { None, Move, Left, Right }

    internal readonly LookEditor Look = look;
    float zoom = 1;
    bool asking;
    (Lane Lane, Grab Part, FaceTrack From, float At)? drag;

    LookBook Book => Look.Book;

    internal void Draw()
    {
        bool idle = pocket.Working == null;
        if (Kit.Button("back", "", Symbol.Back, ButtonLook.Quiet, tip: "Back")) { if (Look.Changed) asking = true; else { Leave(); return; } }
        Kit.Beside(6);
        ImGui.BeginGroup();
        using (Kit.Art.Title()) Kit.Label(Look.Key == null ? "New look" : "Edit look");
        ImGui.EndGroup();
        Kit.Beside(12);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Kit.Px(6));
        Kit.Label(Kit.Fit($"{Book.Slot.Title}  ·  {Look.Variant.Title}", ImGui.GetContentRegionAvail().X), Kit.Dim);
        if (asking)
        {
            Kit.Label("Throw away the unsaved changes?", Kit.Amber);
            Kit.Beside();
            if (Kit.Button("discard", "Discard", look: ButtonLook.Danger)) { Leave(); return; }
            Kit.Beside();
            if (Kit.Button("keep", "Keep editing")) asking = false;
        }
        float foot = Kit.ButtonHeight + Kit.Px(24);
        using (Kit.Child("editor", new(0, ImGui.GetContentRegionAvail().Y - foot - Kit.Px(8))))
        {
            Kit.Card("faces", FaceCard);
            if (Book.Slot is { Intro: not null, PlaysIntro: true }) Kit.Card("intro", IntroCard);
            if (Book.Wrong.Any() || Look.Fixes.Count > 0) Kit.Card("bones", BoneCard);
        }
        using (Kit.Child("foot", new(0, foot), Kit.Panel, 12, ImGuiWindowFlags.NoScrollbar)) Footer(idle);
    }

    void Leave()
    {
        if (pocket.Trial is { Draft: true }) pocket.StopTrying();
        close();
    }

    void Footer(bool idle)
    {
        string? issue = Look.Issue;
        bool ready = issue == null && idle;
        string use = Look.Key == null ? "Save and use" : "Save changes";
        float right = Kit.ButtonWidth("Play", Symbol.Play) + Kit.ButtonWidth(use, Symbol.Check) + (Look.Key == null ? Kit.ButtonWidth("Save") + Kit.Px(8) : 0) + Kit.Px(16);
        float reset = Look.CanReset ? Kit.ButtonHeight + Kit.Px(4) : 0, field = Math.Min(Kit.Px(260), ImGui.GetContentRegionAvail().X - right - Kit.Px(60)) - reset;
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (Kit.ButtonHeight - Kit.Em) / 2);
        Kit.Label("Name", Kit.Dim);
        Kit.Beside();
        ImGui.SetCursorPosY(Kit.Px(12));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(Kit.Px(10), (Kit.ButtonHeight - Kit.Em) / 2));
        ImGui.SetNextItemWidth(field);
        if (ImGui.InputTextWithHint("##name", "Name of this look", ref Look.Name, 60)) Look.Named = Look.Name.Trim() != "";
        ImGui.PopStyleVar();
        if (issue != null) Kit.Tip(issue);
        if (reset > 0)
        {
            Kit.Beside(4);
            ImGui.SetCursorPosY(Kit.Px(12));
            if (Kit.Button("resetName", "", Symbol.Undo, ButtonLook.Quiet, tip: "Use the automatic name again. It follows what you pick.")) Look.ResetName();
        }
        ImGui.SetCursorPos(new(ImGui.GetWindowWidth() - Kit.Px(12) - right + Kit.Px(8), Kit.Px(12)));
        string why = issue ?? "";
        if (Kit.Button("preview", "Play", Symbol.Play, enabled: idle && Look.Issue is null or "Nothing changed yet." && idle, tip: why != "" ? why : "See it on your character without saving.")) pocket.Preview(Look);
        if (Look.Key == null)
        {
            Kit.Beside();
            if (Kit.Button("save", "Save", enabled: ready, tip: why != "" ? why : "Adds it to the mod without switching to it.")) pocket.Save(Look, false, close);
        }
        Kit.Beside();
        if (Kit.Button("use", use, Symbol.Check, ButtonLook.Primary, ready, why)) pocket.Save(Look, true, close);
    }

    void FaceCard()
    {
        using (Kit.Art.Title()) Kit.Label("Faces");
        if (!Look.CanFace)
        {
            Kit.Wrapped("This file is built in an unusual way, so its faces stay as they are.", Kit.Dim);
            return;
        }
        if (Kit.Segments("mode", ["Original", "One face", "Several faces"], (int)Look.Mode, out int mode, [true, true, Look.CanTime])) Look.Use((FaceMode)mode);
        if (Look.Note != "") Kit.Wrapped(Look.Note, Kit.Amber);
        if (Look.Mode == FaceMode.Original) { Kit.Wrapped("The faces stay the way the animation came.", Kit.Dim); return; }
        if (Look.Mode == FaceMode.One) Kit.Label(Look.One == "" ? "Pick the face to wear the whole time." : Faces.Label(Look.One) + " the whole time.", Kit.Dim);
        else Several();
        Grid();
    }

    void Grid()
    {
        float width = Kit.Px(80), height = Kit.Px(44) + Kit.Em + Kit.Px(8), room = ImGui.GetContentRegionAvail().X;
        int columns = Math.Max(1, (int)((room + Kit.Px(4)) / (width + Kit.Px(4)))), n = 0;
        width = MathF.Floor((room - Kit.Px(4) * (columns - 1)) / columns);
        string worn = Look.Worn;
        // The animation can come with faces outside the usual list.
        var extra = new[] { Look.Loop, Look.Intro }.OfType<Lane>().SelectMany(l => l.Original.Blocks.Select(b => b.Face).Append(l.Original.Base)).Append(worn).Where(f => f != "" && Faces.Find(f) == null).Distinct();
        var draw = ImGui.GetWindowDrawList();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(Kit.Px(4), Kit.Px(4)));
        foreach (var face in Faces.All.Concat(extra.Select(f => new Face(f, Faces.Label(f), 0))))
        {
            if (n++ % columns != 0) ImGui.SameLine();
            bool click = ImGui.InvisibleButton("##face" + face.Key, new(width, height)), hover = ImGui.IsItemHovered(), on = face.Key == worn;
            var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            if (on || hover) draw.AddRectFilled(min, max, on ? Kit.U(Kit.Mint, .18f) : Kit.U(Kit.Hover, .7f), Kit.Px(9));
            if (on) draw.AddRect(min, max, Kit.U(Kit.Mint), Kit.Px(9), ImDrawFlags.None, Kit.Px(1.5f));
            Kit.Icon(face.Icon, 36, new(MathF.Round(min.X + (width - Kit.Px(36)) / 2), min.Y + Kit.Px(6)));
            float size = ImGui.GetFontSize() * .82f, wide = ImGui.CalcTextSize(face.Name).X * .82f;
            string name = wide <= width - Kit.Px(4) ? face.Name : Kit.Fit(face.Name, (width - Kit.Px(4)) / .82f);
            draw.AddText(ImGui.GetFont(), size, new(min.X + (width - Math.Min(wide, ImGui.CalcTextSize(name).X * .82f)) / 2, max.Y - size - Kit.Px(6)), Kit.U(on ? Kit.Mint : Kit.Dim), name, 0);
            if (hover) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (click) Look.Wear(face.Key);
        }
        ImGui.PopStyleVar();
    }

    // ---- Timeline ----

    void Several()
    {
        var playing = pocket.Follow(Look);
        if (Look.Intro is { } intro && !Look.SkipIntro) LaneRow(intro, playing == intro);
        LaneRow(Look.Loop!, playing == Look.Loop);
        var lane = Look.Current!;
        if (Look.SkipIntro && lane == Look.Intro) lane = Look.Current = Look.Loop!;
        bool picked = lane.Picked >= 0 && lane.Picked < lane.Track.Blocks.Length;
        if (picked)
        {
            var block = lane.Track.Blocks[lane.Picked];
            float start = (float)block.Start / FaceTrack.Rate, length = (float)block.Length / FaceTrack.Rate, end = (float)lane.Track.Length / FaceTrack.Rate;
            ImGui.AlignTextToFramePadding();
            Kit.Label(Faces.Label(block.Face), Kit.Mint);
            Kit.Beside(14);
            Kit.Label("starts at", Kit.Dim); Kit.Beside(6);
            ImGui.SetNextItemWidth(Kit.Px(72));
            if (ImGui.DragFloat("##start", ref start, .02f, 0, end, "%.2f s")) lane.Track = lane.Track.Move(lane.Picked, (int)Math.Round(start * FaceTrack.Rate) - block.Start);
            Kit.Beside(12);
            Kit.Label("lasts", Kit.Dim); Kit.Beside(6);
            ImGui.SetNextItemWidth(Kit.Px(72));
            if (ImGui.DragFloat("##length", ref length, .02f, 0, end, "%.2f s")) lane.Track = lane.Track.Resize(lane.Picked, false, (int)Math.Round(length * FaceTrack.Rate) - block.Length);
            Kit.Beside(12);
            if (Kit.Button("removeFace", "Remove", Symbol.Trash)) Look.Remove(lane);
            Kit.Label("Pick a face to change this part.", Kit.Dim);
        }
        else if (lane.Spot is { } spot) Kit.Label($"Pick a face to add at {Kit.Seconds(spot)}.", Kit.Dim);
        else Kit.Label($"Pick a face for the rest of the {lane.Title.ToLowerInvariant()}, or click a spot on the bar to add one there.", Kit.Dim);
        Length(playing == Look.Loop);
    }

    void Length(bool playing)
    {
        var (lane, timing) = (Look.Loop!, Book.Timing!);
        if (timing.Endless && Book.Slot.Loops)
        {
            int loops = Math.Max(1, (int)Math.Round((float)lane.Track.Length / timing.Frames));
            ImGui.AlignTextToFramePadding();
            Kit.Label("The faces cover", Kit.Dim); Kit.Beside(6);
            if (Kit.Button("less", "", Symbol.Minus, enabled: loops > 1)) Look.Resize((loops - 1) * timing.Frames);
            Kit.Beside(6);
            ImGui.AlignTextToFramePadding();
            Kit.Label(loops == 1 ? "1 round" : loops + " rounds"); Kit.Beside(6);
            if (Kit.Button("more", "", Symbol.Plus, enabled: (long)(loops + 1) * timing.Frames <= FaceTrack.MaxLength)) Look.Resize((loops + 1) * timing.Frames);
            Kit.Beside(6);
            Kit.Label($"of the dance ({Kit.Seconds(lane.Track.Length)}).", Kit.Dim);
            Kit.Tip($"This dance never restarts by itself, so the faces repeat for {TimeSpan.FromSeconds(lane.Track.Loops(true) * lane.Track.Length / FaceTrack.Rate):m\\:ss} and then the last one stays.");
        }
        if (playing && lane.Clock.Restart is { } restart && Math.Abs(restart - lane.Track.Length) > 3 && (!timing.Endless || restart < lane.Track.Length * lane.Track.Loops(true)))
        {
            Kit.Wrapped($"In game this restarts every {Kit.Seconds(restart)}, but the bar is {Kit.Seconds(lane.Track.Length)} long.", Kit.Amber);
            if (Kit.Button("match", "Match the game", Symbol.Magic)) Look.Resize(restart);
        }
    }

    static Vector4 Tint(string face)
    {
        // Neighbouring faces get clearly different colors.
        int index = Array.FindIndex(Faces.All, f => f.Key == face);
        if (index < 0) index = face.Sum(c => c);
        float hue = index * .618034f % 1 * 6, x = 1 - Math.Abs(hue % 2 - 1);
        var (r, g, b) = (int)hue switch { 0 => (1f, x, 0f), 1 => (x, 1f, 0f), 2 => (0f, 1f, x), 3 => (0f, x, 1f), 4 => (x, 0f, 1f), _ => (1f, 0f, x) };
        return new(.27f + .3f * r, .27f + .3f * g, .3f + .3f * b, 1);
    }

    void LaneRow(Lane lane, bool playing)
    {
        float side = Kit.Px(92), bar = Kit.Px(38), ruler = Kit.Em + Kit.Px(4);
        var at = ImGui.GetCursorScreenPos();
        bool rest = Look.Current == lane && lane.Picked < 0 && lane.Spot == null;
        ImGui.BeginGroup();
        ImGui.Dummy(new(side, ruler - ImGui.GetStyle().ItemSpacing.Y));
        bool click = ImGui.InvisibleButton("##rest" + lane.Title, new(side - Kit.Px(8), bar));
        var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, max, rest ? Kit.U(Kit.Mint, .18f) : Kit.U(ImGui.IsItemHovered() ? Kit.Hover : Kit.Raised), Kit.Px(8));
        if (rest) draw.AddRect(min, max, Kit.U(Kit.Mint), Kit.Px(8));
        draw.AddText(new(min.X + Kit.Px(10), (min.Y + max.Y - Kit.Em) / 2), Kit.U(rest ? Kit.Mint : Kit.Text), lane.Title);
        Kit.Tip($"Choose the face for the rest of the {lane.Title.ToLowerInvariant()}.");
        if (click) { Look.Current = lane; lane.Picked = -1; lane.Spot = null; }
        ImGui.EndGroup();
        ImGui.SetCursorScreenPos(at + new Vector2(side, 0));
        using (Kit.Child("lane" + lane.Title, new(0, ruler + bar + (zoom > 1 ? ImGui.GetStyle().ScrollbarSize : 0)), flags: ImGuiWindowFlags.HorizontalScrollbar | ImGuiWindowFlags.NoScrollWithMouse)) Bar(lane, playing, ruler, bar);
        if (ImGui.IsItemHovered() && ImGui.GetIO().KeyCtrl && ImGui.GetIO().MouseWheel != 0) zoom = Math.Clamp(zoom * (ImGui.GetIO().MouseWheel > 0 ? 1.25f : .8f), 1, 12);
        if (lane != Look.Loop) return;
        Kit.Label("Zoom", Kit.Faint);
        Kit.Beside(8);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(Kit.Px(4), Kit.Px(1)));
        ImGui.SetNextItemWidth(Kit.Px(140));
        ImGui.SliderFloat("##zoom", ref zoom, 1, 12, "");
        ImGui.PopStyleVar();
        Kit.Beside(12);
        Kit.Label(playing ? "Playing now" : "Start it in game to see where it is.", Kit.Faint);
    }

    void Bar(Lane lane, bool playing, float ruler, float height)
    {
        var line = lane.Track;
        float width = Math.Max(Kit.Px(80), ImGui.GetContentRegionAvail().X * zoom), unit = width / line.Length;
        var origin = ImGui.GetCursorScreenPos();
        float top = origin.Y + ruler, bottom = top + height;
        ImGui.InvisibleButton("##bar" + lane.Title, new(width, ruler + height));
        float mouse = Math.Clamp((ImGui.GetMousePos().X - origin.X) / unit, 0, line.Length - 1);
        bool hovered = ImGui.IsItemHovered(), pressed = ImGui.IsItemActivated(), held = ImGui.IsItemActive();

        // A face that crosses the end of a loop is drawn in two pieces.
        IEnumerable<(float From, float To, bool Start, bool End)> Parts(FaceBlock b)
        {
            int over = b.Start + b.Length - line.Length;
            if (over <= 0) { yield return (b.Start, b.Start + b.Length, true, true); yield break; }
            yield return (b.Start, line.Length, true, false);
            yield return (0, over, false, true);
        }
        (int Index, Grab Part) Hit()
        {
            float edge = Kit.Px(7) / unit;
            for (int i = 0; i < line.Blocks.Length; i++)
                foreach (var (from, to, start, end) in Parts(line.Blocks[i]))
                {
                    if (mouse < from || mouse > to) continue;
                    float reach = Math.Min(edge, (to - from) / 3);
                    return (i, start && mouse - from < reach ? Grab.Left : end && to - mouse < reach ? Grab.Right : Grab.Move);
                }
            return (-1, Grab.None);
        }
        var hit = hovered || pressed ? Hit() : (-1, Grab.None);
        if (pressed)
        {
            Look.Current = lane;
            (lane.Picked, lane.Spot) = (hit.Item1, hit.Item1 < 0 ? (int)mouse : null);
            drag = hit.Item1 < 0 ? null : (lane, hit.Item2, line, mouse);
        }
        if (held && drag is { } d && d.Lane == lane && lane.Picked >= 0 && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 3))
        {
            int delta = (int)Math.Round(mouse - d.At);
            lane.Track = line = d.Part == Grab.Move ? d.From.Move(lane.Picked, delta) : d.From.Resize(lane.Picked, d.Part == Grab.Left, delta);
        }
        if (!held && drag is { } over && over.Lane == lane) drag = null;
        if ((drag is { } now && now.Lane == lane ? now.Part : hit.Item2) is Grab.Left or Grab.Right) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);
        else if (hovered) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        if (hovered && drag == null) ImGui.SetTooltip(hit.Item1 >= 0 ? $"{Faces.Label(line.Blocks[hit.Item1].Face)}\nDrag to move it, or drag an edge." : $"{Kit.Seconds(mouse)}\nClick to add a face here.");

        var draw = ImGui.GetWindowDrawList();
        float X(float frame) => origin.X + frame * unit;
        void Piece(float from, float to, string face, bool rest, float inset)
        {
            Vector2 min = new(X(from) + 1, top + inset), max = new(X(to) - 1, bottom - inset);
            draw.AddRectFilled(min, max, Kit.U(rest ? Kit.Hover : Tint(face)), Kit.Px(6));
            draw.PushClipRect(min, max, true);
            float icon = Kit.Px(24), x = min.X + Kit.Px(6);
            if (Faces.Find(face) is { } known && max.X - min.X > icon + Kit.Px(8)) { Kit.Icon(known.Icon, 24, new(x, (min.Y + max.Y - icon) / 2), rest ? .7f : 1); x += icon + Kit.Px(6); }
            string name = Kit.Fit(Faces.Label(face), max.X - x - Kit.Px(4));
            if (name.Length > 3 || name == Faces.Label(face)) draw.AddText(new(x, (min.Y + max.Y - Kit.Em) / 2), Kit.U(rest ? Kit.Dim : Kit.Text), name);
            draw.PopClipRect();
        }
        draw.AddRectFilled(new(origin.X, top), new(X(line.Length), bottom), Kit.U(Kit.Raised), Kit.Px(6));
        if (line.Base != "") Piece(0, line.Length, line.Base, true, 0);
        float step = new[] { .1f, .25f, .5f, 1, 2, 5, 10, 30, 60, 120 }.FirstOrDefault(s => s * FaceTrack.Rate * unit >= Kit.Px(48), 300);
        for (int i = 0; i * step * FaceTrack.Rate <= line.Length; i++)
        {
            float x = X(i * step * FaceTrack.Rate);
            draw.AddLine(new(x, top - Kit.Px(5)), new(x, top), Kit.U(Kit.Faint));
            if (x + Kit.Px(28) < X(line.Length)) draw.AddText(new(x + Kit.Px(3), origin.Y - Kit.Px(2)), Kit.U(Kit.Faint), $"{i * step:0.##}s");
        }
        // Where each round of an endless dance begins.
        if (lane == Look.Loop && Book.Timing is { Endless: true } timing)
            for (int frame = timing.Frames; frame < line.Length; frame += timing.Frames) draw.AddLine(new(X(frame), top), new(X(frame), bottom), Kit.U(Kit.Dim, .6f), Kit.Px(2));
        for (int i = 0; i < line.Blocks.Length; i++)
            foreach (var (from, to, _, _) in Parts(line.Blocks[i]))
            {
                Piece(from, to, line.Blocks[i].Face, false, Kit.Px(2));
                if (i == lane.Picked && Look.Current == lane) draw.AddRect(new(X(from) + 1, top + Kit.Px(2)), new(X(to) - 1, bottom - Kit.Px(2)), Kit.U(Kit.Mint), Kit.Px(6), ImDrawFlags.None, Kit.Px(2));
            }
        if (Look.Current == lane && lane.Spot is { } spot)
        {
            draw.AddLine(new(X(spot), top - Kit.Px(4)), new(X(spot), bottom), Kit.U(Kit.Mint), Kit.Px(2));
            draw.AddCircleFilled(new(X(spot), top - Kit.Px(4)), Kit.Px(4), Kit.U(Kit.Mint));
        }
        if (playing)
        {
            float x = X(line.Once ? Math.Min(lane.Clock.Frame, line.Length) : lane.Clock.Frame % line.Length);
            draw.AddLine(new(x, origin.Y), new(x, bottom), Kit.U(Kit.Amber), Kit.Px(2));
        }
    }

    void IntroCard()
    {
        using (Kit.Art.Title()) Kit.Label("Intro");
        if (Look.Intro == null) { Kit.Wrapped(Book.IntroNote == "" ? "This animation has no intro." : Book.IntroNote, Kit.Dim); return; }
        if (Kit.Segments("introMode", ["Play it", "Skip it"], Look.SkipIntro ? 1 : 0, out int skip)) { Look.SkipIntro = skip == 1; Look.Rename(); }
        if (Book.Intros.Count > 1 && !Look.SkipIntro)
        {
            Kit.Beside(12);
            ImGui.SetNextItemWidth(Math.Min(Kit.Px(260), ImGui.GetContentRegionAvail().X));
            if (ImGui.BeginCombo("##introChoice", Kit.Plain(Look.Start!.Label)))
            {
                foreach (var choice in Book.Intros)
                    if (ImGui.Selectable($"{Kit.Plain(choice.Label)}  ·  {Kit.Seconds(choice.Original.Length)}##{choice.Source}", choice == Look.Start)) Look.Pick(choice);
                ImGui.EndCombo();
            }
        }
        Kit.Wrapped(Look.SkipIntro ? "It starts straight away." : $"A short part of {Kit.Seconds(Look.Intro.Track.Length)} that plays once before the rest.", Kit.Dim);
    }

    void BoneCard()
    {
        using (Kit.Art.Title()) Kit.Label("Bones");
        Kit.Wrapped("The mod pulls these away from where they belong. Pick the ones to put back.", Kit.Dim);
        foreach (var fault in Book.Faults.Where(f => f.Off >= Body.Broken || Look.Fixes.Contains(f.Joint.Key)).OrderByDescending(f => f.Off))
        {
            if (fault.Fixable) { if (Kit.Toggle("bone" + fault.Joint.Key, fault.Label + " off", Look.Fixes.Contains(fault.Joint.Key))) Look.Toggle(fault.Joint); }
            else Kit.Label(fault.Label + " off. It moves along with the hips, so it cannot be put back.", Kit.Faint);
        }
    }
}
