using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using Lumina.Excel.Sheets;

namespace IdlePocket;

// Reads the player's character and types commands for them. Only used on the main thread, except for game files.
internal sealed unsafe class GameBridge(IObjectTable objects, IPlayerState player, IDataManager data, IPluginLog log) : IGame
{
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();

    Character* Me => objects.LocalPlayer is { Address: not 0 } me ? (Character*)me.Address : null;

    public Player? Who(out string problem)
    {
        problem = "Log in with your character first.";
        if (!player.IsLoaded || player.ContentId == 0 || Me == null) return null;
        problem = "Waiting for your character to appear.";
        var body = Me->GameObject.DrawObject;
        if (body == null || body->GetObjectType() != ObjectType.CharacterBase || ((CharacterBase*)body)->GetModelType() != CharacterBase.ModelType.Human) return null;
        int race = ((Human*)body)->RaceSexId;
        if (race is < 101 or > 1801 || race % 100 != 1) { problem = "Idle Pocket does not know this kind of character."; return null; }
        problem = "";
        return new(player.ContentId, race);
    }

    public int Playing => Me == null ? 0 : Me->Timeline.TimelineSequencer.TimelineIds[0];

    public float PlayTime
    {
        get
        {
            var timeline = Me == null ? null : Me->Timeline.TimelineSequencer.GetSchedulerTimeline(0);
            return timeline == null ? 0 : timeline->CurrentTimestamp;
        }
    }

    public double Now => clock.Elapsed.TotalSeconds;

    public Kind? Posture => Me == null ? null : Me->EmoteController.GetPosture() switch
    {
        EmoteController.Posture.Normal => Kind.Standing,
        EmoteController.Posture.SittingInChair => Kind.Chair,
        EmoteController.Posture.SittingOnGround => Kind.Ground,
        EmoteController.Posture.Dozing => Kind.Sleep,
        _ => null
    };

    public int Pose(Kind kind)
    {
        var state = PlayerState.Instance();
        return state == null ? 0 : state->CurrentPose(kind switch
        {
            Kind.Chair => EmoteController.PoseType.Sit,
            Kind.Ground => EmoteController.PoseType.GroundSit,
            Kind.Sleep => EmoteController.PoseType.Doze,
            _ => EmoteController.PoseType.Idle
        });
    }

    public Slot[] Slots(int race) => IdlePocket.Slots.All(race, data.GetExcelSheet<Emote>(), data.GetExcelSheet<ActionTimeline>(), data.FileExists);
    public byte[]? File(string path) => data.FileExists(path) ? data.GetFile(path)?.Data : null;

    public bool Unlocked(uint emote)
    {
        var state = UIState.Instance();
        return state == null || emote > ushort.MaxValue || state->IsEmoteUnlocked((ushort)emote);
    }

    public void Run(string command)
    {
        if (!command.StartsWith('/')) throw new InvalidOperationException("Not a command: " + command);
        var ui = UIModule.Instance();
        var shell = ui == null ? null : ui->GetRaptureShellModule();
        if (shell == null) throw new InvalidOperationException("The game is not ready yet.");
        var text = Utf8String.FromString(command);
        try { shell->ExecuteCommandInner(text, ui); }
        finally { text->Dtor(true); }
    }

    public void Report(Exception e, string what) => log.Warning(e, "{What}", what);
    public void Note(string text) => log.Information("{Text}", text);
    public void OpenFolder(string folder)
    {
        using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
    }
}
