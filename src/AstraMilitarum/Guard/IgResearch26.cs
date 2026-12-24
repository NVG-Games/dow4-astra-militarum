using System;
using System.Collections.Generic;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Resources;
using KingArt.Data;
using Rotorz.Games.Reflection;
using F = KingArt.BattleLib.Config.Faction;
using KCode = KingArt.Code.Data;
using Tag = KingArt.BattleLib.Public.Tag;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.6 part A (build 7087, research notes m26, final recipe section 4): eight research items in the hosts that
    /// already exist. Infantry Command: Forward Observers, Regimental Standard; Tactica Control: Supply Lines I/II, Entrenchment
    /// I/II (II hidden until I is done: DependsOnResearch, enforced by the simulation); Mechanized Command: Reinforced Chassis;
    /// Armoured Command: Ablative Plating. All free, with the durations of their DESIGN sources (D2). Each group is prepared on its
    /// own (a failed group is left out); nothing is written into a host until every group is built, and the whole part is undone
    /// if that commit fails. Every item registers before its hosts.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string ResChassis = "res_imp_reinforcedchassis_1", ResAblative = "res_imp_ablativeplating_1", ResSupply1 = "res_imp_supplylines_1",
            ResSupply2 = "res_imp_supplylines_2", ResObservers = "res_imp_forwardobservers_1", ResEntrench1 = "res_imp_entrenchment_1",
            ResEntrench2 = "res_imp_entrenchment_2", ResStandard = "res_imp_regimentalstandard_1";
        internal const float ChassisRel = 0.15f, AblativeAbs = 0.15f, SupplyRel = 0.25f, ObserversRel = 0.5f, EntrenchAbs = 400f;   // [P] (D6)
        /// <summary>Fallback switch (D5, K15): false leaves the Enginseer's battery out of Entrenchment (the text drops it).</summary>
        internal const bool EntrenchBatteryTag = true;
        /// <summary>[Test] M26ResearchSeconds; set in Plugin.Load for plan m26 only (0 = off). Only the 8 M2.6 clones.</summary>
        internal static int M26ResearchSeconds;
        /// <summary>D2: the durations of the DESIGN 2.6 sources [V resline_7087]; all free (the donors' Cost is empty and kept).</summary>
        internal static readonly Dictionary<string, int> Research26Seconds = new Dictionary<string, int>
        {
            [ResChassis] = 240, [ResAblative] = 180, [ResSupply1] = 210, [ResSupply2] = 210,
            [ResObservers] = 60, [ResEntrench1] = 300, [ResEntrench2] = 300, [ResStandard] = 150,
        };
        internal static int Secs(string id) => M26ResearchSeconds > 0 ? M26ResearchSeconds : Research26Seconds[id];
        /// <summary>The intended research panel of each host, in UnitySystemData order = card order [I as m25 F5]. Groups that are out
        /// are skipped. One source of truth for the append order, SelfTestM26 and m26.</summary>
        internal static readonly (string Host, string[] Ids)[] ResearchPanels =
        {
            (Barracks, new[] { ResFlak, ResDrill, ResObservers, ResStandard }),
            (TacticaControl, new[] { ResArmoured, ResSupply1, ResEntrench1, ResSupply2, ResEntrench2 }),
            (MechCommand, new[] { ResChassis }), (ArmCommand, new[] { ResAblative }),
        };

        internal static int Research26Count { get; private set; }
        internal static bool ChassisReady { get; private set; }
        internal static bool AblativeReady { get; private set; }
        internal static bool SupplyReady { get; private set; }
        internal static bool ObserversReady { get; private set; }
        internal static bool EntrenchReady { get; private set; }
        internal static bool StandardReady { get; private set; }
        /// <summary>Entrenchment reaches the Enginseer's battery (its finished phase carries the fortification tag); the text also
        /// needs BatteryReady.</summary>
        internal static bool EntrenchBattery { get; private set; }
        /// <summary>The Regimental Standard's unit ids, as prepared (SelfTestM26 and m26).</summary>
        internal static readonly List<string> StandardUnits = new List<string>();
        private static Research26Content _research26;

        private sealed class ResGroup
        {
            internal string Name;
            internal readonly List<ResearchData> Items = new List<ResearchData>();
            internal readonly List<(StructureData Host, ResearchOptionData Option)> Options = new List<(StructureData, ResearchOptionData)>();
            internal readonly List<(StructureData Host, ResearchOptionData Option)> Added = new List<(StructureData, ResearchOptionData)>();
            internal bool Registered;
        }

        private sealed class Research26Content
        {
            internal readonly List<ResGroup> Groups = new List<ResGroup>();
            internal FinishedStructurePhaseData BatteryPhase;                  // set only when the tag is written
            internal Il2CppReferenceArray<TypeReference> BatteryTagsBefore;
        }

        // ---- prepare ----------------------------------------------------------------------------------------

        private static Research26Content PrepareResearch26(TierContent t, StructureData barracks, WargearContent w, SquadContent sws, SquadContent kas,
                                                           SquadContent cmd, SquadContent snipers, BatteryContent battery)
        {
            string vanilla = VanillaResearchPrint();
            var c = new Research26Content();
            // one unregistered copy per donor building; options come from these, never from the registered buildings
            StructureData prod1 = null, rc = null;
            StructureData Prod1() => prod1 ??= DonorCopy<StructureData>("bdg_spm_production1_s1");
            StructureData Rc() => rc ??= DonorCopy<StructureData>("bdg_spm_researchcenter_s1");
            void Group(string name, Action<ResGroup> build)
            {
                var g = new ResGroup { Name = name };
                try
                {
                    build(g);
                    Check(g.Items.Count > 0 && g.Items.Count == g.Options.Count, name + ": items and options");
                    c.Groups.Add(g);
                }
                catch (VanillaChangedException) { throw; }
                catch (Exception e) { Plugin.Logger.LogError($"Imperial Guard M2.6 research: the {name} group could not be prepared; left out: " + e); }
            }

            Group("Chassis", g =>
            {
                var r = StatsResearch("res_spm_walker_toughness_1", ResChassis, "Reinforced Chassis",
                    "ApplyToTagsComponentData,MaxHealthBuffComponentData,BuffComponentData,BuffModifierComponentData", out var cs);
                var att = Comp<KCode.ApplyToTagsComponentData>(cs);
                var mod = Comp<KCode.BuffModifierComponentData>(cs);
                Check(Is<Tag.Type_Walker>(att.HasTags) && (att.NoneTags?.Length ?? 0) == 0 && Near(mod._relativeModifier, 0.15f) && mod._absoluteModifier == 0f,
                    "res_spm_walker_toughness_1: tags or modifier");
                // Sentinels are Phase_Mid; the Knight and the Dorn are Phase_Late [V D-E §2.5]. HasTags kept; new array
                att.NoneTags = Tags(TypeRef<Tag.Phase_Late>());
                mod._relativeModifier = ChassisRel;
                r.Icon = "UpgradeIconsAtlas$$Icon_res_spm_walker_toughness_1";
                var o = HostOption(DonorCopy<StructureData>("bdg_spm_production3_s1"), "bdg_spm_production3_s1", "res_spm_production3_xp_buff_1", 0);
                Bind(g, r, o, t.Mech, MechCommand);
                ValidateResearch26(r, "", null);
            });
            Group("Ablative", g =>
            {
                var r = StatsResearch("res_spm_tank_invulsave_1", ResAblative, "Ablative Plating",
                    "ApplyToTagsComponentData,BuffComponentData,BuffModifierComponentData,InvulnerabilitySaveBuffComponentData", out var cs);
                var att = Comp<KCode.ApplyToTagsComponentData>(cs);
                var mod = Comp<KCode.BuffModifierComponentData>(cs);
                // no edit: the Dorn (Castigator included: same unit id) and the Tank Commander carry Set_HeavyVehicles (VehicleUnit)
                Check(Is<Tag.Set_HeavyVehicles>(att.HasTags) && Near(mod._absoluteModifier, AblativeAbs) && mod._relativeModifier == 0f,
                    "res_spm_tank_invulsave_1: tags or modifier");
                r.Icon = "UpgradeIconsAtlas$$Icon_res_spm_tank_invulsave_1";
                var o = HostOption(DonorCopy<StructureData>("bdg_spm_production2_s1"), "bdg_spm_production2_s1", "res_spm_tank_invulsave_1", 1);
                Bind(g, r, o, t.Arm, ArmCommand);
                ValidateResearch26(r, "", null);
            });
            Group("Supply", g =>
            {
                var opts = OptionsOf(Rc());
                Check(opts.Count == 5, $"bdg_spm_researchcenter_s1: {opts.Count} research options, expected 5");
                foreach (var (id, name, at, icon, depends) in new[]
                         {
                             (ResSupply1, "Munitorum Supply Lines I", 1, "UpgradeIconsAtlas$$Icon_upg_spm_powergenerator1", ""),
                             (ResSupply2, "Munitorum Supply Lines II", 3, "UpgradeIconsAtlas$$Icon_upg_spm_powergenerator2", ResSupply1),
                         })
                {
                    var r = StatsResearch("res_spm_power_income_1", id, name, "IncomeBuffComponentData,BuffComponentData", out var cs);
                    var inc = Comp<KCode.IncomeBuffComponentData>(cs);
                    Check(inc.ResourceType == ResourceType.Power && Near(inc.RelativeModifier, 1.25f) && inc.AbsoluteModifier == 0f,
                        "res_spm_power_income_1: income component");
                    inc.RelativeModifier = SupplyRel;
                    r.Icon = icon;
                    if (depends != "") Tier3(r, depends, t.Mech, id + "/mech");
                    var o = opts[at];
                    CheckOwnOption(o, "bdg_spm_researchcenter_s1");
                    Check(CondCount(o.Conditions) == 0, $"bdg_spm_researchcenter_s1 option {at}: conditions");
                    Bind(g, r, o, t.Tactica, TacticaControl);
                    ValidateResearch26(r, depends, depends != "" ? t.Mech : null);
                }
            });
            Group("Entrench", g =>
            {
                var opts = OptionsOf(Rc());
                Check(opts.Count == 5, $"bdg_spm_researchcenter_s1: {opts.Count} research options, expected 5");
                foreach (var (id, name, at, icon, depends) in new[]
                         {
                             (ResEntrench1, "Entrenchment I", 2, "UpgradeIconsAtlas$$Icon_res_adm_fortification_price_reduction", ""),
                             (ResEntrench2, "Entrenchment II", 4, "UpgradeIconsAtlas$$Icon_res_ork_buildings_toughness_1", ResEntrench1),
                         })
                {
                    var r = StatsResearch("res_spm_walker_toughness_1", id, name,
                        "ApplyToTagsComponentData,MaxHealthBuffComponentData,BuffComponentData,BuffModifierComponentData", out var cs);
                    var att = Comp<KCode.ApplyToTagsComponentData>(cs);
                    var mod = Comp<KCode.BuffModifierComponentData>(cs);
                    Check(Is<Tag.Type_Walker>(att.HasTags) && (att.NoneTags?.Length ?? 0) == 0, "res_spm_walker_toughness_1: tags");
                    att.HasTags = Tags(TypeRef<Tag.TypeStructure_Fortification>());   // a new array; NoneTags stays the donor's (empty)
                    mod._absoluteModifier = EntrenchAbs;
                    mod._relativeModifier = 0f;
                    r.Icon = icon;
                    if (depends != "") Tier3(r, depends, t.Mech, id + "/mech");
                    var o = opts[at];
                    CheckOwnOption(o, "bdg_spm_researchcenter_s1");
                    Check(CondCount(o.Conditions) == 0, $"bdg_spm_researchcenter_s1 option {at}: conditions");
                    Bind(g, r, o, t.Tactica, TacticaControl);
                    ValidateResearch26(r, depends, depends != "" ? t.Mech : null);
                }
            });
            // the barracks hosts research only when M2.2's HostResearch found its donor options (D-E12)
            if (BarracksHostsResearch)
            {
                Group("Observers", g =>
                {
                    var r = StatsResearch("res_spm_conquerspeed_1", ResObservers, "Forward Observers",
                        "BuffComponentData,ConquerSpeedBuffComponentData,BuffModifierComponentData,ApplyToTagsComponentData", out var cs);
                    var att = Comp<KCode.ApplyToTagsComponentData>(cs);
                    var mod = Comp<KCode.BuffModifierComponentData>(cs);
                    Check((att.AnyTags?.Length ?? 0) == 2 && (att.HasTags?.Length ?? 0) == 0 && Near(mod._relativeModifier, 1f), "res_spm_conquerspeed_1: tags or modifier");
                    mod._relativeModifier = ObserversRel;
                    r.Icon = "UpgradeIconsAtlas$$Icon_res_spm_conquerspeed_1";
                    var o = HostOption(Prod1(), "bdg_spm_production1_s1", "res_spm_conquerspeed_1", 0);
                    Bind(g, r, o, barracks, Barracks);
                    ValidateResearch26(r, "", null);
                });
                Group("Standard", g =>
                {
                    var r = GuardResearch("res_spm_veterancy_common_1", ResStandard, "Regimental Standard", Secs(ResStandard),
                        beforeWrite: x => CheckOwnResearch(x, "res_spm_veterancy_common_1"));
                    var fx = r.ResearchEffects._list;
                    var eff = fx.Count == 1 ? fx[0]?.TryCast<RegisterVeterancyStartingLevelData>() : null;
                    Check(eff != null && eff.Units?.Count == 8 && eff.SimulationData?.StartingLevel == 1 && CondCount(r.Conditions) == 1,
                        "res_spm_veterancy_common_1 changed shape");
                    // starting veterancy is per slot and per unit id [V 03495E40]; an id whose squad is later dropped is harmless [I]
                    var units = new Il2CppSystem.Collections.Generic.List<UnitData>();
                    var seen = new HashSet<IntPtr>();
                    foreach (var u in new[] { w?.Cadians, Get<UnitData>(CadiansSource), w?.Shock, Get<UnitData>(ShockSource), sws?.Unit, kas?.Unit, cmd?.Unit, snipers?.Unit })
                        if (u != null && seen.Add(u.Pointer)) units.Add(u);   // a class list
                    eff.Units = units;
                    // ModifySimulationData (01165A70) appends and never clears
                    eff.SimulationData.UnitIdentifiers = new Il2CppSystem.Collections.Generic.List<string>();
                    var conds = Conds(r.Conditions, ResStandard);
                    conds.Clear();                                 // an Or of SPM buildings
                    var gate = StructureGate(t.Tactica, onlyWhenFailing: true);
                    gate.Id = StableId(ResStandard + "/tactica");
                    conds.Add(gate);
                    r.Icon = "UpgradeIconsAtlas$$Icon_res_spm_veterancy_common_1";
                    var o = HostOption(Prod1(), "bdg_spm_production1_s1", "res_spm_stealth_strength_1", 0);
                    Bind(g, r, o, barracks, Barracks);
                    ValidateResearch26(r, "", t.Tactica);
                    Check(eff.Units.Count == seen.Count && eff.SimulationData.UnitIdentifiers.Count == 0 && eff.SimulationData.StartingLevel == 1,
                        ResStandard + ": units or level");
                    StandardUnits.Clear();
                    for (int i = 0; i < units.Count; i++) StandardUnits.Add(units[i].Identifier);
                });
            }
            Check(c.Groups.Count > 0, "no M2.6 research group could be prepared");

            // commit: the options go into the hosts in ResearchPanels order; any throw undoes every add and the battery tag
            try
            {
                foreach (var (host, ids) in ResearchPanels)
                    foreach (var id in ids)
                        foreach (var g in c.Groups)
                            foreach (var (h, o) in g.Options)
                            {
                                if (o.Research?.Identifier != id) continue;
                                Check(h != null && h.Identifier == host, $"{id}: host {h?.Identifier}, expected {host}");
                                Check(Find<ResearchOptionData>(h.UnitySystemData, x => x.Pointer == o.Pointer) == null, $"{id}: already in {host}");
                                g.Added.Add((h, o));
                                h.UnitySystemData.Add(o);   // a class list: generic Add is safe
                            }
                if (EntrenchBatteryTag && battery != null && c.Groups.Exists(g => g.Name == "Entrench")) TagBattery(c, battery);
                CheckVanilla(vanilla, VanillaResearchPrint(), "M2.6 research");
            }
            catch
            {
                foreach (var g in c.Groups) UndoAdds(g);
                RestoreBattery(c);
                throw;
            }
            return c;
        }

        /// <summary>A Guard research with one CreateStats effect of the given component types (in order) and no condition; the
        /// copy's effects, components and conditions are checked to be its own before the first write.</summary>
        private static ResearchData StatsResearch(string src, string id, string name, string components, out CreateStatsEntityActionData cs)
        {
            var r = GuardResearch(src, id, name, Secs(id), beforeWrite: x => CheckOwnResearch(x, src));
            var fx = r.ResearchEffects?._list;
            cs = fx != null && fx.Count == 1 ? fx[0]?.TryCast<CreateStatsEntityActionData>() : null;
            Check(cs != null && CompNames(cs) == components && CondCount(r.Conditions) == 0,
                $"{src} changed shape: [{(cs == null ? "no CreateStats" : CompNames(cs))}], {CondCount(r.Conditions)} conditions");
            return r;
        }

        /// <summary>A II item: hidden and refused until I (DependsOnResearch [V 0338B801, 0369C6C0]), and needs the Mechanized
        /// Command (a gate the simulation enforces).</summary>
        private static void Tier3(ResearchData r, string depends, StructureData mech, string gateId)
        {
            r.SimulationData.DependsOnResearch = depends;
            var gate = StructureGate(mech, onlyWhenFailing: true);
            gate.Id = StableId(gateId);
            Conds(r.Conditions, r.Identifier).Add(gate);
        }

        /// <summary>The option of an unregistered building copy for a research id, checked to be its own, with the expected number
        /// of conditions (cleared).</summary>
        private static ResearchOptionData HostOption(StructureData copy, string src, string researchId, int conditions)
        {
            var o = Find<ResearchOptionData>(copy.UnitySystemData, x => x.Research?._identifier == researchId)
                    ?? throw new InvalidOperationException($"{src} offers no {researchId}");
            CheckOwnOption(o, src);
            Check(CondCount(o.Conditions) == conditions, $"{src} option {researchId}: {CondCount(o.Conditions)} conditions, expected {conditions}");
            Conds(o.Conditions, src + " option").Clear();
            return o;
        }

        private static void Bind(ResGroup g, ResearchData r, ResearchOptionData o, StructureData host, string hostId)
        {
            Check(host != null, hostId + " is not there");
            o.Research = r;                                        // Register copies Research._identifier (00EC6890)
            o.Id = StableId(hostId + "/" + r.Identifier);
            g.Items.Add(r);
            g.Options.Add((host, o));
        }

        private static List<ResearchOptionData> OptionsOf(StructureData s)
        {
            var l = new List<ResearchOptionData>();
            foreach (var i in Items(s.UnitySystemData)) { var o = i?.TryCast<ResearchOptionData>(); if (o != null) l.Add(o); }
            return l;
        }

        private static int CondCount(KingArt.ListWrapper.ConditionDataList l) => l?._list?.Count ?? 0;

        private static bool Near(float a, float b) => Math.Abs(a - b) < 0.0001f;

        private static T Comp<T>(CreateStatsEntityActionData cs) where T : Il2CppSystem.Object
        {
            var l = cs?.Components?._list;
            for (int i = 0; l != null && i < l.Count; i++) { var x = l[i]?.TryCast<T>(); if (x != null) return x; }
            throw new InvalidOperationException($"no {typeof(T).Name} in [{CompNames(cs)}]");
        }

        private static string CompNames(CreateStatsEntityActionData cs)
        {
            var r = new List<string>();
            var l = cs?.Components?._list;
            for (int i = 0; l != null && i < l.Count; i++) r.Add(l[i]?.GetIl2CppType().Name ?? "-");
            return string.Join(",", r);
        }

        private static string TagNames(Il2CppReferenceArray<TypeReference> tags)
        {
            var r = new List<string>();
            for (int i = 0; tags != null && i < tags.Length; i++) r.Add(tags[i]?.type?.Name ?? "?" + tags[i]?.classRef);
            return string.Join("+", r);
        }

        // ---- ownership (D16) ----------------------------------------------------------------------------------

        /// <summary>Before the first write to a research copy: its simulation data, effect wrapper/list/effects, every CreateStats
        /// component and the Regimental Standard's unit list, and its condition wrapper/list/conditions are its own; no object is
        /// listed twice.</summary>
        private static void CheckOwnResearch(ResearchData r, string src)
        {
            var v = Get<ResearchData>(src);
            string who = r.Identifier + " vs " + src;
            var seen = new HashSet<IntPtr>();
            void Once(Il2CppObjectBase o, string what) { if (o != null) Check(seen.Add(o.Pointer), $"{who}: {what} listed twice"); }
            CheckOwn(who, (r.SimulationData, v.SimulationData, "simulation data"), (r.ResearchEffects, v.ResearchEffects, "effect wrapper"),
                (r.ResearchEffects?._list, v.ResearchEffects?._list, "effect list"), (r.Conditions, v.Conditions, "condition wrapper"),
                (r.Conditions?._list, v.Conditions?._list, "condition list"));
            var fx = r.ResearchEffects?._list;
            var vfx = v.ResearchEffects?._list;
            for (int i = 0; fx != null && i < fx.Count; i++)
            {
                var ve = vfx != null && i < vfx.Count ? vfx[i] : null;
                CheckOwn(who, (fx[i], ve, $"effect {i}"));
                Once(fx[i], $"effect {i}");
                var cs = fx[i]?.TryCast<CreateStatsEntityActionData>();
                var vcs = ve?.TryCast<CreateStatsEntityActionData>();
                if (cs != null)
                {
                    CheckOwn(who, (cs.Components, vcs?.Components, "component wrapper"), (cs.Components?._list, vcs?.Components?._list, "component list"),
                        (cs.SimulationData, vcs?.SimulationData, "effect simulation data"));
                    var l = cs.Components?._list;
                    var vl = vcs?.Components?._list;
                    for (int k = 0; l != null && k < l.Count; k++)
                    {
                        CheckOwn(who, (l[k], vl != null && k < vl.Count ? vl[k] : null, $"component {k}"));
                        Once(l[k], $"component {k}");
                    }
                }
                var reg = fx[i]?.TryCast<RegisterVeterancyStartingLevelData>();
                var vreg = ve?.TryCast<RegisterVeterancyStartingLevelData>();
                if (reg != null) CheckOwn(who, (reg.Units, vreg?.Units, "unit list"), (reg.SimulationData, vreg?.SimulationData, "effect simulation data"));
            }
            var cl = r.Conditions?._list;
            var vcl = v.Conditions?._list;
            for (int i = 0; cl != null && i < cl.Count; i++) CheckOwn(who, (cl[i], vcl != null && i < vcl.Count ? vcl[i] : null, $"condition {i}"));
        }

        /// <summary>The option, its condition wrapper/list and its simulation data are not any of the vanilla building's.</summary>
        private static void CheckOwnOption(ResearchOptionData o, string donorBuilding)
        {
            foreach (var vo in OptionsOf(Get<StructureData>(donorBuilding)))
                CheckOwn(donorBuilding + " option", (o, vo, "option"), (o.Conditions, vo.Conditions, "condition wrapper"),
                    (o.Conditions?._list, vo.Conditions?._list, "condition list"), (o.SimulationData, vo.SimulationData, "option simulation data"));
        }

        // ---- the battery tag (D5) -------------------------------------------------------------------------------

        /// <summary>TypeStructure_Fortification on the Enginseer battery's own finished phase (the vanilla Bombast has no tags): the
        /// phase and its simulation data are pointer-checked first (ValidateBattery checks only the phase).</summary>
        private static void TagBattery(Research26Content c, BatteryContent battery)
        {
            var fin = Phase<FinishedStructurePhaseData>(battery.Battery, 2);
            var vfin = Phase<FinishedStructurePhaseData>(Get<StructureData>("bdg_imp_ordnance_bombast_s1"), 0);
            Check(fin?._simulationData != null && vfin?._simulationData != null, BatteryBuilt + ": no finished phase");
            CheckOwn(BatteryBuilt, (fin, vfin, "finished phase"), (fin._simulationData, vfin._simulationData, "finished simulation data"));
            Check(TagCount<Tag.TypeStructure_Fortification>(fin._simulationData.GameplayTags) == 0, BatteryBuilt + ": already a fortification");
            c.BatteryTagsBefore = fin._simulationData.GameplayTags;
            c.BatteryPhase = fin;
            fin._simulationData.GameplayTags = Tags(TypeRef<Tag.TypeStructure_Fortification>());   // Type_Structure not added [P]
        }

        private static void RestoreBattery(Research26Content c)
        {
            if (c.BatteryPhase == null) return;
            c.BatteryPhase._simulationData.GameplayTags = c.BatteryTagsBefore;
            c.BatteryPhase = null;
        }

        // ---- validation (throws: the group is left out) ----------------------------------------------------------

        /// <summary>Faction 5, the duration, free, the dependency, an allow-listed icon, resolved tags, empty authorings (the M2.2 rule)
        /// and the conditions: none, or one structure gate (gate != null).</summary>
        private static void ValidateResearch26(ResearchData r, string depends, StructureData gate)
        {
            string id = r.Identifier;
            var s = r.SimulationData;
            Check(s.Faction == F.ImperialGuard && s._duration == Secs(id) && (s.Cost?.Length ?? 0) == 0 && s.DependsOnResearch == depends,
                $"{id}: faction {s.Faction}, {s._duration} s, {s.Cost?.Length ?? 0} costs, depends '{s.DependsOnResearch}'");
            Check(M26Icons.Contains(r.Icon ?? ""), $"{id}: icon {r.Icon} not in the allow-list");
            var fx = r.ResearchEffects._list;
            Check(fx.Count == 1, id + ": effects");
            var cs = fx[0]?.TryCast<CreateStatsEntityActionData>();
            if (cs != null)
            {
                Check(cs.SimulationData != null, id + ": CreateStats without SimulationData");
                // GetAbstractSimulationData 01165080 throws on a null list and skips filling a filled one (IgTiers)
                cs.SimulationData._entityAuthorings ??= new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Public.Stats.IStatsEntityAuthoring>();
                Check(cs.SimulationData._entityAuthorings.Count == 0, id + ": CreateStats authorings already filled");
                var l = cs.Components._list;
                for (int k = 0; k < l.Count; k++)
                {
                    var att = l[k]?.TryCast<KCode.ApplyToTagsComponentData>();
                    if (att != null) Check(Resolved(att.HasTags) && Resolved(att.AnyTags) && Resolved(att.NoneTags), id + ": an unresolved tag");
                }
            }
            if (gate == null) CheckConditions(r.Conditions, id);
            else CheckConditions(r.Conditions, id, IsStructureGate(gate));
        }

        // ---- register, drop, publish ------------------------------------------------------------------------

        /// <summary>Per group, before every host: items, then what the simulation made of them; a failing group leaves its hosts
        /// (all still unregistered). False if no group registered.</summary>
        private static bool RegisterResearch26(Research26Content c)
        {
            foreach (var g in c.Groups)
            {
                try
                {
                    foreach (var r in g.Items) Register(r);
                    foreach (var r in g.Items)
                    {
                        CheckResearchSim(r, effects: 1, conditions: CondCount(r.Conditions));   // faction, counts, authorings, ConfigIdentifier, tags
                        ResearchSimulationData s = null;
                        AbstractSimulationData<ResearchSimulationData>.TryGetEntry(r.Identifier, out s);
                        string depends = r.Identifier == ResSupply2 ? ResSupply1 : r.Identifier == ResEntrench2 ? ResEntrench1 : "";
                        Check(s._duration == Secs(r.Identifier) && (s.Cost?.Length ?? 0) == 0 && s.DependsOnResearch == depends,
                            $"{r.Identifier}: sim {s._duration} s, {s.Cost?.Length ?? 0} costs, depends '{s.DependsOnResearch}'");
                    }
                    if (g.Name == "Standard") CheckStandardSim();
                    g.Registered = true;
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogError($"Imperial Guard M2.6 research: the {g.Name} group could not be registered; its hosts do not offer it: " + e);
                    DropGroup(c, g);
                }
            }
            return c.Groups.Exists(g => g.Registered);
        }

        private static void CheckStandardSim()
        {
            ResearchSimulationData s = null;
            Check(AbstractSimulationData<ResearchSimulationData>.TryGetEntry(ResStandard, out s) && s?.ResearchEffects != null && s.ResearchEffects.Length == 1,
                ResStandard + ": sim effects");
            var v = s.ResearchEffects[0]?.TryCast<KingArt.BattleLib.Public.Data.Actions.RegisterVeterancyStartingLevelSimulationData>();
            var got = v == null ? new List<string>() : ListOf(v.UnitIdentifiers);
            got.Sort(StringComparer.Ordinal);
            var want = new List<string>(StandardUnits);
            want.Sort(StringComparer.Ordinal);
            Check(v != null && v.StartingLevel == 1 && string.Join(",", got) == string.Join(",", want),   // as a set: the order is [I]
                $"{ResStandard}: sim units [{(v == null ? "-" : string.Join(", ", ListOf(v.UnitIdentifiers)))}], level {v?.StartingLevel} (expected [{string.Join(", ", StandardUnits)}], 1)");
        }

        private static void UndoAdds(ResGroup g)
        {
            foreach (var (h, o) in g.Added) RemoveAll(h.UnitySystemData, i => i != null && i.Pointer == o.Pointer);
            foreach (var (h, o) in g.Added)
                Check(Find<ResearchOptionData>(h.UnitySystemData, x => x.Pointer == o.Pointer) == null, $"{h.Identifier} still offers {o.Research?.Identifier}");
            g.Added.Clear();
        }

        /// <summary>After a failed group registration: its options leave the (unregistered) hosts; Entrenchment also gives the
        /// battery its tags back (the battery registers after the tiers, so this is always in time). Registered leftovers are
        /// inert: research with no whitelist entry is Hidden in every slot [V 0369AEC0]. Throws if not clean.</summary>
        private static void DropGroup(Research26Content c, ResGroup g)
        {
            UndoAdds(g);
            if (g.Name == "Entrench") RestoreBattery(c);
        }

        private static void PublishResearch26(Research26Content c)
        {
            foreach (var g in c.Groups)
            {
                if (!g.Registered) continue;
                foreach (var r in g.Items) { Research.Add(r.Identifier); Research26Count++; }   // Visible at StartLocal (MakeResearchVisible)
                switch (g.Name)
                {
                    case "Chassis": ChassisReady = true; break;
                    case "Ablative": AblativeReady = true; break;
                    case "Supply": SupplyReady = true; break;
                    case "Observers": ObserversReady = true; break;
                    case "Entrench": EntrenchReady = true; break;
                    case "Standard": StandardReady = true; break;
                }
            }
            EntrenchBattery = EntrenchReady && c.BatteryPhase != null;
            _research26 = c;
        }

        // ---- the vanilla print ----------------------------------------------------------------------------------

        /// <summary>The donors (and the M2.2 Flak/Drill donors, the M2.2 print gap of 1-research §1.2), the donor buildings' research
        /// options and the vanilla Bombast's finished tags; compared before and after the part (a change throws
        /// VanillaChangedException). Never throws for a missing donor (it prints "-").</summary>
        private static string VanillaResearchPrint()
        {
            var sb = new StringBuilder();
            foreach (var id in new[] { "res_spm_walker_toughness_1", "res_spm_tank_invulsave_1", "res_spm_power_income_1", "res_spm_conquerspeed_1",
                                       "res_spm_veterancy_common_1", "res_spm_startingunits_armor_1", "res_spm_productionspeed_prod1" })
            {
                ResearchData r = null;
                if (!AbstractScriptableData<ResearchData>.TryGetData(id, out r) || r == null) { sb.Append(id).Append(":-\n"); continue; }
                var s = r.SimulationData;
                sb.Append(id).Append(':').Append(s?._duration).Append('/').Append(s?.Cost?.Length ?? -1).Append('/').Append(CondCount(r.Conditions))
                  .Append('/').Append(s?.DependsOnResearch).Append('/').Append(r.Icon);
                var fx = r.ResearchEffects?._list;
                for (int i = 0; fx != null && i < fx.Count; i++) sb.Append(" | ").Append(EffectPrint(fx[i]));
                sb.Append('\n');
            }
            foreach (var b in new[] { "bdg_spm_production1_s1", "bdg_spm_production2_s1", "bdg_spm_production3_s1", "bdg_spm_researchcenter_s1" })
            {
                sb.Append(b).Append(':');
                var host = TryGet<StructureData>(b);
                if (host == null) { sb.Append("-\n"); continue; }
                foreach (var o in OptionsOf(host)) sb.Append(o.Research?._identifier).Append('/').Append(CondCount(o.Conditions)).Append(',');
                sb.Append('\n');
            }
            var vfin = Phase<FinishedStructurePhaseData>(TryGet<StructureData>("bdg_imp_ordnance_bombast_s1"), 0);
            sb.Append("bombast finished tags:").Append(vfin?._simulationData?.GameplayTags?.Length ?? -1);
            return sb.ToString();
        }

        private static string EffectPrint(KingArt.Data.AbstractActionConfigData e)
        {
            var cs = e?.TryCast<CreateStatsEntityActionData>();
            if (cs != null)
            {
                var sb = new StringBuilder();
                var l = cs.Components?._list;
                for (int k = 0; l != null && k < l.Count; k++)
                {
                    var c = l[k];
                    sb.Append(c?.GetIl2CppType().Name);
                    var att = c?.TryCast<KCode.ApplyToTagsComponentData>();
                    if (att != null) sb.Append($"[{TagNames(att.HasTags)}/{TagNames(att.AnyTags)}/{TagNames(att.NoneTags)}]");
                    var mod = c?.TryCast<KCode.BuffModifierComponentData>();
                    if (mod != null) sb.Append($"[{mod._absoluteModifier}/{mod._relativeModifier}/{mod._multiplicativeModifier}]");
                    var inc = c?.TryCast<KCode.IncomeBuffComponentData>();
                    if (inc != null) sb.Append($"[{(int)inc.ResourceType}/{inc.AbsoluteModifier}/{inc.RelativeModifier}/{inc.MultiplicativeModifier}]");
                    sb.Append(',');
                }
                return sb.ToString();
            }
            var reg = e?.TryCast<RegisterVeterancyStartingLevelData>();
            if (reg != null) return $"veterancy units {reg.Units?.Count ?? -1}, level {reg.SimulationData?.StartingLevel}";
            return e?.GetIl2CppType().Name ?? "-";
        }
    }
}
