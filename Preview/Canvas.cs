using System.IO.Compression;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using IdlePocket;
using Lumina;
using Lumina.Data.Files;

// Runs the interface without the game and draws it into a picture.
internal sealed unsafe class Canvas : IArt
{
    readonly GameData game;
    readonly Dictionary<ulong, (int W, int H, uint[] Pixels)?> textures = [];
    readonly ImFontPtr title, symbols;
    internal readonly int Width, Height;
    public float Scale { get; }

    internal Canvas(GameData game, int width, int height, float scale)
    {
        (this.game, Width, Height, Scale) = (game, width, height, scale);
        ImGui.CreateContext();
        var io = ImGui.GetIO();
        io.DisplaySize = new(width, height);
        io.DeltaTime = 1 / 60f;
        io.Handle->IniFilename = null;
        string assets = Environment.ExpandEnvironmentVariables(@"%APPDATA%\XIVLauncher\dalamudAssets\dev\UIRes\");
        ushort[] ranges = [0x20, 0x17f, 0x2010, 0x2027, 0x2190, 0x2193, 0x2600, 0x26ff, 0x3000, 0x30ff, 0x4e00, 0x9faf, 0xff00, 0xffef, 0], icons = [0xe000, 0xf8ff, 0];
        fixed (ushort* text = ranges, icon = icons)
        {
            var add = new Func<string, float, nint, ImFontPtr>((file, size, range) => io.Fonts.AddFontFromFileTTF(assets + file, size, default, (ushort*)range));
            add("NotoSansCJKjp-Medium.otf", 17 * scale, (nint)text);
            title = add("NotoSansCJKjp-Medium.otf", 23 * scale, (nint)text);
            symbols = add("FontAwesomeFreeSolid.otf", 17 * scale, (nint)icon);
            io.Fonts.Build();
        }
        for (int i = 0; i < io.Fonts.Textures.Size; i++)
        {
            byte* pixels; int w, h;
            io.Fonts.GetTexDataAsRGBA32(i, &pixels, &w, &h);
            textures[(ulong)i + 1] = (w, h, new Span<uint>(pixels, w * h).ToArray());
            io.Fonts.SetTexID(i, new ImTextureID((ulong)i + 1));
        }
    }

    readonly struct Pop : IDisposable { public void Dispose() => ImGui.PopFont(); }
    public IDisposable Title() { ImGui.PushFont(title); return new Pop(); }
    public IDisposable Symbols() { ImGui.PushFont(symbols); return new Pop(); }

    public ImTextureID? Icon(uint id)
    {
        ulong key = 1000000 + id;
        if (!textures.TryGetValue(key, out var known))
        {
            string folder = $"ui/icon/{id / 1000 * 1000:000000}/{id:000000}";
            var file = game.GetFile<TexFile>(folder + "_hr1.tex") ?? game.GetFile<TexFile>(folder + ".tex");
            if (file != null)
            {
                var bgra = file.ImageData;
                var pixels = new uint[file.Header.Width * file.Header.Height];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = (uint)(bgra[i * 4 + 2] | bgra[i * 4 + 1] << 8 | bgra[i * 4] << 16 | bgra[i * 4 + 3] << 24);
                known = (file.Header.Width, file.Header.Height, pixels);
            }
            textures[key] = known;
        }
        return known == null ? null : new ImTextureID(key);
    }

    internal void Mouse(Vector2 at, bool down, float wheel = 0)
    {
        var io = ImGui.GetIO();
        io.AddMousePosEvent(at.X, at.Y);
        io.AddMouseButtonEvent(0, down);
        if (wheel != 0) io.AddMouseWheelEvent(0, wheel);
    }

    internal void Frame(Action draw)
    {
        ImGui.NewFrame();
        ImGui.SetNextWindowPos(Vector2.Zero);
        ImGui.SetNextWindowSize(new(Width, Height));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Kit.Back);
        ImGui.Begin("Idle Pocket", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar);
        ImGui.PopStyleVar(2);
        try { draw(); }
        finally { ImGui.End(); ImGui.PopStyleColor(); ImGui.Render(); }
    }

    internal void Save(string path)
    {
        var target = new Vector4[Width * Height];
        Array.Fill(target, new(.2f, .22f, .26f, 1));
        var data = ImGui.GetDrawData();
        for (int n = 0; n < data.CmdListsCount; n++)
        {
            ImDrawListPtr list = data.CmdLists[n];
            for (int c = 0; c < list.CmdBuffer.Size; c++)
            {
                var cmd = list.CmdBuffer[c];
                if (cmd.UserCallback != null || cmd.ElemCount == 0) continue;
                var texture = textures.GetValueOrDefault(cmd.TextureId.Handle);
                for (uint i = 0; i < cmd.ElemCount; i += 3)
                {
                    ImDrawVert V(uint k) => list.VtxBuffer[(int)(cmd.VtxOffset + list.IdxBuffer[(int)(cmd.IdxOffset + i + k)])];
                    Triangle(target, V(0), V(1), V(2), cmd.ClipRect, texture);
                }
            }
        }
        var raw = new byte[Height * (Width * 3 + 1)];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                var p = target[y * Width + x];
                int at = y * (Width * 3 + 1) + 1 + x * 3;
                (raw[at], raw[at + 1], raw[at + 2]) = ((byte)(Math.Clamp(p.X, 0, 1) * 255), (byte)(Math.Clamp(p.Y, 0, 1) * 255), (byte)(Math.Clamp(p.Z, 0, 1) * 255));
            }
        Png(path, raw);
    }

    void Triangle(Vector4[] target, ImDrawVert a, ImDrawVert b, ImDrawVert c, Vector4 clip, (int W, int H, uint[] Pixels)? texture)
    {
        static float Cross(Vector2 p, Vector2 q, Vector2 r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        float area = Cross(a.Pos, b.Pos, c.Pos);
        if (area == 0) return;
        if (area < 0) { (b, c) = (c, b); area = -area; }
        static Vector4 Color(uint v) => new((v & 255) / 255f, (v >> 8 & 255) / 255f, (v >> 16 & 255) / 255f, (v >> 24) / 255f);
        var (ca, cb, cc) = (Color(a.Col), Color(b.Col), Color(c.Col));
        int left = (int)Math.Max(Math.Max(0, MathF.Floor(clip.X)), MathF.Floor(Math.Min(a.Pos.X, Math.Min(b.Pos.X, c.Pos.X)))), right = (int)Math.Min(Math.Min(Width, clip.Z), MathF.Ceiling(Math.Max(a.Pos.X, Math.Max(b.Pos.X, c.Pos.X))));
        int top = (int)Math.Max(Math.Max(0, MathF.Floor(clip.Y)), MathF.Floor(Math.Min(a.Pos.Y, Math.Min(b.Pos.Y, c.Pos.Y)))), bottom = (int)Math.Min(Math.Min(Height, clip.W), MathF.Ceiling(Math.Max(a.Pos.Y, Math.Max(b.Pos.Y, c.Pos.Y))));
        // Pixels exactly on a shared edge belong to one triangle only.
        static bool Edge(Vector2 p, Vector2 q) => q.Y < p.Y || q.Y == p.Y && q.X > p.X;
        bool ea = Edge(b.Pos, c.Pos), eb = Edge(c.Pos, a.Pos), ec = Edge(a.Pos, b.Pos);
        for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            {
                var p = new Vector2(x + .5f, y + .5f);
                float wa = Cross(b.Pos, c.Pos, p), wb = Cross(c.Pos, a.Pos, p), wc = Cross(a.Pos, b.Pos, p);
                if (wa < 0 || wb < 0 || wc < 0 || wa == 0 && !ea || wb == 0 && !eb || wc == 0 && !ec) continue;
                (wa, wb, wc) = (wa / area, wb / area, wc / area);
                var color = ca * wa + cb * wb + cc * wc;
                if (texture is { } t) color *= Sample(t, a.Uv * wa + b.Uv * wb + c.Uv * wc);
                ref var under = ref target[y * Width + x];
                under = color * color.W + under * (1 - color.W);
            }
    }

    static Vector4 Sample((int W, int H, uint[] Pixels) t, Vector2 uv)
    {
        float x = Math.Clamp(uv.X * t.W - .5f, 0, t.W - 1), y = Math.Clamp(uv.Y * t.H - .5f, 0, t.H - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, t.W - 1), y1 = Math.Min(y0 + 1, t.H - 1);
        Vector4 P(int px, int py) { uint v = t.Pixels[py * t.W + px]; return new Vector4(v & 255, v >> 8 & 255, v >> 16 & 255, v >> 24) / 255; }
        return Vector4.Lerp(Vector4.Lerp(P(x0, y0), P(x1, y0), x - x0), Vector4.Lerp(P(x0, y1), P(x1, y1), x - x0), y - y0);
    }

    void Png(string path, byte[] raw)
    {
        using var file = File.Create(path);
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(string type, byte[] body)
        {
            byte[] all = [.. System.Text.Encoding.ASCII.GetBytes(type), .. body];
            uint crc = ~0u;
            foreach (byte b in all) { crc ^= b; for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1; }
            file.Write(Big(body.Length)); file.Write(all); file.Write(Big((int)~crc));
        }
        static byte[] Big(int v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
        Chunk("IHDR", [.. Big(Width), .. Big(Height), 8, 2, 0, 0, 0]);
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Fastest, true)) z.Write(raw);
        Chunk("IDAT", packed.ToArray());
        Chunk("IEND", []);
    }
}
