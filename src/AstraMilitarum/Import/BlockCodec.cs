using System;
using System.IO;

namespace AstraMilitarum.Import
{
    /// <summary>Block-compressed pictures (4x4 texels): reads DXT1, DXT3 and DXT5, writes DXT1, DXT5 and BC4 with their mip chain.</summary>
    internal static class BlockCodec
    {
        // ---- decode ------------------------------------------------------------------------------------------------------

        public static Picture Decode(byte[] b, int at, int w, int h, string code)
        {
            int size = code switch { "DXT1" => 8, "DXT3" => 16, "DXT5" => 16, _ => throw new InvalidDataException($"picture format {code} is not supported") };
            var p = new Picture(w, h);
            if (at + (long)((w + 3) / 4) * ((h + 3) / 4) * size > b.Length) throw new InvalidDataException("the picture is cut short");
            var c = new int[12];
            var a = new int[8];
            for (int y = 0; y < h; y += 4)
                for (int x = 0; x < w; x += 4, at += size)
                {
                    int colour = at + size - 8;
                    int c0 = BitConverter.ToUInt16(b, colour), c1 = BitConverter.ToUInt16(b, colour + 2);
                    uint bits = BitConverter.ToUInt32(b, colour + 4);
                    Unpack(c0, c, 0); Unpack(c1, c, 3);
                    bool four = size == 16 || c0 > c1;
                    for (int k = 0; k < 3; k++)
                    {
                        c[6 + k] = four ? (2 * c[k] + c[3 + k]) / 3 : (c[k] + c[3 + k]) / 2;
                        c[9 + k] = four ? (c[k] + 2 * c[3 + k]) / 3 : 0;
                    }
                    ulong alpha = size == 16 ? BitConverter.ToUInt64(b, at) : 0;
                    if (code == "DXT5") { AlphaSteps((int)(alpha & 255), (int)(alpha >> 8 & 255), a); alpha >>= 16; }
                    for (int i = 0; i < 16; i++)
                    {
                        int px = x + (i & 3), py = y + (i >> 2), k = 3 * (int)(bits >> (2 * i) & 3);
                        if (px >= w || py >= h) continue;
                        int t = 4 * (py * w + px);
                        p.P[t] = (byte)c[k]; p.P[t + 1] = (byte)c[k + 1]; p.P[t + 2] = (byte)c[k + 2];
                        p.P[t + 3] = code switch
                        {
                            "DXT1" => (byte)(!four && k == 9 ? 0 : 255),
                            "DXT3" => (byte)((alpha >> (4 * i) & 15) * 17),
                            _ => (byte)a[(int)(alpha >> (3 * i) & 7)],
                        };
                    }
                }
            return p;
        }

        private static void Unpack(int c, int[] to, int at)
        {
            int r = c >> 11 & 31, g = c >> 5 & 63, b = c & 31;
            to[at] = r << 3 | r >> 2; to[at + 1] = g << 2 | g >> 4; to[at + 2] = b << 3 | b >> 2;
        }

        private static void AlphaSteps(int a0, int a1, int[] a)
        {
            a[0] = a0; a[1] = a1;
            if (a0 > a1) for (int i = 1; i < 7; i++) a[i + 1] = ((7 - i) * a0 + i * a1) / 7;
            else
            {
                for (int i = 1; i < 5; i++) a[i + 1] = ((5 - i) * a0 + i * a1) / 5;
                a[6] = 0; a[7] = 255;
            }
        }

        // ---- encode ------------------------------------------------------------------------------------------------------

        /// <summary>The picture and all smaller copies down to 1x1. Sides must be powers of two. Rows are written bottom first, as Unity
        /// stores them.</summary>
        public static byte[] Encode(Picture p, TextureKind kind, out int mips)
        {
            if ((p.W & (p.W - 1)) != 0 || (p.H & (p.H - 1)) != 0) throw new ArgumentException($"{p.W}x{p.H} is not a power of two");
            var o = new MemoryStream();
            p = p.FlipRows();
            for (mips = 1; ; mips++)
            {
                EncodeLevel(p, kind, o);
                if (p.W == 1 && p.H == 1) return o.ToArray();
                p = Half(p);
            }
        }

        private static Picture Half(Picture p)
        {
            var d = new Picture(Math.Max(1, p.W / 2), Math.Max(1, p.H / 2));
            int sx = p.W > 1 ? 1 : 0, sy = p.H > 1 ? 1 : 0;
            for (int y = 0; y < d.H; y++)
                for (int x = 0; x < d.W; x++)
                {
                    int a = 4 * ((y << sy) * p.W + (x << sx)), b = a + 4 * sx, c = a + 4 * p.W * sy, e = c + 4 * sx, t = 4 * (y * d.W + x);
                    for (int k = 0; k < 4; k++) d.P[t + k] = (byte)((p.P[a + k] + p.P[b + k] + p.P[c + k] + p.P[e + k] + 2) >> 2);
                }
            return d;
        }

        private static void EncodeLevel(Picture p, TextureKind kind, Stream o)
        {
            var t = new byte[64];
            var block = new byte[16];
            for (int y = 0; y < p.H; y += 4)
                for (int x = 0; x < p.W; x += 4)
                {
                    for (int i = 0; i < 16; i++)
                        Buffer.BlockCopy(p.P, 4 * (Math.Min(y + (i >> 2), p.H - 1) * p.W + Math.Min(x + (i & 3), p.W - 1)), t, 4 * i, 4);
                    switch (kind)
                    {
                        case TextureKind.Dxt1: ColourBlock(t, block, 0); o.Write(block, 0, 8); break;
                        case TextureKind.Bc4: ScalarBlock(t, 0, block, 0); o.Write(block, 0, 8); break;
                        case TextureKind.Dxt5: ScalarBlock(t, 3, block, 0); ColourBlock(t, block, 8); o.Write(block, 0, 16); break;
                    }
                }
        }

        private static void ScalarBlock(byte[] t, int channel, byte[] to, int at)
        {
            int lo = 255, hi = 0;
            for (int i = 0; i < 16; i++) { int v = t[4 * i + channel]; if (v < lo) lo = v; if (v > hi) hi = v; }
            ulong bits = 0;
            if (hi > lo)
            {
                Span<int> steps = stackalloc int[8];
                steps[0] = hi; steps[1] = lo;
                for (int i = 1; i < 7; i++) steps[i + 1] = ((7 - i) * hi + i * lo) / 7;
                for (int i = 0; i < 16; i++)
                {
                    int v = t[4 * i + channel], best = 0, error = int.MaxValue;
                    for (int k = 0; k < 8; k++) { int e = Math.Abs(steps[k] - v); if (e < error) { error = e; best = k; } }
                    bits |= (ulong)best << (3 * i);
                }
            }
            to[at] = (byte)hi; to[at + 1] = (byte)lo;
            for (int i = 0; i < 6; i++) to[at + 2 + i] = (byte)(bits >> (8 * i));
        }

        /// <summary>Colours on the line of largest spread through their mean, then one least-squares fit of the two ends.</summary>
        private static void ColourBlock(byte[] t, byte[] to, int at)
        {
            float mr = 0, mg = 0, mb = 0;
            for (int i = 0; i < 64; i += 4) { mr += t[i]; mg += t[i + 1]; mb += t[i + 2]; }
            mr /= 16; mg /= 16; mb /= 16;
            float rr = 0, rg = 0, rb = 0, gg = 0, gb = 0, bb = 0;
            for (int i = 0; i < 64; i += 4)
            {
                float r = t[i] - mr, g = t[i + 1] - mg, b = t[i + 2] - mb;
                rr += r * r; rg += r * g; rb += r * b; gg += g * g; gb += g * b; bb += b * b;
            }
            float ax = 0.6f, ay = 0.7f, az = 0.4f;
            for (int k = 0; k < 6; k++)
            {
                float x = rr * ax + rg * ay + rb * az, y = rg * ax + gg * ay + gb * az, z = rb * ax + gb * ay + bb * az, n = MathF.Sqrt(x * x + y * y + z * z);
                if (n < 1e-6f) break;
                ax = x / n; ay = y / n; az = z / n;
            }
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i < 64; i += 4)
            {
                float d = (t[i] - mr) * ax + (t[i + 1] - mg) * ay + (t[i + 2] - mb) * az;
                if (d < lo) lo = d;
                if (d > hi) hi = d;
            }
            int c0 = Pack(mr + ax * hi, mg + ay * hi, mb + az * hi), c1 = Pack(mr + ax * lo, mg + ay * lo, mb + az * lo);
            uint bits = Indices(t, ref c0, ref c1, out float error);
            if (error > 0 && Refit(t, bits, out int d0, out int d1))
            {
                uint again = Indices(t, ref d0, ref d1, out float better);
                if (better < error) { c0 = d0; c1 = d1; bits = again; }
            }
            to[at] = (byte)c0; to[at + 1] = (byte)(c0 >> 8); to[at + 2] = (byte)c1; to[at + 3] = (byte)(c1 >> 8);
            for (int i = 0; i < 4; i++) to[at + 4 + i] = (byte)(bits >> (8 * i));
        }

        private static int Pack(float r, float g, float b)
        {
            int Fit(float v, int top) => Math.Clamp((int)(v * top / 255f + 0.5f), 0, top);
            return Fit(r, 31) << 11 | Fit(g, 63) << 5 | Fit(b, 31);
        }

        /// <summary>Best of the four colours for each texel. Orders the ends so that the block has four colours, never three and black.</summary>
        private static uint Indices(byte[] t, ref int c0, ref int c1, out float error)
        {
            if (c0 < c1) (c0, c1) = (c1, c0);
            var c = new int[12];
            Unpack(c0, c, 0); Unpack(c1, c, 3);
            for (int k = 0; k < 3; k++) { c[6 + k] = (2 * c[k] + c[3 + k]) / 3; c[9 + k] = (c[k] + 2 * c[3 + k]) / 3; }
            uint bits = 0;
            long sum = 0;
            int last = c0 == c1 ? 1 : 4;   // equal ends: only colour 0 is safe
            for (int i = 0; i < 16; i++)
            {
                int best = 0, least = int.MaxValue;
                for (int k = 0; k < last; k++)
                {
                    int r = c[3 * k] - t[4 * i], g = c[3 * k + 1] - t[4 * i + 1], b = c[3 * k + 2] - t[4 * i + 2], e = 2 * r * r + 4 * g * g + b * b;
                    if (e < least) { least = e; best = k; }
                }
                bits |= (uint)best << (2 * i);
                sum += least;
            }
            error = sum;
            return bits;
        }

        private static bool Refit(byte[] t, uint bits, out int c0, out int c1)
        {
            float aa = 0, ab = 0, bb = 0;
            Span<float> x = stackalloc float[3], y = stackalloc float[3];
            for (int i = 0; i < 16; i++)
            {
                float a = (bits >> (2 * i) & 3) switch { 0 => 1f, 1 => 0f, 2 => 2f / 3f, _ => 1f / 3f }, b = 1 - a;
                aa += a * a; ab += a * b; bb += b * b;
                for (int k = 0; k < 3; k++) { x[k] += a * t[4 * i + k]; y[k] += b * t[4 * i + k]; }
            }
            float det = aa * bb - ab * ab;
            c0 = c1 = 0;
            if (MathF.Abs(det) < 1e-4f) return false;
            float d = 1f / det;
            c0 = Pack((bb * x[0] - ab * y[0]) * d, (bb * x[1] - ab * y[1]) * d, (bb * x[2] - ab * y[2]) * d);
            c1 = Pack((aa * y[0] - ab * x[0]) * d, (aa * y[1] - ab * x[1]) * d, (aa * y[2] - ab * x[2]) * d);
            return true;
        }
    }

    /// <summary>The numbers are Unity's TextureFormat values.</summary>
    internal enum TextureKind { Rgba = 4, Dxt1 = 10, Dxt5 = 12, Bc4 = 26 }
}
