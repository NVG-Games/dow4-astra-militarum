using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AstraMilitarum.Models;

namespace AstraMilitarum.Import
{
    /// <summary>What a recipe works with: the old games' files, and the ways to finish a model and write it.</summary>
    internal sealed class Workshop
    {
        private readonly OldGames _games;
        private readonly string _folder;
        private readonly Action<string> _log;
        private readonly HashSet<string> _written = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Colours for units, chosen to sit next to the game's own Cadians and Rogal Dorn; buildings take the player's colours in the game.</summary>
        public static readonly V3 Olive = new V3(0.42f, 0.47f, 0.30f), Khaki = new V3(0.60f, 0.55f, 0.42f);

        public Workshop(OldGames games, string folder, Action<string> log) { _games = games; _folder = folder; _log = log; }

        public ArtSource Dow1 => _games.Dow1;
        public ArtSource Dow2 => _games.Dow2;

        // ---- buildings ---------------------------------------------------------------------------------------------------

        /// <summary>A building from the first game. Its pictures repeat over the walls, so each keeps its own material.</summary>
        /// <param name="parts">Joint of the game's building that a slice follows ("" = none), or null to leave the slice out.</param>
        public void Building1(string name, string model, M34 place, Func<string, string> parts, int detail = 2)
        {
            var old = Dow1Model.Load(Dow1, model, s => parts(s) != null);
            Building(name, old, place, m => parts(m.Name), t => Surface.FromDow1(Dow1, t, detail));
        }

        /// <summary>A building from the second game, as far as the filter keeps its pieces and their bones.</summary>
        public void Building2(string name, M34 place, Func<SourceMesh, string, bool> keep, params string[] models)
        {
            var old = Dow2Model.Load(Dow2, models);
            for (int i = 0; i < old.Meshes.Count; i++)
            {
                var m = old.Meshes[i];
                old.Meshes[i] = m.Where(v => keep(m, m.MainBone(v) ?? ""));
            }
            old.Meshes.RemoveAll(m => m.Index.Length == 0);
            Building(name, old, place, _ => "", t =>
            {
                var s = Surface.FromDow2(Dow2, old.Materials[t]);
                s.Base = Surface.Level(s.Base, s.Paint);
                return s;
            });
        }

        private void Building(string name, SourceModel old, M34 place, Func<SourceMesh, string> parts, Func<string, Surface> surface)
        {
            var file = new ModelFile();
            foreach (var group in old.Meshes.Where(m => parts(m) != null).GroupBy(parts))
            {
                var mesh = new MeshData();
                foreach (var m in group) Append(mesh, m.Moved(place));
                file.Parts.Add(Part(mesh, group.Key.Length == 0 ? "body" : group.Key, group.Key, file));
            }
            foreach (var m in file.Materials)
            {
                string stem = name + "_" + Stem(m.Name);
                var s = surface(m.Name);
                void Save(string slot, string suffix, Picture p, TextureKind kind, bool linear) => m.Textures.Add((slot, Texture(stem + suffix, p, kind, linear)));
                Save("_Albedo", "_a", s.Base, TextureKind.Dxt1, false);
                Save("_Normal", "_n", s.PackedNormal(), TextureKind.Dxt5, true);
                Save("_Metallic", "_m", Surface.Channel(s.Mask, 0), TextureKind.Bc4, true);
                Save("_Ambient_Occlusion", "_o", Surface.Channel(s.Mask, 1), TextureKind.Bc4, true);
                Save("_Smoothness", "_s", Surface.Channel(s.Mask, 3), TextureKind.Bc4, true);
                Save("_ArmyPainter", "_p", s.Paint ?? Picture.Solid(4, 4, 0, 0, 0), TextureKind.Dxt1, true);
                Save("_Emission", "_e", s.Glow ?? Picture.Solid(4, 4, 0, 0, 0), TextureKind.Dxt1, false);
            }
            Finish(name, file);
        }

        private static void Append(MeshData to, SourceMesh m)
        {
            int start = to.Position.Count;
            to.Position.AddRange(m.Position);
            to.Normal.AddRange(m.Normal);
            to.U.AddRange(m.U);
            to.V.AddRange(m.V.Select(v => 1f - v));
            var index = to.Submesh(m.Material);
            foreach (int i in m.Index) index.Add(start + i);
        }

        // ---- units -------------------------------------------------------------------------------------------------------

        /// <summary>A unit: all pieces in one mesh with one atlas, because the game gives each of its renderers a single material.</summary>
        public void Unit(string name, Rig rig, Skinner skinner, IEnumerable<SourceMesh> pieces, Func<string, Surface> surface, V3 first, V3 second, int largest = 2048, Action<MeshData> finish = null,
                         IEnumerable<(string Name, V3 At)> points = null)
        {
            var file = new ModelFile { Rig = rig.Name, RigBones = rig.Bones };
            Atlased(name, file, skinner, pieces.ToList(), surface, first, second, largest, finish, points);
        }

        /// <summary>A model without a skeleton of its own but with a unit's pictures: one atlas, and the colours are in it.</summary>
        /// <param name="place">Its place in the space of the joint it hangs on.</param>
        public void Rigid(string name, SourceModel old, M34 place, Func<string, Surface> surface, V3 first, V3 second, int largest) =>
            Atlased(name, new ModelFile(), new Skinner(null, _ => BoneMove.Rigid(place), _ => Array.Empty<(string, float)>()), old.Meshes, surface, first, second, largest, null, null);

        private void Atlased(string name, ModelFile file, Skinner skinner, List<SourceMesh> list, Func<string, Surface> surface, V3 first, V3 second, int largest, Action<MeshData> finish,
                             IEnumerable<(string Name, V3 At)> points)
        {
            var surfaces = list.Select(p => p.Material).Distinct(StringComparer.Ordinal).Select(m => (m, surface(m))).ToList();
            var atlas = new Atlas(surfaces, first, second, largest);
            var mesh = new MeshData();
            foreach (var p in list)
            {
                var s = surfaces.First(x => x.m == p.Material).Item2;
                skinner.Add(mesh, Tiles.Cut(p, 6f / s.Base.W, 6f / s.Base.H), "", (u, v) => atlas.Place(p.Material, u, v));
            }
            finish?.Invoke(mesh);
            foreach (string j in skinner.Joints)
            {
                var (index, t) = skinner.Rig.Joints[j];
                file.Joints.Add(new ModelFile.Joint { Name = j, Index = index, X = t.X, Y = t.Y, Z = t.Z });
            }
            if (points != null) foreach (var (point, at) in points) file.Points.Add((point, at.X, at.Y, at.Z));
            file.Parts.Add(Part(mesh, "main", "", file));
            var slots = file.Materials[0].Textures;
            slots.Add(("_BaseColorMap", Texture(name + "_a", atlas.Colour, TextureKind.Dxt1, false)));
            slots.Add(("_NormalMap", Texture(name + "_n", atlas.Normal, TextureKind.Dxt5, true)));
            slots.Add(("_MaskMap", Texture(name + "_m", atlas.Mask, TextureKind.Dxt5, true)));
            Finish(name, file);
        }

        // ---- files -------------------------------------------------------------------------------------------------------

        private static ModelFile.Part Part(MeshData m, string name, string attach, ModelFile file)
        {
            m.MakeTangents();
            var p = new ModelFile.Part
            {
                Name = name, Attach = attach, Tangents = m.Tangent,
                Positions = m.Position.SelectMany(v => new[] { v.X, v.Y, v.Z }).ToArray(), Normals = m.Normal.SelectMany(v => new[] { v.X, v.Y, v.Z }).ToArray(),
                Uvs = m.U.Zip(m.V, (u, v) => new[] { u, v }).SelectMany(x => x).ToArray(),
            };
            if (m.Bone.Count > 0) { p.Joints = m.Bone.ToArray(); p.Weights = m.Weight.ToArray(); }
            foreach (float f in p.Positions) if (float.IsNaN(f) || MathF.Abs(f) > 1000) throw new InvalidDataException($"{name}: a vertex is at {f}");
            foreach (var (material, index) in m.Submeshes)
            {
                int at = file.Materials.FindIndex(x => x.Name == material);
                if (at < 0) { at = file.Materials.Count; file.Materials.Add(new ModelFile.Material { Name = material }); }
                p.Submeshes.Add((at, index.Select(i => (uint)i).ToArray()));
            }
            return p;
        }

        private static string Stem(string path)
        {
            string s = path.Substring(path.LastIndexOfAny(new[] { '/', '.' }) + 1);
            return new string(s.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray());
        }

        private string Texture(string stem, Picture p, TextureKind kind, bool linear)
        {
            string file = stem + ".atex";
            if (!_written.Add(file)) return file;
            int Power(int v) { int r = 4; while (r * 2 <= v) r *= 2; return r; }
            p = p.Resize(Power(p.W), Power(p.H));
            byte[] data = BlockCodec.Encode(p, kind, out int mips);
            new TextureFile { Format = (int)kind, Width = p.W, Height = p.H, Mips = mips, Linear = linear, Data = data }.Write(Path.Combine(_folder, file));
            return file;
        }

        private void Finish(string name, ModelFile file)
        {
            file.Write(Path.Combine(_folder, name + ".amsh"));
            _log($"{name}: {file.Parts.Sum(p => p.VertexCount)} vertices, {file.Parts.Sum(p => p.Submeshes.Sum(s => s.Index.Length)) / 3} triangles, {file.Materials.Count} materials, {file.Parts.Count} parts");
        }
    }
}
