using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AstraMilitarum.Models;

namespace AstraMilitarum.Import
{
    /// <summary>Draws a converted model with the processor: the unit cards of the mod's new units, and the previews of tools/importer.</summary>
    internal sealed class Portrait
    {
        /// <summary>The mod's default army colours, for buildings.</summary>
        private static readonly V3[] Army = { new V3(74, 85, 50), new V3(154, 142, 116), new V3(35, 31, 32) };

        private sealed class Skin { public Picture Colour, Normal; }

        private readonly ModelFile _file;
        private readonly List<Skin> _skins;

        public Portrait(string folder, string model)
        {
            _file = ModelFile.Read(Path.Combine(folder, model + ".amsh"));
            _skins = _file.Materials.Select(m => Load(folder, m)).ToList();
        }

        public (V3 Min, V3 Max) Bounds()
        {
            V3 lo = new V3(1e9f, 1e9f, 1e9f), hi = lo * -1;
            foreach (var p in _file.Parts) for (uint i = 0; i < p.VertexCount; i++) Grow(ref lo, ref hi, At(p.Positions, i));
            return (lo, hi);
        }

        private static void Grow(ref V3 lo, ref V3 hi, V3 v)
        {
            lo = new V3(MathF.Min(lo.X, v.X), MathF.Min(lo.Y, v.Y), MathF.Min(lo.Z, v.Z));
            hi = new V3(MathF.Max(hi.X, v.X), MathF.Max(hi.Y, v.Y), MathF.Max(hi.Z, v.Z));
        }

        private static V3 At(float[] a, uint i, int step = 3) => new V3(a[step * i], a[step * i + 1], a[step * i + 2]);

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
                    float a = paint.P[i] / 255f, b = paint.P[i + 1] / 255f, d = paint.P[i + 2] / 255f, on = MathF.Min(1, a + b + d), light = plain.Light(i) / Surface.PaintedLight;
                    float On(int k) => plain.P[i + k] * (1 - on) + (Army[0][k] * a + Army[1][k] * b + Army[2][k] * d) * light;
                    return (On(0), On(1), On(2), 255);
                });
            }
            return new Skin { Colour = colour, Normal = Get("_Normal") };
        }

        /// <summary>One picture. Yaw 0 looks at the front (+Z), pitch is the height of the eye in degrees. The shader gets the colour of a texel
        /// and the direction its surface faces (right, up, towards the viewer). What the model does not cover has alpha 0.</summary>
        /// <param name="zoom">1 fits the model into the picture; more cuts it.</param>
        /// <param name="aimX">Where the middle of the picture lies in the model's outline, 0 (left, bottom) to 1.</param>
        public Picture Draw(int width, int height, float yaw, float pitch, float zoom, float aimX, float aimY, Func<V3, V3, V3> shade, Func<V3, bool> without = null)
        {
            float y = yaw * MathF.PI / 180, x = -pitch * MathF.PI / 180;
            // in a left-handed world -X is on the right when one looks at the front
            V3 right = new V3(-MathF.Cos(y), 0, MathF.Sin(y)), toward = new V3(MathF.Sin(y) * MathF.Cos(x), -MathF.Sin(x), MathF.Cos(y) * MathF.Cos(x)),
               up = new V3(MathF.Sin(y) * MathF.Sin(x), MathF.Cos(x), MathF.Cos(y) * MathF.Sin(x));
            V3 See(V3 v) => new V3(V3.Dot(v, right), V3.Dot(v, up), V3.Dot(v, toward));
            V3 lo = new V3(1e9f, 1e9f, 1e9f), hi = lo * -1;
            foreach (var p in _file.Parts) for (uint i = 0; i < p.VertexCount; i++) if (without == null || !without(At(p.Positions, i))) Grow(ref lo, ref hi, See(At(p.Positions, i)));
            float scale = zoom * 0.94f * MathF.Min(width / (hi.X - lo.X), height / (hi.Y - lo.Y)), cx = lo.X + (hi.X - lo.X) * aimX, cy = lo.Y + (hi.Y - lo.Y) * aimY;
            var image = new Picture(width, height);
            var depth = new float[width * height];
            Array.Fill(depth, float.MinValue);
            foreach (var p in _file.Parts)
                foreach (var (material, index) in p.Submeshes)
                {
                    Picture colour = _skins[material].Colour, normal = _skins[material].Normal;
                    for (int t = 0; t + 2 < index.Length; t += 3)
                    {
                        uint ia = index[t], ib = index[t + 1], ic = index[t + 2];
                        if (without != null && without(At(p.Positions, ia))) continue;
                        V3 Screen(uint i) { var v = See(At(p.Positions, i)); return new V3((v.X - cx) * scale + width / 2f, height / 2f - (v.Y - cy) * scale, v.Z); }
                        V3 a = Screen(ia), b = Screen(ib), c = Screen(ic);
                        float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                        if (area <= 1e-6f) continue;   // front faces run clockwise on the screen
                        int x0 = Math.Max(0, (int)MathF.Min(a.X, MathF.Min(b.X, c.X))), x1 = Math.Min(width - 1, (int)MathF.Max(a.X, MathF.Max(b.X, c.X)) + 1);
                        int y0 = Math.Max(0, (int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y))), y1 = Math.Min(height - 1, (int)MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) + 1);
                        for (int py = y0; py <= y1; py++)
                            for (int px = x0; px <= x1; px++)
                            {
                                float gx = px + 0.5f, gy = py + 0.5f, wb = ((gx - a.X) * (c.Y - a.Y) - (c.X - a.X) * (gy - a.Y)) / area, wc = ((b.X - a.X) * (gy - a.Y) - (gx - a.X) * (b.Y - a.Y)) / area, wa = 1 - wb - wc;
                                if (wa < 0 || wb < 0 || wc < 0) continue;
                                float z = wa * a.Z + wb * b.Z + wc * c.Z;
                                if (z <= depth[py * width + px]) continue;
                                depth[py * width + px] = z;
                                float u = wa * p.Uvs[2 * ia] + wb * p.Uvs[2 * ib] + wc * p.Uvs[2 * ic], v = wa * p.Uvs[2 * ia + 1] + wb * p.Uvs[2 * ib + 1] + wc * p.Uvs[2 * ic + 1];   // the files hold the bottom row first
                                int Texel(Picture q) => 4 * (Wrap(v, q.H) * q.W + Wrap(u, q.W));
                                V3 n = (At(p.Normals, ia) * wa + At(p.Normals, ib) * wb + At(p.Normals, ic) * wc).Unit, g = At(p.Tangents, ia, 4) * wa + At(p.Tangents, ib, 4) * wb + At(p.Tangents, ic, 4) * wc;
                                V3 f = V3.Cross(n, g) * p.Tangents[4 * ia + 3];
                                int tn = Texel(normal), tc = Texel(colour), at = 4 * (py * width + px);
                                float nx = normal.P[tn + 3] / 127.5f - 1, ny = normal.P[tn + 1] / 127.5f - 1, nz = MathF.Sqrt(MathF.Max(0, 1 - nx * nx - ny * ny));
                                V3 lit = shade(new V3(colour.P[tc], colour.P[tc + 1], colour.P[tc + 2]), See((g * nx + f * ny + n * nz).Unit));
                                image.P[at] = Picture.Byte(lit.X); image.P[at + 1] = Picture.Byte(lit.Y); image.P[at + 2] = Picture.Byte(lit.Z); image.P[at + 3] = 255;
                            }
                    }
                }
            return image;
        }

        private static int Wrap(float v, int size) => Math.Min(size - 1, (int)((v - MathF.Floor(v)) * size));

        // ---- cards ---------------------------------------------------------------------------------------------------------

        /// <summary>How a model sits for its card.</summary>
        internal readonly struct Pose
        {
            public readonly float Yaw, Pitch, Zoom, X, Y;
            public Pose(float yaw, float pitch, float zoom, float x, float y) { Yaw = yaw; Pitch = pitch; Zoom = zoom; X = x; Y = y; }
        }

        /// <summary>A card in the manner of the game's own: near black behind, cold light from above, the glow of fire from below.</summary>
        public Picture Card(int width, int height, Pose pose, Func<V3, bool> without = null)
        {
            const int fine = 3;   // drawn larger, then averaged
            V3 cold = new V3(-0.25f, 0.85f, 0.45f).Unit, fire = new V3(-0.75f, -0.55f, 0.35f).Unit;
            var model = Draw(width * fine, height * fine, pose.Yaw, pose.Pitch, pose.Zoom, pose.X, pose.Y, (c, n) =>
            {
                float key = MathF.Max(0, V3.Dot(n, cold)), warm = MathF.Max(0, V3.Dot(n, fire)), edge = MathF.Pow(1 - MathF.Max(0, n.Z), 3);
                float r = c.X * (0.24f + 1.25f * key), g = c.Y * (0.25f + 1.25f * key), b = c.Z * (0.28f + 1.35f * key);
                float glow = warm * warm * 0.85f + edge * 0.2f * (n.X < 0 ? 1 : 0.2f);
                return new V3(r + (40 + c.X * 1.1f) * glow, g + (6 + c.Y * 0.25f) * glow, b + (3 + c.Z * 0.12f) * glow);
            }, without).Resize(width, height);
            return model.Map(i =>
            {
                int px = i / 4 % width, py = i / 4 / width;
                uint h = (uint)(i / 4) * 2654435761u;
                float a = model.P[i + 3] / 255f, down = (float)py / height, grain = ((h ^ h >> 15) % 100 / 100f - 0.5f) * 7f;
                float back = MathF.Max(0, 34 - 26 * MathF.Abs(px - width * 0.5f) / width - 22 * down) + grain, dark = 1 - MathF.Pow(MathF.Max(0, down - 0.45f) / 0.55f, 2) * 0.75f;
                float On(int c, float tint) => (model.P[i + c] + back * tint * (1 - a)) * dark;
                return (On(0, 1.02f), On(1, 1f), On(2, 1.03f), 255);
            });
        }
    }
}
