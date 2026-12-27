using Dalamud.Plugin;
using Dalamud.Plugin.Ipc.Exceptions;

namespace IdlePocket;

// Talks to Penumbra 5.19 and newer.
internal sealed class PenumbraBridge : IPenumbra, IDisposable
{
    const string Tag = "IdlePocket.Preview";
    const int Front = 1_000_000, ModsTab = 1;
    readonly IDalamudPluginInterface pi;
    readonly List<Action> unsubscribe = [];
    public event Action? Changed;

    internal PenumbraBridge(IDalamudPluginInterface pi)
    {
        this.pi = pi;
        void On0(string name) { var s = pi.GetIpcSubscriber<object?>(name); Action a = Raise; s.Subscribe(a); unsubscribe.Add(() => s.Unsubscribe(a)); }
        void On1<T>(string name) { var s = pi.GetIpcSubscriber<T, object?>(name); Action<T> a = _ => Raise(); s.Subscribe(a); unsubscribe.Add(() => s.Unsubscribe(a)); }
        On0("Penumbra.Initialized");
        On0("Penumbra.Disposed");
        On1<bool>("Penumbra.EnabledChange");
        On1<string>("Penumbra.ModAdded");
        On1<string>("Penumbra.ModDeleted");
        var directory = pi.GetIpcSubscriber<string, bool, object?>("Penumbra.ModDirectoryChanged");
        Action<string, bool> moved = (_, _) => Raise();
        directory.Subscribe(moved);
        unsubscribe.Add(() => directory.Unsubscribe(moved));
        var settings = pi.GetIpcSubscriber<int, Guid, string, bool, object?>("Penumbra.ModSettingChanged.V5");
        Action<int, Guid, string, bool> changed = (_, _, _, _) => Raise();
        settings.Subscribe(changed);
        unsubscribe.Add(() => settings.Unsubscribe(changed));
    }

    void Raise() => Changed?.Invoke();
    public void Dispose() { foreach (var end in unsubscribe) end(); }

    static void Check(int code, string what)
    {
        if (code is 0 or 1) return;
        throw new IOException(code switch
        {
            3 => "Penumbra does not know this mod. Press Rediscover Mods in Penumbra and try again.",
            4 or 5 => "This mod's options have changed. Try again.",
            _ => $"Penumbra could not {what} (code {code})."
        });
    }

    public string? Problem
    {
        get
        {
            try
            {
                if (pi.GetIpcSubscriber<(int, int)>("Penumbra.ApiVersion.V5").InvokeFunc() is not (5, >= 19)) return "Update Penumbra first. Idle Pocket needs a newer version.";
                return pi.GetIpcSubscriber<bool>("Penumbra.GetEnabledState").InvokeFunc() ? null : "Your mods are switched off in Penumbra. Turn them on to go ahead.";
            }
            catch (IpcError) { return "Idle Pocket needs Penumbra. Turn it on to go ahead."; }
        }
    }

    public string Root => pi.GetIpcSubscriber<string>("Penumbra.GetModDirectory").InvokeFunc();
    public Dictionary<string, string> Mods() => pi.GetIpcSubscriber<Dictionary<string, string>>("Penumbra.GetModList").InvokeFunc();
    public Dictionary<Guid, string> Collections() => pi.GetIpcSubscriber<Dictionary<Guid, string>>("Penumbra.GetCollections.V5").InvokeFunc();

    public (Guid Id, string Name) Collection()
    {
        var (valid, _, current) = pi.GetIpcSubscriber<int, (bool, bool, (Guid, string))>("Penumbra.GetCollectionForObject.V5").InvokeFunc(0);
        if (!valid || current.Item1 == Guid.Empty) throw new IOException("Your character has no collection in Penumbra. Choose one there first.");
        return current;
    }

    public async Task<string[]> Resolve(string[] routes)
        => (await pi.GetIpcSubscriber<string[], string[], Task<(string[], string[][])>>("Penumbra.ResolvePlayerPathsAsync").InvokeFunc(routes, [])).Item1;

    public ModState? State(Guid collection, string mod, bool inherited = true)
    {
        var (code, state) = pi.GetIpcSubscriber<Guid, string, string, bool, (int, (bool, int, Dictionary<string, List<string>>, bool)?)>("Penumbra.GetCurrentModSettings.V5").InvokeFunc(collection, mod, "", !inherited);
        return code is 0 or 1 && state is { } s ? new(s.Item1, s.Item2, s.Item3) : null;
    }

    public Dictionary<string, string[]> Groups(string mod)
        => pi.GetIpcSubscriber<string, string, IReadOnlyDictionary<string, (string[], int)>?>("Penumbra.GetAvailableModSettings.V5").InvokeFunc(mod, "")?.ToDictionary(g => g.Key, g => g.Value.Item1) ?? [];

    public void Enable(Guid collection, string mod, bool on)
        => Check(pi.GetIpcSubscriber<Guid, string, string, bool, int>("Penumbra.TrySetMod.V5").InvokeFunc(collection, mod, "", on), on ? "turn the mod on" : "turn the mod off");
    public void Rank(Guid collection, string mod, int priority)
        => Check(pi.GetIpcSubscriber<Guid, string, string, int, int>("Penumbra.TrySetModPriority.V5").InvokeFunc(collection, mod, "", priority), "change the priority");
    public void Choose(Guid collection, string mod, string group, IReadOnlyList<string> options)
        => Check(pi.GetIpcSubscriber<Guid, string, string, string, IReadOnlyList<string>, int>("Penumbra.TrySetModSettings.V5").InvokeFunc(collection, mod, "", group, options), "change the option");
    public void Own(Guid collection, string mod, bool on)
        => Check(pi.GetIpcSubscriber<Guid, string, string, bool, int>("Penumbra.TryInheritMod.V5").InvokeFunc(collection, mod, "", !on), "change the mod's settings");
    public void Copy(Guid collection, string from, string to)
        => Check(pi.GetIpcSubscriber<Guid?, string, string, int>("Penumbra.CopyModSettings.V5").InvokeFunc(collection, from, to), "copy the mod's settings");
    public void Reload(string mod) => Check(pi.GetIpcSubscriber<string, string, int>("Penumbra.ReloadMod.V5").InvokeFunc(mod, ""), "read the mod again");

    public void Add(string mod, string place)
    {
        Check(pi.GetIpcSubscriber<string, int>("Penumbra.AddMod.V5").InvokeFunc(mod), "add the mod");
        // It works just as well from the wrong folder of the list, so that is no reason to give up on it.
        pi.GetIpcSubscriber<string, string, string, int>("Penumbra.SetModPath.V5").InvokeFunc(mod, "", place);
    }

    public void Try(Guid collection, Dictionary<string, string> files)
        => Check(pi.GetIpcSubscriber<string, Guid, Dictionary<string, string>, string, int, int>("Penumbra.AddTemporaryMod.V5").InvokeFunc(Tag, collection, files, "", Front), "show the preview");
    public void StopTrying(Guid collection)
        => Check(pi.GetIpcSubscriber<string, Guid, int, int>("Penumbra.RemoveTemporaryMod.V5").InvokeFunc(Tag, collection, Front), "end the preview");
    public void Redraw() => pi.GetIpcSubscriber<int, int, object?>("Penumbra.RedrawObject.V5").InvokeAction(0, 0);
    public void Show(string mod) => Check(pi.GetIpcSubscriber<int, string, string, int>("Penumbra.OpenMainWindow.V5").InvokeFunc(ModsTab, mod, ""), "open the mod");
}
