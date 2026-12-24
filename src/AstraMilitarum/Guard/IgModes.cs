using System;
using System.Collections.Generic;
using KingArt.BattleLib.BattlePlan;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Data;
using KingArt.Data;
using F = KingArt.BattleLib.Config.Faction;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.7 part C: more match types for the Guard (build 7153, final recipe section 4). The match type comes from the map.
    /// Domination needs nothing. Maelstrom drops a crate for a team and names it by the faction of one of its slots; the templates
    /// list factions 1 to 4, and a drop for a slot of any other faction is skipped. So the Guard gets a drop config of its own, and a
    /// Guard match adds it to its own battle plan (WireDropzone). Defence works on the maps whose scripts know no factions
    /// (DefenceMaps). Which maps the lobby offers: Skirmish.Eligible.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string DropzoneImp = "dropzone_skirmish_imp";
        /// <summary>The text key the game builds from that id when one of its crates is taken (IgText holds the text).</summary>
        internal const string DropzoneTaken = "scrolling_text_" + DropzoneImp + "_crate_collected";
        private const string DropzoneSpm = "dropzone_skirmish_spm", DropzoneCrate = "cbd_spm_cratedropzone";

        /// <summary>[General] Maelstrom and DefenceMaps, set in Plugin.Load.</summary>
        internal static bool MaelstromOn = true;
        internal static bool DefenceMapsOn = true;
        /// <summary>The drop config is registered, whatever MaelstromOn says: a loaded match keeps its Guard drops. The lobby offers the
        /// Maelstrom maps when both are true. Final when Inject ends.</summary>
        internal static bool DropzoneReady { get; private set; }

        /// <summary>The Defence maps the Guard can play. The other two of the menu start with resource crates whose script knows factions 1
        /// to 4 only (SpawnBattleSlotCrateScriptingAction), and one of them with a second set of starting units.</summary>
        internal static readonly HashSet<string> DefenceMaps = new HashSet<string>
            { "HiveCity_Manufactorum_HiveCity_01_Wave_Defense_02", "GreenHell_RuinedForest_WaveDefense_02" };

        // ---- Maelstrom -------------------------------------------------------------------------------------------

        /// <summary>The Space Marine config under our id: the same crate (Imperial, neutral, any faction may take it), beacon and texts.
        /// CustomLocaKey is a text stem, not a key: the HUD appends _drop_landed, _next_drop and so on.</summary>
        private static DropzoneData PrepareDropzone()
        {
            var src = Get<DropzoneData>(DropzoneSpm);
            var d = Copy<DropzoneData>(DropzoneSpm, DropzoneImp);
            Check(d.SimulationData != null && !SameObject(d.SimulationData, src.SimulationData), DropzoneImp + ": simulation data missing or shared with the source");
            Check(d.CrateData?.Identifier == DropzoneCrate, $"{DropzoneImp}: crate {d.CrateData?.Identifier}");
            Check(SameObject(d.BeaconData, src.BeaconData), DropzoneImp + ": beacon");
            Check(d.SimulationData.CustomLocaKey == "dropzone_skirmish", $"{DropzoneImp}: text stem '{d.SimulationData.CustomLocaKey}'");
            return d;
        }

        /// <summary>False (logged): the Maelstrom maps stay closed to the Guard. A config that registered and then failed its check is
        /// inert, nothing names it.</summary>
        private static bool RegisterDropzone(DropzoneData d)
        {
            try
            {
                Register(d);
                DropzoneSimulationData sim = null, vanilla = null;
                Check(AbstractSimulationData<DropzoneSimulationData>.TryGetEntry(DropzoneImp, out sim) && sim != null, DropzoneImp + " has no simulation data");
                Check(AbstractSimulationData<DropzoneSimulationData>.TryGetEntry(DropzoneSpm, out vanilla) && vanilla != null && !SameObject(sim, vanilla), DropzoneSpm + ": simulation data");
                Check(sim.CrateDataIdentifier == DropzoneCrate && vanilla.CrateDataIdentifier == DropzoneCrate && sim.BeaconDataIdentifier == vanilla.BeaconDataIdentifier,
                    $"{DropzoneImp}: sim crate '{sim.CrateDataIdentifier}', beacon '{sim.BeaconDataIdentifier}'");
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Imperial Guard Maelstrom config (M2.7) failed; the Maelstrom maps stay closed to the Guard: " + e);
                return false;
            }
        }

        /// <summary>At the start of a Guard match on a Maelstrom map: the template's four faction configs plus ours, in this match's plan. The
        /// game applies the template once more when it builds the battle (GameModeSystem..ctor 03150630) and skips the properties the
        /// plan names in TemplateOverrides, so FactionConfigs goes in there. A plan that comes here again (restart) is left as it
        /// is. Never throws; a failure leaves the plan as it was loaded: drops for the Guard are skipped.</summary>
        internal static void WireDropzone(ScenarioConfig sc, BattlePlanConfig plan)
        {
            if (sc == null || sc.SelectedGameMode != GameMode.Dropzone) return;
            try
            {
                Check(DropzoneReady, "no " + DropzoneImp);
                var modes = plan?.Data?.GameModesData;
                IGameModeData mode = null;
                var dz = modes != null && modes.TryGetValue(GameMode.Dropzone, out mode) ? mode?.TryCast<DropzoneGameModeData>() : null;
                Check(dz != null, "the battle plan has no Dropzone data");
                dz.ApplyTemplate();   // reads the template file anew and respects the plan's overrides
                var configs = dz.FactionConfigs;
                var listed = new HashSet<F>();
                for (int i = 0; configs != null && i < configs.Count; i++) if (configs[i] != null) listed.Add(configs[i].Faction);
                Check(listed.IsSupersetOf(new[] { F.SpaceMarine, F.Ork, F.Necron, F.AdeptusMechanicus }),
                    $"template {dz.TemplateIdentifier} lists the factions [{string.Join(", ", listed)}]");
                // both lists hold classes or strings: generic Add is safe
                if (!listed.Contains(F.ImperialGuard)) configs.Add(new DropzoneFactionConfig { Faction = F.ImperialGuard, ConfigIdentifier = DropzoneImp });
                var overrides = dz.TemplateOverrides ?? (dz.TemplateOverrides = new Il2CppSystem.Collections.Generic.List<string>());
                if (!overrides.Contains(nameof(dz.FactionConfigs))) overrides.Add(nameof(dz.FactionConfigs));
                var read = new List<string>();
                for (int i = 0; i < configs.Count; i++) read.Add($"{configs[i]?.Faction}:{configs[i]?.ConfigIdentifier}");
                var kept = new List<string>();
                for (int i = 0; i < overrides.Count; i++) kept.Add(overrides[i]);
                Plugin.Logger.LogInfo($"Imperial Guard Maelstrom: FactionConfigs [{string.Join(", ", read)}], mode {dz.DropzoneMode}, " +
                                      $"template {dz.TemplateIdentifier}, overrides [{string.Join(", ", kept)}]");
            }
            catch (Exception e) { Plugin.Logger.LogError("Imperial Guard Maelstrom: the drops for the Guard could not be set up and will be skipped: " + e); }
        }
    }
}
