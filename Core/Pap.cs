using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;
namespace IdlePocket;

internal sealed partial class Pap
{
    internal static readonly Dictionary<string, string> Faces = new()
    {
        [""] = "Keep original",
        ["base"] = "Straight Face",
        ["smile"] = "Smile",
        ["smile_st"] = "Grin",
        ["bossy"] = "Smirk",
        ["comeon"] = "Taunt",
        ["bow"] = "Shut Eyes",
        ["cry"] = "Sad",
        ["fear"] = "Scared",
        ["freeze"] = "Amazed",
        ["ouch_st"] = "Ouch",
        ["spewing"] = "Annoyed",
        ["what"] = "Alert",
        ["worry"] = "Worried",
        ["grin"] = "Big Grin",
        ["meditate"] = "Reflect",
        ["doubtful"] = "Furrow",
        ["wrysmile_cl"] = "Scoff",
        ["wink"] = "Wink (Right)",
        ["bad"] = "Sneer",
        ["kiss"] = "Pucker Up",
        ["salute"] = "Concentrate",
        ["f_puzzled"] = "Confused",
        ["smile_wk"] = "Simper",
        ["satisfied"] = "Beam",
        ["f_umm"] = "Ponder",
        ["wink_l"] = "Wink (Left)",
        ["clench"] = "Endure",
        ["bizsmile"] = "Fake Smile",
        ["happysmile"] = "Content",

    };
    internal static string Name(int slot, bool entry) => slot == 0 ? "cbnm_id0" : $"cbem_pose{slot:00}_" + (entry ? "1" : "2lp");
    internal static string Route(int race, int slot, bool entry) => $"chara/human/c{race:0000}/animation/a0001/bt_common/" + (slot == 0 ? "resident/idle.pap" : $"emote/pose{slot:00}_" + (entry ? "start.pap" : "loop.pap"));
    static void Check(bool ok) { if (!ok) throw new InvalidDataException("Unexpected PAP or timeline structure. No mod files changed."); }
    static int I(byte[] b, int i) => ReadInt32LittleEndian(b.AsSpan(i));
    static void Set(byte[] b, int i, int v) => WriteInt32LittleEndian(b.AsSpan(i), v);
    static string Text(byte[] b, int pos)
    {
        int end = Array.IndexOf(b, (byte)0, pos); Check(end >= pos); return Encoding.ASCII.GetString(b, pos, end - pos);
    }
    internal sealed record Track(byte[] Header, byte[] Timeline)
    {
        public string Id => Text(Header, 0);
    }
    internal readonly List<Track> Tracks = [];
    internal readonly byte[] Hkx;
    readonly byte[] head;
    internal Pap(byte[] raw)
    {
        Check(raw.AsSpan(0, 4).SequenceEqual("pap "u8) && I(raw, 14) == 26);
        head = raw[..26]; int n = ReadUInt16LittleEndian(raw.AsSpan(8));
        int data = I(raw, 18), time = I(raw, 22);
        int end = 26 + 40 * n;
        Check(n is > 0 and <= 8 && data >= end && data - end <= 15 && time > data && time < raw.Length
            && raw.AsSpan(end, data - end).IndexOfAnyExcept((byte)0) < 0);
        Hkx = raw[data..time];
        for (int i = 0; i < n; i++)
        {
            while (time < raw.Length && raw[time] == 0) time++;
            Check(raw.AsSpan(time, 4).SequenceEqual("TMLB"u8));
            int len = I(raw, time + 4); Check(len >= 12 && len <= raw.Length - time);
            var h = raw[(26 + i * 40)..(66 + i * 40)]; Check(ReadInt16LittleEndian(h.AsSpan(34)) == i);
            Tracks.Add(new(h, raw[time..(time + len)])); time += len;
        }
    }
    internal static IEnumerable<(string code, int pos)> Entries(byte[] b)
    {
        int k = 12; for (int i = 0; i < I(b, 8); i++)
        {
            int n = I(b, k + 4); Check(n >= 8 && n <= b.Length - k);
            yield return (Encoding.ASCII.GetString(b, k, 4), k); k += n;
        }
    }
    internal static string Link(byte[] b, int start, int field) => Text(b, start + 8 + I(b, start + field));
    static byte[] Timeline(byte[] b, string from, string name, string face)
    {
        var chunks = Entries(b).ToList();
        var motion = chunks.Where(t => t.code == "C009").ToList();
        Check(motion.Count >= 1);
        if (face == "")
        {
            if (name == from && motion.Any(t => Link(b, t.pos, 20) == name)) return b;
            var dst = b.Concat(Encoding.ASCII.GetBytes(name + "\0")).ToArray();
            int fixedIds = 0;
            foreach (var (_, k) in motion)
            {
                if (motion.Count == 1 || Link(b, k, 20) == from) { Set(dst, k + 20, b.Length - k - 8); fixedIds++; }
            }
            Check(fixedIds > 0); Set(dst, 4, dst.Length); return dst;
        }
        // A single native expression track wins over all source face cues.
        if (motion.Count > 1) motion = motion.Where(x => Link(b, x.pos, 20) == from).ToList();
        Check(Faces.ContainsKey(face) && motion.Count >= 1);
        var duration = I(b, motion[0].pos + 12);
        int header = chunks.First(t => t.code == "TMDH").pos;
        using var ms = new MemoryStream(); using var w = new BinaryWriter(ms);
        void Chunk(string id, params int[] fields)
        {
            w.Write(Encoding.ASCII.GetBytes(id)); w.Write(8 + 4 * fields.Length); foreach (int v in fields) w.Write(v);
        }
        Chunk("TMLB", 8);
        Chunk("TMDH", 1, I(b, header + 12));
        Chunk("TMPP", 206 - 36);
        Chunk("TMAL", 196 - 48, 1);
        Chunk("TMAC", 2, 0, 0, 198 - 64, 2);
        Chunk("TMTR", 3, 202 - 92, 1, 0);
        Chunk("TMTR", 4, 204 - 116, 1, 0);
        Chunk("C009", 5, duration, I(b, motion[0].pos + 16), 207 + face.Length - 140);
        Chunk("C010", 6, -1, 0, 1, 0, 0x3f800000, 208 + face.Length + name.Length - 164, 0);
        for (short j = 2; j <= 6; j++) w.Write(j);
        Check(ms.Position == 206);
        w.Write(Encoding.ASCII.GetBytes(face + "\0" + name + "\0cfxf_" + face + "\0"));
        var t = ms.ToArray(); Set(t, 4, t.Length);
        Check(Link(t, 28, 8) == face && Link(t, 132, 20) == name && Link(t, 156, 32) == "cfxf_" + face);
        return t;
    }
    static byte[] Encode(byte[] template, List<Track> ts, byte[] hk)
    {
        using var ms = new MemoryStream(); ms.Write(template);
        for (int i = 0; i < ts.Count; i++)
        {
            var h = ts[i].Header.ToArray(); WriteInt16LittleEndian(h.AsSpan(34), (short)i); ms.Write(h);
        }
        // Some animation tools insert zero padding before the motion data.
        int padding = I(template, 18) - (26 + 40 * ReadUInt16LittleEndian(template.AsSpan(8)));
        if (padding > 0) ms.Write(new byte[padding]);
        int data = (int)ms.Position; ms.Write(hk);
        int tl = (int)ms.Position;
        foreach (var t in ts)
        {
            while ((ms.Position - tl) % 4 != 0) ms.WriteByte(0);
            ms.Write(t.Timeline);
        }
        byte[] result = ms.ToArray(); WriteInt16LittleEndian(result.AsSpan(8), (short)ts.Count);
        Set(result, 18, data); Set(result, 22, tl); return result;
    }
    int IdleIndex => Tracks[0].Id == "cbna_add_dmg_f" ? 1 : 0;
    internal string OriginalExpression()
    {
        var t = Tracks[IdleIndex].Timeline;
        var cues = Entries(t).Where(e => e.code == "C010").Select(e => Link(t, e.pos, 32)).Distinct().ToArray();
        if (cues.Length == 0) return "No face cue";
        return cues.Length == 1 && cues[0].StartsWith("cfxf_") && Faces.TryGetValue(cues[0][5..], out var label)
            ? label : "Custom face";
    }
    internal byte[] WithExpression(string face)
    {
        int i = IdleIndex;
        Check(Tracks.Count > i && face.Length > 0 && Faces.ContainsKey(face));
        var t = Tracks[i];
        var ts = Tracks.ToList();
        // Leave identifiers and the resident hit reaction as authored, including modded entries.
        var motion = Entries(t.Timeline).Where(e => e.code == "C009").ToArray();
        var name = motion.Length == 1 ? Link(t.Timeline, motion[0].pos, 20) : t.Id;
        ts[i] = t with { Timeline = Timeline(t.Timeline, name, name, face) };
        var encoded = Encode(head, ts, Hkx);
        var check = new Pap(encoded);
        Check(check.Tracks.Count == ts.Count && check.Hkx.AsSpan().SequenceEqual(Hkx)
            && check.OriginalExpression() == Faces[face]);
        for (int j = 0; j < ts.Count; j++)
            Check(check.Tracks[j].Header.AsSpan().SequenceEqual(Tracks[j].Header)
                && (i == j || check.Tracks[j].Timeline.AsSpan().SequenceEqual(Tracks[j].Timeline)));
        return encoded;
    }
    internal byte[] MoveTo(int source, int target, bool entry, string face, Pap? resident)
    {
        Check(source is >= 0 and <= 6 && target is >= 0 and <= 6 && Faces.ContainsKey(face));
        bool damage = Tracks[0].Id == "cbna_add_dmg_f";
        int i = damage ? 1 : 0; Check(Tracks.Count > i);
        if (source == 0) Check(Tracks[i].Id == "cbnm_id0");
        var t = Tracks[i]; var name = Name(target, entry);
        var h = t.Header.ToArray(); Array.Clear(h, 0, 32); Encoding.ASCII.GetBytes(name).CopyTo(h, 0);
        List<Track> ts = Tracks.ToList(); ts[i] = new(h, Timeline(t.Timeline, t.Id, name, face));
        byte[] hk = Hkx;
        if (damage != (target == 0))
        {
            var sourceClips = new Clips(Hkx); var parts = sourceClips.Items.ToList();
            Check(parts.Count == ts.Count);
            if (damage) { ts.RemoveAt(0); parts.RemoveAt(0); }
            if (target == 0)
            {
                Check(resident != null && resident.Tracks[0].Id == "cbna_add_dmg_f");
                var vanilla = new Clips(resident!.Hkx);
                ts.Insert(0, resident.Tracks[0]); parts.Insert(0, vanilla.Items[0]);
            }
            hk = sourceClips.Pack(parts.ToArray());
        }
        var bytes = Encode(head, ts, hk); var check = new Pap(bytes);
        var main = check.Tracks[target == 0 ? 1 : 0]; Check(main.Id == name);
        Check(Entries(main.Timeline).Any(x => x.code == "C009" && Link(main.Timeline, x.pos, 20) == name));
        return bytes;
    }
}
