using System;
using System.Collections.Generic;
using KingArt.BattleLib.Data;
using KingArt.Data;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M4 (build 7153): the Commander and the Veteran on models of their own. The prologue's heroes have 700 health, a sword for 300 damage a
    /// minute and a plasma gun for about 900; the heroes the other factions buy for the same 400 to 500 requisition have 1600 to 3500 health
    /// and do 2000 to 5000. A computer player's Commander walks alone (the skirmish AI never attaches a hero) and died within a minute of every
    /// purchase. Prefab, portrait, colours, clips and the ability weapon stay the source's, as with the Lord Commissar.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string CommanderOwnModel = "imp_commander_skm", VeteranModel = "imp_veteran_base", VeteranOwnModel = "imp_veteran_skm";
        /// <summary>[P] all numbers. The Commander leads from the front rank; Dansk is the marksman, with less health and the better gun.</summary>
        internal const int CommanderHp = 1800, VeteranHp = 1500;
        private const string WpnHeroSword = "wpn_imp_commander_melee_skm", WpnCommanderGun = "wpn_imp_commander_plasmagun_skm", WpnVeteranGun = "wpn_imp_veteran_plasmagun_skm";
        private const float HeroSwordDamage = 1500f;                            // a minute; vanilla 300, penetration 1
        private const float CommanderGunDamage = 44f, VeteranGunDamage = 60f;   // a shot, about 37 a minute; vanilla 24, penetration 5
        internal static bool HeroModelsReady { get; private set; }

        private sealed class HeroModels
        {
            internal readonly List<WeaponSharedData> Weapons = new List<WeaponSharedData>();
            internal readonly List<(UnitData Unit, ModelData Own, ModelData Vanilla)> Heroes = new List<(UnitData, ModelData, ModelData)>();
        }

        /// <summary>While both heroes are unregistered. Never throws; null: they keep the vanilla models.</summary>
        private static HeroModels PrepareHeroModels(UnitData commander, UnitData veteran)
        {
            HeroModelsReady = false;
            try
            {
                var h = new HeroModels();
                var sword = HeroWeapon("wpn_imp_commander_melee", WpnHeroSword, HeroSwordDamage, 3);
                var gun = HeroWeapon("wpn_imp_commander_plasmagun", WpnCommanderGun, CommanderGunDamage, 5);
                var better = HeroWeapon("wpn_imp_commander_plasmagun", WpnVeteranGun, VeteranGunDamage, 6);
                h.Weapons.AddRange(new[] { sword, gun, better });
                foreach (var (unit, src, own, hp, shoots) in new[] { (commander, CommanderModel, CommanderOwnModel, CommanderHp, gun), (veteran, VeteranModel, VeteranOwnModel, VeteranHp, better) })
                {
                    Check(unit.Models.Count == 1 && unit.Models[0].Model?._identifier == src, $"{unit.Identifier}: expected one {src}");
                    var m = ModelClone(src, own, hp, new Dictionary<string, WeaponSharedData> { ["wpn_imp_commander_melee"] = sword, ["wpn_imp_commander_plasmagun"] = shoots });
                    h.Heroes.Add((unit, m, unit.Models[0].Model));
                }
                foreach (var (unit, own, _) in h.Heroes) unit.Models[0].Model = own;   // ModelAmount is a class of the unit's own
                return h;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Commander and Veteran (M4): their own models could not be prepared; they keep 700 health: " + e);
                return null;
            }
        }

        /// <summary>A copy whose numbers hold in a skirmish: an override of the source would win over them.</summary>
        private static WeaponSharedData HeroWeapon(string src, string id, float damage, int ap)
        {
            var w = WeaponClone(src, id, damage, ap);
            var v = Get<WeaponSharedData>(src);
            if (w._skirmishOverrides != null) CheckOwn(id, (w._skirmishOverrides, v._skirmishOverrides, "override collection"));
            ClearOverride(w._skirmishOverrides, "OVERRIDE_KEY_Damage", isFloat: true);
            ClearOverride(w._skirmishOverrides, "OVERRIDE_KEY_ArmorPenetration", isFloat: false);
            Check(NoOverride(w._skirmishOverrides, "OVERRIDE_KEY_Damage") && NoOverride(w._skirmishOverrides, "OVERRIDE_KEY_ArmorPenetration"), id + ": an override is left");
            return w;
        }

        /// <summary>Before the heroes themselves. A failure gives both the vanilla models back.</summary>
        private static void RegisterHeroModels(HeroModels h)
        {
            if (h == null) return;
            try
            {
                foreach (var w in h.Weapons) Register(w);   // the models name them
                foreach (var (_, own, _) in h.Heroes) Register(own);
                HeroModelsReady = true;
                Plugin.Logger.LogInfo($"Commander and Veteran (M4): own models, {CommanderHp} and {VeteranHp} health");
            }
            catch (Exception e)
            {
                foreach (var (unit, _, vanilla) in h.Heroes) unit.Models[0].Model = vanilla;
                Plugin.Logger.LogError("Commander and Veteran (M4): their own models did not register; they keep 700 health: " + e);
            }
        }

        /// <summary>What the simulation made of them (part of SelfTest).</summary>
        private static void SelfTestHeroes(List<string> problems)
        {
            foreach (var (unit, own, hp) in new[] { (Commander, CommanderOwnModel, CommanderHp), (Veteran, VeteranOwnModel, VeteranHp) })
            {
                UnitSimulationData u = null;
                ModelSimulationData m = null;
                string model = AbstractSimulationData<UnitSimulationData>.TryGetEntry(unit, out u) && u?.Models != null && u.Models.Length == 1 ? u.Models[0].ModelDataIdentifier : null;
                if (model != own) problems.Add($"{unit}: model {model}, expected {own}");
                else if (!AbstractSimulationData<ModelSimulationData>.TryGetEntry(own, out m) || m == null || m._maxHealth != hp) problems.Add($"{own}: max health {m?._maxHealth}, expected {hp}");
            }
            foreach (var (id, damage) in new[] { (WpnHeroSword, HeroSwordDamage), (WpnCommanderGun, CommanderGunDamage), (WpnVeteranGun, VeteranGunDamage) })
            {
                WeaponSharedSimulationData w = null;
                float over;
                if (!AbstractSimulationData<WeaponSharedSimulationData>.TryGetEntry(id, out w) || w == null || w._damage != damage
                    || (w._skirmishOverrides != null && w._skirmishOverrides.TryGetFloatOverride("OVERRIDE_KEY_Damage", out over)))
                    problems.Add($"{id}: damage {w?._damage}, expected {damage}, or an override");
            }
        }
    }
}
