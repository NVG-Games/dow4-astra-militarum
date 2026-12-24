using System;
using System.Collections.Generic;
using System.Text;
using Assets.Code.Data.Buff;
using KingArt.BattleLib.Abilities;
using KingArt.BattleLib.Data;
using KingArt.Data;
using Rotorz.Games.Reflection;
using F = KingArt.BattleLib.Config.Faction;
using KCode = KingArt.Code.Data;
using Tag = KingArt.BattleLib.Public.Tag;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.6 part E (build 7087, research notes m26, final recipe section 8): the regimental orders FRFSRF, Take Cover! and
    /// Forward!, pre-installed on the Command Squad, and the one helper behind them and the Tank Commander's Armoured Fist
    /// (BuildOrder). Each order is an area buff on the Terminator Captain's battle-cry shell with one stat set and a single-tag
    /// filter; BuffAbilitySubSystem.ApplyBuffs (00921A50) gives it to the caster's own slot only (ApplicationTarget 0 [V]). The
    /// shell's ProcessBuffByOwner stays only for a weapon ("owned") stat (FRFSRF); a unit stat drops it (m26 fix 1, see
    /// OwnedStatSets). The Command Squad's slot holder (with the Auspex skull's slot) is linked at Register time, after the
    /// wargear result.
    /// </summary>
    internal static partial class IgContent
    {
        internal static readonly string[] OrderKeys = { "frfsrf", "takecover", "forward" };
        internal static string OrderBuff(string key) => "buff_imp_order_" + key + "_skm";
        internal static string OrderAbility(string key) => "abi_imp_order_" + key + "_skm";
        internal static string OrderUpgrade(string key) => "upg_imp_order_" + key + "_skm";
        /// <summary>[P] Q7: radius 30; FRFSRF +50 % fire rate 10 s / 45 s, Take Cover -30 % damage taken 15 s / 60 s, Forward +30 %
        /// speed 10 s / 45 s. Internal: IgText and m26 read them.</summary>
        internal const float OrderRadius = 30f, FrfsrfRel = 0.5f, TakeCoverRel = -0.3f, ForwardRel = 0.3f;
        internal static readonly Dictionary<string, (float Duration, float Cooldown)> OrderTimes = new Dictionary<string, (float, float)>
        {
            ["frfsrf"] = (10f, 45f), ["takecover"] = (15f, 60f), ["forward"] = (10f, 45f),
        };
        private const string OrderShell = "buff_spm_termcptuniq_battlecry", OrderShellAbility = "abi_spm_termcptuniq_battlecry", OrderTagDonor = "buff_imp_commander_battlecry";
        internal static bool OrdersReady { get; private set; }
        /// <summary>The Command Squad's M2.6 slot holder (orders and Auspex), once linked.</summary>
        private static UpgradeSlotsData CmdHolder;

        /// <summary>m26 fix 1 (build 7087): which circle-area system applies an order's stat set. Every buff entity gets the common
        /// components (PrepareBuffEntities 01183AB0 -> AddCommonComponents 01183DF0 per set [V]), so a common ProcessBuffByOwner
        /// (PBO) and the ApplyToTags filter (-> TagsFilter, 011CF370 [V]) sit on the stat set's entity. With a TagsFilter:
        /// - a weapon ("owned") stat goes through CircleAreaBuffOwnedStatWithTagsFilterModifierSystem, which needs PBO (Has&lt;PBO&gt;)
        ///   and exists only for Damage, FiringRate, BlastDamage and ImpactDamage [V];
        /// - a unit stat goes through CircleAreaBuffWithTagsFilterModifierSystem (Armor, IncomingDamageMultiplier, MotionSpeed
        ///   among others, built in StatsSystemsCenter.PrepareModifierSystems [V]), whose queries exclude PBO (Not&lt;PBO&gt;,
        ///   OnCreate 01C695E0 +0x342 and +0x612 [V]). (CircleAreaBuffModifierSystem, which ignores PBO, excludes a TagsFilter.)
        /// So a unit stat with a common PBO and a tag filter is applied by no system: run 1 R17, armour 9 -> 9. The vanilla
        /// pattern is buff_nec_chronomancuniq_timefreeze_bubble_debuff: TagsFilter in common, PBO only on its FiringRate set,
        /// none on its MotionSpeed and AnimationSpeed sets [V dump].</summary>
        private static readonly HashSet<string> OwnedStatSets = new HashSet<string> { "FiringRateBuffComponentData" };
        private static readonly HashSet<string> UnitStatSets = new HashSet<string>
            { "ArmorBuffComponentData", "IncomingDamageMultiplierBuffComponentData", "MotionSpeedBuffComponentData" };
        private const string Pbo = "ProcessBuffByOwnerComponentData";

        private sealed class OrderSpec
        {
            internal string Key, BuffId, AbiId, UpgId, SetDonor, StatName, Icon, Shout, Hint;   // Hint: M3, null = no computer player uses it
            internal Func<TypeReference> Tag;
            internal float Radius, Duration, Cooldown;
            internal Action<KCode.BuffModifierComponentData> Tune;
        }

        private sealed class OrderContent
        {
            internal OrderSpec Spec;
            internal MultipleComponentBasedBuffData Buff;
            internal BuffAbilityData Ability;
            internal UpgradeData Upgrade;
            internal UpgradeSlotData Slot;
        }

        private sealed class OrdersContent
        {
            internal readonly List<OrderContent> Orders = new List<OrderContent>();
            internal IEnumerable<UpgradeSlotData> Slots { get { foreach (var o in Orders) yield return o.Slot; } }
        }

        private static OrdersContent _orders;

        // ---- BuildOrder ------------------------------------------------------------------------------------------

        /// <summary>An own-slot area buff ability on the Terminator Captain's battle-cry shell: one stat set from an unregistered copy
        /// of SetDonor (its set 0), tuned; ApplyToTags Has[tag]; a pre-installed upgrade in the given slot. Throws before anything is
        /// registered; every object written is checked against its vanilla source first.</summary>
        private static OrderContent BuildOrder(OrderSpec o, UpgradeSlotData slot)
        {
            var c = new OrderContent { Spec = o, Slot = slot };
            // the buff: [Buff, AreaBuff, FollowOwner, Radius 30, ProcessBuffByOwner], sets [[AllDamage, Modifier], [Marker, StatusEffectInfo 24]]
            var buff = c.Buff = Copy<MultipleComponentBasedBuffData>(OrderShell, o.BuffId);
            var vbuff = Get<MultipleComponentBasedBuffData>(OrderShell);
            var common = buff.CommonComponents?._list;
            var vcommon = vbuff.CommonComponents?._list;
            var sets = buff.EachBuffComponents?.ComponentSets;
            var vsets = vbuff.EachBuffComponents?.ComponentSets;
            Check(common != null && common.Count == 5 && sets != null && sets.Count == 2 && vcommon != null && vsets != null, OrderShell + " changed shape");
            string who = o.BuffId + " vs " + OrderShell;
            CheckOwn(who, (buff.CommonComponents, vbuff.CommonComponents, "common wrapper"), (common, vcommon, "common list"),
                (buff.EachBuffComponents, vbuff.EachBuffComponents, "set wrapper"), (sets, vsets, "set list"));
            var seen = new HashSet<IntPtr>();
            for (int i = 0; i < common.Count; i++)
            {
                CheckOwn(who, (common[i], i < vcommon.Count ? vcommon[i] : null, $"common {i}"));
                Check(common[i] != null && seen.Add(common[i].Pointer), $"{who}: common {i} missing or listed twice");
            }
            for (int i = 0; i < sets.Count; i++)
            {
                CheckOwn(who, (sets[i], i < vsets.Count ? vsets[i] : null, $"set {i}"));
                Check(sets[i] != null && seen.Add(sets[i].Pointer), $"{who}: set {i} missing or listed twice");
            }
            Check(TypeName(common[3]) == "RadiusComponentData", OrderShell + ": common 3 is not the radius");
            Check(TypeName(common[4]) == Pbo, OrderShell + ": common 4 is not ProcessBuffByOwner");
            bool owned = OwnedStatSets.Contains(o.StatName);
            Check(owned || UnitStatSets.Contains(o.StatName), $"{o.BuffId}: {o.StatName} is neither a known weapon nor a known unit stat");
            // the stat set: set 0 of an unregistered copy of the donor
            var donor = DonorCopy<MultipleComponentBasedBuffData>(o.SetDonor);
            var vdonor = Get<MultipleComponentBasedBuffData>(o.SetDonor);
            var set = donor.EachBuffComponents?.ComponentSets?.Count > 0 ? donor.EachBuffComponents.ComponentSets[0] : null;
            var vset = vdonor.EachBuffComponents?.ComponentSets?.Count > 0 ? vdonor.EachBuffComponents.ComponentSets[0] : null;
            var comps = set?.Components;
            Check(comps != null && comps.Length == 2 && TypeName(comps[0]) == o.StatName && comps[1]?.TryCast<KCode.BuffModifierComponentData>() != null,
                $"{o.SetDonor}: set 0 is not [{o.StatName}, BuffModifier]");
            CheckOwn(o.SetDonor + " set 0", (set, vset, "set"), (comps, vset?.Components, "component array"),
                (comps[0], vset?.Components?.Length > 0 ? vset.Components[0] : null, "stat"), (comps[1], vset?.Components?.Length > 1 ? vset.Components[1] : null, "modifier"));
            o.Tune(comps[1].Cast<KCode.BuffModifierComponentData>());
            sets[0] = set;                                                   // a class list: set_Item is safe
            common[3].Cast<KCode.RadiusComponentData>()._radius = o.Radius;
            // the filter: ApplyToTags Has[Faction_ImperialGuard] of an unregistered Voice of Command buff copy, one tag (the proven form)
            var tagDonor = DonorCopy<MultipleComponentBasedBuffData>(OrderTagDonor);
            var att = tagDonor.CommonComponents?._list?.Count > 1 ? tagDonor.CommonComponents._list[1]?.TryCast<KCode.ApplyToTagsComponentData>() : null;
            var vatt = Get<MultipleComponentBasedBuffData>(OrderTagDonor).CommonComponents?._list?[1];
            Check(att != null && Is<Tag.Faction_ImperialGuard>(att.HasTags), OrderTagDonor + ": common 1 is not ApplyToTags Has[Faction_ImperialGuard]");
            CheckOwn(OrderTagDonor + " filter", (att, vatt, "ApplyToTags"));
            att.HasTags = Tags(o.Tag());                                     // a new array
            // PBO (common 4, our copy's own component, CheckOwn above): kept for a weapon stat, dropped for a unit stat, or no
            // system applies the set (OwnedStatSets; m26 fix 1)
            if (!owned) common.RemoveAt(4);                                  // a class list: RemoveAt is safe
            common.Add(att);                                                 // a class list

            // the ability: Self, TargetBattleSlot (own slot only)
            var ab = Copy<AbstractAbilityData>(OrderShellAbility, o.AbiId).Cast<BuffAbilityData>();
            var vab = Get<AbstractAbilityData>(OrderShellAbility).Cast<BuffAbilityData>();
            c.Ability = ab;
            var s = ab.SimulationData;
            Check(s.TargetType == AbilityTargetType.Self && s.ApplicationTarget == BuffApplicationTarget.TargetBattleSlot && s._radius == 30f
                  && s._duration == 10f && s._cooldown == 30f, OrderShellAbility + " changed shape (target, application, radius, duration, cooldown)");
            CheckOwn(o.AbiId + " vs " + OrderShellAbility, (s, vab.SimulationData, "simulation data"),
                (ab.OnStartExecutionActions, vab.OnStartExecutionActions, "OnStart wrapper"), (ab.OnStartExecutionActions?._list, vab.OnStartExecutionActions?._list, "OnStart list"),
                (ab.OnFinishExecutionActions, vab.OnFinishExecutionActions, "OnFinish wrapper"), (ab.OnFinishExecutionActions?._list, vab.OnFinishExecutionActions?._list, "OnFinish list"),
                (ab.ShoutIdentifiers, vab.ShoutIdentifiers, "shouts"));
            var start = ab.OnStartExecutionActions._list;
            Check(start.Count == 3 && TypeName(start[0]) == "SetAnimatorParameterActionConfigData" && TypeName(start[1]) == "PlayVfxEffectActionConfigData"
                  && TypeName(start[2]) == "TriggerStatusEffectActionConfigData" && (ab.OnFinishExecutionActions._list?.Count ?? 0) == 1,
                OrderShellAbility + ": OnStart/OnFinish shape");
            start.RemoveAt(0);                                               // the Terminator's abi_warcry animator parameter; VFX 28 and status 22 stay [I]
            s._radius = o.Radius;                                            // 00EB7B70 copies only LegalizeType: these survive Register
            s._duration = o.Duration;
            s._cooldown = o.Cooldown;
            ab.MultipleComponentBasedBuffData = buff;                        // the sim does not hold the link (checked Unity-side)
            ab.ShoutIdentifiers.Clear();
            if (o.Shout != null) ab.ShoutIdentifiers.Add(o.Shout);
            ab.OnStartSfxAssignment = Get<AbstractAbilityData>("abi_imp_commander_battlecry_multistep").OnStartSfxAssignment;   // the Guard battle cry
            ab.AutoAbilityInfo = AiHint(o.Hint);                             // M3
            ab.Icon = o.Icon;
            ab.ToolTipLocaKeyNameOverride = "";                              // -> tooltip_<id>_title/_content
            ab.ToolTipLocaKeyDescriptionOverride = "";

            c.Upgrade = AbilityUpgrade(o.UpgId, ab, o.Icon);
            Check(CondCount2(slot) == 0, o.UpgId + ": the slot offers options");
            slot.PreInstalledUpgradeData = c.Upgrade;
            slot.IgnoreUpgradeActions = false;
            ValidateOrder(c);
            return c;
        }

        private static string TypeName(Il2CppSystem.Object o) => o?.GetIl2CppType().Name ?? "-";

        private static void ValidateOrder(OrderContent c)
        {
            var o = c.Spec;
            var common = c.Buff.CommonComponents._list;
            var names = new List<string>();
            for (int i = 0; i < common.Count; i++) names.Add(TypeName(common[i]));
            bool owned = OwnedStatSets.Contains(o.StatName);
            string want = "BuffComponentData,AreaBuffComponentData,FollowOwnerComponentData,RadiusComponentData," + (owned ? Pbo + "," : "") + "ApplyToTagsComponentData";
            Check(string.Join(",", names) == want, $"{o.BuffId}: common [{string.Join(", ", names)}] (expected [{want}])");
            var att = common[common.Count - 1].Cast<KCode.ApplyToTagsComponentData>();
            Check(common[3].Cast<KCode.RadiusComponentData>()._radius == o.Radius && att.HasTags?.Length == 1 && Resolved(att.HasTags)
                  && att.HasTags[0].type.Equals(o.Tag().type) && (att.AnyTags?.Length ?? 0) == 0 && (att.NoneTags?.Length ?? 0) == 0,
                $"{o.BuffId}: radius or tag filter [{TagNames(att.HasTags)}]");
            var sets = c.Buff.EachBuffComponents.ComponentSets;
            Check(sets.Count == 2 && sets[0].Components.Length == 2 && TypeName(sets[0].Components[0]) == o.StatName
                  && sets[1].Components.Length == 2 && TypeName(sets[1].Components[0]) == "MarkerBuffComponentData", $"{o.BuffId}: component sets");
            var ab = c.Ability;
            var s = ab.SimulationData;
            Check(ab.MultipleComponentBasedBuffData?.Pointer == c.Buff.Pointer && s._radius == o.Radius && s._duration == o.Duration && s._cooldown == o.Cooldown
                  && s.ApplicationTarget == BuffApplicationTarget.TargetBattleSlot && ab.OnStartExecutionActions._list.Count == 2 && ab.OnFinishExecutionActions._list.Count == 1
                  && ab.ShoutIdentifiers.Count == (o.Shout == null ? 0 : 1) && ab.AutoAbilityInfo?.Pointer == AiHint(o.Hint)?.Pointer && ab.Icon == o.Icon
                  && ab.ToolTipLocaKeyNameOverride == "" && ab.ToolTipLocaKeyDescriptionOverride == "",
                $"{o.AbiId}: buff, {s._radius}/{s._duration}/{s._cooldown}, {s.ApplicationTarget}, actions, shouts, AI hint, icon or tooltip keys");
            CheckAbilityUpgrade(c.Upgrade, ab, o.Icon);
            Check(c.Slot.SlotTag == "ability" && c.Slot.SlotType == UpgradeSlotType.Single && c.Slot.PreInstalledUpgradeData?.Pointer == c.Upgrade.Pointer
                  && CondCount2(c.Slot) == 0, o.UpgId + ": slot");
        }

        private static OrderSpec InfantryOrder(string key, string donor, string stat, string icon, string hint, Action<KCode.BuffModifierComponentData> tune) => new OrderSpec
        {
            Key = key, BuffId = OrderBuff(key), AbiId = OrderAbility(key), UpgId = OrderUpgrade(key), SetDonor = donor, StatName = stat, Icon = icon, Hint = hint,
            Tag = () => TypeRef<Tag.Type_Infantry>(), Radius = OrderRadius, Duration = OrderTimes[key].Duration, Cooldown = OrderTimes[key].Cooldown, Tune = tune,
            Shout = null,   // the Command Squad speaker's only action_use_* event is the grenade launcher [V 2-units §2.2]
        };

        // ---- prepare (objects and slots only; the squad is linked at Register time) ----------------------------------

        private static OrdersContent PrepareOrders()
        {
            string vanilla = VanillaOrdersPrint();
            var c = new OrdersContent();
            // the three slots of an unregistered veteran copy, by position (3 Single "ability" slots, no options [V dump])
            var vet = DonorCopy<UnitData>("unit_imp_veteran_default");
            var slots = HeroSlots(vet);
            Check(slots.Count == 3, $"unit_imp_veteran_default: {slots.Count} slots, expected 3");
            var picked = new List<UpgradeSlotData>();
            for (int i = 0; i < 3; i++)
            {
                var sl = slots[i];
                Check(sl != null && sl.SlotTag == "ability" && sl.SlotType == UpgradeSlotType.Single && CondCount2(sl) == 0, $"unit_imp_veteran_default slot {i} shape");
                foreach (var vs in HeroSlots(Get<UnitData>("unit_imp_veteran_default")))
                    CheckOwn($"unit_imp_veteran_default slot {i}", (sl, vs, "slot"), (sl.AvailableUpgradeOptions, vs?.AvailableUpgradeOptions, "option wrapper"),
                        (sl.AvailableUpgradeOptions?._list, vs?.AvailableUpgradeOptions?._list, "option list"));
                Check(!picked.Exists(x => x.Pointer == sl.Pointer), "unit_imp_veteran_default: a slot listed twice");
                picked.Add(sl);
            }
            var specs = new[]
            {
                InfantryOrder("frfsrf", "buff_ork_gorkanaut_fire_rate", "FiringRateBuffComponentData", "UpgradeIconsAtlas$$Icon_abi_spm_chflibruniq_rapid", "ranged_combat_aoe_buff",
                    m => { Check(Near(m._relativeModifier, 2f), "gorkanaut fire rate modifier"); m._relativeModifier = FrfsrfRel; }),
                InfantryOrder("takecover", "buff_spm_termcptuniq_active_defence", "IncomingDamageMultiplierBuffComponentData",
                    "UpgradeIconsAtlas$$Icon_abi_spm_chflibruniq_attach_buff_defensive", "combat_aoe_buff",
                    m => { Check(Near(m._relativeModifier, -0.5f), "active defence modifier"); m._relativeModifier = TakeCoverRel; }),
                InfantryOrder("forward", "buff_spm_chaplainuniq_charge", "MotionSpeedBuffComponentData", "UpgradeIconsAtlas$$Icon_abi_spm_chaplainuniq_charge", null,   // no hint fits a speed order
                    m => { Check(Near(m._absoluteModifier, 4f) && m._relativeModifier == 0f, "chaplain charge modifier"); m._absoluteModifier = 0f; m._relativeModifier = ForwardRel; }),
            };
            for (int i = 0; i < 3; i++) c.Orders.Add(BuildOrder(specs[i], picked[i]));
            CheckVanilla(vanilla, VanillaOrdersPrint(), "Regimental orders");
            return c;
        }

        /// <summary>A print of the vanilla shell, set donors, filter donor, the areabuff upgrade and the slot donors (before/after).</summary>
        private static string VanillaOrdersPrint()
        {
            var sb = new StringBuilder();
            foreach (var id in new[] { OrderShell, "buff_ork_gorkanaut_fire_rate", "buff_spm_termcptuniq_active_defence", "buff_spm_chaplainuniq_charge",
                                       "buff_ork_warbossuniq_toughness_buff", OrderTagDonor })
            {
                MultipleComponentBasedBuffData b = null;
                if (!AbstractScriptableData<MultipleComponentBasedBuffData>.TryGetData(id, out b) || b == null) { sb.Append(id).Append(":-\n"); continue; }
                sb.Append(id).Append(':');
                var common = b.CommonComponents?._list;
                for (int i = 0; common != null && i < common.Count; i++) sb.Append(ComponentPrint(common[i])).Append(',');
                var sets = b.EachBuffComponents?.ComponentSets;
                for (int i = 0; sets != null && i < sets.Count; i++)
                {
                    sb.Append(" |");
                    var comps = sets[i]?.Components;
                    for (int k = 0; comps != null && k < comps.Length; k++) sb.Append(ComponentPrint(comps[k])).Append(',');
                }
                sb.Append('\n');
            }
            var ab = Get<AbstractAbilityData>(OrderShellAbility).Cast<BuffAbilityData>();
            var s = ab.SimulationData;
            sb.Append("shell ability:").Append(ab.OnStartExecutionActions?._list?.Count).Append('/').Append(ab.OnFinishExecutionActions?._list?.Count).Append('/')
              .Append(string.Join(",", ListOf(ab.ShoutIdentifiers))).Append('/').Append(s._radius).Append('/').Append(s._duration).Append('/').Append(s._cooldown)
              .Append('/').Append(ab.MultipleComponentBasedBuffData?._identifier).Append('/').Append(ab.Icon).Append('/').Append(ab.AutoAbilityInfo?._identifier);
            var area = Get<UpgradeData>(AreaBuffUpgrade);
            sb.Append("\nareabuff:").Append(FirstEffect<AssignAbilityActionConfigData>(area)?.Ability?._identifier).Append('/').Append(area.Icon);
            foreach (var u in new[] { "unit_imp_veteran_default", "unit_imp_commander_default" })
                foreach (var sl in HeroSlots(Get<UnitData>(u)))
                    sb.Append('\n').Append(u).Append(" slot:").Append(sl?.SlotTag).Append('/').Append(sl?.PreInstalledUpgradeData?._identifier).Append('/').Append(CondCount2(sl));
            return sb.ToString();
        }

        private static string ComponentPrint(Il2CppSystem.Object c)
        {
            string n = TypeName(c);
            var mod = c?.TryCast<KCode.BuffModifierComponentData>();
            if (mod != null) return $"{n}[{mod._absoluteModifier}/{mod._relativeModifier}/{mod._multiplicativeModifier}]";
            var rad = c?.TryCast<KCode.RadiusComponentData>();
            if (rad != null) return $"{n}[{rad._radius}]";
            var att = c?.TryCast<KCode.ApplyToTagsComponentData>();
            if (att != null) return $"{n}[{TagNames(att.HasTags)}/{TagNames(att.AnyTags)}/{TagNames(att.NoneTags)}]";
            return n;
        }

        // ---- the Command Squad's slot holder (Register time, in a try) -------------------------------------------------

        /// <summary>The Command Squad (M2.4 removed its slots) gets one holder: the three order slots and the Auspex slot, 4 cells
        /// (F G H J). The holder comes from a second unregistered veteran copy. Its add is the last write; DropCmdSlots undoes it.</summary>
        private static void LinkCommandSquadSlots(SquadContent cmd, OrdersContent orders, AuspexContent auspex)
        {
            Check(Find<UpgradeSlotsData>(cmd.Unit.UnitySystemData) == null, CommandSquad + " already has slots");
            CheckOwnUnitLists(cmd.Unit, CadiansSource);
            var vet2 = DonorCopy<UnitData>("unit_imp_veteran_default");
            var holder = Find<UpgradeSlotsData>(vet2.UnitySystemData);
            var vh = Find<UpgradeSlotsData>(Get<UnitData>("unit_imp_veteran_default").UnitySystemData);
            CheckOwn("Command Squad holder", (holder, vh, "holder"), (holder?.UpgradeSlots, vh?.UpgradeSlots, "wrapper"), (holder?.UpgradeSlots?._list, vh?.UpgradeSlots?._list, "list"));
            var l = holder.UpgradeSlots._list;
            l.Clear();
            if (orders != null) foreach (var o in orders.Orders) l.Add(o.Slot);
            if (auspex != null) l.Add(auspex.Slot);
            holder.Id = StableId(CommandSquad + "/slots");
            CmdHolder = holder;
            cmd.Unit.UnitySystemData.Add(holder);   // last write; DropCmdSlots removes it again
        }

        private static List<UpgradeSlotData> AllM26Slots(OrdersContent orders, AuspexContent auspex)
        {
            var l = new List<UpgradeSlotData>();
            if (orders != null) l.AddRange(orders.Slots);
            if (auspex != null) l.Add(auspex.Slot);
            return l;
        }

        /// <summary>Takes these slots out of the (unregistered) Command Squad's M2.6 holder, and the holder itself once it is empty.
        /// Accepts slots never added; throws unless none of them is left in any holder of the unit (as every Drop*).</summary>
        private static void DropCmdSlots(SquadContent cmd, IEnumerable<UpgradeSlotData> slots)
        {
            var drop = new HashSet<IntPtr>();
            foreach (var s in slots) if (s != null) drop.Add(s.Pointer);
            var h = CmdHolder;
            if (h != null && Find<UpgradeSlotsData>(cmd.Unit.UnitySystemData, x => x.Pointer == h.Pointer) != null)
            {
                var l = h.UpgradeSlots._list;
                for (int i = l.Count - 1; i >= 0; i--) if (l[i] != null && drop.Contains(l[i].Pointer)) l.RemoveAt(i);
                if (l.Count == 0)
                {
                    RemoveAll(cmd.Unit.UnitySystemData, i => i != null && i.Pointer == h.Pointer);
                    CmdHolder = null;
                }
            }
            foreach (var item in Items(cmd.Unit.UnitySystemData))
            {
                var l = item?.TryCast<UpgradeSlotsData>()?.UpgradeSlots?._list;
                for (int i = 0; l != null && i < l.Count; i++) Check(l[i] == null || !drop.Contains(l[i].Pointer), CommandSquad + " keeps an M2.6 slot");
            }
        }

        // ---- register, publish --------------------------------------------------------------------------------

        /// <summary>Buffs, abilities, upgrades (every buff before its ability: CreateBuff/ApplyBuffs resolve ids [V 01164790,
        /// 00921ACD]); then what the simulation made of them. False (logged) on any failure.</summary>
        private static bool RegisterOrders(OrdersContent c)
        {
            try
            {
                foreach (var o in c.Orders) Register(o.Buff);
                foreach (var o in c.Orders) Register<AbstractAbilityData>(o.Ability);
                foreach (var o in c.Orders) Register(o.Upgrade);
                foreach (var o in c.Orders) CheckOrderSim(o);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Imperial Guard regimental orders (M2.6) could not be registered; the Command Squad has none: " + e);
                return false;
            }
        }

        /// <summary>The buff registered, the Unity link (the sim does not hold it [V 00EB7B70]), the ability sim, the upgrade sim.</summary>
        private static void CheckOrderSim(OrderContent c)
        {
            var o = c.Spec;
            MultipleComponentBasedBuffData b = null;
            Check(AbstractScriptableData<MultipleComponentBasedBuffData>.TryGetData(o.BuffId, out b) && b?.Pointer == c.Buff.Pointer, o.BuffId + " not registered");
            Check(c.Ability.MultipleComponentBasedBuffData?.Pointer == c.Buff.Pointer, o.AbiId + ": not linked to its buff");
            var s = AbilitySim<BuffAbilitySimulationData>(o.AbiId);
            Check(s != null && s._cooldown == o.Cooldown && s._duration == o.Duration && s._radius == o.Radius && s.ApplicationTarget == BuffApplicationTarget.TargetBattleSlot,
                $"{o.AbiId}: sim {(s == null ? "missing" : $"{s._cooldown}/{s._duration}/{s._radius}, {s.ApplicationTarget}")}");
            CheckAssignSim(o.UpgId, o.AbiId);
        }

        private static void PublishOrders(OrdersContent c)
        {
            foreach (var o in c.Orders) if (!Upgrades.Contains(o.Spec.UpgId)) Upgrades.Add(o.Spec.UpgId);   // pre-installs need the whitelist entry
            _orders = c;
            OrdersReady = true;
        }
    }
}
