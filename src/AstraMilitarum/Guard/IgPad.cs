using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Public.Control.Orders;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Systems;
using KingArt.Data;
using Vectrics;
using F = KingArt.BattleLib.Config.Faction;
using Object = UnityEngine.Object;
using SimCond = KingArt.BattleLib.Data.Conditions;
using Tag = KingArt.BattleLib.Public.Tag;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.5 part V (build 7087, research notes m25, final recipe section 9): the Valkyrie Landing Pad, a copy of the
    /// Space Marine Thunderhawk Relay (T2, limit 1): units that enter go to the reserve, healed, and can be redeployed by
    /// air (the Thunderhawk ids are hard-coded; a Valkyrie comes in v2). It needs a Guard reserve: BattlePlanSystem hands
    /// every ReserveData to the slots of its faction at tick 0 (InitializeReserves 009807F0), and campaign missions, the
    /// c00m01 prologue and Last Stand have faction-5 slots. So rsv_imp_main is registered with faction 99 (no slot has it)
    /// and armed (faction 5) only from the Game.StartLocal prefix of a Guard skirmish to the next StartLocal or StartClient
    /// (ArmReserve; the replay gap is documented there), the pattern of the stratagem collection. Prepared, validated,
    /// registered and published in its own isolation. No vanilla Guard unit may enter a structure (no EntererData), so the
    /// squad and Sentinel clones get their own (GivePadEnterers, m25 run 1).
    /// </summary>
    internal static partial class IgContent
    {
        internal const string ValkyriePad = "bdg_imp_valkyriepad_s1", ConValkyriePad = "con_imp_valkyriepad_s1", GuardReserve = "rsv_imp_main";
        private const string PadCard = "UnitCardSpriteAtlas$$Icon_con_spm_redeployment_s1";
        internal const int PadLimit = 1, PadReserveSlots = 3;   // [P]
        /// <summary>fix3: the pad's capacity is its own EnterableSimulationData.UnitSlots (the relay's 3, F12). Entered units stay
        /// occupants until they deploy (HandleReservistDeployedMessage 007CF7E0); a full pad refuses the next one
        /// (CanUnitEnterStructure 007CA900, EnterStructure 007CAEF0). Pad entries take no reserve slot: a Thunderhawk reservist
        /// with an entrance structure is added with isUsingSlot false and no IsReserveFull check (AddUnitToReserveAction.Execute
        /// 031BA9D2), so PadReserveSlots never limits the pad (vanilla relay parity; m25 run 3: 0/3 used with three squads in).
        /// The HUD's reserve counter, if it shows the used slots, stays at 0 as for the relay [I].</summary>
        internal const int PadCapacity = 3;
        internal static float PadBuildPoints = 15f;             // [P]
        internal static bool PadReady { get; private set; }
        /// <summary>No slot has faction 99: slots use -1, 0 and 1..5.</summary>
        private const F ReserveDisarmed = (F)99;
        /// <summary>Set by PublishPad only, so a reserve whose part failed is never armed.</summary>
        private static ReserveData _reserve;
        /// <summary>The bases of which only one may be inside at a time (vanilla lists the Dreadnought and Invictor): EnterStructure
        /// sets IsMaxUnitOccupying when a unit whose non-empty BaseUnitIdentifier is listed enters; CanUnitEnterStructure then
        /// refuses only other listed bases (infantry still enters); the flag clears when that unit deploys (007CF7E0).</summary>
        private static readonly string[] PadMaxOne = { "unit_imp_sentinel_base", "unit_imp_rogaldorntank_base", "unit_adm_knightcastellan_base" };

        private sealed class PadContent
        {
            internal ReserveData Reserve;
            internal StructureData Pad;
            internal ConstructionOptionData Con;
        }

        // ---- prepare ----------------------------------------------------------------------------------------

        private static PadContent PreparePad(TierContent t)
        {
            string vanilla = VanillaPadPrint();
            var p = new PadContent();
            // the reserve: its own sim object (the registry entry is this very object, 00EBB360), checked before any write
            var r = p.Reserve = Copy<ReserveData>("rsv_spm_main", GuardReserve);
            foreach (var vid in new[] { "rsv_spm_main", "rsv_nec_main" })
            {
                var v = Get<ReserveData>(vid);
                Check(r.SimulationData != null && r.SimulationData.Pointer != v.SimulationData?.Pointer, $"{GuardReserve}: sim data shared with {vid}");
                Check(r.UnitySystemData?._list != null && r.UnitySystemData._list.Pointer != v.UnitySystemData?._list?.Pointer, $"{GuardReserve}: system list shared with {vid}");
            }
            r.UnitySystemData._list.Clear();                       // the 9 Space Marine reserve production options
            r.SimulationData.Faction = ReserveDisarmed;            // armed per match (ArmReserve)
            r.SimulationData.MaxReserveSlots = PadReserveSlots;
            r.DefaultDeployDataIdentifier = "deploy_spm_thunderhawk";   // valid, so AddReserveAction logs nothing (031B9310)

            const string src = "bdg_spm_redeployment_s1";
            var s = p.Pad = GuardStructure(src, ValkyriePad, PadCard);
            Check(OwnUi(s, src) != null, src + ": UIEntityData shared with vanilla or missing");
            OwnName(s, ValkyriePad);                               // the role "Utility Structure" stays
            CheckOwnPhases(s, src);                                // before BuilderPhases writes phase 0, the site and its effects
            BuilderPhases(s, src);                               // [marker, site, finished] -> [AdMech ghost + relay hologram, site auto 0, finished]
            StablePhaseIds(s);                                     // BuilderPhases gives the ghost a random id
            Phase<ConstructionSitePhaseData>(s, 1)._simulationData.MaxConstructionPoints = PadBuildPoints;
            DropTag(Phase<FinishedStructurePhaseData>(s, 2)._simulationData, "Bdg_Spm_Redeployment");   // the SPM capacity research never applies

            var enter = Find<EnterableData>(s.UnitySystemData) ?? throw new InvalidOperationException(src + " has no EnterableData");
            var venter = Find<EnterableData>(Get<StructureData>(src).UnitySystemData);
            // the condition list wrapper is checked too: an empty list may come back null (Conds), and Conds would then create
            // the list on a shared wrapper
            Check(enter.Pointer != venter?.Pointer && enter.MaxOneUnits != null && enter.MaxOneUnits.Pointer != venter?.MaxOneUnits?.Pointer
                  && enter.Conditions != null && enter.Conditions.Pointer != venter?.Conditions?.Pointer
                  && (enter.Conditions._list == null || enter.Conditions._list.Pointer != venter?.Conditions?._list?.Pointer), src + ": EnterableData shared with vanilla");
            var max = enter.MaxOneUnits;                           // List<UnitData>, a class list
            max.Clear();
            foreach (var id in PadMaxOne) max.Add(Get<UnitData>(id));
            // the Necron HQ's "reserve not full" condition (Inverse). For the pad it is the "this slot has a reserve" guard:
            // IsReserveFull is true for a slot without one (0322B8B0), and pad entries never fill the reserve (see PadCapacity)
            var nec = Object.Instantiate(Get<StructureData>("bdg_nec_hq_s1").Cast<Object>()).Cast<StructureData>();
            var notFull = Find<EnterableData>(nec.UnitySystemData).Conditions._list[0].Cast<IsReserveFullConditionData>();
            Check(notFull.SimulationData != null && notFull.SimulationData.Inverse, "bdg_nec_hq_s1: the reserve condition changed");
            notFull.Id = StableId(ValkyriePad + "/reservefull");
            Conds(enter.Conditions, ValkyriePad + " EnterableData").Add(notFull);

            p.Con = ConstructionOption("con_spm_redeployment_s1", ConValkyriePad, s, Costs((ResourceType.Requisition, 200f), (ResourceType.Power, 30f)), PadCard);   // [P]
            var conds = Conds(p.Con.Conditions, ConValkyriePad);   // none on the donor
            var tier = StructureGate(t.Tactica, onlyWhenFailing: false);
            tier.Id = StableId(ConValkyriePad + "/tactica");
            conds.Add(tier);
            conds.Add(LimitGateOne(s));                            // D17
            ValidatePad(p, t);
            Check(VanillaPadPrint() == vanilla, "a pad edit reached vanilla data");
            return p;
        }

        private static void ValidatePad(PadContent p, TierContent t)
        {
            var s = p.Pad;
            var ghost = Phase<GhostPreviewPhaseData>(s, 0);
            var site = Phase<ConstructionSitePhaseData>(s, 1);
            var fin = Phase<FinishedStructurePhaseData>(s, 2);
            Check(s.StructurePhases._list.Count == 3 && ghost != null && site != null && fin != null, ValkyriePad + ": phases are not [ghost, site, finished]");
            Check(ghost._simulationData.DistanceToConstructorToTriggerConstruction == GhostTriggerDistance && ghost.Id == StableId(ValkyriePad + "/ghost")
                  && !string.IsNullOrEmpty(ghost.StructurePrefab?.AssetGUID), ValkyriePad + ": ghost");
            var ss = site._simulationData;
            Check(ss.AutoGainedConstructionPointsPerSecond == 0f && ss.MaxConstructionPoints == PadBuildPoints && (site.TimedEffects?._list?.Count ?? 0) == 0
                  && site.Id == StableId(ValkyriePad + "/site"), ValkyriePad + ": site");
            var vfin = Phase<FinishedStructurePhaseData>(Get<StructureData>("bdg_spm_redeployment_s1"), 2);
            var tags = fin._simulationData.GameplayTags;
            Check(vfin != null && fin.Pointer != vfin.Pointer && !string.IsNullOrEmpty(fin.StructurePrefab?.AssetGUID) && fin.StructurePrefab.AssetGUID == vfin.StructurePrefab?.AssetGUID
                  && (tags?.Length ?? 0) == 1 && TagCount<Tag.Type_Structure>(tags) == 1, $"{ValkyriePad}: finished phase (shared, prefab or {tags?.Length} tags)");
            Check((s.SpawnlordTags?.Length ?? 0) == 0 && s.SimulationData.Faction == F.ImperialGuard, ValkyriePad + ": spawn tags or faction");
            var enter = Find<EnterableData>(s.UnitySystemData);
            var fx = enter?.OnEnteredEffects?._list;
            var add = fx != null && fx.Count == 2 ? fx[0]?.TryCast<AddUnitToReserveActionConfigData>() : null;
            var deploy = add?.DeployActions?._list != null && add.DeployActions._list.Count == 1 ? add.DeployActions._list[0]?.TryCast<DeployReserveEntityActionConfigData>() : null;
            Check(add != null && deploy?.DeployData?._identifier == "deploy_spm_thunderhawk" && add.SimulationData != null && !add.SimulationData.DoesNotUseSlot
                  && fx[1]?.TryCast<HealUnitActionConfigData>() != null, ValkyriePad + ": entering no longer reserves by Thunderhawk and heals");
            var max = new List<string>();
            for (int i = 0; enter.MaxOneUnits != null && i < enter.MaxOneUnits.Count; i++) max.Add(enter.MaxOneUnits[i]?.Identifier);
            Check(string.Join(",", max) == string.Join(",", PadMaxOne), $"{ValkyriePad}: max one [{string.Join(", ", max)}]");
            CheckConditions(enter.Conditions, ValkyriePad + " EnterableData", c => c.TryCast<IsReserveFullConditionData>()?.SimulationData?.Inverse == true);
            CheckConditions(p.Con.Conditions, ConValkyriePad, IsStructureGate(t.Tactica), IsLimitGateOne(s));
            CheckFortCon(p.Con, s, ConValkyriePad, 200f, 30f, PadCard);
            var r = p.Reserve;
            Check(r.SimulationData.Faction == ReserveDisarmed && r.SimulationData.MaxReserveSlots == PadReserveSlots && r.UnitySystemData._list.Count == 0
                  && r.DefaultDeployDataIdentifier == "deploy_spm_thunderhawk" && !r.IsUsingTeleportExitsForDeployment && !r.SimulationData.IsUsingTeleportExitsForDeployment,
                $"{GuardReserve}: faction {(int)r.SimulationData.Faction}, {r.SimulationData.MaxReserveSlots} slots, {r.UnitySystemData._list.Count} options, deploy {r.DefaultDeployDataIdentifier}");
        }

        /// <summary>The vanilla objects the pad copies from, compared before and after Prepare.</summary>
        private static string VanillaPadPrint()
        {
            var sb = new StringBuilder();
            foreach (var id in new[] { "rsv_spm_main", "rsv_nec_main" })
            {
                var r = Get<ReserveData>(id);
                sb.Append(id).Append(':').Append((int)r.SimulationData.Faction).Append('/').Append(r.SimulationData.MaxReserveSlots)
                  .Append('/').Append(r.UnitySystemData?._list?.Count).Append('/').Append(r.DefaultDeployDataIdentifier).Append('\n');
            }
            var rs = Get<StructureData>("bdg_spm_redeployment_s1");
            var relay = Find<EnterableData>(rs.UnitySystemData);
            sb.Append("relay:").Append(relay?.MaxOneUnits?.Count).Append('/').Append(relay?.Conditions?._list?.Count)
              .Append('/').Append(Phase<FinishedStructurePhaseData>(rs, 2)?._simulationData?.GameplayTags?.Length);
            // the phases BuilderPhases, StablePhaseIds and the build points edit on the copy (marker, self-building site)
            var marker = Phase<ConstructionMarkerPhaseData>(rs, 0);
            var site = Phase<ConstructionSitePhaseData>(rs, 1);
            sb.Append("\nrelay phases:").Append(rs.StructurePhases?._list?.Count).Append('/').Append(marker?.Id).Append('/').Append(site?.Id)
              .Append('/').Append(site?._simulationData?.AutoGainedConstructionPointsPerSecond).Append('/').Append(site?._simulationData?.MaxConstructionPoints)
              .Append('/').Append(site?.TimedEffects?._list?.Count);
            var ag = Phase<GhostPreviewPhaseData>(Get<StructureData>("bdg_adm_production1_s1"), 0);   // BuilderPhases' ghost donor
            sb.Append("\nadm ghost:").Append(ag?.Id).Append('/').Append(ag?.StructurePrefab?.AssetGUID).Append('/').Append(ag?._simulationData?.DistanceToConstructorToTriggerConstruction);
            sb.Append("\nnecron hq:").Append(Find<EnterableData>(Get<StructureData>("bdg_nec_hq_s1").UnitySystemData)?.Conditions?._list?.Count);
            sb.Append("\ncon:").Append(Get<ConstructionOptionData>("con_spm_redeployment_s1").Conditions?._list?.Count);
            return sb.ToString();
        }

        // ---- register, drop, publish, arm -------------------------------------------------------------------

        private static bool RegisterPad(PadContent p)
        {
            try
            {
                Register(p.Reserve);   // stays at faction 99 if a later step throws: never armed (_reserve is set in PublishPad)
                Register(p.Pad);
                Register(p.Con);
                CheckPadSim(p);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Valkyrie Landing Pad (M2.5) could not be registered; the Enginseer does not build it: " + e);
                return false;
            }
        }

        private static void DropPad(PadContent p, UnitData enginseer) => DropConstruction(p.Con, enginseer, ValkyriePad);

        private static void PublishPad(PadContent p)
        {
            Constructions.Add(ConValkyriePad);
            _reserve = p.Reserve;
            _pad = p;
            PadReady = true;
        }

        private static PadContent _pad;   // for the self-test

        // ---- who may enter (m25 run 1 fix) ----------------------------------------------------------------------

        /// <summary>The donor of EntererData and ReservableData: an SPM line squad (both components; preparation 25 s, +5 s while a
        /// redeployment from the same structure is under way; 7087 dump m25/fix1). One Instantiate per unit, so every clone owns
        /// its items and their simulation data.</summary>
        private const string EntererDonor = "unit_spm_intercessor_boltrifle_default";

        /// <summary>The Guard clones that may enter the pad, their vanilla source (to prove the system list is their own) and their
        /// reserve preparation time [P]. Vanilla parity (m22 dumps): SPM line squads, Terminators and the Dreadnought/Invictor
        /// walkers are enterers; heroes and the Gladiator/Repulsor tanks are not. So the Commander, Veteran and Lord Commissar
        /// stay out; the Rogal Dorn, the Knight and the Enginseer are a design call (a row here plus their UnitData in the
        /// GivePadEnterers call; the Knight is prepared later, in PrepareStratagems). Consts only: safe static-init order.</summary>
        private static readonly (string Id, string Source, float Prep)[] PadEnterers =
        {
            (CadiansSkm, CadiansSource, 25f), (ShockSkm, ShockSource, 25f), (SpecialWeapons, MeltaSquadSource, 25f),
            (Kasrkin, ShockSource, 25f), (CommandSquad, CadiansSource, 25f), (Sharpshooters, CadiansSource, 25f),   // M2.6: the Sharpshooters (D-E5)
            (Sentinel, "unit_imp_sentinel_multilas_default", 35f), (SentinelMissile, "unit_imp_sentinel_missile", 35f),
            (SentinelPlasma, "unit_imp_sentinel_plasmacannon", 35f),
        };
        /// <summary>The clones that got the two items (for the self-test and the content line).</summary>
        private static readonly List<string> PadEntererIds = new List<string>();

        /// <summary>m25 run 1: nobody entered the pad, without a move or a log. An EnterStructureOrder starts (034FC5E0) and stays
        /// open (034FC7C0) only for a unit whose Unit.CanEnterStructure (+0x48) is set (IsUnitAbleToEnterStructures 034FCC30);
        /// without it IsCompleted returns true at once. The only writer of that flag is UnitSystem.RegisterEnterer 03297AD0, the
        /// sign-in callback of EntererSimulationData, and no vanilla Guard unit carries EntererData (nor ReservableData), so
        /// neither do our clones. (The Bunker and Aegis read another flag, CanEnterManableStructure, from CanEnterCover.) The
        /// listed clones get both from their own copy of the SPM donor. Called while every clone is unregistered; all checks run
        /// before the first Add, so a throw adds nothing. ReservableData is optional for the reserve (AddUnit 0322C6C0 skips the
        /// preparation block without it); it gives the SPM-like preparation time [P].</summary>
        private static void GivePadEnterers(params UnitData[] clones)
        {
            var byId = new Dictionary<string, UnitData>();
            foreach (var u in clones) if (u != null) byId[u.Identifier] = u;
            var vDonor = Get<UnitData>(EntererDonor);
            var vEnter = Find<EntererData>(vDonor.UnitySystemData);
            var vRes = Find<ReservableData>(vDonor.UnitySystemData);
            Check(vEnter?.SimulationData != null && vRes?.SimulationData != null, EntererDonor + ": no EntererData or ReservableData");
            var work = new List<(UnitData Unit, EntererData Enter, ReservableData Res)>();
            foreach (var (id, src, prep) in PadEnterers)
            {
                if (!byId.TryGetValue(id, out var u)) continue;                  // that part is out
                var v = Get<UnitData>(src);
                Check(!AbstractScriptableData<UnitData>.DataByName.ContainsKey(id), id + ": already registered");
                Check(u.UnitySystemData?._list != null && u.UnitySystemData._list.Pointer != v.UnitySystemData?._list?.Pointer,
                    $"{id}: system list shared with {src}");
                Check(Find<EntererData>(u.UnitySystemData) == null && Find<ReservableData>(u.UnitySystemData) == null, id + ": already an enterer");
                var donor = Object.Instantiate(vDonor.Cast<Object>()).Cast<UnitData>();
                var e = Find<EntererData>(donor.UnitySystemData);
                var r = Find<ReservableData>(donor.UnitySystemData);
                Check(e?.SimulationData != null && r?.SimulationData != null
                      && e.Pointer != vEnter.Pointer && e.SimulationData.Pointer != vEnter.SimulationData.Pointer
                      && r.Pointer != vRes.Pointer && r.SimulationData.Pointer != vRes.SimulationData.Pointer,
                    $"{id}: the donor copy shares its enterer/reservable with {EntererDonor}");
                e.Id = StableId(id + "/enterer");
                r.Id = StableId(id + "/reservable");
                r.SimulationData.PreparationTime = prep;                         // the +5 s ongoing-redeployment addition stays the donor's
                work.Add((u, e, r));
            }
            PadEntererIds.Clear();
            foreach (var (u, e, r) in work)
            {
                u.UnitySystemData.Add(e);                                        // class lists: generic Add is safe
                u.UnitySystemData.Add(r);
                PadEntererIds.Add(u.Identifier);
            }
            Plugin.Logger.LogInfo($"Valkyrie Landing Pad: enterers [{string.Join(", ", PadEntererIds)}]");
        }

        /// <summary>
        /// The pad's door. A squad that walked up from afar never got in: it stood 15 m from the pad's centre, its order open, for good (every run of
        /// m25). EnterStructureOrder.IsCompleted (7153: 034FD280; 1 alias; checks the order, the unit and the pad first, answers true when they
        /// rule an entry out) lets a unit in when its centre is within 1 m of the path's end, and that lies on the pad's edge, 11 m from the centre.
        /// The front rank of a Guard squad stands there, the squad's centre 4 m behind it. So a unit of ours is in when its front rank is
        /// there; the entry itself is the game's own call. This is simulation: it must not depend on anything but the simulation's state.
        /// </summary>
        [HarmonyPatch(typeof(EnterStructureOrder), nameof(EnterStructureOrder.IsCompleted))]
        internal static class PadDoor
        {
            /// <summary>[P] From the pad's centre to the unit's: a squad (4 to 6 m from its centre to its front), a single walker.</summary>
            private const float SquadReach = 18f, WalkerReach = 14f;
            private static bool _failed;

            /// <summary>Squads that came in through this door, for the test plans.</summary>
            internal static int Entries { get; private set; }

            private static void Postfix(EnterStructureOrder __instance, int entityId, ref bool __result)
            {
                if (__result || !PadReady) return;
                try
                {
                    int pad = __instance.StructureEntityId;
                    StructureId id = StructureId.Invalid;
                    var structures = Battle.StructureSystem;
                    if (!structures.IsStructure(pad, out id) || structures.GetIdentifier(id) != ValkyriePad) return;
                    KingArt.BattleLib.Entities.Unit unit = null;
                    Vector2D at = default, door = default;
                    if (!Battle.UnitSystem.TryGetUnit(entityId, out unit) || !Battle.SpatialSystem.TryGetPosition(entityId, out at) || !Battle.SpatialSystem.TryGetPosition(pad, out door)) return;
                    float x = at.X - door.X, y = at.Y - door.Y, reach = unit.Identifier is Sentinel or SentinelMissile or SentinelPlasma ? WalkerReach : SquadReach;
                    if (x * x + y * y > reach * reach || !structures.EnterStructure(pad, entityId)) return;
                    __instance._enteredEntityIds.Add(entityId);
                    Entries++;
                    __result = true;
                }
                catch (Exception e)
                {
                    if (!_failed) Plugin.Logger.LogError("Valkyrie Landing Pad, entry: " + e);
                    _failed = true;
                }
            }
        }

        /// <summary>Without the M2.3 wargear the Guard trains the vanilla Cadians and Shock Troops, which can never enter the pad (no
        /// EntererData, and vanilla units are never written). The pad stays in for the other squads and the Sentinels, as the
        /// Dome bunker does (LogDomeVanillaSquads).</summary>
        private static void LogPadVanillaSquads() =>
            Plugin.Logger.LogError("Valkyrie Landing Pad (M2.5): the wargear is out, so the Guard builds the vanilla Cadians and Shock Troops; they cannot enter the pad (the other squads and the Sentinels can)");

        /// <summary>What the simulation made of the reserve, the pad and its option (throws).</summary>
        private static void CheckPadSim(PadContent p)
        {
            ReserveSimulationData mine = null, spm = null, nec = null;
            Check(AbstractSimulationData<ReserveSimulationData>.TryGetEntry(GuardReserve, out mine) && mine != null
                  && mine.Pointer == p.Reserve.SimulationData.Pointer && mine.Faction == ReserveDisarmed && mine.MaxReserveSlots == PadReserveSlots,
                $"{GuardReserve}: sim entry (faction {(int?)mine?.Faction}, {mine?.MaxReserveSlots} slots)");
            Check(AbstractSimulationData<ReserveSimulationData>.TryGetEntry("rsv_spm_main", out spm) && spm != null
                  && spm.Pointer != mine.Pointer && spm.Faction == F.SpaceMarine, "rsv_spm_main changed");
            Check(AbstractSimulationData<ReserveSimulationData>.TryGetEntry("rsv_nec_main", out nec) && nec != null
                  && nec.Pointer != mine.Pointer && nec.Faction == F.Necron, "rsv_nec_main changed");
            // the pad's EnterableData sim, refilled by its Register (00EC5480)
            var es = Find<EnterableData>(p.Pad.UnitySystemData)?.SimulationData;
            var max = new List<string>();
            for (int i = 0; es?.MaxOneUnitIdentifiers != null && i < es.MaxOneUnitIdentifiers.Count; i++) max.Add(es.MaxOneUnitIdentifiers[i]);
            // fix3: and the real capacity (UnitSlots, kept by entered units until they deploy), no entry cooldown
            Check(es != null && string.Join(",", max) == string.Join(",", PadMaxOne) && (es.Conditions?.Length ?? 0) == 1
                  && es.Conditions[0]?.TryCast<SimCond.IsReserveFullSimulationData>()?.Inverse == true
                  && es.UnitSlots == PadCapacity && es.CanBeOccupied && es.EnteringCooldown == 0f,
                $"{ValkyriePad}: enterable sim (max one [{string.Join(", ", max)}], {es?.Conditions?.Length ?? 0} conditions, " +
                $"{es?.UnitSlots} slots, occupied {es?.CanBeOccupied}, cooldown {es?.EnteringCooldown})");
            StructureSimulationData s = null;
            Check(AbstractSimulationData<StructureSimulationData>.TryGetEntry(ValkyriePad, out s) && s != null && s.Faction == F.ImperialGuard && !s.CanConstructByItself,
                ValkyriePad + ": no simulation data, not faction 5 or builds itself");
            ConstructionOptionSimulationData c = null;
            Check(AbstractSimulationData<ConstructionOptionSimulationData>.TryGetEntry(ConValkyriePad, out c) && c != null, ConValkyriePad + " has no simulation data");
            int n = c.Conditions?.Length ?? 0;
            var tier = n == 2 ? c.Conditions[0]?.TryCast<SimCond.HasStructureConditionSimulationData>() : null;
            var limit = n == 2 ? c.Conditions[1]?.TryCast<SimCond.HasStructureConditionSimulationData>() : null;
            Check(c.StructureIdentifier == ValkyriePad && c.Faction == F.ImperialGuard && c.Provider == ConstructionOptionProvider.Unit
                  && tier != null && tier.StructureIdentifier == TacticaControl && tier.Amount == 1 && !tier.Inverse
                  && limit != null && limit.StructureIdentifier == ValkyriePad && limit.Amount == PadLimit && limit.IncludesAllStructuresPhases && limit.Inverse,
                $"{ConValkyriePad}: structure {c.StructureIdentifier}, faction {c.Faction}, provider {c.Provider}, {n} conditions");
        }

        private static void SelfTestPad(List<string> problems)
        {
            try { CheckPadSim(_pad); }   // includes: the reserve is at 99 at boot
            catch (Exception e) { problems.Add(e.Message); }
            if (!Constructions.Contains(ConValkyriePad)) problems.Add(ConValkyriePad + " missing from the construction list");
            // the Guard vehicles match the max-one list by BaseUnitIdentifier (a Copy keeps the serialized string [I])
            var bases = new List<(string Unit, string Base)> { (Sentinel, PadMaxOne[0]), (RogalDorn, PadMaxOne[1]) };
            if (SentinelSwapReady) bases.AddRange(new[] { (SentinelMissile, PadMaxOne[0]), (SentinelPlasma, PadMaxOne[0]) });
            if (Stratagems.Contains(StratKnight)) bases.Add((Knight, PadMaxOne[2]));
            foreach (var (unit, b) in bases)
            {
                UnitSimulationData u = null;
                if (!AbstractSimulationData<UnitSimulationData>.TryGetEntry(unit, out u) || u == null) problems.Add(unit + " not registered");
                else if (u.BaseUnitIdentifier != b) problems.Add($"{unit}: base {u.BaseUnitIdentifier} (the pad's max-one list has {b})");
            }
            // m25 run 1 fix: every listed clone that registered signs in as an enterer with its preparation time; no vanilla source
            // is one (both namespaces have an AbstractSystemData<T>: the sim one is spelled out)
            foreach (var (id, src, prep) in PadEnterers)
            {
                UnitSimulationData us = null;
                if (PadEntererIds.Contains(id) && AbstractSimulationData<UnitSimulationData>.TryGetEntry(id, out us) && us != null)
                {
                    EntererSimulationData es = null;
                    ReservableSimulationData rs = null;
                    bool hasE = KingArt.BattleLib.Data.AbstractSystemData<EntererSimulationData>.TryGetFirstEntry(id, out es) && es != null;
                    bool hasR = KingArt.BattleLib.Data.AbstractSystemData<ReservableSimulationData>.TryGetFirstEntry(id, out rs) && rs != null;
                    if (!hasE || !hasR || rs.PreparationTime != prep)
                        problems.Add($"{id}: enterer {hasE}, reservable {hasR} ({rs?.PreparationTime} s, expected {prep})");
                }
                EntererSimulationData ve = null;
                if (KingArt.BattleLib.Data.AbstractSystemData<EntererSimulationData>.TryGetFirstEntry(src, out ve) && ve != null)
                    problems.Add(src + " (vanilla) is an enterer");
            }
        }

        /// <summary>Faction 5 (armed) from the Game.StartLocal prefix of a Guard skirmish until the next StartLocal or
        /// StartClient, 99 at every other start. Logs every call that names a scenario (StartLocal), else only changes, so a
        /// log shows the disarm before every campaign or Crusade start. M3: Game.StartReplay arms and disarms the same way
        /// (Skirmish.Replays). Never throws.</summary>
        internal static void ArmReserve(bool on, string scenario = null)
        {
            try
            {
                var sim = _reserve?.SimulationData;
                if (sim == null) return;
                foreach (var vid in new[] { "rsv_spm_main", "rsv_nec_main" })
                {
                    ReserveSimulationData v = null;
                    if (AbstractSimulationData<ReserveSimulationData>.TryGetEntry(vid, out v) && v?.Pointer == sim.Pointer)
                    {
                        Plugin.Logger.LogError($"Imperial Guard reserve shares {vid}'s data; never armed");
                        _reserve = null;
                        return;
                    }
                }
                var want = on ? F.ImperialGuard : ReserveDisarmed;
                bool changed = sim.Faction != want;
                sim.Faction = want;   // the registry entry is this object (00EBB360), read live at tick 0 (009807F0)
                if (changed || scenario != null)
                    Plugin.Logger.LogInfo($"Imperial Guard reserve: faction {(int)want} ({(on ? "armed" : "disarmed")}){(scenario != null ? " for " + scenario : "")}");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Imperial Guard reserve (arm {on}): " + e); }
        }
    }
}
