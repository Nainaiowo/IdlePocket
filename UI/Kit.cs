using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace IdlePocket;

// Pictures and fonts come from the host.
internal interface IArt
{
    float Scale { get; }
    ImTextureID? Icon(uint id);
    IDisposable Title();
    IDisposable Symbols();
}

// FontAwesome symbols.
internal static class Symbol
{
    internal const string Play = "\uf04b", Stop = "\uf04d", Plus = "\uf067", Trash = "\uf2ed", Pen = "\uf304", Check = "\uf00c", Undo = "\uf0e2", Star = "\uf005", Search = "\uf002",
        Cog = "\uf013", Music = "\uf001", Pose = "\uf183", History = "\uf1da", Close = "\uf00d", Back = "\uf060", Eye = "\uf06e", Folder = "\uf07c", Heart = "\uf004", Off = "\uf011",
        Link = "\uf35d", Swap = "\uf362", Down = "\uf078", Right = "\uf054", Smile = "\uf118", Info = "\uf05a", Warning = "\uf071", Minus = "\uf068", Magic = "\uf0d0", Save = "\uf0c7";
}

internal enum ButtonLook { Normal, Primary, Quiet, Danger }

// The small set of widgets every page is made of.
internal static class Kit
{
    internal static IArt Art = null!;
    internal static float Px(float v) => MathF.Round(v * Art.Scale);
    internal static float Em => ImGui.GetTextLineHeight();

    static Vector4 C(int rgb, float a = 1) => new((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f, a);
    internal static readonly Vector4 Back = C(0x15161D), Rail = C(0x101117), Panel = C(0x1D1F29), Raised = C(0x282B38), Hover = C(0x333747), Edge = C(0x343848),
        Text = C(0xEDEFF7), Dim = C(0xA3A8BA), Faint = C(0x767C90), Mint = C(0x7DE8CC), Ink = C(0x0D1F1B), Pink = C(0xFFA3C4), Amber = C(0xFFCC6E), Red = C(0xFF8C8C);
    internal static uint U(Vector4 c, float alpha = 1) => ImGui.GetColorU32(c with { W = c.W * alpha });
    static Vector4 Mix(Vector4 a, Vector4 b, float t) => a + (b - a) * t;

    internal readonly struct Scope(Action end) : IDisposable { public void Dispose() => end(); }

    internal static Scope Style()
    {
        (ImGuiCol, Vector4)[] colors =
        [
            (ImGuiCol.Text, Text), (ImGuiCol.TextDisabled, Dim), (ImGuiCol.ChildBg, default), (ImGuiCol.PopupBg, C(0x20222D)), (ImGuiCol.Border, Edge), (ImGuiCol.FrameBg, Raised),
            (ImGuiCol.FrameBgHovered, Hover), (ImGuiCol.FrameBgActive, Hover), (ImGuiCol.Header, Mint with { W = .18f }), (ImGuiCol.HeaderHovered, Hover), (ImGuiCol.HeaderActive, Hover),
            (ImGuiCol.Button, Raised), (ImGuiCol.ButtonHovered, Hover), (ImGuiCol.ButtonActive, Hover), (ImGuiCol.CheckMark, Mint), (ImGuiCol.SliderGrab, Mint), (ImGuiCol.SliderGrabActive, Mint),
            (ImGuiCol.ScrollbarBg, default), (ImGuiCol.ScrollbarGrab, Raised), (ImGuiCol.ScrollbarGrabHovered, Hover), (ImGuiCol.ScrollbarGrabActive, Hover), (ImGuiCol.TextSelectedBg, Mint with { W = .3f })
        ];
        foreach (var (id, color) in colors) ImGui.PushStyleColor(id, color);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, Px(7));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, Px(10));
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, Px(8));
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, Px(6));
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, Px(10));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(Px(10), Px(6)));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(Px(8), Px(8)));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Px(12), Px(10)));
        return new(() => { ImGui.PopStyleVar(8); ImGui.PopStyleColor(colors.Length); });
    }

    internal static Scope Child(string id, Vector2 size, Vector4 back = default, float pad = 0, ImGuiWindowFlags flags = ImGuiWindowFlags.None)
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, back);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Px(pad), Px(pad)));
        ImGui.BeginChild(id, size, false, flags | ImGuiWindowFlags.AlwaysUseWindowPadding);
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
        return new(ImGui.EndChild);
    }

    static readonly Dictionary<uint, float> heights = [];
    // A rounded box that grows with its content.
    internal static void Card(string id, Action content, Vector4? back = null, float pad = 14)
    {
        uint key = ImGui.GetID(id);
        float height = heights.GetValueOrDefault(key, Px(60));
        using (Child(id, new(0, height), back ?? Panel, pad, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            ImGui.BeginGroup();
            content();
            ImGui.EndGroup();
            heights[key] = ImGui.GetItemRectSize().Y + Px(pad) * 2;
        }
    }

    // ---- Text ----

    internal static void Label(string text, Vector4? color = null)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color ?? Text);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    internal static void Wrapped(string text, Vector4? color = null, float width = 0)
    {
        ImGui.PushTextWrapPos(width > 0 ? ImGui.GetCursorPosX() + width : 0);
        Label(text, color);
        ImGui.PopTextWrapPos();
    }

    internal static void Heading(string text, Vector4? color = null)
    {
        using (Art.Title()) Label(Fit(text, ImGui.GetContentRegionAvail().X), color);
    }

    internal static void Glyph(string symbol, Vector4 color)
    {
        using (Art.Symbols()) Label(symbol, color);
    }

    internal static string Fit(string text, float width)
    {
        if (width <= 0) return "";
        if (ImGui.CalcTextSize(text).X <= width) return text;
        int low = 0, high = text.Length;
        while (low < high)
        {
            int mid = (low + high + 1) / 2;
            if (ImGui.CalcTextSize(text[..mid].TrimEnd() + "…").X <= width) low = mid; else high = mid - 1;
        }
        return low == 0 ? "" : text[..low].TrimEnd() + "…";
    }

    static void Put(Vector2 at, string text, Vector4 color, float width) => ImGui.GetWindowDrawList().AddText(at, U(color), Fit(text, width));

    static Vector2 SymbolSize(string symbol) { using (Art.Symbols()) return ImGui.CalcTextSize(symbol); }
    static void PutSymbol(Vector2 center, string symbol, Vector4 color)
    {
        using (Art.Symbols())
        {
            var size = ImGui.CalcTextSize(symbol);
            ImGui.GetWindowDrawList().AddText(new(MathF.Round(center.X - size.X / 2), MathF.Round(center.Y - size.Y / 2)), U(color), symbol);
        }
    }

    internal static void Tip(string text)
    {
        if (text == "" || !ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) return;
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(Px(300));
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    internal static void Gap(float height) => ImGui.Dummy(new(0, Px(height) - ImGui.GetStyle().ItemSpacing.Y));
    internal static void Beside(float space = 8) => ImGui.SameLine(0, Px(space));

    // ---- Pictures ----

    internal static void Icon(uint id, float size, Vector2? at = null, float alpha = 1)
    {
        float side = Px(size);
        var min = at ?? ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        if (id != 0 && Art.Icon(id) is { } texture) draw.AddImageRounded(texture, min, min + new Vector2(side), Vector2.Zero, Vector2.One, U(Vector4.One, alpha), Px(size / 7));
        else draw.AddRectFilled(min, min + new Vector2(side), U(Hover, alpha), Px(size / 7));
        if (at == null) ImGui.Dummy(new(side));
    }

    // Poses share one icon, so their number tells them apart.
    internal static void Number(int index, Vector2 at, float side, bool lit)
    {
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(at, at + new Vector2(side), lit ? U(Mint, .2f) : U(Raised), Px(7));
        if (index == 0) { PutSymbol(at + new Vector2(side / 2), Symbol.Pose, lit ? Mint : Dim); return; }
        using (Art.Title())
        {
            string text = index.ToString();
            var size = ImGui.CalcTextSize(text);
            draw.AddText(new(MathF.Round(at.X + (side - size.X) / 2), MathF.Round(at.Y + (side - size.Y) / 2)), U(lit ? Mint : Dim), text);
        }
    }

    internal static void Pill(string text, Vector4 color)
    {
        var size = ImGui.CalcTextSize(text) + new Vector2(Px(16), Px(4));
        var min = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddRectFilled(min, min + size, U(color, .16f), size.Y / 2);
        ImGui.GetWindowDrawList().AddText(min + new Vector2(Px(8), Px(2)), U(color), text);
        ImGui.Dummy(size);
    }

    // ---- Controls ----

    internal static float ButtonHeight => Px(32);
    internal static float ButtonWidth(string label, string symbol = "")
        => (label == "" ? ButtonHeight : ImGui.CalcTextSize(label).X + Px(28) + (symbol == "" ? 0 : SymbolSize(symbol).X + Px(8)));

    internal static bool Button(string id, string label, string symbol = "", ButtonLook look = ButtonLook.Normal, bool enabled = true, string tip = "", float width = 0)
    {
        var size = new Vector2(width > 0 ? width : ButtonWidth(label, symbol), ButtonHeight);
        ImGui.BeginDisabled(!enabled);
        bool click = ImGui.InvisibleButton("##" + id, size);
        ImGui.EndDisabled();
        bool hover = enabled && ImGui.IsItemHovered(), held = enabled && ImGui.IsItemActive();
        var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var (back, front) = look switch
        {
            ButtonLook.Primary => (hover ? Mix(Mint, Vector4.One, .25f) : Mint, Ink),
            ButtonLook.Danger => (hover ? Red with { W = .3f } : Red with { W = .15f }, Red),
            ButtonLook.Quiet => (hover ? Hover : default, hover ? Text : Dim),
            _ => (hover ? Hover : Raised, Text)
        };
        float alpha = enabled ? held ? .8f : 1 : .4f;
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, max, U(back, alpha), Px(8));
        var mark = symbol == "" ? Vector2.Zero : SymbolSize(symbol);
        float words = label == "" ? 0 : ImGui.CalcTextSize(label).X, gap = symbol == "" || label == "" ? 0 : Px(8);
        float x = min.X + (size.X - mark.X - gap - words) / 2, middle = (min.Y + max.Y) / 2;
        if (symbol != "") PutSymbol(new(x + mark.X / 2, middle), symbol, front with { W = alpha });
        if (label != "") Put(new(MathF.Round(x + mark.X + gap), MathF.Round(middle - Em / 2)), label, front with { W = alpha }, size.X);
        if (hover) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        Tip(tip);
        return click && enabled;
    }

    internal static bool Segments(string id, string[] labels, int current, out int picked, bool[]? enabled = null)
    {
        picked = current;
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        float height = ButtonHeight, x = start.X + Px(3);
        float total = labels.Sum(l => ImGui.CalcTextSize(l).X + Px(26)) + Px(6);
        draw.AddRectFilled(start, start + new Vector2(total, height), U(Raised), Px(9));
        for (int i = 0; i < labels.Length; i++)
        {
            bool can = enabled?[i] ?? true;
            var size = new Vector2(ImGui.CalcTextSize(labels[i]).X + Px(26), height - Px(6));
            ImGui.SetCursorScreenPos(new(x, start.Y + Px(3)));
            ImGui.BeginDisabled(!can);
            if (ImGui.InvisibleButton($"##{id}{i}", size) && can) picked = i;
            ImGui.EndDisabled();
            bool hover = can && ImGui.IsItemHovered();
            if (i == current) draw.AddRectFilled(new(x, start.Y + Px(3)), new Vector2(x, start.Y + Px(3)) + size, U(Mint), Px(7));
            else if (hover) draw.AddRectFilled(new(x, start.Y + Px(3)), new Vector2(x, start.Y + Px(3)) + size, U(Hover), Px(7));
            if (hover) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            Put(new(x + Px(13), start.Y + (height - Em) / 2), labels[i], i == current ? Ink : can ? Text : Faint, size.X);
            x += size.X;
        }
        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(new(total, height));
        return picked != current;
    }

    internal static bool Chip(string id, string label, string symbol, bool on, string tip = "")
    {
        bool click = ImGui.InvisibleButton("##" + id, new(ButtonWidth(label, symbol) - Px(4), Px(28)));
        bool hover = ImGui.IsItemHovered();
        var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, max, on ? U(Mint, .18f) : U(hover ? Hover : Raised), Px(14));
        if (on) draw.AddRect(min, max, U(Mint, .7f), Px(14));
        float middle = (min.Y + max.Y) / 2, x = min.X + Px(12);
        if (symbol != "") { float w = SymbolSize(symbol).X; PutSymbol(new(x + w / 2, middle), symbol, on ? Mint : Dim); x += w + Px(8); }
        Put(new(x, MathF.Round(middle - Em / 2)), label, on ? Mint : Text, max.X);
        if (hover) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        Tip(tip);
        return click;
    }

    internal static bool Toggle(string id, string label, bool on, string tip = "")
    {
        float height = Px(22), track = Px(38);
        bool click = ImGui.InvisibleButton("##" + id, new(track + Px(10) + ImGui.CalcTextSize(label).X, Math.Max(height, Em)));
        var min = ImGui.GetItemRectMin();
        bool hover = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, min + new Vector2(track, height), on ? U(Mint) : U(hover ? Hover : Raised), height / 2);
        draw.AddCircleFilled(min + new Vector2(on ? track - height / 2 : height / 2, height / 2), height / 2 - Px(3), U(on ? Ink : Dim));
        Put(new(min.X + track + Px(10), min.Y + (height - Em) / 2), label, Text, 9999);
        if (hover) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        Tip(tip);
        return click;
    }

    internal static bool Search(string id, string hint, ref string text, float width)
    {
        var at = ImGui.GetCursorScreenPos();
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(Px(32), (ButtonHeight - Em) / 2));
        ImGui.SetNextItemWidth(width);
        bool changed = ImGui.InputTextWithHint("##" + id, hint, ref text, 120);
        ImGui.PopStyleVar();
        PutSymbol(at + new Vector2(Px(17), ButtonHeight / 2), Symbol.Search, Faint);
        return changed;
    }

    internal static float RowHeight => MathF.Round(Em * 2 + Px(16));

    // A line of a list: a picture, two lines of text and something small on the right.
    internal static bool Row(string id, uint icon, string title, string detail, bool selected, bool lit = false, string mark = "", float indent = 0, float right = 0, Action<Vector2, float>? picture = null, string tip = "")
    {
        float height = RowHeight, width = ImGui.GetContentRegionAvail().X, inset = Px(indent);
        var min = ImGui.GetCursorScreenPos() + new Vector2(inset, 0);
        var max = min + new Vector2(width - inset, height);
        ImGui.SetCursorScreenPos(min);
        bool click = ImGui.InvisibleButton("##" + id, new(Math.Max(1, width - inset - right), height));
        bool over = ImGui.IsItemHovered(), hover = over || right > 0 && ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(min, max);
        if (over) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        Tip(tip);
        var draw = ImGui.GetWindowDrawList();
        if (selected) draw.AddRectFilled(min, max, U(Mint, .13f), Px(9));
        else if (hover) draw.AddRectFilled(min, max, U(Hover, .55f), Px(9));
        if (selected) draw.AddRectFilled(min + new Vector2(0, Px(10)), new(min.X + Px(3), max.Y - Px(10)), U(Mint), Px(2));
        float x = min.X + Px(10), side = height - Px(14);
        if (picture != null) { picture(new(x, min.Y + Px(7)), side); x += side + Px(10); }
        else if (icon != 0) { Icon(icon, side / Art.Scale, new(x, min.Y + Px(7)), 1); x += side + Px(10); }
        float room = max.X - right - x - Px(10);
        if (mark != "") { float w = SymbolSize(mark).X; PutSymbol(new(max.X - right - Px(12) - w / 2, (min.Y + max.Y) / 2), mark, lit ? Mint : Faint); room -= w + Px(10); }
        else if (lit) { draw.AddCircleFilled(new(max.X - right - Px(14), (min.Y + max.Y) / 2), Px(4), U(Mint)); room -= Px(18); }
        if (detail == "") Put(new(x, MathF.Round((min.Y + max.Y - Em) / 2)), title, Text, room);
        else
        {
            Put(new(x, min.Y + Px(7)), title, Text, room);
            Put(new(x, max.Y - Px(7) - Em), detail, Dim, room);
        }
        return click;
    }

    internal static void Empty(string symbol, string title, string text)
    {
        var room = ImGui.GetContentRegionAvail();
        ImGui.Dummy(new(0, Math.Max(0, room.Y * .28f)));
        void Center(float width) => ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, (room.X - width) / 2));
        Center(SymbolSize(symbol).X);
        Glyph(symbol, Faint);
        using (Art.Title()) { Center(ImGui.CalcTextSize(title).X); Label(title); }
        float wide = Math.Min(room.X, Math.Min(ImGui.CalcTextSize(text).X + Px(2), Px(380)));
        Center(wide);
        Wrapped(text, Dim, wide);
    }

    // Safe to hand to widgets that read ## as an id.
    internal static string Plain(string text) => text.Replace("##", "＃＃");
    internal static string Seconds(float frames) => $"{frames / FaceTrack.Rate:0.0} s";
}
