using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace IdlePocket;

internal enum Page { Now, Poses, Dances, Looks, History, Settings }

// The window: navigation on the left, one page on the right, and messages that stay visible everywhere.
internal sealed partial class MainView(Pocket pocket)
{
    internal Page Page;
    EditorView? editor;
    Action? leaving;

    internal void Draw()
    {
        using var style = Kit.Style();
        var room = ImGui.GetContentRegionAvail();
        float rail = Kit.Px(158);
        using (Kit.Child("rail", new(rail, room.Y), Kit.Rail, 10, ImGuiWindowFlags.NoScrollbar)) Navigation();
        ImGui.SameLine(0, 0);
        using (Kit.Child("page", new(room.X - rail, room.Y), default, 14, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            Banners();
            if (!pocket.Ready) { Kit.Empty(Symbol.Heart, "Almost there", pocket.Problem); return; }
            // A look for the game's own animation opens once its copy is ready.
            if (pocket.EditNext is { } next && pocket.Live.GetValueOrDefault(next)?.Variant is { IsGame: false } own && pocket.About(own) is { Book: { } book, Loading: false })
            {
                pocket.EditNext = null;
                Edit(book, own, null);
            }
            if (editor != null) { editor.Draw(); return; }
            switch (Page)
            {
                case Page.Now: NowPage(); break;
                case Page.Poses: PosesPage(); break;
                case Page.Dances: DancesPage(); break;
                case Page.Looks: LooksPage(); break;
                case Page.History: HistoryPage(); break;
                case Page.Settings: SettingsPage(); break;
            }
        }
    }

    internal void Edit(LookBook book, Variant variant, string? key, bool bones = false)
    {
        leaving = null;
        editor = new(pocket, new(book, variant, key), () => { editor = null; leaving = null; });
        if (bones) editor.Look.Mend();
    }
    internal EditorView? Editing => editor;
    internal void Close() => editor = null;
    internal void OpenPicker() => picking = true;

    // Unsaved work is never thrown away without asking.
    void Leave(Action then)
    {
        if (editor is not { Look.Changed: true }) { editor = null; then(); }
        else leaving = () => { editor = null; then(); };
    }

    void Navigation()
    {
        Kit.Gap(2);
        using (Kit.Art.Title()) Kit.Label("Idle Pocket", Kit.Mint);
        Kit.Gap(6);
        void Item(Page page, string symbol, string label)
        {
            bool on = Page == page && editor == null;
            float width = ImGui.GetContentRegionAvail().X, height = Kit.Px(38);
            bool click = ImGui.InvisibleButton("##nav" + label, new(width, height));
            var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            bool hover = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            if (on || hover) draw.AddRectFilled(min, max, on ? Kit.U(Kit.Mint, .15f) : Kit.U(Kit.Hover, .5f), Kit.Px(9));
            var color = on ? Kit.Mint : hover ? Kit.Text : Kit.Dim;
            using (Kit.Art.Symbols())
            {
                var size = ImGui.CalcTextSize(symbol);
                draw.AddText(new(MathF.Round(min.X + Kit.Px(20) - size.X / 2), MathF.Round((min.Y + max.Y - size.Y) / 2)), Kit.U(color), symbol);
            }
            draw.AddText(new(min.X + Kit.Px(40), MathF.Round((min.Y + max.Y - Kit.Em) / 2)), Kit.U(color), label);
            if (hover) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (click) Leave(() => Page = page);
        }
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, Kit.Px(4)));
        Item(Page.Now, Symbol.Heart, "Now");
        Item(Page.Poses, Symbol.Pose, "Poses");
        Item(Page.Dances, Symbol.Music, "Dances");
        Item(Page.Looks, Symbol.Smile, "Looks");
        Item(Page.History, Symbol.History, "History");
        float foot = Kit.Px(38) + Kit.Em * 2 + Kit.Px(22);
        ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), ImGui.GetWindowHeight() - foot - Kit.Px(8)));
        Item(Page.Settings, Symbol.Cog, "Settings");
        ImGui.PopStyleVar();
        if (pocket.Player is { } who)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Kit.Px(10));
            Kit.Label(Slots.Race(who.Race).Split(' ')[0], Kit.Faint);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Kit.Px(10));
            Kit.Label(Kit.Fit(pocket.Collection, ImGui.GetContentRegionAvail().X - Kit.Px(4)), Kit.Faint);
            Kit.Tip("The Penumbra collection your character uses. Changes apply to everyone in it.");
        }
    }

    // One line above the page for whatever needs attention.
    void Banners()
    {
        void Bar(string id, Vector4 color, string symbol, string text, params (string Label, string Symbol, Action Do)[] actions)
        {
            float buttons = actions.Sum(a => Kit.ButtonWidth(a.Label, a.Symbol) + Kit.Px(6)), width = ImGui.GetContentRegionAvail().X, textWidth = width - buttons - Kit.Px(52);
            float lines = ImGui.CalcTextSize(text, false, textWidth).Y, height = Math.Max(Kit.Px(44), lines + Kit.Px(20));
            var min = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddRectFilled(min, min + new Vector2(width, height), Kit.U(color, .13f), Kit.Px(10));
            ImGui.GetWindowDrawList().AddRectFilled(min, min + new Vector2(Kit.Px(4), height), Kit.U(color), Kit.Px(2));
            ImGui.SetCursorScreenPos(min + new Vector2(Kit.Px(16), (height - Kit.Em) / 2));
            Kit.Glyph(symbol, color);
            ImGui.SetCursorScreenPos(min + new Vector2(Kit.Px(42), (height - lines) / 2));
            Kit.Wrapped(text, null, textWidth);
            float x = min.X + width - buttons;
            foreach (var (label, mark, action) in actions)
            {
                ImGui.SetCursorScreenPos(new(x, min.Y + (height - Kit.ButtonHeight) / 2));
                if (Kit.Button(id + label + mark, label, mark, label == "" ? ButtonLook.Quiet : ButtonLook.Normal)) action();
                x += Kit.ButtonWidth(label, mark) + Kit.Px(6);
            }
            ImGui.SetCursorScreenPos(min);
            ImGui.Dummy(new(width, height));
        }
        if (leaving is { } go && editor != null)
            Bar("leave", Kit.Amber, Symbol.Warning, "This look is not saved yet.", ("Discard it", "", () => { leaving = null; go(); }), ("Keep editing", "", () => leaving = null));
        if (pocket.Trial is { } trial)
        {
            string text = trial.Draft ? $"Playing \"{trial.Title}\". It is not saved yet." : $"Quick look at {trial.Title}. It is not turned on.";
            if (trial is { Draft: false, Variant: { } v })
                Bar("trial", Kit.Pink, Symbol.Eye, text, (trial.Put ? "Use it here" : "Turn on", Symbol.Check, () => { if (trial.Put) pocket.Put(trial.Slot, v); else pocket.TurnOn(v); picking = false; }), ("Stop", Symbol.Stop, pocket.StopTrying));
            else Bar("trial", Kit.Pink, Symbol.Eye, text, ("Stop", Symbol.Stop, pocket.StopTrying));
        }
        if (pocket.Working is { } working) Bar("work", Kit.Mint, Symbol.Magic, working);
        else if (pocket.Notice is { } n)
        {
            var (color, symbol) = n.Tone switch { Tone.Good => (Kit.Mint, Symbol.Check), Tone.Info => (Kit.Amber, Symbol.Info), _ => (Kit.Red, Symbol.Warning) };
            (string, string, Action) close = ("", Symbol.Close, pocket.Dismiss);
            if (n.Undo is { } undo && editor == null) Bar("notice", color, symbol, n.Text, ("Undo", Symbol.Undo, () => pocket.Undo(undo)), close);
            else Bar("notice", color, symbol, n.Text, close);
        }
    }
}
