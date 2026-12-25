using System;
using System.Collections.Generic;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Resources;
using KingArt.Data;
using F = KingArt.BattleLib.Config.Faction;
using SimAct = KingArt.BattleLib.Data.Actions;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.6 part D (build 7087, research notes m26, final recipe section 7): the Rogal Dorn's Loadout cell "weapon" with
    /// the Oppressor and Castigator patterns, the Tech-Archeologist's single-vehicle pattern: each option replaces the member's
    /// VehicleData inside the same unit (UnitSystem.ReplaceVehicle 032A06C0), so the M2.2 limit of 2 on the one unit id stays
    /// exact. The Castigator vehicle clone has the co-axial autocannon off and the hull gatling on a clone (5250 per minute, its
    /// skirmish overrides cleared); the Oppressor option points back at the Dorn's own vehicle (IgTiers.DornHull). Inside
    /// the M2.2 tiers with its own isolation, as the Sentinel swap: a failure leaves the Dorn as in M2.2.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string WpnCastigator = "wpn_imp_rogaldorntank_castigatorgatling_skm", CastigatorVehicle = "imp_rogaldorntank_castigator_skm",
            UpgOppressor = "upg_imp_rogaldorn_oppressor_skm", UpgCastigator = "upg_imp_rogaldorn_castigator_skm";
        private const string DornVehicle = "imp_rogaldorntank_oppressor", DornSource = "unit_imp_rogaldorntank_oppressor_default",
            GatlingSource = "wpn_imp_rogaldorntank_castigatorgatling", CoaxSource = "wpn_imp_rogaldorntank_coxialautocannon",
            PhosphorUpgrade = "upg_adm_tchnoarchuniq_weapon_phosphorblaster", TechArch = "unit_adm_tchnoarchuniq_default";
        internal const float CastigatorDamage = 5250f;   // [P] per minute (vanilla 3500)
        /// <summary>Fallback switch: false gives the Dorn no Loadout (as in M2.2).</summary>
        internal const bool CastigatorOn = true;
        internal static bool CastigatorReady { get; private set; }

        private sealed class CastigatorContent
        {
            internal WeaponSharedData Gatling;
            internal VehicleData Vehicle;
            internal UpgradeData Oppressor, Castigator;
            internal UpgradeSlotData Slot;   // added to t.Dorn last
        }

        private static CastigatorContent PrepareCastigator(TierContent t)
        {
            Check(t.DornVehicle != null, "the Dorn has no vehicle of its own to come back to");
            string vanilla = VanillaDornPrint();
            var c = new CastigatorContent();
            // the gatling clone: no AoE bit (extensions 8233 [V]); both skirmish overrides would win over our numbers
            c.Gatling = WeaponClone(GatlingSource, WpnCastigator, CastigatorDamage, 5);
            var vg = Get<WeaponSharedData>(GatlingSource);
            CheckOwn(WpnCastigator, (c.Gatling._skirmishOverrides, vg._skirmishOverrides, "override collection"),
                (c.Gatling._skirmishOverrides?._serializedOverrideEntries, vg._skirmishOverrides?._serializedOverrideEntries, "override entries"));
            ClearOverride(c.Gatling._skirmishOverrides, "OVERRIDE_KEY_Damage", isFloat: true);
            ClearOverride(c.Gatling._skirmishOverrides, "OVERRIDE_KEY_ArmorPenetration", isFloat: false);

            // the vehicle clone: every mount and its simulation data checked to be its own before the two writes
            c.Vehicle = VehicleClone(DornVehicle, CastigatorVehicle, DornHp);
            var mounts = Mounts(c.Vehicle);
            var vmounts = Mounts(Get<VehicleData>(DornVehicle));
            Check(mounts.Count == 8 && vmounts.Count == 8, $"{DornVehicle}: {mounts.Count} mounts, expected 8");
            var seen = new HashSet<IntPtr>();
            for (int i = 0; i < mounts.Count; i++)
            {
                CheckOwn(CastigatorVehicle, (mounts[i], vmounts[i], $"mount {i}"), (mounts[i].SimulationData, vmounts[i].SimulationData, $"mount {i} simulation data"));
                Check(seen.Add(mounts[i].Pointer) && mounts[i].SimulationData != null && seen.Add(mounts[i].SimulationData.Pointer), $"{CastigatorVehicle}: mount {i} listed twice");
            }
            var coax = mounts.FindAll(w => w.WeaponSharedData?._identifier == CoaxSource);
            var gat = mounts.FindAll(w => w.WeaponSharedData?._identifier == GatlingSource);
            Check(coax.Count == 1 && gat.Count == 1, $"{DornVehicle}: {coax.Count} co-axial and {gat.Count} gatling mounts, expected one each");
            coax[0].SimulationData.Enabled = false;                          // every other mount stays enabled
            gat[0].WeaponSharedData = c.Gatling;

            c.Oppressor = SwapVehicleUpgrade(UpgOppressor, t.DornVehicle, Costs((ResourceType.Requisition, 60f)), 15f,
                "UpgradeIconsAtlas$$Icon_abi_imp_rogaldorntank_cannon_attack");
            c.Castigator = SwapVehicleUpgrade(UpgCastigator, c.Vehicle, Costs((ResourceType.Requisition, 100f), (ResourceType.Power, 20f)), 20f,
                "UpgradeIconsAtlas$$Icon_upg_spm_dreadnoughtrdm_onsgatling");

            // the Loadout slot of an unregistered Tech-Archeologist copy, cut to the two options (each and its conditions its own)
            var slot = OwnSlot(DonorCopy<UnitData>(TechArch), TechArch, s => s.SlotTag == "weapon", "weapon");
            var opts = slot.AvailableUpgradeOptions?._list;
            Check(slot.SlotType == UpgradeSlotType.Loadout && opts != null && opts.Count == 4, TechArch + ": weapon slot shape");
            var vopts = new List<SlotUpgradeOptionData>();
            foreach (var vs in HeroSlots(Get<UnitData>(TechArch)))
                for (int i = 0; vs?.AvailableUpgradeOptions?._list != null && i < vs.AvailableUpgradeOptions._list.Count; i++) vopts.Add(vs.AvailableUpgradeOptions._list[i]);
            while (opts.Count > 2) opts.RemoveAt(opts.Count - 1);            // a class list
            for (int i = 0; i < 2; i++)
            {
                foreach (var vo in vopts)
                    CheckOwn(TechArch + " weapon option", (opts[i], vo, "option"), (opts[i].SimulationData, vo.SimulationData, "option simulation data"));
                Check(opts[i].SimulationData != null && CondCount(opts[i].UpgradeConditions) == 0, TechArch + ": weapon option shape");
            }
            opts[0].Upgrade = c.Oppressor;                                    // -> sim.UpgradeDataIdentifier (01178420)
            opts[1].Upgrade = c.Castigator;
            slot.PreInstalledUpgradeData = c.Oppressor;
            slot.IgnoreUpgradeActions = true;                                 // nothing is replaced at spawn (the M2.3 choice)
            c.Slot = slot;

            // the only write into M2.2's t.Dorn, undone if the vanilla print changed (D-E2)
            CheckOwnUnitLists(t.Dorn, DornSource);
            ValidateCastigator(c, t.DornVehicle);
            var slots = HeroSlots(t.Dorn);
            slots.Add(c.Slot);                                                // -> [ability: cannonshot, weapon: Loadout] (2 cells)
            try { CheckVanilla(vanilla, VanillaDornPrint(), "Castigator"); }
            catch { slots.RemoveAt(slots.Count - 1); throw; }
            return c;
        }

        private static List<WeaponData> Mounts(VehicleData v)
        {
            var l = new List<WeaponData>();
            foreach (var item in Items(v.UnitySystemData)) { var w = item?.TryCast<WeaponData>(); if (w != null) l.Add(w); }
            return l;
        }

        /// <summary>A Loadout option from the Tech-Archeologist's phosphor blaster (one ReplaceVehicleEnableDisableSubMeshes, live):
        /// replaces the member's vehicle with target. Its effect, lists and simulation data are checked to be its own first.</summary>
        private static UpgradeData SwapVehicleUpgrade(string id, VehicleData target, Il2CppStructArray<ResourceCost> cost, float seconds, string icon)
        {
            var u = Copy<UpgradeData>(PhosphorUpgrade, id);
            var v = Get<UpgradeData>(PhosphorUpgrade);
            var fx = u.UpgradeEffects?._list;
            var vfx = v.UpgradeEffects?._list;
            Check(fx != null && fx.Count == 1 && vfx != null && vfx.Count == 1, PhosphorUpgrade + " changed shape");
            var rv = fx[0].TryCast<ReplaceVehicleEnableDisableSubMeshesActionConfigData>() ?? throw new InvalidOperationException(PhosphorUpgrade + ": no ReplaceVehicle");
            CheckOwn(id + " vs " + PhosphorUpgrade, (u.SimulationData, v.SimulationData, "simulation data"), (u.UpgradeEffects, v.UpgradeEffects, "effect wrapper"),
                (fx, vfx, "effect list"), (rv, vfx[0], "effect"), (rv.SimulationData, vfx[0].TryCast<ReplaceVehicleEnableDisableSubMeshesActionConfigData>()?.SimulationData, "effect simulation data"),
                (u.InterchangeableWithUpgrades, v.InterchangeableWithUpgrades, "interchangeable list"), (u.TransferableFromUpgrades, v.TransferableFromUpgrades, "transferable list"));
            var sim = u.SimulationData;
            sim.Faction = F.ImperialGuard;                                    // SlotTag stays "weapon"
            sim._upgradeCost = cost;
            sim._upgradeTime = seconds;
            sim.Removable = false;
            sim._cachedCombinedUpgradeCosts = null;
            u.InterchangeableWithUpgrades?.Clear();                           // a Loadout slot needs neither (the M2.3 swap)
            u.TransferableFromUpgrades?.Clear();
            rv.Vehicle = target;                                              // -> sim VehicleIdentifier (01166270 writes only that)
            rv.SimulationData.SubMeshNamesToEnable = new Il2CppSystem.Collections.Generic.List<string>();    // the Dorn has no such objects [V]
            rv.SimulationData.SubMeshNamesToDisable = new Il2CppSystem.Collections.Generic.List<string>();
            rv.Id = StableId(id + "/replace");
            u.LocaKeyNameOverride = id;                                       // IgText keys id + "_name"/"_description"
            u.LocaKeyDescriptionOverride = id;
            u.Icon = icon;
            u.IsImageIcon = false;
            u.DisplayName = id;                                               // editor only
            return u;
        }

        private static void ValidateCastigator(CastigatorContent c, VehicleData dorn)
        {
            var g = c.Gatling;
            float fv;
            int iv;
            Check(g.Damage == CastigatorDamage && g.ArmorPenetration == 5 && ((int)g.Extensions & 0x40) == 0
                  && NoOverride(g._skirmishOverrides, "OVERRIDE_KEY_Damage") && NoOverride(g._skirmishOverrides, "OVERRIDE_KEY_ArmorPenetration")
                  && (g._skirmishOverrides == null || (!g._skirmishOverrides.TryGetFloatOverride("OVERRIDE_KEY_Damage", out fv)
                                                     && !g._skirmishOverrides.TryGetIntOverride("OVERRIDE_KEY_ArmorPenetration", out iv))),
                $"{WpnCastigator}: {g.Damage}, AP {g.ArmorPenetration}, extensions {(int)g.Extensions} or an override is left");
            var mounts = Mounts(c.Vehicle);
            int off = 0, ours = 0;
            foreach (var w in mounts)
            {
                if (!w.SimulationData.Enabled) { off++; Check(w.WeaponSharedData?._identifier == CoaxSource, $"{CastigatorVehicle}: {w.WeaponSharedData?._identifier} disabled"); }
                if (w.WeaponSharedData?.Pointer == g.Pointer) ours++;
                Check(w.WeaponSharedData?._identifier != GatlingSource, CastigatorVehicle + ": a vanilla gatling mount is left");
            }
            Check(mounts.Count == 8 && off == 1 && ours == 1 && c.Vehicle.SimulationData._maxHealth == DornHp, $"{CastigatorVehicle}: {mounts.Count} mounts, {off} off, {ours} on the clone");
            foreach (var (u, target, r, p, sec) in new[] { (c.Oppressor, dorn, 60f, 0f, 15f), (c.Castigator, c.Vehicle, 100f, 20f, 20f) })
            {
                var s = u.SimulationData;
                var rv = FirstEffect<ReplaceVehicleEnableDisableSubMeshesActionConfigData>(u);
                Check(s.Faction == F.ImperialGuard && s.SlotTag == "weapon" && !s.Removable && s._upgradeTime == sec && CostOf(s._upgradeCost, ResourceType.Requisition) == r
                      && CostOf(s._upgradeCost, ResourceType.Power) == p && (u.UpgradeEffects?._list?.Count ?? 0) == 1 && rv?.Vehicle?.Pointer == target.Pointer
                      && (rv.SimulationData.SubMeshNamesToEnable?.Count ?? 0) == 0 && (rv.SimulationData.SubMeshNamesToDisable?.Count ?? 0) == 0
                      && (u.InterchangeableWithUpgrades?.Count ?? 0) == 0 && (u.TransferableFromUpgrades?.Count ?? 0) == 0
                      && u.LocaKeyNameOverride == u.Identifier && u.LocaKeyDescriptionOverride == u.Identifier && !string.IsNullOrEmpty(u.Icon),
                    $"{u.Identifier}: faction {s.Faction}, tag {s.SlotTag}, cost, time, effect, lists or texts");
            }
            var opts = c.Slot.AvailableUpgradeOptions._list;
            Check(c.Slot.SlotTag == "weapon" && c.Slot.SlotType == UpgradeSlotType.Loadout && c.Slot.IgnoreUpgradeActions && c.Slot.PreInstalledUpgradeData?.Pointer == c.Oppressor.Pointer
                  && opts.Count == 2 && opts[0].Upgrade?.Pointer == c.Oppressor.Pointer && opts[1].Upgrade?.Pointer == c.Castigator.Pointer, "Castigator: Loadout slot");
        }

        /// <summary>The Dorn unit's slots, the vanilla vehicle's mounts, the gatling and its overrides, the phosphor blaster upgrade and
        /// the Tech-Archeologist's weapon slot (before/after).</summary>
        private static string VanillaDornPrint()
        {
            var sb = new StringBuilder();
            sb.Append("dorn slots:");
            foreach (var s in HeroSlots(Get<UnitData>(DornSource))) sb.Append(s?.SlotTag).Append('/').Append(s?.PreInstalledUpgradeData?._identifier).Append(',');
            sb.Append("\ndorn vehicle:");
            foreach (var w in Mounts(Get<VehicleData>(DornVehicle))) sb.Append(w.WeaponSharedData?._identifier).Append('/').Append(w.SimulationData?.Enabled).Append(',');
            var g = Get<WeaponSharedData>(GatlingSource);
            sb.Append("\ngatling:").Append(g.Damage).Append('/').Append(g.ArmorPenetration).Append('/').Append((int)g.Extensions);
            var e = g._skirmishOverrides?._serializedOverrideEntries;
            for (int i = 0; e != null && i < e.Length; i++) if (!string.IsNullOrEmpty(e[i])) sb.Append('|').Append(e[i]);
            var p = Get<UpgradeData>(PhosphorUpgrade);
            var rv = FirstEffect<ReplaceVehicleEnableDisableSubMeshesActionConfigData>(p);
            sb.Append("\nphosphor:").Append(rv?.Vehicle?._identifier).Append('/').Append(rv?.SimulationData?.SubMeshNamesToEnable?.Count).Append('/')
              .Append(rv?.SimulationData?.SubMeshNamesToDisable?.Count).Append('/').Append(p.SimulationData.Faction).Append('/').Append(p.SimulationData.SlotTag).Append('/')
              .Append(p.InterchangeableWithUpgrades?.Count ?? -1).Append('/').Append(p.TransferableFromUpgrades?.Count ?? -1).Append('/').Append(p.Icon);
            foreach (var s in HeroSlots(Get<UnitData>(TechArch)))
            {
                if (s?.SlotTag != "weapon") continue;
                sb.Append("\ntecharch weapon:").Append((int)s.SlotType).Append('/').Append(s.PreInstalledUpgradeData?._identifier).Append('/');
                for (int i = 0; s.AvailableUpgradeOptions?._list != null && i < s.AvailableUpgradeOptions._list.Count; i++)
                    sb.Append(s.AvailableUpgradeOptions._list[i]?.Upgrade?._identifier).Append(',');
            }
            return sb.ToString();
        }

        /// <summary>Gatling, vehicle, both upgrades; then their simulation side. False (logged) on any failure; RegisterTierLeaves then
        /// takes the slot out of the still unregistered Dorn (DropCastigator).</summary>
        private static bool RegisterCastigator(CastigatorContent c)
        {
            try
            {
                Register(c.Gatling);
                Register(c.Vehicle);
                Register(c.Oppressor);
                Register(c.Castigator);
                CheckCastigatorSim();
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Rogal Dorn Castigator (M2.6) could not be registered; the Dorn stays as in M2.2: " + e);
                return false;
            }
        }

        private static void CheckCastigatorSim()
        {
            WeaponSharedSimulationData w = null;
            float fv;
            int iv;
            Check(AbstractSimulationData<WeaponSharedSimulationData>.TryGetEntry(WpnCastigator, out w) && w != null && w._damage == CastigatorDamage && w._armorPenetration == 5
                  && (w._skirmishOverrides == null || (!w._skirmishOverrides.TryGetFloatOverride("OVERRIDE_KEY_Damage", out fv)
                                                     && !w._skirmishOverrides.TryGetIntOverride("OVERRIDE_KEY_ArmorPenetration", out iv))),
                $"{WpnCastigator}: sim {w?._damage}, AP {w?._armorPenetration} or an override");
            VehicleSimulationData v = null;
            Check(AbstractSimulationData<VehicleSimulationData>.TryGetEntry(CastigatorVehicle, out v) && v != null && v._maxHealth == DornHp, CastigatorVehicle + ": sim max health");
            foreach (var (id, vehicle) in new[] { (UpgOppressor, DornHull), (UpgCastigator, CastigatorVehicle) })
            {
                UpgradeSimulationData s = null;
                Check(AbstractSimulationData<UpgradeSimulationData>.TryGetEntry(id, out s) && s != null, id + " has no simulation data");
                string into = (s.UpgradeEffects?.Length ?? 0) == 1 ? s.UpgradeEffects[0]?.TryCast<SimAct.ReplaceVehicleEnableDisableSubMeshesActionConfigSimulationData>()?.VehicleIdentifier : null;
                Check(s.Faction == F.ImperialGuard && s.SlotTag == "weapon" && into == vehicle, $"{id}: faction {s.Faction}, tag {s.SlotTag}, vehicle {into}");
            }
        }

        /// <summary>After a failed RegisterCastigator: the (unregistered) Dorn loses the Loadout slot again (as DropSwap).</summary>
        private static void DropCastigator(TierContent t)
        {
            var slot = t.Castigator.Slot;
            var slots = HeroSlots(t.Dorn);
            for (int i = slots.Count - 1; i >= 0; i--) if (slots[i] != null && slots[i].Pointer == slot.Pointer) slots.RemoveAt(i);
            foreach (var s in HeroSlots(t.Dorn)) Check(s == null || s.Pointer != slot.Pointer, RogalDorn + " keeps the Castigator slot");
            t.Castigator = null;
        }

        private static void PublishCastigator(TierContent t)
        {
            if (t.Castigator == null) return;
            Upgrades.AddRange(new[] { UpgOppressor, UpgCastigator });       // the pre-install needs its whitelist entry (0335FCF0)
            CastigatorReady = true;
        }
    }
}
