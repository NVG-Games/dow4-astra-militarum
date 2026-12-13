using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AstraMilitarum.Models
{
    /// <summary>
    /// A skinned mesh converted for a Dawn of War IV skeleton ("AMSH", version 1, little-endian).
    /// The file holds no game data of its own: it is produced on the player's PC by the importer.
    /// <code>
    /// "AMSH" u32 version
    /// u32 boneCount, boneCount x (u16 byteLength, UTF-8 joint name)
    /// u32 vertexCount
    /// f32 position[3n], f32 normal[3n], f32 tangent[4n], f32 uv[2n], u16 bone[4n], f32 weight[4n]
    /// u32 submeshCount, submeshCount x (u32 indexCount, u32 index[indexCount])
    /// u32 donorCount, donorCount x (u16 byteLength, UTF-8 donor mesh name, u32 n, i16 donorBone[n])
    /// </code>
    /// Bone indices point into the joint table. For every donor mesh the game binds, donorBone maps
    /// each joint of that table to the donor's own bone index (its bindpose order), or -1 when absent.
    /// </summary>
    internal sealed class AmshFile
    {
        public const uint Version = 1;

        public string[] Bones;
        public float[] Positions, Normals, Tangents, Uvs, Weights;
        public ushort[] BoneIndices;
        public List<uint[]> Submeshes = new List<uint[]>();
        public Dictionary<string, short[]> Donors = new Dictionary<string, short[]>(StringComparer.Ordinal);

        public int VertexCount => Positions.Length / 3;

        public static AmshFile Read(string path)
        {
            using var r = new BinaryReader(File.OpenRead(path), Encoding.UTF8);
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "AMSH")
                throw new InvalidDataException($"{path} is not an AMSH mesh");
            uint version = r.ReadUInt32();
            if (version != Version)
                throw new InvalidDataException($"{path}: AMSH version {version}, this plugin reads {Version}");

            var f = new AmshFile();
            // every count is checked against the bytes left before anything is allocated
            f.Bones = new string[Count(r, 2, "bones", path)];
            for (int i = 0; i < f.Bones.Length; i++) f.Bones[i] = ReadName(r);

            // per vertex: position 3, normal 3, tangent 4, uv 2, weights 4 floats + 4 bone indices (2 bytes)
            int n = Count(r, 16 * 4 + 4 * 2, "vertices", path);
            f.Positions = Floats(r, 3 * n);
            f.Normals = Floats(r, 3 * n);
            f.Tangents = Floats(r, 4 * n);
            f.Uvs = Floats(r, 2 * n);
            f.BoneIndices = new ushort[4 * n];
            for (int i = 0; i < f.BoneIndices.Length; i++)
            {
                f.BoneIndices[i] = r.ReadUInt16();
                if (f.BoneIndices[i] >= f.Bones.Length)
                    throw new InvalidDataException($"{path}: vertex {i / 4} uses bone {f.BoneIndices[i]} of {f.Bones.Length}");
            }
            f.Weights = Floats(r, 4 * n);

            int subs = Count(r, 4, "submeshes", path);
            for (int s = 0; s < subs; s++)
            {
                var idx = new uint[Count(r, 4, "indices", path)];
                for (int i = 0; i < idx.Length; i++)
                {
                    idx[i] = r.ReadUInt32();
                    if (idx[i] >= n) throw new InvalidDataException($"{path}: index {idx[i]} out of {n} vertices");
                }
                f.Submeshes.Add(idx);
            }

            int donors = Count(r, 2 + 4, "donors", path);
            for (int d = 0; d < donors; d++)
            {
                string name = ReadName(r);
                uint joints = r.ReadUInt32();
                if (joints != f.Bones.Length)
                    throw new InvalidDataException($"{path}: donor {name} maps {joints} joints, expected {f.Bones.Length}");
                var map = new short[joints];
                for (int i = 0; i < map.Length; i++) map[i] = r.ReadInt16();
                f.Donors[name] = map;
            }
            if (r.BaseStream.Position != r.BaseStream.Length)
                throw new InvalidDataException($"{path}: {r.BaseStream.Length - r.BaseStream.Position} unexpected bytes at the end");
            return f;
        }

        private static string ReadName(BinaryReader r) => Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));

        /// <summary>Reads a count and rejects it when that many items of at least <paramref name="minBytesEach"/> bytes
        /// cannot fit in the rest of the file, so a corrupt count never triggers a huge allocation.</summary>
        private static int Count(BinaryReader r, int minBytesEach, string what, string path)
        {
            uint count = r.ReadUInt32();
            long left = r.BaseStream.Length - r.BaseStream.Position;
            if (count > int.MaxValue || (long)count * minBytesEach > left)
                throw new InvalidDataException($"{path}: {count} {what} do not fit in the {left} bytes left");
            return (int)count;
        }

        private static float[] Floats(BinaryReader r, int count)
        {
            var bytes = r.ReadBytes(checked(count * 4));
            if (bytes.Length != count * 4) throw new EndOfStreamException();
            var a = new float[count];
            Buffer.BlockCopy(bytes, 0, a, 0, bytes.Length);
            return a;
        }
    }
}
