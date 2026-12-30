using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using KingArt.Dow.Pool;
using KingArt.Rendering.DecalBaker;
using UnityEngine;

namespace AstraMilitarum.Models
{
    /// <summary>
    /// Puts imported meshes on units every time the game binds a model LOD.
    ///
    /// What the game does (decoded from build 6984): ModelLODController.Rebind calls
    /// ModelLODMeshEntry.Bind(material, mesh, renderTexture), which stores _material and _renderTexture, writes the
    /// donor's baked painter textures into a live _override, and then tail-jumps into Bind(_override or _material,
    /// mesh); that one sets renderer.sharedMaterial and SkinnedMeshRenderer.sharedMesh. Unbind passes (null, null,
    /// null). Hit/dissolve effects call ModelLODMeshEntry.Override(material), which copies the effect material,
    /// writes the donor's painter textures into the copy and puts it on the renderer.
    ///
    /// So: swap mesh and material together in the 3-argument Bind (our material becomes _material, which
    /// Override(null) restores); in the 2-argument Bind swap a donor mesh that still arrives and fix an effect copy;
    /// after Bind and Override write our textures into a live effect copy, because the game just filled it with the
    /// donor's. Every hook is idempotent and leaves meshes it does not know alone.
    ///
    /// Caches use stable keys (donor name + vertex count, material name) and hold our objects strongly: native
    /// addresses of game objects are reused after the game unloads them, so they must not be keys.
    /// Imported files live in BepInEx/plugins/AstraMilitarum/imported/ and are made on the player's PC.
    /// </summary>
    internal static class ModelSwap
    {
        private sealed class Import
        {
            public string Name;
            public AmshFile File;
            public string AlbedoPath, NormalPath, MaskPath;
            public Texture2D Albedo, Normal, Mask;
            public readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>(StringComparer.Ordinal);
            public bool Broken, TexturesLoaded;
        }

        private static readonly Dictionary<string, Import> ByDonorKey = new Dictionary<string, Import>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Mesh> BuiltByKey = new Dictionary<string, Mesh>(StringComparer.Ordinal);
        // our own meshes and materials, which BuiltByKey / Import.Materials keep alive, so their addresses are stable
        private static readonly Dictionary<IntPtr, Import> OurMeshes = new Dictionary<IntPtr, Import>();
        private static readonly Dictionary<IntPtr, Import> OurMaterials = new Dictionary<IntPtr, Import>();
        private static readonly HashSet<string> Logged = new HashSet<string>();

        internal static bool Enabled;
        internal static bool LogBinds;
        internal static MeshWrite Mode = MeshWrite.CloneMeshData;

        public static void Load(string folder)
        {
            if (!Directory.Exists(folder))
            {
                Plugin.Logger.LogInfo($"No imported models in {folder}");
                return;
            }
            foreach (string path in Directory.GetFiles(folder, "*.amsh"))
            {
                string stem = Path.Combine(folder, Path.GetFileNameWithoutExtension(path));
                try
                {
                    var imp = new Import
                    {
                        Name = Path.GetFileNameWithoutExtension(path),
                        File = AmshFile.Read(path),
                        AlbedoPath = stem + "_albedo.png",
                        NormalPath = stem + "_normal.png",
                        MaskPath = stem + "_mask.png",
                    };
                    foreach (string tex in new[] { imp.AlbedoPath, imp.NormalPath, imp.MaskPath })
                        if (!File.Exists(tex)) throw new FileNotFoundException("missing " + tex);
                    foreach (string donor in imp.File.Donors.Keys) ByDonorKey[donor] = imp;
                    Plugin.Logger.LogInfo($"Imported model {imp.Name}: {imp.File.VertexCount} vertices, " +
                                          $"{imp.File.Bones.Length} joints, donors {string.Join(", ", imp.File.Donors.Keys)}");
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogError($"Cannot read {path}: {e.Message}");
                }
            }
            Enabled = ByDonorKey.Count > 0;
        }

        private static string Key(Mesh mesh) => mesh.name + "#" + mesh.vertexCount;

        /// <summary>Loads the three textures once; a failure disables the import so the game's model stays.</summary>
        private static bool EnsureTextures(Import imp)
        {
            if (imp.TexturesLoaded) return true;
            if (imp.Broken) return false;
            try
            {
                imp.Albedo = MeshBuilder.LoadPng(imp.AlbedoPath, false);
                imp.Normal = MeshBuilder.LoadPng(imp.NormalPath, true);
                imp.Mask = MeshBuilder.LoadPng(imp.MaskPath, true);
                imp.TexturesLoaded = true;
                return true;
            }
            catch (Exception e)
            {
                imp.Broken = true;
                // the import is disabled for good: free the textures that did load (they are DontUnloadUnusedAsset)
                foreach (var tex in new Texture2D[] { imp.Albedo, imp.Normal, imp.Mask })
                    if (tex != null) UnityEngine.Object.Destroy(tex);
                imp.Albedo = imp.Normal = imp.Mask = null;
                Plugin.Logger.LogError($"Textures of {imp.Name} failed to load; the game's model stays: {e.Message}");
                return false;
            }
        }

        /// <summary>Our mesh for this mesh: itself if it is already ours, a built one for a known donor, else null.</summary>
        private static Mesh OurMesh(Mesh mesh, out Import imp)
        {
            imp = null;
            if (mesh == null) return null;
            if (OurMeshes.TryGetValue(mesh.Pointer, out imp)) return imp.Broken ? null : mesh;
            string key = Key(mesh);
            if (LogBinds && Logged.Add("bind:" + key))
                Plugin.Logger.LogInfo($"Bind: mesh {key}, {mesh.subMeshCount} submeshes, {mesh.bindposes.Length} bindposes");
            if (!Enabled || !ByDonorKey.TryGetValue(key, out imp) || imp.Broken) return null;
            if (BuiltByKey.TryGetValue(key, out var built) && built != null) return built;
            if (!EnsureTextures(imp)) return null;
            try
            {
                built = MeshBuilder.Build(imp.File, mesh, imp.File.Donors[key], Mode);
                BuiltByKey[key] = built;
                OurMeshes[built.Pointer] = imp;
                Plugin.Logger.LogInfo($"{imp.Name} replaces donor {key}");
                return built;
            }
            catch (Exception e)
            {
                imp.Broken = true;
                Plugin.Logger.LogError($"Building {imp.Name} for donor {key} failed; the game's model stays: {e}");
                return null;
            }
        }

        /// <summary>Our copy of the game's material with our textures, or null if it cannot be made.</summary>
        private static Material OurMaterial(Import imp, Material source)
        {
            if (source == null) return null;
            if (OurMaterials.ContainsKey(source.Pointer)) return source;
            string key = source.name + "|" + source.shader?.name;
            if (imp.Materials.TryGetValue(key, out var mat) && mat != null) return mat;
            try
            {
                mat = new Material(source) { name = source.name + "+" + imp.Name, hideFlags = HideFlags.DontUnloadUnusedAsset };
                ApplyTextures(imp, mat);
                imp.Materials[key] = mat;
                OurMaterials[mat.Pointer] = imp;
                if (Logged.Add("mat:" + key))
                    Plugin.Logger.LogInfo($"Material for {imp.Name} cloned from '{source.name}' (shader '{source.shader?.name}', keywords {string.Join(" ", source.shaderKeywords)})");
                return mat;
            }
            catch (Exception e)
            {
                imp.Broken = true;
                Plugin.Logger.LogError($"Material for {imp.Name} failed; the game's model stays: {e}");
                return null;
            }
        }

        private static void ApplyTextures(Import imp, Material mat)
        {
            SetIf(mat, "_BaseColorMap", imp.Albedo);
            SetIf(mat, "_NormalMap", imp.Normal);
            SetIf(mat, "_MaskMap", imp.Mask);
        }

        private static void SetIf(Material m, string prop, Texture tex)
        {
            if (tex == null) return;
            if (m.HasProperty(prop)) m.SetTexture(prop, tex);
            else if (Logged.Add("noprop:" + prop)) Plugin.Logger.LogWarning($"Shader '{m.shader?.name}' has no {prop}");
        }

        /// <summary>
        /// An active effect copy on an entry that shows our mesh gets our textures back. This holds even when the import
        /// was disabled later (e.g. a material for another LOD failed): the entry shows our mesh until its next bind, and
        /// our mesh must not be drawn with the donor's textures. Texture failures never get here (TexturesLoaded false).
        /// </summary>
        private static void FixOverride(ModelLODMeshEntry entry, Material over)
        {
            if (over == null) return;
            var mesh = entry._renderer?.TryCast<SkinnedMeshRenderer>()?.sharedMesh;
            if (mesh == null || !OurMeshes.TryGetValue(mesh.Pointer, out var imp) || !imp.TexturesLoaded) return;
            ApplyTextures(imp, over);
        }

        [HarmonyPatch(typeof(ModelLODMeshEntry), nameof(ModelLODMeshEntry.Bind), typeof(Material), typeof(Mesh), typeof(ModelRenderTexture))]
        internal static class Bind3
        {
            private static void Prefix(ref Material material, ref Mesh mesh)
            {
                try
                {
                    var ours = OurMesh(mesh, out var imp);
                    if (ours == null) return;
                    var mat = OurMaterial(imp, material);
                    if (mat == null) return;  // mesh and material change together or not at all
                    mesh = ours;
                    material = mat;
                }
                catch (Exception e) { Plugin.Logger.LogError("Bind3 swap: " + e); }
            }

            // the original Bind wrote the donor's painter textures into a live effect copy
            private static void Postfix(ModelLODMeshEntry __instance)
            {
                try { FixOverride(__instance, __instance._override); }
                catch (Exception e) { Plugin.Logger.LogError("Bind3 override fix: " + e); }
            }
        }

        [HarmonyPatch(typeof(ModelLODMeshEntry), nameof(ModelLODMeshEntry.Bind), typeof(Material), typeof(Mesh))]
        internal static class Bind2
        {
            private static void Prefix(ModelLODMeshEntry __instance, ref Material material, ref Mesh mesh)
            {
                try
                {
                    var ours = OurMesh(mesh, out var imp);
                    if (ours == null || material == null) return;
                    // material is either _material (normal) or _override (an active effect)
                    var own = __instance._material;
                    if (own != null && material.Pointer == own.Pointer)
                    {
                        var mat = OurMaterial(imp, material);
                        if (mat == null) return;
                        material = mat;
                    }
                    else if (imp.TexturesLoaded)
                    {
                        ApplyTextures(imp, material);
                    }
                    mesh = ours;
                }
                catch (Exception e) { Plugin.Logger.LogError("Bind2 swap: " + e); }
            }
        }

        [HarmonyPatch(typeof(ModelLODMeshEntry), nameof(ModelLODMeshEntry.Override), typeof(Material))]
        internal static class OverridePatch
        {
            private static void Postfix(ModelLODMeshEntry __instance, Material __result)
            {
                try { FixOverride(__instance, __result); }
                catch (Exception e) { Plugin.Logger.LogError("Override fix: " + e); }
            }
        }
    }
}
