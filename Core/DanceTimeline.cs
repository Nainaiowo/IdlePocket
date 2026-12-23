using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace IdlePocket;

internal sealed partial class Pap
{
    // Dance timelines can also control lip sync, props, audio and effects. Keep the entire
    // event block and its data together so even unknown events retain their relative links.
    sealed class DanceTimeline
    {
        readonly byte[] source;
        readonly int action, actors, preload, events;
        readonly int[] actions, tracks;
        readonly int[] active;
        readonly Dictionary<int, int[]> keep = [];
        readonly HashSet<int> facial = [];
        readonly Dictionary<int, string> names = [];
        readonly int nextId;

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

        internal DanceTimeline(byte[] timeline)
        {
            source = timeline;
            var parts = Entries(source).ToArray();
            int first = Array.FindIndex(parts, e => e.code.StartsWith('C'));
            Check(first >= 4 && parts.Skip(first).All(e => e.code.StartsWith('C')));
            events = parts[first].pos;
            var header = parts.Take(first).ToArray();
            Check(header[0].code == "TMDH" && header.Count(x => x.code == "TMPP") <= 1);
            preload = header.FirstOrDefault(x => x.code == "TMPP").pos;
            Check(header.Count(x => x.code == "TMAL") == 1);
            actors = header.Single(x => x.code == "TMAL").pos;
            actions = header.Where(x => x.code == "TMAC").Select(x => x.pos).ToArray();
            tracks = header.Where(x => x.code == "TMTR").Select(x => x.pos).ToArray();
            Check(first == tracks.Length + actions.Length + (preload == 0 ? 2 : 3) && tracks.Length > 0 && actions.Length > 0
                && Read(actors + 4) == 16 && actions.All(p => Read(p + 4) == 28) && tracks.All(p => Read(p + 4) == 24)
                && (preload == 0 || Read(preload + 4) == 12));
            Check(Ids(actors, 8).SequenceEqual(actions.Select(p => IdAt(p + 8))));
            var cues = parts.Skip(first).ToDictionary(e => IdAt(e.pos + 8), e => e);
            nextId = parts.Where(e => e.code is not ("TMAL" or "TMPP")).Max(e => IdAt(e.pos + 8)) + 1;
            Check(nextId < short.MaxValue);
            foreach (var (id, (code, p)) in cues)
            {
                if (code != "C010") continue;
                Check(Read(p + 4) >= 40);
                string name = Link(source, p, 32);
                if (name.StartsWith("cfxf_", StringComparison.Ordinal)) names[id] = name[5..];
            }
            var trackEvents = tracks.ToDictionary(p => IdAt(p + 8), p => Ids(p, 12));
            var bodyActions = new List<int>();
            var faceActions = new List<int>();
            foreach (int a in actions)
            {
                var links = Ids(a, 20);
                Check(links.All(trackEvents.ContainsKey));
                var list = links.SelectMany(id => trackEvents[id]).ToArray();
                Check(list.All(cues.ContainsKey));
                if (list.Any(id => cues[id].code == "C009")) bodyActions.Add(a);
                if (list.Any(names.ContainsKey)) faceActions.Add(a);
                facial.UnionWith(list.Where(names.ContainsKey));
            }
            if (bodyActions.Count != 1 || faceActions.Count > 1)
                throw new InvalidDataException("No unambiguous dance motion or face track. The mod was left unchanged.");
            // A few packs put the body and face in separate actions. Keep each on its original action.
            action = faceActions.Count == 1 ? faceActions[0] : bodyActions[0];
            active = Ids(action, 20);
            foreach (int p in tracks)
            {
                int id = IdAt(p + 8);
                var list = trackEvents[id];
                keep[p] = active.Contains(id) ? list.Where(i => !names.ContainsKey(i)).ToArray() : list;
            }
        }

        internal string Original()
        {
            var keys = facial.Select(id => names[id]).Distinct().ToArray();
            if (keys.Length == 0) return "No face cue";
            return keys.Length == 1 && Faces.TryGetValue(keys[0], out var label) ? label : "Custom face";
        }

        internal byte[] Replace(string face)
        {
            Check(face.Length != 0 && Faces.ContainsKey(face));
            // Insert a dedicated track and a single continuous face before the original events.
            // Only the header's links cross this insertion. All original event bytes stay intact.
            int extra = preload == 0 ? 12 : 0;
            int Shift(int p) => p < actors ? p : p + extra;
            int track = events + extra, cue = track + 24, shift = extra + 64;
            int tail = source.Length + shift;
            int pp = preload == 0 ? actors : preload;
            var ids = active.Where(id => tracks.Any(p => IdAt(p + 8) == id &&
                (keep[p].Length > 0 || Read(p + 20) != 0))).Append(nextId).ToArray();
            var replaced = tracks.Where(p => keep[p].Length != Read(p + 16)).ToArray();
            int size = (tail + 1) & ~1;
            size += 2 * (ids.Length + 1 + replaced.Sum(p => keep[p].Length));
            var result = new byte[checked(size + 2 * face.Length + 7)];
            source.AsSpan(0, actors).CopyTo(result);
            source.AsSpan(actors, events - actors).CopyTo(result.AsSpan(actors + extra));
            source.AsSpan(events).CopyTo(result.AsSpan(events + shift));
            Set(result, 4, result.Length);
            Set(result, 8, Read(8) + 2 + (extra > 0 ? 1 : 0));
            void Chunk(int p, string code, params int[] fields)
            {
                Encoding.ASCII.GetBytes(code).CopyTo(result, p);
                Set(result, p + 4, 8 + 4 * fields.Length);
                for (int i = 0; i < fields.Length; i++) Set(result, p + 8 + 4 * i, fields[i]);
            }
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
            if (preload != 0) pp = Shift(preload);
            if (preload == 0 || Faces.ContainsKey(Link(source, preload, 8)) || names.ContainsValue(Link(source, preload, 8)))
                Chunk(pp, "TMPP", size - pp - 8);
            else Set(result, pp + 8, Read(preload + 8) + shift + preload - pp);
            Set(result, Shift(actors) + 8, Read(actors + 8) + 64);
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
            Chunk(track, "TMTR", nextId, 0, 1, 0);
            WriteList(track, 12, [nextId + 1]);
            Check(cursor == size);
            Chunk(cue, "C010", nextId + 1, -1, 0, 1, 0, 0x3f800000, size + face.Length + 1 - cue - 8, 0);
            Encoding.ASCII.GetBytes(face + "\0cfxf_" + face + "\0").CopyTo(result, size);
            var check = new DanceTimeline(result);
            Check(check.Original() == Faces[face] && check.facial.Count == 1
                && result.AsSpan(events + shift, source.Length - events).SequenceEqual(source.AsSpan(events))
                && tracks.All(p => check.keep[Shift(p)].SequenceEqual(keep[p])));
            return result;
        }
    }

    internal string DanceFace() => new DanceTimeline(Tracks[0].Timeline).Original();

    internal byte[] WithDanceExpression(string face)
    {
        var tracks = Tracks.ToList();
        tracks[0] = tracks[0] with { Timeline = new DanceTimeline(tracks[0].Timeline).Replace(face) };
        var bytes = Encode(head, tracks, Hkx);
        var check = new Pap(bytes);
        Check(check.Tracks.Count == tracks.Count && check.Hkx.AsSpan().SequenceEqual(Hkx));
        for (int i = 0; i < tracks.Count; i++)
            Check(check.Tracks[i].Header.AsSpan().SequenceEqual(tracks[i].Header)
                && check.Tracks[i].Timeline.AsSpan().SequenceEqual(tracks[i].Timeline));
        return bytes;
    }
}
