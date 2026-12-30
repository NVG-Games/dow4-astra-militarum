using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AstraMilitarum.Import
{
    /// <summary>
    /// Dawn of War II ".model" files. A unit is assembled from several of them (body, armour, head, weapon) that share bone names.
    /// <code>
    /// DATABONE v7: i32 parent, u32, f32 rotation[9], f32 position[3], 8 bytes; the stored rows are the local axes
    /// FOLDIMOD "healthy:lod0" / FOLDTRIM / DATADATA v7: u32 n, n x (usage, stream, format), u32 vertices, u32 stride, vertices,
    ///   u32 1, u32 indices, u32 3, u32 indices, u16 index[], str material, u32 bones, bones x (24 floats, str name), 8 bytes
    /// usage: 0 position, 1 bone indices (into the piece's own bone list), 2 weights, 3 normal, 4 bitangent, 5 tangent, 8 uv
    /// </code>
    /// </summary>
    internal static class Dow2Model
    {
        private const float PoseTolerance = 1e-4f;

        /// <summary>Loads the parts into one model. The first file that has a bone gives its pose; pieces bound in another pose are moved.</summary>
        public static SourceModel Load(ArtSource art, params string[] parts)
        {
            var m = new SourceModel();
            foreach (string part in parts) Add(m, Chunk.Parse(art.Read(part + ".model")));
            return m;
        }

        private static void Add(SourceModel m, Chunk root)
        {
            var own = new Dictionary<string, M34>(StringComparer.Ordinal);
            foreach (var b in ReadBones(root))
            {
                own[b.Name] = b.World;
                if (!m.Bones.ContainsKey(b.Name)) m.Bones[b.Name] = b;
            }
            ReadMaterials(root, m.Materials);
            foreach (var trim in Lod0(root))
            {
                var d = trim.Find("DATADATA");
                if (d == null) continue;
                var mesh = ReadTrim(d.Data);
                Repose(mesh, own, m.Bones);
                m.Meshes.Add(mesh);
            }
            var marks = root.Find("FOLDMODL/DATAMRKS");
            if (marks != null) ReadMarkers(marks.Data, m.Markers);
        }

        private static List<SourceBone> ReadBones(Chunk root)
        {
            var list = new List<SourceBone>();
            foreach (var c in root.All("DATABONE"))
            {
                var r = new ByteReader(c.Data);
                int parent = r.I32();
                r.I32();
                V3 a = r.Vec(), b = r.Vec(), d = r.Vec(), t = r.Vec();
                var local = new M34(a, b, d, t);
                if (parent >= list.Count) throw new InvalidDataException($"bone {c.Name} comes before its parent");
                list.Add(new SourceBone
                {
                    Name = c.Name.ToLowerInvariant(), Parent = parent < 0 ? null : list[parent].Name,
                    World = parent < 0 ? local : list[parent].World * local,
                });
            }
            return list;
        }

        private static void ReadMaterials(Chunk root, Dictionary<string, Dictionary<string, string>> into)
        {
            foreach (var c in root.All("FOLDMTRL"))
            {
                var slots = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var v in c.Children)
                {
                    if (v.Tag != "DATA\0VAR") continue;
                    var r = new ByteReader(v.Data);
                    string name = r.Str().TrimEnd('\0');
                    if (r.Left < 8) continue;
                    r.I32();
                    int n = BitConverter.ToInt32(v.Data, r.At);
                    if (n < 0 || n > r.Left - 4) continue;   // a number, not a text
                    string value = r.Str().TrimEnd('\0').Replace('\\', '/').ToLowerInvariant();
                    if (value.StartsWith("art/", StringComparison.Ordinal)) slots[name] = value;
                }
                into[c.Name] = slots;
            }
        }

        private static List<Chunk> Lod0(Chunk root)
        {
            foreach (var c in root.All("FOLDIMOD"))
                if (c.Name.Length == 0 || c.Name.EndsWith("lod0", StringComparison.Ordinal)) return c.All("FOLDTRIM");
            return root.All("FOLDTRIM");
        }

        private static SourceMesh ReadTrim(byte[] data)
        {
            var r = new ByteReader(data);
            var at = new Dictionary<int, int>();
            int size = 0;
            for (int i = r.Count(12); i > 0; i--)
            {
                int usage = r.I32();
                r.I32();
                int format = r.I32();
                at[usage] = size;
                size += format switch { 4 => 12, 14 => 4, 2 => 4, 3 => 8, _ => throw new InvalidDataException($"vertex format {format} is unknown") };
            }
            int count = r.I32(), stride = r.I32();
            if (stride != size || count < 0 || (long)count * stride > r.Left) throw new InvalidDataException($"{count} vertices of {stride} bytes do not match their layout ({size})");
            int start = r.At;
            r.At += count * stride;
            int groups = r.I32();
            r.I32();
            var index = new List<int>();
            for (; groups > 0; groups--)
            {
                r.I32();
                for (int n = r.Count(2); n > 0; n--) index.Add(r.U16());
            }
            var m = new SourceMesh { Material = r.Str(), Index = index.ToArray(), Position = new V3[count], Normal = new V3[count], U = new float[count], V = new float[count] };
            m.Palette = new string[r.Count(100)];
            for (int i = 0; i < m.Palette.Length; i++) { r.At += 96; m.Palette[i] = r.Str().ToLowerInvariant(); }

            bool skinned = at.ContainsKey(1) && at.ContainsKey(2) && m.Palette.Length > 0;
            if (skinned) { m.Joint = new byte[4 * count]; m.Weight = new float[4 * count]; }
            for (int i = 0; i < count; i++)
            {
                int v = start + i * stride;
                m.Position[i] = new ByteReader(data, v + at[0]).Vec();
                if (at.TryGetValue(3, out int o))   // B, G, R, A: z, y, x
                    m.Normal[i] = new V3(data[v + o + 2] / 127.5f - 1f, data[v + o + 1] / 127.5f - 1f, data[v + o] / 127.5f - 1f).Unit;
                m.U[i] = BitConverter.ToSingle(data, v + at[8]);
                m.V[i] = BitConverter.ToSingle(data, v + at[8] + 4) + 1f;   // stored as v - 1 from the top
                if (!skinned) continue;
                float sum = 0;
                for (int k = 0; k < 4; k++)
                {
                    byte joint = data[v + at[1] + k];
                    float w = data[v + at[2] + (k < 3 ? 2 - k : 3)];   // B, G, R, A: weights 2, 1, 0, 3
                    if (w > 0 && joint >= m.Palette.Length) throw new InvalidDataException($"vertex {i} uses bone {joint} of {m.Palette.Length}");
                    m.Joint[4 * i + k] = w > 0 ? joint : (byte)0;
                    m.Weight[4 * i + k] = w;
                    sum += w;
                }
                for (int k = 0; k < 4 && sum > 0; k++) m.Weight[4 * i + k] /= sum;
            }
            foreach (int i in m.Index) if (i >= count) throw new InvalidDataException($"index {i} of {count} vertices");
            return m;
        }

        /// <summary>A part can be bound in a slightly different pose than the unit (the Cadian armour's boots point outward). The game straightens
        /// it through the part's own bind matrices; here the vertices move once into the pose that was kept.</summary>
        private static void Repose(SourceMesh m, Dictionary<string, M34> own, Dictionary<string, SourceBone> kept)
        {
            if (m.Joint == null) return;
            var move = new M34?[m.Palette.Length];
            bool any = false;
            for (int k = 0; k < move.Length; k++)
            {
                if (!own.TryGetValue(m.Palette[k], out var from) || !kept.TryGetValue(m.Palette[k], out var to)) continue;
                var d = to.World * from.Inverse();
                if ((d.A - M34.Identity.A).Length + (d.B - M34.Identity.B).Length + (d.C - M34.Identity.C).Length + d.T.Length <= PoseTolerance) continue;
                move[k] = d;
                any = true;
            }
            if (!any) return;
            for (int i = 0; i < m.Count; i++)
            {
                V3 p = V3.Zero, n = V3.Zero;
                for (int k = 4 * i; k < 4 * i + 4; k++)
                {
                    float w = m.Weight[k];
                    if (w <= 0) continue;
                    var d = move[m.Joint[k]] ?? M34.Identity;
                    p += d.Point(m.Position[i]) * w;
                    n += d.Dir(m.Normal[i]) * w;
                }
                m.Position[i] = p;
                m.Normal[i] = n.Unit;
            }
        }

        /// <summary>DATAMRKS: u32 n, n x (str name, str bone, f32 rotation[9], f32 position[3]). Two layouts exist; the other one is ignored.</summary>
        private static void ReadMarkers(byte[] data, Dictionary<string, (string, V3)> into)
        {
            try
            {
                var r = new ByteReader(data);
                for (int n = r.Count(56); n > 0; n--)
                {
                    string name = r.Str(), bone = r.Str().ToLowerInvariant();
                    r.At += 36;
                    into[name] = (bone, r.Vec());
                }
            }
            catch (Exception e) when (e is InvalidDataException || e is ArgumentException || e is IndexOutOfRangeException) { }
        }
    }

    /// <summary>
    /// Dawn of War ".whm" files (the game of 2004 and Winter Assault).
    /// <code>
    /// FOLDRSGM/DATASKEL v5: u32 n, n x (str name, i32 parent, f32 position[3], f32 quaternion[4]), local
    /// FOLDMSLC/DATADATA v2: u32, u8, u32 triangles, u32, u32 skin, skin x (str bone, u32 index), u32 n, u32 type, position[n],
    ///   if skin: n x (f32 weight[3], u8 bone[4]), normal[n], uv[n], u32, u32 m, m x (str texture, u32 k, u16 index[k], 8 bytes)
    /// </code>
    /// </summary>
    internal static class Dow1Model
    {
        /// <summary>Loads the slices the filter lets through (the files also hold scaffolding and other pieces of the build animation).</summary>
        public static SourceModel Load(ArtSource art, string path, Func<string, bool> slice)
        {
            var root = Chunk.Parse(art.Read(path + ".whm"));
            var m = new SourceModel();
            var names = new List<string>();
            var skeleton = root.Find("FOLDRSGM/DATASKEL");
            if (skeleton != null)
            {
                var r = new ByteReader(skeleton.Data);
                var locals = new List<(int Parent, M34 Local)>();
                for (int n = r.Count(36); n > 0; n--)
                {
                    names.Add(r.Str().ToLowerInvariant());
                    int parent = r.I32();
                    V3 t = r.Vec();
                    locals.Add((parent, M34.FromQuaternion(r.F32(), r.F32(), r.F32(), r.F32(), t)));
                }
                const int Deepest = 200;   // far more than any skeleton has; a loop must not run until the stack is used up
                M34 World(int i, int depth)
                {
                    if (depth > Deepest) throw new InvalidDataException("the skeleton has a loop");
                    return locals[i].Parent < 0 ? locals[i].Local : World(locals[i].Parent, depth + 1) * locals[i].Local;
                }
                for (int i = 0; i < names.Count; i++)
                    m.Bones[names[i]] = new SourceBone { Name = names[i], Parent = locals[i].Parent < 0 ? null : names[locals[i].Parent], World = World(i, 0) };
            }
            var palette = names.ToArray();
            foreach (var c in root.All("FOLDMSLC"))
            {
                var d = c.Find("DATADATA");
                if (d != null && slice(c.Name.ToLowerInvariant())) ReadSlice(d.Data, c.Name.ToLowerInvariant(), palette, m);
            }
            return m;
        }

        private static void ReadSlice(byte[] data, string name, string[] palette, SourceModel into)
        {
            var r = new ByteReader(data) { At = 13 };
            int skin = r.Count(8);
            for (int i = 0; i < skin; i++) { r.Str(); r.I32(); }
            int n = r.I32();
            r.I32();
            if (n < 0 || (long)n * 32 > r.Left) throw new InvalidDataException($"{name}: {n} vertices do not fit");
            V3[] position = new V3[n], normal = new V3[n];
            for (int i = 0; i < n; i++) position[i] = r.Vec();
            byte[] joint = null;
            float[] weight = null;
            if (skin > 0)
            {
                joint = new byte[4 * n];
                weight = new float[4 * n];
                for (int i = 0; i < n; i++)
                {
                    float a = r.F32(), b = r.F32(), c = r.F32(), sum = 0;
                    var w = new[] { a, b, c, MathF.Max(0, 1 - a - b - c) };
                    for (int k = 0; k < 4; k++)
                    {
                        byte bone = r.U8();
                        if (bone == 255 || bone >= palette.Length) w[k] = 0; else joint[4 * i + k] = bone;
                        sum += w[k];
                    }
                    for (int k = 0; k < 4; k++) weight[4 * i + k] = sum > 0 ? w[k] / sum : k == 0 ? 1f : 0f;
                }
            }
            for (int i = 0; i < n; i++) normal[i] = r.Vec().Unit;
            float[] u = new float[n], v = new float[n];
            for (int i = 0; i < n; i++) { u[i] = r.F32(); v[i] = r.F32(); }
            r.I32();
            for (int mats = r.Count(16); mats > 0; mats--)
            {
                string texture = r.Str().Replace('\\', '/').ToLowerInvariant();
                var index = new int[r.Count(2)];
                for (int i = 0; i < index.Length; i++)
                    if ((index[i] = r.U16()) >= n) throw new InvalidDataException($"{name}: index {index[i]} of {n} vertices");
                r.At += 8;
                if (index.Length == 0) continue;
                into.Materials[texture] = new Dictionary<string, string>(StringComparer.Ordinal) { ["diffuseTex"] = texture };
                var all = new SourceMesh { Name = name, Material = texture, Position = position, Normal = normal, U = u, V = v, Index = index, Palette = palette, Joint = joint, Weight = weight };
                into.Meshes.Add(all.Where(_ => true));   // only the vertices this material uses
            }
        }
    }
}
