using System;
using System.Collections.Generic;
using System.Text;
using KingArt.BattleLib.Abilities;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Data;
using KingArt.Data;
using F = KingArt.BattleLib.Config.Faction;
using Object = UnityEngine.Object;
using SimAct = KingArt.BattleLib.Data.Actions;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.4 part C: the Lord Commissar, a third Guard hero (build 7087, research notes m24, final recipe section 5).
    /// One hero per match, as in vanilla: he is a third lobby choice and a third hero option at the HQ (the HQ shows only the
    /// chosen hero). A clone of Commander Cassius with his own model clone (CommissarHp, the Space Marine heavy bolt pistol and a
    /// power sword clone of Cassius's melee weapon), Summary Execution (the Gorkanaut's buff-and-self-damage shell with the
    /// Chaplain's +40 % damage buff), Iron Will (the Terminator Captain's attach aura) and the hero stratagem Iron Discipline
    /// (IgStratagems). Prepared, validated, registered and published in its own isolation: a failure leaves the two M1 heroes.
    /// </summary>
    internal static partial class IgContent
    {
        /// <summary>[P] M4: 1600 health and 1150 damage a minute before; heroes for his price have 2000 to 3500 and 2500 to 5000 (IgHeroes).</summary>
        internal const int CommissarHp = 2200;
        private const float CommissarSwordDamage = 2400f;
        internal const string Commissar = "unit_imp_commissar_skm", CommissarModel = "imp_commissar_skm", CommanderModel = "imp_commander_base",
            WpnCommissarSword = "wpn_imp_commissar_powersword_skm",
            AbiExecution = "abi_imp_commissar_execution_skm", UpgExecution = "upg_imp_commissar_execution_skm",
            AbiCommissarAttach = "abi_imp_commissar_attach_skm", UpgCommissarAttach = "upg_imp_commissar_attach_skm";
        /// <summary>His square card, the only one the lobby picker shows: the Guard emblem (the vanilla HQ's own card), so he differs from
        /// the Commander and the Veteran there. The Auspex skull uses it for both of its cards.</summary>
        internal const string CommissarCard = "UnitCardSpriteAtlas$$Icon_Campaign_ImperialGuard";
        /// <summary>M2.7: his tall card (squad bar, HQ production card, selection): the Veteran's. The emblem fills only the lower half of a
        /// tall card, behind the role icon, so his looked empty. One hero per match: the two never stand side by side.</summary>
        internal const string CommissarTallCard = "UnitCardSpriteAtlas$$Icon_UnitCard_IMP_Veteran";

        /// <summary>Fallback switch: false keeps imp_commander_base (700 HP, Cassius's weapons).</summary>
        internal static bool CommissarModelClone = true;
        internal static bool CommissarReady { get; private set; }
        /// <summary>The Commissar runs on his model clone (false: imp_commander_base).</summary>
        internal static bool CommissarCloned { get; private set; }
        /// <summary>Hero ids the lobby offers for the Guard, in this order (the first is the default; the picker maps an entry's
        /// index into this list, so a new hero goes last and only after it registered). Consts: safe static-init order.
        /// <see cref="Heroes"/> stays the two M1 heroes (SelfTestWargear checks exactly those).</summary>
        internal static readonly List<string> LobbyHeroes = new List<string> { Commander, Veteran };

        private sealed class CommissarContent
        {
            internal UnitData Unit;
            internal ModelData Model;                    // null: vanilla model
            internal WeaponSharedData Sword;             // with the model clone only
            internal AbstractAbilityData Execution, Attach;
            internal UpgradeData UpgExecution, UpgAttach;
            internal UnitBuildOptionData HqOption;       // set by HeadQuarters
            internal bool Cloned;
        }

        // ---- prepare ----------------------------------------------------------------------------------------

        private static CommissarContent PrepareCommissar()
        {
            string vanilla = VanillaCommissarPrint();
            var c = new CommissarContent();
            var u = c.Unit = Hero("unit_imp_commander_default", Commissar);   // hero flags, HeroData, vet_imp_commander, Hero_Any
            Check(u.Models.Count == 1 && u.Models[0].Model?._identifier == CommanderModel, "unit_imp_commander_default: expected one imp_commander_base");
            if (CommissarModelClone) TryModels("Lord Commissar", () =>   // a failure keeps imp_commander_base
            {
                // Cassius's own melee weapon (EnablingState -1 as every hero melee weapon: the SPM sergeant sword's 3 would
                // deal no damage while charging) with numbers of our own
                var sword = WeaponClone("wpn_imp_commander_melee", WpnCommissarSword, CommissarSwordDamage, 4);   // [P] per minute
                // the vanilla "Float|OVERRIDE_KEY_Damage|300.0" would win over ours in skirmish; CopyFrom (032CA160) copies
                // this collection to the sim at Register and clears first
                ClearOverride(sword._skirmishOverrides, "OVERRIDE_KEY_Damage", isFloat: true);
                // Cassius's prefab, portrait and archetype; own HP, the SPM heavy bolt pistol (never edited) and the sword clone
                var model = ModelClone(CommanderModel, CommissarModel, CommissarHp, new Dictionary<string, WeaponSharedData>
                {
                    ["wpn_imp_commander_plasmagun"] = Get<WeaponSharedData>("wpn_spm_bladeguard_hvyboltpistol"),   // 350 dpm, AP 3
                    ["wpn_imp_commander_melee"] = sword,
                });   // "Plasma Gun Ability" (wpn_imp_commander_plasmagun_abi) stays: only abi_imp_commander_plasma_overcharge fires it
                c.Sword = sword;
                c.Model = model;
                u.Models[0].Model = model;   // ModelAmount is a class
                c.Cloned = true;
            });

            // Summary Execution: the Gorkanaut "buff + self-damage" shell with the Chaplain's +40 % damage buff
            c.Execution = Copy<AbstractAbilityData>("abi_ork_gorkanaut_fire_rate_buff", AbiExecution);
            var ex = c.Execution.Cast<BuffAbilityData>();
            ex.MultipleComponentBasedBuffData = Get<Assets.Code.Data.Buff.MultipleComponentBasedBuffData>("buff_spm_chaplainuniq_boost_offence");
            var es = ex.SimulationData;
            Check(es.ApplicationTarget == BuffApplicationTarget.TargetAndAttached && es._duration == 10f, "gorkanaut ability: application target or duration");
            es._cooldown = 45f;                                   // [P] vanilla 20
            var start = ex.OnStartExecutionActions._list;         // [PlayVfx, DamageTarget 1000 / AP 100]
            Check(start.Count == 2 && start[0]?.TryCast<PlayVfxEffectActionConfigData>() != null
                  && start[1]?.TryCast<DamageTargetActionConfigData>() != null, "gorkanaut OnStart shape");
            start.RemoveAt(0);                                    // the Gorkanaut VFX
            start[0].Cast<DamageTargetActionConfigData>().SimulationData.Damage = 150f;   // [P] vanilla 1000; MustKillMember stays 0
            ex.OnCancelExecutionActions?._list?.Clear();          // the matching StopVfx (separate objects, separate lists)
            ex.OnFinishExecutionActions?._list?.Clear();
            ex.OnStartSfxAssignment = Get<AbstractAbilityData>("abi_imp_commander_battlecry_multistep").OnStartSfxAssignment;  // the Guard battle cry
            ex.ShoutIdentifiers.Clear();
            ex.ShoutIdentifiers.Add("voiceofcommand");            // a speaker_imp_commander event
            ex.AutoAbilityInfo = null;                            // the Gorkanaut's AI hint; null is vanilla-normal (termcpt attach buff)
            ex.Icon = "UpgradeIconsAtlas$$Icon_abi_spm_chaplainuniq_boost_offense";
            ex.ToolTipLocaKeyNameOverride = "";                   // -> tooltip_<id>_title/_content (00EB32D0/00EB3340)
            ex.ToolTipLocaKeyDescriptionOverride = "";
            c.UpgExecution = GuardUpgrade("upg_imp_commander_areabuff_ability", UpgExecution);   // faction 5, SlotTag "ability", Removable 0
            Check((c.UpgExecution.UpgradeEffects?._list?.Count ?? 0) == 1, "areabuff upgrade shape");
            (FirstEffect<AssignAbilityActionConfigData>(c.UpgExecution) ?? throw new InvalidOperationException("areabuff: no AssignAbility")).Ability = c.Execution;
            c.UpgExecution.Icon = ex.Icon;
            c.UpgExecution.LocaKeyNameOverride = UpgExecution;    // -> id_name / id_description (IgText)
            c.UpgExecution.LocaKeyDescriptionOverride = UpgExecution;

            // Iron Will: the Terminator Captain's attach aura (+20 % damage, -10 % damage taken, OnlyAttached, no tag filter)
            c.Attach = Copy<AbstractAbilityData>("abi_spm_termcptuniq_attach_buff", AbiCommissarAttach);
            c.Attach.Icon = "UpgradeIconsAtlas$$Icon_abi_imp_commander_attach";
            c.Attach.ToolTipLocaKeyNameOverride = "";
            c.Attach.ToolTipLocaKeyDescriptionOverride = "";
            c.UpgAttach = GuardUpgrade("upg_spm_termcptuniq_attach_buff", UpgCommissarAttach);  // faction 5, SlotTag "attach", Removable 1
            Check((c.UpgAttach.UpgradeEffects?._list?.Count ?? 0) == 1, "termcpt attach upgrade shape");
            (FirstEffect<AssignAbilityActionConfigData>(c.UpgAttach) ?? throw new InvalidOperationException("termcpt attach: no AssignAbility")).Ability = c.Attach;
            c.UpgAttach.Icon = c.Attach.Icon;
            c.UpgAttach.LocaKeyNameOverride = UpgCommissarAttach;
            c.UpgAttach.LocaKeyDescriptionOverride = UpgCommissarAttach;

            // the unit: armour, texts, card, slots
            u.SimulationData._armor = 5;                          // [P] ROSTER 1.5 (source 6)
            // M4: Cassius fights as a marksman (50 m, no charge). The Commissar's pistol is a melee fighter's and stays silent in that style: he stood
            // before Ork shootas until he fell and did no damage at all (plan m3's duels). Now he fights as its owners, the Bladeguard, do; on Cassius's
            // model, with Cassius's gun, he keeps Cassius's style.
            FightInMelee(u, c.Cloned);
            var ui = Find<UIEntityData>(u.UnitySystemData) ?? throw new InvalidOperationException(Commissar + " has no UIEntityData");
            OwnText(ui, Commissar);
            ui.LocaKeyRoleOverride = Commissar;                   // unit_imp_commissar_skm_role
            ui._cachedLocaKeyRole = null;
            ui.MainIcon = "IngameHUDAtlas$$Generic_Icon_LightMelee";
            ui.CardIdentifier = CommissarTallCard;
            ui.CardSquareIdentifier = CommissarCard;
            var slots = HeroSlots(u);                             // after Hero(): [ability: areabuff]
            Check(slots.Count == 1 && slots[0].PreInstalledUpgradeData?._identifier == "upg_imp_commander_areabuff_ability", "Commissar slots after Hero()");
            slots[0].PreInstalledUpgradeData = c.UpgExecution;    // Summary Execution replaces Voice of Command
            var donor = Object.Instantiate(Get<UnitData>("unit_spm_termcptuniq_default").Cast<Object>()).Cast<UnitData>();
            UpgradeSlotData attach = null;
            foreach (var s in HeroSlots(donor)) if (s?.SlotType == UpgradeSlotType.AttachBuff) attach = s;
            Check(attach != null && attach.SlotTag == "attach" && (attach.AvailableUpgradeOptions?._list?.Count ?? 0) == 0, "termcpt: AttachBuff slot shape");
            attach.PreInstalledUpgradeData = c.UpgAttach;
            attach.IgnoreUpgradeActions = false;                  // as the donor
            slots.Add(attach);                                    // a class list (the M2.3 EquipmentSlot precedent)
            ValidateCommissar(c);
            Check(VanillaCommissarPrint() == vanilla, "a Commissar edit reached vanilla data");
            return c;
        }

        private static void FightInMelee(UnitData u, bool melee)
        {
            u.SimulationData.DefaultStyle = melee ? CombatStyle.Melee : CombatStyle.Ranged;
            u.SimulationData.IsMeleeSpecialist = melee;
            u.SimulationData._rangedCombatRange = melee ? 35f : Get<UnitData>("unit_imp_commander_default").SimulationData._rangedCombatRange;
        }

        // ---- validation (throws: the Commissar is left out) ----------------------------------------------------

        private static void ValidateCommissar(CommissarContent c)
        {
            var u = c.Unit;
            if (c.Cloned)
            {
                var w = c.Sword;
                Check(w.Damage == CommissarSwordDamage && w.ArmorPenetration == 4 && (int)w.EnablingState == -1 && ((int)w.Extensions & 0x40) == 0,
                    $"{WpnCommissarSword}: {w.Damage}, AP {w.ArmorPenetration}, enabling state {(int)w.EnablingState}, extensions {(int)w.Extensions}");
                var e = w._skirmishOverrides?._serializedOverrideEntries;
                for (int i = 0; e != null && i < e.Length; i++)
                    Check(e[i] == null || !e[i].Contains("|OVERRIDE_KEY_Damage|"), WpnCommissarSword + ": a damage override entry is left");
                float fv;
                Check(w._skirmishOverrides == null || !w._skirmishOverrides.TryGetFloatOverride("OVERRIDE_KEY_Damage", out fv), WpnCommissarSword + ": a damage override is left");
                var m = c.Model;
                var weapons = ModelWeapons(m);
                weapons.Sort(StringComparer.Ordinal);
                Check(m.SimulationData._maxHealth == CommissarHp && string.Join(",", weapons) == $"wpn_imp_commander_plasmagun_abi,{WpnCommissarSword},wpn_spm_bladeguard_hvyboltpistol",
                    $"{CommissarModel}: {m.SimulationData._maxHealth} HP, weapons [{string.Join(", ", weapons)}]");
                Check(Find<WeaponData>(m.UnitySystemData, x => x.WeaponSharedData != null && x.WeaponSharedData.Pointer == c.Sword.Pointer) != null, CommissarModel + ": not the sword clone");
                Check(m.ArmyPainterArchetypeConfig != null && m.ArmyPainterArchetypeConfig.Pointer == Get<ModelData>(CommanderModel).ArmyPainterArchetypeConfig?.Pointer,
                    CommissarModel + ": not Cassius's painter archetype");
                Check(u.Models[0].Model.Pointer == m.Pointer, Commissar + ": not on the model clone");
            }
            var ex = c.Execution.Cast<BuffAbilityData>();
            var start = ex.OnStartExecutionActions?._list;
            Check(start != null && start.Count == 1 && start[0]?.TryCast<DamageTargetActionConfigData>()?.SimulationData?.Damage == 150f
                  && (ex.OnCancelExecutionActions?._list?.Count ?? 0) == 0 && (ex.OnFinishExecutionActions?._list?.Count ?? 0) == 0,
                AbiExecution + ": actions");
            Check(ex.MultipleComponentBasedBuffData != null && ex.MultipleComponentBasedBuffData.Pointer == Get<Assets.Code.Data.Buff.MultipleComponentBasedBuffData>("buff_spm_chaplainuniq_boost_offence").Pointer
                  && ex.SimulationData._cooldown == 45f && ex.AutoAbilityInfo == null && !string.IsNullOrEmpty(ex.Icon)
                  && ex.ToolTipLocaKeyNameOverride == "" && ex.ToolTipLocaKeyDescriptionOverride == "", AbiExecution + ": buff, cooldown, AI hint, icon or tooltip keys");
            var at = c.Attach.Cast<BuffAbilityData>();
            Check(at.MultipleComponentBasedBuffData?._identifier == "buff_spm_termcptuniq_attach_buff" && at.SimulationData.ApplicationTarget == BuffApplicationTarget.OnlyAttached,
                AbiCommissarAttach + ": buff or application target");
            foreach (var (up, tag, ability) in new[] { (c.UpgExecution, "ability", c.Execution), (c.UpgAttach, "attach", c.Attach) })
                Check(up.SimulationData.Faction == F.ImperialGuard && up.SimulationData.SlotTag == tag
                      && FirstEffect<AssignAbilityActionConfigData>(up)?.Ability?.Pointer == ability.Pointer
                      && up.LocaKeyNameOverride == up.Identifier && up.LocaKeyDescriptionOverride == up.Identifier,
                    $"{up.Identifier}: faction {up.SimulationData.Faction}, tag {up.SimulationData.SlotTag}, ability or text stems");
            Check(u.SimulationData.IsHeroUnit && u.SpawnlordTags.Count == 1 && u.SpawnlordTags[0]?.type != null
                  && u.SpawnlordTags[0].type.Equals(Il2CppInterop.Runtime.Il2CppType.Of<KingArt.BattleLib.Public.SpawnlordTag.Hero_Any>()),
                Commissar + ": hero flag or spawnlord tags (expected only Hero_Any)");
            Check(Find<PopulationCostOptionData>(u.UnitySystemData) == null, Commissar + " has a population cost");
            var slots = HeroSlots(u);
            Check(slots.Count == 2 && slots[0].SlotTag == "ability" && slots[0].PreInstalledUpgradeData?.Pointer == c.UpgExecution.Pointer
                  && slots[1].SlotTag == "attach" && slots[1].SlotType == UpgradeSlotType.AttachBuff && slots[1].PreInstalledUpgradeData?.Pointer == c.UpgAttach.Pointer,
                Commissar + ": slots");
            var ui = Find<UIEntityData>(u.UnitySystemData);
            Check(ui.AttachAbility?._identifier == "abi_imp_commander_attach_character", Commissar + ": attach ability " + ui.AttachAbility?._identifier);
            Check(ui.CardIdentifier == CommissarTallCard && ui.CardSquareIdentifier == CommissarCard && ui.LocaKeyNameOverride == Commissar
                  && ui.LocaKeyRoleOverride == Commissar, Commissar + ": cards or text keys");
            Check(u.SimulationData._armor == 5, Commissar + ": armour");
        }

        /// <summary>A text print of the vanilla objects the Commissar copies from or reads (compared before and after).</summary>
        private static string VanillaCommissarPrint()
        {
            var sb = new StringBuilder();
            var cmd = Get<ModelData>(CommanderModel);
            sb.Append("model:").Append(cmd.SimulationData._maxHealth).Append('/').Append(string.Join(",", ModelWeapons(cmd)));
            var melee = Get<WeaponSharedData>("wpn_imp_commander_melee");
            float fv = -1f;
            bool ov = melee._skirmishOverrides != null && melee._skirmishOverrides.TryGetFloatOverride("OVERRIDE_KEY_Damage", out fv);
            sb.Append("\nmelee:").Append(melee.Damage).Append('/').Append(melee.ArmorPenetration).Append('/').Append((int)melee.EnablingState)
              .Append('/').Append(ov ? fv : -1f);
            var e = melee._skirmishOverrides?._serializedOverrideEntries;
            for (int i = 0; e != null && i < e.Length; i++) sb.Append('|').Append(e[i]);
            var gork = Get<AbstractAbilityData>("abi_ork_gorkanaut_fire_rate_buff").Cast<BuffAbilityData>();
            var gs = gork.OnStartExecutionActions?._list;
            sb.Append("\ngork:").Append(gs?.Count).Append('/').Append(gs != null && gs.Count > 1 ? gs[1]?.TryCast<DamageTargetActionConfigData>()?.SimulationData?.Damage : null)
              .Append('/').Append(gork.SimulationData._cooldown).Append('/').Append(gork.OnCancelExecutionActions?._list?.Count).Append('/')
              .Append(gork.OnFinishExecutionActions?._list?.Count).Append('/').Append(gork.MultipleComponentBasedBuffData?._identifier).Append('/')
              .Append(gork.ShoutIdentifiers?.Count).Append('/').Append(gork.AutoAbilityInfo?._identifier);
            sb.Append("\ntermcpt:").Append(Get<AbstractAbilityData>("abi_spm_termcptuniq_attach_buff").Cast<BuffAbilityData>().MultipleComponentBasedBuffData?._identifier);
            var area = Get<UpgradeData>("upg_imp_commander_areabuff_ability");
            sb.Append("\nareabuff:").Append(FirstEffect<AssignAbilityActionConfigData>(area)?.Ability?._identifier).Append('/').Append(area.SimulationData.Faction);
            var tup = Get<UpgradeData>("upg_spm_termcptuniq_attach_buff");
            sb.Append("\ntermcpt upgrade:").Append(FirstEffect<AssignAbilityActionConfigData>(tup)?.Ability?._identifier).Append('/').Append(tup.SimulationData.Faction);
            var cu = Get<UnitData>("unit_imp_commander_default");
            sb.Append("\ncommander:").Append(HeroSlots(cu).Count).Append('/').Append(cu.Models[0]?.Model?._identifier);
            foreach (var s in HeroSlots(Get<UnitData>("unit_spm_termcptuniq_default")))
                sb.Append("\ntermcpt slot:").Append(s?.SlotTag).Append('/').Append((int)(s?.SlotType ?? 0)).Append('/').Append(s?.PreInstalledUpgradeData?._identifier);
            return sb.ToString();
        }

        // ---- register, drop, publish ------------------------------------------------------------------------

        /// <summary>Leaves first; a failing model clone leaves him on imp_commander_base. False (logged) on any other failure.</summary>
        private static bool RegisterCommissar(CommissarContent c)
        {
            try
            {
                if (c.Model != null)
                {
                    try
                    {
                        Register(c.Sword);   // the model's WeaponData names it
                        Register(c.Model);
                    }
                    catch (Exception e)
                    {
                        Plugin.Logger.LogError("Lord Commissar: model clone failed; he keeps imp_commander_base (700 HP, Cassius's weapons): " + e);
                        c.Unit.Models[0].Model = Get<ModelData>(CommanderModel);
                        c.Cloned = false;
                        FightInMelee(c.Unit, false);
                    }
                }
                Register(c.Execution);
                Register(c.Attach);
                Register(c.UpgExecution);
                Register(c.UpgAttach);
                Register(c.Unit);
                CheckCommissarSim(c);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Lord Commissar (M2.4) could not be registered; not offered: " + e);
                return false;
            }
        }

        /// <summary>After a failed registration: the (unregistered) HQ loses the third hero option. Throws unless the two M1
        /// hero options are left.</summary>
        private static void DropCommissar(CommissarContent c, StructureData hq)
        {
            RemoveAll(hq.UnitySystemData, i => i != null && i.Pointer == c.HqOption.Pointer);
            int heroes = 0;
            foreach (var item in Items(hq.UnitySystemData))
            {
                var o = item?.TryCast<UnitBuildOptionData>();
                if (o != null && HeroCondition(o) != null) heroes++;
            }
            Check(heroes == 2, $"{Hq} holds {heroes} hero options after dropping the Commissar, expected 2");
        }

        private static void PublishCommissar(CommissarContent c)
        {
            LobbyHeroes.Add(Commissar);                                     // last (the picker's index mapping)
            Buildable.Add(Commissar);                                       // production whitelist Visible
            Upgrades.AddRange(new[] { UpgExecution, UpgCommissarAttach });  // a non-empty upgrades whitelist is the exact set; pre-installs need it (0335FCF0)
            CommissarCloned = c.Cloned;
            CommissarReady = true;
        }

        /// <summary>What the simulation made of the Commissar (throws: he is dropped, Iron Discipline with him).</summary>
        private static void CheckCommissarSim(CommissarContent c)
        {
            UnitSimulationData u = null;
            Check(AbstractSimulationData<UnitSimulationData>.TryGetEntry(Commissar, out u) && u != null, Commissar + " has no simulation data");
            string model = u.Models != null && u.Models.Length == 1 ? u.Models[0]?.ModelDataIdentifier : null;
            Check(u.Faction == F.ImperialGuard && u.IsHeroUnit && u._armor == 5 && model == (c.Cloned ? CommissarModel : CommanderModel),
                $"{Commissar}: faction {u.Faction}, hero {u.IsHeroUnit}, armour {u._armor}, model {model}");
            Check((u.DefaultStyle == CombatStyle.Melee) == c.Cloned && u.IsMeleeSpecialist == c.Cloned && (u._rangedCombatRange == 35f) == c.Cloned, $"{Commissar}: style {u.DefaultStyle}, specialist {u.IsMeleeSpecialist}, range {u._rangedCombatRange}");
            if (c.Cloned)
            {
                ModelSimulationData m = null;
                Check(AbstractSimulationData<ModelSimulationData>.TryGetEntry(CommissarModel, out m) && m != null && m._maxHealth == CommissarHp, $"{CommissarModel}: sim max health {m?._maxHealth}");
                WeaponSharedSimulationData w = null;
                Check(AbstractSimulationData<WeaponSharedSimulationData>.TryGetEntry(WpnCommissarSword, out w) && w != null && w._damage == CommissarSwordDamage && w._armorPenetration == 4,
                    $"{WpnCommissarSword}: sim damage {w?._damage}, AP {w?._armorPenetration}");
            }
            // the sim slots, in the SelfTestWargear text format
            var slots = Find<UpgradeSlotsData>(c.Unit.UnitySystemData)?.SimulationData?.UpgradeSlots;
            var text = new List<string>();
            for (int i = 0; slots != null && i < slots.Length; i++) text.Add($"{slots[i]?.SlotTag}: {slots[i]?.PreInstalledUpgradeIdentifier}");
            string layout = string.Join("; ", text);
            Check(layout == $"ability: {UpgExecution}; attach: {UpgCommissarAttach}", $"{Commissar} sim slots: {layout}");
            foreach (var (id, ability) in new[] { (UpgExecution, AbiExecution), (UpgCommissarAttach, AbiCommissarAttach) })
            {
                UpgradeSimulationData s = null;
                Check(AbstractSimulationData<UpgradeSimulationData>.TryGetEntry(id, out s) && s != null, id + " has no simulation data");
                string assigned = null;
                for (int i = 0; s.UpgradeEffects != null && i < s.UpgradeEffects.Length && assigned == null; i++)
                    assigned = s.UpgradeEffects[i]?.TryCast<SimAct.AssignAbilityActionConfigSimulationData>()?.AbilityIdentifier;
                Check(s.Faction == F.ImperialGuard && assigned == ability, $"{id}: faction {s.Faction}, ability {assigned}");
            }
            // abilities have one sim registry
            var ex = AbilitySim<BuffAbilitySimulationData>(AbiExecution);
            Check(ex != null && ex._cooldown == 45f && ex._duration == 10f && ex.ApplicationTarget == BuffApplicationTarget.TargetAndAttached,
                $"{AbiExecution}: buff sim {(ex == null ? "missing" : $"cooldown {ex._cooldown}, duration {ex._duration}, {ex.ApplicationTarget}")}");
            var at = AbilitySim<BuffAbilitySimulationData>(AbiCommissarAttach);
            Check(at != null && at.ApplicationTarget == BuffApplicationTarget.OnlyAttached, $"{AbiCommissarAttach}: buff sim {at?.ApplicationTarget}");
        }

        // ---- self-test after registration (non-fatal) ----------------------------------------------------------

        private static void SelfTestCommissar(List<string> problems)
        {
            string lobby = string.Join(",", LobbyHeroes);
            if (lobby != $"{Commander},{Veteran},{Commissar}") problems.Add($"lobby heroes [{lobby}]");
            var heroes = new List<string>();
            foreach (var item in Items(Get<StructureData>(Hq).UnitySystemData))
            {
                var o = item?.TryCast<UnitBuildOptionData>();
                if (o != null && HeroCondition(o) != null) heroes.Add(o.SimulationData?.UnitIdentifier);
            }
            if (string.Join(",", heroes) != $"{Commander},{Veteran},{Commissar}") problems.Add($"{Hq} hero options [{string.Join(", ", heroes)}]");
            if (!Buildable.Contains(Commissar)) problems.Add(Commissar + " missing from the production list");
            foreach (var u in new[] { UpgExecution, UpgCommissarAttach })
                if (!Upgrades.Contains(u)) problems.Add(u + " missing from the Guard's upgrade list");
            if (CommissarCloned)
            {
                WeaponSharedSimulationData w = null;
                float fv;
                if (AbstractSimulationData<WeaponSharedSimulationData>.TryGetEntry(WpnCommissarSword, out w) && w?._skirmishOverrides != null
                    && w._skirmishOverrides.TryGetFloatOverride("OVERRIDE_KEY_Damage", out fv))
                    problems.Add($"Commissar sword keeps a skirmish damage override ({fv})");
            }
        }
    }
}
