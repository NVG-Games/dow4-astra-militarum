using System;
using System.Collections.Generic;
using System.Text;
using Il2CppInterop.Runtime;
using KingArt.BattleLib.Abilities;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Resources;
using KingArt.Data;
using Rotorz.Games.Reflection;
using F = KingArt.BattleLib.Config.Faction;
using Object = UnityEngine.Object;
using SimAct = KingArt.BattleLib.Data.Actions;
using SimCond = KingArt.BattleLib.Data.Conditions;
using Tag = KingArt.BattleLib.Public.Tag;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.4 parts A and B: three new squads at the Infantry Command (build 7087, research notes m24, final recipe
    /// sections 3-4). Special Weapons Squad (T1, three meltaguns, no slots), Kasrkin (T2, hellguns, the M2.3 plasma gun and
    /// meltagun in two equipment slots) and Command Squad (T2, sergeants, a plasma gunner and a medic). Each squad has its own
    /// model clones (own HP, some weapons retargeted to stat clones); a model clone that fails, while it is prepared
    /// (TryModels) or at Register, leaves the squad on the vanilla models. Each squad is prepared, validated, registered and
    /// published in its own isolation (Inject): a failure leaves the other squads and M2.1-M2.3 as they are.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string SpecialWeapons = "unit_imp_specialweapons_skm";
        internal const string WpnSwsMelta = "wpn_imp_sws_meltagun_skm";
        internal const string MdlSwsMelta = "imp_sws_meltagun_skm";
        internal const string Kasrkin = "unit_imp_kasrkin_skm";
        internal const string WpnHellgun = "wpn_imp_kasrkin_hellgun_skm", WpnHellgunMoving = "wpn_imp_kasrkin_hellgun_moving_skm";
        internal const string MdlKasrkin = "imp_kasrkin_hellgun_skm", MdlKasrkinSgt = "imp_kasrkinsgt_hellgun_skm";
        internal const string CommandSquad = "unit_imp_commandsquad_skm";
        internal const string MdlCmdSgt = "imp_guardsmansgt_lasgun_cmd_skm", MdlCmdPlasma = "imp_guardsman_plasmagun_cmd_skm";
        internal const string AbiMedic = "abi_imp_commandsquad_medic_skm";
        internal const string MeltaSquadSource = "unit_imp_guardsman_meltagun-mild";
        internal const string SergeantModel = "imp_guardsmansgt_lasgun", MeltaModel = "imp_guardsman_meltagun", PlasmaModel = "imp_guardsman_plasmagun";
        // (Trooper = "imp_guardsman_lasgun" is in IgWargear.cs)

        /// <summary>Fallback switch: false gives the three squads the vanilla models (no HP or weapon change).</summary>
        internal static bool SquadModelClones = true;
        /// <summary>Fallback switch: false gives the Kasrkin no equipment slots and leaves the M2.3 weapon copies untouched.</summary>
        internal static bool KasrkinWargear = true;
        /// <summary>The M2.3 weapon copies the Kasrkin may take (ROSTER: plasma and melta); add flamer, grenadelauncher for all
        /// four. Literals: safe static-init order.</summary>
        internal static readonly string[] KasrkinWeapons = { "meltagun", "plasmagun" };
        /// <summary>Fallback switch: false gives the Command Squad no medic link (it keeps the out-of-combat heal).</summary>
        internal static bool CommandSquadMedic = true;
        internal static bool SwsReady { get; private set; }
        internal static bool KasrkinReady { get; private set; }
        internal static bool CommandSquadReady { get; private set; }
        /// <summary>The squad runs on its model clones (false: the vanilla models).</summary>
        internal static bool SwsCloned { get; private set; }
        internal static bool KasrkinCloned { get; private set; }
        internal static bool CommandSquadCloned { get; private set; }
        /// <summary>The registered Kasrkin offer equipment slots.</summary>
        internal static bool KasrkinSlots { get; private set; }
        /// <summary>The M2.3 melta and plasma copies take a Kasrkin trooper too (ArmKasrkin).</summary>
        internal static bool KasrkinArmed { get; private set; }
        /// <summary>The published squads (for the self-test).</summary>
        private static readonly List<SquadContent> _squads = new List<SquadContent>();

        /// <summary>One M2.4 squad, built before anything is registered.</summary>
        private sealed class SquadContent
        {
            internal string Id, Part;                                       // unit id; name for log lines
            internal readonly List<WeaponSharedData> Weapons = new List<WeaponSharedData>();
            internal readonly List<ModelData> Models = new List<ModelData>();
            internal readonly Dictionary<string, int> ModelHp = new Dictionary<string, int>();
            internal readonly List<(ModelAmount Entry, ModelData Vanilla)> Fallback = new List<(ModelAmount, ModelData)>();
            internal AbstractAbilityData Medic;                             // Command Squad only (null with CommandSquadMedic off)
            internal UnitData Unit;
            internal UnitBuildOptionData Option;
            internal int Armour, Rating;                                    // as set, checked on the sim side
            internal int FallbackArmour = -1;                               // Kasrkin on vanilla models: armour 4
            internal bool Cloned;
            internal bool NoSlots;                                          // Kasrkin without equipment slots
            internal Action<SquadContent> SimCheck;                         // part-specific post-Register check (throws)
            // M2.6: the Sharpshooters' weapons live on their model clone (no vanilla-model fallback); extra abilities and their
            // pre-installed upgrades register after the medic, before the unit
            internal bool NoModelFallback;
            internal readonly List<AbstractAbilityData> Extra = new List<AbstractAbilityData>();
            internal readonly List<UpgradeData> ExtraUpgrades = new List<UpgradeData>();

            internal void AddModel(ModelData m, int hp)
            {
                Models.Add(m);
                ModelHp[m.Identifier] = hp;
            }
        }

        // ---- shared helpers ---------------------------------------------------------------------------------

        /// <summary>A weapon stats clone: own damage and AP; visual weapon, SFX, bursts, EnablingState and extensions are the
        /// source's (01188C90 copies VisualWeapon._identifier; Damage and ArmorPenetration are raw copies to the sim).</summary>
        private static WeaponSharedData WeaponClone(string src, string id, float damage, int ap)
        {
            var w = Copy<WeaponSharedData>(src, id);
            w.Damage = damage;                 // per minute when the source has DamagePerMinute (lasgun, melee), per shot otherwise (melta)
            w.ArmorPenetration = ap;
            Check(((int)w.Extensions & 0x40) == 0, id + ": would register an aoe_ AreaEffectData");   // 0118A588
            return w;
        }

        /// <summary>A ModelData clone with its own HP and some weapons retargeted. Puppet, archetype (colours), shouts, SFX,
        /// portrait and clips stay the source's: colours key on the archetype id (00EDC9D0), clips are cached by GUID (03788EA0).
        /// </summary>
        private static ModelData ModelClone(string src, string id, int hp, Dictionary<string, WeaponSharedData> swap)
        {
            var m = Copy<ModelData>(src, id);
            m.SimulationData._maxHealth = hp;   // ModelData.ModifySimulationData 0116F4A0 never stores to it
            int n = 0;
            foreach (var item in Items(m.UnitySystemData))
            {
                var wd = item?.TryCast<WeaponData>();
                if (wd?.WeaponSharedData == null || !swap.TryGetValue(wd.WeaponSharedData._identifier ?? "", out var to)) continue;
                wd.WeaponSharedData = to;   // a WeaponData listed twice would show up as n != swap.Count
                n++;
            }
            Check(n == swap.Count, $"{id}: {n} weapons retargeted, expected {swap.Count}");
            return m;
        }

        /// <summary>
        /// A weapon model for each man who carries one of these weapons, instead of one for the squad. Most Guardsman mounts are
        /// shared (CanBeSharedWithOtherMembers: RegisterWeapon 0325FED0 links every further carrier of the same model to the first
        /// one's weapon). That suits a weapon with damage per minute: its carriers multiply it (HandleDPSWeapon 0352B0D0). One with
        /// damage per shot hits once per weapon model (HandleSignatureWeapon 0352ADB0), and a flame weapon makes one cone per weapon
        /// model (AreaOfEffect.Attack 0351E830), whoever carries it [V 7153; m26 run 3: three marksmen, three hits]. Each weapon must
        /// sit on one mount of the model, a clone of src; it is written only after every mount has proved to be its own (D16).
        /// </summary>
        private static void OwnMounts(ModelData model, string src, params string[] weapons)
        {
            var mounts = MountsOf(model).FindAll(m => Array.IndexOf(weapons, m.WeaponSharedData?._identifier) >= 0);
            Check(mounts.Count == weapons.Length, $"{model.Identifier}: {mounts.Count} mounts of [{string.Join(", ", weapons)}], expected {weapons.Length}");
            foreach (var v in MountsOf(Get<ModelData>(src)))
                foreach (var m in mounts) CheckOwn(model.Identifier, (m, v, "weapon mount"), (m.SimulationData, v.SimulationData, "weapon mount simulation data"));
            foreach (var m in mounts) m.CanBeSharedWithOtherMembers = false;   // ReadFromSharedData (01189F10) copies it to the sim at Register
        }

        /// <summary>After Register: every mount that is not shared (OwnMounts) is not shared in the simulation either (throws).</summary>
        private static void CheckOwnMountsSim(ModelData model)
        {
            foreach (var m in MountsOf(model))
            {
                if (m.CanBeSharedWithOtherMembers) continue;
                var s = m.SimulationData;
                Check(s != null && !s.CanBeSharedWithOtherMembers && s.WeaponSharedIdentifier == m.WeaponSharedData?._identifier,
                    $"{model.Identifier}: sim mount {s?.WeaponSharedIdentifier}, shared by the squad {s?.CanBeSharedWithOtherMembers} (expected {m.WeaponSharedData?._identifier}, one per man)");
            }
        }

        /// <summary>The model swaps of an upgrade in the simulation, in order: "from, from -> to".</summary>
        private static string SwapsOf(UpgradeSimulationData u)
        {
            var swaps = new List<string>();
            for (int i = 0; u.UpgradeEffects != null && i < u.UpgradeEffects.Length; i++)
            {
                var swap = u.UpgradeEffects[i]?.TryCast<SimAct.ReplaceModelInUnitActionConfigSimulationData>();
                if (swap != null) swaps.Add($"{string.Join(",", ListOf(swap.AffectedModelIdentifiers))} -> {swap.ReplacementModelIdentifier}");
            }
            return string.Join("; ", swaps);
        }

        /// <summary>For the tests, from the simulation: "own" when each carrier of this model has his own weapon model, "shared" when
        /// the carriers in a squad share one, "-" without such a mount.</summary>
        internal static string MountShare(string model, string weapon)
        {
            var m = TryGet<ModelData>(model);
            if (m != null)
                foreach (var x in MountsOf(m))
                    if (x.SimulationData?.WeaponSharedIdentifier == weapon) return x.SimulationData.CanBeSharedWithOtherMembers ? "shared" : "own";
            return "-";
        }

        /// <summary>A part's model-clone step: a failure (a weapon layout ModelClone does not know, a missing donor) leaves the
        /// unit on the vanilla models, as a clone that fails at Register does. Each step builds its clones before it writes to
        /// the part or the unit, so there is nothing to undo.</summary>
        private static void TryModels(string part, Action clone, string milestone = "M2.4")
        {
            try { clone(); }
            catch (Exception e) { Plugin.Logger.LogError($"Imperial Guard {part} ({milestone}): model clones could not be prepared; using the vanilla models: " + e); }
        }

        /// <summary>The Forward Command's Cadian option (no conditions, no skirmish overrides, AlwaysHide 0) for one of our
        /// squads; with a Tactica Control gate for T2. Never copy the -max options: they carry AlwaysHide 1.</summary>
        private static UnitBuildOptionData InfantryOption(UnitData unit, float seconds, float r, float p, StructureData tactica)
        {
            var o = UnitOption("bdg_imp_production1_s1", CadiansSource);
            o.Unit = unit;
            o.HideIfConditionsFail = false;   // a locked card with its red line; the hotkeys stay put
            o.AlwaysHide = false;
            o.SimulationData._buildTime = seconds;
            o.SimulationData._buildCost = Costs((ResourceType.Requisition, r), (ResourceType.Power, p));
            if (tactica != null)
            {
                var gate = StructureGate(tactica, onlyWhenFailing: true);   // since 7153 the simulation refuses the request too (IgTiers)
                gate.Id = StableId(unit.Identifier + "/tactica");
                Conds(o.Conditions, unit.Identifier + " option").Add(gate);
            }
            return o;
        }

        /// <summary>Own name, description, profile and role keys (IgText), the given main icon; the cards stay the source's.</summary>
        private static void SquadText(UnitData u, string src, string mainIcon)
        {
            var ui = Find<UIEntityData>(u.UnitySystemData) ?? throw new InvalidOperationException(u.Identifier + " has no UIEntityData");
            ShowTextOf(ui, Find<UIEntityData>(Get<UnitData>(src).UnitySystemData), src);
            OwnText(ui, u.Identifier);                 // name / description stems, profile id_name
            ui.LocaKeyRoleOverride = u.Identifier;     // -> id_role (the getter appends "_role")
            ui._cachedLocaKeyRole = null;
            ui.MainIcon = mainIcon;
        }

        /// <summary>Abilities have one sim registry: AbstractSimulationData&lt;AbstractAbilitySimulationData&gt; (the Aid and Buff
        /// sims derive from it).</summary>
        private static T AbilitySim<T>(string id) where T : Il2CppSystem.Object
        {
            AbstractAbilitySimulationData a = null;
            return AbstractSimulationData<AbstractAbilitySimulationData>.TryGetEntry(id, out a) && a != null ? a.TryCast<T>() : null;
        }

        private static bool HasTag<TTag>(Il2CppSystem.Collections.Generic.List<TypeReference> tags)
        {
            var type = Il2CppType.Of<TTag>();
            for (int i = 0; tags != null && i < tags.Count; i++)
                if (tags[i]?.type != null && tags[i].type.Equals(type)) return true;
            return false;
        }

        private static string ModelsOf(UnitData u)
        {
            var r = new List<string>();
            var ms = u.Models;
            for (int i = 0; ms != null && i < ms.Count; i++) r.Add($"{ms[i]?.Model?.Identifier} {ms[i]?.Amount}");
            return string.Join(", ", r);
        }

        // ---- Special Weapons Squad (T1) ----------------------------------------------------------------------

        /// <summary>[P] M4: ten men. With six (270 health) the squad fell in 12 s to Deff Dreads for the same money, after two volleys (plan duels).</summary>
        internal const int SwsTroopers = 6;
        internal static readonly (float Req, float Pow) SwsPrice = (110f, 5f);

        private static SquadContent PrepareSws()
        {
            string vanilla = VanillaInfantryPrint();
            var p = new SquadContent { Id = SpecialWeapons, Part = "Special Weapons Squad" };
            var u = p.Unit = Copy<UnitData>(MeltaSquadSource, SpecialWeapons);
            u.SpawnlordTags.Clear();
            var ms = u.Models;
            Check(ms.Count == 3 && ms[0].Model?._identifier == Trooper && ms[0].Amount == 18 && ms[1].Model?._identifier == SergeantModel
                  && ms[1].Amount == 1 && ms[2].Model?._identifier == MeltaModel && ms[2].Amount == 1, MeltaSquadSource + " changed shape: " + ModelsOf(u));
            ms[0].Amount = SwsTroopers;   // and the sergeant and 3 meltas; ModelAmount is a class
            ms[2].Amount = 3;
            if (SquadModelClones) TryModels(p.Part, () =>
            {
                var melta = WeaponClone("wpn_imp_guardsman_meltagun", WpnSwsMelta, 80f, 10);   // [P] ROSTER "AP 5 -> ~10"; MaxRange 40 kept
                var model = ModelClone(MeltaModel, MdlSwsMelta, 45, new Dictionary<string, WeaponSharedData> { ["wpn_imp_guardsman_meltagun"] = melta });
                // three men, three hits: the recipe counted 3 x 80 per 3 s, but the vanilla melta's mount is shared and gave one (m24 runs).
                // 80 a man stays [P]: against armour 8 and 9 that is 0.9 and 1.0 x three Eradicators, on 450 health
                OwnMounts(model, MeltaModel, WpnSwsMelta);
                p.Weapons.Add(melta);
                p.AddModel(model, 45);
                p.Fallback.Add((ms[2], ms[2].Model));
                ms[2].Model = model;
                p.Cloned = true;
            });
            // the source pre-installs its melta with IgnoreUpgradeActions 0: at spawn the swap would run again and take the
            // sergeant (the last eligible entry, empty replaceable list, 034C4020); no slots at all
            RemoveAll(u.UnitySystemData, i => i?.TryCast<UpgradeSlotsData>() != null);
            AddTag(u.GameplayTags, TypeRef<Tag.Type_Infantry>());     // the source has none of these three
            AddTag(u.GameplayTags, TypeRef<Tag.Role_AntiVehicle>());
            AddTag(u.GameplayTags, TypeRef<Tag.Set_StarterUnits>());  // Flak Armour +1, not +2 (a gameplay tag, not a spawnlord tag)
            var s = u.SimulationData;
            s._armor = p.Armour = 1;        // [P] ROSTER 1.5; the source's value
            s._rangedCombatRange = 40f;     // [P] closes to melta range (the source's 50 leaves the meltas idle at 40-50)
            s.RatingForSkirmish = p.Rating = SwsRating;   // [P] AI rating (GetRatingForSkirmish 032C2680)
            SquadText(u, MeltaSquadSource, "IngameHUDAtlas$$Generic_Icon_ArmorPen");
            p.Option = InfantryOption(u, 15f, SwsPrice.Req, SwsPrice.Pow, tactica: null);   // [P] T1
            p.SimCheck = CheckSwsSim;
            ValidateSws(p);
            Check(VanillaInfantryPrint() == vanilla, "an SWS edit reached vanilla data");
            return p;
        }

        // ---- Kasrkin (T2) --------------------------------------------------------------------------------------

        /// <summary>[P] M4: with 100 health a man and 220 damage a minute, for 200 + 15, the Kasrkin still lost to Ork boyz for the same money and
        /// left them 84 % (plan duels); Sicarians left 47 %, Intercessors won with 54 %.</summary>
        internal const int KasrkinHp = 120, KasrkinArmour = 4, HellgunAp = 5;
        internal const float HellgunDamage = 270f;
        internal static readonly (float Req, float Pow) KasrkinPrice = (190f, 5f);

        /// <summary>The Kasrkin; w (the M2.3 wargear) may be null: then they come without equipment slots.</summary>
        private static SquadContent PrepareKasrkin(TierContent t, WargearContent w)
        {
            string vanilla = VanillaInfantryPrint();
            var p = new SquadContent { Id = Kasrkin, Part = "Kasrkin" };
            // the source, not ShockSkm: the M2.3 clone is not registered at Prepare time
            var u = p.Unit = Copy<UnitData>(ShockSource, Kasrkin);
            u.SpawnlordTags.Clear();
            var ms = u.Models;
            Check(ms.Count == 2 && ms[0].Model?._identifier == Trooper && ms[0].Amount == 9
                  && ms[1].Model?._identifier == SergeantModel && ms[1].Amount == 1, ShockSource + " changed shape: " + ModelsOf(u));
            if (SquadModelClones) TryModels(p.Part, () =>
            {
                var hg = WeaponClone("wpn_imp_guardsman_lasgun", WpnHellgun, HellgunDamage, HellgunAp);               // [P] vanilla 100 dpm, AP 1
                var hgm = WeaponClone("wpn_imp_guardsman_lasgun_moving", WpnHellgunMoving, HellgunDamage, HellgunAp); // keeps its x0.7 moving modifier
                var map = new Dictionary<string, WeaponSharedData> { ["wpn_imp_guardsman_lasgun"] = hg, ["wpn_imp_guardsman_lasgun_moving"] = hgm };
                var trooper = ModelClone(Trooper, MdlKasrkin, KasrkinHp, map);        // [P] melee kept: 2 of 3 WeaponData retargeted
                var sgt = ModelClone(SergeantModel, MdlKasrkinSgt, KasrkinHp, map);
                p.Weapons.AddRange(new[] { hg, hgm });
                p.AddModel(trooper, KasrkinHp);
                p.AddModel(sgt, KasrkinHp);
                p.Fallback.Add((ms[0], ms[0].Model));
                p.Fallback.Add((ms[1], ms[1].Model));
                ms[0].Model = trooper;   // sergeant last, as in the source: the swap walks from the last entry and skips it
                ms[1].Model = sgt;
                p.FallbackArmour = 4;    // on the vanilla 45 HP models: armour 4
                p.Cloned = true;
            });
            bool slots = KasrkinWargear && w != null;
            if (slots)
            {
                Check(RetargetSlots(u.UnitySystemData, w.Weapons) == 8, Kasrkin + ": expected 8 wargear references (2 slots x 4)");
                Check(KeepKasrkinOptions(u) == 2 * KasrkinWeapons.Length, Kasrkin + ": equipment options after the cut");
            }
            else
            {
                RemoveAll(u.UnitySystemData, i => i?.TryCast<UpgradeSlotsData>() != null);
                p.NoSlots = true;
                if (KasrkinWargear) Plugin.Logger.LogWarning("Kasrkin (M2.4): the M2.3 wargear is not in; Kasrkin without equipment slots");
            }
            var s = u.SimulationData;
            s._armor = p.Armour = KasrkinArmour;   // [P] the storm troopers' carapace; Flak +1 through the inherited gameplay tag Set_StarterUnits
            s.RatingForSkirmish = p.Rating = KasrkinRating;       // [P]
            SquadText(u, ShockSource, "IngameHUDAtlas$$Generic_Icon_HeavyRanged");
            p.Option = InfantryOption(u, 20f, KasrkinPrice.Req, KasrkinPrice.Pow, t.Tactica);   // [P] T2
            p.SimCheck = CheckKasrkinSim;
            ValidateKasrkin(p, t, w);
            Check(VanillaInfantryPrint() == vanilla, "a Kasrkin edit reached vanilla data");
            if (slots && p.Cloned) ArmKasrkin(w, p.Models[0]);   // last: the one write into the M2.3 objects
            return p;
        }

        /// <summary>Keeps only the KasrkinWeapons options in the equipment slots (class lists: RemoveAt is safe). The two
        /// Shock slots own separate option lists.</summary>
        private static int KeepKasrkinOptions(UnitData u)
        {
            var keep = new HashSet<string>(Array.ConvertAll(KasrkinWeapons, WeaponUpgrade));
            int left = 0;
            var slots = HeroSlots(u);
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i]?.SlotTag != "equipment") continue;
                var opts = slots[i].AvailableUpgradeOptions?._list;
                for (int k = (opts?.Count ?? 0) - 1; k >= 0; k--)
                    if (!keep.Contains(opts[k]?.Upgrade?.Identifier ?? "")) opts.RemoveAt(k);
                left += opts?.Count ?? 0;
            }
            return left;
        }

        /// <summary>After a failed RegisterWargear: the (unregistered) Kasrkin lose their slots and stay in.</summary>
        private static void StripKasrkinSlots(SquadContent p)
        {
            RemoveAll(p.Unit.UnitySystemData, i => i?.TryCast<UpgradeSlotsData>() != null);
            p.NoSlots = true;
            KasrkinArmed = false;   // the id stays in unused wargear copies (inert)
            Plugin.Logger.LogWarning("Kasrkin (M2.4): the M2.3 wargear did not register; Kasrkin without equipment slots");
        }

        /// <summary>
        /// Lets the KasrkinWeapons copies (still unregistered) take a Kasrkin trooper too. Each gets a second model swap, from a Kasrkin to
        /// a Kasrkin with that weapon. A squad has men for only one of the two swaps; the other one is skipped when the upgrade is carried
        /// out (StartExecution 01DA53A0 asks IsExecutable first), and the upgrade is on offer as long as either finds its man
        /// (AvailableIfAnyEffectCanExecute, set in the vanilla upgrades; UpgradeOptionModel.IsExecutable 03354F10). The game's own
        /// upg_spm_intercessor_auxgrenade has three such swaps. Without a model of his own the man goes to the Cadians' swap and turns
        /// into one of them. An id stays inert if the Kasrkin fail later. Checks all first, then writes.
        /// </summary>
        private static void ArmKasrkin(WargearContent w, ModelData trooper)
        {
            foreach (var weapon in KasrkinWeapons)
            {
                var u = w.Weapons[WeaponSource(weapon)];
                var v = Get<UpgradeData>(WeaponSource(weapon));
                var l = FirstEffect<ReplaceModelInUnitActionConfigData>(u)?.ReplaceableModelDatas;
                Check(l != null && l.Count == 1 && l[0]?._identifier == Trooper, u.Identifier + ": replaceable list is not [imp_guardsman_lasgun]");
                Check(u.UpgradeEffects._list.Count == 1, u.Identifier + ": more than the one model swap");
                CheckOwn(u.Identifier, (u.UpgradeEffects, v.UpgradeEffects, "effect wrapper"), (u.UpgradeEffects._list, v.UpgradeEffects?._list, "effect list"));
            }
            foreach (var weapon in KasrkinWeapons)
            {
                TryModels($"Kasrkin with a {weapon}", () => PrepareKasrkinCarrier(w, weapon, trooper));
                if (!w.KasrkinCarriers.ContainsKey(weapon))
                    FirstEffect<ReplaceModelInUnitActionConfigData>(w.Weapons[WeaponSource(weapon)]).ReplaceableModelDatas.Add(trooper);   // a class list made by M2.3: generic Add is safe
            }
            w.Kasrkin = trooper;
            KasrkinArmed = true;
        }

        /// <summary>The Kasrkin with this weapon (the Cadian carrier's gun and mounts, a Kasrkin's health) and, last, the swap to him.</summary>
        private static void PrepareKasrkinCarrier(WargearContent w, string weapon, ModelData trooper)
        {
            string src = CarrierSource(weapon), id = KasrkinCarrierId(weapon);
            var u = w.Weapons[WeaponSource(weapon)];
            Check(u.SimulationData.AvailableIfAnyEffectCanExecute, u.Identifier + ": on offer only when every effect finds its man");
            var model = ModelClone(src, id, trooper.SimulationData._maxHealth, new Dictionary<string, WeaponSharedData>());
            OwnMounts(model, src, "wpn_imp_guardsman_" + weapon);
            // the swap of an unregistered copy of the vanilla upgrade
            var swap = FirstEffect<ReplaceModelInUnitActionConfigData>(Object.Instantiate(Get<UpgradeData>(WeaponSource(weapon)).Cast<Object>()).Cast<UpgradeData>())
                ?? throw new InvalidOperationException(WeaponSource(weapon) + ": no model swap");
            foreach (var other in new[] { FirstEffect<ReplaceModelInUnitActionConfigData>(Get<UpgradeData>(WeaponSource(weapon))), FirstEffect<ReplaceModelInUnitActionConfigData>(u) })
                CheckOwn(id, (swap, other, "model swap"), (swap.SimulationData, other.SimulationData, "model swap simulation data"));
            swap.ReplaceableModelDatas = new Il2CppSystem.Collections.Generic.List<ModelData>();
            swap.ReplaceableModelDatas.Add(trooper);
            swap.ModelData = model;
            u.UpgradeEffects._list.Add(swap);   // a class list
            w.KasrkinCarriers[weapon] = model;
        }

        // ---- Command Squad (T2) --------------------------------------------------------------------------------

        private static SquadContent PrepareCommandSquad(TierContent t)
        {
            string vanilla = VanillaInfantryPrint();
            var p = new SquadContent { Id = CommandSquad, Part = "Command Squad" };
            var u = p.Unit = Copy<UnitData>(CadiansSource, CommandSquad);
            u.SpawnlordTags.Clear();   // the Cadians' spawnlord tags (Set_StarterUnits among them): never in a spawn pool
            var ms = u.Models;
            Check(ms.Count == 2 && ms[0].Model?._identifier == Trooper && ms[0].Amount == 19
                  && ms[1].Model?._identifier == SergeantModel && ms[1].Amount == 1, CadiansSource + " changed shape: " + ModelsOf(u));
            ModelData sgt = Get<ModelData>(SergeantModel), plasma = Get<ModelData>(PlasmaModel);
            ms[0].Model = sgt;    ms[0].Amount = 4;   // sergeants first: the selection portrait may follow the first entry [I]
            ms[1].Model = plasma; ms[1].Amount = 1;   // ROSTER 1.1 row 5: 4 sergeants + 1 plasma gunner
            if (SquadModelClones) TryModels(p.Part, () =>
            {
                var cs = ModelClone(SergeantModel, MdlCmdSgt, 60, new Dictionary<string, WeaponSharedData>());   // [P] ROSTER 1.5: 5 x 60
                var cp = ModelClone(PlasmaModel, MdlCmdPlasma, 60, new Dictionary<string, WeaponSharedData>());
                p.AddModel(cs, 60);
                p.AddModel(cp, 60);
                p.Fallback.Add((ms[0], sgt));
                p.Fallback.Add((ms[1], plasma));
                ms[0].Model = cs;
                ms[1].Model = cp;
                p.Cloned = true;
            });
            RemoveAll(u.UnitySystemData, i => i?.TryCast<UpgradeSlotsData>() != null);   // no wargear, no extra-model placeholders
            AddTag(u.GameplayTags, TypeRef<Tag.Set_StarterUnits>());                     // Flak +1; the Cadians have it only as a spawnlord tag

            if (CommandSquadMedic)
            {
                // the medic: in-combat self-regeneration (no vanilla skirmish ability heals other units)
                p.Medic = Copy<AbstractAbilityData>("abi_ork_general_regenerate_hp", AbiMedic);
                var aid = p.Medic.Cast<AidAbilityData>();
                Check(aid.SimulationData.AidBehaviour == AidBehaviour.RestoreHealth && aid.SimulationData.AidAmount == 20f
                      && !aid.LimitAidToModelsHealth, "abi_ork_general_regenerate_hp changed shape");
                aid.SimulationData.AidAmount = 4f;   // [P] per AidPeriod (1 s); 00EB72F0 never writes this sim field
                // living members only, as the vanilla heal: the Unity flag is copied to the sim at Register (00EB72F0); false
                // heals up to GetMaxHealth (dead members included), true up to GetMaxHealthWithCurrentMembers (00915B70)
                aid.LimitAidToModelsHealth = true;
                // Execution stays Hidden, as the source's; AidPeriod 1, no pause conditions, CostPercent 0
                aid.ShoutIdentifiers?.Clear();       // the Ork "reinforce" shout
                aid.Icon = "UpgradeIconsAtlas$$Icon_abi_spm_infiltrat_heal";
                aid.ToolTipLocaKeyNameOverride = "";  // -> tooltip_<id>_title/_content
                aid.ToolTipLocaKeyDescriptionOverride = "";
                var donor = Object.Instantiate(Get<UnitData>("unit_ork_bombsquig_standard_default").Cast<Object>()).Cast<UnitData>();
                var link = Find<AbilityLinkData>(donor.UnitySystemData, l => l.Ability?._identifier == "abi_com_general_unit_heal")
                           ?? throw new InvalidOperationException("unit_ork_bombsquig_standard_default: no heal AbilityLinkData");
                link.Ability = p.Medic;              // the link's sim ability is taken at the unit's Register (00EC3730): medic first
                link.Id = StableId(CommandSquad + "/medic");
                u.UnitySystemData.Add(link);         // a class list: generic Add is safe
            }

            var s = u.SimulationData;
            s._armor = p.Armour = 2;              // [P] ROSTER 1.5
            s.RatingForSkirmish = p.Rating = CommandRating;   // [P]
            SquadText(u, CadiansSource, "IngameHUDAtlas$$Generic_Icon_Tactical");
            p.Option = InfantryOption(u, 18f, 160f, 15f, t.Tactica);   // [P] ROSTER 1.5; T2
            p.SimCheck = CheckCommandSquadSim;
            ValidateCommandSquad(p, t);
            Check(VanillaInfantryPrint() == vanilla, "a Command Squad edit reached vanilla data");
            return p;
        }

        // ---- validation (throws: the part is left out; nothing registered yet) ---------------------------------

        private static void ValidateSquadCommon(SquadContent p, string models, float seconds, float r, float pw)
        {
            var u = p.Unit;
            Check(u.SpawnlordTags.Count == 0, p.Id + " keeps spawnlord tags");
            Check(ModelsOf(u) == models, $"{p.Id}: models [{ModelsOf(u)}], expected [{models}]");
            Check(HasTag<Tag.Attach_ImpCommander>(u.GameplayTags) && HasTag<Tag.Set_StarterUnits>(u.GameplayTags),
                p.Id + ": Attach_ImpCommander or Set_StarterUnits missing");
            var s = u.SimulationData;
            Check(s._armor == p.Armour && s.RatingForSkirmish == p.Rating, $"{p.Id}: armour {s._armor}, rating {s.RatingForSkirmish}");
            var ui = Find<UIEntityData>(u.UnitySystemData);
            Check(ui != null && ui.LocaKeyNameOverride == p.Id && ui.LocaKeyDescriptionOverride == p.Id && ui.LocaKeyRoleOverride == p.Id
                  && ui.LocaKeyProfileOverride == p.Id + "_name" && !string.IsNullOrEmpty(ui.MainIcon), p.Id + ": text keys or main icon");
            var o = p.Option;
            var os = o.SimulationData;
            Check(o.Unit != null && o.Unit.Pointer == u.Pointer && !o.HideIfConditionsFail && !o.AlwaysHide && os._buildTime == seconds
                  && CostOf(os._buildCost, ResourceType.Requisition) == r && CostOf(os._buildCost, ResourceType.Power) == pw,
                $"{p.Id} option: unit, hide flags, {os._buildTime} s or cost");
            foreach (var m in p.Models)
            {
                Check(m.SimulationData._maxHealth == p.ModelHp[m.Identifier], $"{m.Identifier}: max health {m.SimulationData._maxHealth}");
                var src = SourceModel(m.Identifier);
                Check(m.ArmyPainterArchetypeConfig != null && m.ArmyPainterArchetypeConfig.Pointer == Get<ModelData>(src).ArmyPainterArchetypeConfig?.Pointer,
                    m.Identifier + ": not the source's painter archetype");
            }
            foreach (var w in p.Weapons) Check(((int)w.Extensions & 0x40) == 0, w.Identifier + ": AoE extension");
        }

        private static string SourceModel(string clone) =>
            clone == MdlSwsMelta ? MeltaModel : clone == MdlKasrkin ? Trooper : clone == MdlKasrkinSgt || clone == MdlCmdSgt ? SergeantModel
            : clone == MdlCmdPlasma ? PlasmaModel : clone == MdlSharpshooter ? Trooper : throw new InvalidOperationException("no source model for " + clone);

        /// <summary>The shared ids of a model's WeaponData, in order.</summary>
        private static List<string> ModelWeapons(ModelData m)
        {
            var r = new List<string>();
            foreach (var item in Items(m.UnitySystemData))
            {
                var wd = item?.TryCast<WeaponData>();
                if (wd != null) r.Add(wd.WeaponSharedData?._identifier ?? "-");
            }
            return r;
        }

        private static void ValidateSws(SquadContent p)
        {
            var u = p.Unit;
            ValidateSquadCommon(p, $"{Trooper} {SwsTroopers}, {SergeantModel} 1, {(p.Cloned ? MdlSwsMelta : MeltaModel)} 3", 15f, SwsPrice.Req, SwsPrice.Pow);
            if (p.Cloned)
            {
                var w = p.Weapons[0];
                Check(w.Damage == 80f && w.ArmorPenetration == 10 && w.MaxRange == 40f, $"{WpnSwsMelta}: {w.Damage}, AP {w.ArmorPenetration}, range {w.MaxRange}");
                var weapons = ModelWeapons(p.Models[0]);
                var vanilla = ModelWeapons(Get<ModelData>(MeltaModel));
                Check(weapons.Count == vanilla.Count && weapons.Contains(WpnSwsMelta) && !weapons.Contains("wpn_imp_guardsman_meltagun")
                      && weapons.FindAll(x => x != WpnSwsMelta).Count == vanilla.FindAll(x => x != "wpn_imp_guardsman_meltagun").Count,
                    $"{MdlSwsMelta}: weapons [{string.Join(", ", weapons)}]");
                Check(MountsOf(p.Models[0], w).TrueForAll(m => !m.CanBeSharedWithOtherMembers), $"{MdlSwsMelta}: the melta mount is shared by the squad");
            }
            Check(Find<UpgradeSlotsData>(u.UnitySystemData) == null, SpecialWeapons + " keeps upgrade slots");
            Check(HasTag<Tag.Type_Infantry>(u.GameplayTags) && HasTag<Tag.Role_AntiVehicle>(u.GameplayTags), SpecialWeapons + ": Type_Infantry or Role_AntiVehicle missing");
            Check(u.SimulationData._rangedCombatRange == 40f, SpecialWeapons + ": ranged combat range");
            CheckConditions(p.Option.Conditions, "SWS option");
        }

        private static void ValidateKasrkin(SquadContent p, TierContent t, WargearContent w)
        {
            var u = p.Unit;
            ValidateSquadCommon(p, p.Cloned ? $"{MdlKasrkin} 9, {MdlKasrkinSgt} 1" : $"{Trooper} 9, {SergeantModel} 1", 20f, KasrkinPrice.Req, KasrkinPrice.Pow);
            if (p.Cloned)
            {
                foreach (var x in p.Weapons)
                    Check(x.Damage == HellgunDamage && x.ArmorPenetration == HellgunAp, $"{x.Identifier}: {x.Damage}, AP {x.ArmorPenetration}");
                foreach (var m in p.Models)
                {
                    var weapons = ModelWeapons(m);
                    Check(weapons.Count == 3 && weapons.Contains(WpnHellgun) && weapons.Contains(WpnHellgunMoving),
                        $"{m.Identifier}: weapons [{string.Join(", ", weapons)}] (expected the two hellguns and the melee weapon)");
                }
            }
            if (!p.NoSlots)
            {
                var clones = new HashSet<IntPtr>();
                foreach (var x in KasrkinWeapons) clones.Add(w.Weapons[WeaponSource(x)].Pointer);
                var slots = HeroSlots(u);
                int equipment = 0, options = 0;
                for (int i = 0; i < slots.Count; i++)
                {
                    var s = slots[i];
                    if (s?.SlotTag != "equipment") continue;
                    equipment++;
                    Check(s.SlotType == UpgradeSlotType.Single && s.PreInstalledUpgradeData == null, Kasrkin + ": equipment slot type or pre-install");
                    var opts = s.AvailableUpgradeOptions?._list;
                    var seen = new HashSet<IntPtr>();
                    for (int k = 0; opts != null && k < opts.Count; k++)
                    {
                        var up = opts[k]?.Upgrade;
                        Check(up != null && clones.Contains(up.Pointer), $"{Kasrkin}: slot {i} offers {up?.Identifier}");
                        seen.Add(up.Pointer);
                        options++;
                    }
                    Check(seen.SetEquals(clones), $"{Kasrkin}: slot {i} does not offer exactly [{string.Join(", ", KasrkinWeapons)}]");
                }
                Check(equipment == 2 && options == 2 * KasrkinWeapons.Length, $"{Kasrkin}: {equipment} equipment slots, {options} options");
            }
            else Check(Find<UpgradeSlotsData>(u.UnitySystemData) == null, Kasrkin + " keeps upgrade slots");
            CheckConditions(p.Option.Conditions, "Kasrkin option", IsStructureGate(t.Tactica));
        }

        private static void ValidateCommandSquad(SquadContent p, TierContent t)
        {
            var u = p.Unit;
            ValidateSquadCommon(p, p.Cloned ? $"{MdlCmdSgt} 4, {MdlCmdPlasma} 1" : $"{SergeantModel} 4, {PlasmaModel} 1", 18f, 160f, 15f);
            Check(Find<UpgradeSlotsData>(u.UnitySystemData) == null, CommandSquad + " keeps upgrade slots");
            var links = new List<AbilityLinkData>();
            foreach (var item in Items(u.UnitySystemData)) { var l = item?.TryCast<AbilityLinkData>(); if (l != null) links.Add(l); }
            if (p.Medic != null)
            {
                var aid = p.Medic.Cast<AidAbilityData>();
                Check(links.Count == 1 && links[0].Ability != null && links[0].Ability.Pointer == p.Medic.Pointer, $"{CommandSquad}: {links.Count} ability links, not the medic");
                Check(aid.SimulationData.AidAmount == 4f && aid.LimitAidToModelsHealth && (aid.ShoutIdentifiers?.Count ?? 0) == 0
                      && aid.SimulationData.Execution == AbilityExecution.Hidden, AbiMedic + ": amount, living-members limit, shout or execution");
            }
            else Check(links.Count == 0, $"{CommandSquad}: {links.Count} ability links without the medic");
            CheckConditions(p.Option.Conditions, "Command Squad option", IsStructureGate(t.Tactica));
        }

        /// <summary>
        /// A text print of the vanilla objects the squads copy from or read; compared before and after each squad part, so an
        /// edit that reached shared data (a graph Instantiate did not copy) leaves the part out. The squads share it, so a donor
        /// only one of them copies prints "-" when this build lacks it: that squad fails in its own Get or Copy, not all three.
        /// </summary>
        private static string VanillaInfantryPrint()
        {
            var sb = new StringBuilder();
            var shock = Get<UnitData>(ShockSource);
            sb.Append("shock:").Append(ModelsOf(shock)).Append('/').Append(shock.SimulationData._armor).Append('/');
            foreach (var o in EquipmentOptions(shock)) sb.Append(o?._identifier).Append(',');
            var shockSlots = HeroSlots(shock);
            for (int i = 0; i < shockSlots.Count; i++) sb.Append('|').Append(shockSlots[i]?.SlotTag).Append(shockSlots[i]?.AvailableUpgradeOptions?._list?.Count ?? -1);
            var melta = TryGet<UnitData>(MeltaSquadSource);
            int holders = 0;
            if (melta != null) foreach (var item in Items(melta.UnitySystemData)) if (item?.TryCast<UpgradeSlotsData>() != null) holders++;
            sb.Append("\nmelta:").Append(melta != null ? ModelsOf(melta) : "-").Append('/').Append(holders);
            var cadians = Get<UnitData>(CadiansSource);
            sb.Append("\ncadians:").Append(ModelsOf(cadians)).Append('/');
            foreach (var s in HeroSlots(cadians)) sb.Append(s?.SlotTag).Append(',');
            foreach (var id in new[] { Trooper, SergeantModel, MeltaModel, PlasmaModel, CarrierSource("flamer") })
            {
                var m = TryGet<ModelData>(id);
                if (m == null) { sb.Append('\n').Append(id).Append(":-"); continue; }
                sb.Append('\n').Append(id).Append(':').Append(m.SimulationData._maxHealth).Append('/');
                foreach (var x in MountsOf(m)) sb.Append(x.WeaponSharedData?._identifier).Append(x.CanBeSharedWithOtherMembers ? " shared," : " own,");
            }
            foreach (var id in new[] { "wpn_imp_guardsman_lasgun", "wpn_imp_guardsman_lasgun_moving", "wpn_imp_guardsman_meltagun" })
            {
                var w = TryGet<WeaponSharedData>(id);
                if (w == null) { sb.Append('\n').Append(id).Append(":-"); continue; }
                sb.Append('\n').Append(id).Append(':').Append(w.Damage).Append('/').Append(w.ArmorPenetration).Append('/').Append(w.MaxRange);
            }
            // the medic's donors: only the Command Squad's, and only with CommandSquadMedic on
            var regen = TryGet<AbstractAbilityData>("abi_ork_general_regenerate_hp")?.TryCast<AidAbilityData>();
            sb.Append("\nregen:").Append(regen?.SimulationData?.AidAmount).Append('/').Append(regen?.LimitAidToModelsHealth).Append('/')
              .Append(regen?.ShoutIdentifiers?.Count);
            sb.Append("\nsquig:");
            var squig = TryGet<UnitData>("unit_ork_bombsquig_standard_default");
            if (squig != null)
                foreach (var item in Items(squig.UnitySystemData))
                {
                    var l = item?.TryCast<AbilityLinkData>();
                    if (l != null) sb.Append(l.Ability?._identifier).Append(',');
                }
            return sb.ToString();
        }

        // ---- register, drop, publish (shared by the three squads) ----------------------------------------------

        /// <summary>Leaves first (weapons, models, medic), then the unit; on a model failure the (unregistered) unit falls back
        /// to the vanilla models. False (logged) on any other failure; Inject then drops the option.</summary>
        private static bool RegisterSquad(SquadContent p)
        {
            try
            {
                foreach (var w in p.Weapons) Register(w);   // battle code resolves weapon ids through op_Explicit [I]
                if (p.Models.Count > 0)
                {
                    try { foreach (var m in p.Models) { Register(m); CheckOwnMountsSim(m); } }
                    catch (Exception e)
                    {
                        if (p.NoModelFallback) throw;   // M2.6: the Sharpshooters' weapons are on the model clone
                        Plugin.Logger.LogError($"Imperial Guard {p.Part}: model clone failed; using the vanilla models: " + e);
                        foreach (var (entry, vanillaModel) in p.Fallback) entry.Model = vanillaModel;
                        if (p.FallbackArmour >= 0) p.Unit.SimulationData._armor = p.Armour = p.FallbackArmour;
                        p.Cloned = false;
                    }
                }
                if (p.Medic != null) Register(p.Medic);
                foreach (var a in p.Extra) Register(a);          // M2.6: weapons -> models -> medic -> abilities -> upgrades -> unit
                foreach (var x in p.ExtraUpgrades) Register(x);
                Register(p.Unit);   // UnitData.ModifySimulationData 0117D680 copies the model ids, no lookup
                CheckSquadSim(p);
                p.SimCheck?.Invoke(p);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Imperial Guard {p.Part} (M2.4) could not be registered; not offered: " + e);
                return false;
            }
        }

        private static void DropSquad(SquadContent p, StructureData barracks)
        {
            RemoveAll(barracks.UnitySystemData, i => i != null && i.Pointer == p.Option.Pointer);
            Check(Find<UnitBuildOptionData>(barracks.UnitySystemData, o => o.Unit != null && o.Unit.Pointer == p.Unit.Pointer) == null,
                $"{Barracks} still offers {p.Id}");
        }

        private static void PublishSquad(SquadContent p)
        {
            Buildable.Add(p.Id);   // production whitelist Visible at StartLocal (Skirmish.MakeVisible); the slot upgrades are listed by M2.3
            _squads.Add(p);
            if (p.Id == SpecialWeapons) { SwsCloned = p.Cloned; SwsReady = true; }
            else if (p.Id == Kasrkin) { KasrkinCloned = p.Cloned; KasrkinSlots = !p.NoSlots; KasrkinReady = true; }
            else if (p.Id == CommandSquad) { CommandSquadCloned = p.Cloned; CommandSquadReady = true; }
            else if (p.Id == Sharpshooters) SharpshootersReady = true;
            // M2.6: a pre-installed upgrade needs its whitelist entry (0335FCF0)
            foreach (var x in p.ExtraUpgrades) if (!Upgrades.Contains(x.Identifier)) Upgrades.Add(x.Identifier);
        }

        // ---- post-Register checks (throw: the part is dropped) -------------------------------------------------

        private static void CheckSquadSim(SquadContent p)
        {
            UnitSimulationData s = null;
            Check(AbstractSimulationData<UnitSimulationData>.TryGetEntry(p.Id, out s) && s != null, p.Id + " has no simulation data");
            Check(s.Faction == F.ImperialGuard && s._armor == p.Armour && s.RatingForSkirmish == p.Rating,
                $"{p.Id}: faction {s.Faction}, armour {s._armor}, rating {s.RatingForSkirmish} (expected {p.Armour}, {p.Rating})");
            var ms = p.Unit.Models;
            var sm = s.Models;   // ModelDataAmount is a class
            Check(sm != null && sm.Length == ms.Count, $"{p.Id}: {sm?.Length} sim model entries, expected {ms.Count}");
            for (int i = 0; i < ms.Count; i++)
                Check(sm[i] != null && sm[i].ModelDataIdentifier == ms[i].Model?.Identifier && sm[i].Amount == ms[i].Amount,
                    $"{p.Id}: sim model {i} {sm[i]?.ModelDataIdentifier} x {sm[i]?.Amount}, expected {ms[i].Model?.Identifier} x {ms[i].Amount}");
            if (p.Cloned)
                foreach (var m in p.Models)
                {
                    ModelSimulationData ms2 = null;
                    Check(AbstractSimulationData<ModelSimulationData>.TryGetEntry(m.Identifier, out ms2) && ms2 != null && ms2._maxHealth == p.ModelHp[m.Identifier],
                        $"{m.Identifier}: sim max health {ms2?._maxHealth}, expected {p.ModelHp[m.Identifier]}");
                }
            foreach (var w in p.Weapons)
            {
                WeaponSharedSimulationData ws = null;
                Check(AbstractSimulationData<WeaponSharedSimulationData>.TryGetEntry(w.Identifier, out ws) && ws != null
                      && ws._damage == w.Damage && ws._armorPenetration == w.ArmorPenetration,
                    $"{w.Identifier}: sim damage {ws?._damage}, AP {ws?._armorPenetration}, expected {w.Damage}, {w.ArmorPenetration}");
            }
        }

        private static void CheckSwsSim(SquadContent p)
        {
            UnitSimulationData s = null;
            Check(AbstractSimulationData<UnitSimulationData>.TryGetEntry(p.Id, out s) && s != null && s._rangedCombatRange == 40f,
                $"{p.Id}: sim ranged combat range {s?._rangedCombatRange}");
            Check(Find<UpgradeSlotsData>(p.Unit.UnitySystemData) == null, p.Id + " has upgrade slots");
        }

        private static void CheckKasrkinSim(SquadContent p)
        {
            var holder = Find<UpgradeSlotsData>(p.Unit.UnitySystemData);
            if (p.NoSlots)
            {
                // M2.6 (K18): without equipment slots only the Krak holder [ability: Krak] may be there
                if (KrakLinked) Check(SimSlots(p.Unit) == $"ability: {UpgKrak}" && (holder?.SimulationData?.UpgradeSlots?[0]?.AvailableUpgradeOptions?.Count ?? 0) == 0,
                    $"{p.Id} sim slots: {SimSlots(p.Unit)} (expected ability: {UpgKrak})");
                else Check(holder == null, p.Id + " has upgrade slots");
                return;
            }
            var slots = holder?.SimulationData?.UpgradeSlots;   // an array
            Check(slots != null, p.Id + " has no simulation upgrade slots");
            var want = new List<string>(Array.ConvertAll(KasrkinWeapons, WeaponUpgrade));
            want.Sort(StringComparer.Ordinal);
            var tags = new List<string>();
            for (int i = 0; i < slots.Length; i++)
            {
                tags.Add(slots[i]?.SlotTag);
                if (slots[i]?.SlotTag == "ability")
                {
                    // M2.6 (K18): the pre-installed Krak slot, no options
                    Check(KrakLinked && slots[i].PreInstalledUpgradeIdentifier == UpgKrak && (slots[i].AvailableUpgradeOptions?.Count ?? 0) == 0,
                        $"{p.Id}: sim slot {i} ability {slots[i].PreInstalledUpgradeIdentifier}");
                    continue;
                }
                var opts = new List<string>();
                var l = slots[i]?.AvailableUpgradeOptions;
                for (int k = 0; l != null && k < l.Count; k++) opts.Add(l[k]?.UpgradeDataIdentifier);
                opts.Sort(StringComparer.Ordinal);
                Check(string.Join(",", opts) == string.Join(",", want), $"{p.Id}: sim slot {i} offers [{string.Join(", ", opts)}]");
            }
            Check(string.Join(",", tags) == (KrakLinked ? "equipment,equipment,ability" : "equipment,equipment"), $"{p.Id}: sim slots [{string.Join(", ", tags)}]");
        }

        private static void CheckCommandSquadSim(SquadContent p)
        {
            if (p.Medic != null)
            {
                var m = AbilitySim<AidAbilitySimulationData>(AbiMedic);
                Check(m != null && m.AidAmount == 4f && m.AidBehaviour == AidBehaviour.RestoreHealth && m.LimitAidToModelsHealth
                      && m.Execution == AbilityExecution.Hidden,
                    $"{AbiMedic}: aid sim {(m == null ? "missing" : $"amount {m.AidAmount}, behaviour {m.AidBehaviour}, living only {m.LimitAidToModelsHealth}, {m.Execution}")}");
            }
            // the link's sim id is checked in battle with HasAbility (m24 R13)
        }

        // ---- self-test after registration (non-fatal) ----------------------------------------------------------

        private static void SelfTestInfantry(List<string> problems)
        {
            foreach (var p in _squads)
            {
                var o = p.Option.SimulationData;
                if (o?.UnitIdentifier != p.Id) { problems.Add($"{p.Id} option: unit {o?.UnitIdentifier}"); continue; }
                int n = o.Conditions?.Length ?? 0;
                if (p.Id == SpecialWeapons)
                {
                    if (n != 0) problems.Add($"{p.Id} option: {n} conditions, expected none");
                }
                else
                {
                    var hs = n == 1 ? o.Conditions[0]?.TryCast<SimCond.HasStructureConditionSimulationData>() : null;
                    if (hs == null || hs.StructureIdentifier != TacticaControl || hs.Amount != 1)
                        problems.Add($"{p.Id} option: {n} conditions, gate {hs?.StructureIdentifier} amount {hs?.Amount}");
                }
                if (!Buildable.Contains(p.Id)) problems.Add(p.Id + " missing from the production list");
            }
            // the barracks panel order: Cadians, Shock Troops, then the ready M2.4 squads (hotkeys F G H J K)
            var expected = new List<string> { Cadians, ShockTroops };
            foreach (var (id, ready) in new[] { (SpecialWeapons, SwsReady), (Kasrkin, KasrkinReady), (CommandSquad, CommandSquadReady), (Sharpshooters, SharpshootersReady) })
                if (ready) expected.Add(id);
            var listed = new List<string>();
            foreach (var item in Items(Get<StructureData>(Barracks).UnitySystemData))
            {
                var b = item?.TryCast<UnitBuildOptionData>();
                if (b != null) listed.Add(b.SimulationData?.UnitIdentifier);
            }
            if (string.Join(",", listed) != string.Join(",", expected)) problems.Add($"{Barracks} builds [{string.Join(", ", listed)}]");
            if (WargearReady)
                foreach (var (weapon, _, _, _) in GuardsmanWeapons)
                {
                    string id = WeaponUpgrade(weapon);
                    UpgradeSimulationData s = null;
                    if (!AbstractSimulationData<UpgradeSimulationData>.TryGetEntry(id, out s) || s == null) { problems.Add(id + " not registered"); continue; }
                    string got = SwapsOf(s), want = $"{Trooper} -> {Carrier(weapon)}";
                    if (KasrkinArmed && Array.IndexOf(KasrkinWeapons, weapon) >= 0)
                        want = _kasrkinCarriers.Contains(weapon) ? $"{want}; {MdlKasrkin} -> {KasrkinCarrier(weapon)}" : $"{Trooper},{MdlKasrkin} -> {Carrier(weapon)}";
                    if (got != want) problems.Add($"{id}: swaps [{got}], expected [{want}]");
                    if (!s.AvailableIfAnyEffectCanExecute) problems.Add(id + ": on offer only when every effect finds its man");
                }
        }
    }
}
