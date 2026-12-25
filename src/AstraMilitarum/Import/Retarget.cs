using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AstraMilitarum.Import
{
    /// <summary>Where the vertices of one old bone go in the space of the new skeleton.</summary>
    internal abstract class BoneMove
    {
        public abstract V3 Point(V3 p);
        public abstract V3 Normal(V3 n);

        public static BoneMove Rigid(M34 m) => new Affine(m);
        /// <summary>Part of the way between two moves, for a hose that hangs between two bodies.</summary>
        public static BoneMove Between(BoneMove a, BoneMove b, float t) => new Mix(a, b, t);

        private sealed class Affine : BoneMove
        {
            private readonly M34 _m;
            public Affine(M34 m) { _m = m; }
            public override V3 Point(V3 p) => _m.Point(p);
            public override V3 Normal(V3 n) => _m.Normal(n).Unit;
        }

        private sealed class Mix : BoneMove
        {
            private readonly BoneMove _a, _b;
            private readonly float _t;
            public Mix(BoneMove a, BoneMove b, float t) { _a = a; _b = b; _t = t; }
            public override V3 Point(V3 p) => _a.Point(p) * (1 - _t) + _b.Point(p) * _t;
            public override V3 Normal(V3 n) => (_a.Normal(n) * (1 - _t) + _b.Normal(n) * _t).Unit;
        }
    }

    /// <summary>Puts the pieces of an old model onto a new skeleton: every vertex moves with its old weights and gets new joints.</summary>
    internal sealed class Skinner
    {
        public readonly Rig Rig;
        private readonly Func<string, BoneMove> _move;
        private readonly Func<string, (string Joint, float Share)[]> _joints;
        private readonly Dictionary<string, int> _table = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>The joints in use, in the order the vertices refer to them.</summary>
        public readonly List<string> Joints = new List<string>();

        public Skinner(Rig rig, Func<string, BoneMove> move, Func<string, (string, float)[]> joints) { Rig = rig; _move = move; _joints = joints; }

        private int JointIndex(string joint)
        {
            if (_table.TryGetValue(joint, out int i)) return i;
            if (!Rig.Joints.ContainsKey(joint)) throw new InvalidDataException($"the {Rig.Name} skeleton has no {joint} here");
            _table[joint] = Joints.Count;
            Joints.Add(joint);
            return Joints.Count - 1;
        }

        public void Add(MeshData to, SourceMesh m, string material, Func<float, float, (float U, float V)> uv)
        {
            int start = to.Position.Count;
            var share = new Dictionary<int, float>();
            for (int i = 0; i < m.Count; i++)
            {
                V3 p = V3.Zero, n = V3.Zero;
                share.Clear();
                void Influence(string bone, float w)
                {
                    var move = _move(bone);
                    p += move.Point(m.Position[i]) * w;
                    n += move.Normal(m.Normal[i]) * w;
                    foreach (var (joint, part) in _joints(bone))
                    {
                        int j = JointIndex(joint);
                        share[j] = (share.TryGetValue(j, out float have) ? have : 0) + w * part;
                    }
                }
                if (m.Joint == null) Influence("", 1f);
                else for (int k = 4 * i; k < 4 * i + 4; k++) if (m.Weight[k] > 0) Influence(m.Palette[m.Joint[k]], m.Weight[k]);

                to.Position.Add(p);
                to.Normal.Add(n.Unit);
                var (u, v) = uv(m.U[i], m.V[i]);
                to.U.Add(u);
                to.V.Add(1f - v);
                if (share.Count == 0) continue;   // a rigid model
                // the engine wants the weights sorted, largest first
                var top = share.OrderByDescending(s => s.Value).Take(4).ToList();
                float sum = top.Sum(s => s.Value);
                for (int k = 0; k < 4; k++)
                {
                    to.Bone.Add((ushort)(k < top.Count ? top[k].Key : top[0].Key));
                    to.Weight.Add(k < top.Count ? top[k].Value / sum : 0f);
                }
            }
            var index = to.Submesh(material);
            foreach (int i in m.Index) index.Add(start + i);
        }
    }

    /// <summary>
    /// People. Both old games and the new one stand on y = 0 and face +Z, but their bodies differ in size and pose, so each limb is moved on its own:
    /// p' = T + R (G(p) - G(h)), where h is the head of the old bone, T the new joint, G the overall fit (scale by the height of the head, frame of
    /// pelvis, neck and thighs) and R the turn that lays the old limb along the new one. Limbs are stretched along their length to the new one.
    /// </summary>
    internal sealed class BipedRetarget
    {
        /// <summary>Old bone (the 3ds Max Biped of both games) to the joint its head is moved to.</summary>
        private static readonly Dictionary<string, string> Place = new Dictionary<string, string>
        {
            ["bip01 pelvis"] = "Hip_JNT", ["bip01 spine"] = "spline01_JNT", ["bip01 spine1"] = "spline02_JNT", ["bip01 neck"] = "neck_JNT", ["bip01 head"] = "head_JNT",
            ["bip01 l clavicle"] = "L_shoulder_JNT", ["bip01 l upperarm"] = "L_arm_JNT", ["bip01 l forearm"] = "L_elbow_JNT", ["bip01 l hand"] = "L_hand_JNT",
            ["bip01 r clavicle"] = "R_shoulder_JNT", ["bip01 r upperarm"] = "R_arm_JNT", ["bip01 r forearm"] = "R_elbow_JNT", ["bip01 r hand"] = "R_hand_JNT",
            ["bip01 l thigh"] = "L_leg_JNT", ["bip01 l calf"] = "L_knee_JNT", ["bip01 l foot"] = "L_ankle_JNT", ["bip01 l toe0"] = "L_toe_JNT",
            ["bip01 r thigh"] = "R_leg_JNT", ["bip01 r calf"] = "R_knee_JNT", ["bip01 r foot"] = "R_ankle_JNT", ["bip01 r toe0"] = "R_toe_JNT",
            ["bip01_sp_l"] = "L_shoulderplate_JNT", ["bip01_sp_r"] = "R_shoulderplate_JNT",
        };

        /// <summary>The joint a vertex follows where that is not the joint it was placed by. The old spine bones lie 1 cm apart, the new ones 13.</summary>
        private static readonly Dictionary<string, string> Follow = new Dictionary<string, string>
        {
            ["skeleton_root"] = "Hip_JNT", ["bip01"] = "Hip_JNT", ["bip01 spine2"] = "spline03_JNT", ["bip01 spine3"] = "spline03_JNT",
        };

        /// <summary>The bone at the other end of a limb.</summary>
        private static readonly Dictionary<string, string> Chain = new Dictionary<string, string>
        {
            ["bip01 spine"] = "bip01 spine1", ["bip01 spine1"] = "bip01 neck", ["bip01 neck"] = "bip01 head",
            ["bip01 l clavicle"] = "bip01 l upperarm", ["bip01 l upperarm"] = "bip01 l forearm", ["bip01 l forearm"] = "bip01 l hand",
            ["bip01 r clavicle"] = "bip01 r upperarm", ["bip01 r upperarm"] = "bip01 r forearm", ["bip01 r forearm"] = "bip01 r hand",
            ["bip01 l thigh"] = "bip01 l calf", ["bip01 l calf"] = "bip01 l foot", ["bip01 l foot"] = "bip01 l toe0",
            ["bip01 r thigh"] = "bip01 r calf", ["bip01 r calf"] = "bip01 r foot", ["bip01 r foot"] = "bip01 r toe0",
        };

        private sealed class Limb : BoneMove
        {
            public M34 Turn;        // R times G's rotation
            public float Scale;
            public V3 From, To;     // old head, new joint
            public V3 Axis;         // new direction of the limb; zero: no stretch
            public float Stretch = 1, Length;

            public override V3 Point(V3 p)
            {
                var q = Turn.Dir(p - From) * Scale;
                // points behind the head keep their place, points past the far end move as much as that end
                if (Stretch != 1) q += Axis * ((Stretch - 1) * Math.Clamp(V3.Dot(q, Axis), 0, Length));
                return To + q;
            }

            public override V3 Normal(V3 n)
            {
                var v = Turn.Dir(n);
                return (Stretch == 1 ? v : v + Axis * ((1 / Stretch - 1) * V3.Dot(v, Axis))).Unit;
            }
        }

        private readonly SourceModel _source;
        private readonly Rig _rig;
        private readonly Dictionary<string, BoneMove> _moves = new Dictionary<string, BoneMove>(StringComparer.Ordinal);
        private readonly Dictionary<string, (string, float)[]> _joints = new Dictionary<string, (string, float)[]>(StringComparer.Ordinal);

        /// <summary>How much smaller the new body is.</summary>
        public float Scale { get; }

        public BipedRetarget(SourceModel source, Rig rig)
        {
            _source = source;
            _rig = rig;
            V3 Old(string b) => source.Bones.TryGetValue(b, out var x) ? x.World.T : throw new InvalidDataException($"the old model has no bone {b}");
            V3 New(string j) => rig.Joints[j].Position;
            Scale = New("head_JNT").Y / Old("bip01 head").Y;
            M34 a = Frame(Old("bip01 neck") - Old("bip01 pelvis"), Old("bip01 l thigh") - Old("bip01 r thigh")),
                b = Frame(New("neck_JNT") - New("Hip_JNT"), New("L_leg_JNT") - New("R_leg_JNT")), fit = b * a.Inverse();
            V3 toe = fit.Dir(Old("bip01 l toe0") - Old("bip01 l foot")), foot = New("L_toe_JNT") - New("L_ankle_JNT");
            if (toe.X * foot.X + toe.Z * foot.Z <= 0) throw new InvalidDataException("the old model faces the other way");

            foreach (string bone in ParentsFirst())
            {
                string parent = source.Bones[bone].Parent;
                var above = parent != null && _moves.TryGetValue(parent, out var m) ? m as Limb : null;
                if (!Place.TryGetValue(bone, out string joint))
                {
                    _moves[bone] = above ?? new Limb { Turn = fit, Scale = Scale, From = Old("bip01 pelvis"), To = New("Hip_JNT") };
                    continue;
                }
                var limb = new Limb { Turn = above?.Turn ?? fit, Scale = Scale, From = Old(bone), To = New(joint) };
                if (Chain.TryGetValue(bone, out string end) && source.Bones.ContainsKey(end))
                {
                    V3 v = fit.Dir(Old(end) - Old(bone)), w = New(Place[end]) - New(joint);
                    if (v.Length > 1e-5f && w.Length > 1e-5f)
                    {
                        limb.Turn = Between(v.Unit, w.Unit) * fit;
                        if (!bone.EndsWith("clavicle", StringComparison.Ordinal))
                        {
                            limb.Axis = w.Unit;
                            limb.Length = v.Length * Scale;
                            limb.Stretch = w.Length / limb.Length;
                        }
                    }
                }
                _moves[bone] = limb;
            }
        }

        /// <summary>Gives a bone its own move and joints: a weapon, a coat tail.</summary>
        public void Set(string bone, BoneMove move, params (string Joint, float Share)[] joints)
        {
            if (move != null) _moves[bone] = move;
            _joints[bone] = joints;
        }

        public BoneMove Move(string bone) => _moves.TryGetValue(bone, out var m) ? m : throw new InvalidDataException($"the old model has no bone {bone}");

        /// <summary>A bone without a joint of its own follows its nearest parent that has one.</summary>
        public (string, float)[] JointsOf(string bone)
        {
            if (_joints.TryGetValue(bone, out var known)) return known;
            string joint = null;
            for (string b = bone; b != null && joint == null; b = _source.Bones.TryGetValue(b, out var s) ? s.Parent : null)
            {
                if (_joints.TryGetValue(b, out var set)) return _joints[bone] = set;
                if (Follow.TryGetValue(b, out string f) || Place.TryGetValue(b, out f)) joint = f;
            }
            return _joints[bone] = new[] { (joint ?? "Hip_JNT", 1f) };
        }

        public Skinner Skinner() => new Skinner(_rig, Move, JointsOf);

        /// <summary>Old boots are taller than new ones: everything below the ankle is pressed together so that the soles stand on the ground.</summary>
        public void PlantFeet(MeshData m)
        {
            float ankle = MathF.Min(_rig.Joints["L_ankle_JNT"].Position.Y, _rig.Joints["R_ankle_JNT"].Position.Y), low = m.Position.Min(p => p.Y);
            if (low > -1e-3f) return;
            float k = ankle / (ankle - low);
            for (int i = 0; i < m.Position.Count; i++)
            {
                var p = m.Position[i];
                if (p.Y >= ankle) continue;
                m.Position[i] = new V3(p.X, ankle - (ankle - p.Y) * k, p.Z);
                var n = m.Normal[i];
                m.Normal[i] = new V3(n.X, n.Y / k, n.Z).Unit;
            }
        }

        private IEnumerable<string> ParentsFirst()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var order = new List<string>();
            void Visit(string b)
            {
                if (b == null || !_source.Bones.ContainsKey(b) || !seen.Add(b)) return;
                Visit(_source.Bones[b].Parent);
                order.Add(b);
            }
            foreach (string b in _source.Bones.Keys) Visit(b);
            return order;
        }

        private static M34 Frame(V3 up, V3 right)
        {
            V3 u = up.Unit, r = (right - u * V3.Dot(right, u)).Unit;
            return new M34(r, u, V3.Cross(r, u), V3.Zero);
        }

        /// <summary>The smallest turn that takes one unit vector to another.</summary>
        private static M34 Between(V3 a, V3 b)
        {
            float c = V3.Dot(a, b);
            if (c > 1 - 1e-7f) return M34.Identity;
            if (c < -1 + 1e-7f) return M34.Rotation(V3.Cross(a, MathF.Abs(a.X) < 0.9f ? new V3(1, 0, 0) : new V3(0, 1, 0)), MathF.PI);
            return M34.Rotation(V3.Cross(a, b), MathF.Acos(Math.Clamp(c, -1f, 1f)));
        }
    }

    /// <summary>Cuts triangles whose texture repeats, so that every piece lies within one copy of the picture and can go into an atlas.</summary>
    internal static class Tiles
    {
        private const int MostCopies = 64;

        private struct Corner { public V3 P, N; public float U, V; public (string Bone, float Weight)[] Bones; }

        /// <param name="slack">How far a triangle may reach past the picture (the atlas repeats its border by that much).</param>
        public static SourceMesh Cut(SourceMesh m, float slackU, float slackV)
        {
            bool Inside(float v, float slack) => v >= -slack && v <= 1 + slack;
            bool fine = true;
            for (int i = 0; i < m.Count && fine; i++) fine = Inside(m.U[i], slackU) && Inside(m.V[i], slackV);
            if (fine) return m;

            var result = new List<Corner[]>();
            for (int t = 0; t + 2 < m.Index.Length; t += 3)
                foreach (var a in Along(new[] { Read(m, m.Index[t]), Read(m, m.Index[t + 1]), Read(m, m.Index[t + 2]) }, true, slackU))
                    result.AddRange(Along(a, false, slackV));

            // one vertex per corner; the pieces are few (tracks)
            var o = new SourceMesh { Name = m.Name, Material = m.Material };
            var corners = result.SelectMany(c => c).ToList();
            var palette = corners.SelectMany(c => c.Bones).Select(b => b.Bone).Distinct().ToList();
            o.Position = corners.Select(c => c.P).ToArray();
            o.Normal = corners.Select(c => c.N.Unit).ToArray();
            o.U = corners.Select(c => c.U).ToArray();
            o.V = corners.Select(c => c.V).ToArray();
            if (palette.Count > 0 && palette.Count < 256)
            {
                o.Palette = palette.ToArray();
                o.Joint = new byte[4 * corners.Count];
                o.Weight = new float[4 * corners.Count];
                for (int i = 0; i < corners.Count; i++)
                {
                    var b = corners[i].Bones.OrderByDescending(x => x.Weight).Take(4).ToArray();
                    float sum = b.Sum(x => x.Weight);
                    for (int k = 0; k < b.Length; k++) { o.Joint[4 * i + k] = (byte)palette.IndexOf(b[k].Bone); o.Weight[4 * i + k] = b[k].Weight / sum; }
                }
            }
            var index = new List<int>();
            int at = 0;
            foreach (var c in result)
            {
                for (int k = 2; k < c.Length; k++) { index.Add(at); index.Add(at + k - 1); index.Add(at + k); }
                at += c.Length;
            }
            o.Index = index.ToArray();
            return o;
        }

        private static Corner Read(SourceMesh m, int i) => new Corner
        {
            P = m.Position[i], N = m.Normal[i], U = m.U[i], V = m.V[i],
            Bones = m.Joint == null ? Array.Empty<(string, float)>()
                : Enumerable.Range(4 * i, 4).Where(k => m.Weight[k] > 0).Select(k => (m.Palette[m.Joint[k]], m.Weight[k])).ToArray(),
        };

        private static IEnumerable<Corner[]> Along(Corner[] polygon, bool u, float slack)
        {
            float Get(Corner c) => u ? c.U : c.V;
            Corner Shift(Corner c, float by) { if (u) c.U -= by; else c.V -= by; return c; }
            float lo = polygon.Min(Get), hi = polygon.Max(Get), whole = MathF.Floor((lo + hi) / 2);
            if (lo - whole >= -slack && hi - whole <= 1 + slack) { yield return polygon.Select(c => Shift(c, whole)).ToArray(); yield break; }
            bool wide = !(hi - lo <= MostCopies);   // before the numbers become whole ones: broken ones do not fit into an int
            int first = wide ? 0 : (int)MathF.Floor(lo + 1e-4f), last = wide ? 0 : (int)MathF.Ceiling(hi - 1e-4f);
            if (wide || (long)last - first > MostCopies)   // a pipe wrapped in noise: squeeze it into one copy
            {
                yield return polygon.Select(c => { float v = (Get(c) - lo) / (hi - lo); if (u) c.U = v; else c.V = v; return c; }).ToArray();
                yield break;
            }
            for (int cell = first; cell < last; cell++)
            {
                var piece = Clip(Clip(polygon, Get, cell, 1), Get, cell + 1, -1);
                if (piece.Length >= 3) yield return piece.Select(c => Shift(c, cell)).ToArray();
            }
        }

        /// <summary>The part of a polygon on one side of a line (Sutherland-Hodgman).</summary>
        private static Corner[] Clip(Corner[] polygon, Func<Corner, float> get, float line, int side)
        {
            var o = new List<Corner>();
            for (int i = 0; i < polygon.Length; i++)
            {
                Corner a = polygon[i], b = polygon[(i + 1) % polygon.Length];
                float da = (get(a) - line) * side, db = (get(b) - line) * side;
                if (da >= 0) o.Add(a);
                if ((da > 0 && db < 0) || (da < 0 && db > 0)) o.Add(Blend(a, b, da / (da - db)));
            }
            return o.ToArray();
        }

        private static Corner Blend(Corner a, Corner b, float t)
        {
            var bones = a.Bones.Select(x => (x.Bone, x.Weight * (1 - t))).Concat(b.Bones.Select(x => (x.Bone, x.Weight * t)))
                .GroupBy(x => x.Bone).Select(g => (g.Key, g.Sum(x => x.Item2))).ToArray();
            return new Corner { P = a.P * (1 - t) + b.P * t, N = a.N * (1 - t) + b.N * t, U = a.U + (b.U - a.U) * t, V = a.V + (b.V - a.V) * t, Bones = bones };
        }
    }
}
