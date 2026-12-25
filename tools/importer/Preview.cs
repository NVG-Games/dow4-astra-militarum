using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using AstraMilitarum.Import;
using AstraMilitarum.Models;

/// <summary>Draws converted models into a PNG with the processor only, so that a recipe can be checked without the game. Each model is one row, one
/// picture per yaw; yaw 0 looks at its front (+Z). Buildings wear the mod's default colours.</summary>
internal static class Preview
{
    private static readonly V3[] Army = { new V3(74, 85, 50), new V3(154, 142, 116), new V3(35, 31, 32) };

    private sealed class Skin { public Picture Colour, Normal; }

    public static void Draw(string folder, string output, int side, float pitch, List<(string Model, float[] Yaws)> rows)
    {
        int columns = rows.Max(r => r.Yaws.Length);
        var sheet = Picture.Solid(columns * side, rows.Count * side, 105, 105, 105);
        for (int r = 0; r < rows.Count; r++)
        {
            var file = ModelFile.Read(Path.Combine(folder, rows[r].Model + ".amsh"));
            var skins = file.Materials.Select(m => Load(folder, m)).ToList();
            float[] all = file.Parts.SelectMany(p => p.Positions).ToArray();
            float Edge(int axis, bool low) { var v = all.Where((_, i) => i % 3 == axis); return low ? v.Min() : v.Max(); }
            Console.WriteLine(FormattableString.Invariant($"{rows[r].Model}: x {Edge(0, true):0.00}..{Edge(0, false):0.00} y {Edge(1, true):0.00}..{Edge(1, false):0.00} z {Edge(2, true):0.00}..{Edge(2, false):0.00}"));
            for (int c = 0; c < rows[r].Yaws.Length; c++)
                sheet.Paste(Render(file, skins, side, rows[r].Yaws[c], pitch), c * side, r * side, 0);
        }
        WritePng(output, sheet);
    }

    private static Skin Load(string folder, ModelFile.Material m)
    {
        Picture Get(string slot)
        {
            string name = m.Textures.FirstOrDefault(t => t.Slot == slot).File;
            if (name == null) return null;
            var t = TextureFile.Read(Path.Combine(folder, name));
            return BlockCodec.Decode(t.Data, 0, t.Width, t.Height, t.Format == (int)TextureKind.Dxt1 ? "DXT1" : "DXT5");
        }
        Picture colour = Get("_Albedo"), paint = Get("_ArmyPainter");
        if (colour == null) return new Skin { Colour = Get("_BaseColorMap"), Normal = Get("_NormalMap") };
        if (paint.W == colour.W && paint.H == colour.H)
        {
            var plain = colour;
            colour = plain.Map(i =>
            {
                float a = paint.P[i] / 255f, b = paint.P[i + 1] / 255f, d = paint.P[i + 2] / 255f, on = Math.Min(1, a + b + d), light = plain.Light(i) / Surface.PaintedLight;
                float On(int k) => plain.P[i + k] * (1 - on) + (Army[0][k] * a + Army[1][k] * b + Army[2][k] * d) * light;
                return (On(0), On(1), On(2), 255);
            });
        }
        return new Skin { Colour = colour, Normal = Get("_Normal") };
    }

    private static Picture Render(ModelFile file, List<Skin> skins, int side, float yaw, float pitch)
    {
        float y = yaw * MathF.PI / 180, x = -pitch * MathF.PI / 180;
        // to the viewer's space: right, up, towards the viewer. In a left-handed world -X is on the right when one looks at the front
        V3 right = new V3(-MathF.Cos(y), 0, MathF.Sin(y)), toward = new V3(MathF.Sin(y) * MathF.Cos(x), -MathF.Sin(x), MathF.Cos(y) * MathF.Cos(x)),
           up = new V3(MathF.Sin(y) * MathF.Sin(x), MathF.Cos(x), MathF.Cos(y) * MathF.Sin(x));
        V3 See(V3 v) => new V3(V3.Dot(v, right), V3.Dot(v, up), V3.Dot(v, toward));
        static V3 At(float[] a, uint i, int step = 3) => new V3(a[step * i], a[step * i + 1], a[step * i + 2]);
        V3 lo = new V3(1e9f, 1e9f, 1e9f), hi = lo * -1;
        foreach (var p in file.Parts)
            for (uint i = 0; i < p.VertexCount; i++)
            {
                var v = See(At(p.Positions, i));
                lo = new V3(Math.Min(lo.X, v.X), Math.Min(lo.Y, v.Y), 0);
                hi = new V3(Math.Max(hi.X, v.X), Math.Max(hi.Y, v.Y), 0);
            }
        float scale = 0.94f * side / Math.Max(hi.X - lo.X, hi.Y - lo.Y);
        V3 middle = (lo + hi) * 0.5f, lamp = new V3(-0.35f, 0.75f, 0.55f).Unit;
        var image = Picture.Solid(side, side, 105, 105, 105);
        var depth = new float[side * side];
        Array.Fill(depth, float.MinValue);
        foreach (var p in file.Parts)
            foreach (var (material, index) in p.Submeshes)
            {
                Picture colour = skins[material].Colour, normal = skins[material].Normal;
                for (int t = 0; t + 2 < index.Length; t += 3)
                {
                    uint ia = index[t], ib = index[t + 1], ic = index[t + 2];
                    V3 Screen(uint i) { var v = See(At(p.Positions, i)) - middle; return new V3(v.X * scale + side / 2f, side / 2f - v.Y * scale, v.Z); }
                    V3 a = Screen(ia), b = Screen(ib), c = Screen(ic);
                    float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                    if (area <= 1e-6f) continue;   // front faces run clockwise on the screen
                    int x0 = Math.Max(0, (int)Math.Min(a.X, Math.Min(b.X, c.X))), x1 = Math.Min(side - 1, (int)Math.Max(a.X, Math.Max(b.X, c.X)) + 1);
                    int y0 = Math.Max(0, (int)Math.Min(a.Y, Math.Min(b.Y, c.Y))), y1 = Math.Min(side - 1, (int)Math.Max(a.Y, Math.Max(b.Y, c.Y)) + 1);
                    for (int py = y0; py <= y1; py++)
                        for (int px = x0; px <= x1; px++)
                        {
                            float gx = px + 0.5f, gy = py + 0.5f, wb = ((gx - a.X) * (c.Y - a.Y) - (c.X - a.X) * (gy - a.Y)) / area, wc = ((b.X - a.X) * (gy - a.Y) - (gx - a.X) * (b.Y - a.Y)) / area, wa = 1 - wb - wc;
                            if (wa < 0 || wb < 0 || wc < 0) continue;
                            float z = wa * a.Z + wb * b.Z + wc * c.Z;
                            if (z <= depth[py * side + px]) continue;
                            depth[py * side + px] = z;
                            float u = wa * p.Uvs[2 * ia] + wb * p.Uvs[2 * ib] + wc * p.Uvs[2 * ic], v = wa * p.Uvs[2 * ia + 1] + wb * p.Uvs[2 * ib + 1] + wc * p.Uvs[2 * ic + 1];   // the files hold the bottom row first
                            int Texel(Picture q) => 4 * (Wrap(v, q.H) * q.W + Wrap(u, q.W));
                            V3 n = (At(p.Normals, ia) * wa + At(p.Normals, ib) * wb + At(p.Normals, ic) * wc).Unit, g = At(p.Tangents, ia, 4) * wa + At(p.Tangents, ib, 4) * wb + At(p.Tangents, ic, 4) * wc;
                            V3 f = V3.Cross(n, g) * p.Tangents[4 * ia + 3];
                            int tn = Texel(normal), tc = Texel(colour), at = 4 * (py * side + px);
                            float nx = normal.P[tn + 3] / 127.5f - 1, ny = normal.P[tn + 1] / 127.5f - 1, nz = MathF.Sqrt(Math.Max(0, 1 - nx * nx - ny * ny));
                            V3 s = See((g * nx + f * ny + n * nz).Unit);
                            float light = 0.45f + 1.0f * Math.Max(0, V3.Dot(s, lamp)) + 0.12f * Math.Max(0, s.Y);
                            for (int k = 0; k < 3; k++) image.P[at + k] = Picture.Byte(colour.P[tc + k] * light);
                        }
                }
            }
        return image;
    }

    private static int Wrap(float v, int size) => Math.Min(size - 1, (int)((v - MathF.Floor(v)) * size));

    private static void WritePng(string path, Picture p)
    {
        using var o = new BinaryWriter(File.Create(path));
        o.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        void Chunk(string tag, byte[] data)
        {
            byte[] Big(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
            var body = System.Text.Encoding.ASCII.GetBytes(tag).Concat(data).ToArray();
            uint crc = 0xFFFFFFFF;
            foreach (byte b in body) { crc ^= b; for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1; }
            o.Write(Big((uint)data.Length)); o.Write(body); o.Write(Big(~crc));
        }
        byte[] Size(int v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
        Chunk("IHDR", Size(p.W).Concat(Size(p.H)).Concat(new byte[] { 8, 2, 0, 0, 0 }).ToArray());
        var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, true))
            for (int y = 0; y < p.H; y++)
            {
                z.WriteByte(0);
                for (int x = 0; x < p.W; x++) z.Write(p.P, 4 * (y * p.W + x), 3);
            }
        Chunk("IDAT", raw.ToArray());
        Chunk("IEND", Array.Empty<byte>());
    }
}
