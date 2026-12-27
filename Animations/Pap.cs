using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace IdlePocket;

// An animation file: one Havok motion container plus one timeline per animation.
// Everything that is not deliberately changed is kept byte for byte.
internal sealed class Pap
{
    internal const long MaxSize = 128L * 1024 * 1024;
    internal const string HitReaction = "cbna_add_dmg_f", DefaultIdle = "cbnm_id0";
    internal sealed record Track(byte[] Header, byte[] Data)
    {
        internal string Name => Text(Header, 0);
    }

    internal readonly Track[] Tracks;
    internal readonly byte[] Motion;
    readonly byte[] head;
    Timeline? timeline;

    internal static void Check(bool ok) { if (!ok) throw new InvalidDataException("This animation file has a layout Idle Pocket does not know. Nothing was changed."); }
    internal static int I(byte[] b, int i) => ReadInt32LittleEndian(b.AsSpan(i));
    internal static void Set(byte[] b, int i, int v) => WriteInt32LittleEndian(b.AsSpan(i), v);
    internal static string Text(byte[] b, int pos)
    {
        Check(pos >= 0 && pos < b.Length);
        int end = Array.IndexOf(b, (byte)0, pos);
        Check(end >= pos);
        return Encoding.ASCII.GetString(b, pos, end - pos);
    }

    internal Pap(byte[] raw)
    {
        Check(raw.Length > 66 && raw.AsSpan(0, 4).SequenceEqual("pap "u8) && I(raw, 14) == 26);
        head = raw[..26];
        int count = ReadUInt16LittleEndian(raw.AsSpan(8)), data = I(raw, 18), time = I(raw, 22), end = 26 + 40 * count;
        Check(count is > 0 and <= 8 && data >= end && data - end <= 15 && time > data && time < raw.Length
            && raw.AsSpan(end, data - end).IndexOfAnyExcept((byte)0) < 0);
        Motion = raw[data..time];
        Tracks = new Track[count];
        for (int i = 0; i < count; i++)
        {
            while (time < raw.Length && raw[time] == 0) time++;
            Check(time <= raw.Length - 12 && raw.AsSpan(time, 4).SequenceEqual("TMLB"u8));
            int length = I(raw, time + 4);
            Check(length >= 12 && length <= raw.Length - time);
            var header = raw[(26 + i * 40)..(66 + i * 40)];
            Check(ReadInt16LittleEndian(header.AsSpan(34)) == i);
            Tracks[i] = new(header, raw[time..(time + length)]);
            time += length;
        }
    }

    Pap(byte[] head, Track[] tracks, byte[] motion) => (this.head, Tracks, Motion) = (head, tracks, motion);

    internal static Pap Read(string folder, string file)
    {
        string path = Paths.Safe(folder, file);
        if (new FileInfo(path).Length > MaxSize) throw new IOException("This animation is larger than 128 MB.");
        return new(File.ReadAllBytes(path));
    }

    // The default standing idle carries a hit reaction in front of the pose itself.
    internal int Main => Tracks[0].Name == HitReaction && Tracks.Length > 1 ? 1 : 0;
    internal Timeline Timeline => timeline ??= new(Tracks[Main].Data);

    internal Pap WithTimeline(byte[] data)
    {
        var tracks = Tracks.ToArray();
        tracks[Main] = tracks[Main] with { Data = data };
        return new(head, tracks, Motion);
    }

    internal Pap WithMotion(byte[] motion) => new(head, Tracks, motion);

    internal byte[] Save()
    {
        using var file = new MemoryStream();
        file.Write(head);
        for (int i = 0; i < Tracks.Length; i++)
        {
            var header = Tracks[i].Header.ToArray();
            WriteInt16LittleEndian(header.AsSpan(34), (short)i);
            file.Write(header);
        }
        // Some animation tools insert zero padding before the motion data.
        file.Write(new byte[I(head, 18) - (26 + 40 * ReadUInt16LittleEndian(head.AsSpan(8)))]);
        int data = (int)file.Position;
        file.Write(Motion);
        int time = (int)file.Position;
        foreach (var track in Tracks)
        {
            while ((file.Position - time) % 4 != 0) file.WriteByte(0);
            file.Write(track.Data);
        }
        byte[] result = file.ToArray();
        WriteInt16LittleEndian(result.AsSpan(8), (short)Tracks.Length);
        Set(result, 18, data);
        Set(result, 22, time);
        var check = new Pap(result);
        Check(check.Motion.AsSpan().SequenceEqual(Motion) && check.Tracks.Length == Tracks.Length
            && check.Tracks.Zip(Tracks).All(t => t.First.Name == t.Second.Name && t.First.Data.AsSpan().SequenceEqual(t.Second.Data)));
        return result;
    }

    // Prepares a pose for another slot. The game finds an animation by its name, so that has to match the slot.
    // The default standing idle also needs the game's own hit reaction in front of it.
    internal Pap Rename(string name, Pap? standing)
    {
        var track = Tracks[Main];
        var header = track.Header.ToArray();
        Check(name.Length < 32);
        Array.Clear(header, 0, 32);
        Encoding.ASCII.GetBytes(name).CopyTo(header, 0);
        var tracks = Tracks.ToList();
        tracks[Main] = new(header, Timeline.Rename(track.Data, track.Name, name));
        bool has = Main == 1, wants = name == DefaultIdle;
        byte[] motion = Motion;
        if (has != wants)
        {
            var source = new Motion(Motion);
            var parts = source.Parts.ToList();
            Check(parts.Count == tracks.Count);
            if (has) { tracks.RemoveAt(0); parts.RemoveAt(0); }
            else
            {
                Check(standing is { Main: 1 });
                tracks.Insert(0, standing!.Tracks[0]);
                parts.Insert(0, new Motion(standing.Motion).Parts[0]);
            }
            motion = source.Pack(parts);
        }
        var result = new Pap(head, tracks.ToArray(), motion);
        Check(result.Tracks[result.Main].Name == name && result.Main == (wants ? 1 : 0));
        return result;
    }

    // How long the animation runs and which faces it was made with.
    // The motion's own length is the loop when the timeline is set to run forever.
    internal Timing? Timing(string intro = "")
    {
        int motion = 0;
        try { motion = (int)Math.Round(new Motion(Motion).Parts[Main].Duration * FaceTrack.Rate); }
        catch (Exception e) when (IsDamage(e)) { }
        int frames = !Timeline.Endless && Timeline.Body >= FaceTrack.MinLength ? Timeline.Body
            : motion >= FaceTrack.MinLength ? motion : Timeline.Length;
        return frames is < FaceTrack.MinLength or > FaceTrack.MaxLength ? null
            : new(frames, Timeline.Endless, FaceTrack.FromCues(Timeline.Cues, frames, intro));
    }

    // Everything a broken or unusual file can throw while it is being read.
    internal static bool IsDamage(Exception e)
        => e is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or OverflowException or KeyNotFoundException;
}

internal sealed record Timing(int Frames, bool Endless, FaceTrack Original);
