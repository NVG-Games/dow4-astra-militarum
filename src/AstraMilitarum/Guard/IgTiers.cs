using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Resources;
using KingArt.Data;
using Rotorz.Games.Reflection;
using F = KingArt.BattleLib.Config.Faction;
using Object = UnityEngine.Object;
using SimCond = KingArt.BattleLib.Data.Conditions;
using Tag = KingArt.BattleLib.Public.Tag;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.2: tiers (build 7087, research notes m22: recipe 5-recipe.md with the corrections of 6-check.md).
    /// Tactica Control (T1) unlocks the Mechanized Command (T2, Scout Sentinel); its research "Armoured Regiment
    /// Mobilisation" unlocks the Armoured Command (T3, Rogal Dorn, at most 2). The barracks gets two research items.
    /// Everything is built and validated in PrepareTiers; Inject builds the M2.1 objects as well and only then registers,
    /// M2.2 first and in its own isolation (RegisterTiers): any failure there leaves the M2.1 build tree (DropTiers).
    /// Gates on construction options only lock the HUD button (PlaceConstructionSiteAction 0326D720 reads no conditions);
    /// research conditions are enforced by the simulation (StartResearchAction 036A0630 -> CanBeResearched), and since build
    /// 7153 those of unit options too: StartProductionAction (7153 0320C200) refuses such a request, without a log line.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string TacticaControl = "bdg_imp_researchcenter_s1";
        internal const string ConTacticaControl = "con_imp_researchcenter_s1";
        internal const string MechCommand = "bdg_imp_mechanizedcommand_s1";
        internal const string ConMechCommand = "con_imp_mechanizedcommand_s1";
        internal const string ArmCommand = "bdg_imp_armouredcommand_s1";
        internal const string ConArmCommand = "con_imp_armouredcommand_s1";
        internal const string ResArmoured = "res_imp_armouredcommand_1";
        internal const string ResDrill = "res_imp_drillsergeants_1";
        internal const string ResFlak = "res_imp_flakarmour_1";
        /// <summary>VehicleData ids have no "vehicle_" prefix (the asset files do): the vanilla Scout Sentinel's vehicle is
        /// imp_sentinel_multilas, the Rogal Dorn's imp_rogaldorntank_oppressor (7087 runtime registry, 89 vehicles).</summary>
        internal const string SentinelVehicleSource = "imp_sentinel_multilas";
        internal const string SentinelVehicle = "imp_sentinel_multilas_skm";
        internal const string Sentinel = "unit_imp_sentinel_skm";
        internal const string RogalDorn = "unit_imp_rogaldorn_skm";
        internal const string CannonShotUpgrade = "upg_imp_rogaldorn_cannonshot_ability";
        internal const int DornLimit = 2;
        /// <summary>The Dorn's own vehicle: the vanilla one with more health. [P] M4: with its 4000 health a Dorn for 680 lost to one Deff Dread (500);
        /// a Gladiator (795) has 6800.</summary>
        internal const string DornHull = "imp_rogaldorntank_oppressor_skm";
        internal const int DornHp = 6500;

        /// <summary>Research the Guard slot gets (made Visible in the slot's research whitelist); filled once M2.2 is in.</summary>
        internal static readonly List<string> Research = new List<string>();

        /// <summary>Fallback switch (recipe risk 1): false gives the Sentinel the vanilla vehicle (700 HP) instead of a clone.</summary>
        internal static bool CloneSentinelVehicle = true;
        internal const string SentinelLaser = "wpn_imp_sentinel_multilaser_skm";
        /// <summary>[P] M4: the multi-laser's damage per minute; 0 keeps the vanilla weapon. Build 7153 raised it from 1820 to 4500 in skirmish,
        /// so the free weapon beat the plasma cannon (2840 to 3860) and the krak missile (4110 against vehicles) a player pays for. 2600 is the
        /// Ironstrider's 3500 scaled by the prices of that time (280 to 370); the duels of plan m3 found both about equal for the money.</summary>
        internal static float SentinelLaserDamage = 2600f;

        internal static bool TiersReady { get; private set; }
        /// <summary>[P] M4, set by the fights of plan m3's duels (each unit against Ork squads for the same money, beside the same fights of the
        /// Space Marines and the AdMech). They were 280 + 25, 650 + 120 and 750 + 150.</summary>
        internal static readonly (float Req, float Pow) SentinelPrice = (240f, 10f), DornPrice = (560f, 65f), TankCommanderPrice = (680f, 90f);

        /// <summary>The Scout Sentinel runs on the 1300 HP vehicle clone (false: the vanilla vehicle).</summary>
        internal static bool SentinelCloned { get; private set; }
        private static TierContent _tiers;

        /// <summary>The M2.2 clones, built before anything is registered.</summary>
        private sealed class TierContent
        {
            internal ResearchData Flak, Drill, ResArmoured;
            internal VehicleData SentinelVehicle, DornVehicle;
            internal WeaponSharedData SentinelLaser;   // M4; null: the vanilla weapon
            internal UnitData Sentinel, Dorn;
            internal StructureData Tactica, Mech, Arm;
            internal ConstructionOptionData ConTactica, ConMech, ConArm;
            internal UnitBuildOptionData SentinelOption, DornOption;
            internal SwapContent Swap;  // M2.3 Scout Sentinel weapon swap; null: none
            internal CastigatorContent Castigator;  // M2.6 Dorn Loadout; null: none
        }

        // ---- build ------------------------------------------------------------------------------------------

        private static TierContent PrepareTiers()
        {
            var t = new TierContent();

            // research: two spikes for the barracks, the T3 flag for Tactica Control
            t.Drill = GuardResearch("res_spm_productionspeed_prod1", ResDrill, "Drill Sergeants", 90);  // [P] SPM 180 s
            var drillFx = t.Drill.ResearchEffects?._list;
            // the effect stays as it is: -25 % build time on Bdg_Spm_Prod1, which our barracks inherits from its source
            Check(drillFx != null && drillFx.Count == 1 && Is<Tag.Bdg_Spm_Prod1>(TagsOf(drillFx[0])?.HasTags),
                "res_spm_productionspeed_prod1 changed shape");
            t.Flak = BuildFlakArmour();
            t.ResArmoured = GuardResearch("res_com_debug_heroplacement", ResArmoured, "Armoured Regiment Mobilisation", 60,
                Costs((ResourceType.Requisition, 250f), (ResourceType.Power, 75f)));  // [P]; paid by StartResearchAction
            // the donor's placeholder icon is not in the atlas; M2.6: Ablative Plating takes the invulnerable-save icon
            t.ResArmoured.Icon = "UpgradeIconsAtlas$$Icon_res_adm_tank_damage";
            Check((t.ResArmoured.ResearchEffects?._list?.Count ?? 0) == 0, "res_com_debug_heroplacement has effects");

            // vehicles: skirmish clones, so the c00m01 prologue keeps the vanilla units
            t.SentinelVehicle = CloneSentinelVehicle ? VehicleClone(SentinelVehicleSource, SentinelVehicle, 1300) : null;
            if (t.SentinelVehicle != null && SentinelLaserDamage > 0f)
                try { PinLaser(t); }
                catch (Exception e) { Plugin.Logger.LogError("Scout Sentinel (M4): its multi-laser could not be copied; it keeps the vanilla weapon: " + e); }
            t.Sentinel = VehicleUnit("unit_imp_sentinel_multilas_default", Sentinel, t.SentinelVehicle, 28f, SentinelRating, TypeRef<Tag.Type_Vehicle>());
            if (SentinelSwap)
            {
                // M2.3, isolated inside the tiers: a failure leaves the Sentinel as in M2.2
                try { t.Swap = PrepareSentinelSwap(t); }
                catch (Exception e)
                {
                    Plugin.Logger.LogError("Scout Sentinel weapon swap (M2.3) could not be prepared; the Sentinel keeps its multi-laser only: " + e);
                    t.Swap = null;
                }
            }
            try { t.DornVehicle = VehicleClone(DornVehicle, DornHull, DornHp); }
            catch (Exception e) { Plugin.Logger.LogError("Rogal Dorn (M4): no vehicle of its own; it keeps the vanilla one (4000 health), without the Castigator: " + e); }
            t.Dorn = VehicleUnit("unit_imp_rogaldorntank_oppressor_default", RogalDorn, t.DornVehicle, 53f, DornRating, TypeRef<Tag.Set_HeavyVehicles>());
            if (CastigatorOn)
            {
                // M2.6, own isolation as the Swap: a failure leaves the Dorn as in M2.2 (its one write into t.Dorn is undone)
                try { t.Castigator = PrepareCastigator(t); }
                catch (Exception e) { Plugin.Logger.LogError("Rogal Dorn Castigator (M2.6) could not be prepared; the Dorn stays as in M2.2: " + e); t.Castigator = null; }
            }

            // buildings. Gates read only the target's identifier, so they may point at objects not registered yet.
            t.Tactica = BuildTacticaControl(t.ResArmoured);
            // Sanctum donor: its Dreadnought-walker exit suits the Sentinel; the Armoury is the vanilla tank factory
            t.Mech = VehicleCommand("bdg_spm_production3_s1", MechCommand, "UnitCardSpriteAtlas$$Icon_con_spm_production2_s1", 2500, 6);
            t.SentinelOption = VehicleOption("unit_imp_sentinel_multilas_default", t.Sentinel, 22f, SentinelPrice.Req, SentinelPrice.Pow);
            // re-locks the card if Tactica Control is lost; queued Sentinels still finish
            Conds(t.SentinelOption.Conditions, "Sentinel option").Add(StructureGate(t.Tactica, onlyWhenFailing: true));
            t.Mech.UnitySystemData.Add(t.SentinelOption);
            t.Arm = VehicleCommand("bdg_spm_production2_s1", ArmCommand, "UnitCardSpriteAtlas$$Icon_con_spm_production3_s1", 3500, 7);
            t.DornOption = VehicleOption("unit_imp_rogaldorntank_oppressor_default", t.Dorn, 45f, DornPrice.Req, DornPrice.Pow);
            Conds(t.DornOption.Conditions, "Rogal Dorn option").Add(ResearchGate(t.ResArmoured, onlyWhenFailing: true));
            AddUnitLimit(t.DornOption, t.Dorn, DornLimit, IgText.DornLimitKey);
            t.Arm.UnitySystemData.Add(t.DornOption);
            // [P] T3 needs a finished Mechanized Command first; the simulation enforces it on every build (CanBeResearched)
            Conds(t.ResArmoured.Conditions, ResArmoured).Add(StructureGate(t.Mech, onlyWhenFailing: false));

            // construction options, each from the con of its building's donor (matching footprint); costs [P] DESIGN 3.3
            t.ConTactica = ConstructionOption("con_spm_researchcenter_s1", ConTacticaControl, t.Tactica,
                Costs((ResourceType.Requisition, 120f), (ResourceType.Power, 10f)), "UnitCardSpriteAtlas$$Icon_con_spm_researchcenter_s1");
            t.ConMech = ConstructionOption("con_spm_production3_s1", ConMechCommand, t.Mech,
                Costs((ResourceType.Requisition, 300f), (ResourceType.Power, 30f)), "UnitCardSpriteAtlas$$Icon_con_spm_production2_s1");
            Conds(t.ConMech.Conditions, ConMechCommand).Add(StructureGate(t.Tactica, onlyWhenFailing: false));    // T2
            t.ConArm = ConstructionOption("con_spm_production2_s1", ConArmCommand, t.Arm,
                Costs((ResourceType.Requisition, 450f), (ResourceType.Power, 50f)), "UnitCardSpriteAtlas$$Icon_con_spm_production3_s1");
            Conds(t.ConArm.Conditions, ConArmCommand).Add(ResearchGate(t.ResArmoured, onlyWhenFailing: false));    // T3

            ValidateTiers(t);
            return t;
        }

        /// <summary>
        /// Registers M2.2 before any M2.1 object, in its own isolation: the leaves (checked by CheckTierLeaves), the
        /// buildings, their construction options. False (logged) if anything throws; Inject then calls DropTiers. Links
        /// between registered objects are identifier strings only (00EC6890, 00EC92F0, 0117D680), so whatever got
        /// registered before the failure stays unused: research Hidden for every slot, vehicle units and buildings in no
        /// whitelist or spawn pool, construction options in no build panel (a registered one only logs "Could not find
        /// Whitelist entry" in a Guard match, 0323AE0E).
        /// </summary>
        private static bool RegisterTiers(TierContent t)
        {
            try
            {
                RegisterTierLeaves(t);
                Register(t.Tactica);
                Register(t.Mech);
                Register(t.Arm);
                Register(t.ConTactica);
                Register(t.ConMech);
                Register(t.ConArm);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Imperial Guard tiers (M2.2) could not be registered; the Guard keeps the M2.1 build tree: " + e);
                return false;
            }
        }

        /// <summary>After a failed RegisterTiers: takes the M2.2 references out of the two M2.1 objects that hold them,
        /// both still unregistered, so they come out as in M2.1: the barracks without research, the Enginseer with what is
        /// left (M2.5: the caller says what, in panel order; every T2 part has left it before). Throws if the Enginseer does
        /// not end up so.</summary>
        private static void DropTiers(TierContent t, StructureData barracks, UnitData enginseer, params ConstructionOptionData[] expectedLeft)
        {
            RemoveAll(barracks.UnitySystemData, i => i?.TryCast<ResearchOptionData>() != null);
            BarracksHostsResearch = false;
            var tierCons = new HashSet<IntPtr> { t.ConTactica.Pointer, t.ConMech.Pointer, t.ConArm.Pointer };
            RemoveAll(enginseer.UnitySystemData, i =>
            {
                var con = i?.TryCast<StructureBuildOptionData>()?.ConstructionOption;
                return con != null && tierCons.Contains(con.Pointer);
            });
            var left = new List<IntPtr>();
            foreach (var item in Items(enginseer.UnitySystemData))
            {
                var b = item?.TryCast<StructureBuildOptionData>();
                if (b != null) left.Add(b.ConstructionOption?.Pointer ?? IntPtr.Zero);
            }
            bool ok = left.Count == expectedLeft.Length;
            for (int i = 0; ok && i < left.Count; i++) ok = left[i] == expectedLeft[i].Pointer;
            Check(ok, $"{Enginseer} lists {left.Count} constructions after dropping the tiers, expected " +
                      string.Join(", ", Array.ConvertAll(expectedLeft, c => c.Identifier)));
        }

        /// <summary>Registers the leaves of the new types and checks what the simulation made of them (throws). Nothing
        /// outside M2.2 refers to them.</summary>
        private static void RegisterTierLeaves(TierContent t)
        {
            Register(t.Flak);
            Register(t.Drill);
            Register(t.ResArmoured);
            if (t.SentinelVehicle != null)
            {
                try
                {
                    if (t.SentinelLaser != null) Register(t.SentinelLaser);   // before the vehicle that names it
                    Register(t.SentinelVehicle);
                }
                catch (Exception e)
                {
                    // keep M2.2 with the vanilla vehicle (700 HP); the unit is not registered yet, so it can still switch
                    Plugin.Logger.LogError("Scout Sentinel vehicle clone failed; using the vanilla vehicle: " + e);
                    t.Sentinel.Vehicles[0].Vehicle = Get<VehicleData>(SentinelVehicleSource);
                    t.SentinelVehicle = null;
                }
            }
            // the swap's own objects first; on failure the (unregistered) Sentinel drops its slot and stays as in M2.2
            if (t.Swap != null && !RegisterSwap(t.Swap)) DropSwap(t);
            if (t.DornVehicle != null) try { Register(t.DornVehicle); }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Rogal Dorn vehicle clone failed; using the vanilla vehicle (4000 health), without the Castigator: " + e);
                t.Dorn.Vehicles[0].Vehicle = Get<VehicleData>(DornVehicle);
                t.DornVehicle = null;
                if (t.Castigator != null) DropCastigator(t);   // its way back names the clone
            }
            // M2.6: the Castigator's objects before the Dorn that names them; on failure the (unregistered) Dorn drops its slot
            if (t.Castigator != null && !RegisterCastigator(t.Castigator)) DropCastigator(t);
            Register(t.Sentinel);
            Register(t.Dorn);
            CheckTierLeaves(t);
        }

        /// <summary>Makes the registered M2.2 content available to the Guard slot (whitelists at StartLocal).</summary>
        private static void PublishTiers(TierContent t)
        {
            Constructions.AddRange(new[] { ConTacticaControl, ConMechCommand, ConArmCommand });
            Buildable.AddRange(new[] { Sentinel, RogalDorn });
            Research.AddRange(new[] { ResDrill, ResFlak, ResArmoured });
            if (!Upgrades.Contains(CannonShotUpgrade)) Upgrades.Add(CannonShotUpgrade);  // pre-installed on the Dorn
            if (t.Swap != null)
            {
                // required: a non-empty upgrades whitelist is the exact set, and the pre-install needs it (0335FCF0, 0335C1C0)
                Upgrades.AddRange(new[] { UpgSentinelMulti, UpgSentinelMissile, UpgSentinelPlasma });
                // converted units, as the template lists vanilla stratagem-spawned units [I purpose]
                Buildable.AddRange(new[] { SentinelMissile, SentinelPlasma });
                SentinelSwapReady = true;
            }
            SentinelCloned = t.SentinelVehicle != null;
            PublishCastigator(t);   // M2.6
            _tiers = t;
            TiersReady = true;
        }

        // ---- research -----------------------------------------------------------------------------------------

        /// <summary>M2.6: beforeWrite runs on the fresh copy before the first write (its ownership check, D16).</summary>
        private static ResearchData GuardResearch(string src, string id, string displayName, int seconds,
            Il2CppStructArray<ResourceCost> cost = null, Action<ResearchData> beforeWrite = null)
        {
            var r = Copy<ResearchData>(src, id);
            beforeWrite?.Invoke(r);
            r.SimulationData.Faction = F.ImperialGuard;    // not read by option registration; for consistency
            r.SimulationData._duration = seconds;          // no skirmish duration override on the sources
            r.SimulationData.DependsOnResearch = "";
            if (cost != null) r.SimulationData.Cost = cost;
            r.DisplayName = displayName;                   // editor-only; the game shows id + "_name" (IgText)
            return r;
        }

        /// <summary>Flak Armour from "Enhanced Physiology": +1 armour on Set_StarterUnits stays (Shock Troops); the +2 on
        /// Set_StarterUnits2 (Space Marines only) goes to every Attach_ImpCommander squad except the Shock Troops, i.e. the
        /// Cadians. Heroes, the Enginseer and vehicles lack Attach_ImpCommander.</summary>
        private static ResearchData BuildFlakArmour()
        {
            var r = GuardResearch("res_spm_startingunits_armor_1", ResFlak, "Flak Armour", 60);
            KingArt.Code.Data.ApplyToTagsComponentData starter = null, starter2 = null;
            var fx = r.ResearchEffects?._list;
            for (int i = 0; fx != null && i < fx.Count; i++)
            {
                var tags = TagsOf(fx[i]);
                if (Is<Tag.Set_StarterUnits>(tags?.HasTags)) starter = tags;
                else if (Is<Tag.Set_StarterUnits2>(tags?.HasTags)) starter2 = tags;
            }
            Check(starter != null && starter2 != null, "res_spm_startingunits_armor_1 changed shape");
            var has = new Il2CppReferenceArray<TypeReference>(1);
            has[0] = TypeRef<Tag.Attach_ImpCommander>();
            var none = new Il2CppReferenceArray<TypeReference>(1);
            none[0] = TypeRef<Tag.Set_StarterUnits>();
            starter2.HasTags = has;
            starter2.NoneTags = none;
            return r;
        }

        private static KingArt.Code.Data.ApplyToTagsComponentData TagsOf(KingArt.Data.AbstractActionConfigData effect)
        {
            var l = effect?.TryCast<CreateStatsEntityActionData>()?.Components?._list;
            for (int i = 0; l != null && i < l.Count; i++)
            {
                var t = l[i]?.TryCast<KingArt.Code.Data.ApplyToTagsComponentData>();
                if (t != null) return t;
            }
            return null;
        }

        private static bool Is<TTag>(Il2CppReferenceArray<TypeReference> tags) =>
            tags != null && tags.Length == 1 && tags[0]?.type != null && tags[0].type.Equals(Il2CppType.Of<TTag>());

        // ---- buildings ----------------------------------------------------------------------------------------

        /// <summary>Tactica Control: the Space Marine Strategium with one research, the T3 flag. Its Space Marine research
        /// must go: it is Visible in the template whitelist, and nothing filters research by faction.</summary>
        private static StructureData BuildTacticaControl(ResearchData resArmoured)
        {
            const string src = "bdg_spm_researchcenter_s1";
            var s = GuardStructure(src, TacticaControl, "UnitCardSpriteAtlas$$Icon_con_spm_researchcenter_s1");
            BuilderPhases(s, src);
            OwnName(s, TacticaControl);
            var options = new List<ResearchOptionData>();
            foreach (var i in Items(s.UnitySystemData))
            {
                var o = i?.TryCast<ResearchOptionData>();
                if (o != null) options.Add(o);
            }
            Check(options.Count == 5, $"{src}: {options.Count} research options, expected 5");
            var keep = options[0];
            keep.Research = resArmoured;            // Register copies Research._identifier (00EC6890)
            keep.Conditions?._list?.Clear();        // already empty in vanilla
            RemoveAll(s.UnitySystemData, i => i?.TryCast<ResearchOptionData>() != null && i.Pointer != keep.Pointer);
            return s;  // keeps the self-repair ability and the UIEntityData (cancel / self-destruct orders)
        }

        /// <summary>A Space Marine production building as a Guard vehicle factory: no Space Marine units, research,
        /// upgrade or Thunderhawk delivery (cosmetic only, 03227740); keeps its production slot, rally point, retreat
        /// point, reinforcement and self-repair abilities and its transit route (exit path).</summary>
        private static StructureData VehicleCommand(string src, string id, string card, int hp, int armour)
        {
            var s = GuardStructure(src, id, card);
            BuilderPhases(s, src);
            var finished = Phase<FinishedStructurePhaseData>(s, 2)._simulationData;
            finished._maxHealth = hp;
            finished._armor = armour;
            RemoveAll(s.UnitySystemData, i => i?.TryCast<ResearchOptionData>() != null || i?.TryCast<UpgradeSlotsData>() != null
                                             || i?.TryCast<UnitBuildOptionData>() != null
                                             || i?.TryCast<Code.Data.Systems.ProductionThunderhawkDeliveryData>() != null);
            OwnName(s, id);
            return s;
        }

        /// <summary>The Forward Command's option for a vehicle (no conditions, no skirmish overrides), for our clone.
        /// Shown locked with its red reason lines when a condition fails.</summary>
        private static UnitBuildOptionData VehicleOption(string vanillaUnit, UnitData unit, float seconds, float requisition, float power)
        {
            var o = UnitOption("bdg_imp_production1_s1", vanillaUnit);
            o.Unit = unit;
            o.HideIfConditionsFail = false;
            o.AlwaysHide = false;
            o.SimulationData._buildTime = seconds;
            o.SimulationData._buildCost = Costs((ResourceType.Requisition, requisition), (ResourceType.Power, power));
            return o;
        }

        /// <summary>Points a structure's name, description and profile at its own id (keys added by IgText); the role
        /// stays the source's ("Production Structure" / "Utility Structure").</summary>
        private static void OwnName(StructureData s, string id) =>
            OwnText(Find<UIEntityData>(s.UnitySystemData) ?? throw new InvalidOperationException(id + " has no UIEntityData"), id);

        private static void OwnText(UIEntityData ui, string id)
        {
            // M2.5 (D16): never rename an object GuardStructure found shared with vanilla
            if (VanillaUis.Contains(ui.Pointer)) { Plugin.Logger.LogError(id + ": its UIEntityData is a vanilla object; not renamed"); return; }
            // the getters append "_name" / "_description" to these stems (7087 00EC7920 / 00EC7A20); the profile is a full
            // key (00EC7C60), which ShowTextOf pointed at the source's name
            ui.LocaKeyNameOverride = id;
            ui.LocaKeyDescriptionOverride = id;
            ui.LocaKeyProfileOverride = id + "_name";
            ui._cachedLocaKeyName = null;
            ui._cachedLocaKeyDescription = null;
            ui._cachedLocaKeyProfileName = null;
        }

        /// <summary>M2.5: own name (id + "_name") and profile; the description and role stay the source's.</summary>
        private static void OwnNameOnly(UIEntityData ui, string id)
        {
            if (ui == null) return;
            if (VanillaUis.Contains(ui.Pointer)) { Plugin.Logger.LogError(id + ": its UIEntityData is a vanilla object; not renamed"); return; }
            ui.LocaKeyNameOverride = id;           // the getter appends "_name" (00EC7920)
            ui.LocaKeyProfileOverride = id + "_name";
            ui._cachedLocaKeyName = null;
            ui._cachedLocaKeyProfileName = null;
        }

        // ---- vehicles -----------------------------------------------------------------------------------------

        private static VehicleData VehicleClone(string src, string id, int hp)
        {
            var v = Copy<VehicleData>(src, id);
            v.SimulationData._maxHealth = hp;  // no OVERRIDE_KEY_Health on the Guard vehicles
            return v;
        }

        /// <summary>A skirmish copy of a vanilla Guard vehicle unit (faction 5 already): own upkeep and AI rating, never
        /// in a vanilla spawn-by-tag pool, the vanilla texts and cards. A null vehicle keeps the vanilla one.</summary>
        private static UnitData VehicleUnit(string src, string id, VehicleData vehicle, float upkeepPerMinute, int rfs, params TypeReference[] addTags)
        {
            var u = Copy<UnitData>(src, id);
            var sim = u.SimulationData;
            sim._requisitionUpkeep = upkeepPerMinute;  // per minute (UpkeepIncomeModifier.UpdateTick 03688240)
            sim._forcedRetreatTime = RetreatSeconds;
            sim.RatingForSkirmish = rfs;               // read by Skirmish.GetUnitRatingPrefix through GetRatingForSkirmish
            Check(u.Vehicles != null && u.Vehicles.Count == 1, id + ": expected one vehicle");
            if (vehicle != null) u.Vehicles[0].Vehicle = vehicle;  // VehicleAmount is a class, copied with the unit
            u.SpawnlordTags.Clear();
            foreach (var tag in addTags) AddTag(u.GameplayTags, tag);
            ShowTextOf(Find<UIEntityData>(u.UnitySystemData), Find<UIEntityData>(Get<UnitData>(src).UnitySystemData), src);
            return u;
        }

        // ---- conditions ---------------------------------------------------------------------------------------

        private static void Check(bool ok, string what)
        {
            if (!ok) throw new InvalidOperationException(what);
        }

        /// <summary>A condition list's backing list, created when a deserialized empty list came back null. (Interop
        /// properties cannot be passed by ref, so a missing wrapper is an error rather than created here.)</summary>
        private static Il2CppSystem.Collections.Generic.List<AbstractConditionConfigData> Conds(KingArt.ListWrapper.ConditionDataList l, string owner)
        {
            Check(l != null, owner + " has no condition list");
            l._list ??= new Il2CppSystem.Collections.Generic.List<AbstractConditionConfigData>();
            return l._list;  // a list of classes: generic Add is safe
        }

        /// <summary>"Requires structure: X" (finished, this slot, at least 1). A `new` condition has no SimulationData, so
        /// this takes a fresh donor copy each time: con_nec_production3_s1.Conditions[0] = Or(HasStructure hq_s2, ...).</summary>
        private static int _gates;

        /// <summary>The gates are made in the same order in every session and on every PC, so a running number tells them apart: an online match
        /// compares the simulation between the players, ids included.</summary>
        private static string NextGateId() => StableId("gate/" + ++_gates);

        private static HasStructureConditionData StructureGate(StructureData target, bool onlyWhenFailing)
        {
            var donor = Object.Instantiate(Get<ConstructionOptionData>("con_nec_production3_s1").Cast<Object>()).Cast<ConstructionOptionData>();
            var c = donor.Conditions._list[0].Cast<OrConditionData>().OrConditions._list[0].Cast<HasStructureConditionData>();
            c.Id = NextGateId();                                   // -> sim.UniqueId (01184830)
            c.Structure = target;                                  // -> sim.StructureIdentifier at the owner's Register (0116A750)
            c.SimulationData.Amount = 1;
            c.SimulationData.IncludesAllStructuresPhases = false;  // finished structures only (032DC7E0)
            c.SimulationData.Inverse = false;
            c.DisplayConditionProgressInTooltip = false;
            c.DisplayInToolTip = true;
            c.OnlyDisplayTooltipWhenConditionFail = onlyWhenFailing;
            c.LocaOverride = "";                                   // "Requires structure: " + the target's _name key
            return c;
        }

        /// <summary>"Requires research: R". Donor: con_spm_researchcenter_s1 placement Conditional -> Or[1] = HasResearchFulfilled.</summary>
        private static HasResearchFulfilledConfigData ResearchGate(ResearchData research, bool onlyWhenFailing)
        {
            var donor = Object.Instantiate(Get<ConstructionOptionData>("con_spm_researchcenter_s1").Cast<Object>()).Cast<ConstructionOptionData>();
            var c = donor.ConstructionPlacementEffects._list[0].Cast<ConditionalActionConfigData>()
                         .Conditions._list[0].Cast<OrConditionData>().OrConditions._list[1].Cast<HasResearchFulfilledConfigData>();
            c.Id = NextGateId();
            c.Research = research;                                 // -> sim.ResearchIdentifier (01169DA0)
            c.SimulationData.Inverse = false;
            c.DisplayInToolTip = true;
            c.OnlyDisplayTooltipWhenConditionFail = onlyWhenFailing;
            c.LocaOverride = "";
            return c;
        }

        /// <summary>M4: the Sentinel clone's multi-laser with damage of our own. The mount is written last, so a failure leaves the vanilla
        /// weapon on it.</summary>
        private static void PinLaser(TierContent t)
        {
            const string laser = "wpn_imp_sentinel_multilaser";
            var clone = WeaponClone(laser, SentinelLaser, SentinelLaserDamage, Get<WeaponSharedData>(laser).ArmorPenetration);
            ClearOverride(clone._skirmishOverrides, "OVERRIDE_KEY_Damage", isFloat: true);   // else the 4500 would win in skirmish
            var mounts = new List<WeaponData>();
            foreach (var item in Items(t.SentinelVehicle.UnitySystemData))
            {
                var m = item?.TryCast<WeaponData>();
                if (m?.WeaponSharedData?._identifier == laser) mounts.Add(m);
            }
            Check(mounts.Count == 1, $"{SentinelVehicle}: {mounts.Count} multi-laser mounts, expected 1");
            foreach (var item in Items(Get<VehicleData>(SentinelVehicleSource).UnitySystemData))
            {
                var v = item?.TryCast<WeaponData>();
                if (v != null) CheckOwn(SentinelVehicle, (mounts[0], v, "weapon mount"));
            }
            mounts[0].WeaponSharedData = clone;
            t.SentinelLaser = clone;
        }

        /// <summary>
        /// Build limit: locks the card while spawned + in-production units of the clone reach the limit (Source All,
        /// 032E0170), with its own tooltip line: the base text getter (011848B0) localizes LocaOverride without $...$
        /// replacement, so the key holds the final text. Since build 7153 the simulation refuses a request over the limit, as
        /// for every unit-option condition; up to 7087 only the card was locked.
        /// </summary>
        private static void AddUnitLimit(UnitBuildOptionData opt, UnitData unit, int limit, string textKey)
        {
            Conds(opt.Conditions, unit.Identifier + " build option").Add(new HasUnitAmountConditionData
            {
                Id = StableId(unit.Identifier + "/limit"),
                DisplayInToolTip = true,
                OnlyDisplayTooltipWhenConditionFail = false,
                LocaOverride = textKey,
                AdditionalTooltipLocaKey = "",  // deserialized vanilla conditions never hold a null string
                UnitData = unit,                // ModifySimulationData (0116A7E0) copies its identifier
                SimulationData = new SimCond.HasUnitAmountConditionSimulationData  // `new` leaves it null; Register would throw
                {
                    Comparison = SimCond.HasUnitAmountConditionSimulationData.CompareType.LessThan,
                    Source = SimCond.HasUnitAmountConditionSimulationData.UnitSource.All,
                    Amount = limit,
                    UnitIdentifier = unit.Identifier,
                    Inverse = false,
                },
            });
        }

        // ---- validation -------------------------------------------------------------------------------------

        /// <summary>Throws (so nothing of M2.2 is registered) unless every clone has the intended shape.</summary>
        private static void ValidateTiers(TierContent t)
        {
            foreach (var (s, id) in new[] { (t.Tactica, TacticaControl), (t.Mech, MechCommand), (t.Arm, ArmCommand) })
            {
                Check(Phase<GhostPreviewPhaseData>(s, 0) != null, id + ": the first phase is not the ghost");
                Check(Phase<ConstructionSitePhaseData>(s, 1)?._simulationData?.AutoGainedConstructionPointsPerSecond == 0f, id + ": the site builds itself");
                int research = 0, other = 0;
                var units = new List<string>();
                foreach (var i in Items(s.UnitySystemData))
                {
                    var r = i?.TryCast<ResearchOptionData>();
                    if (r != null)
                    {
                        research++;
                        Check(s.Pointer == t.Tactica.Pointer && r.Research != null && r.Research.Pointer == t.ResArmoured.Pointer,
                            $"{id} offers research {r.Research?._identifier}");
                    }
                    if (i?.TryCast<UpgradeSlotsData>() != null || i?.TryCast<Code.Data.Systems.ProductionThunderhawkDeliveryData>() != null) other++;
                    var u = i?.TryCast<UnitBuildOptionData>();
                    if (u != null) units.Add(u.Unit?._identifier);
                }
                Check(other == 0, id + " keeps a Space Marine upgrade slot or Thunderhawk delivery");
                Check(research == (s.Pointer == t.Tactica.Pointer ? 1 : 0), $"{id}: {research} research options");
                string expected = s.Pointer == t.Mech.Pointer ? Sentinel : s.Pointer == t.Arm.Pointer ? RogalDorn : null;
                Check(expected == null ? units.Count == 0 : units.Count == 1 && units[0] == expected, $"{id} builds [{string.Join(", ", units)}]");
            }

            CheckConditions(t.ConTactica.Conditions, ConTacticaControl);
            CheckConditions(t.ConMech.Conditions, ConMechCommand, IsStructureGate(t.Tactica));
            CheckConditions(t.ConArm.Conditions, ConArmCommand, IsResearchGate(t.ResArmoured));
            CheckConditions(t.SentinelOption.Conditions, "Sentinel option", IsStructureGate(t.Tactica));
            CheckConditions(t.DornOption.Conditions, "Rogal Dorn option", IsResearchGate(t.ResArmoured), c =>
            {
                var a = c.TryCast<HasUnitAmountConditionData>();
                var sim = a?.SimulationData;
                return sim != null && a.UnitData != null && a.UnitData.Pointer == t.Dorn.Pointer && a.DisplayInToolTip
                       && a.LocaOverride == IgText.DornLimitKey && sim.Amount == DornLimit
                       && sim.Comparison == SimCond.HasUnitAmountConditionSimulationData.CompareType.LessThan
                       && sim.Source == SimCond.HasUnitAmountConditionSimulationData.UnitSource.All;
            });
            CheckConditions(t.ResArmoured.Conditions, ResArmoured, IsStructureGate(t.Mech));
            CheckConditions(t.Drill.Conditions, ResDrill);
            CheckConditions(t.Flak.Conditions, ResFlak);

            // CreateStats clones (the first in the mod): GetAbstractSimulationData 01165080 throws on a null list and, when
            // the list is already filled, skips filling it and keeps the donor's ConfigIdentifier
            foreach (var r in new[] { t.Drill, t.Flak })
            {
                var fx = r.ResearchEffects._list;
                for (int i = 0; i < fx.Count; i++)
                {
                    var cs = fx[i]?.TryCast<CreateStatsEntityActionData>();
                    if (cs == null) continue;
                    Check(cs.SimulationData != null, r.Identifier + ": CreateStats without SimulationData");
                    cs.SimulationData._entityAuthorings ??= new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Public.Stats.IStatsEntityAuthoring>();
                    Check(cs.SimulationData._entityAuthorings.Count == 0, r.Identifier + ": CreateStats authorings already filled");
                }
            }

            // the clones own their vehicle entries: the vanilla units must be untouched
            var vanilla = Get<UnitData>("unit_imp_sentinel_multilas_default").Vehicles;
            Check(vanilla != null && vanilla.Count == 1 && vanilla[0]?.Vehicle?.Identifier == SentinelVehicleSource,
                "the vanilla Scout Sentinel no longer uses its own vehicle");
            Check(t.SentinelVehicle == null || t.Sentinel.Vehicles[0].Vehicle?.Pointer == t.SentinelVehicle.Pointer, Sentinel + " does not use the vehicle clone");
            Check(t.Sentinel.SpawnlordTags.Count == 0 && t.Dorn.SpawnlordTags.Count == 0, "a vehicle clone keeps spawnlord tags");
            Check(Find<UpgradeSlotsData>(t.Dorn.UnitySystemData) != null, RogalDorn + " lost its upgrade slots (cannon shot)");
        }

        private static Func<AbstractConditionConfigData, bool> IsStructureGate(StructureData target) =>
            c => c.TryCast<HasStructureConditionData>()?.Structure?.Pointer == target.Pointer;

        private static Func<AbstractConditionConfigData, bool> IsResearchGate(ResearchData research) =>
            c => c.TryCast<HasResearchFulfilledConfigData>()?.Research?.Pointer == research.Pointer;

        /// <summary>One owner's conditions, in order: each with an id and simulation data (Register throws without one).</summary>
        private static void CheckConditions(KingArt.ListWrapper.ConditionDataList l, string owner, params Func<AbstractConditionConfigData, bool>[] expected)
        {
            var list = l?._list;
            int n = list?.Count ?? 0;
            Check(n == expected.Length, $"{owner}: {n} conditions, expected {expected.Length}");
            for (int i = 0; i < n; i++)
            {
                var c = list[i];
                Check(c != null && !string.IsNullOrEmpty(c.Id) && c.AbstractSimulationData != null, $"{owner}: condition {i} has no id or simulation data");
                Check(expected[i](c), $"{owner}: condition {i} ({c.GetIl2CppType().Name}) is not the intended gate");
            }
        }

        /// <summary>After the leaves are registered: what the simulation made of them. Throws (-> M2.1 tree).</summary>
        private static void CheckTierLeaves(TierContent t)
        {
            CheckResearchSim(t.Drill, effects: 1, conditions: 0);
            CheckResearchSim(t.Flak, effects: 2, conditions: 0);
            CheckResearchSim(t.ResArmoured, effects: 0, conditions: 1);
            if (t.SentinelVehicle != null)
            {
                VehicleSimulationData v = null;
                Check(AbstractSimulationData<VehicleSimulationData>.TryGetEntry(SentinelVehicle, out v) && v != null, SentinelVehicle + " has no simulation data");
                // the raw field: the MaxHealth getter (032C37B0) also reads the skirmish overrides, a battle-time concern
                Check(v._maxHealth == 1300, $"{SentinelVehicle}: max health {v._maxHealth}, expected 1300");
            }
            if (t.DornVehicle != null)
            {
                VehicleSimulationData v = null;
                Check(AbstractSimulationData<VehicleSimulationData>.TryGetEntry(DornHull, out v) && v != null && v._maxHealth == DornHp, $"{DornHull}: max health {v?._maxHealth}, expected {DornHp}");
            }
            foreach (var u in new[] { t.Sentinel, t.Dorn })
            {
                UnitSimulationData s = null;
                Check(AbstractSimulationData<UnitSimulationData>.TryGetEntry(u.Identifier, out s) && s != null, u.Identifier + " has no simulation data");
                // ModifySimulationData (0117D680) rebuilds the sim vehicle list from the Unity side
                string vehicle = u.Vehicles[0].Vehicle?.Identifier;
                string simVehicle = s.Vehicles != null && s.Vehicles.Length > 0 ? s.Vehicles[0]?.VehicleDataIdentifier : null;
                Check(s.Faction == F.ImperialGuard && simVehicle == vehicle, $"{u.Identifier}: faction {s.Faction}, vehicle {simVehicle}, expected {vehicle}");
            }
        }

        private static void CheckResearchSim(ResearchData r, int effects, int conditions)
        {
            string id = r.Identifier;
            ResearchSimulationData s = null;
            Check(AbstractSimulationData<ResearchSimulationData>.TryGetEntry(id, out s) && s != null, id + " has no simulation data");
            int n = s.ResearchEffects?.Length ?? 0;
            Check(s.Faction == F.ImperialGuard && n == effects && (s.Conditions?.Length ?? 0) == conditions,
                $"{id}: faction {s.Faction}, {n} effects, {s.Conditions?.Length ?? 0} conditions");
            for (int i = 0; i < n; i++)
            {
                var cs = s.ResearchEffects[i]?.TryCast<KingArt.BattleLib.Public.Data.Actions.CreateStatsEntityActionSimulationData>();
                if (cs == null) continue;
                // the buff entity's SourceConfig is this id, and every component became an authoring
                int components = r.ResearchEffects._list[i]?.TryCast<CreateStatsEntityActionData>()?.Components?._list?.Count ?? -1;
                Check(cs.AuthoringCount == components && cs.ConfigIdentifier == id,
                    $"{id}: effect {i} has {cs.AuthoringCount} of {components} components, source {cs.ConfigIdentifier}");
                var authorings = cs._entityAuthorings;
                for (int k = 0; authorings != null && k < authorings.Count; k++)
                {
                    var tags = authorings[k]?.TryCast<KingArt.Code.Data.ApplyToTagsComponentData>();
                    // the tags filter is built from TypeReference.type; an unresolved one throws in the battle
                    if (tags != null) Check(Resolved(tags.HasTags) && Resolved(tags.AnyTags) && Resolved(tags.NoneTags), $"{id}: effect {i} has an unresolved tag");
                }
            }
        }

        private static bool Resolved(Il2CppReferenceArray<TypeReference> tags)
        {
            for (int i = 0; tags != null && i < tags.Length; i++)
                if (tags[i]?.type == null) return false;
            return true;
        }

        // ---- self-test after registration ---------------------------------------------------------------------

        /// <summary>The non-fatal M2.2 part of SelfTest: one entry per mismatch.</summary>
        private static void SelfTestTiers(List<string> problems)
        {
            var t = _tiers;
            foreach (var (con, bdg) in new[] { (ConTacticaControl, TacticaControl), (ConMechCommand, MechCommand), (ConArmCommand, ArmCommand) })
            {
                ConstructionOptionSimulationData c = null;
                if (!AbstractSimulationData<ConstructionOptionSimulationData>.TryGetEntry(con, out c) || c == null) { problems.Add(con + " not registered"); continue; }
                if (c.StructureIdentifier != bdg || c.Faction != F.ImperialGuard || c.Provider != ConstructionOptionProvider.Unit)
                    problems.Add($"{con}: structure {c.StructureIdentifier}, faction {c.Faction}, provider {c.Provider}");
                int n = c.Conditions?.Length ?? 0;
                var first = n > 0 ? c.Conditions[0] : null;
                if (con == ConTacticaControl && n != 0) problems.Add($"{con}: {n} conditions, expected none");
                if (con == ConMechCommand)
                {
                    var hs = first?.TryCast<SimCond.HasStructureConditionSimulationData>();
                    if (n != 1 || hs == null || hs.StructureIdentifier != TacticaControl || hs.Amount != 1 || hs.IncludesAllStructuresPhases)
                        problems.Add($"{con}: {n} conditions, first {first?.GetIl2CppType().Name} {hs?.StructureIdentifier} amount {hs?.Amount}");
                }
                if (con == ConArmCommand)
                {
                    var hr = first?.TryCast<SimCond.HasResearchFulfilledConfigSimulationData>();
                    if (n != 1 || hr == null || hr.ResearchIdentifier != ResArmoured)
                        problems.Add($"{con}: {n} conditions, first {first?.GetIl2CppType().Name} {hr?.ResearchIdentifier}");
                }
                StructureSimulationData s = null;
                if (!AbstractSimulationData<StructureSimulationData>.TryGetEntry(bdg, out s) || s == null) problems.Add(bdg + " not registered");
                else if (s.CanConstructByItself) problems.Add(bdg + " still builds itself");
            }

            // the options' own simulation data, filled by their Register (00EC92F0, 00EC6890)
            var sentinel = t.SentinelOption.SimulationData;
            if (sentinel?.UnitIdentifier != Sentinel || (sentinel.Conditions?.Length ?? 0) != 1
                || sentinel.Conditions[0]?.TryCast<SimCond.HasStructureConditionSimulationData>()?.StructureIdentifier != TacticaControl)
                problems.Add($"Sentinel option: unit {sentinel?.UnitIdentifier}, {sentinel?.Conditions?.Length ?? 0} conditions");
            var dorn = t.DornOption.SimulationData;
            var limit = (dorn?.Conditions?.Length ?? 0) == 2 ? dorn.Conditions[1]?.TryCast<SimCond.HasUnitAmountConditionSimulationData>() : null;
            if (dorn?.UnitIdentifier != RogalDorn || limit == null || limit.UnitIdentifier != RogalDorn || limit.Amount != DornLimit
                || dorn.Conditions[0]?.TryCast<SimCond.HasResearchFulfilledConfigSimulationData>()?.ResearchIdentifier != ResArmoured)
                problems.Add($"Rogal Dorn option: unit {dorn?.UnitIdentifier}, {dorn?.Conditions?.Length ?? 0} conditions, limit {limit?.UnitIdentifier} {limit?.Amount}");
            string tactica = Find<ResearchOptionData>(t.Tactica.UnitySystemData)?.SimulationData?.ResearchDataIdentifier;
            if (tactica != ResArmoured) problems.Add($"{TacticaControl} offers research {tactica}");
            if (!BarracksHostsResearch) problems.Add($"{Barracks} hosts no research");

            // the M2.3 weapon swap: the Sentinel's Loadout slot is registered after RegisterSwap, so it is checked here
            if (SentinelSwapReady)
            {
                try { CheckLoadoutSim(t.Sentinel, UpgSentinelMulti); }
                catch (Exception e) { problems.Add(e.Message); }
                foreach (var u in new[] { UpgSentinelMulti, UpgSentinelMissile, UpgSentinelPlasma })
                    if (!Upgrades.Contains(u)) problems.Add(u + " missing from the Guard's upgrade list");
            }

            // balance values (not worth dropping M2.2 for)
            var balance = new List<(string, float, int)> { (Sentinel, 28f, SentinelRating), (RogalDorn, 53f, DornRating) };
            if (SentinelSwapReady) balance.AddRange(new[] { (SentinelMissile, 28f, SentinelRating), (SentinelPlasma, 28f, SentinelRating) });
            foreach (var (id, upkeep, rfs) in balance)
            {
                UnitSimulationData u = null;
                if (AbstractSimulationData<UnitSimulationData>.TryGetEntry(id, out u) && u != null && (u.RatingForSkirmish != rfs || u._requisitionUpkeep != upkeep))
                    problems.Add($"{id}: skirmish rating {u.RatingForSkirmish}, upkeep {u._requisitionUpkeep}");
            }
            // the build panel order: SelfTestPanel (M2.5), also when the tiers are out
        }
    }
}
