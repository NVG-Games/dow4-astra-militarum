using System;
using System.Collections.Generic;
using System.Text;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.ManableStructure;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Systems;
using KingArt.Data;
using UnityEngine.AddressableAssets;
using F = KingArt.BattleLib.Config.Faction;
using SimAct = KingArt.BattleLib.Data.Actions;
using SimCond = KingArt.BattleLib.Data.Conditions;
using Tag = KingArt.BattleLib.Public.Tag;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.5 parts B, A and E (build 7087, research notes m25, final recipe sections 5, 6 and 10): the Bunker (a
    /// garrison for one squad, T1), the Aegis Defence Line (cover, T1) and the Heavy Weapons Emplacement (T2, only with
    /// Emplacement = true and AegisLook = Off: it takes the Aegis's panel cell). The cover or garrison kind lives on the
    /// prefab (its ManableStructureSceneInformation); the structure only has to be manable. Each part is prepared,
    /// validated, registered and published in its own isolation (Inject); a failure leaves the others and M2.1-M2.4 as
    /// they are. The Bunker registers first: with the Dome look it adds the datasmith's garrison points to the still
    /// unregistered Guard infantry clones, and a failure must be able to take them out again.
    /// </summary>
    internal static partial class IgContent
    {
        internal enum BunkerLooks { Tower, Dome }
        internal enum AegisLooks { Rock, Cuvva, Off }
        internal const string Bunker = "bdg_imp_bunker_s1", ConBunker = "con_imp_bunker_s1", Aegis = "bdg_imp_aegis_s1", ConAegis = "con_imp_aegis_s1",
            Emplacement = "bdg_imp_emplacement_s1", EmplacementFlamer = "bdg_imp_emplacement_flamer_s1", ConEmplacement = "con_imp_emplacement_s1",
            UpgEmplacementFlamer = "upg_imp_emplacement_heavyflamer";
        /// <summary>Prefab GUIDs of the 7087 catalog: the neutral garrison tower (GT4), the rock cover and its site, and the Tower
        /// bunker's ghost, the SPM Hammerfall hologram (bdg_spm_turretlarge_heavybolter_s1_preview, the placement cursor of
        /// bdg_spm_turretlarge_base_s1: octagonal 10.2 x 10.1 m, 7 m high, on the tower's 13.3 x 14.5 m; an Imperial shape, no
        /// lights, no scripts; fix3-ghost.md). All its renderers use Structure_Preview_Hologram and it has no
        /// ManableStructureSceneInformation [V dump]; the field generator's preview has one, so its ghost model registered
        /// "RuntimeEntityId&lt;id&gt;" (00835050) before the finished tower, and the tower's Start logged "Different
        /// manableStructures have the same GUID" (AddStructureInfo 0083E250; m25 runs 1-2, fix2-guid.md). Fallbacks, one
        /// constant each: the AdMech barracks hologram 1c86b42308976324383e2ae6689aaf22 (proven in run 3, 15.4 x 17.5 m) or the
        /// Necron restoration hologram 8d68651bf59154c449b223ebce4b632d (closest in size, but a Necron obelisk with 5 green
        /// point lights).</summary>
        internal const string TowerPrefab = "8b497dd959c1e2245ba43f95f020ff97", RockCover = "89cd5e0ece0451d4b8d42303f3ec06dd",
            RockCoverSite = "ba335fc66e044964e85f7064e7e6c445", TowerGhost = "bac4a0223dbc769419e1182e255b1283";
        /// <summary>Config General.BunkerLook (D7): the map's garrison tower (default, a spike) or the AdMech dome (proven).</summary>
        internal static BunkerLooks BunkerLook = BunkerLooks.Tower;
        /// <summary>Config General.AegisLook (D8): neutral rock (default, a spike), the Ork barricade (proven) or none.</summary>
        internal static AegisLooks AegisLook = AegisLooks.Rock;
        /// <summary>Config General.Emplacement (D3): only with AegisLook = Off (one panel cell).</summary>
        internal static bool EmplacementOn = false;
        /// <summary>The tower prefab has no structure data: the collider of the AdMech barracks (1 shape, 14 vertices).</summary>
        internal static string TowerCollider = "bdg_adm_production1_s1";
        internal static float BunkerBuildPoints = 20f, AegisBuildPoints = 12f, EmplacementBuildPoints = 30f;   // [P]
        internal static bool BunkerReady { get; private set; }
        internal static bool AegisReady { get; private set; }
        internal static bool EmplacementReady { get; private set; }
        /// <summary>The card follows the look, so the Bunker and the Aegis never show the same model (D14).</summary>
        private static string BunkerCard => BunkerLook == BunkerLooks.Dome
            ? "UnitCardSpriteAtlas$$Icon_con_adm_fieldshieldgenerator_s1" : "UnitCardSpriteAtlas$$Icon_con_spm_turretlarge_base_s1";
        private static string AegisCard => AegisLook == AegisLooks.Cuvva || BunkerLook == BunkerLooks.Dome
            ? "UnitCardSpriteAtlas$$con_ork_cover_s1" : "UnitCardSpriteAtlas$$Icon_con_adm_fieldshieldgenerator_s1";
        private const string EmplacementCard = "UnitCardSpriteAtlas$$Icon_con_spm_da_turretlarge_base_s1";
        private static FortContent _bunker;   // for the self-test (the Dome's garrison points)

        private sealed class FortContent
        {
            internal StructureData Structure, Flamer;
            internal ConstructionOptionData Con;
            internal UpgradeData Upgrade;
            internal CoverUnitData ShieldPoints;                                  // Dome only
            internal readonly List<UnitData> CoverUnits = new List<UnitData>();  // Dome only: the clones that got it
        }

        // ---- Bunker ----------------------------------------------------------------------------------------------

        /// <summary>The AdMech field-generator garrison as a Guard bunker: no noosphere, no shield-set tag, ROSTER health; the
        /// Tower look swaps the finished prefab, the collider and the ghost (TowerGhost). Throws (nothing registered) unless every
        /// check passes.</summary>
        private static FortContent PrepareBunker(List<UnitData> guardInfantry)
        {
            const string src = "bdg_adm_shieldsmall_s1";
            string vanilla = VanillaFortPrint();
            var v = Get<StructureData>(src);
            var f = new FortContent();
            var s = f.Structure = GuardStructure(src, Bunker, BunkerCard);
            Check(OwnUi(s, src) != null, src + ": UIEntityData shared with vanilla or missing");   // D16: GuardStructure wrote nothing then
            OwnName(s, Bunker);                                                  // the role "Fortification" stays the source's
            Check(s.UnitySystemData._list.Pointer != v.UnitySystemData._list.Pointer, src + ": system list shared with vanilla");
            RemoveAll(s.UnitySystemData, i => i?.TryCast<NoosphereNetworkPointProviderData>() != null
                                             || i?.TryCast<NoosphereNetworkRangeProviderData>() != null);   // AdMech noosphere
            var ghost = Phase<GhostPreviewPhaseData>(s, 0);
            var site = Phase<ConstructionSitePhaseData>(s, 1);
            var fin = Phase<FinishedStructurePhaseData>(s, 2);
            Check(s.StructurePhases._list.Count == 3 && ghost != null && site != null && fin != null, src + ": expected ghost, site, finished");
            Check(ghost.Pointer != Phase<GhostPreviewPhaseData>(v, 0)?.Pointer && site.Pointer != Phase<ConstructionSitePhaseData>(v, 1)?.Pointer
                  && fin.Pointer != Phase<FinishedStructurePhaseData>(v, 2)?.Pointer, src + ": a phase object is shared with vanilla");
            ghost.Id = StableId(Bunker + "/ghost");
            site.Id = StableId(Bunker + "/site");
            ghost._simulationData.DistanceToConstructorToTriggerConstruction = GhostTriggerDistance;   // 30 (vanilla 5)
            site._simulationData.MaxConstructionPoints = BunkerBuildPoints;
            SetPhaseHealth(site._simulationData, 1000, 5);                       // [P] vanilla 2250 (override)/5
            SetPhaseHealth(fin._simulationData, 2000, 7);                        // ROSTER row 11 (GarrisonTower_Base); vanilla 4500 (override)/6
            DropTag(fin._simulationData, "Set_Shield");                          // the AdMech shield set (buffs keyed on it)
            if (BunkerLook == BunkerLooks.Tower)
            {
                fin.StructurePrefab = new AssetReferenceGameObject(TowerPrefab); // GT4 tower, its scene information on the root
                s.ColliderShapes = Get<StructureData>(TowerCollider).ColliderShapes;   // a shared asset, read only
                // fix2/fix3: the placed ghost and the placement preview without scene information (the SPM Hammerfall
                // hologram), so only the finished tower registers "RuntimeEntityId<id>" (no duplicate-GUID assertion)
                ghost.StructurePrefab = new AssetReferenceGameObject(TowerGhost);
                s.GhostPreviewPrefab = new AssetReferenceGameObject(TowerGhost);
                // site, wreck and effects stay AdMech [I cosmetic]
            }
            f.Con = ConstructionOption("con_adm_shieldsmall_s1", ConBunker, s, Costs((ResourceType.Requisition, 125f), (ResourceType.Power, 15f)), BunkerCard);  // [P]
            NoOutline(f.Con);
            ValidateBunker(f);
            Check(VanillaFortPrint() == vanilla, "a bunker edit reached vanilla data");
            if (BunkerLook == BunkerLooks.Dome) AttachShieldPoints(f, guardInfantry);   // last; undone on any failure
            return f;
        }

        private static void ValidateBunker(FortContent f)
        {
            var s = f.Structure;
            var v = Get<StructureData>("bdg_adm_shieldsmall_s1");
            var vfin = Phase<FinishedStructurePhaseData>(v, 2);
            var fin = CheckFortPhases(s, Bunker, BunkerBuildPoints, 1000, 5, 2000, 7);
            Check(vfin != null && fin.Pointer != vfin.Pointer, Bunker + ": the finished phase is shared");
            var tags = fin._simulationData.GameplayTags;
            Check((tags?.Length ?? 0) == 3 && TagCount<Tag.TypeStructure_Manable>(tags) == 1 && !HasTagNamed(tags, "Set_Shield")
                  && TagCount<Tag.Type_Structure>(tags) == 1, $"{Bunker}: finished tags ({tags?.Length}; Manable, Type_Structure, no Set_Shield expected)");
            Check(s.SimulationData.ManableStructureInfo.IsManableStructure, Bunker + ": not a manable structure");
            int noosphere = 0, links = 0;
            string link = null;
            foreach (var i in Items(s.UnitySystemData))
            {
                if (i?.TryCast<NoosphereNetworkPointProviderData>() != null || i?.TryCast<NoosphereNetworkRangeProviderData>() != null) noosphere++;
                var a = i?.TryCast<AbilityLinkData>();
                if (a != null) { links++; link = a.Ability?._identifier; }
            }
            Check(noosphere == 0 && links == 1 && link == "abi_adm_shieldsmall_selfrepair", $"{Bunker}: {noosphere} noosphere items, {links} ability links ({link})");
            Check(s.SimulationData.Faction == F.ImperialGuard && (s.SpawnlordTags?.Length ?? 0) == 0, Bunker + ": faction or spawn tags");
            if (BunkerLook == BunkerLooks.Tower)
                Check(fin.StructurePrefab?.AssetGUID == TowerPrefab && s.ColliderShapes != null
                      && s.ColliderShapes.Pointer == Get<StructureData>(TowerCollider).ColliderShapes?.Pointer
                      && Phase<GhostPreviewPhaseData>(s, 0)?.StructurePrefab?.AssetGUID == TowerGhost && s.GhostPreviewPrefab?.AssetGUID == TowerGhost,
                    $"{Bunker}: tower prefab, collider or ghost hologram (ghost {Phase<GhostPreviewPhaseData>(s, 0)?.StructurePrefab?.AssetGUID}, preview {s.GhostPreviewPrefab?.AssetGUID})");
            else Check(fin.StructurePrefab?.AssetGUID == vfin.StructurePrefab?.AssetGUID, Bunker + ": the dome prefab changed");
            CheckConditions(f.Con.Conditions, ConBunker);
            CheckFortCon(f.Con, s, ConBunker, 125f, 15f, BunkerCard);
            Check((f.Con.SimulationData.Vertices?.Length ?? 0) == 0, ConBunker + ": the donor's outline is left");
        }

        /// <summary>The prepared Guard infantry clones (the Dome's garrison points): squads, heroes and the Commissar that exist
        /// at Prepare time.</summary>
        private static List<UnitData> GuardInfantry(WargearContent w, SquadContent sws, SquadContent kas, SquadContent cmd, SquadContent snipers,
                                                    CommissarContent c, UnitData commander, UnitData veteran)
        {
            var l = new List<UnitData> { commander, veteran };
            if (w != null) { l.Add(w.Cadians); l.Add(w.Shock); }
            foreach (var p in new[] { sws, kas, cmd, snipers }) if (p != null) l.Add(p.Unit);   // M2.6: the Sharpshooters
            if (c != null) l.Add(c.Unit);
            return l;
        }

        /// <summary>The vanilla unit each Guard infantry clone was copied from (to prove its cover list is its own).</summary>
        private static readonly Dictionary<string, string> InfantrySource = new Dictionary<string, string>
        {
            [CadiansSkm] = CadiansSource, [CommandSquad] = CadiansSource, [ShockSkm] = ShockSource, [Kasrkin] = ShockSource,
            [SpecialWeapons] = MeltaSquadSource, [Commander] = "unit_imp_commander_default", [Commissar] = "unit_imp_commander_default",
            [Veteran] = "unit_imp_veteran_default", [Sharpshooters] = CadiansSource,   // M2.6
        };

        /// <summary>The datasmith's ShieldSmall garrison configuration (read only, never edited).</summary>
        private static CoverUnitData ShieldPoints()
        {
            var l = Get<UnitData>("unit_adm_datasmith_standard_default").CoverConfigurations;
            for (int i = 0; l != null && i < l.Count; i++)
                if (l[i] != null && l[i].Type == ManableStructureType.Garrison && l[i].GarrisonType == GarrisonType.ShieldSmall) return l[i];
            throw new InvalidOperationException("the datasmith has no ShieldSmall garrison points");
        }

        /// <summary>Dome: the ShieldSmall points into every listed clone. Every list is checked before the first Add; any failure
        /// removes what was added.</summary>
        private static void AttachShieldPoints(FortContent f, List<UnitData> units)
        {
            f.ShieldPoints = ShieldPoints();
            foreach (var u in units)
            {
                Check(InfantrySource.TryGetValue(u.Identifier, out var srcId), u.Identifier + ": no known vanilla source");
                var l = u.CoverConfigurations;
                Check(l != null && l.Pointer != Get<UnitData>(srcId).CoverConfigurations?.Pointer, u.Identifier + ": cover list shared with vanilla");
            }
            try
            {
                foreach (var u in units)
                {
                    f.CoverUnits.Add(u);   // first, so a failure below still removes it
                    if (ShieldCount(u, f.ShieldPoints) == 0) u.CoverConfigurations.Add(f.ShieldPoints);   // List<CoverUnitData>: classes
                }
                foreach (var u in f.CoverUnits) Check(ShieldCount(u, f.ShieldPoints) == 1, u.Identifier + ": expected one ShieldSmall entry");
                Check(Get<UnitData>("unit_adm_datasmith_standard_default").CoverConfigurations.Count == 6
                      && Get<UnitData>(CadiansSource).CoverConfigurations.Count == 5, "a garrison-point edit reached vanilla data");
            }
            catch { RemoveShieldPoints(f); throw; }
        }

        private static int ShieldCount(UnitData u, CoverUnitData c)
        {
            int n = 0;
            var l = u.CoverConfigurations;
            for (int i = 0; l != null && i < l.Count; i++) if (l[i]?.Pointer == c.Pointer) n++;
            return n;
        }

        private static void RemoveShieldPoints(FortContent f)
        {
            if (f.ShieldPoints == null) return;
            foreach (var u in f.CoverUnits)
            {
                var l = u.CoverConfigurations;
                for (int i = l.Count - 1; i >= 0; i--) if (l[i]?.Pointer == f.ShieldPoints.Pointer) l.RemoveAt(i);
            }
        }

        /// <summary>The Dome garrisons only units with the datasmith's points; the vanilla squads never get them (D16, N4).</summary>
        private static void LogDomeVanillaSquads() =>
            Plugin.Logger.LogError("Bunker (Dome): the wargear is out, so the Guard builds the vanilla Cadians and Shock Troops; they cannot garrison the bunker (heroes and the M2.4 squads can)");

        private static bool RegisterBunker(FortContent f)
        {
            try
            {
                Register(f.Structure);
                Register(f.Con);
                CheckFortSim(Bunker, ConBunker, manable: true, builderPoints: BunkerBuildPoints, gates: 0);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Bunker (M2.5) could not be registered; the Enginseer does not build it: " + e);
                return false;
            }
        }

        /// <summary>Before any unit clone registers: the option leaves the Enginseer, the garrison points leave the clones.
        /// Throws if not clean.</summary>
        private static void DropBunker(FortContent f, UnitData enginseer)
        {
            DropConstruction(f.Con, enginseer, Bunker);
            RemoveShieldPoints(f);
            foreach (var u in f.CoverUnits) Check(ShieldCount(u, f.ShieldPoints) == 0, u.Identifier + " keeps the shield points");
        }

        private static void PublishBunker(FortContent f)
        {
            Constructions.Add(ConBunker);   // made Visible at StartLocal (MakeConstructionsVisible)
            _bunker = f;
            BunkerReady = true;
        }

        // ---- Aegis Defence Line -------------------------------------------------------------------------------

        /// <summary>The Ork barricade without its gretchin builders and the site's damage circle; the Rock look swaps the
        /// finished, site and ghost prefabs for the neutral rock wall. Cover for one squad, 220 degrees.</summary>
        private static FortContent PrepareAegis()
        {
            const string src = "bdg_ork_cover_s1";
            string vanilla = VanillaFortPrint();
            var v = Get<StructureData>(src);
            var f = new FortContent();
            var s = f.Structure = GuardStructure(src, Aegis, AegisCard);
            Check(OwnUi(s, src) != null, src + ": UIEntityData shared with vanilla or missing");
            OwnName(s, Aegis);                                                   // the role "Fortification" stays
            Check(s.StructureMembers?._list != null && s.StructureMembers._list.Pointer != v.StructureMembers?._list?.Pointer, src + ": member list shared or missing");
            s.StructureMembers._list.Clear();                                    // the 5 gretchin builders
            var ghost = Phase<GhostPreviewPhaseData>(s, 0);
            var site = Phase<ConstructionSitePhaseData>(s, 1);
            var fin = Phase<FinishedStructurePhaseData>(s, 2);
            Check(s.StructurePhases._list.Count == 3 && ghost != null && site != null && fin != null, src + ": expected ghost, site, finished");
            var vsite = Phase<ConstructionSitePhaseData>(v, 1);
            Check(ghost.Pointer != Phase<GhostPreviewPhaseData>(v, 0)?.Pointer && site.Pointer != vsite?.Pointer
                  && fin.Pointer != Phase<FinishedStructurePhaseData>(v, 2)?.Pointer, src + ": a phase object is shared with vanilla");
            ghost.Id = StableId(Aegis + "/ghost");
            site.Id = StableId(Aegis + "/site");
            Check(site.TimedEffects?._list != null && site.TimedEffects._list.Pointer != vsite.TimedEffects?._list?.Pointer, src + ": site effects shared");
            site.TimedEffects._list.Clear();                                     // the damage circle would hit the Enginseer
            var started = site.ConstructionStartedEffects?._list;
            if (started != null)
            {
                Check(started.Pointer != vsite.ConstructionStartedEffects?._list?.Pointer, src + ": started effects shared");
                started.Clear();
            }
            site._simulationData.MaxConstructionPoints = AegisBuildPoints;       // vanilla 15
            SetPhaseHealth(site._simulationData, 600, 2);                        // [P] vanilla 800/2
            SetPhaseHealth(fin._simulationData, 1500, 6);                        // [P] vanilla 2000 (override)/2
            if (AegisLook == AegisLooks.Rock)
            {
                fin.StructurePrefab = new AssetReferenceGameObject(RockCover);   // cover com_cover_base, 220 degrees
                site.StructurePrefab = new AssetReferenceGameObject(RockCoverSite);
                ghost.StructurePrefab = new AssetReferenceGameObject(RockCoverSite);   // [P]; fallback: the SPM turretlarge hologram
                s.GhostPreviewPrefab = new AssetReferenceGameObject(RockCoverSite);
                // the Ork site's construction stages stay (bound to the Ork buildup prefab [I]; risk 6, manual check 4)
            }
            f.Con = ConstructionOption("con_ork_cover_s1", ConAegis, s, Costs((ResourceType.Requisition, 60f)), AegisCard);   // [P]
            NoOutline(f.Con);
            ValidateAegis(f);
            Check(VanillaFortPrint() == vanilla, "an Aegis edit reached vanilla data");
            return f;
        }

        private static void ValidateAegis(FortContent f)
        {
            var s = f.Structure;
            var v = Get<StructureData>("bdg_ork_cover_s1");
            var vfin = Phase<FinishedStructurePhaseData>(v, 2);
            Check((s.StructureMembers?._list?.Count ?? 0) == 0, Aegis + ": the gretchin builders are left");
            var fin = CheckFortPhases(s, Aegis, AegisBuildPoints, 600, 2, 1500, 6);
            var site = Phase<ConstructionSitePhaseData>(s, 1);
            Check((site.ConstructionStartedEffects?._list?.Count ?? 0) == 0, Aegis + ": site start effects are left");
            Check(vfin != null && fin.Pointer != vfin.Pointer, Aegis + ": the finished phase is shared");
            var tags = fin._simulationData.GameplayTags;
            Check((tags?.Length ?? 0) == 3 && TagCount<Tag.TypeStructure_Manable>(tags) == 1, $"{Aegis}: finished tags ({tags?.Length}; Manable expected)");
            Check(s.SimulationData.ManableStructureInfo.IsManableStructure, Aegis + ": not a manable structure");
            if (AegisLook == AegisLooks.Rock)
                Check(fin.StructurePrefab?.AssetGUID == RockCover && site.StructurePrefab?.AssetGUID == RockCoverSite
                      && Phase<GhostPreviewPhaseData>(s, 0).StructurePrefab?.AssetGUID == RockCoverSite && s.GhostPreviewPrefab?.AssetGUID == RockCoverSite,
                    Aegis + ": rock prefabs");
            else Check(fin.StructurePrefab?.AssetGUID == vfin.StructurePrefab?.AssetGUID, Aegis + ": the barricade prefab changed");
            Check(s.SimulationData.Faction == F.ImperialGuard && (s.SpawnlordTags?.Length ?? 0) == 0, Aegis + ": faction or spawn tags");
            CheckConditions(f.Con.Conditions, ConAegis);
            CheckFortCon(f.Con, s, ConAegis, 60f, 0f, AegisCard);
            Check((f.Con.SimulationData.Vertices?.Length ?? 0) == 0, ConAegis + ": the donor's outline is left");
        }

        private static bool RegisterAegis(FortContent f)
        {
            try
            {
                Register(f.Structure);
                Register(f.Con);
                CheckFortSim(Aegis, ConAegis, manable: true, builderPoints: AegisBuildPoints, gates: 0);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Aegis Defence Line (M2.5) could not be registered; the Enginseer does not build it: " + e);
                return false;
            }
        }

        private static void PublishAegis(FortContent f)
        {
            Constructions.Add(ConAegis);
            AegisReady = true;
        }

        // ---- Heavy Weapons Emplacement (switch) -----------------------------------------------------------------

        /// <summary>The Space Marine Hammerfall bunker with its heavy-flamer refit, both as Guard clones; T2.</summary>
        private static FortContent PrepareEmplacement(TierContent t)
        {
            const string src = "bdg_spm_turretlarge_base_s1", srcFlamer = "bdg_spm_turretlarge_heavyflamer_s1", srcUpg = "upg_spm_turretlarge_heavyflamer";
            string vanilla = VanillaFortPrint();
            var f = new FortContent();
            f.Flamer = GuardStructure(srcFlamer, EmplacementFlamer, EmplacementCard);
            Check(OwnUi(f.Flamer, srcFlamer) != null, srcFlamer + ": UIEntityData shared with vanilla or missing");
            OwnName(f.Flamer, EmplacementFlamer);
            CheckOwnPhases(f.Flamer, srcFlamer);                       // before DropTag on its finished phase
            f.Upgrade = GuardUpgrade(srcUpg, UpgEmplacementFlamer);   // faction 5, the vanilla texts "Heavy Flamer Arrays"
            var conv = FirstEffect<ConvertStructureActionConfigData>(f.Upgrade) ?? throw new InvalidOperationException(srcUpg + " converts nothing");
            Check(conv.Pointer != FirstEffect<ConvertStructureActionConfigData>(Get<UpgradeData>(srcUpg))?.Pointer, srcUpg + ": convert action shared");
            Check(conv.SimulationData.RemainsInTheSameStructurePhase, srcUpg + ": no longer keeps the phase");
            conv.StructureData = f.Flamer;                             // resolved by op_Explicit at conversion (031C1041): registered below
            var s = f.Structure = GuardStructure(src, Emplacement, EmplacementCard);
            Check(OwnUi(s, src) != null, src + ": UIEntityData shared with vanilla or missing");
            OwnName(s, Emplacement);
            CheckOwnPhases(s, src);                                    // before BuilderPhases writes phase 0, the site and its effects
            BuilderPhases(s, src);                                    // ghost (SPM hologram), site auto 0, drop-pod effects cleared
            StablePhaseIds(s);
            var site = Phase<ConstructionSitePhaseData>(s, 1)._simulationData;
            site.MaxConstructionPoints = EmplacementBuildPoints;
            SetPhaseHealth(site, 1500, 4);                             // [P]
            DropTag(Phase<FinishedStructurePhaseData>(s, 2)._simulationData, "Bdg_Spm_TurretLarge");
            DropTag(Phase<FinishedStructurePhaseData>(f.Flamer, 1)._simulationData, "Bdg_Spm_TurretLarge");
            var map = new Dictionary<string, UpgradeData> { [srcUpg] = f.Upgrade };
            Check(RetargetSlotUpgrades(s, map) == 1 && RetargetSlotUpgrades(f.Flamer, map) == 2, "turretlarge slot layout changed");
            f.Con = ConstructionOption("con_spm_turretlarge_base_s1", ConEmplacement, s, Costs((ResourceType.Requisition, 450f), (ResourceType.Power, 80f)), EmplacementCard);
            var gate = StructureGate(t.Tactica, onlyWhenFailing: false);
            gate.Id = StableId(ConEmplacement + "/tactica");
            Conds(f.Con.Conditions, ConEmplacement).Add(gate);
            ValidateEmplacement(f, t);
            Check(VanillaFortPrint() == vanilla, "an emplacement edit reached vanilla data");
            return f;
        }

        private static void ValidateEmplacement(FortContent f, TierContent t)
        {
            var s = f.Structure;
            var fin = CheckFortPhases(s, Emplacement, EmplacementBuildPoints, 1500, 4, 3000, 8);
            var vfin = Phase<FinishedStructurePhaseData>(Get<StructureData>("bdg_spm_turretlarge_base_s1"), 2);
            Check(vfin != null && fin.Pointer != vfin.Pointer && fin.StructurePrefab?.AssetGUID == vfin.StructurePrefab?.AssetGUID
                  && !HasTagNamed(fin._simulationData.GameplayTags, "Bdg_Spm_TurretLarge"), Emplacement + ": finished phase (own object, vanilla prefab, no turret tag)");
            var ffin = Phase<FinishedStructurePhaseData>(f.Flamer, 1);
            Check(ffin != null && !HasTagNamed(ffin._simulationData.GameplayTags, "Bdg_Spm_TurretLarge"), EmplacementFlamer + ": finished phase or turret tag");
            var baseRefs = SlotUpgradeRefs(s);
            var flamerRefs = SlotUpgradeRefs(f.Flamer);
            Check(baseRefs.Count == 1 && flamerRefs.Count == 2 && baseRefs.TrueForAll(u => u == f.Upgrade.Pointer) && flamerRefs.TrueForAll(u => u == f.Upgrade.Pointer),
                $"emplacement slots: {baseRefs.Count} base and {flamerRefs.Count} flamer references, not all to {UpgEmplacementFlamer}");
            Check(FirstEffect<ConvertStructureActionConfigData>(f.Upgrade)?.StructureData?.Pointer == f.Flamer.Pointer, UpgEmplacementFlamer + ": converts to another structure");
            foreach (var x in new[] { s, f.Flamer })
                Check(x.SimulationData.Faction == F.ImperialGuard && (x.SpawnlordTags?.Length ?? 0) == 0, x.Identifier + ": faction or spawn tags");
            CheckConditions(f.Con.Conditions, ConEmplacement, IsStructureGate(t.Tactica));
            CheckFortCon(f.Con, s, ConEmplacement, 450f, 80f, EmplacementCard);
        }

        /// <summary>Every upgrade a structure's slots pre-install or offer (also in its site phases), as pointers.</summary>
        private static List<IntPtr> SlotUpgradeRefs(StructureData s)
        {
            var r = new List<IntPtr>();
            void Walk(KingArt.ListWrapper.SystemDataList list)
            {
                if (list == null) return;
                foreach (var item in Items(list))
                {
                    var slots = item?.TryCast<UpgradeSlotsData>()?.UpgradeSlots?._list;
                    for (int i = 0; slots != null && i < slots.Count; i++)
                    {
                        if (slots[i]?.PreInstalledUpgradeData != null) r.Add(slots[i].PreInstalledUpgradeData.Pointer);
                        var o = slots[i]?.AvailableUpgradeOptions?._list;
                        for (int k = 0; o != null && k < o.Count; k++) if (o[k]?.Upgrade != null) r.Add(o[k].Upgrade.Pointer);
                    }
                }
            }
            Walk(s.UnitySystemData);
            var phases = s.StructurePhases._list;
            for (int i = 0; i < phases.Count; i++) Walk(phases[i]?.TryCast<ConstructionSitePhaseData>()?.ConstructionSiteUnitySystemData);
            return r;
        }

        private static bool RegisterEmplacement(FortContent f)
        {
            try
            {
                Register(f.Flamer);   // the conversion target first (op_Explicit at conversion)
                Register(f.Upgrade);
                Register(f.Structure);
                Register(f.Con);
                CheckEmplacementSim();
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Heavy Weapons Emplacement (M2.5) could not be registered; the Enginseer does not build it: " + e);
                return false;
            }
        }

        private static void CheckEmplacementSim()
        {
            StructureSimulationData s = null, fl = null;
            Check(AbstractSimulationData<StructureSimulationData>.TryGetEntry(Emplacement, out s) && s != null && !s.CanConstructByItself
                  && s.Faction == F.ImperialGuard, Emplacement + ": no simulation data, builds itself or not faction 5");
            Check(AbstractSimulationData<StructureSimulationData>.TryGetEntry(EmplacementFlamer, out fl) && fl != null && fl.Faction == F.ImperialGuard,
                EmplacementFlamer + ": no simulation data or not faction 5");
            UpgradeSimulationData u = null;
            Check(AbstractSimulationData<UpgradeSimulationData>.TryGetEntry(UpgEmplacementFlamer, out u) && u != null, UpgEmplacementFlamer + " has no simulation data");
            string target = null;
            for (int i = 0; u.UpgradeEffects != null && i < u.UpgradeEffects.Length; i++)
                target ??= u.UpgradeEffects[i]?.TryCast<SimAct.ConvertStructureActionConfigSimulationData>()?.StructureIdentifier;
            Check(u.Faction == F.ImperialGuard && target == EmplacementFlamer, $"{UpgEmplacementFlamer}: faction {u.Faction}, converts to {target}");
            ConstructionOptionSimulationData c = null;
            Check(AbstractSimulationData<ConstructionOptionSimulationData>.TryGetEntry(ConEmplacement, out c) && c != null, ConEmplacement + " has no simulation data");
            var tier = (c.Conditions?.Length ?? 0) == 1 ? c.Conditions[0]?.TryCast<SimCond.HasStructureConditionSimulationData>() : null;
            Check(c.StructureIdentifier == Emplacement && c.Faction == F.ImperialGuard && c.Provider == ConstructionOptionProvider.Unit
                  && tier != null && tier.StructureIdentifier == TacticaControl && tier.Amount == 1 && !tier.Inverse,
                $"{ConEmplacement}: structure {c.StructureIdentifier}, faction {c.Faction}, provider {c.Provider}, {c.Conditions?.Length ?? 0} conditions");
        }

        private static void PublishEmplacement(FortContent f)
        {
            Constructions.Add(ConEmplacement);
            Upgrades.Add(UpgEmplacementFlamer);   // a non-empty upgrades whitelist is the exact set (0335FCF0)
            EmplacementReady = true;
        }

        // ---- shared checks ------------------------------------------------------------------------------------------

        /// <summary>Ghost, site and finished phases as the fortifications want them (throws); returns the finished phase.</summary>
        private static FinishedStructurePhaseData CheckFortPhases(StructureData s, string id, float points, int siteHp, int siteArmour, int hp, int armour)
        {
            var ghost = Phase<GhostPreviewPhaseData>(s, 0);
            var site = Phase<ConstructionSitePhaseData>(s, 1);
            var fin = Phase<FinishedStructurePhaseData>(s, 2);
            Check(s.StructurePhases._list.Count == 3 && ghost != null && site != null && fin != null, id + ": phases are not [ghost, site, finished]");
            Check(ghost._simulationData.DistanceToConstructorToTriggerConstruction == GhostTriggerDistance && !string.IsNullOrEmpty(ghost.StructurePrefab?.AssetGUID)
                  && ghost.Id == StableId(id + "/ghost"), id + ": ghost (trigger distance, prefab or id)");
            var ss = site._simulationData;
            Check(ss.AutoGainedConstructionPointsPerSecond == 0f && ss.MaxConstructionPoints == points && (site.TimedEffects?._list?.Count ?? 0) == 0
                  && ss._maxHealth == siteHp && ss._armor == siteArmour && NoOverride(ss._skirmishOverrides, "OVERRIDE_KEY_Health") && site.Id == StableId(id + "/site"),
                $"{id}: site (auto {ss.AutoGainedConstructionPointsPerSecond}, points {ss.MaxConstructionPoints}, {site.TimedEffects?._list?.Count} timed effects, {ss._maxHealth}/{ss._armor}, id)");
            var fs = fin._simulationData;
            Check(fs._maxHealth == hp && fs._armor == armour && NoOverride(fs._skirmishOverrides, "OVERRIDE_KEY_Health") && !string.IsNullOrEmpty(fin.StructurePrefab?.AssetGUID),
                $"{id}: finished {fs._maxHealth}/{fs._armor} (expected {hp}/{armour}), a health override or no prefab");
            return fin;
        }

        /// <summary>One FirstPhase spawn of the structure, the cost, no cost override, the card.</summary>
        private static void CheckFortCon(ConstructionOptionData con, StructureData s, string id, float req, float pow, string card)
        {
            var fx = con.ConstructionPlacementEffects?._list;
            var spawn = fx != null && fx.Count == 1 ? fx[0]?.TryCast<SpawnStructureActionConfigData>() : null;
            Check(spawn != null && spawn.Structure?.Pointer == s.Pointer && spawn.SimulationData.StructurePhase == StructurePhaseSpawnOption.FirstPhase,
                id + ": placement does not spawn the structure's first phase");
            var cs = con.SimulationData;
            Check(CostOf(cs._buildCost, ResourceType.Requisition) == req && CostOf(cs._buildCost, ResourceType.Power) == pow
                  && NoOverride(cs._skirmishOverrides, "OVERRIDE_KEY_ResourceCost") && con.CardIdentifier == card,
                $"{id}: cost {CostOf(cs._buildCost, ResourceType.Requisition)}/{CostOf(cs._buildCost, ResourceType.Power)} (expected {req}/{pow}), a cost override or card {con.CardIdentifier}");
        }

        /// <summary>The copied option still carries its donor's serialized placement outline (con_adm_shieldsmall_s1 20 vertices,
        /// con_ork_cover_s1 6): a new empty array, so only Register's ModifySimulationData (01174640, one collider shape: writes
        /// that shape's vertices) can fill it, and CheckFortSim's "more than 0" proves the write (the Tower bunker's outline then
        /// is the barracks collider's, not the dome's). A new array on the clone's own sim object (a plain serialized field,
        /// deep-copied by Instantiate, edited by ConstructionOption since M2.1); VanillaFortPrint holds the donors' counts.</summary>
        private static void NoOutline(ConstructionOptionData con) =>
            con.SimulationData.Vertices = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vectrics.Vector2D>(0);   // 8-byte blittable

        /// <summary>What the simulation made of a fortification and its option (throws). A non-empty outline proves the
        /// single-shape collider wrote the vertices (01174640): Prepare left the option none (NoOutline).</summary>
        private static void CheckFortSim(string id, string con, bool manable, float builderPoints, int gates)
        {
            StructureSimulationData s = null;
            Check(AbstractSimulationData<StructureSimulationData>.TryGetEntry(id, out s) && s != null, id + " has no simulation data");
            var phases = s.StructureSimPhases;
            var ghost = phases != null && phases.Count == 3 ? phases[0]?.TryCast<GhostPreviewPhaseSimulationData>() : null;
            var site = phases != null && phases.Count == 3 ? phases[1]?.TryCast<ConstructionSitePhaseSimulationData>() : null;
            Check(s.Faction == F.ImperialGuard && !s.CanConstructByItself && ghost != null && ghost.DistanceToConstructorToTriggerConstruction == GhostTriggerDistance
                  && site != null && site.MaxConstructionPoints == builderPoints && site.AutoGainedConstructionPointsPerSecond == 0f
                  && s.ManableStructureInfo.IsManableStructure == manable,
                $"{id}: faction {s.Faction}, builds itself {s.CanConstructByItself}, {phases?.Count} sim phases, ghost {ghost != null}, site {site != null}, manable {s.ManableStructureInfo.IsManableStructure}");
            ConstructionOptionSimulationData c = null;
            Check(AbstractSimulationData<ConstructionOptionSimulationData>.TryGetEntry(con, out c) && c != null, con + " has no simulation data");
            Check(c.StructureIdentifier == id && c.Faction == F.ImperialGuard && c.Provider == ConstructionOptionProvider.Unit
                  && (c.Conditions?.Length ?? 0) == gates && (c.Vertices?.Length ?? 0) > 0,
                $"{con}: structure {c.StructureIdentifier}, faction {c.Faction}, provider {c.Provider}, {c.Conditions?.Length ?? 0} conditions, {c.Vertices?.Length ?? 0} vertices");
        }

        /// <summary>The non-fatal part of SelfTest for the fortifications.</summary>
        private static void SelfTestFort(List<string> problems)
        {
            void Run(Action a) { try { a(); } catch (Exception e) { problems.Add(e.Message); } }
            if (BunkerReady) Run(() => CheckFortSim(Bunker, ConBunker, manable: true, builderPoints: BunkerBuildPoints, gates: 0));
            if (AegisReady) Run(() => CheckFortSim(Aegis, ConAegis, manable: true, builderPoints: AegisBuildPoints, gates: 0));
            if (EmplacementReady) Run(CheckEmplacementSim);
            if (BunkerReady && BunkerLook == BunkerLooks.Dome && _bunker?.ShieldPoints != null)
            {
                foreach (var u in _bunker.CoverUnits)
                {
                    UnitData reg = null;
                    if (!AbstractScriptableData<UnitData>.TryGetData(u.Identifier, out reg) || reg == null || reg.Pointer != u.Pointer) continue;   // dropped clone
                    if (ShieldCount(reg, _bunker.ShieldPoints) != 1) problems.Add(u.Identifier + ": no ShieldSmall garrison points");
                }
                if (!WargearReady) Plugin.Logger.LogInfo("Bunker (Dome): the vanilla Cadians and Shock Troops cannot garrison the Dome bunker");
            }
            foreach (var (ready, con) in new[] { (BunkerReady, ConBunker), (AegisReady, ConAegis), (EmplacementReady, ConEmplacement) })
                if (ready && !Constructions.Contains(con)) problems.Add(con + " missing from the construction list");
        }

        // ---- vanilla print --------------------------------------------------------------------------------------

        /// <summary>The vanilla objects the three fortifications copy from, compared before and after each Prepare. They share it, so
        /// a donor this build lacks prints an empty field: only the part that copies it is left out (its own Get or Copy
        /// throws), not the Bunker for want of the Ork barricade or of the emplacement's turret.</summary>
        private static string VanillaFortPrint()
        {
            var sb = new StringBuilder();
            string Ov(StructurePhaseSimulationData p) => p?._skirmishOverrides?._serializedOverrideEntries == null ? "-"
                : string.Join(";", p._skirmishOverrides._serializedOverrideEntries);
            var sh = TryGet<StructureData>("bdg_adm_shieldsmall_s1");
            int noo = 0;
            if (sh != null) foreach (var i in Items(sh.UnitySystemData))
                if (i?.TryCast<NoosphereNetworkPointProviderData>() != null || i?.TryCast<NoosphereNetworkRangeProviderData>() != null) noo++;
            sb.Append("shield:").Append(sh?.StructurePhases?._list?.Count).Append('/').Append(Phase<FinishedStructurePhaseData>(sh, 2)?.StructurePrefab?.AssetGUID)
              .Append('/').Append(Phase<FinishedStructurePhaseData>(sh, 2)?._simulationData?.GameplayTags?.Length).Append('/').Append(noo)
              .Append('/').Append(Phase<GhostPreviewPhaseData>(sh, 0)?._simulationData?.DistanceToConstructorToTriggerConstruction)
              .Append('/').Append(Ov(Phase<ConstructionSitePhaseData>(sh, 1)?._simulationData)).Append('/').Append(Ov(Phase<FinishedStructurePhaseData>(sh, 2)?._simulationData))
              .Append('/').Append(sh?.ColliderShapes?.Pointer)
              .Append('/').Append(Phase<GhostPreviewPhaseData>(sh, 0)?.StructurePrefab?.AssetGUID).Append('/').Append(sh?.GhostPreviewPrefab?.AssetGUID);   // fix2: the Tower's ghost edit
            var oc = TryGet<StructureData>("bdg_ork_cover_s1");
            var ocs = Phase<ConstructionSitePhaseData>(oc, 1);
            sb.Append("\ncover:").Append(oc?.StructureMembers?._list?.Count).Append('/').Append(ocs?.TimedEffects?._list?.Count)
              .Append('/').Append(ocs?.ConstructionStartedEffects?._list?.Count).Append('/').Append(ocs?.StructurePrefab?.AssetGUID)
              .Append('/').Append(Phase<FinishedStructurePhaseData>(oc, 2)?.StructurePrefab?.AssetGUID).Append('/').Append(oc?.GhostPreviewPrefab?.AssetGUID)
              .Append('/').Append(Ov(Phase<FinishedStructurePhaseData>(oc, 2)?._simulationData));
            var tl = TryGet<StructureData>("bdg_spm_turretlarge_base_s1");
            var tf = TryGet<StructureData>("bdg_spm_turretlarge_heavyflamer_s1");
            sb.Append("\nturretlarge:").Append(tl?.StructurePhases?._list?.Count).Append('/').Append(tf?.StructurePhases?._list?.Count)
              .Append('/').Append(SlotUpgradeIds(tl)).Append('/').Append(SlotUpgradeIds(tf))
              .Append('/').Append(Phase<FinishedStructurePhaseData>(tl, 2)?._simulationData?.GameplayTags?.Length)
              .Append('/').Append(Phase<FinishedStructurePhaseData>(tf, 1)?._simulationData?.GameplayTags?.Length);
            // the phases BuilderPhases, StablePhaseIds, the build points and SetPhaseHealth edit on the emplacement copy
            var tm = Phase<ConstructionMarkerPhaseData>(tl, 0);
            var ts = Phase<ConstructionSitePhaseData>(tl, 1);
            sb.Append("\nturretlarge phases:").Append(tm?.Id).Append('/').Append(ts?.Id)
              .Append('/').Append(ts?._simulationData?.AutoGainedConstructionPointsPerSecond).Append('/').Append(ts?._simulationData?.MaxConstructionPoints)
              .Append('/').Append(ts?._simulationData?._maxHealth).Append('/').Append(ts?._simulationData?._armor).Append('/').Append(Ov(ts?._simulationData))
              .Append('/').Append(ts?.TimedEffects?._list?.Count);
            var ag = Phase<GhostPreviewPhaseData>(Get<StructureData>("bdg_adm_production1_s1"), 0);   // BuilderPhases' ghost donor
            sb.Append("\nadm ghost:").Append(ag?.Id).Append('/').Append(ag?.StructurePrefab?.AssetGUID).Append('/').Append(ag?._simulationData?.DistanceToConstructorToTriggerConstruction);
            sb.Append("\ncon outlines:").Append(TryGet<ConstructionOptionData>("con_adm_shieldsmall_s1")?.SimulationData?.Vertices?.Length)
              .Append('/').Append(TryGet<ConstructionOptionData>("con_ork_cover_s1")?.SimulationData?.Vertices?.Length);
            var up = TryGet<UpgradeData>("upg_spm_turretlarge_heavyflamer");
            if (up != null) sb.Append("\nflamer upgrade:").Append(up.SimulationData.Faction).Append('/').Append(FirstEffect<ConvertStructureActionConfigData>(up)?.StructureData?._identifier);
            sb.Append("\ncover configs:").Append(Get<UnitData>("unit_adm_datasmith_standard_default").CoverConfigurations?.Count)
              .Append('/').Append(Get<UnitData>(CadiansSource).CoverConfigurations?.Count).Append('/').Append(Get<UnitData>(ShockSource).CoverConfigurations?.Count)
              .Append('/').Append(Get<UnitData>("unit_imp_commander_default").CoverConfigurations?.Count);
            return sb.ToString();
        }

        /// <summary>"pre:opt,opt|..." over every upgrade slot of the structure and of its site phases.</summary>
        private static string SlotUpgradeIds(StructureData s)
        {
            if (s == null) return "-";
            var sb = new StringBuilder();
            void Walk(KingArt.ListWrapper.SystemDataList list)
            {
                if (list == null) return;
                foreach (var item in Items(list))
                {
                    var slots = item?.TryCast<UpgradeSlotsData>()?.UpgradeSlots?._list;
                    for (int i = 0; slots != null && i < slots.Count; i++)
                    {
                        sb.Append(slots[i]?.PreInstalledUpgradeData?._identifier).Append(':');
                        var o = slots[i]?.AvailableUpgradeOptions?._list;
                        for (int k = 0; o != null && k < o.Count; k++) sb.Append(o[k]?.Upgrade?._identifier).Append(',');
                        sb.Append('|');
                    }
                }
            }
            Walk(s.UnitySystemData);
            var phases = s.StructurePhases._list;
            for (int i = 0; i < phases.Count; i++) Walk(phases[i]?.TryCast<ConstructionSitePhaseData>()?.ConstructionSiteUnitySystemData);
            return sb.ToString();
        }
    }
}
