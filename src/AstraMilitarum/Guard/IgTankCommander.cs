using System;
using System.Collections.Generic;
using System.Text;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Resources;
using KingArt.Data;
using F = KingArt.BattleLib.Config.Faction;
using SimCond = KingArt.BattleLib.Data.Conditions;
using Tag = KingArt.BattleLib.Public.Tag;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.6 part C (build 7087, research notes m26, final recipe section 6): the Tank Commander, a Rogal Dorn led by a
    /// veteran tank ace (TankCommanderHp) with the order Armoured Fist (+2 armour for vehicles nearby, BuildOrder), built at the Armoured
    /// Command after Armoured Regiment Mobilisation. H2 (TankCommanderHero, the default): a second registered hero of the Guard
    /// slot (Skirmish.SecondHero), hidden while he lives or lies downed, revivable. H3: a limit-1 elite tank; also the automatic
    /// fallback when the hero form fails to prepare. HeroData in both forms (its readers act only for a registered hero [V xref]),
    /// so a save from the other form cannot crash. Population cost 15 in both forms (ROSTER 1.5). Prepared, registered and
    /// published in its own isolation; its option goes into the (unregistered) Armoured Command last.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string TankCommander = "unit_imp_tankcommander_skm", TankCommanderVehicle = "imp_rogaldorntank_commander_skm",
            BuffTankOrder = "buff_imp_tankcommander_order_skm", AbiTankOrder = "abi_imp_tankcommander_order_skm", UpgTankOrder = "upg_imp_tankcommander_order_skm";
        /// <summary>[P] Armoured Fist: +2 armour, radius 40, 20 s, cooldown 45.</summary>
        internal const float TankOrderArmour = 2f, TankOrderRadius = 40f, TankOrderDuration = 20f, TankOrderCooldown = 45f;
        /// <summary>The game's highest armour value (Game.xml MaxArmor), for the tooltip: the tanks (armour 9) gain 1 of the 2.</summary>
        internal const float ArmourCap = 10f;
        internal const int TankCommanderHp = 7500;
        /// <summary>Config switch ([General] TankCommanderHero, read before the injection): true = H2 (a second hero), false = H3.
        /// Switching it invalidates saves that hold a Tank Commander.</summary>
        internal static bool TankCommanderHero = true;
        internal static bool TankCommanderReady { get; private set; }
        internal static bool TankCommanderIsHero { get; private set; }
        private static TankContent _tank;

        private sealed class TankContent
        {
            internal bool Hero;
            internal VehicleData Vehicle;
            internal UnitData Unit;
            internal UnitBuildOptionData Option;
            internal OrderContent Order;
        }

        /// <summary>H2 when the switch is on; on a hero-specific failure H3 instead, from fresh unregistered copies (Copy checks
        /// registered ids only), t.Arm untouched (its option is added last). A changed vanilla print is never retried: one baseline
        /// for both attempts, compared again before the retry (a failed H2 attempt that reached vanilla data leaves him out).</summary>
        private static TankContent PrepareTankCommanderPart(TierContent t)
        {
            string vanilla = VanillaTankPrint();
            if (!TankCommanderHero) return PrepareTankCommander(t, hero: false, vanilla);
            try { return PrepareTankCommander(t, hero: true, vanilla); }
            catch (VanillaChangedException) { throw; }
            catch (Exception e)
            {
                CheckVanilla(vanilla, VanillaTankPrint(), "Tank Commander (the failed hero form)");   // throws VanillaChangedException: no retry
                Plugin.Logger.LogError("Tank Commander (M2.6): the hero form could not be prepared; a limit-1 tank instead: " + e);
                return PrepareTankCommander(t, hero: false, vanilla);
            }
        }

        private static TankContent PrepareTankCommander(TierContent t, bool hero, string vanilla)
        {
            var c = new TankContent { Hero = hero };
            c.Vehicle = VehicleClone(DornVehicle, TankCommanderVehicle, TankCommanderHp);   // same mounts; the cannon shot kept
            // upkeep, RFS, no spawnlord tags, the Dorn's texts (M2.2's helper); armour 9 and population 15 inherited
            c.Unit = VehicleUnit(DornSource, TankCommander, c.Vehicle, 60f, TankCommanderRating, TypeRef<Tag.Set_HeavyVehicles>());
            CheckOwnUnitLists(c.Unit, DornSource);                            // before the M2.6 writes
            // D16: the unit and vehicle sims the hero flags go into (VehicleClone/VehicleUnit wrote them already; the print of
            // PrepareTankCommanderPart covers those writes)
            CheckOwn(TankCommander, (c.Unit.SimulationData, Get<UnitData>(DornSource).SimulationData, "unit simulation data"),
                (c.Vehicle.SimulationData, Get<VehicleData>(DornVehicle).SimulationData, "vehicle simulation data"));
            var u = c.Unit;
            var ui = Find<UIEntityData>(u.UnitySystemData) ?? throw new InvalidOperationException(TankCommander + " has no UIEntityData");
            CheckOwn(TankCommander, (ui, Find<UIEntityData>(Get<UnitData>(DornSource).UnitySystemData), "UIEntityData"));
            OwnText(ui, TankCommander);
            ui.LocaKeyRoleOverride = TankCommander;                           // -> id_role
            ui._cachedLocaKeyRole = null;
            ui.MainIcon = "IngameHUDAtlas$$Generic_Icon_HeavyRanged";         // the cards stay the Dorn's

            // HeroData in both forms (T-E11): inert under H3; removes the "H2 save loaded with H3" throw path (0084A607)
            var tls = DonorCopy<UnitData>("unit_imp_commander_tls");
            var hd = Find<HeroData>(tls.UnitySystemData) ?? throw new InvalidOperationException("unit_imp_commander_tls has no HeroData");
            var vhd = Find<HeroData>(Get<UnitData>("unit_imp_commander_tls").UnitySystemData);
            CheckOwn("unit_imp_commander_tls HeroData", (hd, vhd, "HeroData"), (hd.SimulationData, vhd?.SimulationData, "hero simulation data"));
            Check(Find<HeroData>(u.UnitySystemData) == null, DornSource + " has HeroData");
            u.UnitySystemData.Add(hd);                                        // a class list (as Hero(), the donor's id kept)

            // Armoured Fist on the Commander's areabuff slot (a copy)
            var slot = OwnSlot(DonorCopy<UnitData>("unit_imp_commander_default"), "unit_imp_commander_default",
                s => s.PreInstalledUpgradeData?._identifier == AreaBuffUpgrade, "areabuff");
            c.Order = BuildOrder(new OrderSpec
            {
                Key = "tank", BuffId = BuffTankOrder, AbiId = AbiTankOrder, UpgId = UpgTankOrder, SetDonor = "buff_ork_warbossuniq_toughness_buff",
                StatName = "ArmorBuffComponentData", Icon = "UpgradeIconsAtlas$$Icon_abi_spm_termcptuniq_battlecry", Hint = "combat_aoe_buff",
                Shout = "cannonshot",                                         // the speaker's only action_use_* event [V 2-units §3.5]
                Tag = () => TypeRef<Tag.Type_Vehicle>(), Radius = TankOrderRadius, Duration = TankOrderDuration, Cooldown = TankOrderCooldown,
                Tune = m => { Check(Near(m._absoluteModifier, 4f) && m._relativeModifier == 0f, "warboss toughness modifier"); m._absoluteModifier = TankOrderArmour; },
            }, slot);
            HeroSlots(u).Add(slot);                                           // -> [ability: cannonshot, ability: order]; no Castigator loadout [P]

            if (hero)
            {
                u.SimulationData.IsHeroUnit = true;
                AddTag(u.GameplayTags, TypeRef<Tag.Type_Hero>());             // no Hero_Any: no spawn-by-tag pool can pick him
                c.Vehicle.IsHero = true;                                      // the downed gate reads the sim flag (0084B606); both set [I]
                c.Vehicle.SimulationData.IsHero = true;
                ui.HealthBarType = HealthBarType.Hero;                        // hero queue and unit-bar cards (00B0CD2F, 00B0F99B)
                // the Terminator Captain's hero option of an unregistered SPM HQ copy (no overrides [V]): IsHeroUnspawned, debug Inverse
                var hq = DonorCopy<StructureData>("bdg_spm_hq_s1");
                var heroOpts = new List<UnitBuildOptionData>();
                foreach (var item in Items(hq.UnitySystemData)) { var o = item?.TryCast<UnitBuildOptionData>(); if (o != null && HeroCondition(o) != null) heroOpts.Add(o); }
                var vheroOpts = new List<UnitBuildOptionData>();
                foreach (var item in Items(Get<StructureData>("bdg_spm_hq_s1").UnitySystemData)) { var o = item?.TryCast<UnitBuildOptionData>(); if (o != null && HeroCondition(o) != null) vheroOpts.Add(o); }
                Check(heroOpts.Count == 4 && vheroOpts.Count == 4, $"bdg_spm_hq_s1: {heroOpts.Count} hero options, expected 4");
                var opt = heroOpts[3];
                foreach (var vo in vheroOpts)
                    CheckOwn("bdg_spm_hq_s1 hero option", (opt, vo, "option"), (opt.Conditions, vo.Conditions, "condition wrapper"), (opt.Conditions?._list, vo.Conditions?._list, "condition list"),
                        (HeroCondition(opt), HeroCondition(vo), "IsHeroUnspawned"), (opt.SimulationData, vo.SimulationData, "option simulation data"));
                MakeHeroOption(opt, u, 50f, TankCommanderPrice.Req, TankCommanderPrice.Pow);
                var gate = ResearchGate(t.ResArmoured, onlyWhenFailing: true);
                gate.Id = StableId(TankCommander + "/t3");
                Conds(opt.Conditions, TankCommander + " option").Add(gate);   // HideIfConditionsFail stays: hidden while alive or downed, or before T3
                c.Option = opt;
            }
            else
            {
                var opt = VehicleOption(DornSource, u, 50f, TankCommanderPrice.Req, TankCommanderPrice.Pow);
                var gate = ResearchGate(t.ResArmoured, onlyWhenFailing: true);
                gate.Id = StableId(TankCommander + "/t3");
                Conds(opt.Conditions, TankCommander + " option").Add(gate);
                AddUnitLimit(opt, u, 1, IgText.LimitOneKey);                  // never IsHeroUnspawned: it hides the card of an unregistered hero for ever
                c.Option = opt;
            }
            ValidateTankCommander(c, t);
            CheckVanilla(vanilla, VanillaTankPrint(), "Tank Commander");
            t.Arm.UnitySystemData.Add(c.Option);                              // LAST: a failed attempt leaves nothing in t.Arm (card 2 = G)
            return c;
        }

        private static void ValidateTankCommander(TankContent c, TierContent t)
        {
            var u = c.Unit;
            Check(c.Vehicle.SimulationData._maxHealth == TankCommanderHp && c.Vehicle.Pointer != Get<VehicleData>(DornVehicle).Pointer
                  && u.Vehicles[0].Vehicle?.Pointer == c.Vehicle.Pointer, TankCommander + $": not on its own vehicle with {TankCommanderHp} health");
            var slots = HeroSlots(u);
            Check(slots.Count == 2 && slots[0]?.PreInstalledUpgradeData?._identifier == CannonShotUpgrade && slots[1]?.PreInstalledUpgradeData?.Pointer == c.Order.Upgrade.Pointer,
                TankCommander + ": slots are not [cannon shot, Armoured Fist]");
            Check(Find<HeroData>(u.UnitySystemData) != null, TankCommander + " has no HeroData");
            var ui = Find<UIEntityData>(u.UnitySystemData);
            Check(ui.LocaKeyNameOverride == TankCommander && ui.LocaKeyDescriptionOverride == TankCommander && ui.LocaKeyRoleOverride == TankCommander
                  && ui.LocaKeyProfileOverride == TankCommander + "_name", TankCommander + ": text keys");
            Check(u.SpawnlordTags.Count == 0 && Find<PopulationCostOptionData>(u.UnitySystemData)?.SimulationData?._amount == 15 && u.SimulationData._armor == 9,
                TankCommander + ": spawnlord tags, population 15 or armour 9");
            var o = c.Option;
            var os = o.SimulationData;
            Check(o.Unit?.Pointer == u.Pointer && os._buildTime == 50f && CostOf(os._buildCost, ResourceType.Requisition) == TankCommanderPrice.Req && CostOf(os._buildCost, ResourceType.Power) == TankCommanderPrice.Pow,
                TankCommander + " option: unit, time or cost");
            if (c.Hero)
            {
                CheckConditions(o.Conditions, TankCommander + " option",
                    x => x.TryCast<IsHeroUnspawnedConditionData>()?.HeroUnit?.Pointer == u.Pointer,
                    x => { var r = x.TryCast<HasResearchFulfilledConfigData>(); return r != null && r.Research?._identifier == "res_com_debug_heroplacement" && r.SimulationData.Inverse; },
                    IsResearchGate(t.ResArmoured));
                Check(u.SimulationData.IsHeroUnit && HasTag<Tag.Type_Hero>(u.GameplayTags) && c.Vehicle.IsHero && c.Vehicle.SimulationData.IsHero
                      && ui.HealthBarType == HealthBarType.Hero, TankCommander + ": hero flags, tag or health bar");
            }
            else
            {
                CheckConditions(o.Conditions, TankCommander + " option", IsResearchGate(t.ResArmoured), x =>
                {
                    var a = x.TryCast<HasUnitAmountConditionData>();
                    return a?.SimulationData != null && a.UnitData?.Pointer == u.Pointer && a.SimulationData.Amount == 1 && a.LocaOverride == IgText.LimitOneKey
                           && a.SimulationData.Comparison == SimCond.HasUnitAmountConditionSimulationData.CompareType.LessThan;
                });
                Check(!u.SimulationData.IsHeroUnit && !HasTag<Tag.Type_Hero>(u.GameplayTags) && !c.Vehicle.IsHero && !c.Vehicle.SimulationData.IsHero
                      && ui.HealthBarType == HealthBarType.Vehicle, TankCommander + ": H3 carries hero flags");
            }
        }

        /// <summary>The Dorn unit and vehicle, the order donors (VanillaOrdersPrint), the Commander's slots, the SPM HQ's hero options
        /// and the Last Stand Commander's HeroData (before/after).</summary>
        private static string VanillaTankPrint()
        {
            var sb = new StringBuilder();
            var d = Get<UnitData>(DornSource);
            var dui = Find<UIEntityData>(d.UnitySystemData);
            sb.Append("dorn:").Append(HeroSlots(d).Count).Append('/').Append(Find<PopulationCostOptionData>(d.UnitySystemData)?.SimulationData?._amount).Append('/')
              .Append((int)(dui?.HealthBarType ?? 0)).Append('/').Append(d.SimulationData.IsHeroUnit).Append('/').Append(Find<HeroData>(d.UnitySystemData) != null)
              .Append('/').Append(d.GameplayTags?.Count).Append('/').Append(dui?.LocaKeyNameOverride).Append('/').Append(dui?.MainIcon)
              .Append('/').Append(d.SimulationData._requisitionUpkeep).Append('/').Append(d.SimulationData.RatingForSkirmish).Append('/').Append(d.SimulationData._armor);
            var v = Get<VehicleData>(DornVehicle);
            sb.Append("\nvehicle:").Append(v.SimulationData._maxHealth).Append('/').Append(v.IsHero).Append('/').Append(v.SimulationData.IsHero).Append('/');
            foreach (var w in Mounts(v)) sb.Append(w.SimulationData?.Enabled).Append(',');
            sb.Append('\n').Append(VanillaOrdersPrint());
            var hq = Get<StructureData>("bdg_spm_hq_s1");
            var heroOpts = new List<UnitBuildOptionData>();
            foreach (var item in Items(hq.UnitySystemData)) { var o = item?.TryCast<UnitBuildOptionData>(); if (o != null && HeroCondition(o) != null) heroOpts.Add(o); }
            sb.Append("\nspm hq heroes:").Append(heroOpts.Count);
            if (heroOpts.Count > 3)
                sb.Append('/').Append(heroOpts[3].Unit?._identifier).Append('/').Append(CondCount(heroOpts[3].Conditions)).Append('/').Append(heroOpts[3].SimulationData?._buildTime)
                  .Append('/').Append(CostOf(heroOpts[3].SimulationData?._buildCost, ResourceType.Requisition)).Append('/').Append(HeroCondition(heroOpts[3])?.HeroUnit?._identifier);
            var hd = Find<HeroData>(Get<UnitData>("unit_imp_commander_tls").UnitySystemData);
            sb.Append("\ntls hero:").Append(hd != null).Append('/').Append(hd?.SimulationData?.ReviveTime);
            return sb.ToString();
        }

        /// <summary>Buff, ability, upgrade, vehicle, unit (the Armoured Command names him: before RegisterTiers); then the simulation
        /// side. False (logged) on any failure; Inject then takes his option out of the unregistered Armoured Command.</summary>
        private static bool RegisterTankCommander(TankContent c)
        {
            try
            {
                Register(c.Order.Buff);
                Register<AbstractAbilityData>(c.Order.Ability);
                Register(c.Order.Upgrade);
                Register(c.Vehicle);
                Register(c.Unit);
                CheckTankSim(c);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Tank Commander (M2.6) could not be registered; the Armoured Command does not build him: " + e);
                return false;
            }
        }

        private static void CheckTankSim(TankContent c)
        {
            VehicleSimulationData v = null;
            Check(AbstractSimulationData<VehicleSimulationData>.TryGetEntry(TankCommanderVehicle, out v) && v != null && v._maxHealth == TankCommanderHp && v.IsHero == c.Hero,
                $"{TankCommanderVehicle}: sim max health {v?._maxHealth}, hero {v?.IsHero}");
            UnitSimulationData u = null;
            Check(AbstractSimulationData<UnitSimulationData>.TryGetEntry(TankCommander, out u) && u != null, TankCommander + " has no simulation data");
            string vehicle = u.Vehicles != null && u.Vehicles.Length > 0 ? u.Vehicles[0]?.VehicleDataIdentifier : null;
            Check(u.Faction == F.ImperialGuard && vehicle == TankCommanderVehicle && u._armor == 9 && u.RatingForSkirmish == TankCommanderRating && u._requisitionUpkeep == 60f && u.IsHeroUnit == c.Hero,
                $"{TankCommander}: faction {u.Faction}, vehicle {vehicle}, armour {u._armor}, rating {u.RatingForSkirmish}, upkeep {u._requisitionUpkeep}, hero {u.IsHeroUnit}");
            CheckOrderSim(c.Order);
            string layout = SimSlots(c.Unit);
            Check(layout == $"ability: {CannonShotUpgrade}; ability: {UpgTankOrder}", $"{TankCommander} sim slots: {layout}");
        }

        /// <summary>After a failed registration: his option leaves the (unregistered) Armoured Command. Throws if not clean.</summary>
        private static void DropTankCommander(TankContent c, TierContent t)
        {
            RemoveAll(t.Arm.UnitySystemData, i => i != null && i.Pointer == c.Option.Pointer);
            Check(Find<UnitBuildOptionData>(t.Arm.UnitySystemData, o => o.Pointer == c.Option.Pointer) == null, ArmCommand + " still builds " + TankCommander);
        }

        private static void PublishTankCommander(TankContent c)
        {
            Buildable.Add(TankCommander);                                     // production whitelist Visible
            if (!Upgrades.Contains(UpgTankOrder)) Upgrades.Add(UpgTankOrder); // the cannon shot is listed by M2.2
            _tank = c;
            TankCommanderIsHero = c.Hero;
            TankCommanderReady = true;
        }
    }
}
