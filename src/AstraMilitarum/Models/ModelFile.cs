using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AstraMilitarum.Models
{
    /// <summary>A file that is complete or not there: it is written beside its place and gets its name at the end. Without Done nothing is left
    /// of it. A PC that goes down in the middle of a conversion leaves no half picture behind.</summary>
    internal sealed class WholeFile : IDisposable
    {
        private readonly string _path;
        private bool _done;

        public FileStream Stream { get; }

        public WholeFile(string path)
        {
            _path = path;
            Stream = File.Create(path + ".part");
        }

        public void Done() => _done = true;

        public void Dispose()
        {
            if (_done) Stream.Flush(true);   // on the disk before it gets its name
            Stream.Dispose();
            if (_done) File.Move(_path + ".part", _path, overwrite: true);
            else File.Delete(_path + ".part");
        }
    }

    /// <summary>
    /// A converted model (".amsh", version 2, little-endian). The importer writes it on the player's PC from the player's own copy of an older
    /// Dawn of War; it never ships with the mod.
    /// <code>
    /// "AMSH" u32 version, str rig, u32 rigBones
    /// u32 n, n x (str joint, u16 index in the rig's meshes, f32 rest position[3])                        joints, empty for a building
    /// u32 n, n x (str name, u32 k, k x (str shader slot, str texture file))                               materials
    /// u32 n, n x (str name, f32 position[3])                                                              points: where a gun's muzzle is
    /// u32 n, n x (str name, str attach, u32 v, f32 position[3v] normal[3v] tangent[4v] uv[2v], u8 skinned,
    ///             if skinned: u16 joint[4v] (into the list above) f32 weight[4v],
    ///             u32 s, s x (u16 material, u32 k, u32 index[k]))                                         parts
    /// str = u16 length, UTF-8
    /// </code>
    /// Vertices are in the space of the game model they replace. A part with an attach name follows that joint of a building.
    /// </summary>
    internal sealed class ModelFile
    {
        public const uint Version = 2;

        internal sealed class Joint { public string Name; public int Index; public float X, Y, Z; }

        internal sealed class Material
        {
            public string Name;
            public readonly List<(string Slot, string File)> Textures = new List<(string, string)>();
        }

        internal sealed class Part
        {
            public string Name = "", Attach = "";
            public float[] Positions, Normals, Tangents, Uvs, Weights;   // Weights and Joints are null for a rigid part
            public ushort[] Joints;
            public readonly List<(int Material, uint[] Index)> Submeshes = new List<(int, uint[])>();
            public int VertexCount => Positions.Length / 3;
        }

        public string Rig = "";
        public int RigBones;
        public readonly List<Joint> Joints = new List<Joint>();
        public readonly List<Material> Materials = new List<Material>();
        public readonly List<(string Name, float X, float Y, float Z)> Points = new List<(string, float, float, float)>();
        public readonly List<Part> Parts = new List<Part>();

        public void Write(string path)
        {
            using var whole = new WholeFile(path);
            var w = new BinaryWriter(whole.Stream, Encoding.UTF8);
            w.Write(Encoding.ASCII.GetBytes("AMSH"));
            w.Write(Version);
            Text(w, Rig);
            w.Write(RigBones);
            w.Write(Joints.Count);
            foreach (var j in Joints) { Text(w, j.Name); w.Write((ushort)j.Index); w.Write(j.X); w.Write(j.Y); w.Write(j.Z); }
            w.Write(Materials.Count);
            foreach (var m in Materials)
            {
                Text(w, m.Name);
                w.Write(m.Textures.Count);
                foreach (var (slot, file) in m.Textures) { Text(w, slot); Text(w, file); }
            }
            w.Write(Points.Count);
            foreach (var (name, x, y, z) in Points) { Text(w, name); w.Write(x); w.Write(y); w.Write(z); }
            w.Write(Parts.Count);
            foreach (var p in Parts)
            {
                Text(w, p.Name);
                Text(w, p.Attach);
                w.Write(p.VertexCount);
                foreach (var a in new[] { p.Positions, p.Normals, p.Tangents, p.Uvs }) Floats(w, a);
                w.Write((byte)(p.Joints == null ? 0 : 1));
                if (p.Joints != null) { foreach (ushort j in p.Joints) w.Write(j); Floats(w, p.Weights); }
                w.Write(p.Submeshes.Count);
                foreach (var (material, index) in p.Submeshes)
                {
                    w.Write((ushort)material);
                    w.Write(index.Length);
                    foreach (uint i in index) w.Write(i);
                }
            }
            w.Flush();
            whole.Done();
        }

        public static ModelFile Read(string path)
        {
            using var r = new BinaryReader(File.OpenRead(path), Encoding.UTF8);
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "AMSH") throw new InvalidDataException($"{path} is not a converted model");
            uint version = r.ReadUInt32();
            if (version != Version) throw new InvalidDataException($"{path}: version {version}, this plugin reads {Version}");

            var f = new ModelFile { Rig = Text(r), RigBones = r.ReadInt32() };
            for (int n = Count(r, 16, "joints", path); n > 0; n--)
                f.Joints.Add(new Joint { Name = Text(r), Index = r.ReadUInt16(), X = r.ReadSingle(), Y = r.ReadSingle(), Z = r.ReadSingle() });
            for (int n = Count(r, 6, "materials", path); n > 0; n--)
            {
                var m = new Material { Name = Text(r) };
                for (int k = Count(r, 4, "textures", path); k > 0; k--) m.Textures.Add((Text(r), Text(r)));
                f.Materials.Add(m);
            }
            for (int n = Count(r, 14, "points", path); n > 0; n--) f.Points.Add((Text(r), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
            for (int n = Count(r, 13, "parts", path); n > 0; n--)
            {
                var p = new Part { Name = Text(r), Attach = Text(r) };
                int v = Count(r, 48, "vertices", path);
                p.Positions = Floats(r, 3 * v);
                p.Normals = Floats(r, 3 * v);
                p.Tangents = Floats(r, 4 * v);
                p.Uvs = Floats(r, 2 * v);
                if (r.ReadByte() != 0)
                {
                    p.Joints = new ushort[4 * v];
                    for (int i = 0; i < p.Joints.Length; i++)
                        if ((p.Joints[i] = r.ReadUInt16()) >= f.Joints.Count) throw new InvalidDataException($"{path}: vertex {i / 4} uses joint {p.Joints[i]} of {f.Joints.Count}");
                    p.Weights = Floats(r, 4 * v);
                }
                for (int s = Count(r, 6, "submeshes", path); s > 0; s--)
                {
                    int material = r.ReadUInt16();
                    if (material >= f.Materials.Count) throw new InvalidDataException($"{path}: material {material} of {f.Materials.Count}");
                    var index = new uint[Count(r, 4, "indices", path)];
                    for (int i = 0; i < index.Length; i++)
                        if ((index[i] = r.ReadUInt32()) >= v) throw new InvalidDataException($"{path}: index {index[i]} of {v} vertices");
                    p.Submeshes.Add((material, index));
                }
                f.Parts.Add(p);
            }
            if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException($"{path}: {r.BaseStream.Length - r.BaseStream.Position} unexpected bytes at the end");
            return f;
        }

        private static void Text(BinaryWriter w, string s)
        {
            var b = Encoding.UTF8.GetBytes(s);
            w.Write((ushort)b.Length);
            w.Write(b);
        }

        private static string Text(BinaryReader r) => Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));

        /// <summary>Reads a count and rejects it when that many items of at least <paramref name="bytesEach"/> bytes cannot fit in the rest of
        /// the file, so a corrupt count never triggers a huge allocation.</summary>
        private static int Count(BinaryReader r, int bytesEach, string what, string path)
        {
            uint count = r.ReadUInt32();
            long left = r.BaseStream.Length - r.BaseStream.Position;
            if (count > int.MaxValue || (long)count * bytesEach > left) throw new InvalidDataException($"{path}: {count} {what} do not fit in the {left} bytes left");
            return (int)count;
        }

        private static void Floats(BinaryWriter w, float[] a)
        {
            var b = new byte[4 * a.Length];
            Buffer.BlockCopy(a, 0, b, 0, b.Length);
            w.Write(b);
        }

        private static float[] Floats(BinaryReader r, int count)
        {
            var b = r.ReadBytes(checked(count * 4));
            if (b.Length != count * 4) throw new EndOfStreamException();
            var a = new float[count];
            Buffer.BlockCopy(b, 0, a, 0, b.Length);
            return a;
        }
    }

    /// <summary>A converted picture (".atex"): "ATEX", u32 version, format (Unity's TextureFormat), width, height, mips, linear, length, the
    /// mip chain, largest first, bottom row first.</summary>
    internal sealed class TextureFile
    {
        public const uint Version = 1;
        public int Format, Width, Height, Mips;
        public bool Linear;
        public byte[] Data;

        public void Write(string path)
        {
            using var whole = new WholeFile(path);
            var w = new BinaryWriter(whole.Stream);
            w.Write(Encoding.ASCII.GetBytes("ATEX"));
            w.Write(Version);
            foreach (int v in new[] { Format, Width, Height, Mips, Linear ? 1 : 0, Data.Length }) w.Write(v);
            w.Write(Data);
            w.Flush();
            whole.Done();
        }

        public static TextureFile Read(string path)
        {
            using var r = new BinaryReader(File.OpenRead(path));
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "ATEX" || r.ReadUInt32() != Version) throw new InvalidDataException($"{path} is not a converted picture");
            var f = new TextureFile { Format = r.ReadInt32(), Width = r.ReadInt32(), Height = r.ReadInt32(), Mips = r.ReadInt32(), Linear = r.ReadInt32() != 0 };
            int length = r.ReadInt32();
            if (length < 0 || length != r.BaseStream.Length - r.BaseStream.Position) throw new InvalidDataException($"{path} is cut short");
            f.Data = r.ReadBytes(length);
            return f;
        }
    }
}
