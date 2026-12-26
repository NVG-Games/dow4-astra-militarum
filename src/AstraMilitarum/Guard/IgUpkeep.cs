// What a Guard squad costs every minute, and how long a broken one runs (M4). Every squad, vehicle and hero of the Space Marines, the Orks and the
// AdMech takes its upkeep out of the income (UpkeepIncomeModifier.UpdateTick 03688240: for every unit of the slot, however many men are left in it).
// The Guard's infantry and heroes come from the campaign, where nobody pays. So its armies were free: in the test matches the Guard had 13 to 14
// requisition a second, the others 6 to 10.
using System;
using System.Collections.Generic;
using KingArt.BattleLib.Data;
using KingArt.Data;

namespace AstraMilitarum.Guard
{
    internal static partial class IgContent
    {
        /// <summary>Requisition a minute [P]: about 10 % of the price for the line, 8 % for the elite. Stock squads: Space Marines 8 %, AdMech 9 to 15 %, Orks 10 to
        /// 17 %, their heroes 28 to 40. A squad lives six minutes on average, so the Guard gets as much for its money as they do. The vehicles have theirs
        /// since M2.2 (VehicleUnit), the Enginseer the Datasmith's.</summary>
        private static readonly (string Id, float Upkeep)[] SquadUpkeep =
        {
            (CadiansSkm, 10f), (ShockSkm, 6f), (SpecialWeapons, 12f), (Kasrkin, 16f), (CommandSquad, 14f), (Sharpshooters, 12f),
            (Commander, 32f), (Veteran, 28f), (Commissar, 30f),
        };

        /// <summary>Seconds a retreating squad runs before it takes orders again and loses the protection of its retreat (30 % less damage). A skirmish has 14
        /// for all Space Marines and 18 for all Orks and AdMech, heroes and vehicles too; the Guard kept the campaign's 30, its heroes 10.</summary>
        private const float RetreatSeconds = 18f;

        /// <summary>While every clone is unregistered. A squad that fails stays free; never throws.</summary>
        private static void SetUpkeep(params UnitData[] clones)
        {
            foreach (var u in clones)
            {
                if (u == null) continue;
                try
                {
                    float upkeep = Array.Find(SquadUpkeep, x => x.Id == u.Identifier).Upkeep;
                    Check(upkeep > 0f, "not in the list");
                    u.SimulationData._requisitionUpkeep = upkeep;
                    ClearOverride(u.SimulationData._skirmishOverrides, "OVERRIDE_KEY_RequisitionUpkeep", isFloat: true);   // none in 7153; a patch may add one
                    SetRetreat(u.SimulationData);
                }
                catch (Exception e) { Plugin.Logger.LogError($"{u.Identifier} costs no upkeep (M4): {e.Message}"); }
            }
        }

        private static void SetRetreat(UnitSimulationData u)
        {
            u._forcedRetreatTime = RetreatSeconds;
            ClearOverride(u._skirmishOverrides, "OVERRIDE_KEY_RetreatTime", isFloat: true);
        }

        /// <summary>Part of SelfTest. It runs in the menu, where the getters give the plain values, so what a skirmish would put over them is looked for, too.</summary>
        private static void SelfTestUpkeep(List<string> problems)
        {
            foreach (var (id, _) in LevelPoints)   // squads, heroes and vehicles
            {
                UnitSimulationData u = null;
                if (!AbstractSimulationData<UnitSimulationData>.TryGetEntry(id, out u) || u == null) continue;   // that unit is out
                float upkeep = Array.Find(SquadUpkeep, x => x.Id == id).Upkeep;   // 0: a vehicle, checked with its other numbers (SelfTestTiers, SelfTestArmour)
                if ((upkeep > 0f && u._requisitionUpkeep != upkeep) || u._requisitionUpkeep <= 0f || u._forcedRetreatTime != RetreatSeconds)
                    problems.Add($"{id}: upkeep {u._requisitionUpkeep}, retreat {u._forcedRetreatTime} s; expected {upkeep} (0: any) and {RetreatSeconds}");
                var over = u._skirmishOverrides?._serializedOverrideEntries;
                for (int i = 0; over != null && i < over.Length; i++)
                    if (over[i] != null && (over[i].Contains("|OVERRIDE_KEY_RequisitionUpkeep|") || over[i].Contains("|OVERRIDE_KEY_RetreatTime|")))
                        problems.Add($"{id}: a skirmish has another value: {over[i]}");
            }
        }
    }
}
