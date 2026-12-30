using System;
using System.Collections.Generic;
using KingArt.BattleLib.Data;
using KingArt.Data;
using KCode = KingArt.Code.Data;
using SimCond = KingArt.BattleLib.Data.Conditions;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.6, shared parts (final recipe §11.4, §13): the sprite allow-list, the non-fatal self-test after every Register
    /// and the content-line summary.
    /// </summary>
    internal static partial class IgContent
    {
        /// <summary>Every M2.6 icon and card [V m26/4-ui/atlas_keys_7087.txt; the index names UnitCardSpriteAtlas "UnitCards$$"].
        /// Refused: Icon_Placeholder_Research_* and the areabuff donor's Icon_abi_imp_commander_battlecry on any M2.6 upgrade.</summary>
        internal static readonly HashSet<string> M26Icons = new HashSet<string>
        {
            "UpgradeIconsAtlas$$Icon_res_spm_walker_toughness_1", "UpgradeIconsAtlas$$Icon_res_spm_tank_invulsave_1", "UpgradeIconsAtlas$$Icon_res_adm_tank_damage",
            "UpgradeIconsAtlas$$Icon_upg_spm_powergenerator1", "UpgradeIconsAtlas$$Icon_upg_spm_powergenerator2", "UpgradeIconsAtlas$$Icon_res_spm_conquerspeed_1",
            "UpgradeIconsAtlas$$Icon_res_adm_fortification_price_reduction", "UpgradeIconsAtlas$$Icon_res_ork_buildings_toughness_1",
            "UpgradeIconsAtlas$$Icon_res_spm_veterancy_common_1",
            "UpgradeIconsAtlas$$Icon_abi_spm_phoboscptuniq_snipershot", "UpgradeIconsAtlas$$Icon_abi_spm_termcptuniq_battlecry",
            "UpgradeIconsAtlas$$Icon_upg_spm_dreadnoughtrdm_onsgatling", "UpgradeIconsAtlas$$Icon_abi_imp_rogaldorntank_cannon_attack",
            "UpgradeIconsAtlas$$Icon_abi_spm_chflibruniq_rapid", "UpgradeIconsAtlas$$Icon_abi_spm_chflibruniq_attach_buff_defensive",
            "UpgradeIconsAtlas$$Icon_abi_spm_chaplainuniq_charge", "UpgradeIconsAtlas$$Icon_abi_spm_general_grenade_throw",
            "UpgradeIconsAtlas$$Icons_abi_adm_tchnoarchuniq_scout",
            "IngameHUDAtlas$$Generic_Icon_Sniper", "IngameHUDAtlas$$Generic_Icon_HeavyRanged",
            "UnitCardSpriteAtlas$$Icon_UnitCard_IMP_Guardsman", "UnitCardSpriteAtlas$$Square_UnitCard_IMP_Guardsman",
            "UnitCardSpriteAtlas$$Icon_UnitCard_IMP_rogaldorntank", "UnitCardSpriteAtlas$$Square_UnitCard_IMP_Rogaldorntank",
            "UnitCardSpriteAtlas$$Icon_Campaign_ImperialGuard",
        };

        /// <summary>The M2.6 part of the content line: flags and consts only, never throws.</summary>
        private static string SafeM26Summary()
        {
            try
            {
                return $"; M2.6: research [{Research26Count}/8], Sharpshooters {(SharpshootersReady ? "in" : "none")}" +
                       $", Tank Commander {(TankCommanderReady ? (TankCommanderIsHero ? "in (hero)" : "in (limit 1)") : "none")}" +
                       $", Castigator {(CastigatorReady ? "in" : "none")}, orders {(OrdersReady ? "in" : "none")}, Krak {(KrakReady ? "in" : "none")}" +
                       $", Auspex {(AuspexReady ? (AuspexReveal ? "in (reveal)" : "in (vision only)") : "none")}" +
                       $", Entrenchment battery {(EntrenchBattery ? "yes" : "no")}";
            }
            catch { return "; M2.6: ?"; }
        }

        /// <summary>Everything is registered by now: each check adds its problems, nothing is dropped (final recipe §13).</summary>
        private static void SelfTestM26(List<string> problems)
        {
            void Part(string name, Action a)
            {
                try { a(); }
                catch (Exception e) { problems.Add($"M2.6 {name}: {e.Message}"); }
            }
            Part("research", () => SelfTestResearch26(problems));
            if (SharpshootersReady) Part("Sharpshooters", () =>
            {
                var p = _squads.Find(x => x.Id == Sharpshooters);
                CheckSharpshooterSim(p);
                if (PadReady && !PadEntererIds.Contains(Sharpshooters)) problems.Add(Sharpshooters + " cannot enter the landing pad");
            });
            if (TankCommanderReady) Part("Tank Commander", () =>
            {
                CheckTankSim(_tank);
                var o = _tank.Option.SimulationData;
                bool hero = false, limit = false;
                for (int i = 0; o?.Conditions != null && i < o.Conditions.Length; i++)
                {
                    hero |= o.Conditions[i]?.TryCast<SimCond.IsHeroUnspawnedSimulationData>()?.UnitIdentifier == TankCommander;
                    limit |= o.Conditions[i]?.TryCast<SimCond.HasUnitAmountConditionSimulationData>()?.Amount == 1;
                }
                if (o?.UnitIdentifier != TankCommander || (TankCommanderIsHero ? !hero : !limit))
                    problems.Add($"{TankCommander} option: unit {o?.UnitIdentifier}, {o?.Conditions?.Length} conditions, hero gate {hero}, limit {limit}");
                // [I] call shape: the sim HeroData by owner
                HeroSimulationData h = null;
                bool has = KingArt.BattleLib.Data.AbstractSystemData<HeroSimulationData>.TryGetFirstEntry(TankCommander, out h) && h != null;
                if (!has || h.ReviveTime != 5f) problems.Add($"{TankCommander}: sim HeroData {has}, revive time {h?.ReviveTime} (expected 5) [I]");
            });
            if (CastigatorReady) Part("Castigator", () =>
            {
                CheckCastigatorSim();
                var slots = Find<UpgradeSlotsData>(Get<UnitData>(RogalDorn).UnitySystemData)?.SimulationData?.UpgradeSlots;
                string layout = SimSlots(Get<UnitData>(RogalDorn));
                var w = slots != null && slots.Length == 2 ? slots[1] : null;
                var opts = new List<string>();
                for (int i = 0; w?.AvailableUpgradeOptions != null && i < w.AvailableUpgradeOptions.Count; i++) opts.Add(w.AvailableUpgradeOptions[i]?.UpgradeDataIdentifier);
                if (layout != $"ability: {CannonShotUpgrade}; weapon: {UpgOppressor}" || w.SlotType != UpgradeSlotType.Loadout || !w.IgnoreUpgradeActions
                    || string.Join(",", opts) != $"{UpgOppressor},{UpgCastigator}")
                    problems.Add($"{RogalDorn} sim slots: {layout}, {w?.SlotType}, ignore actions {w?.IgnoreUpgradeActions}, options [{string.Join(", ", opts)}]");
                int vanilla = HeroSlots(Get<UnitData>(DornSource)).Count;
                if (vanilla != 1) problems.Add($"{DornSource}: {vanilla} slots (vanilla 1)");
            });
            if (OrdersReady || AuspexReady) Part("Command Squad slots", () =>
            {
                if (OrdersReady) foreach (var o in _orders.Orders) CheckOrderSim(o);
                var want = new List<string>();
                if (OrdersReady) foreach (var k in OrderKeys) want.Add("ability: " + OrderUpgrade(k));
                if (AuspexReady) want.Add("ability: " + UpgAuspex);
                string layout = SimSlots(Get<UnitData>(CommandSquad));
                if (layout != string.Join("; ", want)) problems.Add($"{CommandSquad} sim slots: {layout} (expected {string.Join("; ", want)})");
            });
            if (KrakReady) Part("Krak", () =>
            {
                string layout = SimSlots(Get<UnitData>(Kasrkin));
                if (!layout.EndsWith("ability: " + UpgKrak)) problems.Add($"{Kasrkin} sim slots: {layout} (expected the Krak slot last)");
                CheckAssignSim(UpgKrak, AbiKrak);
            });
            if (AuspexReady) Part("Auspex", () => CheckAssignSim(UpgAuspex, AbiAuspex));
            // capacity [P 4-ui §2]: slots minus AttachBuff and grid elements, at most 5 cells
            Part("capacity", () =>
            {
                foreach (var id in new[] { Sharpshooters, TankCommander, RogalDorn, CommandSquad, Kasrkin, Commander })
                {
                    UnitData u = null;
                    if (!AbstractScriptableData<UnitData>.TryGetData(id, out u) || u == null) continue;
                    int cells = 0;
                    foreach (var item in Items(u.UnitySystemData))
                    {
                        var l = item?.TryCast<UpgradeSlotsData>()?.UpgradeSlots?._list;
                        for (int i = 0; l != null && i < l.Count; i++) if (l[i] != null && l[i].SlotType != UpgradeSlotType.AttachBuff) cells++;
                    }
                    int grid = Find<UIEntityData>(u.UnitySystemData)?.GridElementsNew?._list?.Count ?? 0;
                    if (cells > 5 || grid > 5) problems.Add($"{id}: {cells} slot cells, {grid} grid elements (at most 5 each)");
                }
            });
            // icons and cards in the allow-list
            Part("icons", () =>
            {
                var icons = new List<(string Id, string Icon)>();
                foreach (var id in Research) if (Research26Seconds.ContainsKey(id)) icons.Add((id, Get<ResearchData>(id).Icon));
                if (TiersReady) icons.Add((ResArmoured, Get<ResearchData>(ResArmoured).Icon));
                foreach (var id in new[] { UpgAimedShot, UpgTankOrder, UpgOppressor, UpgCastigator, UpgKrak, UpgAuspex, OrderUpgrade("frfsrf"), OrderUpgrade("takecover"), OrderUpgrade("forward") })
                {
                    UpgradeData u = null;
                    if (Upgrades.Contains(id) && AbstractScriptableData<UpgradeData>.TryGetData(id, out u) && u != null) icons.Add((id, u.Icon));
                }
                foreach (var id in new[] { AbiAimedShot, AbiTankOrder, AbiKrak, AbiAuspex, OrderAbility("frfsrf"), OrderAbility("takecover"), OrderAbility("forward") })
                {
                    AbstractAbilityData a = null;
                    if (AbstractScriptableData<AbstractAbilityData>.TryGetData(id, out a) && a != null && Registered26(id)) icons.Add((id, a.Icon));
                }
                foreach (var id in new[] { Sharpshooters, TankCommander, Beacon })
                {
                    UnitData u = null;
                    if (!Buildable.Contains(id) || !AbstractScriptableData<UnitData>.TryGetData(id, out u) || u == null) continue;
                    var ui = Find<UIEntityData>(u.UnitySystemData);
                    icons.Add((id + " card", ui?.CardIdentifier));
                    icons.Add((id + " square card", ui?.CardSquareIdentifier));
                    if (id != Beacon) icons.Add((id + " main icon", ui?.MainIcon));
                }
                foreach (var (id, icon) in icons) if (!M26Icons.Contains(icon ?? "")) problems.Add($"{id}: icon {icon} not in the M2.6 allow-list");
            });
            // texts (§13.8): every §11.2 key, built from the content ids (not from IgText's own list), has a text in the table the
            // match start adds (m26 R0 checks that they localize)
            Part("texts", () =>
            {
                foreach (var k in M26TextKeys()) if (string.IsNullOrEmpty(IgText.Text(k))) problems.Add("no text for " + k);
            });
        }

        /// <summary>The §11.2 text keys the M2.6 objects read, from their ids and the getters' suffixes (research and upgrades:
        /// id + _name/_description; abilities: tooltip_ + id + _title/_content; units: id + _name/_description/_role), plus the
        /// three descriptions M2.6 rewrites. Independent of IgText.M26Entries, so a dropped or misspelt entry shows.</summary>
        internal static List<string> M26TextKeys()
        {
            var k = new List<string>();
            foreach (var id in new[] { ResChassis, ResAblative, ResSupply1, ResSupply2, ResObservers, ResEntrench1, ResEntrench2, ResStandard,
                                       UpgAimedShot, UpgTankOrder, UpgOppressor, UpgCastigator, UpgKrak, UpgAuspex })
            { k.Add(id + "_name"); k.Add(id + "_description"); }
            foreach (var key in OrderKeys) { k.Add(OrderUpgrade(key) + "_name"); k.Add(OrderUpgrade(key) + "_description"); }
            var abilities = new List<string> { AbiAimedShot, AbiTankOrder, AbiKrak, AbiAuspex };
            foreach (var key in OrderKeys) abilities.Add(OrderAbility(key));
            foreach (var id in abilities) { k.Add("tooltip_" + id + "_title"); k.Add("tooltip_" + id + "_content"); }
            foreach (var id in new[] { Sharpshooters, TankCommander, Beacon }) { k.Add(id + "_name"); k.Add(id + "_description"); k.Add(id + "_role"); }
            k.Add(ResArmoured + "_description");
            k.Add(MechCommand + "_description");
            k.Add(ArmCommand + "_description");
            return k;
        }

        /// <summary>An M2.6 ability whose part published (its upgrade is on the Guard's list).</summary>
        private static bool Registered26(string ability) =>
            ability == AbiAimedShot ? SharpshootersReady : ability == AbiTankOrder ? TankCommanderReady : ability == AbiKrak ? KrakReady
            : ability == AbiAuspex ? AuspexReady : OrdersReady;

        /// <summary>The hosts' registered research order, at most 5 each, the whitelist, the sim again, the [I] Supply Lines authoring
        /// and the M2.2 gap (the Flak/Drill components are their own).</summary>
        private static void SelfTestResearch26(List<string> problems)
        {
            var ready = new HashSet<string>(Research);
            foreach (var (host, ids) in ResearchPanels)
            {
                StructureData s = null;
                if (!AbstractScriptableData<StructureData>.TryGetData(host, out s) || s == null) continue;
                var want = new List<string>();
                foreach (var id in ids)
                    if (id == ResFlak || id == ResDrill ? BarracksHostsResearch && ready.Contains(id) : ready.Contains(id)) want.Add(id);
                var got = new List<string>();
                foreach (var o in OptionsOf(s)) got.Add(o.SimulationData?.ResearchDataIdentifier);
                if (string.Join(",", got) != string.Join(",", want)) problems.Add($"{host} research [{string.Join(", ", got)}] (expected [{string.Join(", ", want)}])");
                if (got.Count > 5) problems.Add($"{host}: {got.Count} research options (at most 5 have a hotkey)");
            }
            if (_research26 == null) return;
            foreach (var g in _research26.Groups)
            {
                if (!g.Registered) continue;
                foreach (var r in g.Items)
                {
                    if (!Research.Contains(r.Identifier)) problems.Add(r.Identifier + " missing from the Guard's research list");
                    try { CheckResearchSim(r, effects: 1, conditions: CondCount(r.Conditions)); }
                    catch (Exception e) { problems.Add(e.Message); }
                }
            }
            if (SupplyReady)
            {
                ResearchSimulationData s = null;
                AbstractSimulationData<ResearchSimulationData>.TryGetEntry(ResSupply1, out s);
                var cs = s?.ResearchEffects?.Length > 0 ? s.ResearchEffects[0]?.TryCast<KingArt.BattleLib.Public.Data.Actions.CreateStatsEntityActionSimulationData>() : null;
                float rel = -1f;
                for (int i = 0; cs?._entityAuthorings != null && i < cs._entityAuthorings.Count; i++)
                {
                    var inc = cs._entityAuthorings[i]?.TryCast<KCode.IncomeBuffComponentData>();
                    if (inc != null) rel = inc.RelativeModifier;
                }
                if (!Near(rel, SupplyRel)) problems.Add($"{ResSupply1}: sim income relative {rel} (expected {SupplyRel}) [I]");
            }
            // the M2.2 gap (1-research §1.2): the M2.2 clones' components are not their donors'
            foreach (var (id, src) in new[] { (ResFlak, "res_spm_startingunits_armor_1"), (ResDrill, "res_spm_productionspeed_prod1") })
            {
                ResearchData r = null, v = null;
                if (!AbstractScriptableData<ResearchData>.TryGetData(id, out r) || r == null || !AbstractScriptableData<ResearchData>.TryGetData(src, out v) || v == null) continue;
                var mine = new HashSet<IntPtr>();
                foreach (var c in AllComponents(r)) mine.Add(c);
                foreach (var c in AllComponents(v)) if (mine.Contains(c)) { problems.Add($"{id}: a component is shared with {src}"); break; }
            }
        }

        private static List<IntPtr> AllComponents(ResearchData r)
        {
            var l = new List<IntPtr>();
            var fx = r.ResearchEffects?._list;
            for (int i = 0; fx != null && i < fx.Count; i++)
            {
                var comps = fx[i]?.TryCast<CreateStatsEntityActionData>()?.Components?._list;
                for (int k = 0; comps != null && k < comps.Count; k++) if (comps[k] != null) l.Add(comps[k].Pointer);
                if (fx[i] != null) l.Add(fx[i].Pointer);
            }
            return l;
        }
    }
}
