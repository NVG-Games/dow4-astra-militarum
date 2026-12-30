using System;
using System.Collections.Generic;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.AI.Skirmish.Purchase;
using KingArt.BattleLib.Resources;
using KingArt.Data;
using F = KingArt.BattleLib.Config.Faction;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M4: the Guard's computer player does not wait for power with its pockets full (build 7153). A computer player chooses its next unit
    /// and then waits until it can pay for it, whatever else it could buy (CombatUnitAgent.Plan 03660A20 keeps _nextUnit). Once raiders have broken the
    /// generators, the 70 power of a Leman Russ take minutes: against the Orks the Guard held 1400 to 3000 requisition for a quarter of an hour, with
    /// twelve squads in the field, and lost. So a unit whose power is far away leaves the list the agent considers (GetFilteredWhitelist 03660E50) while
    /// there is requisition for it and for another squad. PurchaseLord then gives up the shopping list it was on and starts one it can pay; the
    /// power adds up meanwhile. Both hooks run on the simulation thread and read nothing but its state, so every client and a replay does the same.
    /// </summary>
    internal static class IgAiPurchase
    {
        /// <summary>[P] Requisition beyond the unit's own price, and the seconds of power income that are worth waiting for.</summary>
        private const float Spare = 200f, Patience = 20f;

        private static Dictionary<string, (float Req, float Pow, float Seconds)> _prices;
        private static int _errors;

        private struct Purse
        {
            internal float Req, Pow, Income;
            /// <summary>What must be left after a purchase: 0 on Hard and above, up to several thousand below.</summary>
            internal float KeepReq, KeepPow;
        }

        [HarmonyPatch(typeof(CombatUnitAgent), nameof(CombatUnitAgent.Plan))]
        [HarmonyPrefix]
        private static void GiveUpWaiting(CombatUnitAgent __instance)
        {
            try
            {
                if (__instance._nextUnitDirty || !Rich(__instance, out var purse)) return;
                string next = __instance._nextUnit;
                if (next != null && Starved(next, purse)) __instance._nextUnitDirty = true;   // the same plan step chooses again
            }
            catch (Exception e) { Fail(e); }
        }

        [HarmonyPatch(typeof(CombatUnitAgent), nameof(CombatUnitAgent.GetFilteredWhitelist))]
        [HarmonyPostfix]
        private static void HideStarved(CombatUnitAgent __instance)
        {
            try
            {
                if (!Rich(__instance, out var purse)) return;
                var list = __instance._tempUnitWhitelist;   // what the method returns; filled anew by every call
                for (int i = (list?.Count ?? 0) - 1; i >= 0; i--)
                    if (Starved(list[i], purse)) list.RemoveAt(i);
            }
            catch (Exception e) { Fail(e); }
        }

        /// <summary>A Guard slot with money for more than one squad; the cheap question first, it is asked in every plan step of every computer player.</summary>
        private static bool Rich(CombatUnitAgent agent, out Purse purse)
        {
            purse = default;
            var board = agent._purchaseLord._blackboard;   // the agent's own field sits in a generic base class
            var slot = board.BattleSlotId;
            var resources = Battle.ResourceSystem;
            purse.Req = resources.GetResource(slot, ResourceType.Requisition);
            if (purse.Req < Spare || Battle.BattleParticipantSystem.GetFaction(slot) != F.ImperialGuard) return false;   // the blackboard says Ork (IgAiHook)
            purse.Pow = resources.GetResource(slot, ResourceType.Power);
            purse.Income = resources.GetLastNetIncomePerSecond(slot, ResourceType.Power);
            var keep = board.BlockedResourcesAmount;
            for (int i = 0; keep != null && i < keep.Count; i++)
            {
                var k = keep[i];
                if (k.TypeOfResource == ResourceType.Requisition) purse.KeepReq += k.Amount;
                else if (k.TypeOfResource == ResourceType.Power) purse.KeepPow += k.Amount;
            }
            return true;
        }

        /// <summary>The game adds the reserve to every cost that is not zero (PurchaseScheduler.ApplyBlockedResources 03677950).</summary>
        private static bool Starved(string unit, in Purse purse)
        {
            _prices ??= Prices();
            if (!_prices.TryGetValue(unit, out var p) || p.Pow <= 0f) return false;
            return p.Pow + purse.KeepPow - purse.Pow > Patience * Math.Max(0f, purse.Income) && purse.Req >= p.Req + purse.KeepReq + Spare;
        }

        private static void Fail(Exception e)
        {
            if (++_errors <= 3) Plugin.Logger.LogError("Imperial Guard computer player: purchase: " + e);
        }

        /// <summary>What a unit costs where it is built; the cheapest offer. Asked in a battle, so the game's skirmish overrides count.</summary>
        internal static Dictionary<string, (float Req, float Pow, float Seconds)> Prices()
        {
            var r = new Dictionary<string, (float, float, float)>(StringComparer.Ordinal);
            foreach (var pair in AbstractScriptableData<StructureData>.DataByName)
            {
                var list = pair.Value?.UnitySystemData?._list;
                for (int i = 0; list != null && i < list.Count; i++)
                {
                    var o = list[i]?.TryCast<UnitBuildOptionData>();
                    string id = o?.Unit?.Identifier;
                    var cost = o?.SimulationData?.BuildCost;
                    if (id == null || cost == null) continue;
                    float req = 0f, pow = 0f;
                    for (int k = 0; k < cost.Length; k++)
                        if (cost[k].TypeOfResource == ResourceType.Requisition) req += cost[k].Amount;
                        else if (cost[k].TypeOfResource == ResourceType.Power) pow += cost[k].Amount;
                    if (!r.TryGetValue(id, out var was) || req + 3f * pow < was.Item1 + 3f * was.Item2) r[id] = (req, pow, o.SimulationData.BuildTime);
                }
            }
            return r;
        }
    }
}
