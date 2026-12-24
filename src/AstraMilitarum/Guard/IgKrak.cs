using System;
using System.Text;
using KingArt.BattleLib.Data;
using KingArt.Data;
using SimAct = KingArt.BattleLib.Data.Actions;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.6 part F (build 7087, research notes m26, final recipe section 9): Krak Grenades for the Kasrkin, a pre-installed
    /// ability in a third slot (or in an own holder when the Kasrkin came without equipment slots): the Space Marine grenade throw
    /// (one sergeant throw, MemberAttackCount 1) with the Guard krak projectile at every target size (the vanilla projectile is
    /// referenced, never written). Built at Prepare; linked into the Kasrkin at Register time, after the wargear result
    /// (StripKasrkinSlots); its own isolation: a failure leaves the Kasrkin as in M2.4.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string AbiKrak = "abi_imp_kasrkin_krak_skm", UpgKrak = "upg_imp_kasrkin_krak_skm";
        private const string GrenadeThrow = "abi_spm_general_grenade_throw", KrakProjectile = "prjctl_imp_guardsman_grenadebarrage_krak",
            Intercessor = "unit_spm_intercessor_boltrifle_default";
        internal const string KrakIcon = "UpgradeIconsAtlas$$Icon_abi_spm_general_grenade_throw";
        internal const float KrakCooldown = 30f;   // [P] (vanilla 20)
        internal static bool KrakReady { get; private set; }
        /// <summary>The Krak slot is in the (unregistered) Kasrkin; CheckKasrkinSim accepts it then (K18).</summary>
        internal static bool KrakLinked { get; private set; }

        private sealed class KrakContent
        {
            internal MultiStepAbilityData Ability;
            internal UpgradeData Upgrade;
            internal UpgradeSlotData Slot;
            internal UpgradeSlotsData Holder;       // the intercessor copy's holder, for the NoSlots branch
            internal UpgradeSlotsData AddedTo;      // the Kasrkin's equipment holder that got the slot
            internal bool OwnHolderAdded;
        }

        private static KrakContent PrepareKrak()
        {
            string vanilla = VanillaKrakPrint();
            var k = new KrakContent();
            var a = k.Ability = Copy<AbstractAbilityData>(GrenadeThrow, AbiKrak).Cast<MultiStepAbilityData>();
            var va = Get<AbstractAbilityData>(GrenadeThrow).Cast<MultiStepAbilityData>();
            var steps = a.Steps?._list;
            var vsteps = va.Steps?._list;
            Check(steps != null && steps.Count == 1 && vsteps != null && vsteps.Count == 1, GrenadeThrow + ": expected one step");
            var step = steps[0];
            var vstep = vsteps[0];
            var acts = step.Actions?._list;
            var vacts = vstep.Actions?._list;
            var spawn = acts != null && acts.Count == 1 ? acts[0]?.TryCast<SpawnProjectileBySizeActionConfigData>() : null;
            var vspawn = vacts != null && vacts.Count == 1 ? vacts[0]?.TryCast<SpawnProjectileBySizeActionConfigData>() : null;
            Check(spawn != null && vspawn != null && spawn.Projectiles?.Count == 3 && vspawn.Projectiles?.Count == 3, GrenadeThrow + ": expected one SpawnProjectileBySize with 3 entries");
            CheckOwn(AbiKrak + " vs " + GrenadeThrow, (a.SimulationData, va.SimulationData, "simulation data"), (a.Steps, va.Steps, "step wrapper"), (steps, vsteps, "step list"),
                (step, vstep, "step"), (step.ConditionalAnimations, vstep.ConditionalAnimations, "conditional animation wrapper"),
                (step.ConditionalAnimations?._list, vstep.ConditionalAnimations?._list, "conditional animation list"), (step.Actions, vstep.Actions, "action wrapper"),
                (acts, vacts, "action list"), (spawn, vspawn, "action"), (spawn.Projectiles, vspawn.Projectiles, "projectile list"), (a.ShoutIdentifiers, va.ShoutIdentifiers, "shouts"));
            for (int i = 0; i < 3; i++) CheckOwn(AbiKrak, (spawn.Projectiles[i], vspawn.Projectiles[i], $"projectile entry {i}"));
            // the step: the SPM throw clip is another rig; a fixed 1 s step (> ActionsDelay 0.2; the mines precedent)
            Check(step.ActionsDelay < 1f && !step.NormalizedActionDelay, GrenadeThrow + ": step timing");
            step.AnimationClip = null;
            step.ConditionalAnimations?._list?.Clear();
            step.AlwaysUseFallbackDuration = true;
            step.FallbackDuration = 1f;
            var krak = Get<ProjectileData>(KrakProjectile);                   // impact 10, blast 2, AP 7, x20 vs Vehicle/Monster [V]; never written
            for (int i = 0; i < 3; i++) spawn.Projectiles[i].Projectile = krak;   // ProjectileSizeInfo is a class
            var s = a.SimulationData;
            Check(s._cooldown == 20f && s._range == 25f && s.MemberAttackCount == 1, GrenadeThrow + " changed shape (cooldown, range, member count)");
            s._cooldown = KrakCooldown;                                       // range 25, one member, bone eff_R_hand kept
            a.ShoutIdentifiers.Clear();                                       // krakgrenade/fraggrenade are SPM events
            a.ToolTipLocaKeyNameOverride = "";                                // -> tooltip_<id>_title/_content
            a.ToolTipLocaKeyDescriptionOverride = "";                         // icon inherited
            // M3: the donor's hint looks for large squads; krak is for armour
            a.AutoAbilityInfo = AiHint("ranged_damage_armor_prio") ?? a.AutoAbilityInfo;
            k.Upgrade = AbilityUpgrade(UpgKrak, a, KrakIcon);
            // the intercessor's ability slot (slot [1], no options) and its holder (for a Kasrkin without slots)
            var donor = DonorCopy<UnitData>(Intercessor);
            k.Slot = OwnSlot(donor, Intercessor, x => x.SlotTag == "ability", "ability");
            Check(k.Slot.SlotType == UpgradeSlotType.Single && CondCount2(k.Slot) == 0, Intercessor + ": ability slot shape");
            k.Holder = Find<UpgradeSlotsData>(donor.UnitySystemData);
            var vh = Find<UpgradeSlotsData>(Get<UnitData>(Intercessor).UnitySystemData);
            CheckOwn(Intercessor + " holder", (k.Holder, vh, "holder"), (k.Holder?.UpgradeSlots, vh?.UpgradeSlots, "wrapper"), (k.Holder?.UpgradeSlots?._list, vh?.UpgradeSlots?._list, "list"));
            k.Slot.PreInstalledUpgradeData = k.Upgrade;
            k.Slot.IgnoreUpgradeActions = false;
            ValidateKrak(k);
            CheckVanilla(vanilla, VanillaKrakPrint(), "Krak Grenades");
            return k;
        }

        private static void ValidateKrak(KrakContent k)
        {
            var a = k.Ability;
            var step = a.Steps._list[0];
            var spawn = step.Actions._list[0].Cast<SpawnProjectileBySizeActionConfigData>();
            bool krak = true;
            for (int i = 0; i < spawn.Projectiles.Count; i++) krak &= spawn.Projectiles[i]?.Projectile?._identifier == KrakProjectile;
            Check(krak && step.AnimationClip == null && (step.ConditionalAnimations?._list?.Count ?? 0) == 0 && step.AlwaysUseFallbackDuration && step.FallbackDuration == 1f
                  && a.SimulationData._cooldown == KrakCooldown && a.ShoutIdentifiers.Count == 0 && a.ToolTipLocaKeyNameOverride == "" && a.Icon == KrakIcon,
                AbiKrak + ": projectiles, step, cooldown, shouts, tooltip keys or icon");
            CheckAbilityUpgrade(k.Upgrade, a, KrakIcon);
            Check(k.Slot.SlotTag == "ability" && k.Slot.PreInstalledUpgradeData?.Pointer == k.Upgrade.Pointer && !k.Slot.IgnoreUpgradeActions, UpgKrak + ": slot");
        }

        /// <summary>The throw, the intercessor's ability slot and the Guard krak projectile (before/after).</summary>
        private static string VanillaKrakPrint()
        {
            var sb = new StringBuilder();
            var a = Get<AbstractAbilityData>(GrenadeThrow).Cast<MultiStepAbilityData>();
            var steps = a.Steps?._list;
            sb.Append("throw:").Append(a.SimulationData._cooldown).Append('/').Append(a.SimulationData._range).Append('/').Append(steps?.Count).Append('/')
              .Append(a.ShoutIdentifiers?.Count).Append('/').Append(a.Icon).Append('/').Append(a.AutoAbilityInfo?._identifier);
            if (steps != null && steps.Count > 0)
            {
                var step = steps[0];
                sb.Append('/').Append(step.AnimationClip != null).Append('/').Append(step.ConditionalAnimations?._list?.Count).Append('/').Append(step.FallbackDuration)
                  .Append('/').Append(step.AlwaysUseFallbackDuration).Append('/');
                var spawn = step.Actions?._list?.Count > 0 ? step.Actions._list[0]?.TryCast<SpawnProjectileBySizeActionConfigData>() : null;
                for (int i = 0; spawn?.Projectiles != null && i < spawn.Projectiles.Count; i++) sb.Append(spawn.Projectiles[i]?.Projectile?._identifier).Append(',');
            }
            foreach (var s in HeroSlots(Get<UnitData>(Intercessor)))
                if (s?.SlotTag == "ability") sb.Append("\nintercessor ability:").Append(s.PreInstalledUpgradeData?._identifier).Append('/').Append(CondCount2(s));
            var p = Get<ProjectileData>(KrakProjectile);
            sb.Append("\nkrak:").Append(p.SimulationData?._impactDamage).Append('/').Append(p.SimulationData?._armorPenetration);
            return sb.ToString();
        }

        // ---- link (Register time), register, drop, publish -----------------------------------------------------------

        /// <summary>The Krak slot goes into the Kasrkin's equipment holder ([equipment, equipment, ability] = 3 cells), or, without
        /// slots, an own holder [ability]. Total: catches, undoes its own adds and returns false.</summary>
        private static bool LinkKrak(SquadContent kas, KrakContent k)
        {
            try
            {
                CheckOwnUnitLists(kas.Unit, ShockSource);
                var h = Find<UpgradeSlotsData>(kas.Unit.UnitySystemData);
                if (h != null)
                {
                    k.AddedTo = h;
                    HeroSlots(kas.Unit).Add(k.Slot);                          // a class list
                }
                else
                {
                    k.Holder.UpgradeSlots._list.Clear();
                    k.Holder.UpgradeSlots._list.Add(k.Slot);
                    k.Holder.Id = StableId(Kasrkin + "/krak");
                    k.OwnHolderAdded = true;
                    kas.Unit.UnitySystemData.Add(k.Holder);
                }
                KrakLinked = true;
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Krak Grenades (M2.6): could not be linked to the Kasrkin; left out: " + e);
                DropKrak(kas, k);
                return false;
            }
        }

        private static bool RegisterKrak(KrakContent k)
        {
            try
            {
                Register<AbstractAbilityData>(k.Ability);
                Register(k.Upgrade);
                var a = AbilitySim<MultiStepAbilitySimulationData>(AbiKrak);
                Check(a != null && a._cooldown == KrakCooldown && a._range == 25f && a.Steps?.Count == 1, $"{AbiKrak}: sim cooldown {a?._cooldown}, range {a?._range}, {a?.Steps?.Count} steps");
                // its sim dictionary is Dictionary<ModelSize, ...>, a struct-keyed generic: never read
                var act = a.Steps[0].Actions?.Count > 0 ? a.Steps[0].Actions[0] : null;
                Check(act?.TryCast<SimAct.SpawnProjectileBySizeActionConfigSimulationData>() != null, AbiKrak + ": sim step action " + act?.GetIl2CppType().Name);
                CheckAssignSim(UpgKrak, AbiKrak);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Krak Grenades (M2.6) could not be registered; the Kasrkin have none: " + e);
                return false;
            }
        }

        /// <summary>Takes the slot or the own holder out of the (unregistered) Kasrkin, whichever is there; accepts "never linked".
        /// Throws unless no Krak slot and no Krak holder is left.</summary>
        private static void DropKrak(SquadContent kas, KrakContent k)
        {
            foreach (var item in Items(kas.Unit.UnitySystemData))
            {
                var l = item?.TryCast<UpgradeSlotsData>()?.UpgradeSlots?._list;
                for (int i = (l?.Count ?? 0) - 1; i >= 0; i--) if (l[i] != null && l[i].Pointer == k.Slot.Pointer) l.RemoveAt(i);
            }
            RemoveAll(kas.Unit.UnitySystemData, i => i != null && i.Pointer == k.Holder.Pointer);
            foreach (var item in Items(kas.Unit.UnitySystemData))
            {
                var h = item?.TryCast<UpgradeSlotsData>();
                Check(h == null || h.Pointer != k.Holder.Pointer, Kasrkin + " keeps the Krak holder");
                var l = h?.UpgradeSlots?._list;
                for (int i = 0; l != null && i < l.Count; i++) Check(l[i] == null || l[i].Pointer != k.Slot.Pointer, Kasrkin + " keeps the Krak slot");
            }
            k.AddedTo = null;
            k.OwnHolderAdded = false;
            KrakLinked = false;
        }

        private static void PublishKrak(KrakContent k)
        {
            if (!Upgrades.Contains(UpgKrak)) Upgrades.Add(UpgKrak);          // the pre-install needs its whitelist entry
            KrakReady = true;
        }
    }
}
