using System;
using System.Text;
using Assets.Code.Data.Buff;
using Il2CppInterop.Runtime;
using KingArt.BattleLib.Data;
using KingArt.Data;
using Rotorz.Games.Reflection;
using F = KingArt.BattleLib.Config.Faction;
using SimAct = KingArt.BattleLib.Data.Actions;
using Tag = KingArt.BattleLib.Public.Tag;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.6 part G (build 7087, research notes m26, final recipe section 10): the Auspex Servo-skull, the Command Squad's
    /// fourth pre-installed ability: the Tech-Archeologist's info-slave skull (a flying beacon for 45 s, vision 35) without the
    /// Magos submesh actions, on a faction-5 copy of the beacon unit. The reveal is a sub-part decided at Prepare: the Last Stand
    /// skull's CreateBuff action with a buff that strips the stealth of enemies within 20 m (the Phobos destealth sets); if it
    /// cannot be prepared the skull ships with vision only (and the text says so). A Register failure drops the whole part.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string Beacon = "unit_imp_servoskull_skm", BuffAuspexReveal = "buff_imp_auspex_reveal_skm", AbiAuspex = "abi_imp_auspex_skm",
            UpgAuspex = "upg_imp_auspex_skm";
        private const string SkullSource = "unit_adm_infoslaveskull_ability", SkullAbility = "abi_adm_tchnoarchuniq_infoslaveskull",
            TlsSkullAbility = "tls_abi_adm_tchnoarchuniq_infoslaveskull", RevealShell = "buff_adm_tchnoarchuniq_infoslaveskull_enemy_debuff_tls",
            Destealth = "buff_spm_phoboscptuniq_vision_destealth";
        internal const string AuspexIcon = "UpgradeIconsAtlas$$Icons_abi_adm_tchnoarchuniq_scout";
        internal const float AuspexLife = 45f, AuspexCooldown = 70f, AuspexRevealRadius = 20f;
        /// <summary>Fallback switch (K14): false gives the skull vision only.</summary>
        internal const bool AuspexRevealOn = true;
        internal static bool AuspexReady { get; private set; }
        internal static bool AuspexReveal { get; private set; }

        private sealed class AuspexContent
        {
            internal UnitData Beacon;
            internal MultipleComponentBasedBuffData Reveal;   // null: vision only
            internal CreateBuffActionConfigData RevealAction;
            internal MultiStepAbilityData Ability;
            internal UpgradeData Upgrade;
            internal UpgradeSlotData Slot;
        }

        private static AuspexContent PrepareAuspex()
        {
            string vanilla = VanillaAuspexPrint();
            var x = new AuspexContent();
            // 1. the beacon: a faction-5 copy, no squig tags, own texts, the Guard emblem card; the model md_adm_servoskull_base is shared
            var b = x.Beacon = Copy<UnitData>(SkullSource, Beacon);
            var vb = Get<UnitData>(SkullSource);
            CheckOwnUnitLists(b, SkullSource);
            CheckOwn(Beacon, (b.SimulationData, vb.SimulationData, "simulation data"));
            b.SimulationData.Faction = F.ImperialGuard;
            b.SpawnlordTags.Clear();
            var tags = new Il2CppSystem.Collections.Generic.List<TypeReference>();   // a new list: the squig sets go (by resolved type)
            for (int i = 0; b.GameplayTags != null && i < b.GameplayTags.Count; i++)
            {
                var tt = b.GameplayTags[i]?.type;
                if (tt != null && (tt.Equals(Il2CppType.Of<Tag.Set_Bombsquigs>()) || tt.Equals(Il2CppType.Of<Tag.Set_SquigUnits>()))) continue;
                tags.Add(b.GameplayTags[i]);
            }
            b.GameplayTags = tags;
            var ui = Find<UIEntityData>(b.UnitySystemData) ?? throw new InvalidOperationException(SkullSource + " has no UIEntityData");
            CheckOwn(Beacon, (ui, Find<UIEntityData>(vb.UnitySystemData), "UIEntityData"));
            OwnText(ui, Beacon);
            ui.LocaKeyRoleOverride = Beacon;                                  // -> id_role
            ui._cachedLocaKeyRole = null;
            ui.CardIdentifier = CommissarCard;                                // the Guard emblem (the Commissar precedent)
            ui.CardSquareIdentifier = CommissarCard;

            // 2. the reveal (sub-part, D13): on any throw the skull goes on with vision only
            if (AuspexRevealOn)
            {
                try { PrepareReveal(x); }
                catch (Exception e)
                {
                    Plugin.Logger.LogError("Auspex Servo-skull (M2.6): the reveal could not be prepared; the skull gives vision only: " + e);
                    x.Reveal = null;
                    x.RevealAction = null;
                }
            }

            // 3. the ability: one step, the beacon spawn (and the reveal), no Magos submesh actions
            var a = x.Ability = Copy<AbstractAbilityData>(SkullAbility, AbiAuspex).Cast<MultiStepAbilityData>();
            var va = Get<AbstractAbilityData>(SkullAbility).Cast<MultiStepAbilityData>();
            var steps = a.Steps?._list;
            var vsteps = va.Steps?._list;
            Check(steps != null && steps.Count == 1 && vsteps != null && vsteps.Count == 1, SkullAbility + ": expected one step");
            var step = steps[0];
            var vstep = vsteps[0];
            var acts = step.Actions?._list;
            var vacts = vstep.Actions?._list;
            Check(acts != null && acts.Count == 2 && vacts != null && vacts.Count == 2 && TypeName(acts[1]) == "EnableDisableSubMeshesActionConfigData", SkullAbility + ": step actions");
            var spawn = acts[0].TryCast<SpawnBeaconUnitWithMoveTargetActionConfigData>() ?? throw new InvalidOperationException(SkullAbility + ": no beacon spawn");
            var vspawn = vacts[0].TryCast<SpawnBeaconUnitWithMoveTargetActionConfigData>();
            CheckOwn(AbiAuspex + " vs " + SkullAbility, (a.SimulationData, va.SimulationData, "simulation data"), (a.Steps, va.Steps, "step wrapper"), (steps, vsteps, "step list"),
                (step, vstep, "step"), (step.Actions, vstep.Actions, "action wrapper"), (acts, vacts, "action list"), (spawn, vspawn, "spawn"),
                (spawn.SimulationData, vspawn?.SimulationData, "spawn simulation data"), (acts[1], vacts[1], "submesh action"),
                (step.ConditionalAnimations, vstep.ConditionalAnimations, "conditional animation wrapper"),
                (step.ConditionalAnimations?._list, vstep.ConditionalAnimations?._list, "conditional animation list"),
                (a.OnCancelExecutionActions, va.OnCancelExecutionActions, "OnCancel wrapper"), (a.OnCancelExecutionActions?._list, va.OnCancelExecutionActions?._list, "OnCancel list"),
                (a.OnFinishExecutionActions, va.OnFinishExecutionActions, "OnFinish wrapper"), (a.OnFinishExecutionActions?._list, va.OnFinishExecutionActions?._list, "OnFinish list"),
                (a.ShoutIdentifiers, va.ShoutIdentifiers, "shouts"));
            Check(spawn.SimulationData.LifeTimeSimulationData == AuspexLife && spawn.SimulationData.RemoveUponLifeTimeEndSimulationData, SkullAbility + ": beacon lifetime");
            step.AnimationClip = null;                                        // the Magos rig's clips
            step.ConditionalAnimations?._list?.Clear();
            step.AlwaysUseFallbackDuration = true;
            step.FallbackDuration = 1f;
            step.NormalizedActionDelay = false;                               // ActionsDelay 0.1 s
            acts.RemoveAt(1);                                                 // the Magos submesh
            spawn.UnitData = b;                                               // -> sim UnitIdentifier; lifetime 45, removed at its end
            if (x.RevealAction != null) acts.Add(x.RevealAction);            // a class list
            a.OnCancelExecutionActions?._list?.Clear();                       // both re-enable the Magos submesh
            a.OnFinishExecutionActions?._list?.Clear();
            a.ShoutIdentifiers.Clear();
            a.Icon = AuspexIcon;
            a.ToolTipLocaKeyNameOverride = "";                                // -> tooltip_<id>_title/_content
            a.ToolTipLocaKeyDescriptionOverride = "";
            var s = a.SimulationData;
            Check(s._cooldown == AuspexCooldown && s._range == 400f && s._activeDuration == AuspexLife, SkullAbility + " changed shape (cooldown, range, active)");

            // 4. the upgrade and the slot (linked into the Command Squad at Register time, LinkCommandSquadSlots)
            x.Upgrade = AbilityUpgrade(UpgAuspex, a, AuspexIcon);
            x.Slot = OwnSlot(DonorCopy<UnitData>("unit_imp_commander_default"), "unit_imp_commander_default",
                sl => sl.PreInstalledUpgradeData?._identifier == AreaBuffUpgrade, "areabuff");
            Check(CondCount2(x.Slot) == 0, "unit_imp_commander_default: the areabuff slot offers options");
            x.Slot.PreInstalledUpgradeData = x.Upgrade;
            x.Slot.IgnoreUpgradeActions = false;
            ValidateAuspex(x);
            CheckVanilla(vanilla, VanillaAuspexPrint(), "Auspex Servo-skull");
            return x;
        }

        /// <summary>The reveal buff: the TLS skull debuff's shell (AreaBuff, FollowOwner, radius 20) with the Phobos destealth sets
        /// (InvisibleRange and ConcealedRange -1000) instead of its damage sets, its own marker set kept; and the TLS skull's
        /// CreateBuff action (Position, Enemies, single target, following) pointed at it for 45 s.</summary>
        private static void PrepareReveal(AuspexContent x)
        {
            var r = Copy<MultipleComponentBasedBuffData>(RevealShell, BuffAuspexReveal);
            var vr = Get<MultipleComponentBasedBuffData>(RevealShell);
            var common = r.CommonComponents?._list;
            var sets = r.EachBuffComponents?.ComponentSets;
            var vsets = vr.EachBuffComponents?.ComponentSets;
            Check(common != null && common.Count == 5 && sets != null && sets.Count == 3 && vsets != null && vsets.Count == 3
                  && TypeName(common[3]) == "RadiusComponentData" && sets[2].Components?.Length == 2 && TypeName(sets[2].Components[0]) == "MarkerBuffComponentData",
                RevealShell + " changed shape");
            CheckOwn(BuffAuspexReveal + " vs " + RevealShell, (r.CommonComponents, vr.CommonComponents, "common wrapper"), (common, vr.CommonComponents?._list, "common list"),
                (r.EachBuffComponents, vr.EachBuffComponents, "set wrapper"), (sets, vsets, "set list"), (sets[0], vsets[0], "set 0"), (sets[1], vsets[1], "set 1"), (sets[2], vsets[2], "set 2"));
            var d = DonorCopy<MultipleComponentBasedBuffData>(Destealth);
            var vd = Get<MultipleComponentBasedBuffData>(Destealth);
            var dsets = d.EachBuffComponents?.ComponentSets;
            var vdsets = vd.EachBuffComponents?.ComponentSets;
            Check(dsets != null && dsets.Count == 2 && vdsets != null && vdsets.Count == 2 && TypeName(dsets[0].Components?[0]) == "InvisibleRangeBuffComponentData"
                  && TypeName(dsets[1].Components?[0]) == "ConcealedRangeBuffComponentData", Destealth + " changed shape");
            CheckOwn(Destealth + " sets", (dsets[0], vdsets[0], "set 0"), (dsets[1], vdsets[1], "set 1"), (dsets[0].Components, vdsets[0].Components, "set 0 components"),
                (dsets[1].Components, vdsets[1].Components, "set 1 components"));
            var marker = sets[2];
            sets.Clear();                                                     // a class list
            sets.Add(dsets[0]);
            sets.Add(dsets[1]);
            sets.Add(marker);
            // the TLS skull's CreateBuff action (step action [2]) from an unregistered copy
            var tls = DonorCopy<AbstractAbilityData>(TlsSkullAbility).Cast<MultiStepAbilityData>();
            var vtls = Get<AbstractAbilityData>(TlsSkullAbility).Cast<MultiStepAbilityData>();
            var ta = tls.Steps?._list?.Count == 1 ? tls.Steps._list[0].Actions?._list : null;
            var vta = vtls.Steps?._list?.Count == 1 ? vtls.Steps._list[0].Actions?._list : null;
            var cb = ta != null && ta.Count == 3 ? ta[2]?.TryCast<CreateBuffActionConfigData>() : null;
            var vcb = vta != null && vta.Count == 3 ? vta[2]?.TryCast<CreateBuffActionConfigData>() : null;
            Check(cb != null && vcb != null, TlsSkullAbility + ": step action 2 is not a CreateBuff");
            CheckOwn(TlsSkullAbility + " CreateBuff", (cb, vcb, "action"), (cb.SimulationData, vcb.SimulationData, "action simulation data"));
            var cs = cb.SimulationData;
            Check(cs.BuffTarget == SimAct.BuffTarget.Position && cs.BuffBattleSlotTarget == SimAct.BuffBattleSlotTarget.Enemies && cb.OnlyApplyToSingleTarget && cb.FollowTarget,
                TlsSkullAbility + ": CreateBuff target");
            cb.MultipleComponentBasedBuffData = r;                            // -> sim BuffIdentifier: the buff registers before the ability
            cs.BuffDuration = AuspexLife;
            cb.Id = StableId(AbiAuspex + "/reveal");
            x.Reveal = r;
            x.RevealAction = cb;
        }

        private static void ValidateAuspex(AuspexContent x)
        {
            var b = x.Beacon;
            Check(b.SimulationData.Faction == F.ImperialGuard && b.SpawnlordTags.Count == 0 && !HasTag<Tag.Set_Bombsquigs>(b.GameplayTags) && !HasTag<Tag.Set_SquigUnits>(b.GameplayTags)
                  && HasTag<Tag.Type_Flying>(b.GameplayTags), Beacon + ": faction, spawnlord tags or gameplay tags");
            var ui = Find<UIEntityData>(b.UnitySystemData);
            Check(ui.LocaKeyNameOverride == Beacon && ui.LocaKeyRoleOverride == Beacon && ui.CardIdentifier == CommissarCard, Beacon + ": texts or card");
            var a = x.Ability;
            var acts = a.Steps._list[0].Actions._list;
            Check(acts.Count == (x.Reveal != null ? 2 : 1) && acts[0].TryCast<SpawnBeaconUnitWithMoveTargetActionConfigData>()?.UnitData?.Pointer == b.Pointer
                  && (x.Reveal == null || acts[1].TryCast<CreateBuffActionConfigData>()?.MultipleComponentBasedBuffData?.Pointer == x.Reveal.Pointer)
                  && (a.OnCancelExecutionActions?._list?.Count ?? 0) == 0 && (a.OnFinishExecutionActions?._list?.Count ?? 0) == 0 && a.ShoutIdentifiers.Count == 0
                  && a.Steps._list[0].AlwaysUseFallbackDuration && a.Icon == AuspexIcon, AbiAuspex + ": actions, shouts, step or icon");
            if (x.Reveal != null)
            {
                var sets = x.Reveal.EachBuffComponents.ComponentSets;
                Check(sets.Count == 3 && TypeName(sets[0].Components[0]) == "InvisibleRangeBuffComponentData" && TypeName(sets[1].Components[0]) == "ConcealedRangeBuffComponentData"
                      && TypeName(sets[2].Components[0]) == "MarkerBuffComponentData", BuffAuspexReveal + ": sets");
            }
            CheckAbilityUpgrade(x.Upgrade, a, AuspexIcon);
            Check(x.Slot.PreInstalledUpgradeData?.Pointer == x.Upgrade.Pointer && x.Slot.SlotTag == "ability", UpgAuspex + ": slot");
        }

        /// <summary>The skull beacon, its ability, the TLS skull's CreateBuff action, both buff donors (before/after).</summary>
        private static string VanillaAuspexPrint()
        {
            var sb = new StringBuilder();
            var b = Get<UnitData>(SkullSource);
            var ui = Find<UIEntityData>(b.UnitySystemData);
            sb.Append("skull:").Append(b.SimulationData.Faction).Append('/').Append(b.GameplayTags?.Count).Append('/').Append(b.SpawnlordTags?.Count).Append('/')
              .Append(ui?.LocaKeyNameOverride).Append('/').Append(ui?.CardIdentifier);
            foreach (var id in new[] { SkullAbility, TlsSkullAbility })
            {
                // only the reveal needs the second one: without it the skull still gives vision
                var a = (id == SkullAbility ? Get<AbstractAbilityData>(id) : TryGet<AbstractAbilityData>(id))?.Cast<MultiStepAbilityData>();
                if (a == null) { sb.Append('\n').Append(id).Append(":-"); continue; }
                var step = a.Steps?._list?.Count > 0 ? a.Steps._list[0] : null;
                sb.Append('\n').Append(id).Append(':').Append(a.SimulationData._cooldown).Append('/').Append(a.SimulationData._range).Append('/')
                  .Append(a.OnCancelExecutionActions?._list?.Count).Append('/').Append(a.OnFinishExecutionActions?._list?.Count).Append('/').Append(a.ShoutIdentifiers?.Count)
                  .Append('/').Append(step?.AnimationClip != null).Append('/').Append(step?.ConditionalAnimations?._list?.Count).Append('/').Append(step?.NormalizedActionDelay).Append('/');
                var acts = step?.Actions?._list;
                for (int i = 0; acts != null && i < acts.Count; i++)
                {
                    sb.Append(TypeName(acts[i]));
                    var sp = acts[i]?.TryCast<SpawnBeaconUnitWithMoveTargetActionConfigData>();
                    if (sp != null) sb.Append('[').Append(sp.UnitData?._identifier).Append('/').Append(sp.SimulationData?.LifeTimeSimulationData).Append(']');
                    var cb = acts[i]?.TryCast<CreateBuffActionConfigData>();
                    if (cb != null) sb.Append('[').Append(cb.MultipleComponentBasedBuffData?._identifier).Append('/').Append(cb.SimulationData?.BuffDuration).Append(']');
                    sb.Append(',');
                }
            }
            foreach (var id in new[] { RevealShell, Destealth })
            {
                var m = TryGet<MultipleComponentBasedBuffData>(id);
                sb.Append('\n').Append(id).Append(':');
                if (m == null) { sb.Append('-'); continue; }
                var common = m.CommonComponents?._list;
                for (int i = 0; common != null && i < common.Count; i++) sb.Append(ComponentPrint(common[i])).Append(',');
                var sets = m.EachBuffComponents?.ComponentSets;
                for (int i = 0; sets != null && i < sets.Count; i++)
                {
                    sb.Append(" |");
                    for (int k = 0; sets[i]?.Components != null && k < sets[i].Components.Length; k++) sb.Append(ComponentPrint(sets[i].Components[k])).Append(',');
                }
            }
            return sb.ToString();
        }

        /// <summary>Beacon, reveal buff, ability, upgrade (every leaf before what names it); a failure drops the whole part (the
        /// ability would name an unregistered id, op_Explicit in battle).</summary>
        private static bool RegisterAuspex(AuspexContent x)
        {
            try
            {
                Register(x.Beacon);
                if (x.Reveal != null) Register(x.Reveal);
                Register<AbstractAbilityData>(x.Ability);
                Register(x.Upgrade);
                UnitSimulationData u = null;
                Check(AbstractSimulationData<UnitSimulationData>.TryGetEntry(Beacon, out u) && u != null && u.Faction == F.ImperialGuard, Beacon + ": sim faction");
                var a = AbilitySim<MultiStepAbilitySimulationData>(AbiAuspex);
                Check(a != null && a._cooldown == AuspexCooldown && a.Steps?.Count == 1, $"{AbiAuspex}: sim cooldown {a?._cooldown}, {a?.Steps?.Count} steps");
                var acts = a.Steps[0].Actions;
                var sp = acts?.Count > 0 ? acts[0]?.TryCast<SimAct.SpawnBeaconUnitWithMoveTargetActionConfigSimulationData>() : null;
                Check(sp != null && sp.UnitIdentifier == Beacon && sp.LifeTimeSimulationData == AuspexLife, $"{AbiAuspex}: sim spawn {sp?.UnitIdentifier}, life {sp?.LifeTimeSimulationData}");
                if (x.Reveal != null)
                {
                    var cb = acts.Count > 1 ? acts[1]?.TryCast<SimAct.CreateBuffActionConfigSimulationData>() : null;
                    Check(cb != null && cb.BuffIdentifier == BuffAuspexReveal && cb.BuffDuration == AuspexLife, $"{AbiAuspex}: sim reveal {cb?.BuffIdentifier}, {cb?.BuffDuration} s");
                }
                CheckAssignSim(UpgAuspex, AbiAuspex);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Auspex Servo-skull (M2.6) could not be registered; the Command Squad has no skull: " + e);
                return false;
            }
        }

        private static void PublishAuspex(AuspexContent x)
        {
            if (!Upgrades.Contains(UpgAuspex)) Upgrades.Add(UpgAuspex);      // the pre-install needs its whitelist entry
            if (!Buildable.Contains(Beacon)) Buildable.Add(Beacon);           // harmless; the M2.3 precedent of listing spawned units
            AuspexReveal = x.Reveal != null;
            AuspexReady = true;
        }
    }
}
