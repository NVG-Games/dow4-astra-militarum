using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using AstraMilitarum.Import;
using AstraMilitarum.Models;

/// <summary>Contact sheets of converted models as PNG, so that a recipe can be checked without the game.</summary>
internal static class Preview
{
    /// <summary>Each model is one row, one picture per yaw; yaw 0 looks at its front (+Z).</summary>
    public static void Models(string folder, string output, int side, float pitch, List<(string Model, float[] Yaws)> rows)
    {
        var sheet = Picture.Solid(rows.Max(r => r.Yaws.Length) * side, rows.Count * side, 105, 105, 105);
        V3 lamp = new V3(-0.35f, 0.75f, 0.55f).Unit;
        for (int r = 0; r < rows.Count; r++)
        {
            var model = new Portrait(folder, rows[r].Model);
            var (lo, hi) = model.Bounds();
            Console.WriteLine($"{rows[r].Model}: {lo} .. {hi}");
            for (int c = 0; c < rows[r].Yaws.Length; c++)
                Over(sheet, model.Draw(side, side, rows[r].Yaws[c], pitch, 1, 0.5f, 0.5f, (t, n) => t * (0.45f + MathF.Max(0, V3.Dot(n, lamp)) + 0.12f * MathF.Max(0, n.Y))), c * side, r * side);
        }
        WritePng(output, sheet);
    }

    /// <summary>All card pictures of a folder, side by side.</summary>
    public static void Cards(string folder, string output)
    {
        var cards = Directory.GetFiles(folder, "card_*.atex").OrderBy(f => f, StringComparer.Ordinal).Select(f => (Name: Path.GetFileNameWithoutExtension(f), T: TextureFile.Read(f))).ToList();
        int columns = 12, w = cards.Max(c => c.T.Width) + 6, h = cards.Max(c => c.T.Height) + 6;
        var sheet = Picture.Solid(columns * w, (cards.Count + columns - 1) / columns * h, 60, 20, 60);
        for (int i = 0; i < cards.Count; i++)
        {
            var p = new Picture(cards[i].T.Width, cards[i].T.Height);
            Buffer.BlockCopy(cards[i].T.Data, 0, p.P, 0, p.P.Length);
            Over(sheet, p.FlipRows(), i % columns * w, i / columns * h);
            Console.WriteLine($"{i}: {cards[i].Name} {p.W}x{p.H}");
        }
        WritePng(output, sheet);
    }

    private static void Over(Picture on, Picture p, int x, int y)
    {
        for (int py = 0; py < p.H; py++)
            for (int px = 0; px < p.W; px++)
                if (p.P[4 * (py * p.W + px) + 3] > 0) Buffer.BlockCopy(p.P, 4 * (py * p.W + px), on.P, 4 * ((y + py) * on.W + x + px), 4);
    }

    private static void WritePng(string path, Picture p)
    {
        using var o = new BinaryWriter(File.Create(path));
        o.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        static byte[] Big(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
        void Chunk(string tag, byte[] data)
        {
            var body = System.Text.Encoding.ASCII.GetBytes(tag).Concat(data).ToArray();
            uint crc = 0xFFFFFFFF;
            foreach (byte b in body) { crc ^= b; for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1; }
            o.Write(Big((uint)data.Length)); o.Write(body); o.Write(Big(~crc));
        }
        Chunk("IHDR", Big((uint)p.W).Concat(Big((uint)p.H)).Concat(new byte[] { 8, 2, 0, 0, 0 }).ToArray());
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
