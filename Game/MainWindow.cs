using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace IdlePocket;

internal sealed class MainWindow : Window, IArt, IDisposable
{
    readonly IDalamudPluginInterface pi;
    readonly ITextureProvider textures;
    readonly IPluginLog log;
    readonly Pocket pocket;
    readonly IFontHandle title;
    internal readonly MainView View;

    internal MainWindow(IDalamudPluginInterface pi, ITextureProvider textures, IPluginLog log, Pocket pocket)
        : base("Idle Pocket###IdlePocketMain", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        (this.pi, this.textures, this.log, this.pocket) = (pi, textures, log, pocket);
        title = pi.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(t => t.AddDalamudDefaultFont(pi.UiBuilder.FontDefaultSizePx * 1.35f)));
        View = new(pocket);
        Kit.Art = this;
        Size = new(940, 680);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new() { MinimumSize = new(780, 520), MaximumSize = new(float.MaxValue) };
    }

    public void Dispose() => title.Dispose();

    public float Scale => ImGuiHelpers.GlobalScale;
    public ImTextureID? Icon(uint id) => textures.TryGetFromGameIcon(new GameIconLookup(id), out var icon) ? icon.GetWrapOrDefault()?.Handle : null;
    public IDisposable Title() => title.Push();
    public IDisposable Symbols() => pi.UiBuilder.IconFontHandle.Push();

    public override void OnOpen() => pocket.Visible = true;
    public override void OnClose() => pocket.Visible = false;

    public override void PreDraw()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Kit.Back);
    }

    public override void PostDraw()
    {
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();
    }

    public override void Draw()
    {
        try { View.Draw(); }
        catch (Exception e)
        {
            // Closing keeps a broken page from failing again on every frame.
            log.Error(e, "Idle Pocket could not draw its window");
            View.Close();
            View.Page = Page.Now;
            IsOpen = false;
        }
    }
}
