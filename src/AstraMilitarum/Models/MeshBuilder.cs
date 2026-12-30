using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AstraMilitarum.Models
{
    /// <summary>How an imported mesh gets into a Unity mesh the game's skeleton can drive.</summary>
    internal enum MeshWrite
    {
        /// <summary>Copy the donor (keeps bindposes and the bone-name hashes the optimised skeleton needs), then write our data with MeshData.</summary>
        CloneMeshData,
        /// <summary>Write our data into the donor mesh itself. Changes every unit using that donor; for tests only.</summary>
        InPlace,
        /// <summary>Copy the donor and use the classic setters (needs a readable copy).</summary>
        CloneSetters,
    }

    /// <summary>Builds Unity meshes and textures from imported files.</summary>
    internal static class MeshBuilder
    {
        /// <summary>Returns the mesh to bind instead of <paramref name="donor"/>.</summary>
        public static Mesh Build(AmshFile f, Mesh donor, short[] donorBones, MeshWrite mode)
        {
            Mesh target = mode == MeshWrite.InPlace ? donor : Object.Instantiate(donor);
            Plugin.Logger.LogInfo($"Mesh write {mode}: donor '{donor.name}' readable={donor.isReadable}; target readable={target.isReadable} " +
                                  $"canAccess={target.canAccess} vertices={target.vertexCount} bindposes={target.bindposes.Length}");
            if (mode != MeshWrite.InPlace)
            {
                target.name = donor.name + "+astra";
                target.hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            try
            {
                if (mode == MeshWrite.CloneSetters) WithSetters(f, target, donorBones);
                else WithMeshData(f, target, donorBones);
            }
            catch
            {
                // a failed copy is never cached, and DontUnloadUnusedAsset keeps Unity from freeing it
                if (mode != MeshWrite.InPlace) Object.Destroy(target);
                throw;
            }
            Plugin.Logger.LogInfo($"Mesh written: vertices={target.vertexCount} submeshes={target.subMeshCount} " +
                                  $"bindposes={target.bindposes.Length} bounds={target.bounds}");
            return target;
        }

        private static int Bone(AmshFile f, short[] map, int slot)
        {
            int k = map[f.BoneIndices[slot]];
            return k < 0 ? 0 : k;
        }

        private static Bounds ComputeBounds(AmshFile f)
        {
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < f.VertexCount; i++)
            {
                var p = new Vector3(f.Positions[3 * i], f.Positions[3 * i + 1], f.Positions[3 * i + 2]);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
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

        /// <summary>Same stream layout as the game's guardsman meshes: P N T | UV0 | weights + indices.</summary>
        private static unsafe void WithMeshData(AmshFile f, Mesh target, short[] map)
        {
            int n = f.VertexCount;
            int indexCount = 0;
            foreach (var s in f.Submeshes) indexCount += s.Length;
            bool wide = n > 65535;

            var mda = Mesh.AllocateWritableMeshData(1);
            bool owned = true;  // until a successful apply has disposed it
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
                v[0] = f.Positions[3 * i]; v[1] = f.Positions[3 * i + 1]; v[2] = f.Positions[3 * i + 2];
                v[3] = f.Normals[3 * i]; v[4] = f.Normals[3 * i + 1]; v[5] = f.Normals[3 * i + 2];
                v[6] = f.Tangents[4 * i]; v[7] = f.Tangents[4 * i + 1]; v[8] = f.Tangents[4 * i + 2]; v[9] = f.Tangents[4 * i + 3];
                s1[2 * i] = f.Uvs[2 * i]; s1[2 * i + 1] = f.Uvs[2 * i + 1];
                float* w = (float*)(s2 + 32 * i);
                uint* b = (uint*)(s2 + 32 * i + 16);
                for (int k = 0; k < 4; k++)
                {
                    w[k] = f.Weights[4 * i + k];
                    b[k] = (uint)Bone(f, map, 4 * i + k);
                }
            }

            md.SetIndexBufferParams(indexCount, wide ? IndexFormat.UInt32 : IndexFormat.UInt16);
            byte* ip = (byte*)Mesh.MeshData.GetIndexDataPtr(md.m_Ptr);
            if (ip == null) throw new InvalidOperationException("MeshData returned no index buffer");
            int at = 0;
            foreach (var sub in f.Submeshes)
                foreach (uint x in sub)
                {
                    if (wide) ((uint*)ip)[at++] = x;
                    else ((ushort*)ip)[at++] = (ushort)x;
                }

            var bounds = ComputeBounds(f);
            md.subMeshCount = f.Submeshes.Count;
            int start = 0;
            for (int s = 0; s < f.Submeshes.Count; s++)
            {
                var d = new SubMeshDescriptor();
                d._indexStart_k__BackingField = start;
                d._indexCount_k__BackingField = f.Submeshes[s].Length;
                d._topology_k__BackingField = MeshTopology.Triangles;
                d._baseVertex_k__BackingField = 0;
                d._firstVertex_k__BackingField = 0;
                d._vertexCount_k__BackingField = n;
                d._bounds_k__BackingField = bounds;
                md.SetSubMesh(s, d, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
                start += f.Submeshes[s].Length;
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
                // The game's meshes are not CPU-readable, and neither are their copies. The readability check sits
                // in the managed ApplyToMeshAndDispose wrapper; the engine call behind it writes new vertex and
                // index data into the mesh and keeps its bindposes and bone-name hashes.
                var bindposes = target.bindposes;  // the engine call clears them
                Mesh.MeshDataArray.ApplyToMeshImpl(target, md.m_Ptr, flags);
                owned = false;
                mda.Dispose();
                if (target.bindposes.Length != bindposes.Length) target.bindposes = bindposes;
            }
            target.bounds = bounds;
            }
            finally
            {
                // any failure before or during the apply: release the native vertex and index buffers
                if (owned) mda.Dispose();
            }
        }

        private static void CheckSize(Mesh.MeshData md, int stream, ulong want)
        {
            ulong have = Mesh.MeshData.GetVertexDataSize(md.m_Ptr, stream);
            if (have < want) throw new InvalidOperationException($"vertex stream {stream} has {have} bytes, need {want}");
        }

        private static void WithSetters(AmshFile f, Mesh mesh, short[] map)
        {
            int n = f.VertexCount;
            for (int s = 0; s < mesh.subMeshCount; s++) mesh.SetTriangles(new Il2CppStructArray<int>(0), 0, 0, s, false, 0);
            mesh.subMeshCount = 1;
            if (n > 65535) mesh.indexFormat = IndexFormat.UInt32;
            var v3 = new Il2CppStructArray<Vector3>(n);
            for (int i = 0; i < n; i++) v3[i] = new Vector3(f.Positions[3 * i], f.Positions[3 * i + 1], f.Positions[3 * i + 2]);
            mesh.vertices = v3;
            var nr = new Il2CppStructArray<Vector3>(n);
            for (int i = 0; i < n; i++) nr[i] = new Vector3(f.Normals[3 * i], f.Normals[3 * i + 1], f.Normals[3 * i + 2]);
            mesh.normals = nr;
            var tg = new Il2CppStructArray<Vector4>(n);
            for (int i = 0; i < n; i++) tg[i] = new Vector4(f.Tangents[4 * i], f.Tangents[4 * i + 1], f.Tangents[4 * i + 2], f.Tangents[4 * i + 3]);
            mesh.tangents = tg;
            var uv = new Il2CppStructArray<Vector2>(n);
            for (int i = 0; i < n; i++) uv[i] = new Vector2(f.Uvs[2 * i], f.Uvs[2 * i + 1]);
            mesh.uv = uv;
            var bw = new Il2CppStructArray<BoneWeight>(n);
            for (int i = 0; i < n; i++)
            {
                var w = new BoneWeight();
                w.boneIndex0 = Bone(f, map, 4 * i); w.weight0 = f.Weights[4 * i];
                w.boneIndex1 = Bone(f, map, 4 * i + 1); w.weight1 = f.Weights[4 * i + 1];
                w.boneIndex2 = Bone(f, map, 4 * i + 2); w.weight2 = f.Weights[4 * i + 2];
                w.boneIndex3 = Bone(f, map, 4 * i + 3); w.weight3 = f.Weights[4 * i + 3];
                bw[i] = w;
            }
            mesh.boneWeights = bw;
            mesh.subMeshCount = f.Submeshes.Count;
            for (int s = 0; s < f.Submeshes.Count; s++)
            {
                var src = f.Submeshes[s];
                var idx = new Il2CppStructArray<int>(src.Length);
                for (int i = 0; i < src.Length; i++) idx[i] = (int)src[i];
                mesh.SetTriangles(idx, 0, src.Length, s, false, 0);
            }
            mesh.bounds = ComputeBounds(f);
        }

        public static Texture2D LoadPng(string path, bool linear)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
            try
            {
                byte[] bytes = System.IO.File.ReadAllBytes(path);
                // The two-argument overload has native code in this build; the byte[]+bool one was restored by the interop generator.
                if (!ImageConversion.LoadImage(tex, new Il2CppStructArray<byte>(bytes)))
                    throw new InvalidOperationException($"could not decode {path}");
            }
            catch
            {
                Object.Destroy(tex);
                throw;
            }
            tex.name = System.IO.Path.GetFileNameWithoutExtension(path);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.anisoLevel = 4;
            tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return tex;
        }
    }
}
