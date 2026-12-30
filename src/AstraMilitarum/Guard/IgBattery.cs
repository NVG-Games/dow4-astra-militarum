using System;
using System.Collections.Generic;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Systems;
using KingArt.Data;
using Rotorz.Games.Reflection;
using F = KingArt.BattleLib.Config.Faction;
using Object = UnityEngine.Object;
using SimCond = KingArt.BattleLib.Data.Conditions;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.4 part D: the Field Ordnance Battery as an Enginseer construction (build 7087, research notes m24, final
    /// recipe section 6). A second id beside the Field Fortification stratagem's battery (bdg_imp_ordnance_skm), which must
    /// keep its single finished phase (a construction stratagem spawns the site phase when there is one, 031A85F9). This one
    /// gets the AdMech ghost and the Space Marine large-turret site in front of its finished phase, a T2 gate (Tactica
    /// Control) and a limit of 3 (ghosts and sites count). Both batteries share a Bombast clone with range 70. Prepared,
    /// validated, registered and published in its own isolation: a failure leaves the Enginseer's M2.2 panel.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string BatteryBuilt = "bdg_imp_ordnance_s1", ConBattery = "con_imp_ordnance_s1", BatteryWeapon = "wpn_imp_ordnance_skm";
        internal const int BatteryLimit = 3;
        /// <summary>[P] ROSTER 1.2 row 9; vanilla 50.</summary>
        internal static float BatteryRange = 70f;
        /// <summary>[P] construction points (seconds with one Enginseer).</summary>
        internal static float BatteryBuildPoints = 25f;
        /// <summary>The Field Fortification's battery uses the range-70 weapon too.</summary>
        internal static bool BatteryRangeOnStratagem = true;
        /// <summary>Fallback switch: true shows the Space Marine large-turret hologram as the ghost instead of the battery
        /// preview.</summary>
        internal static bool BatteryGhostFromMarker = false;
        internal static bool BatteryReady { get; private set; }
        /// <summary>The range-70 weapon registered; the stratagem battery may use it from then on (Fortification's Late).</summary>
        internal static bool BatteryWeaponReady { get; private set; }

        private sealed class BatteryContent
        {
            internal WeaponSharedData Weapon;
            internal StructureData Battery;
            internal ConstructionOptionData Con;
        }

        // ---- prepare ----------------------------------------------------------------------------------------

        private static BatteryContent PrepareBattery(TierContent t)
        {
            string vanilla = VanillaBatteryPrint();
            var b = new BatteryContent();
            b.Weapon = Copy<WeaponSharedData>("wpn_imp_ordnance_bombast", BatteryWeapon);
            b.Weapon.MaxRange = BatteryRange;                                     // -> sim _maxRange (01188EBD), read by every range check
            b.Battery = GuardStructure("bdg_imp_ordnance_bombast_s1", BatteryBuilt, null);  // faction 5, vanilla texts and card, no spawn tags
            WeaponOf(b.Battery).WeaponSharedData = b.Weapon;                     // stats only; prefab, AnimCtrl and AimBone stay (turret rotation)
            GraftBuilderPhases(b.Battery, "bdg_spm_turretlarge_base_s1", BatteryBuildPoints, siteHp: 1500, siteArmour: 4, ghostFromMarker: BatteryGhostFromMarker);   // [P]
            b.Con = ConstructionOption("con_spm_turretlarge_base_s1", ConBattery, b.Battery,
                Costs((ResourceType.Requisition, 400f), (ResourceType.Power, 60f)), "UnitCardSpriteAtlas$$Square_UnitCard_IMP_ordnance");  // [P] DESIGN 3.3
            var conds = Conds(b.Con.Conditions, ConBattery);                    // the turretlarge con has none
            var tier = StructureGate(t.Tactica, onlyWhenFailing: false);        // T2, "Requires structure: Tactica Control"
            tier.Id = StableId(ConBattery + "/tactica");
            conds.Add(tier);
            conds.Add(LimitGate(b.Battery, BatteryLimit));
            ValidateBattery(b, t);
            Check(VanillaBatteryPrint() == vanilla, "a battery edit reached vanilla data");
            return b;
        }

        /// <summary>The battery's one structure-level WeaponData (checked by its aim bone: the AnimCtrl field is a non-blittable
        /// struct, never read).</summary>
        private static WeaponData WeaponOf(StructureData s)
        {
            var w = new List<WeaponData>();
            foreach (var i in Items(s.UnitySystemData)) { var x = i?.TryCast<WeaponData>(); if (x != null) w.Add(x); }
            Check(w.Count == 1 && w[0].AimBone == "aim_target", s.Identifier + ": expected the Bombast WeaponData");
            return w[0];
        }

        /// <summary>"Build limit: N" (the vanilla line with $amount$, 0116A450). Counts ghosts and sites too (032DC7E0); a UI
        /// lock only, as every construction-option condition: the card, and the placement click (IgHud.PlacementLimit).</summary>
        private static HasStructureConditionData LimitGate(StructureData target, int limit)
        {
            var c = StructureGate(target, onlyWhenFailing: false);   // fresh donor copy, LocaOverride ""
            c.Id = StableId(target.Identifier + "/limit");
            c.SimulationData.Amount = limit;
            c.SimulationData.IncludesAllStructuresPhases = true;
            c.SimulationData.Inverse = true;                          // applied per condition part (032799E0)
            return c;
        }

        private static Func<AbstractConditionConfigData, bool> IsLimitGate(StructureData target, int limit) => c =>
        {
            var h = c.TryCast<HasStructureConditionData>();
            var s = h?.SimulationData;
            return s != null && h.Structure?.Pointer == target.Pointer && s.Amount == limit && s.IncludesAllStructuresPhases && s.Inverse;
        };

        /// <summary>M2.5 (D17): limit 1 with its own line. For Amount &lt;= 1 the vanilla text is "Must not have structure: X"
        /// (0116A450 +0xD1); a non-empty LocaOverride is localized and shown as is (+0x11..+0x9F).</summary>
        private static HasStructureConditionData LimitGateOne(StructureData target)
        {
            var c = LimitGate(target, 1);
            c.LocaOverride = IgText.LimitOneKey;
            return c;
        }

        private static Func<AbstractConditionConfigData, bool> IsLimitGateOne(StructureData target) =>
            c => IsLimitGate(target, 1)(c) && c.LocaOverride == IgText.LimitOneKey;

        /// <summary>
        /// Ghost (AdMech) and site (the donor's) in front of a structure that has only its finished phase: the builder is
        /// ordered only when phase 0 is not a marker and no site builds itself (032C0CA0, 0326ACA0). BuilderPhases (M2.1) needs
        /// three Space Marine phases and cannot be reused.
        /// </summary>
        private static void GraftBuilderPhases(StructureData s, string siteDonorId, float points, int siteHp, int siteArmour, bool ghostFromMarker)
        {
            var phases = s.StructurePhases._list;
            Check(phases.Count == 1 && Phase<FinishedStructurePhaseData>(s, 0) != null, s.Identifier + ": expected one finished phase");
            var siteDonor = Object.Instantiate(Get<StructureData>(siteDonorId).Cast<Object>()).Cast<StructureData>();
            var marker = Phase<ConstructionMarkerPhaseData>(siteDonor, 0) ?? throw new InvalidOperationException(siteDonorId + ": no marker at 0");
            var site = Phase<ConstructionSitePhaseData>(siteDonor, 1) ?? throw new InvalidOperationException(siteDonorId + ": no site at 1");
            var ghostDonor = Object.Instantiate(Get<StructureData>("bdg_adm_production1_s1").Cast<Object>()).Cast<StructureData>();
            var ghost = Phase<GhostPreviewPhaseData>(ghostDonor, 0) ?? throw new InvalidOperationException("bdg_adm_production1_s1 has no ghost phase");
            // M2.5 (recipe §19): the donor copies' site and ghost are edited below; never the vanilla objects (an Instantiate may
            // keep a [SerializeReference] object shared, D16). The battery's m24 print showed none shared; checked before the edit.
            var vsite = Phase<ConstructionSitePhaseData>(Get<StructureData>(siteDonorId), 1);
            var vghost = Phase<GhostPreviewPhaseData>(Get<StructureData>("bdg_adm_production1_s1"), 0);
            Check(site.Pointer != vsite?.Pointer && ghost.Pointer != vghost?.Pointer
                  && (site.TimedEffects == null || (site.TimedEffects.Pointer != vsite?.TimedEffects?.Pointer
                      && (site.TimedEffects._list == null || site.TimedEffects._list.Pointer != vsite?.TimedEffects?._list?.Pointer))),
                $"{s.Identifier}: a donor phase ({siteDonorId} site or the AdMech ghost) is shared with vanilla");
            ghost.Id = StableId(s.Identifier + "/ghost");
            // the structure's own preview (the vanilla convention), or the site donor's hologram (as M2.1); a parameter since
            // M2.5, so the Forward Command does not depend on a battery switch
            ghost.StructurePrefab = ghostFromMarker ? marker.StructurePrefab : s.GhostPreviewPrefab;
            ghost._simulationData.DistanceToConstructorToTriggerConstruction = GhostTriggerDistance;
            site.Id = StableId(s.Identifier + "/site");
            var ss = site._simulationData;
            ss.AutoGainedConstructionPointsPerSecond = 0f;   // else no builder is ordered (0326ACA0)
            ss.MaxConstructionPoints = points;
            ss._maxHealth = siteHp;
            ss._armor = siteArmour;
            ss.GameplayTags = new Il2CppReferenceArray<TypeReference>(0);   // the donor's TypeStructure_Turret
            site.TimedEffects?._list?.Clear();                              // the drop-pod damage circle and force would hit the Enginseer
            site.ConstructionStartedEffects?._list?.Clear();                // empty on the donor; defensive
            phases.Insert(0, site);                                         // StructurePhaseDataList: a class list, Insert is safe
            phases.Insert(0, ghost);
        }

        // ---- validation (throws: the battery is left out) ----------------------------------------------------

        private static void ValidateBattery(BatteryContent b, TierContent t)
        {
            var s = b.Battery;
            var ghost = Phase<GhostPreviewPhaseData>(s, 0);
            var site = Phase<ConstructionSitePhaseData>(s, 1);
            var finished = Phase<FinishedStructurePhaseData>(s, 2);
            Check(s.StructurePhases._list.Count == 3 && ghost != null && site != null && finished != null, BatteryBuilt + ": phases are not [ghost, site, finished]");
            var ss = site._simulationData;
            Check(ss.AutoGainedConstructionPointsPerSecond == 0f && ss.MaxConstructionPoints == BatteryBuildPoints && (site.TimedEffects?._list?.Count ?? 0) == 0
                  && ss._maxHealth == 1500 && ss._armor == 4, BatteryBuilt + ": site (auto points, construction points, timed effects, health or armour)");
            Check(ghost._simulationData.DistanceToConstructorToTriggerConstruction == GhostTriggerDistance && !string.IsNullOrEmpty(ghost.StructurePrefab?.AssetGUID),
                BatteryBuilt + ": ghost trigger distance or prefab");
            var vanillaFinished = Phase<FinishedStructurePhaseData>(Get<StructureData>("bdg_imp_ordnance_bombast_s1"), 0);
            Check(vanillaFinished != null && finished.Pointer != vanillaFinished.Pointer && !string.IsNullOrEmpty(finished.StructurePrefab?.AssetGUID)
                  && finished.StructurePrefab.AssetGUID == vanillaFinished.StructurePrefab?.AssetGUID, BatteryBuilt + ": the finished phase is shared or has another prefab");
            Check((s.SpawnlordTags?.Length ?? 0) == 0 && s.SimulationData.Faction == F.ImperialGuard, BatteryBuilt + ": spawn tags or faction");
            var w = b.Weapon;
            Check(WeaponOf(s).WeaponSharedData?.Pointer == w.Pointer && w.MaxRange == BatteryRange && w.ArmorPenetration == 11 && ((int)w.Extensions & 0x40) == 0,
                $"{BatteryWeapon}: range {w.MaxRange}, AP {w.ArmorPenetration}, or not on the battery");
            CheckConditions(b.Con.Conditions, ConBattery, IsStructureGate(t.Tactica), IsLimitGate(s, BatteryLimit));
            var fx = b.Con.ConstructionPlacementEffects?._list;
            var spawn = fx != null && fx.Count == 1 ? fx[0]?.TryCast<SpawnStructureActionConfigData>() : null;
            Check(spawn != null && spawn.Structure?.Pointer == s.Pointer && spawn.SimulationData.StructurePhase == StructurePhaseSpawnOption.FirstPhase,
                ConBattery + ": placement does not spawn the battery's first phase");
            var cs = b.Con.SimulationData;
            Check(CostOf(cs._buildCost, ResourceType.Requisition) == 400f && CostOf(cs._buildCost, ResourceType.Power) == 60f
                  && !string.IsNullOrEmpty(b.Con.CardIdentifier), ConBattery + ": cost or card");
            var e = cs._skirmishOverrides?._serializedOverrideEntries;
            for (int i = 0; e != null && i < e.Length; i++)
                Check(e[i] == null || !e[i].Contains("|OVERRIDE_KEY_ResourceCost|"), ConBattery + ": a cost override is left");
        }

        /// <summary>A text print of the vanilla objects the battery copies from (compared before and after).</summary>
        private static string VanillaBatteryPrint()
        {
            var sb = new StringBuilder();
            var bat = Get<StructureData>("bdg_imp_ordnance_bombast_s1");
            sb.Append("battery:").Append(bat.StructurePhases._list.Count).Append('/').Append(WeaponOf(bat).WeaponSharedData?._identifier);
            sb.Append("\nweapon:").Append(Get<WeaponSharedData>("wpn_imp_ordnance_bombast").MaxRange);
            var tl = Get<StructureData>("bdg_spm_turretlarge_base_s1");
            var site = Phase<ConstructionSitePhaseData>(tl, 1);
            sb.Append("\nturretlarge:").Append(tl.StructurePhases._list.Count).Append('/').Append(Phase<ConstructionMarkerPhaseData>(tl, 0) != null)
              .Append('/').Append(site?._simulationData?.AutoGainedConstructionPointsPerSecond).Append('/').Append(site?.TimedEffects?._list?.Count)
              .Append('/').Append(site?._simulationData?.MaxConstructionPoints).Append('/').Append(site?._simulationData?.GameplayTags?.Length);
            sb.Append("\nghost:").Append(Phase<GhostPreviewPhaseData>(Get<StructureData>("bdg_adm_production1_s1"), 0)?._simulationData?.DistanceToConstructorToTriggerConstruction);
            return sb.ToString();
        }

        // ---- register, drop, publish ------------------------------------------------------------------------

        private static bool RegisterBattery(BatteryContent b)
        {
            try
            {
                Register(b.Weapon);
                WeaponSharedSimulationData w = null;
                Check(AbstractSimulationData<WeaponSharedSimulationData>.TryGetEntry(BatteryWeapon, out w) && w != null && w._maxRange == BatteryRange,
                    $"{BatteryWeapon}: sim max range {w?._maxRange}");
                BatteryWeaponReady = true;   // a complete registered weapon: the stratagem battery may use it from here on
                Register(b.Battery);
                Register(b.Con);
                CheckBatterySim();
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Field Ordnance Battery (M2.4) could not be registered; the Enginseer does not build it: " + e);
                return false;
            }
        }

        private static void PublishBattery(BatteryContent b)
        {
            Constructions.Add(ConBattery);   // made Visible at StartLocal (MakeConstructionsVisible)
            BatteryReady = true;
        }

        /// <summary>What the simulation made of the battery and its option (throws).</summary>
        private static void CheckBatterySim()
        {
            StructureSimulationData s = null;
            Check(AbstractSimulationData<StructureSimulationData>.TryGetEntry(BatteryBuilt, out s) && s != null, BatteryBuilt + " has no simulation data");
            var phases = s.StructureSimPhases;
            var ghost = phases != null && phases.Count == 3 ? phases[0]?.TryCast<GhostPreviewPhaseSimulationData>() : null;
            var site = phases != null && phases.Count == 3 ? phases[1]?.TryCast<ConstructionSitePhaseSimulationData>() : null;
            Check(s.Faction == F.ImperialGuard && !s.CanConstructByItself && ghost != null && ghost.DistanceToConstructorToTriggerConstruction == GhostTriggerDistance
                  && site != null && site.MaxConstructionPoints == BatteryBuildPoints && site.AutoGainedConstructionPointsPerSecond == 0f,
                $"{BatteryBuilt}: faction {s.Faction}, builds itself {s.CanConstructByItself}, {phases?.Count} sim phases, ghost {ghost != null}, site {site != null}");
            ConstructionOptionSimulationData c = null;
            Check(AbstractSimulationData<ConstructionOptionSimulationData>.TryGetEntry(ConBattery, out c) && c != null, ConBattery + " has no simulation data");
            int n = c.Conditions?.Length ?? 0;
            var tier = n == 2 ? c.Conditions[0]?.TryCast<SimCond.HasStructureConditionSimulationData>() : null;
            var limit = n == 2 ? c.Conditions[1]?.TryCast<SimCond.HasStructureConditionSimulationData>() : null;
            Check(c.StructureIdentifier == BatteryBuilt && c.Faction == F.ImperialGuard && c.Provider == ConstructionOptionProvider.Unit
                  && tier != null && tier.StructureIdentifier == TacticaControl && tier.Amount == 1 && !tier.Inverse
                  && limit != null && limit.StructureIdentifier == BatteryBuilt && limit.Amount == BatteryLimit && limit.IncludesAllStructuresPhases && limit.Inverse,
                $"{ConBattery}: structure {c.StructureIdentifier}, faction {c.Faction}, provider {c.Provider}, {n} conditions " +
                $"(tier {tier?.StructureIdentifier} {tier?.Amount}, limit {limit?.StructureIdentifier} {limit?.Amount} all phases {limit?.IncludesAllStructuresPhases} inverse {limit?.Inverse})");
        }

        // ---- self-test after registration (non-fatal) ----------------------------------------------------------

        private static void SelfTestBattery(List<string> problems)
        {
            try { CheckBatterySim(); }
            catch (Exception e) { problems.Add(e.Message); }
            WeaponSharedSimulationData w = null;
            if (!AbstractSimulationData<WeaponSharedSimulationData>.TryGetEntry("wpn_imp_ordnance_bombast", out w) || w == null || w._maxRange != 50f)
                problems.Add($"wpn_imp_ordnance_bombast: sim max range {w?._maxRange} (expected 50)");
            if (!Constructions.Contains(ConBattery)) problems.Add(ConBattery + " missing from the construction list");
        }
    }
}
