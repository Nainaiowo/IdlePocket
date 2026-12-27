namespace IdlePocket;

// A facial expression the game can hold, named by its animation key.
internal sealed record Face(string Key, string Name, uint Icon);

internal static class Faces
{
    internal static readonly Face[] All =
    [
        new("smile", "Smile", 246102), new("smile_st", "Grin", 246103), new("grin", "Big Grin", 246125),
        new("happysmile", "Content", 246133), new("satisfied", "Beam", 246124), new("smile_wk", "Simper", 246123),
        new("laugh_st", "Laugh", 246221), new("wink_l", "Wink (Left)", 246130), new("wink", "Wink (Right)", 246118),
        new("kiss", "Pucker Up", 246120), new("bossy", "Smirk", 246104), new("comeon", "Taunt", 246105),
        new("base", "Straight Face", 246101), new("bow", "Shut Eyes", 246106), new("meditate", "Reflect", 246126),
        new("f_umm", "Ponder", 246129), new("salute", "Concentrate", 246121), new("bizsmile", "Fake Smile", 246132),
        new("wrysmile_cl", "Scoff", 246128), new("doubtful", "Furrow", 246127), new("f_puzzled", "Confused", 246122),
        new("what", "Alert", 246112), new("freeze", "Amazed", 246109), new("surprised", "Surprised", 246201),
        new("stunned", "Stunned", 246236), new("worry", "Worried", 246113), new("distress", "Distressed", 246226),
        new("f_sorry", "Sorry", 246240), new("cry", "Sad", 246107), new("fear", "Scared", 246108),
        new("ouch_st", "Ouch", 246110), new("clench", "Endure", 246131), new("spewing", "Annoyed", 246111),
        new("bad", "Sneer", 246119), new("angry_st", "Angry", 246203)
    ];

    static readonly Dictionary<string, Face> byKey = All.ToDictionary(f => f.Key);
    static readonly Dictionary<string, Face> byName = All.ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);

    internal static Face? Find(string key) => byKey.GetValueOrDefault(key);
    internal static Face? Named(string name) => byName.GetValueOrDefault(name);
    // Mods and the game's own dances can use faces outside this list.
    internal static string Label(string key) => key == "" ? "No face" : Find(key)?.Name ?? key.Replace('_', ' ');
}
