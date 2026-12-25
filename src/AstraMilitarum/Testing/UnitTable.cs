// Plan m3: the numbers the simulation really uses for every unit that can be built, written once per series to BepInEx/m3/static.csv, so that
// losses and prices of a match can be compared. Read in a running skirmish: the getters then apply the game's skirmish overrides.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Resources;
using KingArt.Data;

namespace AstraMilitarum.Testing
{
    internal static class UnitTable
    {
        private const string Header = "unit,price_req,price_pow,seconds,upkeep,armour,members,health,range,speed,weapons\n";

        /// <returns>Rows written, or -1 when the file is there already.</returns>
        internal static int Write(string path)
        {
            if (File.Exists(path)) return -1;
            var prices = Prices();
            var rows = new List<string>();
            foreach (var (id, price) in prices.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                UnitSimulationData u = null;
                if (!AbstractSimulationData<UnitSimulationData>.TryGetEntry(id, out u) || u == null) continue;
                int members = 0;
                float health = 0f;
                var weapons = new SortedDictionary<string, int>(StringComparer.Ordinal);
                string speed = "";
                for (int i = 0; u.Models != null && i < u.Models.Length; i++)
                {
                    ModelSimulationData m = null;
                    int n = u.Models[i].Amount;
                    if (!AbstractSimulationData<ModelSimulationData>.TryGetEntry(u.Models[i].ModelDataIdentifier, out m) || m == null) continue;
                    members += n;
                    health += n * m.MaxHealth;
                    speed = N(m._RunSpeed_k__BackingField);
                    ModelData d = null;
                    if (AbstractScriptableData<ModelData>.TryGetData(u.Models[i].ModelDataIdentifier, out d) && d != null) Add(weapons, d.UnitySystemData, n);
                }
                for (int i = 0; u.Vehicles != null && i < u.Vehicles.Length; i++)
                {
                    VehicleSimulationData v = null;
                    int n = Math.Max(1, u.Vehicles[i].Amount);
                    if (!AbstractSimulationData<VehicleSimulationData>.TryGetEntry(u.Vehicles[i].VehicleDataIdentifier, out v) || v == null) continue;
                    members += n;
                    health += n * v.MaxHealth;
                    speed = N(v.MotionSpeed);
                    VehicleData d = null;
                    if (AbstractScriptableData<VehicleData>.TryGetData(u.Vehicles[i].VehicleDataIdentifier, out d) && d != null) Add(weapons, d.UnitySystemData, n);
                }
                rows.Add(string.Join(",", id, N(price.Req), N(price.Pow), N(price.Seconds), N(u.RequisitionUpkeep), u.Armor, members, N(health), N(u.RangedCombatRange), speed,
                    string.Join("; ", weapons.Select(w => $"{w.Value} x {w.Key}"))));
            }
            File.WriteAllText(path, Header + string.Join("\n", rows) + "\n");
            return rows.Count;
        }

        private static void Add(SortedDictionary<string, int> into, KingArt.ListWrapper.SystemDataList data, int n)
        {
            var list = data?._list;
            for (int i = 0; list != null && i < list.Count; i++)
            {
                var w = list[i]?.TryCast<WeaponData>();
                string id = w?.WeaponSharedData?._identifier;
                WeaponSharedSimulationData s = null;
                if (id == null || !w.SimulationData.Enabled || !AbstractSimulationData<WeaponSharedSimulationData>.TryGetEntry(id, out s) || s == null) continue;
                string text = $"{id} dmg {N(s.Damage)}{(s.DamagePerMinute ? "/min" : "/shot")} ap {s.ArmorPenetration} range {N(s.MaxRange)}";
                into[text] = (into.TryGetValue(text, out int k) ? k : 0) + n;
            }
        }

        /// <summary>What a unit costs where it is built; the cheapest offer. Skirmish overrides count.</summary>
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

        private static string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
