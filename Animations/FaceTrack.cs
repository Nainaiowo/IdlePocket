using System.Text.RegularExpressions;

namespace IdlePocket;

// Times are timeline frames at 30 per second. A cue of length -1 holds until the timeline ends.
internal readonly record struct FaceCue(string Face, int Start, int Length);

// A block may cross the end of a loop and continue at its beginning.
internal sealed record FaceBlock(string Face, int Start, int Length);

// The faces of one animation. The base face fills everything the blocks leave open.
// An intro names the animation it was made for. It plays once, so nothing crosses its end.
// An intro that is off keeps its faces but is skipped in game.
internal sealed partial record FaceTrack(int Length, bool Repeat, string Base, FaceBlock[] Blocks, string Source = "", bool Off = false)
{
    internal const int Rate = 30, MinBlock = 6, MinLength = 15, MaxLength = 32000;
    // The game's own dances overlap neighbouring faces by about ten frames.
    const int Blend = 10, MaxSpan = 18000, MaxCues = 512;
    // Marks a track saved inside an animation file. Files from every earlier version use it.
    const string Marker = "IPT1|";

    [GeneratedRegex("^[a-z0-9_]{1,40}$")]
    private static partial Regex Key();
    internal static bool ValidFace(string face) => Key().IsMatch(face);
    [GeneratedRegex("^[0-9a-f]{12}$")]
    private static partial Regex Origin();
    internal bool Once => Source.Length > 0;
    static int Mod(int value, int size) => (value % size + size) % size;

    int[] Order() => Enumerable.Range(0, Blocks.Length).OrderBy(i => Blocks[i].Start).ToArray();

    (int Before, int After) Room(int index)
    {
        var block = Blocks[index];
        if (Once)
            return (block.Start - Blocks.Where(b => b.Start < block.Start).Select(b => b.Start + b.Length).DefaultIfEmpty(0).Max(),
                Blocks.Where(b => b.Start > block.Start).Select(b => b.Start).DefaultIfEmpty(Length).Min() - block.Start - block.Length);
        if (Blocks.Length == 1) return (Length - block.Length, Length - block.Length);
        var order = Order();
        int at = Array.IndexOf(order, index);
        var last = Blocks[order[Mod(at - 1, order.Length)]];
        var next = Blocks[order[Mod(at + 1, order.Length)]];
        return (Mod(block.Start - last.Start - last.Length, Length), Mod(next.Start - block.Start - block.Length, Length));
    }

    internal bool Valid => Length is >= MinLength and <= MaxLength && (Base == "" || ValidFace(Base))
        && (Base != "" || Blocks.Length > 0) && (!Once || Origin().IsMatch(Source) && Blocks.All(b => b.Start + b.Length <= Length))
        && Blocks.All(b => ValidFace(b.Face) && b.Start >= 0 && b.Start < Length && b.Length >= MinBlock && b.Length <= Length)
        && (Blocks.Length < 2 || Separate());

    bool Separate()
    {
        if (!Once) return Blocks.Sum(b => b.Length) + Enumerable.Range(0, Blocks.Length).Sum(i => Room(i).After) == Length;
        var order = Order();
        return order.Zip(order.Skip(1)).All(p => Blocks[p.First].Start + Blocks[p.First].Length <= Blocks[p.Second].Start);
    }

    internal int BlockAt(int frame) => Array.FindIndex(Blocks, b => Mod(frame - b.Start, Length) < b.Length);
    internal string FaceAt(int frame) => BlockAt(frame) is >= 0 and var i ? Blocks[i].Face : Base;

    FaceTrack With(int index, FaceBlock block)
    {
        var blocks = Blocks.ToArray();
        blocks[index] = block with { Start = Mod(block.Start, Length) };
        return this with { Blocks = blocks };
    }

    internal FaceTrack Wear(int index, string face) => With(index, Blocks[index] with { Face = face });

    internal FaceTrack Move(int index, int delta)
    {
        var (before, after) = Room(index);
        if (Once || Blocks.Length > 1) delta = Math.Clamp(delta, -before, after);
        return With(index, Blocks[index] with { Start = Blocks[index].Start + delta });
    }

    internal FaceTrack Resize(int index, bool left, int delta)
    {
        var block = Blocks[index];
        var (before, after) = Room(index);
        if (left)
        {
            delta = Math.Clamp(delta, -before, block.Length - MinBlock);
            return With(index, block with { Start = block.Start + delta, Length = block.Length - delta });
        }
        return With(index, block with { Length = block.Length + Math.Clamp(delta, MinBlock - block.Length, after) });
    }

    // Uses the free space around the frame. Returns null when it is taken.
    internal FaceTrack? Add(string face, int frame, int length = Rate)
    {
        frame = Mod(frame, Length);
        int start = frame, room = Length;
        if (Once || Blocks.Length > 0)
        {
            if (BlockAt(frame) >= 0) return null;
            int after = Once ? Blocks.Where(b => b.Start > frame).Select(b => b.Start).DefaultIfEmpty(Length).Min() - frame
                : Blocks.Min(b => Mod(b.Start - frame, Length));
            int before = Once ? frame - Blocks.Where(b => b.Start < frame).Select(b => b.Start + b.Length).DefaultIfEmpty(0).Max()
                : Blocks.Min(b => Mod(frame - b.Start - b.Length, Length));
            if (before + after < MinBlock) return null;
            if (after < MinBlock) { start = frame - (MinBlock - after); after = MinBlock; }
            room = after;
        }
        var block = new FaceBlock(face, Mod(start, Length), Math.Clamp(length, MinBlock, room));
        return this with { Blocks = [.. Blocks, block] };
    }

    internal FaceTrack Remove(int index) => this with { Blocks = Blocks.Where((_, i) => i != index).ToArray() };

    // Returns null when a block would no longer fit.
    internal FaceTrack? Resize(int length)
        => length is >= MinLength and <= MaxLength && Blocks.All(b => b.Start + b.Length <= length) ? this with { Length = length } : null;

    // How many loops are written out. An animation that restarts by itself only needs one.
    internal int Loops(bool endless)
    {
        if (!endless || Once || !Repeat || Blocks.Length == 0) return 1;
        int pieces = Blocks.Length + (Base == "" ? 0 : Enumerable.Range(0, Blocks.Length).Count(i => Room(i).After > 0));
        return Math.Max(1, Math.Min(MaxSpan / Length, MaxCues / (pieces + 1)));
    }

    readonly record struct Piece(string Face, int Start, int End, bool Block);

    // An endless timeline never restarts, so the faces are written out loop after loop.
    // Neighbours overlap for the game's own fade and therefore need separate tracks.
    internal IReadOnlyList<FaceCue[]> Cues(bool endless)
    {
        if (!Valid) throw new InvalidDataException("Check the faces and their timing first.");
        if (Blocks.Length == 0) return [[new(Base, 0, -1)]];
        if (Blocks[0].Length == Length) return [[new(Blocks[0].Face, 0, -1)]];
        var loop = new List<Piece>();
        foreach (int i in Order())
        {
            var b = Blocks[i];
            int end = b.Start + b.Length, gap = Room(i).After;
            loop.Add(new(b.Face, b.Start, end, true));
            if (gap > 0 && Base != "") loop.Add(new(Base, end, end + gap, false));
        }
        // A loop reaches its first block from the end of the previous round. An intro has no previous round.
        if (Once && Base != "" && loop[0].Start > 0) loop.Insert(0, new(Base, 0, loop[0].Start, false));
        int loops = Loops(endless), span = loops * Length;
        var pieces = new List<Piece>();
        for (int n = Once ? 0 : -1; n < loops; n++)
            foreach (var p in loop)
            {
                var piece = p with { Start = Math.Max(0, p.Start + n * Length), End = Math.Min(span, p.End + n * Length) };
                if (piece.End <= piece.Start) continue;
                if (pieces.Count > 0 && pieces[^1] is var last && last.Face == piece.Face && last.End == piece.Start)
                    pieces[^1] = last with { End = piece.End, Block = last.Block || piece.Block };
                else pieces.Add(piece);
            }
        const int hold = int.MaxValue;
        if (Once)
        {
            // The last face stays until the loop takes over.
            if (pieces[^1].End == Length) pieces[^1] = pieces[^1] with { End = hold };
        }
        else if (endless && Base != "")
        {
            if (pieces[^1].Face == Base) pieces[^1] = pieces[^1] with { End = hold };
            else pieces.Add(new(Base, span, hold, false));
        }
        var tracks = new List<List<FaceCue>>();
        var free = new List<int>();
        for (int i = 0; i < pieces.Count; i++)
        {
            var p = pieces[i];
            int start = p.Start, end = p.End;
            if (i > 0 && !p.Block && pieces[i - 1] is var a && a.End == p.Start) start -= Math.Min(Blend, (a.End - a.Start) / 3);
            if (i + 1 < pieces.Count && pieces[i + 1] is { Block: true } b && b.Start == p.End) end += Math.Min(Blend, (Math.Min(b.End, span) - b.Start) / 3);
            int track = free.FindIndex(x => x <= start);
            if (track < 0) { track = free.Count; free.Add(0); tracks.Add([]); }
            free[track] = end;
            tracks[track].Add(new(p.Face, start, p.End == hold ? -1 : end - start));
        }
        return tracks.Select(t => t.ToArray()).ToArray();
    }

    // Saved next to the generated cues so a look can be opened again exactly as it was made.
    internal string Recipe => $"{Marker}{Length}|{(Repeat ? 1 : 0)}|{Base}|" + string.Join(';', Blocks.Select(b => $"{b.Face},{b.Start},{b.Length}")) + (Once ? "|" + Source : "") + (Off ? "|off" : "");

    internal static FaceTrack? Parse(string recipe)
    {
        if (!recipe.StartsWith(Marker, StringComparison.Ordinal)) return null;
        var part = recipe[Marker.Length..].Split('|');
        if (part.Length is < 4 or > 6 || part.Length > 4 && part[4].Length == 0 || part.Length == 6 && part[5] != "off" || !int.TryParse(part[0], out int length)) return null;
        var blocks = new List<FaceBlock>();
        foreach (var text in part[3].Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var field = text.Split(',');
            if (field.Length != 3 || !int.TryParse(field[1], out int start) || !int.TryParse(field[2], out int size)) return null;
            blocks.Add(new(field[0], start, size));
        }
        var result = new FaceTrack(length, part[1] == "1", part[2], blocks.ToArray(), part.Length > 4 ? part[4] : "", part.Length == 6);
        return result.Valid ? result : null;
    }

    // A starting point from the authored cues. The latest face to start is the one on screen.
    internal static FaceTrack FromCues(IEnumerable<FaceCue> cues, int length, string source = "")
    {
        bool once = source.Length > 0;
        length = Math.Clamp(length, MinLength, MaxLength);
        var shown = new string[length];
        Array.Fill(shown, "");
        foreach (var cue in cues.Where(c => ValidFace(c.Face)).OrderBy(c => c.Start))
        {
            int end = cue.Length < 0 ? length : (int)Math.Min(length, (long)cue.Start + cue.Length);
            for (int i = cue.Start; i < end; i++) shown[i] = cue.Face;
        }
        var most = shown.Where(f => f != "").GroupBy(f => f).OrderByDescending(g => g.Count()).FirstOrDefault();
        string main = most != null && most.Count() * 5 >= length * 2 ? most.Key : "";
        var blocks = new List<FaceBlock>();
        int first = once ? 0 : Enumerable.Range(0, length).FirstOrDefault(i => shown[i] != shown[Mod(i - 1, length)], -1);
        for (int i = 0; first >= 0 && i < length;)
        {
            int start = Mod(first + i, length), size = 1;
            while (i + size < length && shown[Mod(start + size, length)] == shown[start]) size++;
            if (shown[start] != "" && shown[start] != main && size >= MinBlock) blocks.Add(new(shown[start], start, size));
            i += size;
        }
        return new(length, !once, main == "" && blocks.Count == 0 ? "base" : main, blocks.ToArray(), source);
    }
}
