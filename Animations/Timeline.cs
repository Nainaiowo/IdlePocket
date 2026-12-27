using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;
using static IdlePocket.Pap;

namespace IdlePocket;

// The timeline inside an animation file. It can also control lip sync, props, sound and effects, so the
// whole event block and its data are kept together and even unknown events keep their relative links.
internal sealed class Timeline
{
    readonly byte[] source;
    readonly int action, actors, preload, events, motionCue, nextId;
    readonly int[] actions, tracks, active;
    readonly Dictionary<int, int[]> keep = [];
    readonly HashSet<int> facial = [];
    readonly Dictionary<int, FaceCue> faces = [];

    internal readonly int Length, Body;
    internal bool Endless => Body < 0 || Body > FaceTrack.MaxLength;
    internal bool Skipped => Length == 0 && Body == 0 && facial.Count == 0;

    int Read(int p) => I(source, p);
    int IdAt(int p) => ReadUInt16LittleEndian(source.AsSpan(p));
    int[] Ids(int p, int field)
    {
        int count = Read(p + field + 4);
        if (count == 0) return [];
        int start = checked(p + 8 + Read(p + field));
        Check(start >= events && count is > 0 and <= 65535 && start <= source.Length - count * 2);
        return Enumerable.Range(0, count).Select(i => IdAt(start + 2 * i)).ToArray();
    }

    internal static IEnumerable<(string Code, int At)> Entries(byte[] b)
    {
        int at = 12;
        for (int i = 0; i < I(b, 8); i++)
        {
            int size = I(b, at + 4);
            Check(size >= 8 && size <= b.Length - at);
            yield return (Encoding.ASCII.GetString(b, at, 4), at);
            at += size;
        }
    }
    internal static string Link(byte[] b, int start, int field) => Text(b, start + 8 + I(b, start + field));

    internal Timeline(byte[] data)
    {
        source = data;
        var parts = Entries(source).ToArray();
        int first = Array.FindIndex(parts, e => e.Code.StartsWith('C'));
        Check(first >= 4 && parts.Skip(first).All(e => e.Code.StartsWith('C')));
        events = parts[first].At;
        var header = parts.Take(first).ToArray();
        Check(header[0].Code == "TMDH" && header.Count(x => x.Code == "TMPP") <= 1 && header.Count(x => x.Code == "TMAL") == 1);
        preload = header.FirstOrDefault(x => x.Code == "TMPP").At;
        actors = header.Single(x => x.Code == "TMAL").At;
        actions = header.Where(x => x.Code == "TMAC").Select(x => x.At).ToArray();
        tracks = header.Where(x => x.Code == "TMTR").Select(x => x.At).ToArray();
        Check(first == tracks.Length + actions.Length + (preload == 0 ? 2 : 3) && tracks.Length > 0 && actions.Length > 0
            && Read(actors + 4) == 16 && actions.All(p => Read(p + 4) == 28) && tracks.All(p => Read(p + 4) == 24)
            && (preload == 0 || Read(preload + 4) == 12));
        Check(Ids(actors, 8).SequenceEqual(actions.Select(p => IdAt(p + 8))));
        var cues = parts.Skip(first).ToDictionary(e => IdAt(e.At + 8), e => e);
        nextId = parts.Where(e => e.Code is not ("TMAL" or "TMPP")).Max(e => IdAt(e.At + 8)) + 1;
        Check(nextId < short.MaxValue);
        foreach (var (id, (code, p)) in cues)
        {
            if (code != "C010") continue;
            Check(Read(p + 4) >= 40);
            string name = Link(source, p, 32);
            if (name.StartsWith("cfxf_", StringComparison.Ordinal)) faces[id] = new(name[5..], IdAt(p + 10), Read(p + 12));
        }
        Length = IdAt(header[0].At + 12);
        var trackEvents = tracks.ToDictionary(p => IdAt(p + 8), p => Ids(p, 12));
        var bodyActions = new List<int>();
        var faceActions = new List<int>();
        foreach (int a in actions)
        {
            var links = Ids(a, 20);
            Check(links.All(trackEvents.ContainsKey));
            var list = links.SelectMany(id => trackEvents[id]).ToArray();
            Check(list.All(cues.ContainsKey));
            var motion = list.Where(id => cues[id].Code == "C009").Select(id => cues[id].At).ToArray();
            if (motion.Length > 0)
            {
                bodyActions.Add(a);
                motionCue = motion[0];
                Body = motion.Any(p => Read(p + 12) < 0) ? -1 : motion.Max(p => Read(p + 12));
            }
            if (list.Any(faces.ContainsKey)) faceActions.Add(a);
            facial.UnionWith(list.Where(faces.ContainsKey));
        }
        if (bodyActions.Count != 1 || faceActions.Count > 1)
            throw new InvalidDataException("This animation drives the body or face in several places at once, so its faces cannot be changed safely.");
        // A few packs put the body and face in separate actions. Keep each on its original action.
        action = faceActions.Count == 1 ? faceActions[0] : bodyActions[0];
        active = Ids(action, 20);
        foreach (int p in tracks)
        {
            int id = IdAt(p + 8);
            var list = trackEvents[id];
            keep[p] = active.Contains(id) ? list.Where(i => !faces.ContainsKey(i)).ToArray() : list;
        }
    }

    internal FaceCue[] Cues => facial.Select(id => faces[id]).OrderBy(c => c.Start).ThenBy(c => c.Face, StringComparer.Ordinal).ToArray();

    // The face track a look was saved with, if this file came from Idle Pocket.
    internal FaceTrack? Saved()
    {
        int start = source.AsSpan().LastIndexOf("\0IPT1|"u8);
        return start < 0 ? null : FaceTrack.Parse(Text(source, start + 1));
    }

    internal byte[] Wear(FaceTrack track) => track.Off ? Skip(track.Recipe) : Replace(track.Cues(Endless), track.Recipe);

    // Dance mods skip an intro with a timeline of zero length that holds nothing but the motion.
    // The game then goes straight to the loop. The faces stay in the recipe for later.
    byte[] Skip(string recipe)
    {
        string name = Link(source, motionCue, 20);
        var text = Encoding.ASCII.GetBytes(name + "\0" + recipe + "\0");
        var result = new byte[126 + text.Length];
        "TMLB"u8.CopyTo(result);
        Set(result, 4, result.Length); Set(result, 8, 5);
        int at = 12;
        void Chunk(string code, params int[] fields)
        {
            Write(result, at, code, fields);
            at += 8 + 4 * fields.Length;
        }
        Chunk("TMDH", 1, Read(24) & ~0xffff);
        Chunk("TMAL", 120 - 36, 1);
        Chunk("TMAC", 2, 0, 0, 122 - 52, 1);
        Chunk("TMTR", 3, 124 - 80, 1, 0);
        Chunk("C009", 4, 0, Read(motionCue + 16), 126 - 104);
        for (ushort id = 2; id <= 4; id++, at += 2) WriteUInt16LittleEndian(result.AsSpan(at), id);
        text.CopyTo(result, at);
        var check = new Timeline(result);
        Check(at == 126 && check.Skipped && check.Saved()?.Recipe == recipe && Link(result, check.motionCue, 20) == name);
        return result;
    }

    static void Write(byte[] result, int at, string code, params int[] fields)
    {
        Encoding.ASCII.GetBytes(code).CopyTo(result, at);
        Set(result, at + 4, 8 + 4 * fields.Length);
        for (int i = 0; i < fields.Length; i++) Set(result, at + 8 + 4 * i, fields[i]);
    }

    byte[] Replace(IReadOnlyList<FaceCue[]> lanes, string recipe)
    {
        // Insert dedicated tracks and their faces before the original events.
        // Only the header's links cross this insertion. All original event bytes stay intact.
        var added = lanes.SelectMany(l => l).ToArray();
        Check(added.Length > 0 && lanes.All(l => l.Length > 0) && nextId + lanes.Count + added.Length < short.MaxValue
            && added.All(c => FaceTrack.ValidFace(c.Face) && c.Start is >= 0 and <= short.MaxValue && (c.Length == -1 || c.Length > 0)));
        var used = added.Select(c => c.Face).Distinct().ToArray();
        // One face names itself as the face library. The game's own dances leave the library out
        // when they mix faces, so a mix never adds one and keeps whatever the mod already had.
        bool single = used.Length == 1;
        int extra = preload == 0 && single ? 12 : 0;
        int Shift(int p) => p < actors ? p : p + extra;
        int insert = 24 * lanes.Count + 40 * added.Length;
        int track = events + extra, cue = track + 24 * lanes.Count, shift = extra + insert;
        int tail = source.Length + shift;
        var ids = active.Where(id => tracks.Any(p => IdAt(p + 8) == id &&
            (keep[p].Length > 0 || Read(p + 20) != 0))).Concat(Enumerable.Range(nextId, lanes.Count)).ToArray();
        var replaced = tracks.Where(p => keep[p].Length != Read(p + 16)).ToArray();
        int size = (tail + 1) & ~1;
        size += 2 * (ids.Length + added.Length + replaced.Sum(p => keep[p].Length));
        var text = new StringBuilder(single ? used[0] + "\0" : "");
        var links = new Dictionary<string, int>();
        foreach (var face in used)
        {
            links[face] = size + text.Length;
            text.Append("cfxf_").Append(face).Append('\0');
        }
        text.Append(recipe).Append('\0');
        var result = new byte[checked(size + text.Length)];
        source.AsSpan(0, actors).CopyTo(result);
        source.AsSpan(actors, events - actors).CopyTo(result.AsSpan(actors + extra));
        source.AsSpan(events).CopyTo(result.AsSpan(events + shift));
        Set(result, 4, result.Length);
        Set(result, 8, Read(8) + lanes.Count + added.Length + (extra > 0 ? 1 : 0));
        int cursor = (tail + 1) & ~1;
        void WriteList(int p, int field, int[] values)
        {
            Set(result, p + field, cursor - p - 8);
            Set(result, p + field + 4, values.Length);
            foreach (int value in values)
            {
                WriteUInt16LittleEndian(result.AsSpan(cursor), checked((ushort)value));
                cursor += 2;
            }
        }
        int library = preload == 0 ? actors : Shift(preload);
        if (extra > 0 || single && OwnLibrary()) Write(result, library, "TMPP", size - library - 8);
        else if (preload != 0) Set(result, library + 8, Read(preload + 8) + shift + preload - library);
        Set(result, Shift(actors) + 8, Read(actors + 8) + insert);
        foreach (int a in actions)
        {
            if (a == action) WriteList(Shift(a), 20, ids);
            else Set(result, Shift(a) + 20, Read(a + 20) + shift + a - Shift(a));
        }
        foreach (int p in tracks)
        {
            // A track may also refer to a separate block of scripted cues.
            if (Read(p + 20) != 0)
            {
                int script = checked(p + 8 + Read(p + 20));
                Check(script >= events && script <= source.Length - 8);
                Set(result, Shift(p) + 20, script + shift - Shift(p) - 8);
            }
            if (replaced.Contains(p)) WriteList(Shift(p), 12, keep[p]);
            else if (keep[p].Length > 0) Set(result, Shift(p) + 12, Read(p + 12) + shift + p - Shift(p));
        }
        int id = nextId + lanes.Count;
        for (int i = 0; i < lanes.Count; i++, track += 24)
        {
            Write(result, track, "TMTR", nextId + i, 0, lanes[i].Length, 0);
            WriteList(track, 12, Enumerable.Range(id, lanes[i].Length).ToArray());
            foreach (var c in lanes[i])
            {
                Write(result, cue, "C010", id++ | c.Start << 16, c.Length, 0, 1, 0, 0x3f800000, links[c.Face] - cue - 8, 0);
                cue += 40;
            }
        }
        Check(cursor == size && cue == events + shift);
        Encoding.ASCII.GetBytes(text.ToString()).CopyTo(result, size);
        var check = new Timeline(result);
        Check(check.Cues.SequenceEqual(added.OrderBy(c => c.Start).ThenBy(c => c.Face, StringComparer.Ordinal))
            && check.Length == Length && check.Body == Body && check.Saved()?.Recipe == recipe
            && result.AsSpan(events + shift, source.Length - events).SequenceEqual(source.AsSpan(events))
            && tracks.All(p => check.keep[Shift(p)].SequenceEqual(keep[p])));
        return result;
    }

    // A face library that only named a facial pose follows the new face. Any other library stays.
    bool OwnLibrary()
    {
        if (preload == 0) return false;
        string name = Link(source, preload, 8);
        return Faces.Find(name) != null || faces.Values.Any(f => f.Face == name);
    }

    // Points the body motion at a new animation name.
    internal static byte[] Rename(byte[] data, string from, string to)
    {
        var motion = Entries(data).Where(e => e.Code == "C009").Select(e => e.At).ToArray();
        Check(motion.Length > 0);
        var hits = motion.Length == 1 ? motion : motion.Where(p => Link(data, p, 20) == from).ToArray();
        Check(hits.Length > 0);
        if (hits.All(p => Link(data, p, 20) == to)) return data;
        var result = data.Concat(Encoding.ASCII.GetBytes(to + "\0")).ToArray();
        foreach (int p in hits) Set(result, p + 20, data.Length - p - 8);
        Set(result, 4, result.Length);
        Check(hits.All(p => Link(result, p, 20) == to));
        return result;
    }
}
