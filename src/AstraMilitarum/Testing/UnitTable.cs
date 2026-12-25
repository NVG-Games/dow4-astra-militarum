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
            var prices = Guard.IgAiPurchase.Prices();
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

        private static string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
