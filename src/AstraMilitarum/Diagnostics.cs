using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using KingArt.Application.ApplicationSequenceTasks;
using KingArt.BattleLib.Config;
using KingArt.Data;

namespace AstraMilitarum
{
    internal static class Patching
    {
        /// <summary>Read-only hooks for milestone M0: prove the plugin loads, hooks fire and data can be enumerated.</summary>
        public static void ApplyDiagnostics(Harmony harmony)
        {
            harmony.PatchAll(typeof(AvailableFactionsLog));
            harmony.PatchAll(typeof(DataDumpBeforeSystems));
            Plugin.Logger.LogInfo("Diagnostic hooks installed: BattleSlotConfig.GetAvailableFactionsAsList, InitializeSystemsTask.Run");
        }
    }

    /// <summary>Logs the faction list each time a battle slot builds its faction dropdown (once per distinct list).</summary>
    [HarmonyPatch(typeof(BattleSlotConfig), nameof(BattleSlotConfig.GetAvailableFactionsAsList))]
    internal static class AvailableFactionsLog
    {
        private static readonly HashSet<string> Seen = new();

        private static void Postfix(BattleSlotConfig __instance, Il2CppSystem.Collections.Generic.List<Faction> __result)
        {
            try
            {
                var names = new List<string>();
                if (__result != null)
                    for (int i = 0; i < __result.Count; i++)
                        names.Add(__result[i].ToString());
                string line = $"mask={__instance.AvailableFactions} -> [{string.Join(", ", names)}]";
                if (Seen.Add(line))
                    Plugin.Logger.LogInfo("Faction dropdown: " + line);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning("AvailableFactionsLog failed: " + e.Message);
            }
        }
    }

    /// <summary>All game data is registered by the time systems are initialised; list it once.</summary>
    [HarmonyPatch(typeof(InitializeSystemsTask), nameof(InitializeSystemsTask.Run))]
    internal static class DataDumpBeforeSystems
    {
        private static bool done;

        private static void Prefix()
        {
            if (done) return;
            done = true;
            try
            {
                var sb = new StringBuilder();
                int total = 0;
                total += Dump<UnitData>(sb);
                total += Dump<StructureData>(sb);
                total += Dump<ConstructionOptionData>(sb);
                total += Dump<ResearchData>(sb);
                total += Dump<UpgradeData>(sb);
                total += Dump<StratagemData>(sb);
                total += Dump<StratagemCollectionData>(sb);
                total += Dump<VeterancyData>(sb);

                foreach (string id in new[] { "unit_imp_commander_default", "unit_imp_guardsman_lasgun_default", "bdg_imp_production1_s1", "bdg_spm_hq_s1", "con_spm_production1_s1" })
                    Plugin.Logger.LogInfo($"  probe {id}: {(Has(id) ? "registered" : "MISSING")}");

                if (Plugin.DumpIds.Value)
                {
                    string file = Path.Combine(Paths.BepInExRootPath, "AstraMilitarum-ids.txt");
                    File.WriteAllText(file, sb.ToString());
                    Plugin.Logger.LogInfo($"Registered data: {total} objects, listed in {file}");
                }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Data dump failed: " + e);
            }
        }

        private static int Dump<T>(StringBuilder sb) where T : AbstractScriptableData<T>
        {
            var dict = AbstractScriptableData<T>.DataByName;
            int count = dict?.Count ?? 0;
            Plugin.Logger.LogInfo($"  {typeof(T).Name}: {count}");
            sb.AppendLine($"## {typeof(T).Name} ({count})");
            if (dict == null) return 0;
            var keys = new List<string>();
            foreach (var pair in dict) keys.Add(pair.Key);
            keys.Sort(StringComparer.Ordinal);
            foreach (var k in keys) sb.AppendLine(k);
            return count;
        }

        private static bool Has(string id) =>
            AbstractScriptableData<UnitData>.DataByName.ContainsKey(id)
            || AbstractScriptableData<StructureData>.DataByName.ContainsKey(id)
            || AbstractScriptableData<ConstructionOptionData>.DataByName.ContainsKey(id);
    }
}
