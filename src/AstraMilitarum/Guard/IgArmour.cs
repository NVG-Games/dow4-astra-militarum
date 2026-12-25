using System;
using System.Collections.Generic;
using System.Linq;
using AstraMilitarum.Models;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Resources;
using KingArt.Data;
using F = KingArt.BattleLib.Config.Faction;
using SimData = KingArt.BattleLib.Data;
using SimCond = KingArt.BattleLib.Data.Conditions;
using Tag = KingArt.BattleLib.Public.Tag;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Four more vehicles for the Guard: Chimera and Hellhound at the Mechanized Command, Leman Russ and Basilisk at the Armoured Command. Each is
    /// a copy of the Rogal Dorn's unit and vehicle with its own health, armour, speed and price; of the Dorn's eight gun mounts it uses the ones it
    /// needs, with weapons of the game (tuned copies where the numbers differ), and switches the rest off, as the Castigator does with the co-axial
    /// gun (M2.6). With the older games installed they wear their own models (Models/ModelSwap), else the Dorn's.
    ///
    /// DoW4 has no troop transport, so the Chimera is a fast gun carrier. The Basilisk has no turret: its gun reaches 12 degrees to each side and
    /// the vehicle turns to its target, as the Ork Deff Dread does.
    ///
    /// Each vehicle stands alone: one that fails to prepare or register is left out, the others stay.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string LemanRuss = "unit_imp_lemanruss_skm", Chimera = "unit_imp_chimera_skm", Hellhound = "unit_imp_hellhound_skm", Basilisk = "unit_imp_basilisk_skm";
        internal const string LemanRussVehicle = "imp_lemanruss_skm", ChimeraVehicle = "imp_chimera_skm", HellhoundVehicle = "imp_hellhound_skm", BasiliskVehicle = "imp_basilisk_skm";
        internal const string WpnRussCannon = "wpn_imp_lemanruss_battlecannon_skm", WpnHullBolter = "wpn_imp_tank_hullbolter_skm", WpnChimeraLaser = "wpn_imp_chimera_multilaser_skm",
            WpnInferno = "wpn_imp_hellhound_inferno_skm", WpnEarthshaker = "wpn_imp_basilisk_earthshaker_skm", ShellRuss = "prjctl_imp_lemanruss_shell_skm",
            ShellEarthshaker = "prjctl_imp_basilisk_shell_skm";
        private const string OppressorSource = "wpn_imp_rogaldorntank_oppressorcannon", BolterSource = "wpn_imp_rogaldorntank_heavybolter",
            LaserSource = "wpn_imp_sentinel_multilaser", InfernoSource = "wpn_bdg_spm_turretlarge_heavyflamer_flamer", BombastSource = "wpn_imp_ordnance_bombast";
        internal const int BasiliskLimit = 2;

        /// <summary>The Dorn's mounts by the point their fire comes from.</summary>
        private const string MainGun = "eff_opressorcannon", HullGun = "eff_castigator_gatling", BowGun = "eff_L_front_hvy_stubber", LeftGun = "eff_L_heavybolter_01", RightGun = "eff_R_heavybolter_01";

        private sealed class Gun
        {
            internal string Mount, Weapon;   // Weapon: a vanilla id or one of ArmourWeapons
            internal float Arc = -1f;        // degrees to each side; negative: as on the Dorn
            internal bool Quiet;             // no recoil: the Dorn's animation kicks the gun with every shot, and this one fires without a pause
            internal string Point, Follow;   // the muzzle in the converted model and what it moves with
        }

        private sealed class ArmourSpec
        {
            internal string Unit, Vehicle, MainIcon, Model;
            internal bool Tier3;
            internal int Hp, Armour, Population, Rating, Limit;
            /// <summary>Combat: at 5 m less the vehicle stops and fights, so all its guns have to reach that far.</summary>
            internal float Combat, Speed, Length, Width, BarHeight, Upkeep, Requisition, Power, Seconds;
            internal Gun[] Guns;
        }

        /// <summary>[P] all numbers. The Rogal Dorn: 4000 health, armour 9, speed 5.5, population 15, 650 + 120, 45 s.</summary>
        private static readonly ArmourSpec[] ArmourSpecs =
        {
            new ArmourSpec
            {
                Unit = Chimera, Vehicle = ChimeraVehicle, Model = "chimera", MainIcon = "IngameHUDAtlas$$Generic_Icon_LightRanged",
                Hp = 1700, Armour = 6, Population = 6, Rating = 11, Combat = 50f, Speed = 7.5f, Length = 7.3f, Width = 5.2f, BarHeight = 5.4f, Upkeep = 22f, Requisition = 240f, Power = 15f, Seconds = 22f,
                Guns = new[]
                {
                    new Gun { Mount = MainGun, Weapon = WpnChimeraLaser, Quiet = true, Point = "main", Follow = MainGun },
                    new Gun { Mount = BowGun, Weapon = WpnHullBolter, Point = "hull", Follow = "root_JNT" },
                },
            },
            new ArmourSpec
            {
                Unit = Hellhound, Vehicle = HellhoundVehicle, Model = "hellhound", MainIcon = "IngameHUDAtlas$$Generic_Icon_HeavyRanged",
                Hp = 1900, Armour = 7, Population = 8, Rating = 14, Combat = 27f, Speed = 7f, Length = 7.3f, Width = 5.2f, BarHeight = 5.2f, Upkeep = 28f, Requisition = 320f, Power = 40f, Seconds = 28f,
                Guns = new[] { new Gun { Mount = MainGun, Weapon = WpnInferno, Quiet = true, Point = "main", Follow = MainGun } },
            },
            new ArmourSpec
            {
                Unit = LemanRuss, Vehicle = LemanRussVehicle, Model = "leman_russ", MainIcon = "IngameHUDAtlas$$Generic_Icon_ArmorPen", Tier3 = true,
                Hp = 2600, Armour = 8, Population = 11, Rating = 18, Combat = 50f, Speed = 5.5f, Length = 8.4f, Width = 5.8f, BarHeight = 5.6f, Upkeep = 38f, Requisition = 420f, Power = 70f, Seconds = 34f,
                Guns = new[]
                {
                    new Gun { Mount = MainGun, Weapon = WpnRussCannon, Point = "main", Follow = MainGun },
                    new Gun { Mount = HullGun, Weapon = WpnHullBolter, Arc = 15f, Point = "hull", Follow = "root_JNT" },
                    new Gun { Mount = LeftGun, Weapon = BolterSource, Point = "left", Follow = "root_JNT" },
                    new Gun { Mount = RightGun, Weapon = BolterSource, Point = "right", Follow = "root_JNT" },
                },
            },
            new ArmourSpec
            {
                Unit = Basilisk, Vehicle = BasiliskVehicle, Model = "basilisk", MainIcon = "IngameHUDAtlas$$Generic_Icon_Shell", Tier3 = true, Limit = BasiliskLimit,
                Hp = 1300, Armour = 5, Population = 10, Rating = 15, Combat = 90f, Speed = 5.5f, Length = 7.4f, Width = 5.2f, BarHeight = 6f, Upkeep = 34f, Requisition = 380f, Power = 90f, Seconds = 36f,
                Guns = new[]
                {
                    new Gun { Mount = MainGun, Weapon = WpnEarthshaker, Arc = 12f, Point = "main", Follow = "root_JNT" },
                    new Gun { Mount = BowGun, Weapon = BolterSource, Point = "hull", Follow = "root_JNT" },
                },
            },
        };

        /// <summary>[P] the tuned copies: donor, id, what differs. A skirmish override of the donor would win over ours, so those go.</summary>
        private static readonly (string Source, string Id, Action<WeaponSharedData> Tune, Func<WeaponSharedData, bool> Good)[] ArmourWeapons =
        {
            // the Oppressor cannon reaches 75 m in a skirmish. It is Triggerable: silent until the Dorn's ability fires it. The Leman Russ has
            // no such ability, so its gun has to fire by itself (final test: not one shot before)
            (OppressorSource, WpnRussCannon, w => { w.Damage = 280f; w.ArmorPenetration = 10; w.MaxRange = 60f; w.Extensions &= ~WeaponExtensionType.Triggerable; },
                w => w.Damage == 280f && w.ArmorPenetration == 10 && w.MaxRange == 60f && w.MainWeapon),
            // per minute; the Dorn's sponson does 350
            (BolterSource, WpnHullBolter, w => { w.Damage = 900f; w.ArmorPenetration = 6; }, w => w.Damage == 900f && w.ArmorPenetration == 6 && w.DamagePerMinute),
            // per minute; the Scout Sentinel's does 2600 with the M4 numbers
            (LaserSource, WpnChimeraLaser, w => { w.Damage = 2300f; w.ArmorPenetration = 6; w.MaxRange = 50f; }, w => w.Damage == 2300f && w.MaxRange == 50f && w.DamagePerMinute && w.MainWeapon),
            // a cone (the radius is its length) that burns everything in it, per minute. On the Space Marine turret it comes from it is a side
            // weapon with a range far beyond its cone; other flamers reach about as far as they shoot
            (InfernoSource, WpnInferno, w => { w.AreaBlastDamage = 1200f; w.ArmorPenetration = 5; w.MaxRange = 24f; w.AreaDamageRadius = 25f; w.MainWeapon = true; w.AttackConeAngle = 10f; },
                w => w.AreaBlastDamage == 1200f && w.MaxRange == 24f && w.AreaDamageRadius == 25f && w.MainWeapon && w.DamagePerMinute),
            // the towed Bombast deploys first and needs to see its target; no vehicle of the game deploys, and their artillery
            // (the Skorpius) fires without a line of sight
            (BombastSource, WpnEarthshaker, w => { w.Damage = 240f; w.ArmorPenetration = 9; w.MinRange = 15f; w.MaxRange = 90f; w.SetupDuration = 0f; w.ResetCooldown = 6f; w.Extensions &= ~(WeaponExtensionType)NotOnVehicles; },
                w => w.Damage == 240f && w.ArmorPenetration == 9 && w.MinRange == 15f && w.MaxRange == 90f && w.MainWeapon && ((int)w.Extensions & NotOnVehicles) == 0),
        };

        /// <summary>[P] The shells. What a gun with a projectile does is in the projectile: the damage to what it hits, to everything within the radius,
        /// and the penetration; the weapon's own damage is only shown (final test: 361 a hit instead of 140, and a hit every 0.6 s). Pause: the seconds
        /// between two shots. Main guns of the game for comparison: Killkannon 350 every 3 to 7 s, Repulsor 280 every 5 s, Skorpius artillery 210
        /// every 6 s, Rogal Dorn 350 each time its ability fires.</summary>
        private static readonly (string Weapon, string Source, string Id, float Impact, float Blast, float Radius, int Penetration, float Pause)[] ArmourShells =
        {
            (WpnRussCannon, "prjctl_imp_rogaldorn_cannon", ShellRuss, 280f, 28f, 8f, 10, 5.5f),
            (WpnEarthshaker, "prjctl_imp_ordnance_bombast", ShellEarthshaker, 240f, 30f, 12f, 9, 6.5f),
        };

        /// <summary>The weapon flags Setupable (262144) and LineOfSight (8192).</summary>
        private const int NotOnVehicles = 0x42000;

        /// <summary>The vehicles that made it into the content, in panel order.</summary>
        internal static readonly List<string> ArmourUnits = new List<string>();

        /// <summary>For the test plan.</summary>
        internal static (string Vehicle, int Hp, int Armour, float Speed) ArmourFacts(string unit)
        {
            var s = Array.Find(ArmourSpecs, x => x.Unit == unit);
            return (s.Vehicle, s.Hp, s.Armour, s.Speed);
        }

        private sealed class ArmourContent
        {
            internal readonly Dictionary<string, WeaponSharedData> Weapons = new Dictionary<string, WeaponSharedData>();
            internal readonly Dictionary<string, ProjectileData> Shells = new Dictionary<string, ProjectileData>();   // by weapon
            internal readonly List<ArmourItem> Items = new List<ArmourItem>();
        }

        private sealed class ArmourItem
        {
            internal ArmourSpec Spec;
            internal VehicleData Vehicle;
            internal UnitData Unit;
            internal UnitBuildOptionData Option;
            internal StructureData Host;
        }

        private static ArmourContent PrepareArmour(TierContent t)
        {
            string vanilla = VanillaTankPrint();
            var c = new ArmourContent();
            foreach (var (source, id, tune, good) in ArmourWeapons)
            {
                var w = Copy<WeaponSharedData>(source, id);
                var v = Get<WeaponSharedData>(source);
                CheckOwn(id, (w._skirmishOverrides, v._skirmishOverrides, "override collection"),
                    (w._skirmishOverrides?._serializedOverrideEntries, v._skirmishOverrides?._serializedOverrideEntries, "override entries"));
                tune(w);
                foreach (string key in new[] { "Damage", "BlastDamage", "MaxRange", "RangedCombatRange" }) ClearOverride(w._skirmishOverrides, "OVERRIDE_KEY_" + key, isFloat: true);
                ClearOverride(w._skirmishOverrides, "OVERRIDE_KEY_ArmorPenetration", isFloat: false);
                Check(good(w), id + ": numbers not taken");
                foreach (var shell in ArmourShells)
                    if (shell.Weapon == id) c.Shells[id] = PrepareShell(w, v, shell);
                c.Weapons[id] = w;
            }
            foreach (var spec in ArmourSpecs)
            {
                try { c.Items.Add(PrepareTank(spec, c, t)); }
                catch (Exception e) { Plugin.Logger.LogError($"{spec.Unit} could not be prepared; left out: {e}"); }
            }
            CheckVanilla(vanilla, VanillaTankPrint(), "Guard vehicles");
            // last, when nothing can fail any more: the cards after the Sentinel and the Rogal Dorn
            foreach (var item in c.Items) item.Host.UnitySystemData.Add(item.Option);
            return c;
        }

        /// <summary>A gun's own shell and rhythm: one shot, then the pause.</summary>
        private static ProjectileData PrepareShell(WeaponSharedData w, WeaponSharedData v, (string Weapon, string Source, string Id, float Impact, float Blast, float Radius, int Penetration, float Pause) s)
        {
            Check(v.Projectile?._identifier == s.Source, $"{v._identifier} shoots {v.Projectile?._identifier}, expected {s.Source}");
            var p = Copy<ProjectileData>(s.Source, s.Id);
            SimData.ProjectileSimulationData sim = p.SimulationData, vsim = Get<ProjectileData>(s.Source).SimulationData;
            CheckOwn(s.Id, (sim, vsim, "simulation data"), (sim?._skirmishOverrides, vsim?._skirmishOverrides, "override collection"));
            foreach (string key in new[] { "ImpactDamage", "BlastDamage" }) ClearOverride(sim._skirmishOverrides, "OVERRIDE_KEY_" + key, isFloat: true);
            ClearOverride(sim._skirmishOverrides, "OVERRIDE_KEY_ArmorPenetration", isFloat: false);
            sim._impactDamage = s.Impact;
            sim._blastDamage = s.Blast;
            sim.ImpactRadius = s.Radius;
            sim._armorPenetration = s.Penetration;
            w.Projectile = p;   // the simulation takes its id at Register

            var rhythm = w.BurstIntervalV2;
            var vanilla = v.BurstIntervalV2;
            Check(rhythm != null && rhythm.Count == 2 && vanilla.Count == 2, v._identifier + ": not one shot and one pause");
            CheckOwn(s.Weapon, (rhythm, vanilla, "rhythm"), (rhythm[0], vanilla[0], "first interval"), (rhythm[1], vanilla[1], "second interval"));
            void Set(int i, SimData.WeaponSharedSimulationData.IntervalType type, float seconds, string barrels)
            {
                var e = rhythm[i];   // a class
                e.Type = type;
                e.Min = e.Max = seconds;
                e.Barrels = barrels;
                e._cachedBarrelIds = null;
            }
            Set(0, SimData.WeaponSharedSimulationData.IntervalType.Shoot, 0f, "0");
            Set(1, SimData.WeaponSharedSimulationData.IntervalType.Break, s.Pause, "");
            Check(sim._impactDamage == s.Impact && rhythm[0].Type == SimData.WeaponSharedSimulationData.IntervalType.Shoot && rhythm[1].Min == s.Pause, s.Id + ": numbers not taken");
            return p;
        }

        private static ArmourItem PrepareTank(ArmourSpec s, ArmourContent c, TierContent t)
        {
            var v = VehicleClone(DornVehicle, s.Vehicle, s.Hp);
            var vv = Get<VehicleData>(DornVehicle);
            CheckOwn(s.Vehicle, (v.SimulationData, vv.SimulationData, "simulation data"));
            var sim = v.SimulationData;
            sim.MotionSpeed = s.Speed;
            sim.BodyLength = s.Length;
            sim.BodyWidth = s.Width;
            v.FallbackColliderSize = new UnityEngine.Vector3(s.Width, 3f, s.Length);
            v.FallbackColliderCenter = new UnityEngine.Vector3(0f, 1.6f, 0f);
            v.HoveredWidth = v.HoveredHeight = s.Length + 2.5f;

            List<WeaponData> mounts = Mounts(v), theirs = Mounts(vv);
            Check(mounts.Count == 8 && theirs.Count == 8, $"{DornVehicle}: {mounts.Count} mounts, expected 8");
            var muzzles = new List<ModelSwap.Muzzle>();
            var used = new HashSet<string>();
            for (int i = 0; i < mounts.Count; i++)
            {
                var m = mounts[i];
                CheckOwn(s.Vehicle, (m, theirs[i], $"mount {i}"), (m.SimulationData, theirs[i].SimulationData, $"mount {i} simulation data"));
                string point = m.EffectBones != null && m.EffectBones.Count > 0 ? m.EffectBones[0] : null;
                var gun = Array.Find(s.Guns, g => g.Mount == point);
                m.SimulationData.Enabled = gun != null;
                if (gun == null) continue;
                Check(used.Add(point), $"{s.Vehicle}: two mounts fire from {point}");
                m.WeaponSharedData = c.Weapons.TryGetValue(gun.Weapon, out var own) ? own : Get<WeaponSharedData>(gun.Weapon);
                if (gun.Arc >= 0) m.SimulationData.AimLeftAngle = m.SimulationData.AimRightAngle = gun.Arc;
                if (gun.Quiet) NoRecoil(m, s.Vehicle);
                if (!ModelSwap.MuzzlesOn) continue;
                var muzzle = new ModelSwap.Muzzle { Point = gun.Point, Follow = gun.Follow, Stand = gun.Mount };
                Check(m.EffectBones.Pointer != theirs[i].EffectBones.Pointer, $"{s.Vehicle}: mount {i} shares its effect points with vanilla");
                m.EffectBones[0] = muzzle.Path;
                muzzles.Add(muzzle);
            }
            Check(used.Count == s.Guns.Length, $"{s.Vehicle}: {used.Count} of {s.Guns.Length} guns mounted");
            if (muzzles.Count > 0) ModelSwap.Muzzles[s.Vehicle] = muzzles;

            var u = VehicleUnit(DornSource, s.Unit, v, s.Upkeep, s.Rating, TypeRef<Tag.Set_HeavyVehicles>());
            CheckOwnUnitLists(u, DornSource);
            CheckOwn(s.Unit, (u.SimulationData, Get<UnitData>(DornSource).SimulationData, "unit simulation data"));
            u.SimulationData._armor = s.Armour;
            u.SimulationData._rangedCombatRange = s.Combat;   // the Dorn's 50 would keep the Hellhound out of its own reach
            ClearOverride(u.SimulationData._skirmishOverrides, "OVERRIDE_KEY_RangedCombatRange", isFloat: true);
            // the Dorn's one upgrade slot is the Oppressor cannon's special shot
            RemoveAll(u.UnitySystemData, i => i?.TryCast<UpgradeSlotsData>() != null);
            var pop = Find<PopulationCostOptionData>(u.UnitySystemData) ?? throw new InvalidOperationException(s.Unit + " has no population cost");
            CheckOwn(s.Unit, (pop, Find<PopulationCostOptionData>(Get<UnitData>(DornSource).UnitySystemData), "population cost"),
                (pop.SimulationData, Find<PopulationCostOptionData>(Get<UnitData>(DornSource).UnitySystemData).SimulationData, "population simulation data"));
            pop.SimulationData._amount = s.Population;
            var ui = Find<UIEntityData>(u.UnitySystemData) ?? throw new InvalidOperationException(s.Unit + " has no UIEntityData");
            CheckOwn(s.Unit, (ui, Find<UIEntityData>(Get<UnitData>(DornSource).UnitySystemData), "UIEntityData"));
            OwnText(ui, s.Unit);
            ui.LocaKeyRoleOverride = s.Unit;   // -> id_role
            ui._cachedLocaKeyRole = null;
            ui.MainIcon = s.MainIcon;
            ui.HealthBarVerticalOffset = s.BarHeight;

            var option = VehicleOption(DornSource, u, s.Seconds, s.Requisition, s.Power);
            AbstractConditionConfigData gate = s.Tier3 ? ResearchGate(t.ResArmoured, onlyWhenFailing: true) : StructureGate(t.Tactica, onlyWhenFailing: true);
            gate.Id = StableId(s.Unit + "/tier");
            Conds(option.Conditions, s.Unit + " option").Add(gate);
            if (s.Limit > 0) AddUnitLimit(option, u, s.Limit, IgText.BasiliskLimitKey);
            var item = new ArmourItem { Spec = s, Vehicle = v, Unit = u, Option = option, Host = s.Tier3 ? t.Arm : t.Mech };
            ValidateTank(item);
            return item;
        }

        /// <summary>Takes the shoot trigger out of the mount's animator names; the game skips an empty one (AnimatorVisualWeaponAnimationModule.StartAttack
        /// 00BA1F30). Looks only, so a failure is no reason to lose the vehicle.</summary>
        private static void NoRecoil(WeaponData mount, string owner)
        {
            try
            {
                var names = mount.AnimCtrl;   // a boxed copy of the struct
                string aim = names.AimH;
                names.Shoot = "";
                mount.AnimCtrl = names;
                Check(mount.AnimCtrl.Shoot == "" && mount.AnimCtrl.AimH == aim, "it did not read back");
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"{owner}: its gun keeps the Rogal Dorn's recoil: {e.Message}"); }
        }

        private static void ValidateTank(ArmourItem i)
        {
            var s = i.Spec;
            Check(i.Vehicle.SimulationData._maxHealth == s.Hp && i.Vehicle.SimulationData.MotionSpeed == s.Speed && i.Unit.Vehicles[0].Vehicle?.Pointer == i.Vehicle.Pointer, s.Unit + ": vehicle");
            Check(Mounts(i.Vehicle).Count(m => m.SimulationData.Enabled) == s.Guns.Length && Mounts(i.Vehicle).Any(m => m.SimulationData.Enabled && m.WeaponSharedData.MainWeapon), s.Unit + ": guns, or none is the main one");
            Check(Mounts(i.Vehicle).All(m => !m.SimulationData.Enabled || (m.WeaponSharedData.Extensions & WeaponExtensionType.Triggerable) == 0), s.Unit + ": a gun waits for an ability it does not have");
            Check(i.Unit.SimulationData._armor == s.Armour && i.Unit.SimulationData._rangedCombatRange == s.Combat && i.Unit.SpawnlordTags.Count == 0 && Find<UpgradeSlotsData>(i.Unit.UnitySystemData) == null
                  && Find<PopulationCostOptionData>(i.Unit.UnitySystemData).SimulationData._amount == s.Population, s.Unit + ": armour, combat range, tags, slots or population");
            var o = i.Option.SimulationData;
            Check(i.Option.Unit?.Pointer == i.Unit.Pointer && o._buildTime == s.Seconds && CostOf(o._buildCost, ResourceType.Requisition) == s.Requisition
                  && CostOf(o._buildCost, ResourceType.Power) == s.Power && CondCount(i.Option.Conditions) == (s.Limit > 0 ? 2 : 1), s.Unit + " option: unit, time, cost or conditions");
        }

        /// <summary>Weapons, vehicles, units, before the buildings that name them (RegisterTiers). What fails leaves its unregistered host.</summary>
        private static void RegisterArmour(ArmourContent c)
        {
            var bad = new HashSet<string>();
            foreach (var (id, w) in c.Weapons)
            {
                try
                {
                    if (c.Shells.TryGetValue(id, out var shell)) Register(shell);
                    Register(w);
                    if (shell != null) CheckShellSim(id);
                }
                catch (Exception e) { bad.Add(id); Plugin.Logger.LogError($"{id} could not be registered: {e}"); }
            }
            foreach (var item in c.Items.ToList())
            {
                try
                {
                    Check(!item.Spec.Guns.Any(g => bad.Contains(g.Weapon)), "one of its weapons is missing");
                    Register(item.Vehicle);
                    Register(item.Unit);
                    CheckTankSim(item.Spec);
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogError($"{item.Spec.Unit} could not be registered; left out: {e}");
                    DropTank(item);
                    c.Items.Remove(item);
                }
            }
        }

        /// <summary>The simulation has the gun's own shell with our numbers (throws).</summary>
        private static void CheckShellSim(string weapon)
        {
            var s = Array.Find(ArmourShells, x => x.Weapon == weapon);
            WeaponSharedSimulationData w = null;
            SimData.ProjectileSimulationData p = null;
            Check(AbstractSimulationData<WeaponSharedSimulationData>.TryGetEntry(weapon, out w) && w?.ProjectileIdentifier == s.Id && (w.BurstInterval?.Count ?? 0) == 2, $"{weapon}: shoots {w?.ProjectileIdentifier}, {w?.BurstInterval?.Count} intervals");
            Check(AbstractSimulationData<SimData.ProjectileSimulationData>.TryGetEntry(s.Id, out p) && p != null && p.ImpactDamage == s.Impact && p.BlastDamage == s.Blast && p.ImpactRadius == s.Radius && p.ArmorPenetration == s.Penetration,
                $"{s.Id}: impact {p?.ImpactDamage}, blast {p?.BlastDamage} within {p?.ImpactRadius}, penetration {p?.ArmorPenetration}");
        }

        private static void DropTank(ArmourItem item)
        {
            RemoveAll(item.Host.UnitySystemData, x => x != null && x.Pointer == item.Option.Pointer);
            Check(Find<UnitBuildOptionData>(item.Host.UnitySystemData, o => o.Pointer == item.Option.Pointer) == null, $"{item.Host.Identifier} still builds {item.Spec.Unit}");
        }

        /// <summary>What the simulation made of it (throws).</summary>
        private static void CheckTankSim(ArmourSpec s)
        {
            VehicleSimulationData v = null;
            Check(AbstractSimulationData<VehicleSimulationData>.TryGetEntry(s.Vehicle, out v) && v != null && v._maxHealth == s.Hp && v.MotionSpeed == s.Speed && v.BodyLength == s.Length,
                $"{s.Vehicle}: sim health {v?._maxHealth}, speed {v?.MotionSpeed}, length {v?.BodyLength}");
            UnitSimulationData u = null;
            Check(AbstractSimulationData<UnitSimulationData>.TryGetEntry(s.Unit, out u) && u != null, s.Unit + " has no simulation data");
            string vehicle = u.Vehicles != null && u.Vehicles.Length > 0 ? u.Vehicles[0]?.VehicleDataIdentifier : null;
            Check(u.Faction == F.ImperialGuard && vehicle == s.Vehicle && u._armor == s.Armour && u._rangedCombatRange == s.Combat && u.RatingForSkirmish == s.Rating && u._requisitionUpkeep == s.Upkeep,
                $"{s.Unit}: faction {u.Faction}, vehicle {vehicle}, armour {u._armor}, combat range {u._rangedCombatRange}, rating {u.RatingForSkirmish}, upkeep {u._requisitionUpkeep}");
            foreach (var g in s.Guns)
            {
                WeaponSharedSimulationData w = null;
                Check(AbstractSimulationData<WeaponSharedSimulationData>.TryGetEntry(g.Weapon, out w) && w != null, $"{s.Unit}: {g.Weapon} has no simulation data");
            }
        }

        private static void PublishArmour(ArmourContent c)
        {
            foreach (var item in c.Items)
            {
                Buildable.Add(item.Spec.Unit);
                ArmourUnits.Add(item.Spec.Unit);
            }
        }

        /// <summary>The registered result: what the buildings offer and what each option asks for (part of SelfTest).</summary>
        private static void SelfTestArmour(List<string> problems)
        {
            foreach (var shell in ArmourShells)
                try { CheckShellSim(shell.Weapon); }
                catch (Exception e) { problems.Add(e.Message); }
            foreach (var s in ArmourSpecs)
            {
                if (!ArmourUnits.Contains(s.Unit)) { problems.Add(s.Unit + " is not in the content"); continue; }
                string host = s.Tier3 ? ArmCommand : MechCommand;
                var o = Find<UnitBuildOptionData>(Get<StructureData>(host).UnitySystemData, x => x.Unit?._identifier == s.Unit)?.SimulationData;
                int conditions = o?.Conditions?.Length ?? 0;
                bool gate = conditions > 0 && (s.Tier3 ? o.Conditions[0]?.TryCast<SimCond.HasResearchFulfilledConfigSimulationData>()?.ResearchIdentifier == ResArmoured
                                                       : o.Conditions[0]?.TryCast<SimCond.HasStructureConditionSimulationData>()?.StructureIdentifier == TacticaControl);
                bool limit = s.Limit == 0 ? conditions == 1 : conditions == 2 && o.Conditions[1]?.TryCast<SimCond.HasUnitAmountConditionSimulationData>() is { } l && l.UnitIdentifier == s.Unit && l.Amount == s.Limit;
                if (o?.UnitIdentifier != s.Unit || !gate || !limit) problems.Add($"{host} option: unit {o?.UnitIdentifier}, {conditions} conditions, gate {gate}, limit {limit}");
                if (!Buildable.Contains(s.Unit)) problems.Add(s.Unit + " missing from the whitelist");
                try { CheckTankSim(s); }
                catch (Exception e) { problems.Add(e.Message); }
                foreach (string part in new[] { "_name", "_description", "_role" }) if (string.IsNullOrEmpty(IgText.Text(s.Unit + part))) problems.Add("no text for " + s.Unit + part);
            }
        }

        /// <summary>After every Register: units and buildings with a converted model show a card drawn from it. Interface data only.</summary>
        private static void DressCards()
        {
            if (!Cards.On) return;
            void Dress(UIEntityData ui, string model, bool building)
            {
                if (ui == null || VanillaUis.Contains(ui.Pointer)) return;
                ui.CardIdentifier = Cards.Key(model, building ? "icon" : "tall", ui.CardIdentifier);
                if (!building) ui.CardSquareIdentifier = Cards.Key(model, "square", ui.CardSquareIdentifier);
            }
            foreach (var (type, id) in OwnObjects)
            {
                try
                {
                    if (type == nameof(UnitData))
                    {
                        string model = id == Kasrkin ? "kasrkin" : id == Sharpshooters ? "sharpshooter" : id == Commissar ? "commissar" : Array.Find(ArmourSpecs, s => s.Unit == id)?.Model;
                        if (model != null) Dress(Find<UIEntityData>(Get<UnitData>(id).UnitySystemData), model, building: false);
                    }
                    else if (type == nameof(StructureData))
                    {
                        string model = BuildingModel(id);
                        if (model != null) Dress(Find<UIEntityData>(Get<StructureData>(id).UnitySystemData), model, building: true);
                    }
                    else if (type == nameof(ConstructionOptionData))
                    {
                        var o = Get<ConstructionOptionData>(id);
                        string model = BuildingModel(o._previewStructure?._identifier);
                        if (model != null) o.CardIdentifier = Cards.Key(model, "icon", o.CardIdentifier);
                    }
                }
                catch (Exception e) { Plugin.Logger.LogError($"{id}: its card stays the game's: {e.Message}"); }
            }
        }

        private static string BuildingModel(string id) =>
            id == Barracks ? "infantry_command" : id == TacticaControl ? "tactica_control" : id == MechCommand ? "mechanized_command" : id == ArmCommand ? "armoured_command"
            : id == Generator ? "plasma_generator" : id == ListeningPosts[0] ? "vox_relay_1" : id == ListeningPosts[1] ? "vox_relay_2" : id == ListeningPosts[2] ? "vox_relay_3"
            : id == ValkyriePad ? "landing_pad" : null;
    }
}
