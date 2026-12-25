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
    /// Their Plasma Supercharge silences the normal gun by its id (TriggerWeaponAbilityData.WeaponsToDisable). So both get a copy of that ability that
    /// names the new guns, too: the Commander through his wargear, the Veteran through a copy of his pre-installed upgrade.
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
        private const string PlasmaSource = "abi_imp_commander_plasma_overcharge", PlasmaUpgradeSource = "upg_imp_commander_plasma_supercharge",
            AbiPlasma = "abi_imp_commander_plasma_overcharge_skm", UpgVeteranPlasma = "upg_imp_veteran_plasma_skm";
        /// <summary>The supercharge of both heroes and the Veteran's pre-installed upgrade with it: ours, or the vanilla ones without them.</summary>
        internal static string PlasmaAbility { get; private set; } = PlasmaSource;
        internal static string VeteranPlasma { get; private set; } = PlasmaUpgradeSource;

        private sealed class HeroModels
        {
            internal readonly List<WeaponSharedData> Weapons = new List<WeaponSharedData>();
            internal readonly List<(UnitData Unit, ModelData Own, ModelData Vanilla)> Heroes = new List<(UnitData, ModelData, ModelData)>();
            internal AbstractAbilityData Plasma;
            internal UpgradeData VeteranUpgrade, CommanderUpgrade;   // CommanderUpgrade: the wargear's, LinkCommanderPlasma
            internal UpgradeSlotData VeteranSlot;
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
                try { PreparePlasma(h, veteran, gun, better); }
                catch (Exception e)
                {
                    h.Plasma = null;
                    Plugin.Logger.LogError("Commander and Veteran (M4): no Plasma Supercharge of their own; their normal gun goes on firing beside it: " + e);
                }
                return h;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Commander and Veteran (M4): their own models could not be prepared; they keep 700 health: " + e);
                return null;
            }
        }

        private static void PreparePlasma(HeroModels h, UnitData veteran, params WeaponSharedData[] guns)
        {
            var v = Get<AbstractAbilityData>(PlasmaSource).Cast<TriggerWeaponAbilityData>();
            var a = Copy<AbstractAbilityData>(PlasmaSource, AbiPlasma).Cast<TriggerWeaponAbilityData>();
            CheckOwn(AbiPlasma, (a.SimulationData, v.SimulationData, "simulation data"));
            Check(v.WeaponsToDisable?.Count == 1 && v.WeaponsToDisable[0]?._identifier == "wpn_imp_commander_plasmagun", PlasmaSource + " silences other weapons now");
            var off = new Il2CppSystem.Collections.Generic.List<WeaponSharedData>();   // a class list
            off.Add(v.WeaponsToDisable[0]);                                            // for a hero who has to keep his vanilla model
            foreach (var g in guns) off.Add(g);
            a.WeaponsToDisable = off;                                                  // the simulation takes the ids at Register (00EBA450)
            if (string.IsNullOrEmpty(a.ToolTipLocaKeyNameOverride)) a.ToolTipLocaKeyNameOverride = PlasmaSource;
            if (string.IsNullOrEmpty(a.ToolTipLocaKeyDescriptionOverride)) a.ToolTipLocaKeyDescriptionOverride = PlasmaSource;

            var source = Get<UpgradeData>(PlasmaUpgradeSource);
            var up = Copy<UpgradeData>(PlasmaUpgradeSource, UpgVeteranPlasma);
            AssignAbilityActionConfigData fx = FirstEffect<AssignAbilityActionConfigData>(up), theirs = FirstEffect<AssignAbilityActionConfigData>(source);
            Check(fx != null && fx.Ability?._identifier == PlasmaSource, PlasmaUpgradeSource + " changed shape");
            CheckOwn(UpgVeteranPlasma, (fx, theirs, "effect"), (up.SimulationData, source.SimulationData, "simulation data"));
            if (string.IsNullOrEmpty(up.LocaKeyNameOverride)) up.LocaKeyNameOverride = PlasmaUpgradeSource;
            if (string.IsNullOrEmpty(up.LocaKeyDescriptionOverride)) up.LocaKeyDescriptionOverride = PlasmaUpgradeSource;
            UpgradeSlotData slot = null;
            foreach (var s in HeroSlots(veteran)) if (s?.PreInstalledUpgradeData?._identifier == PlasmaUpgradeSource) slot = s;
            Check(slot != null, Veteran + " has no Plasma Supercharge slot");
            foreach (var s in HeroSlots(Get<UnitData>("unit_imp_veteran_default"))) Check(s == null || s.Pointer != slot.Pointer, Veteran + ": slot shared with the vanilla Veteran");
            fx.Ability = a.Cast<AbstractAbilityData>();
            slot.PreInstalledUpgradeData = up;
            h.Plasma = fx.Ability;
            h.VeteranUpgrade = up;
            h.VeteranSlot = slot;
        }

        /// <summary>The Commander buys the ability (M2.3's wargear, still unregistered).</summary>
        private static void LinkCommanderPlasma(HeroModels h, WargearContent w)
        {
            var fx = h?.Plasma != null && w?.CmdPlasma != null ? FirstEffect<AssignAbilityActionConfigData>(w.CmdPlasma) : null;
            if (fx == null) return;
            fx.Ability = h.Plasma;
            h.CommanderUpgrade = w.CmdPlasma;
        }

        /// <summary>Before the wargear and the heroes that name it. A failure gives them the vanilla ability back.</summary>
        private static void RegisterHeroPlasma(HeroModels h)
        {
            if (h?.Plasma == null) return;
            try
            {
                Register(h.Plasma);
                var sim = AbilitySim<TriggerWeaponAbilitySimulationData>(AbiPlasma);
                Check(sim?.WeaponIdentifiersToDisable?.Count == 3, $"{AbiPlasma}: silences {sim?.WeaponIdentifiersToDisable?.Count} weapons, expected 3");
                Register(h.VeteranUpgrade);
                PlasmaAbility = AbiPlasma;
                VeteranPlasma = UpgVeteranPlasma;
                if (!Upgrades.Contains(UpgVeteranPlasma)) Upgrades.Add(UpgVeteranPlasma);   // a pre-install needs its whitelist entry (0335FCF0)
            }
            catch (Exception e)
            {
                h.VeteranSlot.PreInstalledUpgradeData = Get<UpgradeData>(PlasmaUpgradeSource);
                if (h.CommanderUpgrade != null) FirstEffect<AssignAbilityActionConfigData>(h.CommanderUpgrade).Ability = Get<AbstractAbilityData>(PlasmaSource);
                Plugin.Logger.LogError("Commander and Veteran (M4): their Plasma Supercharge did not register; the normal gun goes on firing beside the vanilla one: " + e);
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
