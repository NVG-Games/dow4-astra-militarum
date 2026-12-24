using System;
using System.Collections.Generic;
using System.Text;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Data;
using KingArt.Data;
using F = KingArt.BattleLib.Config.Faction;
using SimAct = KingArt.BattleLib.Data.Actions;
using Tag = KingArt.BattleLib.Public.Tag;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.6 part B (build 7087, research notes m26, final recipe section 5): Cadian Sharpshooters, three marksmen with
    /// las-fusils, T2 at the Infantry Command (card 6). Their model clone's lasgun mount carries a las-fusil clone (105 per shot,
    /// AP 6, standing only); the moving mount carries the Aimed Shot weapon (300, AP 8), which never fires until the Aimed Shot
    /// ability triggers it (Triggerable: WeaponExtensionSystem_Triggerable.CanAttack 0352B310). The Phobos captain's CP-income
    /// buff (buff_spm_phoboscptuniq_strategist) is never referenced. Prepared, validated, registered and published like the M2.4
    /// squads, in its own isolation.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string Sharpshooters = "unit_imp_sharpshooters_skm", MdlSharpshooter = "imp_guardsman_sharpshooter_skm",
            WpnLasFusil = "wpn_imp_sharpshooter_lasfusil_skm", WpnAimedShot = "wpn_imp_sharpshooter_aimedshot_skm",
            AbiAimedShot = "abi_imp_sharpshooter_aimedshot_skm", UpgAimedShot = "upg_imp_sharpshooter_aimedshot_skm";
        private const string LasFusil = "wpn_spm_eliminator_lasfusil", SniperShot = "abi_spm_phoboscptuniq_snipershot", AreaBuffUpgrade = "upg_imp_commander_areabuff_ability";
        /// <summary>Fallback switch: false gives no ability, upgrade or slot (the aimed weapon never fires without a trigger).</summary>
        internal const bool SharpshootersAimedShot = true;
        internal const float AimedShotCooldown = 30f;   // [P]
        /// <summary>Seconds after which a triggered aimed weapon gives up, counted from the trigger and again from its shot. The las-fusil has
        /// none (0: it is never triggered). The ability ends with the last weapon it triggered, and only that weapon's shot counts for the
        /// cooldown (PlanExecutionInternal 00935AA0). With 0 nothing ends it when the target dies by another marksman's shot, or leaves
        /// sight or the line of fire, before that one has fired (up to 1 s), and a target killed by it holds the squad for 9 s (recovery,
        /// then ResetCooldown): its las-fusils and its behaviour are off all that time. Giving up before that shot costs no cooldown: the
        /// game asks for the ability again (+0x23A), which drops a target that is dead or out of sight. The value must outlast the 4 s
        /// recovery (Triggerable.FinalizeTick 0352C020, Attacked 0352BF50, BurstIntervalExtension.Prepare 032B2030 [V 7153]; the Phobos
        /// weapon has 4).</summary>
        internal const float AimedShotFailTime = 5f;   // [P]
        internal static bool SharpshootersReady { get; private set; }

        private static SquadContent PrepareSharpshooters(TierContent t)
        {
            string vanilla = VanillaSniperPrint(), vInf = VanillaInfantryPrint();
            var p = new SquadContent { Id = Sharpshooters, Part = "Cadian Sharpshooters", NoModelFallback = true };
            var u = p.Unit = Copy<UnitData>(CadiansSource, Sharpshooters);
            CheckOwnUnitLists(u, CadiansSource);                          // D16, before the first write
            var ms = u.Models;
            var vcad = Get<UnitData>(CadiansSource);
            Check(ms.Count == 2 && ms[0].Model?._identifier == Trooper && ms[0].Amount == 19
                  && ms[1].Model?._identifier == SergeantModel && ms[1].Amount == 1 && vcad.Models?.Count == 2, CadiansSource + " changed shape: " + ModelsOf(u));
            // D16 for the other objects written below: the model list and its entries (56-58), the unit sim (armour, range,
            // rating) and the UIEntityData SquadText renames
            CheckOwn(Sharpshooters, (ms, vcad.Models, "model list"), (ms[0], vcad.Models[0], "model entry 0"), (ms[1], vcad.Models[1], "model entry 1"),
                (u.SimulationData, vcad.SimulationData, "unit simulation data"),
                (Find<UIEntityData>(u.UnitySystemData), Find<UIEntityData>(vcad.UnitySystemData), "UIEntityData"));
            u.SpawnlordTags.Clear();                                      // the Cadians' spawn tags: never in a spawn pool
            AddTag(u.GameplayTags, TypeRef<Tag.Set_StarterUnits>());      // D-E6: a gameplay tag (Flak +1; ValidateSquadCommon needs it)

            // weapons: the lasgun mount fires the las-fusil; the moving mount holds the aimed shot, silent until triggered
            var fusil = WeaponClone(LasFusil, WpnLasFusil, 105f, 6);     // per shot; range 90, standing only, setup 2 s
            var aimed = WeaponClone(LasFusil, WpnAimedShot, 300f, 8);    // [P] (D7)
            aimed.MainWeapon = false;
            aimed.Extensions |= WeaponExtensionType.Triggerable;         // Triggerable, not MainWeapon, keeps it silent [V 0352B310]
            aimed.MaxRange = 90f;
            aimed.SetupDuration = 0f;
            aimed.TriggerFailedTime = AimedShotFailTime;
            Check((aimed.Buffs?._list?.Count ?? 0) == 0 && (fusil.Buffs?._list?.Count ?? 0) == 0, LasFusil + " has weapon buffs");
            var model = ModelClone(Trooper, MdlSharpshooter, 45, new Dictionary<string, WeaponSharedData>
            {
                ["wpn_imp_guardsman_lasgun"] = fusil, ["wpn_imp_guardsman_lasgun_moving"] = aimed,   // melee kept; no moving fire
            });
            // a weapon model for each marksman. The trooper's mounts are shared by the squad (CanBeSharedWithOtherMembers), which suits a
            // weapon with damage per minute: the members multiply it. One with damage per shot hits once per weapon model, whoever carries
            // it (RegisterWeapon 0325FED0; SimpleDamage.Attack 03529CD0 +0x6C8 -> HandleSignatureWeapon [V 7153]), so runs 1 and 2 had one
            // las-fusil and one aimed shot for the three of them. The vanilla Eliminators' las-fusil mount is not shared either [V dump].
            var mounts = MountsOf(model, fusil, aimed);
            var trooperMounts = MountsOf(Get<ModelData>(Trooper));
            Check(mounts.Count == 2, $"{MdlSharpshooter}: {mounts.Count} las-fusil mounts, expected 2");
            foreach (var mount in mounts)
            {
                foreach (var v in trooperMounts) CheckOwn(MdlSharpshooter, (mount, v, "weapon mount"));
                mount.CanBeSharedWithOtherMembers = false;            // ReadFromSharedData (01189F10) copies it to the sim at Register
            }
            ms[0].Model = model;
            ms[0].Amount = 3;
            ms.RemoveAt(1);                                               // ModelAmount is a class: RemoveAt is safe
            var pop = Find<PopulationCostOptionData>(u.UnitySystemData);
            var vpop = Find<PopulationCostOptionData>(Get<UnitData>(CadiansSource).UnitySystemData);
            Check(pop?.SimulationData != null, CadiansSource + " has no population cost");
            CheckOwn(Sharpshooters, (pop, vpop, "population cost"), (pop.SimulationData, vpop?.SimulationData, "population simulation data"));
            pop.SimulationData._amount = 1;                               // [P] ROSTER 1.5 (Cadians 2)

            // Aimed Shot: ability, upgrade and a one-cell slot holder (all built before the unit's lists are touched again)
            TriggerWeaponAbilityData abi = null;
            UpgradeData upg = null;
            UpgradeSlotsData holder = null;
            if (SharpshootersAimedShot)
            {
                abi = Copy<AbstractAbilityData>(SniperShot, AbiAimedShot).Cast<TriggerWeaponAbilityData>();
                var va = Get<AbstractAbilityData>(SniperShot).Cast<TriggerWeaponAbilityData>();
                CheckOwn(AbiAimedShot, (abi.SimulationData, va.SimulationData, "simulation data"),
                    (abi.OnStartExecutionActions, va.OnStartExecutionActions, "OnStart wrapper"), (abi.OnStartExecutionActions?._list, va.OnStartExecutionActions?._list, "OnStart list"),
                    (abi.OnFinishExecutionActions, va.OnFinishExecutionActions, "OnFinish wrapper"), (abi.OnFinishExecutionActions?._list, va.OnFinishExecutionActions?._list, "OnFinish list"),
                    (abi.ShoutIdentifiers, va.ShoutIdentifiers, "shouts"), (abi.WeaponsToDisable, va.WeaponsToDisable, "weapons to disable"));
                abi.Weapon = aimed;
                var off = new Il2CppSystem.Collections.Generic.List<WeaponSharedData>();
                off.Add(fusil);                                           // a class list
                abi.WeaponsToDisable = off;                               // TriggerWeaponAbilityData.ModifySimulationData (00EBA450) refills the sim ids
                abi.OnStartExecutionActions._list.Clear();                // the SPM SetAnimatorParameter SA_boltsniper and the 40/s damage over time
                abi.OnFinishExecutionActions._list.Clear();               // SyncBurstIntervalBreak between the Phobos weapons
                abi.SimulationData._cooldown = AimedShotCooldown;
                abi.ShoutIdentifiers.Clear();
                abi.AutoAbilityInfo = null;                               // AI is M3; null is vanilla-normal
                abi.ToolTipLocaKeyNameOverride = "";                      // -> tooltip_<id>_title/_content
                abi.ToolTipLocaKeyDescriptionOverride = "";               // the icon stays Icon_abi_spm_phoboscptuniq_snipershot
                upg = AbilityUpgrade(UpgAimedShot, abi, abi.Icon);
                var donor = DonorCopy<UnitData>("unit_imp_commander_default");
                var slot = OwnSlot(donor, "unit_imp_commander_default", s => s.PreInstalledUpgradeData?._identifier == AreaBuffUpgrade, "areabuff");
                Check(CondCount2(slot) == 0, "unit_imp_commander_default: the areabuff slot offers options");
                holder = Find<UpgradeSlotsData>(donor.UnitySystemData);
                var vh = Find<UpgradeSlotsData>(Get<UnitData>("unit_imp_commander_default").UnitySystemData);
                CheckOwn("Sharpshooter slot holder", (holder, vh, "holder"), (holder?.UpgradeSlots, vh?.UpgradeSlots, "wrapper"),
                    (holder?.UpgradeSlots?._list, vh?.UpgradeSlots?._list, "list"));
                holder.UpgradeSlots._list.Clear();
                holder.UpgradeSlots._list.Add(slot);
                slot.PreInstalledUpgradeData = upg;
                slot.IgnoreUpgradeActions = false;
                holder.Id = StableId(Sharpshooters + "/slots");
            }
            RemoveAll(u.UnitySystemData, i => i?.TryCast<UpgradeSlotsData>() != null);   // no wargear, no extra-model placeholders
            if (holder != null) u.UnitySystemData.Add(holder);            // a class list
            var s2 = u.SimulationData;
            s2._armor = p.Armour = 1;                                     // [P] ROSTER 1.5; +1 with Flak (Set_StarterUnits)
            s2._rangedCombatRange = 90f;                                  // closes to las-fusil range
            s2.RatingForSkirmish = p.Rating = 6;                          // [P]
            SquadText(u, CadiansSource, "IngameHUDAtlas$$Generic_Icon_Sniper");   // the cards stay the Guardsman's
            p.Option = InfantryOption(u, 15f, 150f, 10f, t.Tactica);      // [P] ROSTER 1.5; T2
            p.Weapons.AddRange(new[] { fusil, aimed });
            p.AddModel(model, 45);
            p.Cloned = true;
            if (abi != null) { p.Extra.Add(abi); p.ExtraUpgrades.Add(upg); }
            p.SimCheck = CheckSharpshooterSim;
            ValidateSharpshooters(p, t);
            CheckVanilla(vanilla, VanillaSniperPrint(), "Sharpshooters");
            CheckVanilla(vInf, VanillaInfantryPrint(), "Sharpshooters (infantry)");
            return p;
        }

        private static int CondCount2(UpgradeSlotData s) => s?.AvailableUpgradeOptions?._list?.Count ?? 0;

        /// <summary>The model's weapon mounts, or only those that carry one of these weapons.</summary>
        private static List<WeaponData> MountsOf(ModelData m, params WeaponSharedData[] weapons)
        {
            var found = new List<WeaponData>();
            foreach (var item in Items(m.UnitySystemData))
            {
                var wd = item?.TryCast<WeaponData>();
                if (wd != null && (weapons.Length == 0 || Array.Exists(weapons, w => w.Pointer == wd.WeaponSharedData?.Pointer))) found.Add(wd);
            }
            return found;
        }

        /// <summary>An ability upgrade from the Commander's Voice of Command (areabuff: faction 5 after GuardUpgrade, SlotTag
        /// "ability", one AssignAbility): own name and description stems, the ability and the given icon (D-E4: never the donor's
        /// Voice of Command icon). AssignAbility's ModifySimulationData (00EB4E30) recomputes the ability type.</summary>
        private static UpgradeData AbilityUpgrade(string id, AbstractAbilityData ability, string icon)
        {
            var u = GuardUpgrade(AreaBuffUpgrade, id, ownName: true);
            u.LocaKeyDescriptionOverride = id;                            // -> id_description (IgText)
            Check((u.UpgradeEffects?._list?.Count ?? 0) == 1, AreaBuffUpgrade + " changed shape");
            var assign = FirstEffect<AssignAbilityActionConfigData>(u) ?? throw new InvalidOperationException(AreaBuffUpgrade + ": no AssignAbility");
            CheckOwn(id, (assign, FirstEffect<AssignAbilityActionConfigData>(Get<UpgradeData>(AreaBuffUpgrade)), "AssignAbility"));
            assign.Ability = ability;
            u.Icon = icon;
            return u;
        }

        /// <summary>The upgrade is faction 5, tag ability, assigns the ability, own text stems, the icon.</summary>
        private static void CheckAbilityUpgrade(UpgradeData u, AbstractAbilityData ability, string icon)
        {
            Check(u.SimulationData.Faction == F.ImperialGuard && u.SimulationData.SlotTag == "ability"
                  && FirstEffect<AssignAbilityActionConfigData>(u)?.Ability?.Pointer == ability.Pointer
                  && u.LocaKeyNameOverride == u.Identifier && u.LocaKeyDescriptionOverride == u.Identifier && u.Icon == icon,
                $"{u.Identifier}: faction {u.SimulationData.Faction}, tag {u.SimulationData.SlotTag}, ability, text stems or icon {u.Icon}");
        }

        private static void ValidateSharpshooters(SquadContent p, TierContent t)
        {
            var u = p.Unit;
            ValidateSquadCommon(p, $"{MdlSharpshooter} 3", 15f, 150f, 10f);
            WeaponSharedData fusil = p.Weapons[0], aimed = p.Weapons[1];
            Check(fusil.Damage == 105f && fusil.ArmorPenetration == 6 && fusil.MaxRange == 90f && fusil.MainWeapon,
                $"{WpnLasFusil}: {fusil.Damage}, AP {fusil.ArmorPenetration}, range {fusil.MaxRange}, main {fusil.MainWeapon}");
            int ext = (int)aimed.Extensions;
            Check(!aimed.MainWeapon && (ext & 4096) != 0 && (ext & 64) == 0 && aimed.Damage == 300f && aimed.ArmorPenetration == 8
                  && aimed.MaxRange == 90f && aimed.SetupDuration == 0f && aimed.TriggerFailedTime == AimedShotFailTime && (aimed.Buffs?._list?.Count ?? 0) == 0,
                $"{WpnAimedShot}: main {aimed.MainWeapon}, extensions {ext}, {aimed.Damage}, AP {aimed.ArmorPenetration}, range {aimed.MaxRange}, setup {aimed.SetupDuration}, trigger failure after {aimed.TriggerFailedTime} s");
            var weapons = ModelWeapons(p.Models[0]);
            var vanilla = ModelWeapons(Get<ModelData>(Trooper));
            Check(weapons.Count == 3 && vanilla.Count == 3 && weapons[0] == vanilla[0] && weapons[1] == WpnLasFusil && weapons[2] == WpnAimedShot,
                $"{MdlSharpshooter}: weapons [{string.Join(", ", weapons)}] (expected [{(vanilla.Count > 0 ? vanilla[0] : "?")}, {WpnLasFusil}, {WpnAimedShot}])");
            Check(MountsOf(p.Models[0], fusil, aimed).TrueForAll(m => !m.CanBeSharedWithOtherMembers), $"{MdlSharpshooter}: a las-fusil mount is shared by the squad");
            var pop = Find<PopulationCostOptionData>(u.UnitySystemData);
            Check(pop?.SimulationData?._amount == 1 && u.SimulationData._rangedCombatRange == 90f, Sharpshooters + ": population cost or range");
            var holders = new List<UpgradeSlotsData>();
            foreach (var item in Items(u.UnitySystemData)) { var h = item?.TryCast<UpgradeSlotsData>(); if (h != null) holders.Add(h); }
            if (p.Extra.Count > 0)
            {
                var abi = p.Extra[0].Cast<TriggerWeaponAbilityData>();
                var upg = p.ExtraUpgrades[0];
                Check(abi.Weapon?.Pointer == aimed.Pointer && abi.WeaponsToDisable?.Count == 1 && abi.WeaponsToDisable[0]?.Pointer == fusil.Pointer
                      && (abi.OnStartExecutionActions?._list?.Count ?? 0) == 0 && (abi.OnFinishExecutionActions?._list?.Count ?? 0) == 0
                      && (abi.ShoutIdentifiers?.Count ?? 0) == 0 && abi.SimulationData._cooldown == AimedShotCooldown && abi.AutoAbilityInfo == null
                      && abi.ToolTipLocaKeyNameOverride == "" && abi.ToolTipLocaKeyDescriptionOverride == "" && !string.IsNullOrEmpty(abi.Icon),
                    AbiAimedShot + ": weapon, weapons to disable, actions, shouts, cooldown, AI hint, tooltip keys or icon");
                CheckAbilityUpgrade(upg, abi, abi.Icon);
                var slots = holders.Count == 1 ? holders[0].UpgradeSlots?._list : null;
                Check(slots != null && slots.Count == 1 && slots[0].SlotTag == "ability" && slots[0].SlotType == UpgradeSlotType.Single
                      && slots[0].PreInstalledUpgradeData?.Pointer == upg.Pointer && !slots[0].IgnoreUpgradeActions && CondCount2(slots[0]) == 0,
                    $"{Sharpshooters}: {holders.Count} slot holders, expected one with [ability: {UpgAimedShot}]");
            }
            else Check(holders.Count == 0, Sharpshooters + " keeps upgrade slots");
            CheckConditions(p.Option.Conditions, "Sharpshooters option", IsStructureGate(t.Tactica));
        }

        /// <summary>A print of the vanilla objects the Sharpshooters copy from or read (before/after).</summary>
        private static string VanillaSniperPrint()
        {
            var sb = new StringBuilder();
            var w = Get<WeaponSharedData>(LasFusil);
            sb.Append("fusil:").Append(w.Damage).Append('/').Append(w.ArmorPenetration).Append('/').Append(w.MaxRange).Append('/').Append((int)w.Extensions)
              .Append('/').Append(w.Buffs?._list?.Count ?? -1).Append('/').Append(w.MainWeapon).Append('/').Append(w.SetupDuration);
            var a = Get<AbstractAbilityData>(SniperShot).Cast<TriggerWeaponAbilityData>();
            sb.Append("\nsnipershot:").Append(a.OnStartExecutionActions?._list?.Count).Append('/').Append(a.OnFinishExecutionActions?._list?.Count).Append('/')
              .Append(a.Weapon?._identifier).Append('/');
            for (int i = 0; a.WeaponsToDisable != null && i < a.WeaponsToDisable.Count; i++) sb.Append(a.WeaponsToDisable[i]?._identifier).Append(',');
            sb.Append('/').Append(a.SimulationData._cooldown).Append('/').Append(a.ShoutIdentifiers?.Count).Append('/').Append(a.Icon).Append('/').Append(a.AutoAbilityInfo?._identifier);
            sb.Append("\ntrooper mounts:");
            foreach (var m in MountsOf(Get<ModelData>(Trooper))) sb.Append(m.WeaponSharedData?._identifier).Append(m.CanBeSharedWithOtherMembers ? " shared," : " own,");
            var cad = Get<UnitData>(CadiansSource);
            sb.Append("\ncadians:").Append(ModelsOf(cad)).Append('/').Append(Find<PopulationCostOptionData>(cad.UnitySystemData)?.SimulationData?._amount)
              .Append('/').Append(cad.GameplayTags?.Count).Append('/').Append(cad.SpawnlordTags?.Count).Append('/');
            foreach (var s in HeroSlots(cad)) sb.Append(s?.SlotTag).Append(',');
            // the fields PrepareSharpshooters writes on its copy: unit sim and UI stems (a shared object would show here)
            var cui = Find<UIEntityData>(cad.UnitySystemData);
            sb.Append("\ncadians sim/ui:").Append(cad.SimulationData._armor).Append('/').Append(cad.SimulationData._rangedCombatRange).Append('/')
              .Append(cad.SimulationData.RatingForSkirmish).Append('/').Append(cui?.LocaKeyNameOverride).Append('/').Append(cui?.LocaKeyDescriptionOverride)
              .Append('/').Append(cui?.LocaKeyRoleOverride).Append('/').Append(cui?.LocaKeyProfileOverride).Append('/').Append(cui?.MainIcon);
            foreach (var s in HeroSlots(Get<UnitData>("unit_imp_commander_default")))
                sb.Append("\ncommander slot:").Append(s?.SlotTag).Append('/').Append(s?.PreInstalledUpgradeData?._identifier).Append('/').Append(CondCount2(s));
            var ab = Get<UpgradeData>(AreaBuffUpgrade);
            sb.Append("\nareabuff:").Append(FirstEffect<AssignAbilityActionConfigData>(ab)?.Ability?._identifier).Append('/').Append(ab.Icon).Append('/')
              .Append(ab.SimulationData.Faction).Append('/').Append(ab.LocaKeyNameOverride).Append('/').Append(ab.LocaKeyDescriptionOverride);
            return sb.ToString();
        }

        /// <summary>What the simulation made of the Sharpshooters (throws: the squad is dropped).</summary>
        private static void CheckSharpshooterSim(SquadContent p)
        {
            foreach (var (id, dmg, ap) in new[] { (WpnLasFusil, 105f, 6), (WpnAimedShot, 300f, 8) })
            {
                WeaponSharedSimulationData w = null;
                Check(AbstractSimulationData<WeaponSharedSimulationData>.TryGetEntry(id, out w) && w != null && w._damage == dmg && w._armorPenetration == ap && w._maxRange == 90f,
                    $"{id}: sim {w?._damage}, AP {w?._armorPenetration}, range {w?._maxRange}");
            }
            foreach (var m in MountsOf(p.Models[0], p.Weapons[0], p.Weapons[1]))
                Check(m.SimulationData != null && !m.SimulationData.CanBeSharedWithOtherMembers && m.SimulationData.WeaponSharedIdentifier == m.WeaponSharedData._identifier,
                    $"{MdlSharpshooter}: sim mount {m.SimulationData?.WeaponSharedIdentifier}, shared by the squad {m.SimulationData?.CanBeSharedWithOtherMembers} (expected {m.WeaponSharedData._identifier}, one per marksman)");
            WeaponSharedSimulationData aim = null;
            Check(AbstractSimulationData<WeaponSharedSimulationData>.TryGetEntry(WpnAimedShot, out aim) && aim != null && aim.TriggerFailedTime == AimedShotFailTime,
                $"{WpnAimedShot}: sim trigger failure after {aim?.TriggerFailedTime} s (expected {AimedShotFailTime})");
            if (p.Extra.Count == 0) return;
            var a = AbilitySim<TriggerWeaponAbilitySimulationData>(AbiAimedShot);
            Check(a != null && a.WeaponIdentifier == WpnAimedShot && string.Join(",", ListOf(a.WeaponIdentifiersToDisable)) == WpnLasFusil && a._cooldown == AimedShotCooldown,
                $"{AbiAimedShot}: sim {(a == null ? "missing" : $"weapon {a.WeaponIdentifier}, disables [{string.Join(", ", ListOf(a.WeaponIdentifiersToDisable))}], cooldown {a._cooldown}")}");
            CheckAssignSim(UpgAimedShot, AbiAimedShot);
            string layout = SimSlots(p.Unit);
            Check(layout == $"ability: {UpgAimedShot}", $"{Sharpshooters} sim slots: {layout}");
        }

        /// <summary>An upgrade's sim: faction 5, assigns the ability (throws).</summary>
        private static void CheckAssignSim(string upgrade, string ability)
        {
            UpgradeSimulationData s = null;
            Check(AbstractSimulationData<UpgradeSimulationData>.TryGetEntry(upgrade, out s) && s != null, upgrade + " has no simulation data");
            string assigned = null;
            for (int i = 0; s.UpgradeEffects != null && i < s.UpgradeEffects.Length && assigned == null; i++)
                assigned = s.UpgradeEffects[i]?.TryCast<SimAct.AssignAbilityActionConfigSimulationData>()?.AbilityIdentifier;
            Check(s.Faction == F.ImperialGuard && assigned == ability, $"{upgrade}: faction {s.Faction}, ability {assigned}");
        }

        /// <summary>"tag: pre-install; ..." of a unit's registered slot holder(s), in the SelfTestWargear format.</summary>
        private static string SimSlots(UnitData u)
        {
            var text = new List<string>();
            foreach (var item in Items(u.UnitySystemData))
            {
                var slots = item?.TryCast<UpgradeSlotsData>()?.SimulationData?.UpgradeSlots;
                for (int i = 0; slots != null && i < slots.Length; i++) text.Add($"{slots[i]?.SlotTag}: {slots[i]?.PreInstalledUpgradeIdentifier}");
            }
            return string.Join("; ", text);
        }
    }
}
