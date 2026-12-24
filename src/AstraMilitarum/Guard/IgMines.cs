using System;
using System.Collections.Generic;
using System.Text;
using Assets.Code.Data.Entities;
using KingArt.BattleLib.Abilities;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Resources;
using KingArt.Data;
using F = KingArt.BattleLib.Config.Faction;
using Object = UnityEngine.Object;
using SimAct = KingArt.BattleLib.Data.Actions;
using SimCond = KingArt.BattleLib.Data.Conditions;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.5 part M (build 7087, research notes m25, final recipe section 7): the Enginseer buys "Mine Field" once
    /// (a purchasable ability slot, the Necron Spyder's precedent) and gets "Lay Mines": a copy of the Phobos captain's
    /// planter that plants a persistent copy of his haywire mine. Charges limit the rate; the cap of MineCap mines on the
    /// field (all players: the count is global) is enforced by the simulation when a plant starts, through inverse "count == N"
    /// conditions (an equality test). The mine appears 1 s later, so k planters that start within that second at MineCap - 1
    /// end at MineCap + k - 1: accepted, the cap is soft. The MineCapGuards conditions keep it closed up there, for k up to
    /// MineCapGuards. Prepared, validated, registered and published in its own isolation; a failure leaves the Enginseer with
    /// its Repair only.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string MineCbd = "cbd_imp_mine_skm", AbiMines = "abi_imp_enginseer_mines_skm", UpgMines = "upg_imp_enginseer_mines_skm",
            MinesLimitKey = "imp_condition_mines_limit";
        /// <summary>[V 7087 00EB3430] AbstractAbilityData.ModifySimulationData sizes an ability's sim ExecutionConditions to the
        /// Unity list + 1, fills it with the Unity conditions in order (each one's ModifySimulationData, then its
        /// AbstractSimulationData object) and stores last, for every ability, its own IsUnitInTransitConditionSimulationData
        /// { UniqueId = this, Inverse = true }: "the caster is not traversing a structure" (Validate 032EBC80 =
        /// IStructureTransitSystem.IsTraversingUnit, slot 4). So the vanilla planter (empty Unity list) has 1 sim condition and
        /// Lay Mines MineCapGuards + 1.</summary>
        internal const string TransitConditionId = "A6657AEE-349B-42FA-BFA9-35A3154471D6";
        /// <summary>The vanilla planter's sim as PlanterSimPrint reads it (build 7087).</summary>
        internal const string PlanterSimWant = "cooldown 60, charges 0, conditions 1 = 0 + transit";
        /// <summary>Fallback switches: no mines at all; the upgrade pre-installed instead of bought; the datasmith clip on the
        /// planting step (false: none).</summary>
        internal static bool MineField = true, MinesFree = false, MineClip = true;
        /// <summary>[P] MineCap may be set by [Test] M25MineCap (applied in Plugin.Load, before the injection).</summary>
        internal static int MineCap = 8, MineCapGuards = 12, MineCharges = 3;
        /// <summary>[P] refill and cooldown in seconds, the fixed planting step, the lifetime (0 = persistent, ROSTER row 13).</summary>
        internal static float MineRefill = 40f, MineCooldown = 3f, MineStep = 1.5f, MineLifetime = 0f;
        internal static float MineReq = 100f, MinePow = 15f, MineTime = 20f;   // [P] the purchase
        internal static bool MinesReady { get; private set; }
        /// <summary>PlanterSimPrint at the start of PrepareMines, before any Guard data is registered (null: the mines were not
        /// prepared); m25 (i) compares the in-battle print with it.</summary>
        internal static string VanillaPlanterSim { get; private set; }

        private sealed class MinesContent
        {
            internal ComponentBasedData Cbd;
            internal AbstractAbilityData Ability;
            internal UpgradeData Upgrade;
            internal UpgradeSlotData Slot;   // added to the (unregistered) Enginseer in Inject; DropMines takes it out
            internal string VanillaSim;      // PlanterSimPrint before Prepare; CheckMinesSim compares
        }

        // ---- prepare ----------------------------------------------------------------------------------------

        private static MinesContent PrepareMines()
        {
            string vanilla = VanillaMinesPrint();
            var m = new MinesContent { VanillaSim = PlanterSimPrint() };
            VanillaPlanterSim = m.VanillaSim;
            // the converter's one extra condition, read off the vanilla planter before anything is registered: CheckMinesSim
            // expects exactly this tail after our caps
            Check(m.VanillaSim == PlanterSimWant, $"vanilla abi_spm_phoboscptuniq_bomb_plant sim: {m.VanillaSim} (expected {PlanterSimWant})");

            // 1. the entity: no lifetime (or a long one); everything else as the Phobos mine
            m.Cbd = Copy<ComponentBasedData>("com_haywire_mine_cbd", MineCbd);
            var src = Get<ComponentBasedData>("com_haywire_mine_cbd");
            var comps = m.Cbd.Components._list;
            var vcomps = src.Components._list;                                  // List<ComponentData>: a class list
            Check(comps.Count == 12 && vcomps.Count == 12 && comps.Pointer != vcomps.Pointer, "haywire mine: 12 own components expected");
            var seen = new HashSet<IntPtr>();
            for (int i = 0; i < comps.Count; i++)
                Check(comps[i] != null && comps[i].Pointer != vcomps[i]?.Pointer && seen.Add(comps[i].Pointer), $"mine component {i} shared or repeated");
            int lifeAt = -1;
            for (int i = 0; i < comps.Count && lifeAt < 0; i++) if (comps[i].TryCast<LifetimeComponentData>() != null) lifeAt = i;
            Check(lifeAt >= 0 && comps[lifeAt].Cast<LifetimeComponentData>().TimeInSec == 120f, "mine lifetime shape");
            if (MineLifetime <= 0f) comps.RemoveAt(lifeAt);                     // persistent
            else comps[lifeAt].Cast<LifetimeComponentData>().TimeInSec = MineLifetime;   // never 0 or Infinity [I 00ED2200]
            // [V 7087] GetComponent<T> 0148E950 reads this cache (+0x68) with no null check and only fills it; the ctor 0117FB90
            // is its only creator. Null was the m25 run 2 crash (an NRE in SpatialModelRegistrySystem.Prepare at the first
            // plant). The clone keeps its own map, emptied; a new one only if it has none or the vanilla mine's.
            var cache = m.Cbd._componentMap;
            if (cache == null || cache.Pointer == src._componentMap?.Pointer)
                m.Cbd._componentMap = new Il2CppSystem.Collections.Generic.Dictionary<Il2CppSystem.Type, Assets.Code.Data.ComponentData>();
            else cache.Clear();
            m.Cbd.DisplayName = "Astra Militarum Mine";                         // editor label only
            Check((m.Cbd.SpawnlordTags?.Length ?? 0) == 0 && (m.Cbd.GameplayTags?.Length ?? 0) == 0, "mine tags");
            // UnitySystemData: ExecuteOnTrigger Removed -> aed_spm_phoboscptuniq_mine + force_haywiremine (shared, not edited)

            // 2. the ability
            m.Ability = Copy<AbstractAbilityData>("abi_spm_phoboscptuniq_bomb_plant", AbiMines);
            var a = m.Ability.Cast<MultiStepAbilityData>();
            var va = Get<AbstractAbilityData>("abi_spm_phoboscptuniq_bomb_plant").Cast<MultiStepAbilityData>();
            var steps = a.Steps._list;
            Check(steps.Count == 1 && steps.Pointer != va.Steps._list.Pointer && steps[0].Pointer != va.Steps._list[0].Pointer, "bomb plant steps");
            var step = steps[0];
            Check(step.Actions._list.Count == 1, "bomb plant step actions");
            var spawn = step.Actions._list[0].TryCast<SpawnComponentBasedEntityActionConfigData>();
            Check(spawn != null && spawn.Pointer != va.Steps._list[0].Actions._list[0].Pointer
                  && spawn.ComponentBasedData?._identifier == "com_haywire_mine_cbd", "bomb plant spawn action");
            spawn.ComponentBasedData = m.Cbd;                       // -> sim ComponentBasedDataIdentifier (00EB6130, read only)
            var proto = Get<AbstractAbilityData>("abi_adm_datasmith_protocol_switch").Cast<MultiStepAbilityData>().Steps._list[0];
            Check(proto.AlwaysUseFallbackDuration && proto.AnimationClip != null, "datasmith protocol switch step shape");
            step.AnimationClip = MineClip ? proto.AnimationClip : null;   // a datasmith clip; the Phobos one is another rig
            step.AlwaysUseFallbackDuration = true;
            step.FallbackDuration = MineStep;                       // 1.5 > ActionsDelay 1.0 (GetDuration 00EB8880)
            Check(step.ActionsDelay < MineStep && !step.NormalizedActionDelay, "mine step timing");
            var s = a.SimulationData;                               // MultiStepAbilitySimulationData
            Check(s.TargetType == AbilityTargetType.Free && s._range == 4f && s._cooldown == 60f && s.MaxCharges == 0, "bomb plant sim shape");
            s._cooldown = MineCooldown;
            s.MaxCharges = MineCharges;
            s.ChargeRefillCooldown = MineRefill;
            Check(a.ShoutIdentifiers != null && a.ShoutIdentifiers.Pointer != va.ShoutIdentifiers?.Pointer, "bomb plant shouts shared");
            a.ShoutIdentifiers.Clear();                             // no datasmith "mine" line
            a.ToolTipLocaKeyNameOverride = "";                      // -> tooltip_<id>_title / _content (00EB32D0 / 00EB3340)
            a.ToolTipLocaKeyDescriptionOverride = "";
            // the icon stays Icon_abi_spm_phoboscptuniq_bomb_plant; AutoAbilityInfo stays cyrus_bomb_plant (an AI hint, shared)

            // 3. the cap: inverse "count == N" for N = MineCap .. MineCap + MineCapGuards - 1 (an equality test on a global count).
            //    Unity side: these MineCapGuards only; the sim array gets the converter's transit condition after them (TransitConditionId)
            Check(a.ExecutionConditions != null && a.ExecutionConditions.Pointer != va.ExecutionConditions?.Pointer, "bomb plant condition list shared");   // before Conds may create its list
            var conds = Conds(a.ExecutionConditions, AbiMines);    // List<AbstractConditionConfigData>, empty in vanilla
            Check(conds.Count == 0 && conds.Pointer != va.ExecutionConditions?._list?.Pointer, "bomb plant conditions");
            for (int i = 0; i < MineCapGuards; i++)
            {
                var donor = Object.Instantiate(Get<AbstractAbilityData>("tls_abi_spm_chaplainuniq_spawn_utilitycrate").Cast<Object>()).Cast<AbstractAbilityData>();
                var dl = donor.ExecutionConditions?._list;
                var c = dl != null && dl.Count == 1 ? dl[0].TryCast<HasComponentBasedDataConditionData>() : null;
                Check(c != null && c.Identifier == "cbd_com_crateutility_players" && c.SimulationData.Inverse && c.SimulationData.Amount == 2, "crate cap condition shape");
                c.Id = StableId("mines/cap/" + i);                  // distinct ids (sim UniqueId)
                c.Identifier = MineCbd;                             // -> sim ComponentIdentifier (01168CD0)
                c.SimulationData.Amount = MineCap + i;
                c.DisplayInToolTip = i == 0;
                c.DisplayConditionProgressInTooltip = i == 0;
                c.LocaOverride = i == 0 ? MinesLimitKey : "";       // shown as is (011848B0)
                conds.Add(c);
            }

            // 4. the upgrade
            m.Upgrade = GuardUpgrade("upg_spm_phoboscptuniq_bomb_plant_ability", UpgMines, ownName: true);   // faction 5, name stem = id
            m.Upgrade.LocaKeyDescriptionOverride = UpgMines;        // own description too (-> id_description, 0117E510)
            var us = m.Upgrade.SimulationData;
            Check(us.SlotTag == "equipment" && (m.Upgrade.UpgradeEffects?._list?.Count ?? 0) == 1, "bomb plant upgrade shape");
            (FirstEffect<AssignAbilityActionConfigData>(m.Upgrade) ?? throw new InvalidOperationException("bomb plant upgrade: no AssignAbility")).Ability = m.Ability;
            us.SlotTag = MinesFree ? "starterskill2" : "ability";   // purchasable: must equal the slot tag (034BA600); pre-installs are not tag-checked
            us._upgradeCost = Costs((ResourceType.Requisition, MineReq), (ResourceType.Power, MinePow));
            us._upgradeTime = MineTime;
            us.Removable = false;                                   // as the Spyder's ability upgrade
            us._cachedCombinedUpgradeCosts = null;

            // 5. the slot (Spyder: Single "ability", 1 option, no conditions, not pre-installed)
            var spyder = Object.Instantiate(Get<UnitData>("unit_nec_spyder_claws_default").Cast<Object>()).Cast<UnitData>();
            foreach (var sl in HeroSlots(spyder)) if (sl?.SlotTag == "ability") m.Slot = sl;
            Check(m.Slot != null && m.Slot.SlotType == UpgradeSlotType.Single && m.Slot.PreInstalledUpgradeData == null
                  && m.Slot.AvailableUpgradeOptions?._list?.Count == 1 && (m.Slot.AvailableUpgradeOptions._list[0].UpgradeConditions?._list?.Count ?? 0) == 0,
                "Spyder ability slot shape");
            m.Slot.AvailableUpgradeOptions._list[0].Upgrade = m.Upgrade;   // -> sim UpgradeDataIdentifier
            if (MinesFree) { m.Slot.SlotTag = us.SlotTag; m.Slot.PreInstalledUpgradeData = m.Upgrade; }
            m.Slot.IgnoreUpgradeActions = false;

            ValidateMines(m);
            Check(VanillaMinesPrint() == vanilla, "a Mine Field edit reached vanilla data");
            return m;
        }

        private static void ValidateMines(MinesContent m)
        {
            // the entity
            var comps = m.Cbd.Components._list;
            Check(comps.Count == (MineLifetime <= 0f ? 11 : 12), $"{MineCbd}: {comps.Count} components");
            LifetimeComponentData life = null;
            SelfDestructRadiusComponentData radius = null;
            HealthComponentData health = null;
            VisibilityComponentData vis = null;
            for (int i = 0; i < comps.Count; i++)
            {
                life ??= comps[i]?.TryCast<LifetimeComponentData>();
                radius ??= comps[i]?.TryCast<SelfDestructRadiusComponentData>();
                health ??= comps[i]?.TryCast<HealthComponentData>();
                vis ??= comps[i]?.TryCast<VisibilityComponentData>();
            }
            Check(MineLifetime <= 0f ? life == null : life != null && life.TimeInSec == MineLifetime, MineCbd + ": lifetime");
            Check(radius != null && radius.Radius == 4f && health != null && health.MaxHealth == 300 && vis != null && vis.InvisibleRange == 14f,
                $"{MineCbd}: trigger radius {radius?.Radius}, health {health?.MaxHealth}, invisible range {vis?.InvisibleRange} (expected 4, 300, 14)");
            int triggers = 0;
            string fx = "";
            foreach (var item in Items(m.Cbd.UnitySystemData))
            {
                var t = item?.TryCast<ExecuteOnTriggerData>();
                if (t == null) continue;
                triggers++;
                var l = t.ExecuteEffects?._list;
                for (int i = 0; l != null && i < l.Count; i++)
                    fx += (l[i]?.TryCast<CreateAreaOfEffectActionConfigData>()?.AoeData?._identifier ?? l[i]?.TryCast<CreateForceActionConfigData>()?.ForceData?._identifier) + ",";
                fx += "/" + t.SimulationData?.ExecuteOnTriggerType;
            }
            Check(triggers == 1 && fx.StartsWith("aed_spm_phoboscptuniq_mine,force_haywiremine,/"), $"{MineCbd}: {triggers} triggers [{fx}]");
            // our Register runs ExecuteOnTriggerData.Register 00EC6050 on the trigger: it writes the trigger's
            // SimulationData.ExecuteEffects and calls every effect's converter, so all of them must be the clone's own
            // (UnitySystemData and ExecuteEffects are [SerializeReference]: Instantiate deep-copies them [V attrs; I copy])
            var vmine = Get<ComponentBasedData>("com_haywire_mine_cbd");
            var mt = Find<ExecuteOnTriggerData>(m.Cbd.UnitySystemData);
            var vt = Find<ExecuteOnTriggerData>(vmine.UnitySystemData);
            var el = mt?.ExecuteEffects?._list;
            var vel = vt?.ExecuteEffects?._list;
            bool own = mt != null && vt != null && mt.Pointer != vt.Pointer && mt.SimulationData != null && mt.SimulationData.Pointer != vt.SimulationData?.Pointer
                       && el != null && vel != null && el.Pointer != vel.Pointer && el.Count == vel.Count;
            for (int i = 0; own && i < el.Count; i++) own = el[i] != null && el[i].Pointer != vel[i]?.Pointer;
            Check(own, MineCbd + ": its trigger or the trigger's effects are com_haywire_mine_cbd's");
            CheckMineLookups(m.Cbd, vmine);

            // the ability
            var a = m.Ability.Cast<MultiStepAbilityData>();
            var steps = a.Steps._list;
            var spawn = steps.Count == 1 && steps[0].Actions._list.Count == 1 ? steps[0].Actions._list[0].TryCast<SpawnComponentBasedEntityActionConfigData>() : null;
            Check(spawn != null && spawn.ComponentBasedData?.Pointer == m.Cbd.Pointer && steps[0].AlwaysUseFallbackDuration && steps[0].FallbackDuration == MineStep,
                AbiMines + ": the step does not plant the Guard mine on a fixed step");
            var s = a.SimulationData;
            Check(s.MaxCharges == MineCharges && s.ChargeRefillCooldown == MineRefill && s._cooldown == MineCooldown, $"{AbiMines}: charges, refill or cooldown");
            var conds = a.ExecutionConditions._list;
            Check(conds.Count == MineCapGuards, $"{AbiMines}: {conds.Count} conditions, expected {MineCapGuards}");
            for (int i = 0; i < conds.Count; i++)
            {
                var c = conds[i]?.TryCast<HasComponentBasedDataConditionData>();
                Check(c != null && !string.IsNullOrEmpty(c.Id) && c.Identifier == MineCbd && c.SimulationData != null && c.SimulationData.Amount == MineCap + i
                      && c.SimulationData.Inverse, $"{AbiMines}: cap condition {i}");
            }
            Check(a.ShoutIdentifiers.Count == 0 && !string.IsNullOrEmpty(a.Icon) && a.ToolTipLocaKeyNameOverride == "" && a.ToolTipLocaKeyDescriptionOverride == "",
                AbiMines + ": shouts, icon or tooltip overrides");

            // the upgrade and the slot
            var u = m.Upgrade;
            var us = u.SimulationData;
            Check(us.Faction == F.ImperialGuard && us.SlotTag == (MinesFree ? "starterskill2" : "ability")
                  && FirstEffect<AssignAbilityActionConfigData>(u)?.Ability?.Pointer == m.Ability.Pointer
                  && CostOf(us._upgradeCost, ResourceType.Requisition) == MineReq && CostOf(us._upgradeCost, ResourceType.Power) == MinePow && us._upgradeTime == MineTime
                  && u.LocaKeyNameOverride == UpgMines && u.LocaKeyDescriptionOverride == UpgMines,
                $"{UpgMines}: faction {us.Faction}, tag {us.SlotTag}, ability, cost, time or text stems");
            Check(m.Slot.SlotType == UpgradeSlotType.Single && m.Slot.AvailableUpgradeOptions._list.Count == 1
                  && m.Slot.AvailableUpgradeOptions._list[0].Upgrade?.Pointer == u.Pointer
                  && (MinesFree ? m.Slot.PreInstalledUpgradeData?.Pointer == u.Pointer : m.Slot.PreInstalledUpgradeData == null),
                "the mines slot does not offer the Guard upgrade");
        }

        /// <summary>
        /// [V 7087] The battle's own lookups on the mine entity, checked against the vanilla mine before anything is registered
        /// (throws: the Mine Field is left out instead of ending a match). Each system that meets a component-based entity
        /// resolves its ComponentBasedData by identifier (op_Explicit) and calls GetComponent&lt;T&gt; 0148E950: it reads
        /// _componentMap (+0x68) with no null check, on a miss enumerates Components (+0x40; GetEnumerator 02BF05C0 reads its
        /// _list +0x10) and caches the first IsInst hit; only the ctor 0117FB90 creates the map. Its T at all 14 call sites:
        /// SpatialModel and Shapes (SpatialModelRegistrySystem.Prepare 00ED4D40: the run 2 crash), Combat
        /// (CombatRegistrySystem.Register 00ECE5E0: ValueOrError), PrefabView (PrefabViewRegistrySystem 00ED2F80 / 00ED31F0;
        /// ModelDescriptor 00EDC9D0: ValueOrError, then an NRE without a valid AssetReferenceGameObject), SelectionCircle
        /// (SelectionCircleManager), Shapes (AvoidanceObjectRegistrySystem), MediumDestructible (three destructible systems),
        /// SimpleDestructibleComponentBasedData (simple destructibles), ScriptingPreview (the editor preview).
        /// </summary>
        private static void CheckMineLookups(ComponentBasedData mine, ComponentBasedData van)
        {
            // 1. what GetComponent dereferences
            var cache = mine._componentMap;
            Check(cache != null, MineCbd + ": no component cache; GetComponent<T> would throw a NullReferenceException in the battle");
            Check(cache.Pointer != van._componentMap?.Pointer && cache.Count == 0, $"{MineCbd}: component cache shared with the vanilla mine or not empty ({cache.Count})");
            var list = mine.Components?._list;
            var vlist = van.Components?._list;
            Check(list != null && vlist != null && list.Pointer != vlist.Pointer, MineCbd + ": no own component list");
            // 2. what each lookup finds: the same as for the vanilla mine (which differs only in the lifetime, never looked up)
            string found = CbdLookups(list), want = CbdLookups(vlist);
            Check(found == want && found[2] == '+' && found[3] == '+',
                $"{MineCbd}: the battle's lookups find [{found}], the vanilla mine's [{want}] ({CbdLookupNames}; Combat and PrefabView must be found)");
            // 3. the view: our own PrefabViewComponentData with the vanilla prefab
            var pv = CbdFirst<PrefabViewComponentData>(list);
            var vpv = CbdFirst<PrefabViewComponentData>(vlist);
            string guid = pv?.Prefab?.AssetGUID;
            Check(pv != null && vpv != null && pv.Pointer != vpv.Pointer && !string.IsNullOrEmpty(guid) && guid == vpv.Prefab?.AssetGUID,
                $"{MineCbd}: prefab {guid} (the vanilla mine's {vpv?.Prefab?.AssetGUID}), view component shared {pv?.Pointer == vpv?.Pointer}");
            // 4. the game's own GetComponent<T> on a throwaway copy of the vanilla mine, then on ours
            string probe = ProbeMineLookups(mine, van, want);
            mine._componentMap.Clear();   // the probe cached our own components; registered as built: empty
            Check(mine._componentMap.Count == 0, MineCbd + ": the component cache is not empty after the probe");
            // m25 run 3: one line per load (grep "component lookups")
            Plugin.Logger.LogInfo($"Mine Field (M2.5): {MineCbd} component lookups [{found}] as com_haywire_mine_cbd's ({CbdLookupNames}); own empty cache; " +
                                  $"the game's GetComponent<T>: {probe}");
        }

        private const string CbdLookupNames = "SpatialModel Shapes Combat PrefabView SelectionCircle MediumDestructible SimpleDestructible ScriptingPreview";

        private static string CbdLookups(Il2CppSystem.Collections.Generic.List<Assets.Code.Data.ComponentData> l) => new string(new[]
        {
            CbdHas<SpatialModelComponentData>(l), CbdHas<ShapesComponentData>(l), CbdHas<CombatComponentData>(l), CbdHas<PrefabViewComponentData>(l),
            CbdHas<SelectionCircleComponentData>(l), CbdHas<MediumDestructibleComponentData>(l), CbdHas<SimpleDestructibleComponentBasedData>(l),
            CbdHas<ScriptingPreviewComponentData>(l),
        });

        private static char CbdHas<T>(Il2CppSystem.Collections.Generic.List<Assets.Code.Data.ComponentData> l) where T : Assets.Code.Data.ComponentData =>
            CbdFirst<T>(l) != null ? '+' : '-';

        /// <summary>What GetComponent&lt;T&gt; returns on a cache miss: the first element that is a T (TryCast = IsInst).</summary>
        private static T CbdFirst<T>(Il2CppSystem.Collections.Generic.List<Assets.Code.Data.ComponentData> l) where T : Assets.Code.Data.ComponentData
        {
            for (int i = 0; i < l.Count; i++)
            {
                var t = l[i]?.TryCast<T>();
                if (t != null) return t;
            }
            return null;
        }

        /// <summary>
        /// The game's GetComponent&lt;T&gt; 0148E950 itself (the code the battle runs) for the 8 lookups, first on a throwaway copy of
        /// the vanilla mine (GetComponent fills the cache it reads, and the vanilla mine's must not be written), then on ours.
        /// '!' = the game's code threw (an Il2CppException: the run 2 crash would show here). If the copy does not give the
        /// vanilla list's answer the probe itself is unusable [I: Option&lt;T&gt; is a generic struct returned through
        /// runtime_invoke, the plugin's first such call]: logged, the structural checks stand. Returns what the load line shows.
        /// </summary>
        private static string ProbeMineLookups(ComponentBasedData mine, ComponentBasedData van, string want)
        {
            ComponentBasedData copy = null;
            string seen;
            try
            {
                copy = Object.Instantiate(van.Cast<Object>()).Cast<ComponentBasedData>();   // unregistered; AbstractScriptableData has no OnEnable/OnDestroy
                seen = CbdGameLookups(copy);
            }
            catch (Exception e) { seen = $"{e.GetType().Name}: {e.Message}"; }
            finally { if (copy != null) Object.Destroy(copy.Cast<Object>()); }
            if (seen != want)
            {
                Plugin.Logger.LogWarning($"Mine Field (M2.5): GetComponent probe unusable (a copy of the vanilla mine gives [{seen}], its list [{want}]); the structural checks stand");
                return "probe unusable";
            }
            string mineSeen = CbdGameLookups(mine);
            Check(mineSeen == want, $"{MineCbd}: the game's GetComponent<T> gives [{mineSeen}] ('!' = it threw), the vanilla mine [{want}] ({CbdLookupNames})");
            return $"[{mineSeen}], as on a copy of the vanilla mine";
        }

        private static string CbdGameLookups(ComponentBasedData d) => new string(new[]
        {
            CbdGameHas<SpatialModelComponentData>(d), CbdGameHas<ShapesComponentData>(d), CbdGameHas<CombatComponentData>(d), CbdGameHas<PrefabViewComponentData>(d),
            CbdGameHas<SelectionCircleComponentData>(d), CbdGameHas<MediumDestructibleComponentData>(d), CbdGameHas<SimpleDestructibleComponentBasedData>(d),
            CbdGameHas<ScriptingPreviewComponentData>(d),
        });

        private static char CbdGameHas<T>(ComponentBasedData d) where T : Assets.Code.Data.ComponentData
        {
            try { return d.GetComponent<T>().hasValue ? '+' : '-'; }
            catch (Il2CppInterop.Runtime.Il2CppException) { return '!'; }
        }

        /// <summary>The vanilla objects the mines copy from, compared before and after Prepare.</summary>
        private static string VanillaMinesPrint()
        {
            var sb = new StringBuilder();
            var pa = Get<AbstractAbilityData>("abi_spm_phoboscptuniq_bomb_plant").Cast<MultiStepAbilityData>();
            var pstep = pa.Steps._list.Count > 0 ? pa.Steps._list[0] : null;
            sb.Append("planter:").Append(pa.Steps._list.Count).Append('/').Append(pstep?.Actions?._list?.Count > 0
                ? pstep.Actions._list[0].TryCast<SpawnComponentBasedEntityActionConfigData>()?.ComponentBasedData?._identifier : "-")
              .Append('/').Append(pstep?.AnimationClip?.Pointer).Append('/').Append(pstep?.AlwaysUseFallbackDuration).Append('/').Append(pstep?.FallbackDuration)
              .Append('/').Append(pa.SimulationData._cooldown).Append('/').Append(pa.SimulationData.MaxCharges)
              .Append('/').Append(pa.ExecutionConditions?._list?.Count).Append('/').Append(pa.ShoutIdentifiers?.Count);
            var mine = Get<ComponentBasedData>("com_haywire_mine_cbd");
            float life = -1f, radius = -1f;
            var comps = mine.Components._list;
            for (int i = 0; i < comps.Count; i++)
            {
                var l = comps[i]?.TryCast<LifetimeComponentData>();
                if (l != null) life = l.TimeInSec;
                var r = comps[i]?.TryCast<SelfDestructRadiusComponentData>();
                if (r != null) radius = r.Radius;
            }
            sb.Append("\nmine:").Append(comps.Count).Append('/').Append(life).Append('/').Append(radius);
            var up = Get<UpgradeData>("upg_spm_phoboscptuniq_bomb_plant_ability");
            sb.Append("\nupgrade:").Append(up.SimulationData.Faction).Append('/').Append(up.SimulationData.SlotTag)
              .Append('/').Append(FirstEffect<AssignAbilityActionConfigData>(up)?.Ability?._identifier)
              .Append('/').Append(CostOf(up.SimulationData._upgradeCost, ResourceType.Requisition)).Append('/').Append(CostOf(up.SimulationData._upgradeCost, ResourceType.Power));
            var crate = Get<AbstractAbilityData>("tls_abi_spm_chaplainuniq_spawn_utilitycrate").ExecutionConditions?._list;
            var cc = crate != null && crate.Count > 0 ? crate[0]?.TryCast<HasComponentBasedDataConditionData>() : null;
            sb.Append("\ncrate:").Append(crate?.Count).Append('/').Append(cc?.Identifier).Append('/').Append(cc?.SimulationData?.Amount).Append('/').Append(cc?.SimulationData?.Inverse);
            string spyder = "-";
            foreach (var sl in HeroSlots(Get<UnitData>("unit_nec_spyder_claws_default")))
                if (sl?.SlotTag == "ability") spyder = sl.AvailableUpgradeOptions?._list?.Count > 0 ? sl.AvailableUpgradeOptions._list[0].Upgrade?._identifier : "none";
            sb.Append("\nspyder:").Append(spyder);
            var proto = Get<AbstractAbilityData>("abi_adm_datasmith_protocol_switch").Cast<MultiStepAbilityData>().Steps._list[0];
            sb.Append("\nprotocol switch:").Append(proto.AnimationClip?.Pointer).Append('/').Append(proto.AlwaysUseFallbackDuration);
            return sb.ToString();
        }

        /// <summary>The converter's own condition (TransitConditionId): an Inverse IsUnitInTransit check on the caster.</summary>
        internal static bool IsTransitCondition(SimCond.AbstractConditionData c) =>
            c != null && c.Inverse && !c.ValidateTargetInstead && c.UniqueId == TransitConditionId
            && c.TryCast<SimCond.IsUnitInTransitConditionSimulationData>() != null;

        /// <summary>An ability's sim conditions: "N = K + transit" when the last one, and only it, is the converter's transit
        /// condition (K = the Unity-side ones), else "N [type names]".</summary>
        internal static string SimConditionsShape(AbstractAbilitySimulationData a)
        {
            var sc = a?.ExecutionConditions;
            if (sc == null) return "none";
            int n = sc.Length, transit = 0;
            for (int i = 0; i < n; i++) if (IsTransitCondition(sc[i])) transit++;
            if (n > 0 && transit == 1 && IsTransitCondition(sc[n - 1])) return $"{n} = {n - 1} + transit";
            var names = new List<string>();
            for (int i = 0; i < n; i++) names.Add(sc[i] == null ? "null" : sc[i].GetIl2CppType().Name + (sc[i].Inverse ? " (inverse)" : ""));
            return $"{n} [{string.Join(", ", names)}]";
        }

        /// <summary>The vanilla planter's sim as PrepareMines, CheckMinesSim and m25 (i) read it. Never throws.</summary>
        internal static string PlanterSimPrint()
        {
            try
            {
                AbstractAbilitySimulationData p = null;
                if (!AbstractSimulationData<AbstractAbilitySimulationData>.TryGetEntry("abi_spm_phoboscptuniq_bomb_plant", out p) || p == null) return "-";
                return $"cooldown {p._cooldown:F0}, charges {p.MaxCharges}, conditions {SimConditionsShape(p)}";
            }
            catch (Exception e) { return "error: " + e.Message; }
        }

        // ---- register, drop, publish ------------------------------------------------------------------------

        private static bool RegisterMines(MinesContent m)
        {
            try
            {
                Register(m.Cbd);            // ComponentBasedData + ComponentBasedSimulationData
                Register(m.Ability);
                Register(m.Upgrade);
                CheckMinesSim(m);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Mine Field (M2.5) could not be registered; the Enginseer has no mines: " + e);
                return false;
            }
        }

        /// <summary>Before Register(enginseer): the mines slot leaves it again. Throws only if the drop failed (our slot is still
        /// there) or the Repair is gone, the two things a registered Enginseer must not have; any other slot layout (a later
        /// datasmith with a third slot BuildEnginseer keeps) is logged, never fatal (it is not the mines' to judge).</summary>
        private static void DropMines(MinesContent m, UnitData enginseer)
        {
            var slots = HeroSlots(enginseer);                       // List<UpgradeSlotData>, a class list
            for (int i = slots.Count - 1; i >= 0; i--)
                if (slots[i] != null && slots[i].Pointer == m.Slot.Pointer) slots.RemoveAt(i);
            bool left = false, repair = false;
            var layout = new List<string>();
            for (int i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                layout.Add(s == null ? "null" : $"{s.SlotTag}:{s.PreInstalledUpgradeData?._identifier}");
                if (s == null) continue;
                if (s.Pointer == m.Slot.Pointer) left = true;
                if (s.SlotTag == "starterskill" && s.PreInstalledUpgradeData?._identifier == RepairUpgrade) repair = true;
            }
            Check(!left && repair, $"Enginseer slots after dropping the mines: [{string.Join(", ", layout)}] (mines slot left {left}, Repair {repair})");
            if (slots.Count != 1)
                Plugin.Logger.LogWarning($"Mine Field (M2.5) dropped; the Enginseer keeps {slots.Count} slots: [{string.Join(", ", layout)}] (7087: the Repair only)");
        }

        private static void PublishMines(MinesContent m)
        {
            Upgrades.Add(UpgMines);   // a non-empty upgrades whitelist is the exact set (0335FCF0)
            _mines = m;
            MinesReady = true;
        }

        /// <summary>What the simulation made of the mine, the ability and the upgrade (throws: the part is dropped).</summary>
        private static void CheckMinesSim(MinesContent m)
        {
            ComponentBasedData cbd = null;
            Check(AbstractScriptableData<ComponentBasedData>.TryGetData(MineCbd, out cbd) && cbd != null && cbd.Pointer == m.Cbd.Pointer, MineCbd + " did not register");
            ComponentBasedSimulationData cs = null, vcs = null;
            AbstractSimulationData<ComponentBasedSimulationData>.TryGetEntry("com_haywire_mine_cbd", out vcs);
            Check(AbstractSimulationData<ComponentBasedSimulationData>.TryGetEntry(MineCbd, out cs) && cs != null && cs.Pointer != vcs?.Pointer,
                MineCbd + ": no own simulation data");
            // a spawn runs _authoring.Execute (ModifySimulationData 0117FA4D: Init(authoring = this)) and every registry system
            // calls GetComponent<T> on the registered object (0148E950: no null check on the cache)
            Check(cs._authoring?.Pointer == m.Cbd.Pointer && cbd._componentMap != null,
                $"{MineCbd}: spawns our components {cs._authoring?.Pointer == m.Cbd.Pointer}, component cache {cbd._componentMap != null}");
            var a = AbilitySim<MultiStepAbilitySimulationData>(AbiMines);
            Check(a != null && a.Steps != null && a.Steps.Count == 1 && a.Steps[0].Duration == MineStep, $"{AbiMines}: steps ({a?.Steps?.Count}, duration {(a?.Steps?.Count > 0 ? a.Steps[0].Duration : -1)})");
            var spawn = a.Steps[0].Actions != null && a.Steps[0].Actions.Count > 0 ? a.Steps[0].Actions[0]?.TryCast<SimAct.SpawnComponentBasedEntityActionConfigSimulationData>() : null;
            Check(spawn != null && spawn.ComponentBasedDataIdentifier == MineCbd, $"{AbiMines}: plants {spawn?.ComponentBasedDataIdentifier}");
            // the Unity caps in order, then the converter's own transit condition (TransitConditionId, 00EB3430)
            var sc = a.ExecutionConditions;
            int n = sc?.Length ?? 0;
            Check(n == MineCapGuards + 1 && IsTransitCondition(sc[n - 1]),
                $"{AbiMines}: sim conditions {SimConditionsShape(a)}, expected {MineCapGuards + 1} = {MineCapGuards} + transit");
            for (int i = 0; i < MineCapGuards; i++)
            {
                var c = sc[i]?.TryCast<SimCond.HasComponentBasedDataConditionSimulationData>();
                Check(c != null && c.ComponentIdentifier == MineCbd && c.Amount == MineCap + i && c.Inverse && !c.ValidateTargetInstead
                      && c.UniqueId == StableId("mines/cap/" + i),
                    $"{AbiMines}: sim cap condition {i} ({c?.ComponentIdentifier} {c?.Amount} inverse {c?.Inverse} target {c?.ValidateTargetInstead} id {c?.UniqueId})");
            }
            Check(a._cooldown == MineCooldown && a.MaxCharges == MineCharges && a.ChargeRefillCooldown == MineRefill && a.AutoAbilityInfoIdentifier == "cyrus_bomb_plant",
                $"{AbiMines}: cooldown {a._cooldown}, charges {a.MaxCharges}, refill {a.ChargeRefillCooldown}, AI {a.AutoAbilityInfoIdentifier}");
            // the vanilla planter is unchanged: as before the mines (its one sim condition is the converter's transit condition)
            var v = AbilitySim<MultiStepAbilitySimulationData>("abi_spm_phoboscptuniq_bomb_plant");
            var vspawn = v?.Steps != null && v.Steps.Count > 0 && v.Steps[0].Actions?.Count > 0 ? v.Steps[0].Actions[0]?.TryCast<SimAct.SpawnComponentBasedEntityActionConfigSimulationData>() : null;
            string vsim = PlanterSimPrint();
            Check(v != null && vspawn?.ComponentBasedDataIdentifier == "com_haywire_mine_cbd" && vsim == m.VanillaSim && vsim == PlanterSimWant,
                $"abi_spm_phoboscptuniq_bomb_plant changed: {vsim} (before the mines: {m.VanillaSim}; expected {PlanterSimWant})");
            UpgradeSimulationData u = null;
            Check(AbstractSimulationData<UpgradeSimulationData>.TryGetEntry(UpgMines, out u) && u != null, UpgMines + " has no simulation data");
            string assigned = null;
            for (int i = 0; u.UpgradeEffects != null && i < u.UpgradeEffects.Length; i++)
                assigned ??= u.UpgradeEffects[i]?.TryCast<SimAct.AssignAbilityActionConfigSimulationData>()?.AbilityIdentifier;
            Check(u.Faction == F.ImperialGuard && u.SlotTag == (MinesFree ? "starterskill2" : "ability") && assigned == AbiMines,
                $"{UpgMines}: faction {u.Faction}, tag {u.SlotTag}, ability {assigned}");
        }

        /// <summary>The non-fatal part of SelfTest after Register(enginseer).</summary>
        private static void SelfTestMines(List<string> problems)
        {
            try { CheckMinesSim(_mines); }
            catch (Exception e) { problems.Add(e.Message); }
            var slots = Find<UpgradeSlotsData>(Get<UnitData>(Enginseer).UnitySystemData)?.SimulationData?.UpgradeSlots;
            var text = new List<string>();
            bool repair = false, mines = false;
            for (int i = 0; slots != null && i < slots.Length; i++)
            {
                var s = slots[i];
                var opts = new List<string>();
                for (int k = 0; s?.AvailableUpgradeOptions != null && k < s.AvailableUpgradeOptions.Count; k++) opts.Add(s.AvailableUpgradeOptions[k]?.UpgradeDataIdentifier);
                text.Add($"{s?.SlotTag}: {s?.PreInstalledUpgradeIdentifier} [{string.Join(", ", opts)}]");
                if (s?.SlotTag == "starterskill" && s.PreInstalledUpgradeIdentifier == RepairUpgrade) repair = true;
                if (s?.SlotTag == (MinesFree ? "starterskill2" : "ability") && opts.Count == 1 && opts[0] == UpgMines) mines = true;
            }
            if (!repair || !mines) problems.Add($"{Enginseer} slots: {string.Join("; ", text)}");
            if (!Upgrades.Contains(RepairUpgrade) || !Upgrades.Contains(UpgMines)) problems.Add(UpgMines + " or the Repair missing from the Guard's upgrade list");
        }

        private static MinesContent _mines;   // for the self-test
    }
}
