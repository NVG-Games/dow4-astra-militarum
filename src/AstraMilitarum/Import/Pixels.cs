using System;
using System.IO;
using System.Text;

namespace AstraMilitarum.Import
{
    /// <summary>An 8-bit RGBA picture, top row first.</summary>
    internal sealed class Picture
    {
        public const int MaxSide = 8192;
        public readonly int W, H;
        public readonly byte[] P;

        public Picture(int w, int h)
        {
            if (w < 1 || h < 1 || w > MaxSide || h > MaxSide) throw new InvalidDataException($"picture size {w}x{h}");
            W = w; H = h; P = new byte[4 * w * h];
        }

        public static Picture Solid(int w, int h, byte r, byte g, byte b, byte a = 255)
        {
            var p = new Picture(w, h);
            for (int i = 0; i < p.P.Length; i += 4) { p.P[i] = r; p.P[i + 1] = g; p.P[i + 2] = b; p.P[i + 3] = a; }
            return p;
        }

        /// <summary>Builds a picture of the same size texel by texel; the function gets the byte offset of the texel.</summary>
        public Picture Map(Func<int, (float R, float G, float B, float A)> f)
        {
            var d = new Picture(W, H);
            for (int i = 0; i < P.Length; i += 4)
            {
                var (r, g, b, a) = f(i);
                d.P[i] = Byte(r); d.P[i + 1] = Byte(g); d.P[i + 2] = Byte(b); d.P[i + 3] = Byte(a);
            }
            return d;
        }

        public static byte Byte(float v) => v <= 0f ? (byte)0 : v >= 255f ? (byte)255 : (byte)(v + 0.5f);

        /// <summary>Brightness of the texel at a byte offset, 0 to 255.</summary>
        public float Light(int i) => 0.299f * P[i] + 0.587f * P[i + 1] + 0.114f * P[i + 2];

        public Picture FlipRows()
        {
            var d = new Picture(W, H);
            for (int y = 0; y < H; y++) Buffer.BlockCopy(P, 4 * W * y, d.P, 4 * W * (H - 1 - y), 4 * W);
            return d;
        }

        /// <summary>Other size: averages when it shrinks, smooth curves (Catmull-Rom) when it grows. The picture repeats at its edges.</summary>
        public Picture Resize(int w, int h)
        {
            if (w == W && h == H) return this;
            var d = new Picture(w, h);
            var (xi, xw, xn) = Kernel(W, w);
            var (yi, yw, yn) = Kernel(H, h);
            var rows = new float[4 * w * H];   // across first, then down
            for (int y = 0; y < H; y++)
                for (int x = 0; x < w; x++)
                    for (int k = 0; k < xn; k++)
                    {
                        float f = xw[x * xn + k];
                        if (f == 0) continue;
                        int s = 4 * (y * W + xi[x * xn + k]), t = 4 * (y * w + x);
                        for (int c = 0; c < 4; c++) rows[t + c] += f * P[s + c];
                    }
            var line = new float[4 * w];
            for (int y = 0; y < h; y++)
            {
                Array.Clear(line, 0, line.Length);
                for (int k = 0; k < yn; k++)
                {
                    float f = yw[y * yn + k];
                    if (f == 0) continue;
                    int s = 4 * w * yi[y * yn + k];
                    for (int x = 0; x < line.Length; x++) line[x] += f * rows[s + x];
                }
                for (int x = 0; x < line.Length; x++) d.P[4 * w * y + x] = Byte(line[x]);
            }
            return d;
        }

        private static (int[] Index, float[] Weight, int Taps) Kernel(int from, int to)
        {
            float step = (float)from / to;
            int taps = step > 1 ? (int)MathF.Ceiling(step) + 1 : 4;
            int[] index = new int[to * taps];
            float[] weight = new float[to * taps];
            for (int i = 0; i < to; i++)
            {
                float sum = 0;
                int first = step > 1 ? (int)MathF.Floor(i * step) : (int)MathF.Floor((i + 0.5f) * step - 0.5f) - 1;
                for (int k = 0; k < taps; k++)
                {
                    float w;
                    if (step > 1) w = MathF.Max(0, MathF.Min((i + 1) * step, first + k + 1) - MathF.Max(i * step, first + k));
                    else
                    {
                        float x = MathF.Abs((i + 0.5f) * step - 0.5f - (first + k));
                        w = x < 1 ? 1.5f * x * x * x - 2.5f * x * x + 1 : x < 2 ? -0.5f * x * x * x + 2.5f * x * x - 4 * x + 2 : 0;
                    }
                    index[i * taps + k] = ((first + k) % from + from) % from;
                    weight[i * taps + k] = w;
                    sum += w;
                }
                for (int k = 0; k < taps; k++) weight[i * taps + k] /= sum;
            }
            return (index, weight, taps);
        }

        /// <summary>Copies a picture in at (x, y) with a border of <paramref name="pad"/> texels that repeats it, so that neighbours in an
        /// atlas do not bleed into it.</summary>
        public void Paste(Picture s, int x, int y, int pad)
        {
            for (int dy = -pad; dy < s.H + pad; dy++)
            {
                int ty = y + dy;
                if (ty < 0 || ty >= H) continue;
                int sy = (dy % s.H + s.H) % s.H;
                for (int dx = -pad; dx < s.W + pad; dx++)
                {
                    int tx = x + dx;
                    if (tx < 0 || tx >= W) continue;
                    Buffer.BlockCopy(s.P, 4 * (sy * s.W + (dx % s.W + s.W) % s.W), P, 4 * (ty * W + tx), 4);
                }
            }
        }

        // ---- file formats of the old games -------------------------------------------------------------------------------

        /// <summary>The first (largest) image of a DDS file: DXT1, DXT3, DXT5 or plain 24/32-bit.</summary>
        public static Picture FromDds(byte[] b)
        {
            if (b.Length < 128 || Encoding.ASCII.GetString(b, 0, 4) != "DDS ") throw new InvalidDataException("not a DDS picture");
            int h = BitConverter.ToInt32(b, 12), w = BitConverter.ToInt32(b, 16), bits = BitConverter.ToInt32(b, 88);
            bool packed = (BitConverter.ToInt32(b, 80) & 4) != 0;
            string code = Encoding.ASCII.GetString(b, 84, 4);
            if (packed) return BlockCodec.Decode(b, 128, w, h, code);
            var p = new Picture(w, h);
            int step = bits / 8;
            if (step < 1 || step > 4 || 128 + (long)step * w * h > b.Length) throw new InvalidDataException($"DDS with {bits} bits");
            int Shift(int at) { uint m = BitConverter.ToUInt32(b, at); return m == 0 ? -1 : System.Numerics.BitOperations.TrailingZeroCount(m) / 8; }
            int r = Shift(92), g = Shift(96), bl = Shift(100), a = Shift(104);
            for (int i = 0, s = 128; i < p.P.Length; i += 4, s += step)
            {
                p.P[i] = b[s + Math.Max(r, 0)];
                p.P[i + 1] = b[s + Math.Max(g < 0 ? r : g, 0)];
                p.P[i + 2] = b[s + Math.Max(bl < 0 ? r : bl, 0)];
                p.P[i + 3] = a < 0 || a >= step ? (byte)255 : b[s + a];
            }
            return p;
        }

        /// <summary>TGA, plain or run-length packed: 8-bit grey, 24 or 32-bit colour.</summary>
        public static Picture FromTga(byte[] b)
        {
            int type = b[2], w = BitConverter.ToUInt16(b, 12), h = BitConverter.ToUInt16(b, 14), step = b[16] / 8, at = 18 + b[0];
            if (b[1] != 0 || (type & ~8) is not (2 or 3) || step is not (1 or 3 or 4)) throw new InvalidDataException($"TGA type {type} with {b[16]} bits");
            var p = new Picture(w, h);
            bool top = (b[17] & 0x20) != 0;
            int run = 0;
            bool repeat = false;
            for (int i = 0; i < w * h; i++)
            {
                if ((type & 8) != 0 && run == 0) { repeat = (b[at] & 128) != 0; run = (b[at++] & 127) + 1; }
                int t = 4 * ((top ? i / w : h - 1 - i / w) * w + i % w);
                p.P[t] = b[at + (step == 1 ? 0 : 2)]; p.P[t + 1] = b[at + (step == 1 ? 0 : 1)]; p.P[t + 2] = b[at];
                p.P[t + 3] = step == 4 ? b[at + 3] : (byte)255;
                if ((type & 8) == 0) at += step;
                else if (--run == 0 || !repeat) at += step;
            }
            return p;
        }

        /// <summary>FOLDIMAG of the first game: DATAATTR (u32 kind, width, height, mips), DATADATA with the largest image first.</summary>
        public static Picture FromChunk(Chunk image)
        {
            var a = new ByteReader(image.Find("DATAATTR").Data);
            byte[] d = image.Find("DATADATA").Data;
            int kind = a.I32(), w = a.I32(), h = a.I32();
            switch (kind)
            {
                case 8: return BlockCodec.Decode(d, 0, w, h, "DXT1");
                case 10: return BlockCodec.Decode(d, 0, w, h, "DXT3");
                case 11: return BlockCodec.Decode(d, 0, w, h, "DXT5");
                case 0:
                    var p = new Picture(w, h);
                    if (d.Length < p.P.Length) throw new InvalidDataException("the picture is cut short");
                    for (int i = 0; i < p.P.Length; i += 4) { p.P[i] = d[i + 2]; p.P[i + 1] = d[i + 1]; p.P[i + 2] = d[i]; p.P[i + 3] = d[i + 3]; }
                    return p;
                default: throw new InvalidDataException($"picture kind {kind} is unknown");
            }
        }
    }
}
