using System.Numerics;

namespace IdlePocket;

// A place where two bones meet. The game only turns body bones, so the distance between two joints never changes.
internal sealed record Joint(string Key, string Name, params int[] Bones);

// A joint that an animation pulls away from where it belongs. Off is the average distance in centimetres.
internal sealed record Fault(Joint Joint, float Off, bool Fixable)
{
    internal string Label => $"{Joint.Name} {Off:0.0} cm";
}

// What the joints of one animation look like. Made is the race whose body it was made on.
internal sealed record Checkup(int Made, Fault[] Faults, Dictionary<int, Vector3> Rest);

// Finds joints that are out of place by comparing an animation with the game's own.
internal sealed class Body
{
    // Hips and waist both start at the same point, and dances may move that point around. So the waist only has to follow the hips.
    internal const int Hips = 3, Waist = 4;
    // Below the first the difference cannot be seen. From the second on the body looks clearly wrong.
    internal const float Visible = .5f, Broken = 3.95f;

    // Every playable race numbers these bones the same way.
    internal static readonly Joint[] Joints =
    [
        new("waist", "Waist", Waist), new("belly", "Belly", 11), new("chest", "Chest", 22), new("neck", "Neck", 33), new("head", "Head", 46),
        new("collar", "Collarbones", 34, 35), new("shoulders", "Shoulders", 47, 48), new("elbows", "Elbows", 59, 60), new("wrists", "Wrists", 64, 65),
        new("fingers", "Fingers", 76, 77, 78, 79, 80, 81, 82, 83, 84, 85, 90, 91, 92, 93, 94, 95, 96, 97, 98, 99),
        new("hips", "Hips", 5, 6), new("knees", "Knees", 18, 19, 29, 30), new("ankles", "Ankles", 44, 45), new("toes", "Toes", 52, 53)
    ];

    // The races share these builds. All others have one of the same.
    static readonly int[] Builds = [101, 201, 501, 601, 801, 901, 1101];

    // Where the joints belong for each race.
    readonly Dictionary<int, Dictionary<int, Vector3>> rests = [];

    // Reads one of the game's own poses for every race.
    internal Body(Func<string, byte[]?> game)
    {
        foreach (int race in Slots.Races)
        {
            if (game(Slots.Route(race, "emote/pose01_loop")) is not { } file) continue;
            var pap = new Pap(file);
            if (Places.Of(new(pap.Motion), pap.Main)?.Rest(Joints.SelectMany(j => j.Bones)) is { } rest) rests[race] = rest;
        }
    }

    // Many animations are made on another race's body. That is normal, so only joints that fit no body at all count as faults.
    internal Checkup? Check(Motion motion, int index, int race)
    {
        if (!rests.TryGetValue(race, out var own) || Places.Of(motion, index) is not { } places) return null;
        var mean = places.Rest(own.Keys);
        float Distance(Dictionary<int, Vector3> rest) => Joints.Sum(j => Math.Min(5, j.Bones.Where(b => b != Waist && mean.ContainsKey(b)).Select(b => Vector3.Distance(mean[b], rest[b]) * 100).DefaultIfEmpty(0).Max()));
        var (made, best) = (race, Distance(own));
        foreach (int other in Builds)
            if (rests.TryGetValue(other, out var rest) && Distance(rest) is var d && d < best * .6f - 1) (made, best) = (other, d);
        return new(made, Faults(places, rests[made]), rests[made]);
    }

    internal static Fault[] Faults(Motion motion, int index, Dictionary<int, Vector3> rest) => Places.Of(motion, index) is { } places ? Faults(places, rest) : [];

    static Fault[] Faults(Places places, Dictionary<int, Vector3> rest)
    {
        var result = new List<Fault>();
        foreach (var joint in Joints)
        {
            float off = joint.Bones.Max(b => places.Off(b, rest));
            if (off >= Visible) result.Add(new(joint, off, joint.Bones.All(b => places.CanMend(b, rest))));
        }
        return result.ToArray();
    }

    // Puts these joints back. The rest of the motion, and so the size of the file, stays the same.
    internal static byte[] Mend(Motion motion, int index, Dictionary<int, Vector3> rest, IReadOnlySet<string> joints)
    {
        var places = Places.Of(motion, index) ?? throw new InvalidDataException("The bones of this animation cannot be changed.");
        return places.Mend(Joints.Where(j => joints.Contains(j.Key)).SelectMany(j => j.Bones), rest);
    }
}

// The position of every bone in one animation, and where the file keeps it.
internal sealed class Places
{
    // The numbers of one axis. Without a place in the file the axis is always zero.
    // Packed numbers are fractions between the two numbers stored at At.
    readonly record struct Axis(int At, int Step, int Packed = 0, int Width = 0);
    // A stretch of frames in which every axis is stored the same way.
    sealed record Run(int Frames, int Count, Axis X, Axis Y, Axis Z);

    readonly byte[] data;
    readonly Dictionary<int, List<Run>> bones = [];

    Places(byte[] data) => this.data = data;

    // Null when the animation is stored in a way that cannot be read here.
    internal static Places? Of(Motion motion, int index)
    {
        if (index >= motion.Parts.Count) return null;
        var part = motion.Parts[index];
        var places = new Places(motion.Data);
        return part.Type switch
        {
            Motion.Interleaved => places.Plain(part) ? places : null,
            Motion.Spline => places.Curves(part) ? places : null,
            _ => null
        };
    }

    static int[] Tracks(Motion.Part part, int count)
    {
        int at = 0, size = Motion.Number(part.Indices, ref at);
        if (size == 0) return Enumerable.Range(0, count).ToArray();
        Motion.Number(part.Indices, ref at);
        var result = new int[size];
        for (int i = 0; i < size; i++) result[i] = Motion.Number(part.Indices, ref at);
        return result;
    }

    // Uncompressed motion is one block of position, rotation and scale per bone and frame.
    bool Plain(Motion.Part part)
    {
        if ((part.Bits & 64) == 0) return false;
        int at = 0;
        Motion.Number(part.Values, ref at);
        at += 4;
        int tracks = Motion.Number(part.Values, ref at);
        for (int i = 3; i < 6; i++) if ((part.Bits & (1 << i)) != 0) Motion.Number(part.Values, ref at);
        int count = Motion.Number(part.Values, ref at);
        if (tracks <= 0 || count <= 0 || count % tracks != 0 || part.Values.Length - at < count * 48L) return false;
        int frames = count / tracks, step = tracks * 48, n = 0;
        foreach (int bone in Tracks(part, tracks).Take(tracks))
        {
            int from = part.At + at + n++ * 48;
            bones.TryAdd(bone, [new(frames, frames, new(from, step), new(from + 4, step), new(from + 8, step))]);
        }
        return true;
    }

    // Compressed motion is split into blocks. Each bone has curves for whatever moves and single numbers for the rest.
    bool Curves(Motion.Part part)
    {
        var values = part.Values;
        var numbers = new int[19];
        int[] blocks = [];
        int at = 0, bytes = -1;
        for (int i = 0; i < 19; i++)
        {
            if ((part.Bits & (1 << i)) == 0) continue;
            if (i is 1 or >= 10 and <= 12) at += 4;
            else if (i is >= 13 and <= 16)
            {
                var list = new int[Motion.Number(values, ref at)];
                if (list.Length > 0) Motion.Number(values, ref at);
                for (int k = 0; k < list.Length; k++) list[k] = Motion.Number(values, ref at);
                if (i == 13) blocks = list;
            }
            else if (i == 17) { int size = Motion.Number(values, ref at); bytes = part.At + at; at += size; }
            else numbers[i] = Motion.Number(values, ref at);
        }
        var (tracks, frames, most, masks) = (numbers[2], numbers[6], numbers[8], numbers[9]);
        if (bytes < 0 || blocks.Length == 0 || tracks <= 0 || frames <= 0 || most < 2) return false;
        var names = Tracks(part, tracks);
        if (names.Length < tracks) return false;
        for (int b = 0; b < blocks.Length; b++)
        {
            int start = bytes + blocks[b], pos = start + masks, length = Math.Min(most, frames - b * (most - 1));
            if (length <= 0) break;
            for (int t = 0; t < tracks; t++)
            {
                int mask = start + 4 * t, kinds = data[mask];
                var run = Vector(ref pos, start, data[mask + 1], kinds & 3, length);
                Turn(ref pos, start, data[mask + 2], kinds >> 2 & 15);
                Vector(ref pos, start, data[mask + 3], kinds >> 6, length);
                if (!bones.TryGetValue(names[t], out var runs)) bones[names[t]] = runs = [];
                if (runs.Count == b) runs.Add(run);
            }
        }
        return true;
    }

    static int Align(int at, int size, int start) => start + (at - start + size - 1) / size * size;

    Run Vector(ref int pos, int start, int mask, int kind, int frames)
    {
        var axes = new Axis[3];
        Array.Fill(axes, new(-1, 0));
        int curved = mask >> 4 & 7, count = 1;
        if (curved != 0) { count = BitConverter.ToUInt16(data, pos) + 1; Knots(ref pos); pos = Align(pos, 4, start); }
        for (int i = 0; i < 3; i++)
        {
            bool curve = (curved & 1 << i) != 0;
            if (!curve && (mask & 1 << i) == 0) continue;
            axes[i] = new(pos, 0);
            pos += curve ? 8 : 4;
        }
        if (curved != 0)
        {
            int width = kind switch { 0 => 1, 1 => 2, _ => throw new InvalidDataException("This motion is packed in a way Idle Pocket cannot read.") };
            pos = Align(pos, width, start);
            int step = width * BitOperations.PopCount((uint)curved), n = 0;
            for (int i = 0; i < 3; i++) if ((curved & 1 << i) != 0) axes[i] = axes[i] with { Step = step, Packed = pos + width * n++, Width = width };
            pos += step * count;
        }
        pos = Align(pos, 4, start);
        return new(frames, count, axes[0], axes[1], axes[2]);
    }

    void Knots(ref int pos) => pos += 3 + BitConverter.ToUInt16(data, pos) + data[pos + 2] + 2;

    void Turn(ref int pos, int start, int mask, int kind)
    {
        if (mask != 0)
        {
            var (size, align) = kind switch { 0 => (4, 4), 1 => (5, 1), 2 => (6, 2), 3 => (3, 1), 4 => (2, 2), 5 => (16, 4), _ => throw new InvalidDataException("This motion is packed in a way Idle Pocket cannot read.") };
            int count = 1;
            if ((mask & 0xf0) != 0) { count = BitConverter.ToUInt16(data, pos) + 1; Knots(ref pos); }
            pos = Align(pos, align, start) + size * count;
        }
        pos = Align(pos, 4, start);
    }

    float Read(Axis axis, int i)
    {
        if (axis.At < 0) return 0;
        if (axis.Packed == 0) return BitConverter.ToSingle(data, axis.At + i * axis.Step);
        float low = BitConverter.ToSingle(data, axis.At), high = BitConverter.ToSingle(data, axis.At + 4);
        int at = axis.Packed + i * axis.Step;
        return low + (high - low) * (axis.Width == 1 ? data[at] / 255f : BitConverter.ToUInt16(data, at) / 65535f);
    }
    Vector3 Point(Run run, int i) => new(Read(run.X, i), Read(run.Y, i), Read(run.Z, i));
    Vector3 Mean(Run run)
    {
        var sum = Vector3.Zero;
        for (int i = 0; i < run.Count; i++) sum += Point(run, i);
        return sum / run.Count;
    }

    internal Dictionary<int, Vector3> Rest(IEnumerable<int> wanted)
        => wanted.Where(bones.ContainsKey).ToDictionary(b => b, b => Mean(bones[b][0]));

    // How far a bone is from its place, in centimetres and on average.
    internal float Off(int bone, Dictionary<int, Vector3> rest)
    {
        if (!bones.TryGetValue(bone, out var runs) || !rest.TryGetValue(bone, out var home)) return 0;
        var hips = bone == Body.Waist ? bones.GetValueOrDefault(Body.Hips) : null;
        if (bone == Body.Waist && (hips == null || hips.Count != runs.Count)) return 0;
        double total = 0, frames = 0;
        for (int r = 0; r < runs.Count; r++)
        {
            var run = runs[r];
            var lead = hips?[r];
            Vector3 mean = lead == null ? home : Mean(lead);
            double sum = 0;
            // Curves can have a different number of points, so those are compared with the average.
            for (int i = 0; i < run.Count; i++) sum += Vector3.Distance(Point(run, i), lead != null && lead.Count == run.Count ? Point(lead, i) : mean);
            total += sum / run.Count * run.Frames;
            frames += run.Frames;
        }
        double off = total / frames * 100;
        return double.IsFinite(off) ? (float)off : float.MaxValue;
    }

    static bool Steady(Axis a) => a.At < 0 || a is { Packed: 0, Step: 0 };

    internal bool CanMend(int bone, Dictionary<int, Vector3> rest)
    {
        if (!bones.TryGetValue(bone, out var runs) || !rest.TryGetValue(bone, out var home)) return true;
        for (int r = 0; r < runs.Count; r++)
        {
            Axis[] mine = [runs[r].X, runs[r].Y, runs[r].Z];
            if (bone == Body.Waist)
            {
                var hips = bones[Body.Hips][r];
                Axis[] lead = [hips.X, hips.Y, hips.Z];
                if (runs[r].Count == hips.Count && mine.All(a => a is { At: >= 0, Packed: 0 }) && lead.All(a => a is { At: >= 0, Packed: 0 })) continue;
                if (lead.Any(a => !Steady(a))) return false;
                home = Point(hips, 0);
            }
            for (int i = 0; i < 3; i++) if (mine[i].At < 0 && Math.Abs(home[i]) > .002f) return false;
        }
        return true;
    }

    internal byte[] Mend(IEnumerable<int> which, Dictionary<int, Vector3> rest)
    {
        var result = data.ToArray();
        foreach (int bone in which)
        {
            if (!bones.TryGetValue(bone, out var runs) || !rest.TryGetValue(bone, out var home)) continue;
            if (!CanMend(bone, rest)) throw new InvalidDataException("These bones are stored in a way Idle Pocket cannot change.");
            for (int r = 0; r < runs.Count; r++)
            {
                var run = runs[r];
                var lead = bone == Body.Waist ? bones[Body.Hips][r] : null;
                Axis[] mine = [run.X, run.Y, run.Z];
                for (int axis = 0; axis < 3; axis++)
                {
                    var a = mine[axis];
                    if (a.At < 0) continue;
                    void Put(int at, int i) => BitConverter.TryWriteBytes(result.AsSpan(at), lead == null ? home[axis] : Point(lead, Math.Min(i, lead.Count - 1))[axis]);
                    if (a.Packed != 0) { Put(a.At, 0); Put(a.At + 4, 0); }
                    else for (int i = 0; i < (a.Step == 0 ? 1 : run.Count); i++) Put(a.At + i * a.Step, i);
                }
            }
        }
        return result;
    }
}
