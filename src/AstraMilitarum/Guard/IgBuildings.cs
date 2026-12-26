using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Systems;
using KingArt.Data;
using Rotorz.Games.Reflection;
using F = KingArt.BattleLib.Config.Faction;
using Object = UnityEngine.Object;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.1: the Enginseer builder and the first Guard buildings it constructs (build 7087, research notes
    /// m2-1 recipe). Construction model as for Orks and AdMech: the builder unit lists its construction options
    /// (StructureBuildOptionData, Provider Unit); a placed building starts as a ghost, and the builder walks to it and
    /// raises the construction site. Buildings are Space Marine ones for now (Cadian colours and own art come later).
    /// </summary>
    internal static partial class IgContent
    {
        internal const string Enginseer = "unit_imp_enginseer_skm";
        internal const string Barracks = "bdg_imp_barracks_s1";
        internal const string Tarantula = "bdg_imp_tarantula_s1";
        internal const string ConBarracks = "con_imp_barracks_s1";
        internal const string ConTarantula = "con_imp_tarantula_s1";

        /// <summary>Construction options the Guard slot gets (made Visible in the slot's construction whitelist).</summary>
        internal static readonly List<string> Constructions = new List<string> { ConBarracks, ConTarantula };

        /// <summary>
        /// Starting structures of a Space Marine slot in a skirmish base template, and the Guard structure placed
        /// instead with a rotation offset (vanilla HQs open towards local -Y, the Forward Command towards +X).
        /// </summary>
        internal static readonly (string Spm, string Guard, float Rotation)[] StartingStructures =
        {
            ("bdg_spm_hq_s1", Hq, -90f),
            ("bdg_spm_turretsmall_base_s1", Tarantula, 0f),
        };

        /// <summary>
        /// How close the builder must come to a placed ghost to start the site [P]. The Space Marine barracks footprint
        /// has a radius of about 14; AdMech uses 5 (smaller buildings), Orks and Necrons 30.
        /// </summary>
        internal static float GhostTriggerDistance = 30f;

        // ---- shared helpers -----------------------------------------------------------------------------------

        private static Il2CppStructArray<ResourceCost> Costs(params (ResourceType Type, float Amount)[] costs)
        {
            var a = new Il2CppStructArray<ResourceCost>(costs.Length);
            for (int i = 0; i < costs.Length; i++) a[i] = new ResourceCost(costs[i].Type, costs[i].Amount);
            return a;
        }

        /// <summary>A copy of a unit build option of a vanilla structure (from an unregistered Instantiate copy).</summary>
        private static UnitBuildOptionData UnitOption(string structureId, string unitId)
        {
            var copy = Object.Instantiate(Get<StructureData>(structureId).Cast<Object>()).Cast<StructureData>();
            return Find<UnitBuildOptionData>(copy.UnitySystemData, o => o.Unit?._identifier == unitId)
                   ?? throw new InvalidOperationException($"{structureId} has no build option for {unitId}");
        }

        private static T Phase<T>(StructureData s, int index) where T : StructurePhaseData
        {
            var phases = s?.StructurePhases?._list;   // s null: a donor this build lacks, in a vanilla print
            return phases != null && index < phases.Count ? phases[index]?.TryCast<T>() : null;
        }

        /// <summary>A Guard copy of a vanilla structure: faction 5, its painter archetype too (M2.7, IgPainter), the source's texts, and no
        /// spawnlord tags (it must never join a vanilla spawn-by-tag pool) unless they describe what it is (capture points keep
        /// TypeStructure_CapturePoint). A null card keeps the source's. M2.5 (D16): nothing is written to a UIEntityData the
        /// copy still shares with its source (Instantiate may keep a [SerializeReference] object shared); such an object is
        /// remembered in VanillaUis, so OwnText and OwnNameOnly refuse it too.</summary>
        private static StructureData GuardStructure(string sourceId, string id, string card, bool keepSpawnTags = false)
        {
            var s = Copy<StructureData>(sourceId, id);
            GuardStructureIds.Add(id);
            GuardPaint(s, sourceId);   // M2.7: Guard colours; before the early return below. Never throws
            s.SimulationData.Faction = F.ImperialGuard;
            if (!keepSpawnTags) s.SpawnlordTags = new Il2CppReferenceArray<TypeReference>(0);
            var ui = Find<UIEntityData>(s.UnitySystemData);
            var vui = Find<UIEntityData>(Get<StructureData>(sourceId).UnitySystemData);
            if (ui != null && vui != null && ui.Pointer == vui.Pointer)
            {
                VanillaUis.Add(ui.Pointer);
                Plugin.Logger.LogError($"{id}: UIEntityData shared with {sourceId}; its texts and card stay the source's");
                return s;
            }
            ShowTextOf(ui, vui, sourceId);
            if (ui != null)
            {
                ui.SubFactionOverrides?.Clear();  // Space Marine chapter variants
                if (card != null) ui.CardIdentifier = card;
            }
            return s;
        }

        /// <summary>UIEntityData objects GuardStructure found shared with their vanilla source (normally empty).</summary>
        private static readonly HashSet<IntPtr> VanillaUis = new HashSet<IntPtr>();

        /// <summary>The clone's UIEntityData if it is not its source's object; null if shared or missing.</summary>
        private static UIEntityData OwnUi(StructureData clone, string sourceId)
        {
            var ui = Find<UIEntityData>(clone.UnitySystemData);
            var v = Find<UIEntityData>(Get<StructureData>(sourceId).UnitySystemData);
            return ui != null && (v == null || ui.Pointer != v.Pointer) ? ui : null;
        }

        /// <summary>Donors whose UIEntityData overrides are empty in vanilla: their name key is id + "_name" (self-tested).</summary>
        internal static readonly string[] UiDonorsEmpty =
        {
            "bdg_imp_production1_s1", "bdg_spm_production1_s1", "bdg_spm_turretsmall_base_s1", "bdg_spm_powergenerator_s1",
            "bdg_spm_listeningpost_s1", "bdg_spm_listeningpost_s2", "bdg_spm_listeningpost_s3", "bdg_adm_shieldsmall_s1",
            "bdg_ork_cover_s1", "bdg_spm_redeployment_s1", "bdg_spm_turretlarge_base_s1", "bdg_spm_turretlarge_heavyflamer_s1",
        };
        /// <summary>The other structure donors of the Guard (M2.2 to M2.4); printed only.</summary>
        private static readonly string[] UiDonorsAll =
        {
            "bdg_spm_researchcenter_s1", "bdg_spm_production2_s1", "bdg_spm_production3_s1", "bdg_imp_ordnance_bombast_s1",
            "bdg_spm_powernode_open_s1", "bdg_spm_powernode_edge_s1", "bdg_spm_powernode_corner_s1", "bdg_adm_production4_s1",
        };

        /// <summary>A print of every donor's UIEntityData, taken at the top of Inject and again in SelfTestNames: a change means
        /// an edit reached vanilla (it cannot be undone then, but it shows in the log). Never throws.</summary>
        private static string VanillaUiPrint()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                foreach (var ids in new[] { UiDonorsEmpty, UiDonorsAll })
                    foreach (var id in ids)
                    {
                        StructureData s = null;
                        var ui = AbstractScriptableData<StructureData>.TryGetData(id, out s) && s != null ? Find<UIEntityData>(s.UnitySystemData) : null;
                        sb.Append(id).Append(':').Append(ui == null ? "-" :
                            $"{ui.LocaKeyNameOverride}|{ui.LocaKeyDescriptionOverride}|{ui.LocaKeyRoleOverride}|{ui.LocaKeyProfileOverride}|{ui.CardIdentifier}|{ui.SubFactionOverrides?.Count}")
                          .Append('\n');
                    }
                return sb.ToString();
            }
            catch (Exception e) { return "? " + e.Message; }
        }

        /// <summary>
        /// Space Marine buildings drop in and build themselves (marker, then a self-building site). A builder-made
        /// building starts as a ghost the builder has to reach, then a site that only builder work advances, as every
        /// vanilla Provider-Unit structure does (AdMech production1/2, pylon; Ork production1, banner). Without this the
        /// game never orders the builder to it (StartConstructionCommandExecutor returns early for a marker first
        /// phase or a self-building site; 7087 0326ACA0).
        /// </summary>
        private static void BuilderPhases(StructureData s, string sourceId)
        {
            var phases = s.StructurePhases._list;
            var marker = Phase<ConstructionMarkerPhaseData>(s, 0);
            var site = Phase<ConstructionSitePhaseData>(s, 1);
            if (phases.Count != 3 || marker == null || site == null || Phase<FinishedStructurePhaseData>(s, 2) == null)
                throw new InvalidOperationException($"{sourceId}: expected marker, site and finished phases");

            // one ghost object per clone, from an unregistered copy of the AdMech barracks (Invulnerable, no health)
            var donor = Object.Instantiate(Get<StructureData>("bdg_adm_production1_s1").Cast<Object>()).Cast<StructureData>();
            var ghost = Phase<GhostPreviewPhaseData>(donor, 0)
                        ?? throw new InvalidOperationException("bdg_adm_production1_s1 has no ghost phase");
            ghost.Id = Guid.NewGuid().ToString();
            ghost.StructurePrefab = marker.StructurePrefab;  // the hologram prefab, as AdMech does
            ghost._simulationData.DistanceToConstructorToTriggerConstruction = GhostTriggerDistance;
            phases[0] = ghost;

            site._simulationData.AutoGainedConstructionPointsPerSecond = 0f;
            // the drop-pod impact (damage circle, force) would hit the Enginseer standing next to the site
            site.TimedEffects?._list?.Clear();
        }

        // ---- buildings ----------------------------------------------------------------------------------------

        /// <summary>The barracks offers the M2.2 research (false: none, as in M2.1).</summary>
        internal static bool BarracksHostsResearch { get; private set; }

        /// <summary>Infantry Command: the Space Marine barracks building Cadians and Shock Troops (the M2.3 squad clones when
        /// the wargear is in, w != null), researching Flak Armour and Drill Sergeants when M2.2 is in (both null: no
        /// research).</summary>
        private static StructureData BuildBarracks(ResearchData flak, ResearchData drill, WargearContent w)
        {
            const string src = "bdg_spm_production1_s1";
            var s = GuardStructure(src, Barracks, "UnitCardSpriteAtlas$$Icon_con_spm_production1_s1");
            BuilderPhases(s, src);
            // M2.5: own name and description (the source reads "Chapel Barracks"); the role stays "Production Structure"
            var bui = OwnUi(s, src);
            if (bui != null) OwnText(bui, Barracks);
            else Plugin.Logger.LogError(Barracks + ": UIEntityData shared or missing; keeps the vanilla name");
            Phase<FinishedStructurePhaseData>(s, 2)._simulationData._maxHealth = 2000;  // [P] vanilla 1500
            // the Space Marine upgrade, unit options and the Thunderhawk delivery go; research see below
            RemoveAll(s.UnitySystemData, i => i?.TryCast<UpgradeSlotsData>() != null || i?.TryCast<UnitBuildOptionData>() != null
                                             || i?.TryCast<Code.Data.Systems.ProductionThunderhawkDeliveryData>() != null);
            BarracksHostsResearch = HostResearch(s, src, flak, drill);
            // the Forward Command's options carry no conditions and no skirmish overrides
            var cadians = UnitOption("bdg_imp_production1_s1", CadiansSource);
            cadians.SimulationData._buildTime = 12f;  // [P]
            var shock = UnitOption("bdg_imp_production1_s1", ShockSource);
            shock.SimulationData._buildTime = 15f;    // [P]
            shock.SimulationData._buildCost = Costs((ResourceType.Requisition, ShockPrice));
            if (w != null)
            {
                // still unregistered: a failed wargear registration points them back (DropWargear)
                cadians.Unit = w.Cadians;
                shock.Unit = w.Shock;
            }
            s.UnitySystemData.Add(cadians);
            s.UnitySystemData.Add(shock);
            return s;
        }

        /// <summary>
        /// Keeps the barracks source's options for the two Space Marine research the Guard clones come from (it hosts
        /// both in vanilla), pointed at the clones and without the Space Marine upgrade condition; every other Space
        /// Marine research goes (Visible in the template whitelist, and nothing filters research by faction). A changed
        /// source is logged, not thrown: the barracks then hosts nothing and the clones stay unused.
        /// </summary>
        private static bool HostResearch(StructureData s, string src, ResearchData flak, ResearchData drill)
        {
            ResearchOptionData optFlak = null, optDrill = null;
            if (flak != null && drill != null)
            {
                optFlak = Find<ResearchOptionData>(s.UnitySystemData, o => o.Research?._identifier == "res_spm_startingunits_armor_1");
                optDrill = Find<ResearchOptionData>(s.UnitySystemData, o => o.Research?._identifier == "res_spm_productionspeed_prod1");
                if (optFlak == null || optDrill == null)
                {
                    Plugin.Logger.LogError($"{src} no longer offers res_spm_startingunits_armor_1 and res_spm_productionspeed_prod1; the Guard barracks researches nothing");
                    optFlak = optDrill = null;
                }
            }
            RemoveAll(s.UnitySystemData, i =>
            {
                var r = i?.TryCast<ResearchOptionData>();
                return r != null && (optFlak == null || (r.Pointer != optFlak.Pointer && r.Pointer != optDrill.Pointer));
            });
            if (optFlak == null) return false;
            optFlak.Research = flak;
            optFlak.Conditions?._list?.Clear();   // had none
            optDrill.Research = drill;
            optDrill.Conditions?._list?.Clear();  // drops HasUpgrade upg_spm_production1_upgrade1 (no such upgrade here)
            return true;
        }

        /// <summary>Tarantula turret: the Space Marine small turret, without its Space Marine twin-lascannon upgrade.</summary>
        private static StructureData BuildTarantula()
        {
            const string src = "bdg_spm_turretsmall_base_s1";
            var s = GuardStructure(src, Tarantula, "UnitCardSpriteAtlas$$Icon_con_spm_turretsmall_base_s1");
            BuilderPhases(s, src);
            // M2.5: an own name key with the same text, as insurance against a vanilla rename
            var tui = OwnUi(s, src);
            if (tui != null) OwnNameOnly(tui, Tarantula);
            else Plugin.Logger.LogError(Tarantula + ": UIEntityData shared or missing; keeps the vanilla name");
            RemoveAll(s.UnitySystemData, i => i?.TryCast<UpgradeSlotsData>() != null);
            return s;
        }

        /// <summary>
        /// A Guard construction option: faction 5, built by a unit (the Enginseer), costs as given (the source's
        /// skirmish cost override removed), placement = spawn the structure in its first phase (the ghost).
        /// </summary>
        private static ConstructionOptionData ConstructionOption(string sourceId, string id, StructureData structure,
            Il2CppStructArray<ResourceCost> cost, string card)
        {
            var c = Copy<ConstructionOptionData>(sourceId, id);
            c._previewStructure = structure;
            var sim = c.SimulationData;
            sim.Faction = F.ImperialGuard;
            sim.Provider = ConstructionOptionProvider.Unit;
            sim.Hidden = false;
            sim._buildCost = cost;
            ClearCostOverride(sim._skirmishOverrides);
            c.SubFactionOverrides?.Clear();
            c.CardIdentifier = card;

            // vanilla: Or(distance to an HQ, research) ? drop the site : drop the marker. Ours: always the ghost.
            var spawn = FindSpawn(c.ConstructionPlacementEffects?._list)
                        ?? throw new InvalidOperationException($"{sourceId} places no structure");
            spawn.Structure = structure;
            spawn.SimulationData.StructurePhase = StructurePhaseSpawnOption.FirstPhase;
            var effects = c.ConstructionPlacementEffects._list;
            effects.Clear();
            effects.Add(spawn);
            return c;
        }

        private static SpawnStructureActionConfigData FindSpawn(Il2CppSystem.Collections.Generic.List<KingArt.Data.AbstractActionConfigData> effects)
        {
            if (effects == null) return null;
            for (int i = 0; i < effects.Count; i++)
            {
                var spawn = effects[i]?.TryCast<SpawnStructureActionConfigData>();
                if (spawn != null) return spawn;
                var conditional = effects[i]?.TryCast<ConditionalActionConfigData>();
                if (conditional == null) continue;
                spawn = FindSpawn(conditional.FailedActions?._list) ?? FindSpawn(conditional.FulfilledActions?._list);
                if (spawn != null) return spawn;
            }
            return null;
        }

        /// <summary>Removes a skirmish cost override (parsed dictionary and serialized entry) so the base cost applies.</summary>
        private static void ClearCostOverride(KingArt.BattleLib.Data.Overrides.SkirmishOverrideCollection overrides)
        {
            if (overrides == null) return;
            const string key = "OVERRIDE_KEY_ResourceCost";
            overrides.ClearResourceCostsOverride(key);
            var entries = overrides._serializedOverrideEntries;
            if (entries == null) return;
            for (int i = 0; i < entries.Length; i++)
                if (entries[i] != null && entries[i].Contains("|" + key + "|")) entries[i] = "";
        }

        // ---- the builder --------------------------------------------------------------------------------------

        /// <summary>
        /// The Tech-Priest Enginseer: the AdMech datasmith (model, voice, repair) serving the Guard. It lists the
        /// Guard construction options in panel order; the slot's construction pool only accepts options of the slot's
        /// faction, so faction-5 options on a faction-5 unit (ConstructionSystem.RegisterEntityOption, 7087 0323AEE0).
        /// M2.5: never throws for too many options (it runs in Inject's main try): keeps 10, returns the rest in trimmed.
        /// </summary>
        private static UnitData BuildEnginseer(ConstructionOptionData[] options, out List<ConstructionOptionData> trimmed)
        {
            const string src = "unit_adm_datasmith_standard_default";
            // the build panel has 10 fixed slots (AbstractConstructionModel.get_SlotCount 0xA8F4C0); an 11th would exist in
            // the simulation and the AI but be invisible
            trimmed = new List<ConstructionOptionData>();
            if (options.Length > 10)
            {
                for (int i = 10; i < options.Length; i++) trimmed.Add(options[i]);
                Plugin.Logger.LogError($"{options.Length} construction options; the build panel shows 10. Left out: " +
                                       string.Join(", ", trimmed.ConvertAll(o => o.Identifier)));
                Array.Resize(ref options, 10);
            }
            var e = Copy<UnitData>(src, Enginseer);
            e.SimulationData.Faction = F.ImperialGuard;

            var builds = new List<StructureBuildOptionData>();
            foreach (var item in Items(e.UnitySystemData))
            {
                var b = item?.TryCast<StructureBuildOptionData>();
                if (b != null) builds.Add(b);
            }
            if (builds.Count < options.Length)
            {
                // the datasmith has 9: fresh option objects from a second unregistered copy (one object listed twice would be
                // one option twice, SerializeReference). Register keys an option on its owner's id (00EC75C0), so a second
                // copy's option with the same Id is harmless.
                var spare = Object.Instantiate(Get<UnitData>(src).Cast<Object>()).Cast<UnitData>();
                foreach (var item in Items(spare.UnitySystemData))
                {
                    if (builds.Count >= options.Length) break;
                    var b = item?.TryCast<StructureBuildOptionData>();
                    if (b == null) continue;
                    e.UnitySystemData.Add(b);   // after the nine: panel order = list order
                    builds.Add(b);
                }
                Check(builds.Count >= options.Length, $"{src}: only {builds.Count} construction slots for {options.Length} options");
            }
            var keep = new HashSet<IntPtr>();
            for (int i = 0; i < options.Length; i++)
            {
                builds[i].ConstructionOption = options[i];
                keep.Add(builds[i].Pointer);
            }
            RemoveAll(e.UnitySystemData, i => i?.TryCast<StructureBuildOptionData>() != null && !keep.Contains(i.Pointer));

            // keep the pre-installed Repair (starterskill); the Kastelan protocol switch is AdMech only
            var slots = Find<UpgradeSlotsData>(e.UnitySystemData)?.UpgradeSlots?._list
                        ?? throw new InvalidOperationException($"{src} has no upgrade slots");
            bool repair = false;
            for (int i = slots.Count - 1; i >= 0; i--)
            {
                if (slots[i]?.SlotTag == "protocolswitch") slots.RemoveAt(i);
                else if (slots[i]?.SlotTag == "starterskill" && slots[i].PreInstalledUpgradeData?._identifier == RepairUpgrade) repair = true;
            }
            if (!repair) throw new InvalidOperationException($"{src} has no pre-installed {RepairUpgrade}");

            var ui = Find<UIEntityData>(e.UnitySystemData);
            ShowTextOf(ui, Find<UIEntityData>(Get<UnitData>(src).UnitySystemData), src);
            if (ui != null)
            {
                ui.AttachAbility = null;  // attaches to a Kastelan robot
                // the datasmith's name and description talk about Kastelan robots: own keys (IgText); the role
                // ("Utility Infantry") stays. A deliberate dependency of this M2.1 unit on IgText, tiers or not: if
                // IgText cannot reach the text table, the Enginseer shows raw keys (logged), like the M2.2 objects
                OwnText(ui, Enginseer);
            }

            // no spawnlord tags: the starting builder comes from the plugin's FindAvailableUnits branch, which only acts
            // in a Guard skirmish (campaign scenarios also ask for Set_StarterBuilderUnit)
            e.SpawnlordTags.Clear();
            var tags = e.GameplayTags;
            for (int i = tags.Count - 1; i >= 0; i--)
            {
                string name = tags[i]?.classRef ?? "";
                int comma = name.IndexOf(',');
                if (comma >= 0) name = name.Substring(0, comma);
                if (name.EndsWith("+Unit_Datasmith") || name.EndsWith("+Set_Cult")) tags.RemoveAt(i);
            }
            return e;
        }

        /// <summary>The Enginseer's pre-installed repair (an AdMech upgrade; installing a pre-installed upgrade has no
        /// faction check, it only has to be in the slot's upgrade whitelist).</summary>
        internal const string RepairUpgrade = "upg_adm_repair_ability";

        // ---- the panel order (M2.5, D2) --------------------------------------------------------------------------

        /// <summary>The registered Enginseer's construction options in list order (= panel order), read back after
        /// Register(enginseer).</summary>
        internal static List<string> EnginseerPanel { get; private set; } = new List<string>();

        /// <summary>Layout B, rows by role: keys I O P [ ] = barracks, Tactica Control, Mechanized and Armoured Command, Forward
        /// Command; L ; ' , . = Tarantula, Bunker, Aegis (or the emplacement), battery, landing pad. The one source of truth for
        /// the Enginseer, the self-test and plans m22 and m24; plan m25 checks it against its own list (LayoutB). A missing part
        /// is skipped and later cards shift left. A property, not a static initializer: it reads the config values set in
        /// Plugin.Load.</summary>
        private static string[] PanelOrder => new[] { ConBarracks, ConTacticaControl, ConMechCommand, ConArmCommand, ConForward,
                                                      ConTarantula, ConBunker, AegisLook != AegisLooks.Off ? ConAegis : ConEmplacement,
                                                      ConBattery, ConValkyriePad };

        /// <summary>The prepared options in PanelOrder; nulls skipped.</summary>
        private static ConstructionOptionData[] PanelCons(Dictionary<string, ConstructionOptionData> byId)
        {
            var l = new List<ConstructionOptionData>();
            foreach (var id in PanelOrder) if (byId.TryGetValue(id, out var c) && c != null) l.Add(c);
            return l.ToArray();
        }

        /// <summary>What the panel should show after Publish (SelfTestPanel and the m22 and m24 plans read it).</summary>
        internal static List<string> ExpectedPanel()
        {
            var ready = new Dictionary<string, bool>
            {
                [ConBarracks] = true, [ConTarantula] = true, [ConTacticaControl] = TiersReady, [ConMechCommand] = TiersReady,
                [ConArmCommand] = TiersReady, [ConForward] = ForwardReady, [ConBunker] = BunkerReady, [ConAegis] = AegisReady,
                [ConEmplacement] = EmplacementReady, [ConBattery] = BatteryReady, [ConValkyriePad] = PadReady,
            };
            return new List<string>(Array.FindAll(PanelOrder, id => ready.TryGetValue(id, out bool r) && r));
        }

        /// <summary>After Register(enginseer): the registered option order (filled by 00EC75C0). Never throws.</summary>
        private static void ReadBackPanel(UnitData enginseer)
        {
            try
            {
                var l = new List<string>();
                foreach (var item in Items(enginseer.UnitySystemData))
                {
                    var b = item?.TryCast<StructureBuildOptionData>();
                    if (b != null) l.Add(b.SimulationData?.ConstructionOptionIdentifier);
                }
                EnginseerPanel = l;
            }
            catch (Exception e) { Plugin.Logger.LogError("Enginseer panel read-back: " + e); }
        }

        // ---- small shared helpers (M2.5) ------------------------------------------------------------------------

        /// <summary>After a failure: the (unregistered) Enginseer no longer lists this option. Throws if it still does.</summary>
        private static void DropConstruction(ConstructionOptionData con, UnitData enginseer, string what)
        {
            RemoveAll(enginseer.UnitySystemData, i => i?.TryCast<StructureBuildOptionData>()?.ConstructionOption?.Pointer == con.Pointer);
            Check(Find<StructureBuildOptionData>(enginseer.UnitySystemData, o => o.ConstructionOption?.Pointer == con.Pointer) == null,
                $"{Enginseer} still builds {what}");
        }

        private static Il2CppReferenceArray<TypeReference> Tags(params TypeReference[] tags)
        {
            var a = new Il2CppReferenceArray<TypeReference>(tags.Length);
            for (int i = 0; i < tags.Length; i++) a[i] = tags[i];
            return a;
        }

        /// <summary>A new GameplayTags array without the tag whose classRef ends in "+name"; the clone's resolved TypeReferences
        /// are kept (as DropTags).</summary>
        private static void DropTag(StructurePhaseSimulationData sim, string name)
        {
            var keep = new List<TypeReference>();
            var tags = sim.GameplayTags;
            for (int i = 0; tags != null && i < tags.Length; i++)
            {
                string n = tags[i]?.classRef ?? "";
                int comma = n.IndexOf(',');
                if (comma >= 0) n = n.Substring(0, comma);
                if (!n.EndsWith("+" + name)) keep.Add(tags[i]);
            }
            sim.GameplayTags = Tags(keep.ToArray());
        }

        /// <summary>True if a tag's classRef ends in "+name".</summary>
        private static bool HasTagNamed(Il2CppReferenceArray<TypeReference> tags, string name)
        {
            for (int i = 0; tags != null && i < tags.Length; i++)
            {
                string n = tags[i]?.classRef ?? "";
                int comma = n.IndexOf(',');
                if (comma >= 0) n = n.Substring(0, comma);
                if (n.EndsWith("+" + name)) return true;
            }
            return false;
        }

        /// <summary>Number of tags of this type (the resolved type, as TagSet compares); -1 if any tag is unresolved.</summary>
        private static int TagCount<TTag>(Il2CppReferenceArray<TypeReference> tags)
        {
            int n = 0;
            for (int i = 0; tags != null && i < tags.Length; i++)
            {
                var t = tags[i]?.type;   // the field, not the Type property (which throws when unresolved)
                if (t == null) return -1;
                if (t.Equals(Il2CppType.Of<TTag>())) n++;
            }
            return n;
        }

        /// <summary>Health and armour, with the skirmish Int override removed ("Int|OVERRIDE_KEY_Health|...").</summary>
        private static void SetPhaseHealth(StructurePhaseSimulationData sim, int hp, int armour)
        {
            sim._maxHealth = hp;
            sim._armor = armour;
            ClearOverride(sim._skirmishOverrides, "OVERRIDE_KEY_Health", isFloat: false);
        }

        /// <summary>True if no serialized skirmish override entry names this key.</summary>
        private static bool NoOverride(KingArt.BattleLib.Data.Overrides.SkirmishOverrideCollection o, string key)
        {
            var e = o?._serializedOverrideEntries;
            for (int i = 0; e != null && i < e.Length; i++) if (e[i] != null && e[i].Contains("|" + key + "|")) return false;
            return true;
        }

        /// <summary>Stable ghost and site ids after BuilderPhases, which gives the ghost Guid.NewGuid() and keeps the vanilla site
        /// id. The M2.1/M2.2 structures stay as they are.</summary>
        private static void StablePhaseIds(StructureData s)
        {
            Phase<GhostPreviewPhaseData>(s, 0).Id = StableId(s.Identifier + "/ghost");
            Phase<ConstructionSitePhaseData>(s, 1).Id = StableId(s.Identifier + "/site");
        }

        /// <summary>M2.5 (recipe §19, D16): before any phase edit (BuilderPhases, GraftBuilderPhases, DropTag, health), the clone's
        /// phase list wrapper and list, every phase object and a site's effect lists are its own, not its source's (Instantiate
        /// may keep a [SerializeReference] object shared). Throws, so the part is left out with nothing written.</summary>
        private static void CheckOwnPhases(StructureData s, string sourceId)
        {
            var w = s.StructurePhases;
            var vw = Get<StructureData>(sourceId).StructurePhases;
            Check(w?._list != null && vw?._list != null && w.Pointer != vw.Pointer && w._list.Pointer != vw._list.Pointer && w._list.Count == vw._list.Count,
                $"{sourceId}: phase list shared with vanilla, missing or of another length");
            var l = w._list;
            var vl = vw._list;
            for (int i = 0; i < l.Count; i++)
            {
                Check(l[i] != null && (vl[i] == null || l[i].Pointer != vl[i].Pointer), $"{sourceId}: phase {i} shared with vanilla or missing");
                var site = l[i].TryCast<ConstructionSitePhaseData>();
                var vsite = vl[i]?.TryCast<ConstructionSitePhaseData>();
                if (site == null || vsite == null) continue;
                bool Own(KingArt.ListWrapper.ActionDataList a, KingArt.ListWrapper.ActionDataList va) =>
                    a == null || (a.Pointer != va?.Pointer && (a._list == null || a._list.Pointer != va?._list?.Pointer));
                Check(Own(site.TimedEffects, vsite.TimedEffects) && Own(site.ConstructionStartedEffects, vsite.ConstructionStartedEffects),
                    $"{sourceId}: site {i} effect lists shared with vanilla");
            }
        }

        // ---- self-test after registration ---------------------------------------------------------------------

        /// <summary>Logs what the simulation side made of the clones; any mismatch is an error line, not a failure.</summary>
        private static void SelfTest()
        {
            var problems = new List<string>();
            foreach (var (con, bdg) in new[] { (ConBarracks, Barracks), (ConTarantula, Tarantula) })
            {
                ConstructionOptionSimulationData c = null;
                if (!AbstractSimulationData<ConstructionOptionSimulationData>.TryGetEntry(con, out c) || c == null) { problems.Add(con + " not registered"); continue; }
                if (c.StructureIdentifier != bdg || c.Faction != F.ImperialGuard || c.Provider != ConstructionOptionProvider.Unit)
                    problems.Add($"{con}: structure {c.StructureIdentifier}, faction {c.Faction}, provider {c.Provider}");
                StructureSimulationData s = null;
                if (!AbstractSimulationData<StructureSimulationData>.TryGetEntry(bdg, out s) || s == null) problems.Add(bdg + " not registered");
                else if (s.CanConstructByItself) problems.Add(bdg + " still builds itself");
            }
            UnitSimulationData u = null;
            if (!AbstractSimulationData<UnitSimulationData>.TryGetEntry(Enginseer, out u) || u == null) problems.Add(Enginseer + " not registered");
            else if (u.Faction != F.ImperialGuard) problems.Add($"{Enginseer}: faction {u.Faction}");
            if (TiersReady) SelfTestTiers(problems);
            if (WargearReady) SelfTestWargear(problems);
            if (StratagemsReady) SelfTestStratagems(problems);
            // M2.4, each in its own try: a throwing part costs one entry, not the other parts' checks
            void Part(string name, Action<List<string>> test)
            {
                try { test(problems); }
                catch (Exception e) { problems.Add(name + ": " + e.Message); }
            }
            if (SwsReady || KasrkinReady || CommandSquadReady) Part("M2.4 infantry", SelfTestInfantry);
            if (CommissarReady) Part("Lord Commissar", SelfTestCommissar);
            if (BatteryReady) Part("Field Ordnance Battery", SelfTestBattery);
            // M2.5
            Part("Enginseer panel", SelfTestPanel);
            Part("Guard names", SelfTestNames);   // the capture-point names are checked at the end of AddNodes (registered there)
            if (BunkerReady || AegisReady || EmplacementReady) Part("M2.5 fortifications", SelfTestFort);
            if (ForwardReady) Part("Forward Command", SelfTestForward);
            if (PadReady) Part("Valkyrie Landing Pad", SelfTestPad);
            if (RefillReady) Part("Reinforcement", SelfTestRefill);
            Part("Upkeep", SelfTestUpkeep);
            Part("Experience", SelfTestVeterancy);
            if (HeroModelsReady) Part("Commander and Veteran", SelfTestHeroes);
            if (MinesReady) Part("Mine Field", SelfTestMines);
            Part("M2.6", SelfTestM26);   // each check in its own part; problems are listed, nothing is dropped
            if (TiersReady) Part("vehicles", SelfTestArmour);
            if (problems.Count == 0) Plugin.Logger.LogInfo("Imperial Guard content self-test OK");
            else Plugin.Logger.LogError("Imperial Guard content self-test: " + string.Join("; ", problems));
        }

        /// <summary>The registered panel against PanelOrder (also with the tiers out: then the M2.1 panel).</summary>
        private static void SelfTestPanel(List<string> problems)
        {
            var want = ExpectedPanel();
            if (string.Join(",", EnginseerPanel) != string.Join(",", want))
                problems.Add($"{Enginseer} builds [{string.Join(", ", EnginseerPanel)}], expected [{string.Join(", ", want)}]");
            if (EnginseerPanel.Count > 10) problems.Add($"{Enginseer}: {EnginseerPanel.Count} construction options (the panel shows 10)");
            foreach (var con in EnginseerPanel)
            {
                ConstructionOptionSimulationData c = null;
                if (!AbstractSimulationData<ConstructionOptionSimulationData>.TryGetEntry(con, out c) || c == null) problems.Add(con + " not registered");
                else if (c.Faction != F.ImperialGuard || c.Provider != ConstructionOptionProvider.Unit) problems.Add($"{con}: faction {c.Faction}, provider {c.Provider}");
            }
        }

        /// <summary>The Guard structures' own name stems, the vanilla donors' untouched overrides, the donor print. The text keys
        /// themselves are added only at a Guard match start or in the lobby, so they are not checked here (m25 R2(b) does).</summary>
        private static void SelfTestNames(List<string> problems)
        {
            var own = new List<string> { Hq, Barracks, Tarantula };
            if (ForwardReady) own.Add(ForwardCommand);
            if (PadReady) own.Add(ValkyriePad);
            if (BunkerReady) own.Add(Bunker);
            if (AegisReady) own.Add(Aegis);
            if (EmplacementReady) { own.Add(Emplacement); own.Add(EmplacementFlamer); }
            foreach (var id in own)
            {
                var ui = Find<UIEntityData>(Get<StructureData>(id).UnitySystemData);
                if (ui?.LocaKeyNameOverride != id) problems.Add($"{id}: name stem '{ui?.LocaKeyNameOverride}'");
            }
            if (MinesReady && Get<UpgradeData>(UpgMines).LocaKeyNameOverride != UpgMines) problems.Add(UpgMines + ": name stem");
            if (EmplacementReady && Get<UpgradeData>(UpgEmplacementFlamer).LocaKeyNameOverride != "upg_spm_turretlarge_heavyflamer")
                problems.Add(UpgEmplacementFlamer + ": name stem");
            foreach (var id in UiDonorsEmpty)   // the vanilla objects still read their own keys
            {
                var ui = Find<UIEntityData>(Get<StructureData>(id).UnitySystemData);
                if (ui == null || ui.LocaKeyNameOverride != "" || ui.LocaKeyDescriptionOverride != "")
                    problems.Add($"vanilla {id}: overrides '{ui?.LocaKeyNameOverride}'/'{ui?.LocaKeyDescriptionOverride}'");
            }
            string now = VanillaUiPrint();
            if (_vanillaUi != now) problems.Add("a vanilla UIEntityData changed during the injection: " + _vanillaUi + " -> " + now);
        }
    }
}
