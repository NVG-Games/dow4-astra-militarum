using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AstraMilitarum.Import;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.Dow.Pool;
using KingArt.Rendering.DecalBaker;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AstraMilitarum.Models
{
    /// <summary>
    /// Dresses the Guard's own units and buildings in the converted models. Only looks change: the simulation never sees any of this, so players
    /// with and without the older games can play together.
    ///
    /// The game takes every model from a pool whose key is "identifier + prefab", so an instance belongs to one unit or building for life.
    /// ModelInstance.Bind calls SetupModelLODController once per new instance, after the identifier is known and before the outline collects the
    /// renderers it highlights and paints. That is where we step in.
    ///
    /// Buildings: the game's renderers are switched off (forceRenderingOff, which the game itself never touches) and ours are added below the joint
    /// that drops from orbit while the building is set up. All stages are covered: the ghost under the cursor, construction, the finished
    /// building and its destruction.
    ///
    /// Units: a skinned renderer gets its mesh and material anew at every change of the level of detail, in ModelLODMeshEntry.Bind, so the swap
    /// happens there, for the entries that were noted when the instance was made. Hit and dissolve effects copy the material and write the
    /// game's textures into the copy (Override); ours go in after that.
    ///
    /// Anything that fails is logged once and leaves the stand-in model.
    /// </summary>
    internal static partial class ModelSwap
    {
        /// <summary>How one of the Guard's things wears a converted model.</summary>
        private sealed class Look
        {
            public string Model;
            /// <summary>The joint that brings a building down from orbit while it is set up.</summary>
            public string Follow = "root_JNT";
            /// <summary>Renderers below an object of this name stay: the ground plate of a requisition point.</summary>
            public string Keep;
        }

        /// <summary>By the identifier of the structure or model data.</summary>
        private static readonly Dictionary<string, Look> Looks = new Dictionary<string, Look>(StringComparer.Ordinal)
        {
            [Guard.IgContent.Barracks] = new Look { Model = "infantry_command" },
            [Guard.IgContent.TacticaControl] = new Look { Model = "tactica_control" },
            [Guard.IgContent.MechCommand] = new Look { Model = "mechanized_command" },
            [Guard.IgContent.ArmCommand] = new Look { Model = "armoured_command" },
            [Guard.IgContent.Generator] = new Look { Model = "plasma_generator" },
            [Guard.IgContent.ListeningPosts[0]] = new Look { Model = "vox_relay_1", Keep = "bdg_com_requisition" },
            [Guard.IgContent.ListeningPosts[1]] = new Look { Model = "vox_relay_2", Keep = "bdg_com_requisition" },
            [Guard.IgContent.ListeningPosts[2]] = new Look { Model = "vox_relay_3", Keep = "bdg_com_requisition" },
            [Guard.IgContent.ValkyriePad] = new Look { Model = "landing_pad" },
            [Guard.IgContent.MdlKasrkin] = new Look { Model = "kasrkin" },
            [Guard.IgContent.MdlKasrkinSgt] = new Look { Model = "kasrkin" },
            [Guard.IgContent.KasrkinCarrierId("meltagun")] = new Look { Model = "kasrkin_meltagun" },
            [Guard.IgContent.KasrkinCarrierId("plasmagun")] = new Look { Model = "kasrkin_plasmagun" },
            [Guard.IgContent.MdlSharpshooter] = new Look { Model = "sharpshooter" },
            [Guard.IgContent.CommissarModel] = new Look { Model = "commissar" },
            [Guard.IgContent.LemanRussVehicle] = new Look { Model = "leman_russ" },
            [Guard.IgContent.ChimeraVehicle] = new Look { Model = "chimera" },
            [Guard.IgContent.HellhoundVehicle] = new Look { Model = "hellhound" },
            [Guard.IgContent.BasiliskVehicle] = new Look { Model = "basilisk" },
        };

        /// <summary>A point of ours on a vehicle where a gun's fire appears. The Rogal Dorn's own points lie at the Dorn's muzzles; the game's
        /// animator puts them back every frame, so ours hangs below one of them.</summary>
        internal sealed class Muzzle
        {
            /// <summary>Name of the point in the converted model.</summary>
            public string Point;
            /// <summary>The transform it moves with, a direct child of the vehicle.</summary>
            public string Follow;
            /// <summary>The Dorn's own point: its place without a converted model, and always its direction.</summary>
            public string Stand;
            /// <summary>What the weapon data names; a path, so the game finds it without a search.</summary>
            public string Path => Follow + "/astra_muzzle_" + Point;
        }

        /// <summary>By vehicle identifier; filled by the content before any vehicle exists.</summary>
        internal static readonly Dictionary<string, List<Muzzle>> Muzzles = new Dictionary<string, List<Muzzle>>(StringComparer.Ordinal);
        /// <summary>The hooks are in, so weapon data may name our muzzle points.</summary>
        internal static bool MuzzlesOn { get; private set; }
        /// <summary>For the test plan.</summary>
        internal static int MuzzlesPlaced { get; private set; }
        internal static bool HasLook(string identifier) => Looks.ContainsKey(identifier);

        /// <summary>A converted model and the Unity objects made from it, which live until the game closes.</summary>
        private sealed class Converted
        {
            public string Name;
            public ModelFile File;
            public Dictionary<string, TextureFile> Pictures;   // null once they are on the graphics card
            public readonly Dictionary<string, Texture2D> Textures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
            public readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>(StringComparer.Ordinal);
            public Mesh[] Meshes;   // one per part of a building
            public Mesh Skinned;
            public bool Broken;

            public void Fail(string what, Exception e)
            {
                Broken = true;
                Plugin.Logger.LogError($"Model {Name}: {what}; the stand-in stays: {e}");
            }

            public void Upload()
            {
                if (Pictures == null) return;
                foreach (var (file, picture) in Pictures) Textures[file] = MeshBuilder.Texture(picture, Name + "/" + file);
                Pictures = null;
            }
        }

        private sealed class Worn { public ModelLODMeshEntry Entry; public Converted Model; public List<Renderer> Others; }

        private sealed class Collapse { public GameObject Instance; public Transform Body; public float Height, Start; public bool Shown; }

        private static readonly object Gate = new object();   // guards Ready: the converter works on its own thread
        private static readonly Dictionary<string, Converted> Ready = new Dictionary<string, Converted>(StringComparer.Ordinal);
        /// <summary>Entries of unit models that wear ours. The value holds the entry, so its address cannot be used for another one.</summary>
        private static readonly Dictionary<IntPtr, Worn> Entries = new Dictionary<IntPtr, Worn>();
        private static readonly Dictionary<IntPtr, Converted> OurMeshes = new Dictionary<IntPtr, Converted>(), OurMaterials = new Dictionary<IntPtr, Converted>();
        private static readonly List<Collapse> Collapses = new List<Collapse>();
        private static readonly HashSet<string> Logged = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Models that are loaded and not broken, for the test plans.</summary>
        internal static List<string> Loaded { get { lock (Gate) return Ready.Values.Where(m => !m.Broken).Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToList(); } }
        /// <summary>Unit models whose mesh the game has drawn, and models that were given up, for the test plans.</summary>
        internal static readonly HashSet<string> Drawn = new HashSet<string>(StringComparer.Ordinal);
        internal static List<string> GivenUp { get { lock (Gate) return Ready.Values.Where(m => m.Broken).Select(m => m.Name).ToList(); } }
        /// <summary>What was dressed so far: "identifier/prefab" to its number, for the test plans.</summary>
        internal static readonly Dictionary<string, int> Dressed = new Dictionary<string, int>(StringComparer.Ordinal);

        public static void Install(Harmony harmony)
        {
            foreach (var hook in new[] { typeof(NewInstance), typeof(Bind3), typeof(Bind2), typeof(OverridePatch), typeof(NewFlight) }) harmony.CreateClassProcessor(hook).Patch();
            MuzzlesOn = true;
            // Unity runs it once per frame on the main thread; the test driver uses it, too
            harmony.Patch(AccessTools.Method(typeof(UnitySynchronizationContext), nameof(UnitySynchronizationContext.ExecuteTasks)),
                          postfix: new HarmonyMethod(AccessTools.Method(typeof(ModelSwap), nameof(Tick))));
        }

        // ---- loading -----------------------------------------------------------------------------------------------------

        /// <summary>Converts what is missing and reads all files, on a thread of its own with low priority. It touches no game object.</summary>
        public static void Start(string folder, string gameFolder, string steamFolder)
        {
            new Thread(() =>
            {
                try
                {
                    var missing = Importer.Missing(folder);
                    var have = Recipes.All.Except(missing).ToList();
                    foreach (var r in have) Read(folder, r.Name);   // what is there can be used while the rest is made
                    if (missing.Count > 0)
                    {
                        using var games = OldGames.Open(OldGames.Libraries(gameFolder, steamFolder), s => Plugin.Logger.LogInfo("Old models: " + s));
                        if (games.Dow1 == null && games.Dow2 == null)
                            Plugin.Logger.LogInfo("Old models: neither Dawn of War Gold nor Dawn of War II: Retribution is installed; the Guard keeps its stand-in models");
                        foreach (var r in missing)
                            if (Importer.Run(games, new List<Recipe> { r }, folder, s => Plugin.Logger.LogInfo("Old models: " + s)) > 0) Read(folder, r.Name);
                    }
                    Plugin.Logger.LogInfo($"Old models: {Loaded.Count} of {Recipes.All.Count} ready [{string.Join(", ", Loaded)}]");
                }
                catch (Exception e) { Plugin.Logger.LogError("Old models could not be prepared; the Guard keeps its stand-ins: " + e); }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "AstraMilitarum models" }.Start();
        }

        private static void Read(string folder, string name)
        {
            try
            {
                var c = new Converted { Name = name, File = ModelFile.Read(Path.Combine(folder, name + ".amsh")), Pictures = new Dictionary<string, TextureFile>(StringComparer.Ordinal) };
                foreach (var m in c.File.Materials)
                    foreach (var (_, file) in m.Textures)
                        if (!c.Pictures.ContainsKey(file)) c.Pictures[file] = TextureFile.Read(Path.Combine(folder, file));
                lock (Gate) Ready[name] = c;
            }
            catch (Exception e) { Plugin.Logger.LogError($"Model {name} cannot be read; the stand-in stays: {e.Message}"); }
        }

        private static Converted Get(string model)
        {
            lock (Gate) return Ready.TryGetValue(model, out var c) && !c.Broken ? c : null;
        }

        // ---- a new instance of a model -----------------------------------------------------------------------------------

        [HarmonyPatch(typeof(ModelInstance), nameof(ModelInstance.SetupModelLODController), typeof(GameObject))]
        internal static class NewInstance
        {
            private static void Postfix(ModelInstance __instance, GameObject instance)
            {
                try
                {
                    string id = __instance._Descriptor_k__BackingField?.Identifier;
                    if (id == null || instance == null || !Looks.TryGetValue(id, out var look)) return;
                    var model = Get(look.Model);
                    if (Muzzles.TryGetValue(id, out var muzzles)) AddMuzzles(id, muzzles, model, instance.transform);
                    if (model == null) return;
                    if (model.File.Rig.Length > 0) DressUnit(id, model, instance);
                    else
                    {
                        try { DressBuilding(id, look, model, instance); }
                        catch (Exception e) { model.Fail($"{id} could not wear it", e); }
                    }
                }
                catch (Exception e) { Plugin.Logger.LogError("Old models, new instance: " + e); }
            }
        }

        private static void Count(string id, GameObject instance)
        {
            string key = id + "/" + instance.name.Replace("(Clone)", "");
            Dressed[key] = Dressed.TryGetValue(key, out int n) ? n + 1 : 1;
            if (n == 0) Plugin.Logger.LogInfo($"Old models: {key} dressed");
        }

        // ---- buildings ---------------------------------------------------------------------------------------------------

        private static void DressBuilding(string id, Look look, Converted model, GameObject instance)
        {
            string prefab = instance.name;
            bool ghost = prefab.Contains("_preview"), wreck = prefab.Contains("_destruction");
            Transform root = instance.transform, joint = null;
            if (prefab.Contains("_buildup")) foreach (var t in instance.GetComponentsInChildren<Transform>(true)) if (t.name == look.Follow) { joint = t; break; }

            var theirs = new List<Renderer>();
            Material paint = null, any = null;
            foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
            {
                if (r.TryCast<MeshRenderer>() == null && r.TryCast<SkinnedMeshRenderer>() == null) continue;   // particles stay
                if (look.Keep != null && Below(r.transform, look.Keep)) continue;
                var m = r.sharedMaterial;
                if (m != null) { any ??= m; if (paint == null && m.HasProperty("_ArmyPainter")) paint = m; }
                theirs.Add(r);
            }
            if (theirs.Count == 0) return;   // an effect or a marker
            if (ghost ? any == null : paint == null)
            {
                if (Logged.Add(prefab)) Plugin.Logger.LogWarning($"Old models: {prefab} has no material to work with; the stand-in stays");
                return;
            }

            model.Upload();
            model.Meshes ??= model.File.Parts.Select(MeshBuilder.Rigid).ToArray();
            var added = new List<GameObject>();
            try
            {
                for (int i = 0; i < model.Meshes.Length; i++)
                {
                    var part = model.File.Parts[i];
                    var go = new GameObject("astra_" + part.Name);
                    added.Add(go);
                    go.layer = theirs[0].gameObject.layer;
                    go.transform.SetParent(root, false);                       // the converter works in the building's own space
                    if (joint != null) go.transform.SetParent(joint, true);    // from here on it moves with the joint
                    go.AddComponent(Il2CppType.Of<MeshFilter>()).Cast<MeshFilter>().sharedMesh = model.Meshes[i];
                    var materials = new Il2CppReferenceArray<Material>(part.Submeshes.Count);
                    for (int s = 0; s < part.Submeshes.Count; s++) materials[s] = ghost ? any : BuildingMaterial(model, part.Submeshes[s].Material, paint);
                    // the setter of sharedMaterials is stripped from the game; this one is the same engine call
                    go.AddComponent(Il2CppType.Of<MeshRenderer>()).Cast<MeshRenderer>().materials = materials;
                }
            }
            catch
            {
                foreach (var go in added) Object.Destroy(go);
                throw;
            }
            foreach (var r in theirs) r.forceRenderingOff = true;
            foreach (var l in instance.GetComponentsInChildren<Light>(true)) l.enabled = false;   // lamps of rooms that are gone
            if (wreck) Collapses.Add(new Collapse { Instance = instance, Body = added[0].transform, Height = Height(model.File.Parts[0]) });
            Count(id, instance);
        }

        private static float Height(ModelFile.Part p)
        {
            float top = 0;
            for (int i = 1; i < p.Positions.Length; i += 3) top = MathF.Max(top, p.Positions[i]);
            return top;
        }

        private static bool Below(Transform t, string name)
        {
            for (; t != null; t = t.parent) if (t.name.StartsWith(name, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>The game's building material with our pictures. The army colours come later, per building, from the game's painter.</summary>
        private static Material BuildingMaterial(Converted model, int index, Material source)
        {
            var ours = model.File.Materials[index];
            if (model.Materials.TryGetValue(ours.Name, out var m) && m != null) return m;
            m = new Material(source) { name = "astra_" + ours.Name, hideFlags = HideFlags.DontUnloadUnusedAsset };
            foreach (var (slot, file) in ours.Textures) Put(m, slot, model.Textures[file]);
            // a wreck's material moves its vertices by a table made for the game's mesh
            m.DisableKeyword("_VERTEXANIMATION_TEXTURE");
            m.EnableKeyword("_VERTEXANIMATION_NONE");
            m.SetFloat("_Enable_Army_Colors", 1f);
            return model.Materials[ours.Name] = m;
        }

        private static void Put(Material m, string slot, Texture t)
        {
            if (t == null) return;
            if (m.HasProperty(slot)) m.SetTexture(slot, t);
            else if (Logged.Add("slot:" + slot)) Plugin.Logger.LogWarning($"Old models: shader '{m.shader?.name}' has no {slot}");
        }

        /// <summary>Once per frame: a destroyed building sinks into the dust of the game's explosion.</summary>
        internal static void Tick()
        {
            if (Bare.Count > 0)
            {
                try { Paint(); }
                catch (Exception e) { Bare.Clear(); Plugin.Logger.LogError("Old models, the Valkyrie's material: " + e); }
            }
            if (Collapses.Count == 0) return;
            try
            {
                for (int i = Collapses.Count - 1; i >= 0; i--)
                {
                    var c = Collapses[i];
                    if (c.Instance == null || c.Body == null) { Collapses.RemoveAt(i); continue; }
                    bool shown = c.Instance.activeInHierarchy;   // the pool keeps instances ready long before they are needed
                    if (shown && !c.Shown) c.Start = Time.time;
                    c.Shown = shown;
                    if (!shown) continue;
                    float t = Math.Clamp((Time.time - c.Start - 0.35f) / 2.6f, 0f, 1f), fall = t * t;
                    c.Body.localPosition = new Vector3(0, -1.1f * c.Height * fall, 0);
                    c.Body.localRotation = Quaternion.Euler(7f * fall, 0, i % 2 == 0 ? 5f * fall : -5f * fall);
                }
            }
            catch (Exception e)
            {
                Collapses.Clear();
                Plugin.Logger.LogError("Old models, collapse: " + e);
            }
        }

        /// <summary>Also without a converted model: the vehicle's weapon data names these points.</summary>
        private static void AddMuzzles(string id, List<Muzzle> muzzles, Converted model, Transform root)
        {
            foreach (var m in muzzles)
            {
                Transform follow = root.Find(m.Follow), stand = root.Find(m.Stand);
                if (follow == null || stand == null)
                {
                    if (Logged.Add(id + m.Point)) Plugin.Logger.LogError($"Old models: {id} has no {(follow == null ? m.Follow : m.Stand)}; its {m.Point} gun shows no fire");
                    continue;
                }
                Vector3 at = stand.position;
                if (model != null) foreach (var (name, x, y, z) in model.File.Points) if (name == m.Point) at = root.TransformPoint(new Vector3(x, y, z));
                var point = new GameObject(m.Path.Substring(m.Path.IndexOf('/') + 1)).transform;
                point.SetParent(root, false);
                point.SetPositionAndRotation(at, stand.rotation);
                point.SetParent(follow, true);
                MuzzlesPlaced++;
            }
        }

        // ---- units -------------------------------------------------------------------------------------------------------

        private static void DressUnit(string id, Converted model, GameObject instance)
        {
            var lod = instance.GetComponent<ModelLODController>();
            if (lod == null || lod._entries == null) return;
            Worn worn = null;
            var others = new List<Renderer>();
            foreach (var e in lod._entries)
            {
                var r = e?._renderer;
                if (r == null) continue;
                if (worn == null && r.name == "main" && r.TryCast<SkinnedMeshRenderer>() != null) worn = new Worn { Entry = e, Model = model, Others = others };
                else others.Add(r);
            }
            if (worn == null)
            {
                if (Logged.Add(id)) Plugin.Logger.LogWarning($"Old models: {id} has no main renderer; the stand-in stays");
                return;
            }
            if (Entries.Count > 512) foreach (var dead in Entries.Where(x => x.Value.Entry._renderer == null).Select(x => x.Key).ToList()) Entries.Remove(dead);
            Entries[worn.Entry.Pointer] = worn;
            Count(id, instance);
        }

        /// <summary>Our mesh for this entry, or null: not ours, or it cannot be made.</summary>
        private static Mesh OurMesh(ModelLODMeshEntry entry, Mesh mesh, out Worn worn)
        {
            if (mesh == null || !Entries.TryGetValue(entry.Pointer, out worn) || worn.Model.Broken) { worn = null; return null; }
            var model = worn.Model;
            if (model.Skinned != null) return model.Skinned;
            try
            {
                model.Upload();
                model.Skinned = MeshBuilder.Skinned(model.File, mesh);
                OurMeshes[model.Skinned.Pointer] = model;
                return model.Skinned;
            }
            catch (Exception e) { model.Fail($"it does not fit mesh {mesh.name}", e); return null; }
        }

        /// <summary>A copy of the unit's material with our pictures, or null if it cannot be made.</summary>
        private static Material UnitMaterial(Converted model, Material source)
        {
            if (source == null) return null;
            if (OurMaterials.ContainsKey(source.Pointer)) return source;
            string key = source.name + "|" + source.shader?.name;
            if (model.Materials.TryGetValue(key, out var m) && m != null) return m;
            try
            {
                m = new Material(source) { name = source.name + "+" + model.Name, hideFlags = HideFlags.DontUnloadUnusedAsset };
                Apply(model, m);
                OurMaterials[m.Pointer] = model;
                return model.Materials[key] = m;
            }
            catch (Exception e) { model.Fail("its material failed", e); return null; }
        }

        private static void Apply(Converted model, Material m)
        {
            foreach (var (slot, file) in model.File.Materials[0].Textures) Put(m, slot, model.Textures[file]);
        }

        /// <summary>
        /// An active effect copy on an entry that shows our mesh gets our pictures back. This holds even when the model was given up later: the
        /// entry shows our mesh until its next bind, and it must not be drawn with the game's pictures.
        /// </summary>
        private static void FixOverride(ModelLODMeshEntry entry, Material over)
        {
            if (over == null) return;
            var mesh = entry._renderer?.TryCast<SkinnedMeshRenderer>()?.sharedMesh;
            if (mesh != null && OurMeshes.TryGetValue(mesh.Pointer, out var model)) Apply(model, over);
        }

        /// <summary>The stand-in's tracks and other pieces: our mesh has its own, a model that was given up needs them back.</summary>
        private static void ShowOthers(Worn worn, bool on)
        {
            foreach (var r in worn.Others) if (r != null) r.forceRenderingOff = !on;
        }

        [HarmonyPatch(typeof(ModelLODMeshEntry), nameof(ModelLODMeshEntry.Bind), typeof(Material), typeof(Mesh), typeof(ModelRenderTexture))]
        internal static class Bind3
        {
            private static void Prefix(ModelLODMeshEntry __instance, ref Material material, ref Mesh mesh)
            {
                if (Entries.Count == 0) return;
                try
                {
                    var ours = OurMesh(__instance, mesh, out var worn);
                    var m = ours == null ? null : UnitMaterial(worn.Model, material);
                    if (m == null)   // mesh and material change together or not at all
                    {
                        if (Entries.TryGetValue(__instance.Pointer, out worn) && worn.Model.Broken) ShowOthers(worn, true);
                        return;
                    }
                    mesh = ours;
                    material = m;
                    ShowOthers(worn, false);
                    Drawn.Add(worn.Model.Name);
                }
                catch (Exception e) { Plugin.Logger.LogError("Old models, bind: " + e); }
            }

            // the original wrote the game's pictures into a live effect copy
            private static void Postfix(ModelLODMeshEntry __instance)
            {
                if (OurMeshes.Count == 0) return;
                try { FixOverride(__instance, __instance._override); }
                catch (Exception e) { Plugin.Logger.LogError("Old models, bind effect: " + e); }
            }
        }

        [HarmonyPatch(typeof(ModelLODMeshEntry), nameof(ModelLODMeshEntry.Bind), typeof(Material), typeof(Mesh))]
        internal static class Bind2
        {
            private static void Prefix(ModelLODMeshEntry __instance, ref Material material, ref Mesh mesh)
            {
                if (Entries.Count == 0) return;
                try
                {
                    var ours = OurMesh(__instance, mesh, out var worn);
                    if (ours == null || material == null) return;
                    // the material is either _material (normal) or _override (an active effect)
                    var own = __instance._material;
                    if (own != null && material.Pointer == own.Pointer)
                    {
                        var m = UnitMaterial(worn.Model, material);
                        if (m == null) return;
                        material = m;
                    }
                    else Apply(worn.Model, material);
                    mesh = ours;
                }
                catch (Exception e) { Plugin.Logger.LogError("Old models, bind effect mesh: " + e); }
            }
        }

        [HarmonyPatch(typeof(ModelLODMeshEntry), nameof(ModelLODMeshEntry.Override), typeof(Material))]
        internal static class OverridePatch
        {
            private static void Postfix(ModelLODMeshEntry __instance, Material __result)
            {
                if (OurMeshes.Count == 0) return;
                try { FixOverride(__instance, __result); }
                catch (Exception e) { Plugin.Logger.LogError("Old models, effect: " + e); }
            }
        }
    }
}
