using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Resources;
using KingArt.Data;
using F = KingArt.BattleLib.Config.Faction;
using Object = UnityEngine.Object;
using SimAct = KingArt.BattleLib.Data.Actions;
using Tag = KingArt.BattleLib.Public.Tag;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.3: the Scout Sentinel's weapon swap (build 7087, research notes m23, final recipe section 5). The pattern
    /// of every vanilla single-vehicle weapon swap: a Loadout slot whose three upgrades convert the unit into the variant
    /// that carries the weapon (ConvertUnit). Two vehicle clones (1300 HP), two unit clones, three upgrades; every variant
    /// pre-installs its own upgrade with IgnoreUpgradeActions, so spawning does not convert. Colours stay Cadian: battle
    /// materials key on the painter archetype imp_sentinel, which every clone keeps.
    /// Runs inside the M2.2 tier isolation (PrepareTiers, RegisterTierLeaves) with its own: a failure leaves the Sentinel
    /// with its multi-laser only. The Sentinel's slot layout changes: M2.2-era saves holding a Scout Sentinel are not
    /// supported after M2.3.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string SentinelMissileVehicle = "imp_sentinel_missile_skm", SentinelPlasmaVehicle = "imp_sentinel_plasmacannon_skm";
        internal const string SentinelMissile = "unit_imp_sentinel_missile_skm", SentinelPlasma = "unit_imp_sentinel_plasmacannon_skm";
        internal const string UpgSentinelMulti = "upg_imp_sentinel_multilaser", UpgSentinelMissile = "upg_imp_sentinel_missilelauncher",
                              UpgSentinelPlasma = "upg_imp_sentinel_plasmacannon";

        /// <summary>Fallback switch: false gives no swap (the Sentinel keeps its multi-laser).</summary>
        internal static bool SentinelSwap = true;
        internal static bool SentinelSwapReady { get; private set; }

        private sealed class SwapContent
        {
            internal VehicleData MissileVehicle, PlasmaVehicle;
            internal UnitData Missile, Plasma;
            internal UpgradeData MultiUpg, MissileUpg, PlasmaUpg;
            internal UpgradeSlotsData SentinelSlot;  // added to t.Sentinel last
        }

        private static SwapContent PrepareSentinelSwap(TierContent t)
        {
            var s = new SwapContent();
            s.MissileVehicle = VehicleClone("imp_sentinel_missile", SentinelMissileVehicle, 1300);
            s.PlasmaVehicle = VehicleClone("imp_sentinel_plasmacannon", SentinelPlasmaVehicle, 1300);
            s.Missile = VehicleUnit("unit_imp_sentinel_missile", SentinelMissile, s.MissileVehicle, 28f, SentinelRating, TypeRef<Tag.Role_AntiVehicle>());
            s.Plasma = VehicleUnit("unit_imp_sentinel_plasmacannon", SentinelPlasma, s.PlasmaVehicle, 28f, SentinelRating,
                TypeRef<Tag.Type_Vehicle>(), TypeRef<Tag.Type_Walker>(), TypeRef<Tag.Role_AntiVehicle>(), TypeRef<Tag.Phase_Mid>());
            s.Plasma.SimulationData._rating = 15;  // [P] vanilla 0
            s.MultiUpg = SwapUpgrade(UpgSentinelMulti, t.Sentinel, "multilaser", Costs((ResourceType.Requisition, 40f)));
            s.MissileUpg = SwapUpgrade(UpgSentinelMissile, s.Missile, "missilelauncher", Costs((ResourceType.Requisition, 60f), (ResourceType.Power, 10f)));
            s.PlasmaUpg = SwapUpgrade(UpgSentinelPlasma, s.Plasma, "plasmacannon", Costs((ResourceType.Requisition, 80f), (ResourceType.Power, 15f)));
            var all = new[] { s.MultiUpg, s.MissileUpg, s.PlasmaUpg };
            s.Missile.UnitySystemData.Add(LoadoutSlot(SentinelMissile, s.MissileUpg, all));
            s.Plasma.UnitySystemData.Add(LoadoutSlot(SentinelPlasma, s.PlasmaUpg, all));
            s.SentinelSlot = LoadoutSlot(Sentinel, s.MultiUpg, all);
            ValidateSwap(s, t);  // throws before t.Sentinel is touched
            t.Sentinel.UnitySystemData.Add(s.SentinelSlot);
            return s;
        }

        /// <summary>A swap upgrade from the Ironstrider's (one ConvertUnit effect, nothing else), converting into the target.</summary>
        private static UpgradeData SwapUpgrade(string id, UnitData target, string icon, Il2CppStructArray<ResourceCost> cost)
        {
            var u = Copy<UpgradeData>("upg_adm_ironstrider_cognislas", id);
            var sim = u.SimulationData;
            sim.Faction = F.ImperialGuard;
            sim.SlotTag = "equipment";
            sim._upgradeTime = 15f;
            sim._upgradeCost = cost;
            sim.Removable = false;
            sim._cachedCombinedUpgradeCosts = null;
            u.LocaKeyNameOverride = "";  // keys = id + "_name"/"_description" (0117E400/0117E510), in IgText
            u.LocaKeyDescriptionOverride = "";
            u.Icon = "UpgradeIconsAtlas$$Icon_upg_imp_sentinel_" + icon;  // non-wide, as the Ironstrider's
            u.DisplayName = id;  // editor only
            var fx = u.UpgradeEffects?._list;
            Check(fx != null && fx.Count == 1 && (u.RevertEffects?._list?.Count ?? 0) == 0 && (u.PauseUpgradeConditions?._list?.Count ?? 0) == 0
                  && (u.TransferableFromUpgrades?.Count ?? 0) == 0 && (u.InterchangeableWithUpgrades?.Count ?? 0) == 0, "upg_adm_ironstrider_cognislas changed shape");
            var convert = fx[0].TryCast<ConvertUnitActionConfigData>() ?? throw new InvalidOperationException("cognislas: no ConvertUnit");
            convert.UnitData = target;  // -> sim.UnitIdentifier at Register (01164650), no lookup
            convert.KeepAttachment = false;
            convert.Id = StableId(id + "/convert");
            return u;
        }

        /// <summary>A Loadout slot holder from an unregistered copy of the Deff Dread's (one Loadout equipment slot), with
        /// the given options and pre-install; IgnoreUpgradeActions as the Ironstrider, so the pre-install does not convert
        /// at spawn.</summary>
        private static UpgradeSlotsData LoadoutSlot(string ownerId, UpgradeData installed, UpgradeData[] options)
        {
            var donor = Object.Instantiate(Get<UnitData>("unit_ork_deffdread_bigshoota_default").Cast<Object>()).Cast<UnitData>();
            var data = Find<UpgradeSlotsData>(donor.UnitySystemData) ?? throw new InvalidOperationException("deff dread: no upgrade slots");
            var slots = data.UpgradeSlots?._list;
            Check(slots != null && slots.Count == 1, "deff dread: expected one slot");
            var slot = slots[0];
            Check(slot.SlotTag == "equipment" && slot.SlotType == UpgradeSlotType.Loadout, "deff dread: not a Loadout equipment slot");
            var opts = slot.AvailableUpgradeOptions?._list;
            Check(opts != null && opts.Count >= options.Length, "deff dread: too few options");
            while (opts.Count > options.Length) opts.RemoveAt(opts.Count - 1);
            for (int i = 0; i < options.Length; i++)
            {
                Check(opts[i].SimulationData != null && (opts[i].UpgradeConditions?._list?.Count ?? 0) == 0, "deff dread: option shape");
                opts[i].Upgrade = options[i];  // -> sim.UpgradeDataIdentifier (01178420)
            }
            slot.PreInstalledUpgradeData = installed;
            slot.IgnoreUpgradeActions = true;
            data.Id = StableId(ownerId + "/loadout");
            return data;
        }

        /// <summary>Throws (no swap) unless the clones have the intended shape and the vanilla objects are untouched.</summary>
        private static void ValidateSwap(SwapContent s, TierContent t)
        {
            var order = new[] { s.MultiUpg.Pointer, s.MissileUpg.Pointer, s.PlasmaUpg.Pointer };
            foreach (var (unit, vehicle, upgrade, holder) in new[]
                     {
                         (s.Missile, s.MissileVehicle, s.MissileUpg, (UpgradeSlotsData)null),
                         (s.Plasma, s.PlasmaVehicle, s.PlasmaUpg, (UpgradeSlotsData)null),
                         (t.Sentinel, (VehicleData)null, s.MultiUpg, s.SentinelSlot),
                     })
            {
                string id = unit.Identifier;
                if (vehicle != null) Check(unit.Vehicles[0].Vehicle?.Pointer == vehicle.Pointer, id + " does not use its vehicle clone");
                Check(unit.SpawnlordTags.Count == 0, id + " keeps spawnlord tags");
                int holders = 0;
                UpgradeSlotsData data = holder;
                foreach (var item in Items(unit.UnitySystemData))
                {
                    var d = item?.TryCast<UpgradeSlotsData>();
                    if (d == null) continue;
                    holders++;
                    data = d;
                }
                Check(holder == null ? holders == 1 : holders == 0, $"{id}: {holders} upgrade slot holders");
                var slot = data.UpgradeSlots._list[0];
                var opts = slot.AvailableUpgradeOptions._list;
                bool ok = slot.PreInstalledUpgradeData?.Pointer == upgrade.Pointer && opts.Count == 3;
                for (int i = 0; ok && i < 3; i++) ok = opts[i]?.Upgrade?.Pointer == order[i];
                Check(ok, id + ": Loadout pre-install or options");
            }
            foreach (var (upgrade, target) in new[] { (s.MultiUpg, t.Sentinel), (s.MissileUpg, s.Missile), (s.PlasmaUpg, s.Plasma) })
                Check(FirstEffect<ConvertUnitActionConfigData>(upgrade)?.UnitData?.Pointer == target.Pointer, upgrade.Identifier + " converts into the wrong unit");

            // the vanilla objects are untouched
            Check(FirstEffect<ConvertUnitActionConfigData>(Get<UpgradeData>("upg_adm_ironstrider_cognislas"))?.UnitData?._identifier == "unit_adm_ironstrider_cognislas",
                "upg_adm_ironstrider_cognislas no longer converts into its Ironstrider");
            var dread = Find<UpgradeSlotsData>(Get<UnitData>("unit_ork_deffdread_bigshoota_default").UnitySystemData)?.UpgradeSlots?._list;
            bool dreadOk = dread != null && dread.Count == 1 && dread[0].PreInstalledUpgradeData == null && dread[0].AvailableUpgradeOptions?._list?.Count == 4;
            for (int i = 0; dreadOk && i < 4; i++) dreadOk = (dread[0].AvailableUpgradeOptions._list[i]?.Upgrade?._identifier ?? "").StartsWith("upg_ork_deffdread_");
            Check(dreadOk, "unit_ork_deffdread_bigshoota_default: its slot changed");
            foreach (var (src, vehicle) in new[] { ("unit_imp_sentinel_multilas_default", SentinelVehicleSource), ("unit_imp_sentinel_missile", "imp_sentinel_missile"),
                                                   ("unit_imp_sentinel_plasmacannon", "imp_sentinel_plasmacannon") })
            {
                var v = Get<UnitData>(src);
                Check(Find<UpgradeSlotsData>(v.UnitySystemData) == null && v.Vehicles != null && v.Vehicles.Count == 1 && v.Vehicles[0]?.Vehicle?.Identifier == vehicle,
                    src + ": the vanilla unit changed");
            }
        }

        /// <summary>Registers the swap's own objects and checks their simulation side; false (logged) on any failure.
        /// Whatever got registered then stays unused: the variants are in no build option, the upgrades in no whitelist.</summary>
        private static bool RegisterSwap(SwapContent s)
        {
            try
            {
                Register(s.MissileVehicle);
                Register(s.PlasmaVehicle);
                Register(s.Missile);
                Register(s.Plasma);
                Register(s.MultiUpg);
                Register(s.MissileUpg);
                Register(s.PlasmaUpg);
                CheckSwapSim(s);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Scout Sentinel weapon swap could not be registered; the Sentinel keeps its multi-laser only: " + e);
                return false;
            }
        }

        private static void CheckSwapSim(SwapContent s)
        {
            foreach (var id in new[] { SentinelMissileVehicle, SentinelPlasmaVehicle })
            {
                VehicleSimulationData v = null;
                Check(AbstractSimulationData<VehicleSimulationData>.TryGetEntry(id, out v) && v != null && v._maxHealth == 1300, id + ": max health");
            }
            foreach (var (id, vehicle, upgrade) in new[] { (SentinelMissile, SentinelMissileVehicle, UpgSentinelMissile), (SentinelPlasma, SentinelPlasmaVehicle, UpgSentinelPlasma) })
            {
                UnitSimulationData u = null;
                Check(AbstractSimulationData<UnitSimulationData>.TryGetEntry(id, out u) && u != null, id + " has no simulation data");
                string simVehicle = u.Vehicles != null && u.Vehicles.Length > 0 ? u.Vehicles[0]?.VehicleDataIdentifier : null;
                Check(u.Faction == F.ImperialGuard && simVehicle == vehicle && u.RatingForSkirmish == SentinelRating && u._requisitionUpkeep == 28f,
                    $"{id}: faction {u.Faction}, vehicle {simVehicle}, rating {u.RatingForSkirmish}, upkeep {u._requisitionUpkeep}");
                CheckLoadoutSim(Get<UnitData>(id), upgrade);
            }
            foreach (var (id, target) in new[] { (UpgSentinelMulti, Sentinel), (UpgSentinelMissile, SentinelMissile), (UpgSentinelPlasma, SentinelPlasma) })
            {
                UpgradeSimulationData u = null;
                Check(AbstractSimulationData<UpgradeSimulationData>.TryGetEntry(id, out u) && u != null, id + " has no simulation data");
                string into = (u.UpgradeEffects?.Length ?? 0) == 1 ? u.UpgradeEffects[0]?.TryCast<SimAct.ConvertUnitActionConfigSimulationData>()?.UnitIdentifier : null;
                Check(u.Faction == F.ImperialGuard && u.SlotTag == "equipment" && into == target, $"{id}: faction {u.Faction}, tag {u.SlotTag}, converts into {into}");
            }
        }

        /// <summary>The simulation side of a unit's Loadout slot (throws on a mismatch).</summary>
        private static void CheckLoadoutSim(UnitData unit, string installed)
        {
            var slots = Find<UpgradeSlotsData>(unit.UnitySystemData)?.SimulationData?.UpgradeSlots;
            Check(slots != null && slots.Length == 1, unit.Identifier + ": expected one simulation upgrade slot");
            var s = slots[0];
            var opts = new List<string>();
            for (int i = 0; s.AvailableUpgradeOptions != null && i < s.AvailableUpgradeOptions.Count; i++) opts.Add(s.AvailableUpgradeOptions[i]?.UpgradeDataIdentifier);
            Check(s.SlotTag == "equipment" && s.SlotType == UpgradeSlotType.Loadout && s.PreInstalledUpgradeIdentifier == installed && s.IgnoreUpgradeActions
                  && string.Join(",", opts) == $"{UpgSentinelMulti},{UpgSentinelMissile},{UpgSentinelPlasma}",
                $"{unit.Identifier}: slot {s.SlotTag} {s.SlotType}, pre-install {s.PreInstalledUpgradeIdentifier}, options [{string.Join(", ", opts)}]");
        }

        /// <summary>After a failed RegisterSwap: the Sentinel (still unregistered) loses its Loadout slot again.</summary>
        private static void DropSwap(TierContent t)
        {
            var slot = t.Swap.SentinelSlot;
            RemoveAll(t.Sentinel.UnitySystemData, i => i != null && i.Pointer == slot.Pointer);
            Check(Find<UpgradeSlotsData>(t.Sentinel.UnitySystemData) == null, Sentinel + " keeps the weapon swap slot");
            t.Swap = null;
        }
    }
}
