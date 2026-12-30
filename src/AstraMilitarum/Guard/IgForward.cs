using System;
using System.Collections.Generic;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Systems;
using KingArt.Data;
using F = KingArt.BattleLib.Config.Faction;
using Object = UnityEngine.Object;
using SimCond = KingArt.BattleLib.Data.Conditions;
using Tag = KingArt.BattleLib.Public.Tag;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.5 part F (build 7087, research notes m25, final recipe section 8): the Forward Command, a second Guard HQ
    /// the Enginseer builds at T2 (limit 1). A copy of bdg_imp_production1_s1 (the same model as the Regimental Command)
    /// with the AdMech ghost and the Space Marine HQ site in front; it trains the Enginseer and Cadians, has a rally point,
    /// retreat and area reinforcement, no heroes and no research. With ForwardCommandIsHq its finished phase carries
    /// TypeStructure_HQ: the skirmish defeat rule counts it then (current phase only), as every vanilla second HQ.
    /// Prepared, validated, registered and published in its own isolation.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string ForwardCommand = "bdg_imp_forwardcommand_s1", ConForward = "con_imp_forwardcommand_s1";
        private const string ForwardCard = "UnitCardSpriteAtlas$$Icon_con_spm_hq_s1";   // D14; the structure keeps the Guard emblem
        internal const int ForwardLimit = 1;                    // [P]
        /// <summary>Config General.ForwardCommandIsHq (D4): the Guard is not defeated while a finished one stands.</summary>
        internal static bool ForwardCommandIsHq = true;
        internal static float ForwardBuildPoints = 30f;         // [P]
        /// <summary>Fallback switch: true shows the Space Marine HQ hologram as the ghost instead of the building's own preview.</summary>
        internal static bool ForwardGhostFromMarker = false;
        internal static bool ForwardReady { get; private set; }
        /// <summary>The role stems: the copy keeps bdg_imp_production1_s1's ("Headquarters") as an HQ, else the Space Marine
        /// barracks' ("Production Structure").</summary>
        internal const string ForwardRoleHq = "bdg_imp_production1_s1", ForwardRoleNotHq = "bdg_spm_production1_s1";
        /// <summary>Finished and site health and armour [P] (the Regimental Command has 12000/9).</summary>
        private const int ForwardHp = 4000, ForwardArmour = 8, ForwardSiteHp = 2000, ForwardSiteArmour = 8;

        private sealed class ForwardContent
        {
            internal StructureData Fc;
            internal ConstructionOptionData Con;
            internal UnitBuildOptionData CadianOption, EnginseerOption;
            internal bool Reinforce;   // the SPM HQ donor had the area reinforcement
        }

        // ---- prepare ----------------------------------------------------------------------------------------

        private static ForwardContent PrepareForward(TierContent t, WargearContent w)
        {
            const string src = "bdg_imp_production1_s1";
            string vanilla = VanillaForwardPrint();
            var f = new ForwardContent();
            var s = f.Fc = GuardStructure(src, ForwardCommand, null);   // faction 5, no spawn tags; the card stays the Guard emblem
            var ui = OwnUi(s, src);
            Check(ui != null, src + ": UIEntityData shared with vanilla or missing");
            OwnName(s, ForwardCommand);                                 // own name and description; the role see below
            // the role: the source's "Headquarters" only when it counts as one (D4); else the barracks' "Production Structure"
            // (bdg_spm_production1_s1_role [V lang]); the getter appends "_role" (00EC1BE0)
            if (!ForwardCommandIsHq)
            {
                ui.LocaKeyRoleOverride = ForwardRoleNotHq;
                ui._cachedLocaKeyRole = null;
            }
            Check(s.UnitySystemData._list.Pointer != Get<StructureData>(src).UnitySystemData._list.Pointer, src + ": system list shared with vanilla");
            CheckOwnPhases(s, src);                                     // before the finished phase's edits and GraftBuilderPhases' inserts
            var fin = Phase<FinishedStructurePhaseData>(s, 0);
            Check(s.StructurePhases._list.Count == 1 && fin != null && fin.Pointer != Phase<FinishedStructurePhaseData>(Get<StructureData>(src), 0)?.Pointer,
                src + ": expected one own finished phase");
            fin._simulationData._maxHealth = ForwardHp;
            fin._simulationData._armor = ForwardArmour;
            fin._simulationData.GameplayTags = ForwardCommandIsHq   // a new array: never the vanilla one
                ? Tags(TypeRef<Tag.TypeStructure_HQ>(), TypeRef<Tag.TypeStructure_Production>(), TypeRef<Tag.Type_Structure>())
                : Tags(TypeRef<Tag.TypeStructure_Production>(), TypeRef<Tag.Type_Structure>());

            // production: the copy's Cadian option (no conditions, no overrides), plus an Enginseer option (its unit set in LinkForward)
            RemoveAll(s.UnitySystemData, i =>
            {
                var o = i?.TryCast<UnitBuildOptionData>();
                return o != null && o.Unit?._identifier != CadiansSource;
            });
            f.CadianOption = Find<UnitBuildOptionData>(s.UnitySystemData, o => o.Unit?._identifier == CadiansSource)
                             ?? throw new InvalidOperationException(src + " has no Cadian option");
            if (w != null) f.CadianOption.Unit = w.Cadians;           // Inject points it back if the wargear fails to register
            f.CadianOption.SimulationData._buildTime = 12f;           // as the Regimental Command's
            f.EnginseerOption = UnitOption(src, CadiansSource);       // a fresh copy (another Instantiate)
            f.EnginseerOption.SimulationData._buildTime = 10f;        // ROSTER 1.5
            f.EnginseerOption.SimulationData._buildCost = Costs((ResourceType.Requisition, 90f));
            s.UnitySystemData.Add(f.EnginseerOption);

            // rally point, area reinforcement, the Cancel/SelfDestruct grid row: from an unregistered SPM HQ copy (as HeadQuarters)
            var spm = Object.Instantiate(Get<StructureData>("bdg_spm_hq_s1").Cast<Object>()).Cast<StructureData>();
            s.UnitySystemData.Add(Find<RallyPointData>(spm.UnitySystemData) ?? throw new InvalidOperationException("no RallyPointData in bdg_spm_hq_s1"));
            var reinforce = Find<AbilityLinkData>(spm.UnitySystemData, a => a.Ability?._identifier == "abi_com_general_reinforcement_area_large");
            if (reinforce != null) s.UnitySystemData.Add(reinforce);
            f.Reinforce = reinforce != null;
            var grid = Find<UIEntityData>(s.UnitySystemData).GridElementsNew._list;   // CommandGridElement: a class
            var vgrid = Find<UIEntityData>(Get<StructureData>(src).UnitySystemData).GridElementsNew._list;
            var spmGrid = Find<UIEntityData>(spm.UnitySystemData).GridElementsNew._list;
            Check(grid.Pointer != vgrid.Pointer && grid.Count == 1 && spmGrid.Count == 2, "grid layouts changed or shared");
            grid.Insert(0, spmGrid[0]);                               // [Cancel + SelfDestruct], then [PlaceRallyPoint]

            GraftBuilderPhases(s, "bdg_spm_hq_s1", ForwardBuildPoints, siteHp: ForwardSiteHp, siteArmour: ForwardSiteArmour, ghostFromMarker: ForwardGhostFromMarker);
            f.Con = ConstructionOption("con_spm_hq_s1", ConForward, s, Costs((ResourceType.Requisition, 400f), (ResourceType.Power, 40f)), ForwardCard);   // [P]
            f.Con.SimulationData.Vertices = ForwardOutline();         // Register keeps it for a 2-shape collider (01174640)
            var conds = Conds(f.Con.Conditions, ConForward);          // con_spm_hq_s1 has none
            var tier = StructureGate(t.Tactica, onlyWhenFailing: false);
            tier.Id = StableId(ConForward + "/tactica");
            conds.Add(tier);
            conds.Add(LimitGateOne(s));                               // D17: "Build limit: 1"
            ValidateForward(f, t, linked: false);
            Check(VanillaForwardPrint() == vanilla, "a Forward Command edit reached vanilla data");
            return f;
        }

        /// <summary>The convex hull of the building's two collider shapes: ModifySimulationData writes no outline for more than
        /// one shape (and logs one warning). Vector2D is an 8-byte blittable struct.</summary>
        private static Il2CppStructArray<Vectrics.Vector2D> ForwardOutline()
        {
            var p = new (float X, float Y)[] { (-9.2f, -4f), (-5.6f, -7f), (10.2f, -10.6f), (16.4f, -7f), (19f, -3f), (19f, 3f), (16.4f, 7f), (10.3f, 10.6f), (-5.6f, 7f), (-9.2f, 4f) };
            var a = new Il2CppStructArray<Vectrics.Vector2D>(p.Length);
            for (int i = 0; i < p.Length; i++) a[i] = new Vectrics.Vector2D(p[i].X, p[i].Y);
            return a;
        }

        /// <summary>After BuildEnginseer: the Forward Command builds the Enginseer that builds it (Register copies ids only).</summary>
        private static void LinkForward(ForwardContent f, UnitData enginseer, TierContent t)
        {
            f.EnginseerOption.Unit = enginseer;
            ValidateForward(f, t, linked: true);
        }

        private static void ValidateForward(ForwardContent f, TierContent t, bool linked)
        {
            var s = f.Fc;
            var ghost = Phase<GhostPreviewPhaseData>(s, 0);
            var site = Phase<ConstructionSitePhaseData>(s, 1);
            var fin = Phase<FinishedStructurePhaseData>(s, 2);
            Check(s.StructurePhases._list.Count == 3 && ghost != null && site != null && fin != null, ForwardCommand + ": phases are not [ghost, site, finished]");
            Check(ghost._simulationData.DistanceToConstructorToTriggerConstruction == GhostTriggerDistance && !string.IsNullOrEmpty(ghost.StructurePrefab?.AssetGUID)
                  && ghost.Id == StableId(ForwardCommand + "/ghost"), ForwardCommand + ": ghost");
            var ss = site._simulationData;
            Check(ss.AutoGainedConstructionPointsPerSecond == 0f && ss.MaxConstructionPoints == ForwardBuildPoints && ss._maxHealth == ForwardSiteHp && ss._armor == ForwardSiteArmour
                  && (site.TimedEffects?._list?.Count ?? 0) == 0 && (site.ConstructionStartedEffects?._list?.Count ?? 0) == 0 && (ss.GameplayTags?.Length ?? 0) == 0
                  && site.Id == StableId(ForwardCommand + "/site"), ForwardCommand + ": site");
            var vfin = Phase<FinishedStructurePhaseData>(Get<StructureData>("bdg_imp_production1_s1"), 0);
            var fs = fin._simulationData;
            Check(vfin != null && fin.Pointer != vfin.Pointer && !string.IsNullOrEmpty(fin.StructurePrefab?.AssetGUID) && fin.StructurePrefab.AssetGUID == vfin.StructurePrefab?.AssetGUID
                  && fs._maxHealth == ForwardHp && fs._armor == ForwardArmour, $"{ForwardCommand}: finished phase (shared, prefab or {fs._maxHealth}/{fs._armor})");
            var tags = fs.GameplayTags;
            Check(TagCount<Tag.TypeStructure_HQ>(tags) == (ForwardCommandIsHq ? 1 : 0) && TagCount<Tag.TypeStructure_Production>(tags) == 1
                  && TagCount<Tag.Type_Structure>(tags) == 1 && TagCount<Tag.Set_StarterHQ>(tags) == 0 && (tags?.Length ?? 0) == (ForwardCommandIsHq ? 3 : 2),
                $"{ForwardCommand}: finished tags ({tags?.Length})");
            Check((s.SpawnlordTags?.Length ?? 0) == 0 && s.SimulationData.Faction == F.ImperialGuard, ForwardCommand + ": spawn tags or faction");
            string role = Find<UIEntityData>(s.UnitySystemData)?.LocaKeyRoleOverride;
            Check(role == (ForwardCommandIsHq ? ForwardRoleHq : ForwardRoleNotHq), $"{ForwardCommand}: role stem '{role}' (HQ {ForwardCommandIsHq})");
            // the unit options by object: before LinkForward both still point at the Cadians
            var options = new List<UnitBuildOptionData>();
            int rally = 0, retreat = 0, reinforce = 0, research = 0;
            foreach (var i in Items(s.UnitySystemData))
            {
                var o = i?.TryCast<UnitBuildOptionData>();
                if (o != null) options.Add(o);
                if (i?.TryCast<RallyPointData>() != null) rally++;
                if (i?.TryCast<RetreatableData>() != null) retreat++;
                if (i?.TryCast<ResearchOptionData>() != null) research++;
                if (i?.TryCast<AbilityLinkData>()?.Ability?._identifier == "abi_com_general_reinforcement_area_large") reinforce++;
            }
            Check(options.Count == 2 && options.Exists(o => o.Pointer == f.CadianOption.Pointer) && options.Exists(o => o.Pointer == f.EnginseerOption.Pointer),
                $"{ForwardCommand}: {options.Count} unit options");
            string cad = f.CadianOption.Unit?._identifier;
            Check(cad == CadiansSource || cad == CadiansSkm, $"{ForwardCommand}: the Cadian option builds {cad}");
            if (linked) Check(f.EnginseerOption.Unit?.Identifier == Enginseer, $"{ForwardCommand}: the Enginseer option builds {f.EnginseerOption.Unit?.Identifier}");
            Check(HeroCondition(f.CadianOption) == null && HeroCondition(f.EnginseerOption) == null && research == 0, ForwardCommand + ": a hero option or research");
            Check(rally == 1 && retreat == 1 && reinforce == (f.Reinforce ? 1 : 0) && Find<UIEntityData>(s.UnitySystemData).GridElementsNew._list.Count == 2,
                $"{ForwardCommand}: {rally} rally points, {retreat} retreat points, {reinforce} reinforcement links, grid");
            CheckConditions(f.Con.Conditions, ConForward, IsStructureGate(t.Tactica), IsLimitGateOne(s));
            CheckFortCon(f.Con, s, ConForward, 400f, 40f, ForwardCard);
            Check((f.Con.SimulationData.Vertices?.Length ?? 0) == 10, ConForward + ": the outline is not set");
        }

        /// <summary>The vanilla objects the Forward Command copies from, compared before and after Prepare.</summary>
        private static string VanillaForwardPrint()
        {
            var sb = new StringBuilder();
            var p1 = Get<StructureData>("bdg_imp_production1_s1");
            var p1f = Phase<FinishedStructurePhaseData>(p1, 0);
            int options = 0;
            foreach (var i in Items(p1.UnitySystemData)) if (i?.TryCast<UnitBuildOptionData>() != null) options++;
            sb.Append("production1:").Append(p1.StructurePhases._list.Count).Append('/').Append(p1f?._simulationData?._maxHealth).Append('/').Append(p1f?._simulationData?._armor)
              .Append('/').Append(p1f?._simulationData?.GameplayTags?.Length).Append('/').Append(options)
              .Append('/').Append(Find<UIEntityData>(p1.UnitySystemData)?.GridElementsNew?._list?.Count).Append('/').Append(p1.SpawnlordTags?.Length);
            var hq = Get<StructureData>("bdg_spm_hq_s1");
            var hqs = Phase<ConstructionSitePhaseData>(hq, 1);
            sb.Append("\nspm hq:").Append(hq.StructurePhases._list.Count).Append('/').Append(hqs?.TimedEffects?._list?.Count)
              .Append('/').Append(hqs?._simulationData?.AutoGainedConstructionPointsPerSecond).Append('/').Append(Find<UIEntityData>(hq.UnitySystemData)?.GridElementsNew?._list?.Count);
            var con = Get<ConstructionOptionData>("con_spm_hq_s1");
            sb.Append("\ncon:").Append(con.SimulationData.Vertices?.Length).Append('/').Append(con.ConstructionPlacementEffects?._list?.Count)
              .Append('/').Append(con.Conditions?._list?.Count);
            sb.Append("\nghost:").Append(Phase<GhostPreviewPhaseData>(Get<StructureData>("bdg_adm_production1_s1"), 0)?._simulationData?.DistanceToConstructorToTriggerConstruction);
            return sb.ToString();
        }

        // ---- register, drop, publish ------------------------------------------------------------------------

        private static bool RegisterForward(ForwardContent f)
        {
            try
            {
                Register(f.Fc);
                Register(f.Con);   // logs one "more than one shapes" warning: expected (the outline is ours)
                CheckForwardSim();
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Forward Command (M2.5) could not be registered; the Enginseer does not build it: " + e);
                return false;
            }
        }

        private static void DropForward(ForwardContent f, UnitData enginseer) => DropConstruction(f.Con, enginseer, ForwardCommand);

        private static void PublishForward(ForwardContent f)
        {
            Constructions.Add(ConForward);
            _forward = f;
            ForwardReady = true;
        }

        private static ForwardContent _forward;   // for the self-test

        /// <summary>What the simulation made of the Forward Command and its option (throws).</summary>
        private static void CheckForwardSim()
        {
            StructureSimulationData s = null;
            Check(AbstractSimulationData<StructureSimulationData>.TryGetEntry(ForwardCommand, out s) && s != null, ForwardCommand + " has no simulation data");
            var phases = s.StructureSimPhases;
            var ghost = phases != null && phases.Count == 3 ? phases[0]?.TryCast<GhostPreviewPhaseSimulationData>() : null;
            var site = phases != null && phases.Count == 3 ? phases[1]?.TryCast<ConstructionSitePhaseSimulationData>() : null;
            Check(s.Faction == F.ImperialGuard && !s.CanConstructByItself && ghost != null && ghost.DistanceToConstructorToTriggerConstruction == GhostTriggerDistance
                  && site != null && site.MaxConstructionPoints == ForwardBuildPoints && site.AutoGainedConstructionPointsPerSecond == 0f,
                $"{ForwardCommand}: faction {s.Faction}, builds itself {s.CanConstructByItself}, {phases?.Count} sim phases, ghost {ghost != null}, site {site != null}");
            int hq = TagCount<Tag.TypeStructure_HQ>(phases[2]?.GameplayTags);
            Check(hq == (ForwardCommandIsHq ? 1 : 0), $"{ForwardCommand}: registered finished phase has {hq} TypeStructure_HQ tags (HQ {ForwardCommandIsHq})");
            ConstructionOptionSimulationData c = null;
            Check(AbstractSimulationData<ConstructionOptionSimulationData>.TryGetEntry(ConForward, out c) && c != null, ConForward + " has no simulation data");
            int n = c.Conditions?.Length ?? 0;
            var tier = n == 2 ? c.Conditions[0]?.TryCast<SimCond.HasStructureConditionSimulationData>() : null;
            var limit = n == 2 ? c.Conditions[1]?.TryCast<SimCond.HasStructureConditionSimulationData>() : null;
            Check(c.StructureIdentifier == ForwardCommand && c.Faction == F.ImperialGuard && c.Provider == ConstructionOptionProvider.Unit && (c.Vertices?.Length ?? 0) == 10
                  && tier != null && tier.StructureIdentifier == TacticaControl && tier.Amount == 1 && !tier.Inverse
                  && limit != null && limit.StructureIdentifier == ForwardCommand && limit.Amount == ForwardLimit && limit.IncludesAllStructuresPhases && limit.Inverse,
                $"{ConForward}: structure {c.StructureIdentifier}, faction {c.Faction}, provider {c.Provider}, {c.Vertices?.Length ?? 0} vertices, {n} conditions");
        }

        private static void SelfTestForward(List<string> problems)
        {
            try { CheckForwardSim(); }
            catch (Exception e) { problems.Add(e.Message); }
            // the options' own simulation data, filled by their Register (00EC92F0)
            string cad = _forward?.CadianOption?.SimulationData?.UnitIdentifier, eng = _forward?.EnginseerOption?.SimulationData?.UnitIdentifier;
            if ((cad != CadiansSource && cad != CadiansSkm) || eng != Enginseer) problems.Add($"{ForwardCommand} options build {cad} and {eng}");
            if (!Constructions.Contains(ConForward)) problems.Add(ConForward + " missing from the construction list");
        }
    }
}
