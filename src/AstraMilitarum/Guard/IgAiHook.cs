using System;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.AI;
using KingArt.BattleLib.AI.Skirmish;
using KingArt.BattleLib.AI.Skirmish.Stratagems;
using KingArt.BattleLib.Control;
using KingArt.BattleLib.Control.Actions;
using KingArt.BattleLib.Factions;
using F = KingArt.BattleLib.Config.Faction;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M3: the one hook that lets the stock skirmish AI play the Guard (build 7153, research notes m3).
    /// Blackboard.SetupGamePhases (0361F750: 1 alias, void, no arguments) runs once per computer player, on the simulation thread,
    /// in its first update and again after a save is loaded (Blackboard.Update 036292A0). It is the first of three places that throw
    /// for faction 5 (with AbstractBuildingAgent.ExecuteBestPurchase 036599B0 and AiUtils.GetSpeedReference 0360EB30), and the only
    /// reader that needs the real 5, PurchaseScheduler.SetupTemplate 03677100, always runs before it. So from here on the Guard's
    /// blackboard says Ork, for good: the Orks' branch orders a builder unit and has no side logic (the AdMech one starts the
    /// Noosphere agent). Only AI code reads this field; every other system asks BattleParticipantSystem.GetFaction, which stays 5.
    /// Everything here must be deterministic: a replay runs the AI again.
    /// </summary>
    internal static class IgAiHook
    {
        /// <summary>Fallback switch: false leaves the Guard's stratagems to human players, as without M3.</summary>
        internal static bool Barrage = true;

        [HarmonyPatch(typeof(Blackboard), nameof(Blackboard.SetupGamePhases))]
        [HarmonyPrefix]
        private static void GuardBlackboard(Blackboard __instance)
        {
            try
            {
                if (__instance.Faction != F.ImperialGuard) return;   // not IgMatchRunning: the vanilla throw must never be reached
                __instance.Faction = F.Ork;                          // first: whatever fails below, no reader throws any more
                var slot = __instance.BattleSlotId;
                if (!IgContent.AiReady)
                {
                    // an old save, or a start past the lobby: the stock Ork phases ask for nothing the Guard can build
                    Plugin.Logger.LogError($"Imperial Guard computer player in slot {(int)slot}, but its data is not there; it will not build an army");
                    return;
                }
                __instance._gamePhaseSetupIdentifier = IgContent.AiPhaseSetup;
                __instance._unitSettingsIdentifier = IgContent.AiUnitSettings;
                Plugin.Logger.LogInfo($"Imperial Guard computer player: slot {(int)slot}, {__instance.Difficulty}");
                Try("Armoured Regiment Mobilisation", () => GrantArmoured(slot));
                if (Barrage) Try("Artillery Barrage", () => OfferBarrage(slot));
            }
            catch (Exception e) { Plugin.Logger.LogError("Imperial Guard computer player: " + e); }
        }

        /// <summary>Each extra on its own: a failure costs that extra only.</summary>
        private static void Try(string what, Action action)
        {
            try { action(); }
            catch (Exception e) { Plugin.Logger.LogError($"Imperial Guard computer player: {what}: " + e); }
        }

        /// <summary>
        /// The Guard's one paid research is a trap for the AI: ResearchAgent (0366A120) takes the first research it can start and does
        /// not look at the price, so an unpaid one blocks every later one and logs a refusal each plan turn. The computer player gets it
        /// at the start instead (all vanilla research is free), with the game's own action for it: finished for this slot, no effects,
        /// no message, no statistic (ApplyResearchToBattleSlotAction 031BBF50, run by Battle.ComputeTick on the next tick). Its Rogal
        /// Dorn still waits for the Armoured Command, which its phases build last. CanBeResearched (0369D190) refuses finished research.
        /// </summary>
        private static void GrantArmoured(BattleSlotId slot)
        {
            if (!IgContent.TiersReady || Battle.ResearchSystem.IsResearched(slot, IgContent.ResArmoured)) return;   // a loaded save has it
            var action = new ApplyResearchToBattleSlotAction(slot, IgContent.ResArmoured);
            Battle.Actions.Add(new IAction(action.Pointer));
            Plugin.Logger.LogInfo($"Imperial Guard computer player: slot {(int)slot}, {IgContent.ResArmoured} granted");
        }

        /// <summary>The stratagem agents know their stratagems by a list of ids in code (03654410). Our Artillery Barrage is a copy of
        /// the AdMech one in that list, so it joins this planner's list; the others have no agent that fits them.</summary>
        private static void OfferBarrage(BattleSlotId slot)
        {
            SkirmishAIPlanner planner = null;
            if (!IgContent.Stratagems.Contains(IgContent.StratArtillery) || !Battle.AiSystem.TryGetSkirmishAIPlanner(slot, out planner)) return;
            var agents = planner?._stratagemPlanner?._stratagemAgents;
            for (int i = 0; agents != null && i < agents.Count; i++)
            {
                var ids = agents[i]?.TryCast<BombardmentStratagemAgent>()?._whitelist;
                if (ids == null || ids.Contains(IgContent.StratArtillery)) continue;
                ids.Add(IgContent.StratArtillery);
                Plugin.Logger.LogInfo($"Imperial Guard computer player: slot {(int)slot}, {IgContent.StratArtillery} offered");
            }
        }
    }
}
