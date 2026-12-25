using System;
using System.Collections.Generic;
using System.Linq;
using Assets.Code.Gameplay.Deploy;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib;
using KingArt.BattleLib.Config;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AstraMilitarum.Models
{
    /// <summary>
    /// The Guard's Valkyrie. In the game the Space Marine Thunderhawk flies for everybody: the names of its flights (delivery, pick-up, bombing run)
    /// are fixed in the code, and all of them take their craft from one pool. So the identifier does not tell whose it is. Each time a flight
    /// comes into view, its owner decides what the craft shows: ours hangs on the joint the animation moves, and is switched on for the Guard and
    /// off for the others. The simulation does not notice.
    /// </summary>
    internal static partial class ModelSwap
    {
        private const string Thunderhawk = "deploy_spm_thunderhawk", ValkyrieModel = "valkyrie", ValkyrieBody = "astra_valkyrie";
        private const string Thrusters = "vehicle_spm_thunderhawk_vfx_config/motion_anchor";

        /// <summary>The right engine's nozzle, in the space of the joint; the left one mirrors it. The Thunderhawk's flames move there.</summary>
        private static readonly Vector3 Nozzle = new Vector3(1.86f, -0.76f, 0.44f);
        /// <summary>From the joint to what holds the thrusters, and their places on the Thunderhawk (the same in all four prefabs of build 7153).</summary>
        private static readonly Vector3 ThrustersAt = new Vector3(6.8f, -0.72f, -7.14f), LeftThruster = new Vector3(-13.61f, 0.98f, 0.23f), RightThruster = new Vector3(-0.01f, 0.98f, 0.23f);

        /// <summary>The joint's siblings on which the flights' timelines light more flames, and those flames' way from the Thunderhawk's engines into
        /// a Valkyrie's nozzle. They burn on the left engine alone for half of a take-off (a slip in the game's own data), so a Valkyrie goes without:
        /// scaled to nothing. What ignores the scale (the heat haze) stays at the nozzle.</summary>
        private static readonly (string Engine, string Anchor, Vector3 Way)[] Flames =
        {
            ("eff_L_engine", "thruster_anchor_l", new Vector3(-4.94f, -0.98f, -6.41f)), ("eff_R_engine", "thruster_anchor_r", new Vector3(4.94f, -0.98f, -6.41f)),
            ("eff_engine", "thruster_anchor_c", new Vector3(0f, 0.15f, -14.08f)),
        };
        private const float FlameScale = 1.5f;

        /// <summary>A Valkyrie that waits until the game has loaded the Thunderhawk's material, which ours is a copy of.</summary>
        private sealed class Unpainted { public MeshRenderer Ours; public Renderer Theirs; public Converted Model; public float Since; }

        private static readonly List<Unpainted> Bare = new List<Unpainted>();

        /// <summary>Flights that showed the Valkyrie, for the test plans.</summary>
        internal static int Flights { get; private set; }

        [HarmonyPatch(typeof(VisualDeploy), nameof(VisualDeploy.SetupVisualPuppet))]
        internal static class NewFlight
        {
            // the game calls it in every frame of a flight and returns at once when the craft is there
            private static void Prefix(VisualDeploy __instance, out bool __state) => __state = __instance._model == null;

            private static void Postfix(VisualDeploy __instance, bool __state)
            {
                if (!__state) return;
                try
                {
                    string id = __instance._config?._identifier;
                    if (id == null || !id.StartsWith(Thunderhawk, StringComparison.Ordinal)) return;
                    var craft = __instance._model?.transform;
                    if (craft == null) return;
                    bool guard = Guard.Skirmish.IgMatchRunning && Battle.BattleParticipantSystem?.GetFaction(__instance._sharedState.BattleSlotId) == Faction.ImperialGuard;
                    Fly(id, craft, guard ? Get(ValkyrieModel) : null);
                }
                catch (Exception e) { Plugin.Logger.LogError("Old models, new flight: " + e); }
            }
        }

        /// <param name="model">Null: the craft is, or becomes again, a Thunderhawk.</param>
        private static void Fly(string id, Transform craft, Converted model)
        {
            var joint = craft.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "root_JNT");
            var ours = joint?.Find(ValkyrieBody);
            if (model == null && ours == null) return;
            var theirs = craft.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r => r.name == "main");
            if (joint == null || theirs == null)
            {
                if (Logged.Add(id)) Plugin.Logger.LogWarning($"Old models: {id} is not built as expected; the Thunderhawk stays");
                return;
            }
            bool wear = model != null;
            if (ours == null)
            {
                try { ours = AddValkyrie(model, joint, theirs); }
                catch (Exception e) { model.Fail(id + " could not wear it", e); return; }
                Count(id, craft.gameObject);
            }
            ours.gameObject.SetActive(wear);
            theirs.forceRenderingOff = wear;

            var thrusters = joint.Find(Thrusters);
            for (int i = 0; thrusters != null && i < thrusters.childCount; i++)
            {
                var t = thrusters.GetChild(i);
                bool left = t.name == "eff_exhaust_thruster_B_L1";
                if (left || t.name == "eff_exhaust_thruster_B_R1")
                {
                    var nozzle = new Vector3(left ? -Nozzle.x : Nozzle.x, Nozzle.y, Nozzle.z) - ThrustersAt;
                    t.localPosition = wear ? nozzle : left ? LeftThruster : RightThruster;
                    t.localScale = Vector3.one * (wear ? 0.6f : 1f);
                }
                else   // engines a Valkyrie does not have: what burns there now, and what the timeline lights later
                {
                    foreach (var r in t.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = wear;
                    t.localScale = Vector3.one * (wear ? 0f : t.name == "eff_exhaust_thruster_B_M1" ? 1f : 0.5f);
                }
            }
            var frame = joint.parent;
            float size = frame.Find("eff_R_engine")?.localScale.x ?? 1f;   // 2 in the bombing run, 1 elsewhere
            foreach (var (engine, anchor, way) in Flames)
            {
                var e = frame.Find(engine);
                var a = e?.Find(anchor);
                if (a == null) continue;
                a.localPosition = wear ? way / size : Vector3.zero;
                a.localScale = Vector3.one * (wear ? 0f : FlameScale);
                if (engine == "eff_engine" && size != 1f) e.localScale = Vector3.one * (wear ? 0f : size);   // the bombing run lights its flames on the engine itself
            }
            if (wear) Flights++;
        }

        private static Transform AddValkyrie(Converted model, Transform joint, Renderer theirs)
        {
            model.Upload();
            model.Meshes ??= model.File.Parts.Select(MeshBuilder.Rigid).ToArray();
            var go = new GameObject(ValkyrieBody);
            try
            {
                go.layer = theirs.gameObject.layer;
                go.transform.SetParent(joint, false);   // the converter works in the space of this joint
                go.AddComponent(Il2CppType.Of<MeshFilter>()).Cast<MeshFilter>().sharedMesh = model.Meshes[0];
                var r = go.AddComponent(Il2CppType.Of<MeshRenderer>()).Cast<MeshRenderer>();
                var known = model.Materials.Values.FirstOrDefault(m => m != null);
                if (known != null) Dress(r, known);   // from an earlier flight: no wait
                else
                {
                    r.forceRenderingOff = true;
                    Bare.Add(new Unpainted { Ours = r, Theirs = theirs, Model = model, Since = Time.time });
                }
                return go.transform;
            }
            catch
            {
                Object.Destroy(go);
                throw;
            }
        }

        /// <summary>Once per frame, while a new Valkyrie has no material yet.</summary>
        private static void Paint()
        {
            for (int i = Bare.Count - 1; i >= 0; i--)
            {
                var b = Bare[i];
                bool gone = b.Ours == null || b.Theirs == null;
                var source = gone ? null : b.Theirs.sharedMaterial;
                if (!gone && source == null) continue;
                Bare.RemoveAt(i);
                if (gone) continue;
                var m = UnitMaterial(b.Model, source);
                if (m == null)   // logged; the Thunderhawk comes back
                {
                    b.Ours.gameObject.SetActive(false);
                    b.Theirs.forceRenderingOff = false;
                    continue;
                }
                Dress(b.Ours, m);
                b.Ours.forceRenderingOff = false;
                Plugin.Logger.LogInfo($"Old models: the first Valkyrie got its material after {Time.time - b.Since:F1} s");
            }
        }

        private static void Dress(MeshRenderer r, Material m)
        {
            var materials = new Il2CppReferenceArray<Material>(1);
            materials[0] = m;
            r.materials = materials;   // the setter of sharedMaterial is stripped from the game
        }
    }
}
