using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AstraMilitarum.Models
{
    /// <summary>Makes Unity meshes and textures from converted files. Main thread only.</summary>
    internal static class MeshBuilder
    {
        /// <summary>How far a joint may lie from where the converter expected it, in metres.</summary>
        private const float RestTolerance = 0.02f;

        /// <summary>A plain mesh for a part of a building.</summary>
        public static Mesh Rigid(ModelFile.Part p)
        {
            var mesh = new Mesh { name = "astra_" + p.Name, hideFlags = HideFlags.DontUnloadUnusedAsset };
            try
            {
                int n = p.VertexCount;
                if (n > 65535) mesh.indexFormat = IndexFormat.UInt32;
                Il2CppStructArray<Vector3> v = new Il2CppStructArray<Vector3>(n), nr = new Il2CppStructArray<Vector3>(n);
                var tg = new Il2CppStructArray<Vector4>(n);
                var uv = new Il2CppStructArray<Vector2>(n);
                for (int i = 0; i < n; i++)
                {
                    v[i] = new Vector3(p.Positions[3 * i], p.Positions[3 * i + 1], p.Positions[3 * i + 2]);
                    nr[i] = new Vector3(p.Normals[3 * i], p.Normals[3 * i + 1], p.Normals[3 * i + 2]);
                    tg[i] = new Vector4(p.Tangents[4 * i], p.Tangents[4 * i + 1], p.Tangents[4 * i + 2], p.Tangents[4 * i + 3]);
                    uv[i] = new Vector2(p.Uvs[2 * i], p.Uvs[2 * i + 1]);
                }
                mesh.vertices = v;
                mesh.normals = nr;
                mesh.tangents = tg;
                mesh.uv = uv;
                mesh.subMeshCount = p.Submeshes.Count;
                for (int s = 0; s < p.Submeshes.Count; s++)
                {
                    uint[] src = p.Submeshes[s].Index;
                    var idx = new Il2CppStructArray<int>(src.Length);
                    for (int i = 0; i < src.Length; i++) idx[i] = (int)src[i];
                    mesh.SetTriangles(idx, s, false);
                }
                mesh.bounds = BoundsOf(p);
                mesh.UploadMeshData(true);
                return mesh;
            }
            catch { Object.Destroy(mesh); throw; }
        }

        /// <summary>
        /// A copy of the game's mesh with our shape. The copy keeps the bind matrices and the bone-name hashes by which the game's optimised
        /// skeleton drives it; there is no call to set those.
        /// </summary>
        public static Mesh Skinned(ModelFile f, Mesh donor)
        {
            CheckRig(f, donor);
            var target = Object.Instantiate(donor);
            target.name = donor.name + "+astra";
            target.hideFlags = HideFlags.DontUnloadUnusedAsset;
            try { Write(f, f.Parts[0], target); }
            catch { Object.Destroy(target); throw; }   // DontUnloadUnusedAsset keeps Unity from freeing it
            return target;
        }

        /// <summary>The joints must be where the converter's table says: a game patch may have changed the skeleton.</summary>
        private static void CheckRig(ModelFile f, Mesh donor)
        {
            var bind = donor.bindposes;
            if (bind.Length != f.RigBones) throw new InvalidDataException($"mesh {donor.name} has {bind.Length} bones, the {f.Rig} skeleton {f.RigBones}");
            foreach (var j in f.Joints)
            {
                if (j.Index >= bind.Length) throw new InvalidDataException($"{j.Name} is bone {j.Index} of {bind.Length}");
                Matrix4x4 m = bind[j.Index];
                // rest position = the point the bind matrix sends to the origin; its linear part is a rotation
                float x = -(m.m00 * m.m03 + m.m10 * m.m13 + m.m20 * m.m23), y = -(m.m01 * m.m03 + m.m11 * m.m13 + m.m21 * m.m23), z = -(m.m02 * m.m03 + m.m12 * m.m13 + m.m22 * m.m23);
                if (Math.Abs(x - j.X) > RestTolerance || Math.Abs(y - j.Y) > RestTolerance || Math.Abs(z - j.Z) > RestTolerance)
                    throw new InvalidDataException(FormattableString.Invariant($"{j.Name} rests at ({x:0.###}, {y:0.###}, {z:0.###}), expected ({j.X:0.###}, {j.Y:0.###}, {j.Z:0.###})"));
            }
        }

        private static Bounds BoundsOf(ModelFile.Part p)
        {
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < p.VertexCount; i++)
            {
                var v = new Vector3(p.Positions[3 * i], p.Positions[3 * i + 1], p.Positions[3 * i + 2]);
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }
            var b = new Bounds();
            b.SetMinMax(min, max);
            return b;
        }

        private static VertexAttributeDescriptor Attr(VertexAttribute a, VertexAttributeFormat fmt, int dim, int stream)
        {
            var d = new VertexAttributeDescriptor();
            d._attribute_k__BackingField = a;
            d._format_k__BackingField = fmt;
            d._dimension_k__BackingField = dim;
            d._stream_k__BackingField = stream;
            return d;
        }

        /// <summary>Same streams as the game's unit meshes: position, normal, tangent | uv | weights, bone indices.</summary>
        private static unsafe void Write(ModelFile f, ModelFile.Part p, Mesh target)
        {
            int n = p.VertexCount, indexCount = 0;
            foreach (var s in p.Submeshes) indexCount += s.Index.Length;
            bool wide = n > 65535;

            var mda = Mesh.AllocateWritableMeshData(1);
            bool owned = true;   // until a successful apply has disposed it
            try
            {
                var md = mda[0];
                var attrs = new Il2CppStructArray<VertexAttributeDescriptor>(6);
                attrs[0] = Attr(VertexAttribute.Position, VertexAttributeFormat.Float32, 3, 0);
                attrs[1] = Attr(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3, 0);
                attrs[2] = Attr(VertexAttribute.Tangent, VertexAttributeFormat.Float32, 4, 0);
                attrs[3] = Attr(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2, 1);
                attrs[4] = Attr(VertexAttribute.BlendWeight, VertexAttributeFormat.Float32, 4, 2);
                attrs[5] = Attr(VertexAttribute.BlendIndices, VertexAttributeFormat.UInt32, 4, 2);
                md.SetVertexBufferParams(n, attrs);

                float* s0 = (float*)Mesh.MeshData.GetVertexDataPtr(md.m_Ptr, 0);
                float* s1 = (float*)Mesh.MeshData.GetVertexDataPtr(md.m_Ptr, 1);
                byte* s2 = (byte*)Mesh.MeshData.GetVertexDataPtr(md.m_Ptr, 2);
                if (s0 == null || s1 == null || s2 == null) throw new InvalidOperationException("MeshData returned no vertex buffer");
                CheckSize(md, 0, (ulong)n * 40);
                CheckSize(md, 1, (ulong)n * 8);
                CheckSize(md, 2, (ulong)n * 32);
                for (int i = 0; i < n; i++)
                {
                    float* v = s0 + 10 * i;
                    for (int k = 0; k < 3; k++) { v[k] = p.Positions[3 * i + k]; v[3 + k] = p.Normals[3 * i + k]; }
                    for (int k = 0; k < 4; k++) v[6 + k] = p.Tangents[4 * i + k];
                    s1[2 * i] = p.Uvs[2 * i];
                    s1[2 * i + 1] = p.Uvs[2 * i + 1];
                    float* w = (float*)(s2 + 32 * i);
                    uint* b = (uint*)(s2 + 32 * i + 16);
                    for (int k = 0; k < 4; k++)
                    {
                        w[k] = p.Weights[4 * i + k];
                        b[k] = (uint)f.Joints[p.Joints[4 * i + k]].Index;
                    }
                }

                md.SetIndexBufferParams(indexCount, wide ? IndexFormat.UInt32 : IndexFormat.UInt16);
                byte* ip = (byte*)Mesh.MeshData.GetIndexDataPtr(md.m_Ptr);
                if (ip == null) throw new InvalidOperationException("MeshData returned no index buffer");
                int at = 0;
                foreach (var (_, index) in p.Submeshes)
                    foreach (uint x in index)
                    {
                        if (wide) ((uint*)ip)[at++] = x;
                        else ((ushort*)ip)[at++] = (ushort)x;
                    }

                var bounds = BoundsOf(p);
                md.subMeshCount = p.Submeshes.Count;
                int start = 0;
                for (int s = 0; s < p.Submeshes.Count; s++)
                {
                    var d = new SubMeshDescriptor();
                    d._indexStart_k__BackingField = start;
                    d._indexCount_k__BackingField = p.Submeshes[s].Index.Length;
                    d._topology_k__BackingField = MeshTopology.Triangles;
                    d._baseVertex_k__BackingField = 0;
                    d._firstVertex_k__BackingField = 0;
                    d._vertexCount_k__BackingField = n;
                    d._bounds_k__BackingField = bounds;
                    md.SetSubMesh(s, d, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
                    start += p.Submeshes[s].Index.Length;
                }
                var flags = MeshUpdateFlags.DontRecalculateBounds;
                if (target.canAccess)
                {
                    // disposes the data only after a successful apply
                    Mesh.ApplyAndDisposeWritableMeshData(mda, target, flags);
                    owned = false;
                }
                else
                {
                    // The game's meshes are not CPU-readable, and neither are their copies. The readability check sits in the managed
                    // ApplyToMeshAndDispose wrapper; the engine call behind it writes new vertex and index data into the mesh and keeps its
                    // bone-name hashes.
                    var bindposes = target.bindposes;   // the engine call clears them
                    Mesh.MeshDataArray.ApplyToMeshImpl(target, md.m_Ptr, flags);
                    owned = false;
                    mda.Dispose();
                    if (target.bindposes.Length != bindposes.Length) target.bindposes = bindposes;
                }
                target.bounds = bounds;
            }
            finally
            {
                if (owned) mda.Dispose();   // a failure before or during the apply: release the native buffers
            }
        }

        private static void CheckSize(Mesh.MeshData md, int stream, ulong want)
        {
            ulong have = Mesh.MeshData.GetVertexDataSize(md.m_Ptr, stream);
            if (have < want) throw new InvalidOperationException($"vertex stream {stream} has {have} bytes, need {want}");
        }

        public static Texture2D Texture(TextureFile f, string name)
        {
            var tex = new Texture2D(f.Width, f.Height, (TextureFormat)f.Format, f.Mips, f.Linear);
            try
            {
                tex.LoadRawTextureData(new Il2CppStructArray<byte>(f.Data));
                tex.name = name;
                tex.wrapMode = TextureWrapMode.Repeat;
                tex.anisoLevel = 4;
                tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
                tex.Apply(false, true);
                return tex;
            }
            catch { Object.Destroy(tex); throw; }
        }
    }
}
