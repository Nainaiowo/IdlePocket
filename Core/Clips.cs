using System.Text;
namespace IdlePocket;

// FFXIV Havok tag files. Only accept simple containers with one or two animation bindings.
// Motion samples stay encoded. No pose resampling and no native Havok calls.
internal sealed class Clips
{
    internal sealed record Part(string Skeleton, byte[] Indices, int Hint, string Type, int Bits, byte[] Values);
    internal readonly List<Part> Items = [];
    readonly List<string> classes = [""], strings = ["", ""];
    readonly byte[] data;
    readonly int version, prefix;
    int pos;
    int V()
    {
        uint result = 0;
        for (int shift = 0; shift <= 28; shift += 7)
        {
            var b = data[pos++]; result |= (uint)(b & 127) << shift;
            if (b < 128) return (int)(result >> 1) * ((result & 1) != 0 ? -1 : 1);
        }
        throw Bad();
    }
    string Text()
    {
        int size = V();
        if (size < 0) return strings[-size];
        if (size > 4096) throw Bad();
        var s = Encoding.UTF8.GetString(data, pos, size); pos += size;
        if (size > 0) strings.Add(s);
        return s;
    }
    static InvalidDataException Bad() => new("Unrecognized animation layout. This conversion was stopped before writing the mod.");
    void Need(bool ok) { if (!ok) throw new InvalidDataException($"Unsupported Havok track at {pos}. No changes written."); }
    void Skip(int n) { Need(n >= 0 && n <= data.Length - pos); pos += n; }
    void IntArray()
    {
        int n = V(); Need(n >= 0 && n < 2000000);
        if (n != 0) { Need(V() == 4); for (int i = 0; i < n; i++) V(); }
    }
    int Mask(int bytes)
    {
        int value = 0;
        for (int i = 0; i < bytes; i++) value |= data[pos++] << (8 * i);
        return value;
    }
    internal Clips(byte[] input)
    {
        data = input;
        Need(data.AsSpan(0, 8).SequenceEqual(new byte[] { 30, 13, 176, 202, 206, 250, 17, 208 }));
        pos = 8; Need(V() == 1); version = V(); Need(version is 3 or 5);
        if (version == 5) { Need(Text().StartsWith("hk_2014", StringComparison.Ordinal)); Skip(6); }
        while (data[pos] == 4)
        {
            pos++; classes.Add(Text()); V(); V(); var count = V(); Need(count >= 0 && count < 500);
            for (int i = 0; i < count; i++)
            {
                Text(); var t = V(); if ((t & 32) != 0) V(); if ((t & 15) is 8 or 9) Text();
            }
        }
        prefix = pos;
        Need(data.AsSpan(pos, 5).SequenceEqual(new byte[] { 8, 2, 1, 2, 7 })); pos += 5; Text(); Need(Text() == "hkaAnimationContainer" && V() == 2 && V() == 4 && V() == 5);
        int off = version == 5 ? 1 : 2;
        Need(Mask(1) == (6 << off) && classes[5] == "hkaAnimationContainer");
        int n = V(); Need(n is 1 or 2 or 3);
        var indices = new int[n]; for (int i = 0; i < n; i++) indices[i] = V();
        Need(V() == n); foreach (int id in indices) Need(V() == id - 1);
        var found = new Dictionary<int, Part>();
        for (int j = 0; j < n; j++)
        {
            int id = 4 + 2 * j;
            Need(V() == 4 && classes[V()] == "hkaAnimationBinding");
            int bm = Mask(1) >> off; Need((bm & 7) == 7 && (bm & ~(version == 5 ? 47 : 31)) == 0);
            string skeleton = Text(); Need(V() == id);
            int start = pos; IntArray();
            if ((bm & 8) != 0) IntArray();
            int end = pos; int hint = (bm & (version == 5 ? 32 : 16)) != 0 ? V() : 0;
            Need(V() == 4); string type = classes[V()];
            bool spline = type == "hkaSplineCompressedAnimation", inter = type == "hkaInterleavedUncompressedAnimation";
            bool predictive = type == "hkaPredictiveCompressedAnimation"; bool quant = type == "hkaQuantizedAnimation"; Need(spline || inter || predictive || quant);
            int bits = Mask(inter || quant ? 2 : 3) >> off;
            Need((bits & 7) == 7 && (bits & 48) == 0);
            int values = pos;
            for (int i = 0; i < (spline ? 19 : inter ? 8 : quant ? 9 : 17); i++)
            {
                if ((bits & (1 << i)) == 0) continue;
                if (i == 1 || (spline && i is >= 10 and <= 12)) Skip(4);
                else if ((predictive || quant) && i == 6) Skip(V());
                else if (predictive && i == 7) IntArray();
                else if (predictive && i is 8 or 10) { Need(V() == 4); for (int y = 0; y < (i == 8 ? 9 : 3); y++) V(); }
                else if (predictive && i == 9) Skip(checked(4 * V()));
                else if (inter && i >= 6) Skip(checked(V() * (i == 6 ? 48 : 4)));
                else if (spline && i is >= 13 and <= 16) IntArray();
                else if (spline && i == 17) Skip(V());
                else V();
            }
            Need((bm & 8) == 0);
            found.Add(id, new(skeleton, data[start..end], hint, type, bits, data[values..pos]));
        }
        Need(V() == 7 && data.AsSpan(pos).IndexOfAnyExcept((byte)0) < 0);
        foreach (var id in indices) Items.Add(found[id]);
        Need(indices.Distinct().Count() == n);
    }
    internal byte[] Pack(params Part[] parts)
    {
        using var ms = new MemoryStream();
        void Bytes(params byte[] b) => ms.Write(b);
        void Num(int n)
        {
            uint x = (uint)(Math.Abs(n) * 2 + (n < 0 ? 1 : 0));
            while (x > 127) { ms.WriteByte((byte)(x | 128)); x >>= 7; }
            ms.WriteByte((byte)x);
        }
        void Str(string s) { var b = Encoding.UTF8.GetBytes(s); Num(b.Length); Bytes(b); }
        Bytes(data[..prefix]);
        var types = classes.ToList();
        if (parts.Any(p => p.Type == "hkaSplineCompressedAnimation") && !types.Contains("hkaSplineCompressedAnimation"))
        {
            Num(2); Str("hkaSplineCompressedAnimation"); Num(0); Num(types.IndexOf("hkaAnimation")); Num(13);
            string[] names = ["numFrames", "numBlocks", "maxFramesPerBlock", "maskAndQuantizationSize", "blockDuration", "blockInverseDuration", "frameDuration", "blockOffsets", "floatBlockOffsets", "transformOffsets", "floatOffsets", "data", "endian"];
            int[] kinds = [2, 2, 2, 2, 3, 3, 3, 18, 18, 18, 18, 17, 2];
            for (int i = 0; i < 13; i++) { Str(names[i]); Num(kinds[i]); }
            types.Add("hkaSplineCompressedAnimation");
        }
        int off = version == 5 ? 1 : 2;
        Bytes(8, 2, 1, 2, 7, 25, 25, 4, 8, 10, (byte)(6 << off));
        for (int j = 0; j < 2; j++)
        {
            Num(parts.Length); for (int k = parts.Length - 1; k >= 0; k--) Num(4 + 2 * k - j);
        }
        for (int i = 0; i < parts.Length; i++)
        {
            var p = parts[parts.Length - 1 - i];
            Num(4); Num(types.IndexOf("hkaAnimationBinding"));
            Bytes((byte)((7 | (p.Hint == 0 ? 0 : version == 5 ? 32 : 16)) << off));
            Str(p.Skeleton); Num(4 + i * 2); Bytes(p.Indices);
            if (p.Hint != 0) Num(p.Hint);
            Num(4); Num(types.IndexOf(p.Type));
            int mask = p.Bits << off;
            for (int k = 0; k < (p.Type is "hkaInterleavedUncompressedAnimation" or "hkaQuantizedAnimation" ? 2 : 3); k++) Bytes((byte)(mask >> (k * 8)));
            Bytes(p.Values);
        }
        Num(7);
        byte[] result = ms.ToArray(); var test = new Clips(result);
        for (int i = 0; i < parts.Length; i++)
        {
            var a = parts[i]; var b = test.Items[i];
            Need(a.Type == b.Type && a.Skeleton == b.Skeleton && a.Hint == b.Hint && a.Bits == b.Bits &&
                 a.Indices.AsSpan().SequenceEqual(b.Indices) && a.Values.AsSpan().SequenceEqual(b.Values));
        }
        return result;
    }
}
