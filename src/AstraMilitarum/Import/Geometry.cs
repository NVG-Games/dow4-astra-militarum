using System;
using System.Collections.Generic;

namespace AstraMilitarum.Import
{
    internal readonly struct V3
    {
        public readonly float X, Y, Z;
        public V3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public static readonly V3 Zero = default, One = new V3(1, 1, 1);
        public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator *(V3 a, float s) => new V3(a.X * s, a.Y * s, a.Z * s);
        public static float Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static V3 Cross(V3 a, V3 b) => new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public float Length => MathF.Sqrt(Dot(this, this));
        /// <summary>Unit vector; a zero vector stays zero.</summary>
        public V3 Unit { get { float n = Length; return n > 1e-12f ? this * (1f / n) : Zero; } }
        public float this[int i] => i == 0 ? X : i == 1 ? Y : Z;
        public override string ToString() => FormattableString.Invariant($"({X:0.###}, {Y:0.###}, {Z:0.###})");
    }

    /// <summary>Affine transform: columns A, B, C are the images of the axes, T is the origin.</summary>
    internal readonly struct M34
    {
        public readonly V3 A, B, C, T;
        public M34(V3 a, V3 b, V3 c, V3 t) { A = a; B = b; C = c; T = t; }
        public static readonly M34 Identity = new M34(new V3(1, 0, 0), new V3(0, 1, 0), new V3(0, 0, 1), V3.Zero);

        public V3 Dir(V3 v) => A * v.X + B * v.Y + C * v.Z;
        public V3 Point(V3 p) => Dir(p) + T;
        public static M34 operator *(M34 m, M34 n) => new M34(m.Dir(n.A), m.Dir(n.B), m.Dir(n.C), m.Point(n.T));

        /// <summary>Same linear part, other origin.</summary>
        public M34 At(V3 t) => new M34(A, B, C, t);
        public static M34 Scale(float s) => Scale(new V3(s, s, s));
        public static M34 Scale(V3 s) => new M34(new V3(s.X, 0, 0), new V3(0, s.Y, 0), new V3(0, 0, s.Z), V3.Zero);

        /// <summary>Rotation about an axis, right-hand formula (in Unity's left-handed space a positive yaw turns +Z towards +X).</summary>
        public static M34 Rotation(V3 axis, float radians)
        {
            var k = axis.Unit;
            float c = MathF.Cos(radians), s = MathF.Sin(radians), t = 1 - c;
            return new M34(new V3(t * k.X * k.X + c, t * k.X * k.Y + s * k.Z, t * k.X * k.Z - s * k.Y),
                           new V3(t * k.X * k.Y - s * k.Z, t * k.Y * k.Y + c, t * k.Y * k.Z + s * k.X),
                           new V3(t * k.X * k.Z + s * k.Y, t * k.Y * k.Z - s * k.X, t * k.Z * k.Z + c), V3.Zero);
        }

        public static M34 Yaw(float degrees) => Rotation(new V3(0, 1, 0), degrees * MathF.PI / 180f);

        public static M34 FromQuaternion(float x, float y, float z, float w, V3 t) => new M34(
            new V3(1 - 2 * (y * y + z * z), 2 * (x * y + z * w), 2 * (x * z - y * w)),
            new V3(2 * (x * y - z * w), 1 - 2 * (x * x + z * z), 2 * (y * z + x * w)),
            new V3(2 * (x * z + y * w), 2 * (y * z - x * w), 1 - 2 * (x * x + y * y)), t);

        /// <summary>General inverse (the linear part may scale and shear).</summary>
        public M34 Inverse()
        {
            V3 r0 = V3.Cross(B, C), r1 = V3.Cross(C, A), r2 = V3.Cross(A, B);
            float det = V3.Dot(A, r0);
            if (MathF.Abs(det) < 1e-12f) throw new InvalidOperationException("matrix has no inverse");
            float k = 1f / det;
            var m = new M34(new V3(r0.X, r1.X, r2.X) * k, new V3(r0.Y, r1.Y, r2.Y) * k, new V3(r0.Z, r1.Z, r2.Z) * k, V3.Zero);
            return m.At(m.Dir(T) * -1f);
        }

        /// <summary>How normals move under this transform: the inverse transpose of the linear part (not normalised).</summary>
        public V3 Normal(V3 n)
        {
            V3 r0 = V3.Cross(B, C), r1 = V3.Cross(C, A), r2 = V3.Cross(A, B);
            var v = r0 * n.X + r1 * n.Y + r2 * n.Z;
            return V3.Dot(A, r0) < 0 ? v * -1f : v;
        }
    }

    internal sealed class SourceBone
    {
        public string Name, Parent;   // lower case; Parent is null for a root
        public M34 World;
    }

    /// <summary>One piece of an old model with one material. Left-handed, Y up (the space of both old games and of Unity), clockwise front
    /// faces, V counted from the top of the picture.</summary>
    internal sealed class SourceMesh
    {
        public string Name = "", Material = "";
        public V3[] Position, Normal;
        public float[] U, V;
        public int[] Index;
        /// <summary>Up to four influences per vertex; null for a rigid piece. Bones are names, lower case.</summary>
        public string[] Palette;
        public byte[] Joint;
        public float[] Weight;

        public int Count => Position.Length;

        public (V3 Min, V3 Max) Bounds()
        {
            var lo = new V3(float.MaxValue, float.MaxValue, float.MaxValue);
            var hi = lo * -1f;
            foreach (var p in Position)
            {
                lo = new V3(MathF.Min(lo.X, p.X), MathF.Min(lo.Y, p.Y), MathF.Min(lo.Z, p.Z));
                hi = new V3(MathF.Max(hi.X, p.X), MathF.Max(hi.Y, p.Y), MathF.Max(hi.Z, p.Z));
            }
            return (lo, hi);
        }

        /// <summary>The bone with the most weight on a vertex, or null.</summary>
        public string MainBone(int vertex)
        {
            if (Joint == null) return null;
            int best = 4 * vertex;
            for (int k = best + 1; k < 4 * vertex + 4; k++) if (Weight[k] > Weight[best]) best = k;
            return Palette[Joint[best]];
        }

        /// <summary>Keeps the triangles whose three corners pass the test, and drops unused vertices.</summary>
        public SourceMesh Where(Func<int, bool> keep)
        {
            var map = new int[Count];
            var used = new List<int>();
            var index = new List<int>();
            for (int i = 0; i < map.Length; i++) map[i] = -1;
            for (int t = 0; t + 2 < Index.Length; t += 3)
            {
                if (!keep(Index[t]) || !keep(Index[t + 1]) || !keep(Index[t + 2])) continue;
                for (int k = 0; k < 3; k++)
                {
                    int v = Index[t + k];
                    if (map[v] < 0) { map[v] = used.Count; used.Add(v); }
                    index.Add(map[v]);
                }
            }
            T[] Pick<T>(T[] a, int each)
            {
                if (a == null) return null;
                var r = new T[used.Count * each];
                for (int i = 0; i < used.Count; i++) Array.Copy(a, used[i] * each, r, i * each, each);
                return r;
            }
            return new SourceMesh
            {
                Name = Name, Material = Material, Palette = Palette, Index = index.ToArray(),
                Position = Pick(Position, 1), Normal = Pick(Normal, 1), U = Pick(U, 1), V = Pick(V, 1), Joint = Pick(Joint, 4), Weight = Pick(Weight, 4),
            };
        }

        public SourceMesh Moved(M34 m)
        {
            var r = (SourceMesh)MemberwiseClone();
            r.Position = Array.ConvertAll(Position, m.Point);
            r.Normal = Array.ConvertAll(Normal, n => m.Normal(n).Unit);
            if (V3.Dot(m.A, V3.Cross(m.B, m.C)) < 0)   // a mirror turns the faces inside out
            {
                r.Index = (int[])Index.Clone();
                for (int t = 0; t + 2 < r.Index.Length; t += 3) (r.Index[t + 1], r.Index[t + 2]) = (r.Index[t + 2], r.Index[t + 1]);
            }
            return r;
        }
    }

    internal sealed class SourceModel
    {
        public readonly Dictionary<string, SourceBone> Bones = new Dictionary<string, SourceBone>(StringComparer.Ordinal);
        public readonly List<SourceMesh> Meshes = new List<SourceMesh>();
        /// <summary>Material name to its texture slots ("diffuseTex", "teamTex", ...) and their paths without extension.</summary>
        public readonly Dictionary<string, Dictionary<string, string>> Materials = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        public readonly Dictionary<string, (string Bone, V3 Position)> Markers = new Dictionary<string, (string, V3)>(StringComparer.Ordinal);
    }

    /// <summary>A finished mesh: what the plugin turns into a Unity mesh. V is counted from the bottom, as Unity does.</summary>
    internal sealed class MeshData
    {
        public readonly List<V3> Position = new List<V3>(), Normal = new List<V3>();
        public readonly List<float> U = new List<float>(), V = new List<float>();
        public readonly List<ushort> Bone = new List<ushort>();   // 4 per vertex, empty for a rigid part
        public readonly List<float> Weight = new List<float>();
        public readonly List<(string Material, List<int> Index)> Submeshes = new List<(string, List<int>)>();
        public float[] Tangent;   // 4 per vertex, made by MakeTangents

        public List<int> Submesh(string material)
        {
            foreach (var s in Submeshes) if (s.Material == material) return s.Index;
            var list = new List<int>();
            Submeshes.Add((material, list));
            return list;
        }

        /// <summary>Tangents from the texture layout: along +U, orthogonal to the normal; w is the side of the bitangent (+V).</summary>
        public void MakeTangents()
        {
            int n = Position.Count;
            V3[] tu = new V3[n], tv = new V3[n];
            foreach (var (_, index) in Submeshes)
                for (int t = 0; t + 2 < index.Count; t += 3)
                {
                    int a = index[t], b = index[t + 1], c = index[t + 2];
                    V3 e1 = Position[b] - Position[a], e2 = Position[c] - Position[a];
                    float u1 = U[b] - U[a], u2 = U[c] - U[a], v1 = V[b] - V[a], v2 = V[c] - V[a], det = u1 * v2 - u2 * v1;
                    if (MathF.Abs(det) < 1e-12f) continue;
                    // not divided by |det|: big triangles count more, slivers hardly at all
                    float s = MathF.Sign(det);
                    V3 du = (e1 * v2 - e2 * v1) * s, dv = (e2 * u1 - e1 * u2) * s;
                    foreach (int k in new[] { a, b, c }) { tu[k] += du; tv[k] += dv; }
                }
            Tangent = new float[4 * n];
            for (int i = 0; i < n; i++)
            {
                V3 nn = Normal[i], t = (tu[i] - nn * V3.Dot(tu[i], nn)).Unit;
                if (t.Length < 0.5f) t = V3.Cross(nn, MathF.Abs(nn.X) < 0.9f ? new V3(1, 0, 0) : new V3(0, 1, 0)).Unit;
                Tangent[4 * i] = t.X; Tangent[4 * i + 1] = t.Y; Tangent[4 * i + 2] = t.Z;
                Tangent[4 * i + 3] = V3.Dot(V3.Cross(nn, t), tv[i]) < 0 ? -1f : 1f;
            }
        }
    }
}
