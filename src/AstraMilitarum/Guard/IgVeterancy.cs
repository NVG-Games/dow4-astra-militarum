// How fast the Guard's units learn (M4). A level gives 10 % health, up to ten of them; the experience for it is the damage a unit deals (VeterancyData).
// The campaign's tables did not fit the prices of a skirmish: the heroes took a level for 800 points and the tanks for 2100, where heroes and
// vehicles of the other factions need 2000 to 5500 and 2500 to 9000, while a squad of Shock Troops for 60 requisition needed as much as one of Cadians.
using System;
using System.Collections.Generic;
using KingArt.BattleLib.Data;
using KingArt.Data;

namespace AstraMilitarum.Guard
{
    internal static partial class IgContent
    {
        /// <summary>Experience for each level [P]: about 9 for a requisition of the price (1 power = 3), 7 for heroes. Stock infantry: Orks 4, AdMech 8 to 12, Space
        /// Marines 13 to 18; vehicles 6 to 8, Space Marines 14; heroes 2 to 12.</summary>
        private static readonly (string Id, int Points)[] LevelPoints =
        {
            (CadiansSkm, 950), (ShockSkm, 600), (SpecialWeapons, 1200), (Kasrkin, 1900), (CommandSquad, 1800), (Sharpshooters, 1700),
            (Sentinel, 2300), (SentinelMissile, 2300), (SentinelPlasma, 2300), (Chimera, 2400), (Hellhound, 3700), (LemanRuss, 5200), (Basilisk, 4600),
            (RogalDorn, 6000), (TankCommander, 7000), (Commander, 3300), (Veteran, 3000), (Commissar, 3200),
        };

        /// <summary>Gives each clone its own copy of its table. The units are not registered yet, the tables are leaves and register here. A unit that fails keeps the
        /// campaign's table; never throws.</summary>
        private static void SetVeterancy(IEnumerable<UnitData> clones)
        {
            foreach (var u in clones)
            {
                if (u == null) continue;
                try
                {
                    int points = Array.Find(LevelPoints, x => x.Id == u.Identifier).Points;
                    Check(points > 0 && u.VeterancyData != null, "not in the list, or without a table");
                    string source = u.VeterancyData._identifier;
                    var vet = Copy<VeterancyData>(source, u.Identifier.Replace("unit_", "vet_"));
                    var levels = vet.RequiredExperiencePerLevel;
                    Check(levels != null && levels.Count == 10 && !SameObject(levels, Get<VeterancyData>(source).RequiredExperiencePerLevel), $"{source}: {levels?.Count} levels, or shared with the copy");
                    for (int i = 0; i < levels.Count; i++)
                    {
                        var level = levels[i];
                        level.ExperiencePoints = points;
                        levels[i] = level;
                    }
                    Register(vet);
                    u.VeterancyData = vet;
                    u.VeterancyDataSkirmish = null;   // a skirmish would take that one; no unit has it in 7153
                }
                catch (Exception e) { Plugin.Logger.LogError($"{u.Identifier} keeps the campaign's experience table (M4): {e.Message}"); }
            }
        }

        /// <summary>Part of SelfTest.</summary>
        private static void SelfTestVeterancy(List<string> problems)
        {
            foreach (var (id, points) in LevelPoints)
            {
                UnitSimulationData u = null;
                if (!AbstractSimulationData<UnitSimulationData>.TryGetEntry(id, out u) || u == null) continue;   // that unit is out
                if (u._veterancySimulationDataSkirmish != null) problems.Add($"{id}: a skirmish has another experience table");
                var need = u._veterancySimulationData?.RequiredExperiencePerLevel;
                if (need == null || need.Length != 10 || need[0] != points || need[9] != points)
                    problems.Add($"{id}: experience for the first and last level {(need?.Length > 0 ? need[0] : -1)}, {(need?.Length > 0 ? need[need.Length - 1] : -1)}, expected {points}");
            }
        }
    }
}
