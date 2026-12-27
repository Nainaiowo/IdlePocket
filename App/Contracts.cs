namespace IdlePocket;

internal sealed record Player(ulong Id, int Race);

// What the rest of the plugin needs from the running game.
internal interface IGame
{
    // Null while there is no character to work with. Problem says why.
    Player? Who(out string problem);
    // The body animation playing now, and how far it is.
    int Playing { get; }
    float PlayTime { get; }
    double Now { get; }
    Kind? Posture { get; }
    int Pose(Kind kind);
    Slot[] Slots(int race);
    byte[]? File(string path);
    bool Unlocked(uint emote);
    void Run(string command);
    void Report(Exception e, string what);
    void Note(string text);
    void OpenFolder(string folder);
}

// A mod's settings in one collection.
internal sealed record ModState(bool Enabled, int Priority, Dictionary<string, List<string>> Options);

// What the rest of the plugin needs from Penumbra.
internal interface IPenumbra
{
    event Action? Changed;
    // Null when Penumbra is ready.
    string? Problem { get; }
    string Root { get; }
    Dictionary<string, string> Mods();
    (Guid Id, string Name) Collection();
    Dictionary<Guid, string> Collections();
    Task<string[]> Resolve(string[] routes);
    // Null when the collection has no settings for the mod.
    ModState? State(Guid collection, string mod, bool inherited = true);
    // The groups Penumbra knows for a mod, with their options.
    Dictionary<string, string[]> Groups(string mod);
    void Enable(Guid collection, string mod, bool on);
    void Rank(Guid collection, string mod, int priority);
    void Choose(Guid collection, string mod, string group, IReadOnlyList<string> options);
    // Gives a collection settings of its own for a mod, or takes them away.
    void Own(Guid collection, string mod, bool on);
    // Copies a mod's settings to another folder name. Penumbra also remembers settings for folders that do not exist,
    // and copying from a name it knows nothing about removes them.
    void Copy(Guid collection, string from, string to);
    void Reload(string mod);
    // Registers a new mod folder and files it under a folder of the mod list if it can.
    void Add(string mod, string place);
    void Try(Guid collection, Dictionary<string, string> files);
    void StopTrying(Guid collection);
    void Redraw();
    void Show(string mod);
}
