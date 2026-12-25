using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Resources;
using KingArt.Data;
using F = KingArt.BattleLib.Config.Faction;
using Object = UnityEngine.Object;
using SimAct = KingArt.BattleLib.Data.Actions;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.3: infantry and Commander wargear (build 7087, research notes m23, final recipe section 4).
    /// Cadians and Shock Troops become skirmish clones whose two equipment slots offer clones of the four special weapons
    /// at the Guard's prices; the vanilla squads and weapon upgrades stay as they are (the c00m01 prologue uses them).
    /// The flamer and the meltagun upgrades swap in model clones, so that a second one in a squad counts (OwnCarriers).
    /// Commander Cassius gets one equipment slot: Artillery Strike (an ability clone) or Plasma Supercharge. Prepared,
    /// validated and registered in its own isolation: a failure leaves the vanilla squads and no Commander wargear.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string CadiansSource = "unit_imp_guardsman_lasgun_default";
        internal const string ShockSource = "unit_imp_guardsman_shocktroop-lasgun";
        internal const string CadiansSkm = "unit_imp_guardsman_lasgun_skm";
        internal const string ShockSkm = "unit_imp_guardsman_shocktroop_skm";
        /// <summary>[P] M4: ten men with the Cadians' lasguns; vanilla asks 150 for half a squad of theirs (100). At 80 they still were a third
        /// weaker than Cadians for the same money (plan duels). They keep a weapon slot for every five men.</summary>
        internal const float ShockPrice = 60f;
        internal const string ArtilleryAbility = "abi_imp_commander_artillery_skm";
        internal const string UpgCmdArtillery = "upg_imp_commander_artillery_skm";
        internal const string UpgCmdPlasma = "upg_imp_commander_plasma_skm";

        /// <summary>The squads the Guard builds and starts with: the M2.3 clones, or the vanilla squads if the wargear did
        /// not load.</summary>
        internal static string Cadians { get; private set; } = CadiansSource;
        internal static string ShockTroops { get; private set; } = ShockSource;

        /// <summary>Special weapons for both squads: requisition, power, seconds [P] (DESIGN 3.2).</summary>
        internal static readonly (string Weapon, float Req, float Pow, float Seconds)[] GuardsmanWeapons =
        {
            // M4 [P]: about the prologue's prices again (20, 30, 30, 40), and no power. One gun among twenty lasguns is worth a fifth to a third of a
            // squad (100); at 35 to 65 two more squads always beat three armed ones (plan m3's duels)
            ("flamer", 20f, 0f, 12f), ("grenadelauncher", 30f, 0f, 12f), ("meltagun", 30f, 0f, 12f), ("plasmagun", 25f, 0f, 12f),
        };
        /// <summary>Vanilla requisition of the weapon upgrades (all 5 s, no power), checked to stay as it is.</summary>
        private static readonly Dictionary<string, float> VanillaWeaponReq =
            new Dictionary<string, float> { ["flamer"] = 20f, ["grenadelauncher"] = 30f, ["meltagun"] = 30f, ["plasmagun"] = 40f };
        /// <summary>The plain lasgun trooper (ModelData key); the only model a special weapon may replace.</summary>
        internal const string Trooper = "imp_guardsman_lasgun";
        internal static string WeaponSource(string w) => "upg_imp_guardsman_" + w;

        private static List<string> ListOf(Il2CppSystem.Collections.Generic.List<string> l)
        {
            var r = new List<string>();
            for (int i = 0; l != null && i < l.Count; i++) r.Add(l[i]);
            return r;
        }
        internal static string WeaponUpgrade(string w) => "upg_imp_guardsman_" + w + "_skm";

        /// <summary>The special weapons whose vanilla model makes the squad share one weapon among its carriers, although its damage does
        /// not grow with them (OwnMounts): a second flamer or meltagun added nothing and cost a lasgun. Our upgrades swap in a clone of
        /// that model with a weapon for each man; health, weapon stats, puppet and colours stay the source's. The plasma gun's and the
        /// grenade launcher's mounts are each man's own already. For flamers this goes beyond the game, which shares every flame weapon
        /// that several men carry: here each one is paid for, and two burn a man for 280 a minute, below the 350 of the other factions'
        /// single flame weapons [P]. Fallback switch: an empty list gives the vanilla models.</summary>
        internal static readonly string[] OwnCarriers = { "flamer", "meltagun" };
        /// <summary>The OwnCarriers whose model clone registered; the others run on the vanilla model.</summary>
        private static readonly List<string> _carrierClones = new List<string>();
        /// <summary>The model of the man with this special weapon: the vanilla one, and the one our upgrade swaps in.</summary>
        internal static string CarrierSource(string w) => "imp_guardsman_" + w;
        internal static string Carrier(string w) => CarrierSource(w) + (_carrierClones.Contains(w) ? "_skm" : "");
        /// <summary>The KasrkinWeapons whose Kasrkin carrier registered (PrepareKasrkinCarrier); with the others the man becomes a Cadian.</summary>
        private static readonly List<string> _kasrkinCarriers = new List<string>();
        internal static string KasrkinCarrierId(string w) => "imp_kasrkin_" + w + "_skm";
        /// <summary>The model of the Kasrkin with this special weapon.</summary>
        internal static string KasrkinCarrier(string w) => _kasrkinCarriers.Contains(w) ? KasrkinCarrierId(w) : Carrier(w);

        /// <summary>Fallback switch: false gives the Commander no equipment slot (the squad wargear stays).</summary>
        internal static bool CommanderWargear = true;
        internal static bool WargearReady { get; private set; }
        internal static bool CommanderWargearReady { get; private set; }

        private sealed class WargearContent
        {
            internal readonly Dictionary<string, UpgradeData> Weapons = new Dictionary<string, UpgradeData>();  // vanilla id -> clone
            internal readonly Dictionary<string, ModelData> Carriers = new Dictionary<string, ModelData>();     // weapon -> model clone (OwnCarriers)
            internal readonly Dictionary<string, ModelData> KasrkinCarriers = new Dictionary<string, ModelData>();  // weapon -> the Kasrkin with it
            internal ModelData Kasrkin;              // the Kasrkin trooper, once the upgrades take him (ArmKasrkin)
            internal UnitData Cadians, Shock;
            internal AbstractAbilityData Artillery;
            internal UpgradeData CmdArtillery, CmdPlasma;
            internal UpgradeSlotData CommanderSlot;  // added to the Commander last
        }

        // ---- build ------------------------------------------------------------------------------------------

        private static WargearContent PrepareWargear(UnitData commander)
        {
            var w = new WargearContent();
            var trooper = Get<ModelData>(Trooper);
            foreach (var (weapon, r, p, seconds) in GuardsmanWeapons)
            {
                var u = GuardUpgrade(WeaponSource(weapon), WeaponUpgrade(weapon));  // faction 5, the vanilla text stems
                var sim = u.SimulationData;
                var swap = FirstEffect<ReplaceModelInUnitActionConfigData>(u);
                Check(sim.SlotTag == "equipment" && swap != null && swap.ReplaceableModelDatas?.Count == 0
                      && u.InterchangeableWithUpgrades?.Count == 3, WeaponSource(weapon) + " changed shape");
                // vanilla lists no replaceable model, and the game then swaps the sergeant first (m23 run 1: Cadians and
                // Shock Troops lost theirs); a lasgun trooper only, like the SPM auxgrenade's own list. A new list: the
                // copy must not write into anything the vanilla upgrade still holds.
                swap.ReplaceableModelDatas = new Il2CppSystem.Collections.Generic.List<ModelData>();
                swap.ReplaceableModelDatas.Add(trooper);  // a class list: generic Add is safe
                if (Array.IndexOf(OwnCarriers, weapon) >= 0) TryModels(weapon + " wargear", () => PrepareCarrier(w, weapon, swap), "M2.3");
                sim._upgradeCost = Costs((ResourceType.Requisition, r), (ResourceType.Power, p));  // both entries, as vanilla
                sim._upgradeTime = seconds;
                sim._cachedCombinedUpgradeCosts = null;  // non-serialized cache read by the skirmish overrides [I harmless]
                // Removable stays false, as vanilla: the simulation's Replace path never reads it (034BDAF0)
                w.Weapons[WeaponSource(weapon)] = u;
            }
            // swaps stay inside the clone set (the sim list is rebuilt from these at Register, 0117E630)
            foreach (var u in w.Weapons.Values)
            {
                var l = u.InterchangeableWithUpgrades;
                for (int i = 0; i < l.Count; i++) l[i] = w.Weapons[l[i]._identifier];  // a class list: set_Item is safe
            }
            w.Cadians = Squad(CadiansSource, CadiansSkm, w.Weapons, ownName: false);
            w.Cadians.SimulationData.RatingForSkirmish = CadianRating;
            w.Shock = Squad(ShockSource, ShockSkm, w.Weapons, ownName: true);
            w.Shock.SimulationData.RatingForSkirmish = ShockRating;
            if (CommanderWargear) PrepareCommanderWargear(w);
            ValidateWargear(w, commander);
            if (w.CommanderSlot != null) HeroSlots(commander).Add(w.CommanderSlot);  // a class list; DropWargear takes it out again
            return w;
        }

        /// <summary>The model clone of an OwnCarriers weapon and, last, our upgrade's swap to it: a failure leaves the vanilla model in the
        /// swap. A refit of the slot looks for the id that the old upgrade swapped in (OnInterchangeInternal 03312810), so an own id is
        /// found again.</summary>
        private static void PrepareCarrier(WargearContent w, string weapon, ReplaceModelInUnitActionConfigData swap)
        {
            string src = CarrierSource(weapon);
            CheckOwn(WeaponUpgrade(weapon), (swap, FirstEffect<ReplaceModelInUnitActionConfigData>(Get<UpgradeData>(WeaponSource(weapon))), "model swap"));
            Check(swap.ModelData?._identifier == src, $"{WeaponSource(weapon)} swaps in {swap.ModelData?._identifier}, expected {src}");
            var model = ModelClone(src, src + "_skm", Get<ModelData>(src).SimulationData._maxHealth, new Dictionary<string, WeaponSharedData>());
            OwnMounts(model, src, "wpn_imp_guardsman_" + weapon);
            Check(model.ArmyPainterArchetypeConfig != null && model.ArmyPainterArchetypeConfig.Pointer == Get<ModelData>(src).ArmyPainterArchetypeConfig?.Pointer,
                model.Identifier + ": not the source's painter archetype");
            swap.ModelData = model;   // the simulation takes its id at Register (01166990)
            w.Carriers[weapon] = model;
        }

        /// <summary>A skirmish copy of a squad whose equipment options are the weapon clones; no spawnlord tags, so the
        /// c00m01 prologue (faction 5, Set_StarterUnits) keeps spawning the vanilla squads.</summary>
        private static UnitData Squad(string src, string id, Dictionary<string, UpgradeData> map, bool ownName)
        {
            var u = Copy<UnitData>(src, id);
            u.SpawnlordTags.Clear();
            var ui = Find<UIEntityData>(u.UnitySystemData);
            ShowTextOf(ui, Find<UIEntityData>(Get<UnitData>(src).UnitySystemData), src);
            if (ownName && ui != null)
            {
                // vanilla Shock Troops show the Cadian name; own name (IgText), the Cadian description and role stay
                ui.LocaKeyNameOverride = id;
                ui.LocaKeyProfileOverride = id + "_name";
                ui._cachedLocaKeyName = null;
                ui._cachedLocaKeyProfileName = null;
            }
            int n = RetargetSlots(u.UnitySystemData, map);
            Check(n == 8, $"{id}: {n} wargear references retargeted, expected 8 (2 slots x 4 options)");
            return u;
        }

        private static void PrepareCommanderWargear(WargearContent w)
        {
            w.Artillery = Copy<AbstractAbilityData>("abi_tls_imp_commander_artillery_strike", ArtilleryAbility);  // MultiStepAbilityData
            w.Artillery.Icon = "UpgradeIconsAtlas$$Icon_upg_imp_ordnance_bombast";  // the source has none
            w.Artillery.ToolTipLocaKeyNameOverride = "";         // -> "tooltip_" + id + "_title"/"_content" (00EB32D0/00EB3340)
            w.Artillery.ToolTipLocaKeyDescriptionOverride = "";
            w.CmdArtillery = HeroUpgrade("upg_imp_commander_artillery_ability", UpgCmdArtillery, 150f, 30f, 15f);  // [P]
            (FirstEffect<AssignAbilityActionConfigData>(w.CmdArtillery) ?? throw new InvalidOperationException("artillery: no AssignAbility")).Ability = w.Artillery;
            w.CmdArtillery.Icon = "UpgradeIconsAtlas$$Icon_upg_imp_ordnance_bombast";
            w.CmdArtillery.IsImageIcon = true;  // [P cosmetic] as the plasma option of the same slot; flip if its frame looks wrong
            w.CmdPlasma = HeroUpgrade("upg_imp_commander_plasma_supercharge", UpgCmdPlasma, 75f, 15f, 10f);  // [P]; keeps its icon
            w.CommanderSlot = EquipmentSlot(w.CmdArtillery, w.CmdPlasma);
        }

        /// <summary>A purchasable copy of a hero ability upgrade (its vanilla use is a pre-install).</summary>
        private static UpgradeData HeroUpgrade(string src, string id, float r, float p, float seconds)
        {
            var u = Copy<UpgradeData>(src, id);
            var sim = u.SimulationData;
            Check(sim.Faction == F.ImperialGuard && (u.UpgradeEffects?._list?.Count ?? 0) == 1 && FirstEffect<AssignAbilityActionConfigData>(u) != null,
                src + " changed shape");
            sim.SlotTag = "equipment";  // a purchasable upgrade's tag must equal its slot's (034BA600); vanilla "ability"/"ability1"
            sim._upgradeCost = Costs((ResourceType.Requisition, r), (ResourceType.Power, p));
            sim._upgradeTime = seconds;
            sim.Removable = true;       // the vanilla hero equipment pattern; UI only
            sim._cachedCombinedUpgradeCosts = null;
            u.LocaKeyNameOverride = id; // IgText keys id + "_name"/"_description" (0117E400/0117E510)
            u.LocaKeyDescriptionOverride = id;
            return u;
        }

        /// <summary>One choose-one slot: the first equipment slot of an unregistered Cadian copy (Single, 4 options, no
        /// conditions), cut to the given options.</summary>
        private static UpgradeSlotData EquipmentSlot(params UpgradeData[] options)
        {
            var donor = Object.Instantiate(Get<UnitData>(CadiansSource).Cast<Object>()).Cast<UnitData>();
            var slots = HeroSlots(donor);
            UpgradeSlotData slot = null;
            for (int i = 0; i < slots.Count && slot == null; i++) if (slots[i]?.SlotTag == "equipment") slot = slots[i];
            Check(slot != null && slot.SlotType == UpgradeSlotType.Single, "Cadians: no Single equipment slot");
            var opts = slot.AvailableUpgradeOptions._list;
            Check(opts.Count >= options.Length, "Cadians: too few equipment options");
            while (opts.Count > options.Length) opts.RemoveAt(opts.Count - 1);
            for (int i = 0; i < options.Length; i++)
            {
                Check(opts[i].SimulationData != null && (opts[i].UpgradeConditions?._list?.Count ?? 0) == 0, "Cadians: option shape");
                opts[i].Upgrade = options[i];  // -> sim.UpgradeDataIdentifier (01178420)
            }
            slot.PreInstalledUpgradeData = null;
            slot.IgnoreUpgradeActions = false;
            return slot;
        }

        /// <summary>The slot list of a unit's (only) UpgradeSlotsData.</summary>
        private static Il2CppSystem.Collections.Generic.List<UpgradeSlotData> HeroSlots(UnitData u) =>
            Find<UpgradeSlotsData>(u.UnitySystemData)?.UpgradeSlots?._list ?? throw new InvalidOperationException(u.Identifier + " has no upgrade slots");

        private static float CostOf(Il2CppStructArray<ResourceCost> costs, ResourceType type)
        {
            float sum = 0f;
            for (int i = 0; costs != null && i < costs.Length; i++) if (costs[i].TypeOfResource == type) sum += costs[i].Amount;
            return sum;
        }

        /// <summary>The upgrades the equipment slots of a unit offer, in order (Unity side).</summary>
        private static List<UpgradeData> EquipmentOptions(UnitData u)
        {
            var r = new List<UpgradeData>();
            var slots = HeroSlots(u);
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i]?.SlotTag != "equipment") continue;
                var opts = slots[i].AvailableUpgradeOptions?._list;
                for (int k = 0; opts != null && k < opts.Count; k++) r.Add(opts[k]?.Upgrade);
            }
            return r;
        }

        // ---- validation (throws: no wargear) ------------------------------------------------------------------

        private static void ValidateWargear(WargearContent w, UnitData commander)
        {
            var clones = new HashSet<IntPtr>();
            foreach (var u in w.Weapons.Values) clones.Add(u.Pointer);
            foreach (var (weapon, r, p, seconds) in GuardsmanWeapons)
            {
                string id = WeaponUpgrade(weapon);
                var u = w.Weapons[WeaponSource(weapon)];
                var sim = u.SimulationData;
                Check(u.Identifier == id && sim.Faction == F.ImperialGuard && sim.SlotTag == "equipment" && sim._upgradeTime == seconds
                      && CostOf(sim._upgradeCost, ResourceType.Requisition) == r && CostOf(sim._upgradeCost, ResourceType.Power) == p && !sim.Removable,
                    $"{id}: faction {sim.Faction}, tag {sim.SlotTag}, {sim._upgradeTime} s, cost or Removable");
                var l = u.InterchangeableWithUpgrades;
                bool own = l != null && l.Count == 3;
                for (int i = 0; own && i < l.Count; i++) own = l[i] != null && clones.Contains(l[i].Pointer) && l[i].Pointer != u.Pointer;
                Check(own, id + ": its interchangeables are not the other three clones");
                int fx = u.UpgradeEffects?._list?.Count ?? 0;
                Check(fx == (weapon == "grenadelauncher" ? 2 : 1), $"{id}: {fx} effects");
                // the man it swaps in: our model clone, or the vanilla model (another weapon, or a clone that failed)
                var man = FirstEffect<ReplaceModelInUnitActionConfigData>(u)?.ModelData;
                Check(man != null && (w.Carriers.TryGetValue(weapon, out var carrier) ? man.Pointer == carrier.Pointer : man._identifier == CarrierSource(weapon)),
                    $"{id}: swaps in {man?._identifier}");

                // the vanilla upgrade is untouched
                var v = Get<UpgradeData>(WeaponSource(weapon));
                var vs = v.SimulationData;
                Check(vs._upgradeTime == 5f && CostOf(vs._upgradeCost, ResourceType.Requisition) == VanillaWeaponReq[weapon]
                      && CostOf(vs._upgradeCost, ResourceType.Power) == 0f, WeaponSource(weapon) + ": the vanilla time or cost changed");
                var vl = v.InterchangeableWithUpgrades;
                bool vanilla = vl != null && vl.Count == 3;
                for (int i = 0; vanilla && i < vl.Count; i++) vanilla = vl[i] != null && !(vl[i]._identifier ?? "").EndsWith("_skm");
                Check(vanilla, WeaponSource(weapon) + ": a vanilla interchangeable now points at a clone");
                Check(FirstEffect<ReplaceModelInUnitActionConfigData>(v)?.ModelData?._identifier == CarrierSource(weapon), WeaponSource(weapon) + ": the vanilla upgrade swaps in another model");
            }
            foreach (var src in new[] { CadiansSource, ShockSource })
                foreach (var o in EquipmentOptions(Get<UnitData>(src)))
                    Check(o != null && !(o._identifier ?? "").EndsWith("_skm"), src + ": a vanilla equipment option now points at a clone");

            foreach (var (squad, moreModels) in new[] { (w.Cadians, true), (w.Shock, false) })
            {
                Check(squad.SpawnlordTags.Count == 0, squad.Identifier + " keeps spawnlord tags");
                var opts = EquipmentOptions(squad);
                bool ok = opts.Count == 8;
                foreach (var o in opts) ok &= o != null && clones.Contains(o.Pointer);
                Check(ok, $"{squad.Identifier}: {opts.Count} equipment options, not all weapon clones");
                if (!moreModels) continue;
                var slots = HeroSlots(squad);
                bool m1 = false, m2 = false;
                for (int i = 0; i < slots.Count; i++)
                {
                    string pre = slots[i]?.PreInstalledUpgradeData?._identifier;
                    if (slots[i]?.SlotTag == "moremodels" && pre == "upg_imp_placeholder_moremodels1") m1 = true;
                    if (slots[i]?.SlotTag == "moremodels2" && pre == "upg_imp_placeholder_moremodels2") m2 = true;
                }
                Check(m1 && m2, squad.Identifier + " lost its extra-model slots");
            }

            if (w.CommanderSlot != null)
            {
                var s = w.CommanderSlot;
                var o = s.AvailableUpgradeOptions?._list;
                Check(s.SlotType == UpgradeSlotType.Single && s.SlotTag == "equipment" && s.PreInstalledUpgradeData == null && o != null && o.Count == 2
                      && o[0]?.Upgrade?.Pointer == w.CmdArtillery.Pointer && o[1]?.Upgrade?.Pointer == w.CmdPlasma.Pointer,
                    "Commander equipment slot shape");
                Check(w.Artillery.Icon == "UpgradeIconsAtlas$$Icon_upg_imp_ordnance_bombast" && w.Artillery.ToolTipLocaKeyNameOverride == ""
                      && w.Artillery.ToolTipLocaKeyDescriptionOverride == "", ArtilleryAbility + ": icon or tooltip keys");
                var cs = HeroSlots(commander);
                for (int i = 0; i < cs.Count; i++) Check(cs[i]?.SlotTag != "equipment", Commander + " already has an equipment slot");
                Check(string.IsNullOrEmpty(Get<AbstractAbilityData>("abi_tls_imp_commander_artillery_strike").Icon),
                    "abi_tls_imp_commander_artillery_strike: the vanilla icon changed");
                Check(Get<UpgradeData>("upg_imp_commander_artillery_ability").SimulationData.SlotTag == "ability"
                      && Get<UpgradeData>("upg_imp_commander_plasma_supercharge").SimulationData.SlotTag == "ability1",
                    "a vanilla hero ability upgrade lost its slot tag");
            }
        }

        // ---- register, drop, publish ------------------------------------------------------------------------

        /// <summary>Registers the wargear, leaves first, and checks the simulation side; false (logged) on any failure.
        /// Whatever got registered then stays unused: no build option, whitelist or slot points at it.</summary>
        private static bool RegisterWargear(WargearContent w)
        {
            try
            {
                if (w.Artillery != null) Register(w.Artillery);
                foreach (var weapon in OwnCarriers) RegisterCarrier(w, weapon);   // before the upgrades that name them
                foreach (var weapon in KasrkinWeapons) RegisterKasrkinCarrier(w, weapon);
                foreach (var u in w.Weapons.Values) Register(u);
                if (w.CmdArtillery != null) { Register(w.CmdArtillery); Register(w.CmdPlasma); }
                Register(w.Cadians);
                Register(w.Shock);
                CheckWargearSim(w);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Imperial Guard wargear (M2.3) could not be registered; the Guard keeps the vanilla squads and no Commander wargear: " + e);
                return false;
            }
        }

        /// <summary>Registers a carrier clone. When that fails, its (unregistered) upgrade goes back to the vanilla model: a second such
        /// weapon in a squad then adds no damage, but the wargear stays in.</summary>
        private static void RegisterCarrier(WargearContent w, string weapon)
        {
            if (!w.Carriers.TryGetValue(weapon, out var model)) return;   // not prepared: logged by TryModels
            try
            {
                RegisterCarrierModel(model, weapon);
                _carrierClones.Add(weapon);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Imperial Guard {weapon} wargear (M2.3): model clone failed; using the vanilla model: " + e);
                w.Carriers.Remove(weapon);
                FirstEffect<ReplaceModelInUnitActionConfigData>(w.Weapons[WeaponSource(weapon)]).ModelData = Get<ModelData>(CarrierSource(weapon));
            }
        }

        private static void RegisterCarrierModel(ModelData model, string weapon)
        {
            Register(model);
            ModelSimulationData s = null;   // the swap resolves the id in battle and throws without an entry
            Check(AbstractSimulationData<ModelSimulationData>.TryGetEntry(model.Identifier, out s) && s != null && s._maxHealth == model.SimulationData._maxHealth,
                $"{model.Identifier}: sim max health {s?._maxHealth}, expected {model.SimulationData._maxHealth}");
            // by name: CheckOwnMountsSim passes over a mount that stayed shared
            string share = MountShare(model.Identifier, "wpn_imp_guardsman_" + weapon);
            Check(share == "own", $"{model.Identifier}: wpn_imp_guardsman_{weapon} is '{share}' in the simulation, expected 'own' (one for each man)");
        }

        /// <summary>Registers the Kasrkin with this weapon. When that fails, the (unregistered) upgrade loses his swap and the Kasrkin
        /// trooper goes to the Cadians' one.</summary>
        private static void RegisterKasrkinCarrier(WargearContent w, string weapon)
        {
            if (!w.KasrkinCarriers.TryGetValue(weapon, out var model)) return;   // no Kasrkin, or logged by ArmKasrkin
            try
            {
                RegisterCarrierModel(model, weapon);
                _kasrkinCarriers.Add(weapon);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Kasrkin with a {weapon} (M2.3): model clone failed; he becomes a Cadian: " + e);
                w.KasrkinCarriers.Remove(weapon);
                var u = w.Weapons[WeaponSource(weapon)];
                u.UpgradeEffects._list.RemoveAt(u.UpgradeEffects._list.Count - 1);   // the swap ArmKasrkin put last
                FirstEffect<ReplaceModelInUnitActionConfigData>(u).ReplaceableModelDatas.Add(w.Kasrkin);
            }
        }

        private static void CheckWargearSim(WargearContent w)
        {
            var ids = new List<string>();
            foreach (var x in GuardsmanWeapons) ids.Add(WeaponUpgrade(x.Weapon));
            foreach (var (weapon, r, p, seconds) in GuardsmanWeapons)
            {
                string id = WeaponUpgrade(weapon);
                UpgradeSimulationData s = null;
                Check(AbstractSimulationData<UpgradeSimulationData>.TryGetEntry(id, out s) && s != null, id + " has no simulation data");
                Check(s.Faction == F.ImperialGuard && s.SlotTag == "equipment" && s._upgradeTime == seconds
                      && CostOf(s._upgradeCost, ResourceType.Requisition) == r && CostOf(s._upgradeCost, ResourceType.Power) == p,
                    $"{id}: faction {s.Faction}, tag {s.SlotTag}, {s._upgradeTime} s");
                var others = new List<string>(ids);
                others.Remove(id);
                var inter = new List<string>();
                for (int i = 0; s.InterchangeableUpgradeIdentifiers != null && i < s.InterchangeableUpgradeIdentifiers.Length; i++)
                    inter.Add(s.InterchangeableUpgradeIdentifiers[i]);
                inter.Sort(StringComparer.Ordinal);
                others.Sort(StringComparer.Ordinal);
                Check(string.Join(",", inter) == string.Join(",", others), $"{id}: interchangeable with [{string.Join(", ", inter)}]");
                // the model swap (the grenade launcher's second effect is its ability)
                SimAct.ReplaceModelInUnitActionConfigSimulationData swap = null;
                for (int i = 0; s.UpgradeEffects != null && i < s.UpgradeEffects.Length && swap == null; i++)
                    swap = s.UpgradeEffects[i]?.TryCast<SimAct.ReplaceModelInUnitActionConfigSimulationData>();
                string model = swap?.ReplacementModelIdentifier;
                Check(model == Carrier(weapon), $"{id}: replacement model {model}, expected {Carrier(weapon)}");
                var affected = swap.AffectedModelIdentifiers;  // read by the upgrade action state (033127B0 +0x28)
                // M2.4 (ArmKasrkin) may append the Kasrkin trooper or a swap of his own; every shape passes, whatever M2.4 does, so
                // the wargear can never drop because of it (the self-test checks the exact state)
                bool ok = affected != null && affected.Count >= 1 && affected[0] == Trooper
                          && (affected.Count == 1 || (affected.Count == 2 && affected[1] == MdlKasrkin));
                Check(ok, $"{id}: replaces [{(affected == null ? "" : string.Join(",", ListOf(affected)))}], expected [{Trooper}] or [{Trooper}, {MdlKasrkin}] (the sergeant must stay)");
            }
            foreach (var (squad, tags) in new[] { (w.Cadians, "equipment,equipment,moremodels,moremodels2"), (w.Shock, "equipment,equipment") })
            {
                var slots = Find<UpgradeSlotsData>(squad.UnitySystemData)?.SimulationData?.UpgradeSlots;  // an array
                Check(slots != null, squad.Identifier + " has no simulation upgrade slots");
                var found = new List<string>();
                for (int i = 0; i < slots.Length; i++)
                {
                    found.Add(slots[i]?.SlotTag);
                    if (slots[i]?.SlotTag != "equipment") continue;
                    var opts = new List<string>();
                    var l = slots[i].AvailableUpgradeOptions;  // a List
                    for (int k = 0; l != null && k < l.Count; k++) opts.Add(l[k]?.UpgradeDataIdentifier);
                    opts.Sort(StringComparer.Ordinal);
                    var want = new List<string>(ids);
                    want.Sort(StringComparer.Ordinal);
                    Check(string.Join(",", opts) == string.Join(",", want), $"{squad.Identifier}: equipment slot {i} offers [{string.Join(", ", opts)}]");
                }
                found.Sort(StringComparer.Ordinal);
                Check(string.Join(",", found) == tags, $"{squad.Identifier}: slots [{string.Join(", ", found)}]");
            }
            if (w.CmdArtillery == null) return;
            foreach (var (id, r, p, ability) in new[] { (UpgCmdArtillery, 150f, 30f, ArtilleryAbility), (UpgCmdPlasma, 75f, 15f, "abi_imp_commander_plasma_overcharge") })
            {
                UpgradeSimulationData s = null;
                Check(AbstractSimulationData<UpgradeSimulationData>.TryGetEntry(id, out s) && s != null, id + " has no simulation data");
                string assigned = null;
                for (int i = 0; s.UpgradeEffects != null && i < s.UpgradeEffects.Length && assigned == null; i++)
                    assigned = s.UpgradeEffects[i]?.TryCast<SimAct.AssignAbilityActionConfigSimulationData>()?.AbilityIdentifier;
                Check(s.Faction == F.ImperialGuard && s.SlotTag == "equipment" && CostOf(s._upgradeCost, ResourceType.Requisition) == r
                      && CostOf(s._upgradeCost, ResourceType.Power) == p && assigned == ability,
                    $"{id}: faction {s.Faction}, tag {s.SlotTag}, ability {assigned}");
            }
        }

        /// <summary>After a failed RegisterWargear: points the barracks and HQ options back at the vanilla squads and takes
        /// the equipment slot out of the Commander, all still unregistered. Throws if the result is not clean.</summary>
        private static void DropWargear(WargearContent w, StructureData barracks, StructureData hq, UnitData commander)
        {
            if (w.CommanderSlot != null)
            {
                var slots = HeroSlots(commander);
                for (int i = slots.Count - 1; i >= 0; i--) if (slots[i] != null && slots[i].Pointer == w.CommanderSlot.Pointer) slots.RemoveAt(i);
            }
            var cadians = Get<UnitData>(CadiansSource);
            var shock = Get<UnitData>(ShockSource);
            int n = RetargetOptions(barracks, w.Cadians, cadians) + RetargetOptions(barracks, w.Shock, shock) + RetargetOptions(hq, w.Cadians, cadians);
            Check(n == 3, $"wargear drop retargeted {n} squad options, expected 3");
            foreach (var s in new[] { barracks, hq })
                foreach (var item in Items(s.UnitySystemData))
                {
                    var o = item?.TryCast<UnitBuildOptionData>();
                    Check(o?.Unit == null || (o.Unit.Pointer != w.Cadians.Pointer && o.Unit.Pointer != w.Shock.Pointer), s.Identifier + " still builds a squad clone");
                }
            foreach (var slot in HeroSlots(commander)) Check(slot?.SlotTag != "equipment", Commander + " keeps the equipment slot");
        }

        private static int RetargetOptions(StructureData s, UnitData from, UnitData to)
        {
            int n = 0;
            foreach (var item in Items(s.UnitySystemData))
            {
                var o = item?.TryCast<UnitBuildOptionData>();
                if (o?.Unit != null && o.Unit.Pointer == from.Pointer) { o.Unit = to; n++; }
            }
            return n;
        }

        /// <summary>Makes the registered wargear the Guard's: the active squad ids, the production and upgrade whitelists.</summary>
        private static void PublishWargear(WargearContent w)
        {
            Cadians = CadiansSkm;
            ShockTroops = ShockSkm;
            Buildable[Buildable.IndexOf(CadiansSource)] = CadiansSkm;
            Buildable[Buildable.IndexOf(ShockSource)] = ShockSkm;
            foreach (var x in GuardsmanWeapons) Upgrades.Add(WeaponUpgrade(x.Weapon));
            if (w.CmdArtillery != null) Upgrades.AddRange(new[] { UpgCmdArtillery, UpgCmdPlasma });
            CommanderWargearReady = w.CmdArtillery != null;
            WargearReady = true;
        }

        // ---- self-test after registration ---------------------------------------------------------------------

        /// <summary>The heroes' simulation slots after registration (non-fatal).</summary>
        private static void SelfTestWargear(List<string> problems)
        {
            foreach (var hero in Heroes)
            {
                var slots = Find<UpgradeSlotsData>(Get<UnitData>(hero).UnitySystemData)?.SimulationData?.UpgradeSlots;
                var text = new List<string>();
                bool equipment = false;
                for (int i = 0; slots != null && i < slots.Length; i++)
                {
                    var s = slots[i];
                    var opts = new List<string>();
                    for (int k = 0; s?.AvailableUpgradeOptions != null && k < s.AvailableUpgradeOptions.Count; k++) opts.Add(s.AvailableUpgradeOptions[k]?.UpgradeDataIdentifier);
                    text.Add($"{s?.SlotTag}: {s?.PreInstalledUpgradeIdentifier}" + (opts.Count > 0 ? $" [{string.Join(", ", opts)}]" : ""));
                    if (s?.SlotTag == "equipment" && string.Join(",", opts) == $"{UpgCmdArtillery},{UpgCmdPlasma}") equipment = true;
                }
                string layout = string.Join("; ", text);
                string expected = hero == Commander
                    ? "ability: upg_imp_commander_areabuff_ability"
                    : "ability: upg_imp_commander_areabuff_ability; ability: upg_imp_commander_plasma_supercharge";
                if (hero == Commander && CommanderWargearReady)
                {
                    if (!equipment) problems.Add($"{hero}: no equipment slot with {UpgCmdArtillery}, {UpgCmdPlasma} ({layout})");
                    if (!layout.StartsWith(expected + ";")) problems.Add($"{hero} slots: {layout}");
                }
                else if (layout != expected) problems.Add($"{hero} slots: {layout}");
                if (layout.Contains("upg_imp_commander_orkbonus_ability")) problems.Add(hero + " keeps the Ork War Veteran slot");
            }
        }
    }
}
