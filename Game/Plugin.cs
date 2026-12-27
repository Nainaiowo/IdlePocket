using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace IdlePocket;

public sealed class Plugin : IDalamudPlugin
{
    const string Command = "/idlepocket", Short = "/ip";
    readonly IDalamudPluginInterface pi;
    readonly ICommandManager commands;
    readonly IFramework framework;
    readonly IPluginLog log;
    readonly WindowSystem windows = new("IdlePocket");
    readonly PenumbraBridge penumbra;
    readonly Pocket pocket;
    readonly MainWindow window;
    readonly bool shortcut;
    string lastError = "";

    public Plugin(IDalamudPluginInterface pi, IObjectTable objects, ICommandManager commands, IPlayerState player, IPluginLog log, IDataManager data, IFramework framework, ITextureProvider textures)
    {
        (this.pi, this.commands, this.framework, this.log) = (pi, commands, framework, log);
        penumbra = new(pi);
        pocket = new(new GameBridge(objects, player, data, log), penumbra, Settings.Load(Path.Combine(pi.GetPluginConfigDirectory(), "settings.json")));
        window = new(pi, textures, log, pocket);
        windows.AddWindow(window);
        commands.AddHandler(Command, new CommandInfo((_, _) => window.Toggle()) { HelpMessage = "Change your poses and dances and give them faces." });
        shortcut = commands.AddHandler(Short, new CommandInfo((_, _) => window.Toggle()) { HelpMessage = "Open Idle Pocket." });
        if (!shortcut) log.Warning("Another plugin uses /ip. Open Idle Pocket with /idlepocket.");
        pi.UiBuilder.Draw += windows.Draw;
        pi.UiBuilder.OpenMainUi += Open;
        pi.UiBuilder.OpenConfigUi += OpenSettings;
        framework.Update += Update;
        log.Information("Idle Pocket {Version} loaded.", typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "");
    }

    void Open() => window.IsOpen = true;
    void OpenSettings() { window.View.Page = Page.Settings; Open(); }

    void Update(IFramework _)
    {
        try { pocket.Tick(); }
        catch (Exception e) when (e.Message != lastError)
        {
            lastError = e.Message;
            log.Error(e, "Idle Pocket could not update");
        }
        catch (Exception) { }
    }

    public void Dispose()
    {
        framework.Update -= Update;
        pi.UiBuilder.Draw -= windows.Draw;
        pi.UiBuilder.OpenMainUi -= Open;
        pi.UiBuilder.OpenConfigUi -= OpenSettings;
        commands.RemoveHandler(Command);
        if (shortcut) commands.RemoveHandler(Short);
        windows.RemoveAllWindows();
        window.Dispose();
        pocket.Dispose();
        penumbra.Dispose();
    }
}
