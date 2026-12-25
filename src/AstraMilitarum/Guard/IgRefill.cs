using System;
using System.Collections.Generic;
using Assets.Code.Data.EntityOrders;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Data.EntityOrders;
using KingArt.Data;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M4 (build 7153): how the Guard's infantry refills its ranks. The game brings back one man every 9 s, whoever he is
    /// (AidAbilityData.SpawnInterval). A Guardsman has 45 health, an Ork boy 120 to 140, an Intercessor 280, so a Guard squad regained 5 health a
    /// second where theirs regain 15 to 31, and twenty men took three minutes. The Guard's squads now have a copy of the ability of their own: a man
    /// every 3 s, at half his price as with the Orks and the AdMech (abi_ork_ and abi_adm_general_unit_reinforcement; the common one takes 80 %).
    /// A unit has the abilities its command grid names (UIEntityData.GridElementsNew -> UIEntitySimulationData.CommandGridElements), so the copy
    /// goes into that order of each squad. The tag, the AI hint, icon and texts stay the vanilla ability's: the HUD, automatic reinforcement and
    /// the skirmish AI find it as before. The population the squads take is here, too.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string AbiRefill = "abi_imp_general_unit_reinforcement_skm";
        private const string RefillSource = "abi_com_general_unit_reinforcement";
        internal const float RefillSeconds = 3f, RefillCost = 0.5f;   // [P] vanilla 9 and 0.8
        /// <summary>The squads that have it, for the self-test and the content line.</summary>
        private static readonly List<string> RefillUnits = new List<string>();
        internal static bool RefillReady => RefillUnits.Count > 0;

        /// <summary>The order in a unit's command grid that runs the common reinforcement; throws unless there is exactly one.</summary>
        private static ExecuteAbilityOrder RefillOrder(UnitData u, string ability)
        {
            ExecuteAbilityOrder found = null;
            var grid = Find<UIEntityData>(u.UnitySystemData)?.GridElementsNew?._list;
            for (int i = 0; grid != null && i < grid.Count; i++)
            {
                var orders = grid[i]?.Orders?._list;
                for (int k = 0; orders != null && k < orders.Count; k++)
                {
                    var o = orders[k]?.TryCast<ExecuteAbilityOrder>();
                    if (o?.Ability?._identifier != ability) continue;
                    Check(found == null, $"{u.Identifier}: two orders run {ability}");
                    found = o;
                }
            }
            return found ?? throw new InvalidOperationException($"{u.Identifier}: no order runs {ability}");
        }

        private sealed class RefillContent
        {
            internal AbstractAbilityData Ability, Vanilla;
            internal readonly List<(UnitData Unit, ExecuteAbilityOrder Order)> Squads = new List<(UnitData, ExecuteAbilityOrder)>();
        }

        /// <summary>While every clone is unregistered. A squad that fails keeps the common reinforcement; never throws, null: they all do.</summary>
        private static RefillContent PrepareRefill(params UnitData[] clones)
        {
            RefillUnits.Clear();
            try
            {
                var c = new RefillContent { Vanilla = Get<AbstractAbilityData>(RefillSource) };
                var v = c.Vanilla.Cast<AidAbilityData>();
                var a = Copy<AbstractAbilityData>(RefillSource, AbiRefill).Cast<AidAbilityData>();
                CheckOwn(AbiRefill, (a.SimulationData, v.SimulationData, "simulation data"));
                a.SpawnInterval = RefillSeconds;
                a.SimulationData.CostPercent = RefillCost;
                a.ToolTipLocaKeyNameOverride = a.ToolTipLocaKeyDescriptionOverride = RefillSource;   // the vanilla texts, as the AdMech's copy has it
                c.Ability = a.Cast<AbstractAbilityData>();
                foreach (var u in clones)
                {
                    if (u == null) continue;
                    try
                    {
                        string src = Array.Find(PadEnterers, x => x.Id == u.Identifier).Source ?? throw new InvalidOperationException("no source known");
                        ExecuteAbilityOrder mine = RefillOrder(u, RefillSource), theirs = RefillOrder(Get<UnitData>(src), RefillSource);
                        CheckOwn(u.Identifier, (mine, theirs, "reinforcement order"));
                        c.Squads.Add((u, mine));
                    }
                    catch (Exception e) { Plugin.Logger.LogError($"{u.Identifier} keeps the common reinforcement (M4): {e.Message}"); }
                }
                Check(c.Squads.Count > 0, "no squad to give it to");
                foreach (var (_, order) in c.Squads) order.Ability = c.Ability;
                return c;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Imperial Guard reinforcement (M4) could not be prepared; the squads keep the common one: " + e);
                return null;
            }
        }

        /// <summary>Before the first squad that names it. A failure gives them all the common one back.</summary>
        private static void RegisterRefill(RefillContent c)
        {
            if (c == null) return;
            try
            {
                Register(c.Ability);
                var sim = AbilitySim<AidAbilitySimulationData>(AbiRefill);
                float common = c.Vanilla.Cast<AidAbilityData>().SpawnInterval;
                Check(sim != null && sim.SpawnInterval == RefillSeconds && sim.CostPercent == RefillCost && common != RefillSeconds,
                    $"{AbiRefill}: a man every {sim?.SpawnInterval} s at {sim?.CostPercent}; the common one {common} s");
                foreach (var (unit, _) in c.Squads) RefillUnits.Add(unit.Identifier);
                Plugin.Logger.LogInfo($"Imperial Guard reinforcement (M4): a man every {RefillSeconds:0.#} s at {RefillCost:P0} of his price for [{string.Join(", ", RefillUnits)}]");
            }
            catch (Exception e)
            {
                foreach (var (_, order) in c.Squads) order.Ability = c.Vanilla;
                RefillUnits.Clear();
                Plugin.Logger.LogError("Imperial Guard reinforcement (M4) could not be registered; the squads keep the common one: " + e);
            }
        }

        /// <summary>Population of the Guard's infantry [P]. In a skirmish every other faction's squad takes 5 of the 200 (their data override the campaign's
        /// 1 or 2); the Guard's have no such override and kept 2, so a long match allowed a hundred squads of twenty men, without upkeep.</summary>
        private static readonly (string Id, int Amount)[] SquadPopulation = { (CadiansSkm, 4), (ShockSkm, 2), (SpecialWeapons, 3), (Kasrkin, 4), (CommandSquad, 3) };

        /// <summary>While every clone is unregistered. A squad that fails keeps the vanilla 2; never throws.</summary>
        private static void SetPopulation(params UnitData[] clones)
        {
            foreach (var u in clones)
            {
                if (u == null) continue;
                try
                {
                    int amount = Array.Find(SquadPopulation, x => x.Id == u.Identifier).Amount;
                    string src = Array.Find(PadEnterers, x => x.Id == u.Identifier).Source;
                    Check(amount > 0 && src != null, "not in the list");
                    PopulationCostOptionData pop = Find<PopulationCostOptionData>(u.UnitySystemData), theirs = Find<PopulationCostOptionData>(Get<UnitData>(src).UnitySystemData);
                    Check(pop?.SimulationData != null, "no population cost");
                    CheckOwn(u.Identifier, (pop, theirs, "population cost"), (pop.SimulationData, theirs?.SimulationData, "population simulation data"));
                    pop.SimulationData._amount = amount;
                }
                catch (Exception e) { Plugin.Logger.LogError($"{u.Identifier} keeps the vanilla population cost (M4): {e.Message}"); }
            }
        }

        /// <summary>The registered squads name the ability in the simulation, too (part of SelfTest).</summary>
        private static void SelfTestRefill(List<string> problems)
        {
            foreach (var (id, amount) in SquadPopulation)
            {
                UnitData u = null;
                if (!AbstractScriptableData<UnitData>.TryGetData(id, out u) || u == null) continue;   // that squad is out
                int has = Find<PopulationCostOptionData>(u.UnitySystemData)?.SimulationData?._amount ?? -1;
                if (has != amount) problems.Add($"{id}: population {has}, expected {amount}");
            }
            foreach (string id in RefillUnits)
            {
                UnitSimulationData u = null;
                if (!AbstractSimulationData<UnitSimulationData>.TryGetEntry(id, out u) || u == null) continue;   // dropped afterwards; its own part has said so
                int mine = 0, common = 0;
                var ui = Find<UIEntityData>(Get<UnitData>(id).UnitySystemData)?.SimulationData;
                for (int i = 0; ui?.CommandGridElements != null && i < ui.CommandGridElements.Count; i++)
                {
                    var orders = ui.CommandGridElements[i]?.Orders;
                    for (int k = 0; orders != null && k < orders.Count; k++)
                    {
                        string ability = orders[k]?.TryCast<ExecuteAbilityOrderSimulationData>()?.SimulationAbilityData?.Identifier;
                        if (ability == AbiRefill) mine++;
                        else if (ability == RefillSource) common++;
                    }
                }
                if (mine != 1 || common != 0) problems.Add($"{id}: {mine} orders run {AbiRefill}, {common} the common reinforcement");
            }
        }
    }
}
