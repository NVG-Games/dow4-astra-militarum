using System;
using System.Collections.Generic;
using System.IO;

namespace AstraMilitarum.Import
{
    /// <summary>
    /// One old material in the terms Dawn of War IV uses. In its buildings the parts in army colours are neutral grey in the base picture, and a
    /// mask says how much of the first, second and third colour the shader puts on top; units get the same after their colours are baked in.
    /// </summary>
    internal sealed class Surface
    {
        /// <summary>Colour. Neutral grey, on average <see cref="PaintedLight"/>, wherever <see cref="Paint"/> is set.</summary>
        public Picture Base;
        /// <summary>R, G, B: share of the first, second and third army colour. Null: none.</summary>
        public Picture Paint;
        /// <summary>Tangent space, X in red, Y (up in the picture) in green.</summary>
        public Picture Normal;
        /// <summary>R metal, G ambient occlusion, B unused, A smoothness (the order of HDRP's mask map).</summary>
        public Picture Mask;
        /// <summary>Light the material gives off, or null.</summary>
        public Picture Glow;

        /// <summary>Brightness of the game's own buildings under army colours (sRGB), measured on their textures.</summary>
        public const float PaintedLight = 80f;
        /// <summary>Average brightness of bare concrete and metal. The game's own Guard building has 95, but the old concrete covers whole walls
        /// and roofs and looked white next to it (seen in the game).</summary>
        private const float BareLight = 72f;

        // ---- the first game ----------------------------------------------------------------------------------------------

        /// <summary>
        /// Dawn of War: picture.rsh, and picture_default.wtp with the army colours.
        /// <code>FOLDTPAT: DATAINFO (u32 width, height); DATAPTLD (u32 layer, u32 size, bytes); FOLDIMAG the picture without paint</code>
        /// Layers 0 to 3 are the shades of the first, second, trim and weapon colour, layer 5 is where the paint is worn off. The trim is gold on
        /// the Guard's buildings, so it stays as the picture has it. Pictures of 512 texels cover 20 m here: they are doubled and get grain and relief.
        /// </summary>
        public static Surface FromDow1(ArtSource art, string path, int detail)
        {
            var root = Chunk.Parse(art.Read(path + ".rsh"));
            var full = Picture.FromChunk(root.Find("FOLDSHRF/FOLDTXTR/FOLDIMAG") ?? throw new InvalidDataException($"{path} has no picture"));
            Picture bare = full, paint = null;
            byte[] team = art.TryRead(path + "_default.wtp");
            var pattern = team == null ? null : Chunk.Parse(team).Find("FOLDTPAT");
            var image = pattern?.Find("FOLDIMAG");
            if (image != null)
            {
                bare = Picture.FromChunk(image);
                var size = new ByteReader(pattern.Find("DATAINFO").Data);
                int w = size.I32(), h = size.I32();
                var layers = new byte[6][];
                foreach (var c in pattern.All("DATAPTLD"))
                {
                    var r = new ByteReader(c.Data);
                    int layer = r.I32(), bytes = r.Count(1);
                    if (layer >= 0 && layer < 6 && bytes == w * h) layers[layer] = c.Data;
                }
                if (w == bare.W && h == bare.H && full.W == w && full.H == h)
                {
                    float At(int layer, int i) => layers[layer] == null ? 0 : layers[layer][8 + i / 4];
                    paint = bare.Map(i =>
                    {
                        float a = At(0, i), b = At(1, i), trim = At(2, i), sum = a + b + trim + At(3, i), on = 255f - At(5, i);
                        return sum < 1 ? (0, 0, 0, 255) : (on * a / sum, on * b / sum, 0, 255);
                    });
                    var plain = bare;
                    bare = bare.Map(i =>
                    {
                        float trim = At(2, i), sum = At(0, i) + At(1, i) + trim + At(3, i), t = sum < 1 ? 0 : trim / sum * (1 - At(5, i) / 255f);
                        return (Mix(plain.P[i], full.P[i], t), Mix(plain.P[i + 1], full.P[i + 1], t), Mix(plain.P[i + 2], full.P[i + 2], t), 255);
                    });
                }
            }
            if (detail > 1)
            {
                bare = bare.Resize(bare.W * detail, bare.H * detail);
                paint = paint?.Resize(paint.W * detail, paint.H * detail);
            }
            var s = new Surface { Paint = paint };
            s.Base = Grain(Level(bare, paint), 5f);
            s.Normal = Relief(s.Base, 2.2f);
            var colour = s.Base;
            s.Mask = colour.Map(i =>
            {
                float on = paint == null ? 0 : (paint.P[i] + paint.P[i + 1]) / 255f, light = colour.Light(i);
                // unpainted parts of a painted picture are bare metal; a picture without paint is concrete
                float metal = paint == null ? 0 : (1 - on) * 110f, smooth = paint == null ? 30f : 45f + (1 - on) * 45f;
                return (metal, 255, 0, smooth + (light - BareLight) * 0.25f);
            });
            return s;
        }

        // ---- the second game ---------------------------------------------------------------------------------------------

        /// <summary>Dawn of War II: diffuseTex, teamTex (R first, G second colour), normalMap, specularTex, occlusionTex, emissiveTex.</summary>
        public static Surface FromDow2(ArtSource art, Dictionary<string, string> slots)
        {
            var colour = Load(art, slots, "diffuseTex") ?? Picture.Solid(64, 64, 128, 128, 128);
            Picture Same(string slot) => Load(art, slots, slot)?.Resize(colour.W, colour.H);
            Picture team = Same("teamTex"), normal = Same("normalMap"), shine = Same("specularTex"), shade = Same("occlusionTex"), glow = Same("emissiveTex");
            var s = new Surface { Normal = normal ?? Picture.Solid(colour.W, colour.H, 128, 128, 255) };
            if (team != null && Any(team, 0, 1))
                s.Paint = team.Map(i =>
                {
                    float a = team.P[i], b = team.P[i + 1], k = a + b > 255 ? 255f / (a + b) : 1f;
                    return (a * k, b * k, 0, 255);
                });
            if (glow != null && Any(glow, 0, 1, 2)) s.Glow = glow;
            s.Base = colour;
            s.Mask = colour.Map(i =>
            {
                float spec = shine == null ? 20f : shine.Light(i), ao = shade == null ? 255f : MathF.Min(255f, shade.Light(i) * 1.3f);
                return (MathF.Max(0, spec - 60f) * 3f, ao, 0, 50f + spec * 1.6f);
            });
            return s;
        }

        private static Picture Load(ArtSource art, Dictionary<string, string> slots, string slot)
        {
            if (!slots.TryGetValue(slot, out string path) || path.StartsWith("art/defaults/", StringComparison.Ordinal)) return null;
            byte[] b = art.TryRead(path + ".dds");
            if (b != null) return Picture.FromDds(b);
            b = art.TryRead(path + ".tga");
            return b == null ? null : Picture.FromTga(b);
        }

        private static bool Any(Picture p, params int[] channels)
        {
            for (int i = 0; i < p.P.Length; i += 4)
                foreach (int c in channels) if (p.P[i + c] > 8) return true;
            return false;
        }

        // ---- finishing ---------------------------------------------------------------------------------------------------

        private static float Mix(float a, float b, float t) => a + (b - a) * t;

        /// <summary>Brings the brightness to that of the game's buildings, apart for painted and bare parts, and takes the colour out of the
        /// painted ones.</summary>
        public static Picture Level(Picture p, Picture paint)
        {
            float On(int i) => paint == null ? 0 : MathF.Min(1f, (paint.P[i] + paint.P[i + 1] + paint.P[i + 2]) / 255f);
            double painted = 0, paintedShare = 0, bare = 0, bareShare = 0;
            for (int i = 0; i < p.P.Length; i += 4)
            {
                float on = On(i), l = p.Light(i);
                painted += on * l; paintedShare += on;
                if (l > 12) { bare += (1 - on) * l; bareShare += 1 - on; }   // unused black corners do not count
            }
            float kp = paintedShare < 16 ? 1 : (float)(PaintedLight * paintedShare / Math.Max(painted, 1)), kb = bareShare < 16 ? 1 : (float)(BareLight * bareShare / Math.Max(bare, 1));
            kb = Math.Clamp(kb, 0.35f, 1.4f);
            return p.Map(i =>
            {
                float on = On(i), grey = MathF.Min(p.Light(i) * kp, 190f);
                return (Mix(p.P[i] * kb, grey, on), Mix(p.P[i + 1] * kb, grey, on), Mix(p.P[i + 2] * kb, grey, on), 255);
            });
        }

        /// <summary>Fine noise that hides how coarse an enlarged picture is.</summary>
        private static Picture Grain(Picture p, float amount) => p.Map(i =>
        {
            uint h = (uint)(i / 4) * 2654435761u;
            h = (h ^ h >> 15) * 2246822519u;
            float n = 1f + ((h ^ h >> 13) % 1000 / 500f - 1f) * amount / 100f;
            return (p.P[i] * n, p.P[i + 1] * n, p.P[i + 2] * n, 255);
        });

        /// <summary>A normal map from brightness: the first game painted its rivets and seams, this lets light catch on them.</summary>
        private static Picture Relief(Picture p, float strength)
        {
            float H(int x, int y) => p.Light(4 * ((y & p.H - 1) * p.W + (x & p.W - 1))) / 255f;
            if ((p.W & p.W - 1) != 0 || (p.H & p.H - 1) != 0) return Picture.Solid(p.W, p.H, 128, 128, 255);
            return p.Map(i =>
            {
                int x = i / 4 % p.W, y = i / 4 / p.W;
                float dx = H(x + 1, y - 1) + 2 * H(x + 1, y) + H(x + 1, y + 1) - H(x - 1, y - 1) - 2 * H(x - 1, y) - H(x - 1, y + 1);
                float dy = H(x - 1, y - 1) + 2 * H(x, y - 1) + H(x + 1, y - 1) - H(x - 1, y + 1) - 2 * H(x, y + 1) - H(x + 1, y + 1);   // up in the picture
                var n = new V3(-dx * strength / 2, -dy * strength / 2, 1).Unit;
                return (n.X * 127.5f + 127.5f, n.Y * 127.5f + 127.5f, n.Z * 127.5f + 127.5f, 255);
            });
        }

        /// <summary>The base picture with army colours (0 to 1) put on, for units: their shader has no paint mask of this kind. Twice the colour,
        /// because the grey below it is half bright.</summary>
        public Picture Painted(V3 first, V3 second)
        {
            if (Paint == null) return Base;
            return Base.Map(i =>
            {
                float a = Paint.P[i] / 255f, b = Paint.P[i + 1] / 255f, bare = MathF.Max(0, 1 - a - b);
                float On(int c) => Base.P[i + c] * (bare + 2f * (a * first[c] + b * second[c]));
                return (On(0), On(1), On(2), 255);
            });
        }

        /// <summary>Brighter and with a cast, outside the army colours. Bright parts keep their drawing: they are pressed together, not cut off.</summary>
        public Surface Tinted(float gain, V3 cast)
        {
            var old = Base;
            Base = old.Map(i =>
            {
                float on = Paint == null ? 0 : MathF.Min(1f, (Paint.P[i] + Paint.P[i + 1]) / 255f);
                float Lift(int c) { float v = old.P[i + c] / 255f, g = v * gain * cast[c]; return 255f * Mix(g / (1 + MathF.Max(0, g - v)), v * MathF.Min(gain, 1.5f), on); }
                return (Lift(0), Lift(1), Lift(2), 255);
            });
            return this;
        }

        /// <summary>Normal map in the layout both shaders read: X in alpha, Y in green, red full.</summary>
        public Picture PackedNormal() => Normal.Map(i => (255, Normal.P[i + 1], 255, Normal.P[i]));

        public static Picture Channel(Picture p, int c) => p.Map(i => (p.P[i + c], p.P[i + c], p.P[i + c], 255));
    }

    /// <summary>Several surfaces in one square picture, for units: their renderers take a single material.</summary>
    internal sealed class Atlas
    {
        private const int Pad = 8;
        private readonly Dictionary<string, (int X, int Y, int W, int H)> _cells = new Dictionary<string, (int, int, int, int)>(StringComparer.Ordinal);
        private readonly int _size;
        public readonly Picture Colour, Normal, Mask;

        public Atlas(List<(string Name, Surface Surface)> surfaces, V3 first, V3 second, int largest)
        {
            surfaces.Sort((a, b) => b.Surface.Base.H != a.Surface.Base.H ? b.Surface.Base.H.CompareTo(a.Surface.Base.H) : string.CompareOrdinal(a.Name, b.Name));
            float shrink = 1f;
            for (_size = 256; !Fits(surfaces, _size, shrink); _size *= 2)
                if (_size >= largest) { _size = 128; shrink /= 2; }   // all at half size rather than a bigger atlas
            Colour = Picture.Solid(_size, _size, 90, 88, 84);
            Normal = Picture.Solid(_size, _size, 255, 128, 255, 128);
            Mask = Picture.Solid(_size, _size, 0, 255, 0, 60);
            foreach (var (name, s) in surfaces)
            {
                var c = _cells[name];
                Colour.Paste(s.Painted(first, second).Resize(c.W, c.H), c.X, c.Y, Pad);
                Normal.Paste(s.PackedNormal().Resize(c.W, c.H), c.X, c.Y, Pad);
                Mask.Paste(s.Mask.Resize(c.W, c.H), c.X, c.Y, Pad);
            }
        }

        /// <summary>Rows of equal height, tallest first.</summary>
        private bool Fits(List<(string Name, Surface Surface)> surfaces, int size, float shrink)
        {
            int x = 0, y = 0, row = 0;
            foreach (var (name, s) in surfaces)
            {
                int w = Math.Max(16, (int)(s.Base.W * shrink)), h = Math.Max(16, (int)(s.Base.H * shrink));
                // a picture as large as the atlas has no room for a border and needs none
                int bw = w == size ? w : w + 2 * Pad, bh = h == size ? h : h + 2 * Pad;
                if (bw > size || bh > size) return false;
                if (x + bw > size) { x = 0; y += row; row = 0; }
                if (y + bh > size) return false;
                _cells[name] = (x + (bw - w) / 2, y + (bh - h) / 2, w, h);
                x += bw;
                row = Math.Max(row, bh);
            }
            return true;
        }

        /// <summary>Where a point of a surface lies in the atlas; u and v (from the top) are 0 to 1.</summary>
        public (float U, float V) Place(string name, float u, float v)
        {
            var c = _cells[name];
            return ((c.X + u * c.W) / _size, (c.Y + v * c.H) / _size);
        }
    }
}
