using System;
using System.Collections.Generic;
using System.Text;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Data.Overrides;
using KingArt.BattleLib.Stratagem;
using KingArt.Data;
using F = KingArt.BattleLib.Config.Faction;
using Object = UnityEngine.Object;
using SimAct = KingArt.BattleLib.Data.Actions;
using SimCond = KingArt.BattleLib.Data.Conditions;
using StratType = KingArt.BattleLib.Stratagem.StratagemType;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M2.3: Guard stratagems (build 7087, research notes m23, final recipe section 3). Seven clones of vanilla
    /// stratagems in the faction-5 collection strat_col_imp: five for every Guard slot (Artillery Barrage, Air Strike,
    /// Grav-chute Drop, Field Fortification, the Imperial Knight behind the T3 research) and one per hero (For the Emperor!
    /// for the Commander, Vox Intercept for the Veteran; M2.4: Iron Discipline for the Lord Commissar).
    /// The game gives a collection to every slot of its faction in every mode (InitializeStratagems 0346D900), and vanilla
    /// campaign missions, the c00m01 prologue and Last Stand have faction-5 slots. So the registered collection's member
    /// list stays empty, except from the Game.StartLocal prefix of a Guard skirmish (ArmStratagems) to the next start.
    /// Each member is prepared in its own try; the batch registers after everything else, in its own try.
    /// </summary>
    internal static partial class IgContent
    {
        internal const string StratCollection = "strat_col_imp";
        internal const string StratArtillery = "strat_imp_attack_artillery";
        internal const string StratAirStrike = "strat_imp_attack_airstrike";
        internal const string StratDrop = "strat_imp_reinforce_droptroops";
        internal const string StratFortification = "strat_imp_reinforce_fortification";
        internal const string StratForTheEmperor = "strat_imp_buff_fortheemperor";
        internal const string StratVox = "strat_imp_util_voxintercept";
        internal const string StratKnight = "strat_imp_knight_castellan";
        internal const string StratIronDiscipline = "strat_imp_buff_irondiscipline";
        internal const string ArtilleryAoe = "aed_imp_strat_artillery";
        internal const string Battery = "bdg_imp_ordnance_skm";
        internal const string KnightDrop = "bdg_imp_knightdrop_s1";
        internal const string Knight = "unit_imp_knightcastellan_skm";

        /// <summary>Registered members, in collection order (the HUD's button order).</summary>
        internal static readonly List<string> Stratagems = new List<string>();
        internal static bool StratagemsReady { get; private set; }
        /// <summary>Fallback switch: false gives 5 stratagems per slot (no Knight; the 6th button has no hotkey).</summary>
        internal static bool KnightStratagem = true;
        /// <summary>Fallback switch: false keeps the radbombard impact AoE (cyan look, no radiation).</summary>
        internal static bool ArtilleryBombastLook = true;
        /// <summary>[P] requisition per minute (vanilla Knight 75; Rogal Dorn 53).</summary>
        internal const float KnightUpkeep = 75f;

        /// <summary>The design values of each Guard stratagem [P]; Target and Input are the source's and only checked.
        /// No skirmish CP or cooldown override: every clone clears them.</summary>
        internal static readonly Dictionary<string, (StratType Type, StratagemTargetType Target, StratagemInputType Input, int Cp, float Cooldown)> StratTable =
            new Dictionary<string, (StratType, StratagemTargetType, StratagemInputType, int, float)>
            {
                [StratArtillery] = (StratType.Faction, StratagemTargetType.Free, StratagemInputType.Regular, 9, 360f),
                [StratAirStrike] = (StratType.Faction, StratagemTargetType.Free, StratagemInputType.Regular, 7, 120f),
                [StratDrop] = (StratType.Faction, StratagemTargetType.Free, StratagemInputType.Regular, 6, 240f),
                [StratFortification] = (StratType.Faction, StratagemTargetType.None, StratagemInputType.Construction, 6, 240f),
                [StratForTheEmperor] = (StratType.Hero, StratagemTargetType.None, StratagemInputType.Regular, 5, 240f),
                [StratVox] = (StratType.Hero, StratagemTargetType.None, StratagemInputType.Regular, 4, 240f),
                [StratKnight] = (StratType.Faction, StratagemTargetType.Free, StratagemInputType.Construction, 22, 300f),
                [StratIronDiscipline] = (StratType.Hero, StratagemTargetType.Free, StratagemInputType.Regular, 5, 240f),   // M2.4; cooldown = vanilla
            };
        /// <summary>The hero a hero stratagem belongs to ("" for a faction one); internal: the m23/m24 plans read it.</summary>
        internal static string StratHero(string id) =>
            id == StratForTheEmperor ? Commander : id == StratVox ? Veteran : id == StratIronDiscipline ? Commissar : "";
        private static string StratStructure(string id) => id == StratFortification ? Battery : id == StratKnight ? KnightDrop : "";

        private sealed class StratMember
        {
            internal string Id;
            internal StratagemData Data;
            internal ResearchData Gate;                                  // the Knight's research gate (CheckMember)
            internal readonly List<Action> Leaves = new List<Action>();  // registered before Data, in order
            internal Action Late;                                        // an edit that waits for another batch (the drop's unit)
            internal Func<StratagemSimulationData, string> Sim;          // post-Register check: null = fine, else the problem
        }

        private sealed class StratContent
        {
            internal readonly List<StratMember> Members = new List<StratMember>();
            internal StratagemCollectionData Collection;
        }

        private static StratagemCollectionData _stratCollection;            // Unity side, for the self-test
        private static StratagemCollectionSimulationData _guardCollection;  // the registered sim entry ArmStratagems fills/empties
        private static readonly (string Id, int Count)[] VanillaCollections =
            { ("strat_col_spm", 6), ("strat_col_ork", 6), ("strat_col_nec", 4), ("strat_col_adm", 5) };

        // ---- helpers ----------------------------------------------------------------------------------------

        /// <summary>A Guard stratagem: an unregistered copy with its own simulation data and step/action graph (proven by
        /// VanillaStratagemPrint), with the table's type, CP and cooldown, the given hero and icon, no skirmish override,
        /// no extra cost and no hero shout.</summary>
        private static StratagemData StratClone(string src, string id, UnitData hero, string icon)
        {
            var row = StratTable[id];
            var s = Copy<StratagemData>(src, id);
            var sim = s.SimulationData;
            sim.Type = row.Type;                 // Faction 0 / Hero 1 (RegisterStratagemToBattleSlot 0346D6FA)
            sim.CampaignHeroOverride = false;    // campaign only; the bombing run has it
            s.ConnectedHero = hero;              // -> sim.ConnectedHeroIdentifier at Register (011790A0)
            sim._commandPointsCost = row.Cp;     // raw fields; the getters (032C43D0/032C4460) add the skirmish override
            sim._cooldown = row.Cooldown;
            ClearOverride(sim._skirmishOverrides, "OVERRIDE_KEY_CommandPointsCost", isFloat: false);
            ClearOverride(sim._skirmishOverrides, "OVERRIDE_KEY_Cooldown", isFloat: true);
            sim.ResourceCosts?.Clear();          // a struct list: Clear only
            s.IsWIP = false;                     // the HUD skips WIP stratagems (00B46386)
            s.Icon = "UpgradeIconsAtlas$$" + icon;
            s.ShoutId = "";                      // no SPM/AdMech hero voice line [I: an empty shout is skipped]
            return s;
        }

        /// <summary>ClearCostOverride (IgBuildings) for an int or float key: the parsed value and the serialized entry.</summary>
        private static void ClearOverride(SkirmishOverrideCollection o, string key, bool isFloat)
        {
            if (o == null) return;
            if (isFloat) o.ClearFloatOverride(key);
            else o.ClearIntOverride(key);
            var e = o._serializedOverrideEntries;
            for (int i = 0; e != null && i < e.Length; i++)
                if (e[i] != null && e[i].Contains("|" + key + "|")) e[i] = "";
        }

        private static Il2CppSystem.Collections.Generic.List<StratagemStepData> StepsOf(StratagemData s, int expected)
        {
            var l = s.Steps?._list ?? throw new InvalidOperationException(s.Identifier + " has no step list");
            Check(expected < 0 || l.Count == expected, $"{s.Identifier}: {l.Count} steps, expected {expected}");
            return l;
        }

        private static Il2CppSystem.Collections.Generic.List<KingArt.Data.AbstractActionConfigData> ActionsOf(StratagemStepData step) =>
            step?.StepActions?._list ?? throw new InvalidOperationException("a stratagem step has no action list");

        private static T Only<T>(StratagemStepData step, string what) where T : Il2CppSystem.Object
        {
            var a = ActionsOf(step);
            Check(a.Count == 1 && a[0]?.TryCast<T>() != null, $"{what}: expected one {typeof(T).Name}");
            return a[0].Cast<T>();
        }

        // sim-side readers (post-Register checks)
        private static List<T> SimActionsOf<T>(StratagemSimulationData sim) where T : Il2CppSystem.Object
        {
            var r = new List<T>();
            var seqs = sim?.Sequences;
            for (int q = 0; seqs != null && q < seqs.Count; q++)
            {
                var steps = seqs[q]?.Steps;
                for (int i = 0; steps != null && i < steps.Count; i++)
                {
                    var acts = steps[i]?.Actions;
                    for (int k = 0; acts != null && k < acts.Length; k++)
                    {
                        var a = acts[k]?.TryCast<T>();
                        if (a != null) r.Add(a);
                    }
                }
            }
            return r;
        }

        internal static List<string> AoeIds(StratagemSimulationData sim) =>
            SimActionsOf<SimAct.CreateAreaOfEffectActionConfigSimulationData>(sim).ConvertAll(a => a.AreaOfEffectIdentifier);

        private static List<string> SpawnIds(StratagemSimulationData sim) =>
            SimActionsOf<SimAct.SpawnUnitActionConfigSimulationData>(sim).ConvertAll(a => a.UnitIdentifier);

        private static int StepCount(StratagemSimulationData sim) =>
            sim?.Sequences != null && sim.Sequences.Count > 0 ? sim.Sequences[0]?.Steps?.Count ?? 0 : 0;

        private static string JoinIl(Il2CppSystem.Collections.Generic.List<string> l)
        {
            var r = new List<string>();
            for (int i = 0; l != null && i < l.Count; i++) r.Add(l[i]);
            return string.Join(",", r);
        }

        // ---- build ------------------------------------------------------------------------------------------

        /// <summary>commissar is null when the M2.4 Commissar is left out (then no Iron Discipline).</summary>
        private static StratContent PrepareStratagems(UnitData commander, UnitData veteran, UnitData commissar, TierContent tiers)
        {
            string vanilla = VanillaStratagemPrint();
            var c = new StratContent();
            void Add(string id, Func<StratMember> build)
            {
                try
                {
                    var m = build();
                    CheckMember(m, commander, veteran, commissar);
                    c.Members.Add(m);
                }
                catch (Exception e) { Plugin.Logger.LogError($"Imperial Guard stratagem {id} could not be prepared; left out: " + e); }
            }
            Add(StratArtillery, Artillery);
            Add(StratAirStrike, AirStrike);
            Add(StratDrop, DropTroops);
            Add(StratFortification, Fortification);
            Add(StratForTheEmperor, () => ForTheEmperor(commander));
            Add(StratVox, () => VoxIntercept(veteran));
            // before the Knight, which stays last: per slot 4 faction + the chosen hero's + the Knight = 6 buttons, as today
            if (commissar != null) Add(StratIronDiscipline, () => IronDiscipline(commissar));
            if (KnightStratagem && tiers != null) Add(StratKnight, () => KnightMember(tiers.ResArmoured));
            // an edit that reached vanilla data (a step/action graph shared after Instantiate) stops the whole batch
            Check(VanillaStratagemPrint() == vanilla, "a Guard stratagem edit reached vanilla stratagem data");
            Check(c.Members.Count > 0, "no Guard stratagem could be prepared");
            c.Collection = Copy<StratagemCollectionData>("strat_col_spm", StratCollection);
            // before the first edit: a sim object shared with strat_col_spm would take the faction-5 write below with it
            Check(OwnList(c.Collection.SimulationData), $"{StratCollection}: the copy shares its sim data or member list with a vanilla collection");
            c.Collection.SimulationData.Faction = F.ImperialGuard;  // InitializeStratagems matches slot +0x14 to this +0x20
            c.Collection.SimulationData.StratagemIdentifiers ??= new Il2CppSystem.Collections.Generic.List<string>();  // ModifySimulationData 01178800 NREs on null
            c.Collection.Stratagems.Clear();  // the copy listed the 6 SPM objects; filled in AddStratagems
            return c;
        }

        /// <summary>Artillery Barrage: the radbombard graph without its radiation step; its 20 shells hit with a Guard
        /// AoE that has the Bombast shell's impact look. A stratagem has no position executor, so no projectile.</summary>
        private static StratMember Artillery()
        {
            var m = new StratMember { Id = StratArtillery };
            var s = StratClone("strat_adm_attack_radbombard", StratArtillery, null, "Icon_abi_imp_rogaldorntank_cannon_attack");   // M2.7: an Imperial shell
            AreaEffectData aoe = null;
            if (ArtilleryBombastLook)
            {
                var shell = Get<ProjectileData>("prjctl_imp_ordnance_bombast");
                aoe = Copy<AreaEffectData>("aed_adm_strata_radbomb_impact", ArtilleryAoe);  // r 15, blast 40, AP 9, hits all
                aoe.ImpactEffect = shell.ShurikenImpactEffectAssignment;
                aoe.ImpactSFX = shell.SFXImpactEffectAssignment;
                aoe.DecalEffect = shell.DecalEffect;
                aoe.DecalVFXAssignments = shell.DecalVFXAssignments;
                m.Leaves.Add(() => Register(aoe));
            }
            var steps = StepsOf(s, 21);
            // the copy must own its step objects (checked before any edit): an edit through a shared one would re-skin
            // the AdMech barrage
            var vanillaSteps = Get<StratagemData>("strat_adm_attack_radbombard").Steps?._list;
            for (int i = 0; vanillaSteps != null && i < vanillaSteps.Count; i++)
                Check(vanillaSteps[i]?.Pointer != steps[i]?.Pointer, $"radbombard: step {i} is shared with the vanilla stratagem");
            // 19 of the 21 list entries are one shared step object (SerializeReference): the first visit swaps its AoE,
            // the next 18 see the swapped id. So count the original or the swapped id (m23 run 1 counted 2 shells).
            int radiation = -1, shells = 0;
            for (int i = 0; i < steps.Count; i++)
            {
                var acts = ActionsOf(steps[i]);
                for (int k = 0; k < acts.Count; k++)
                {
                    var a = acts[k]?.TryCast<CreateAreaOfEffectActionConfigData>();
                    string id = a?.AoeData?._identifier;
                    if (id == "aed_adm_strata_radbomb_radiation")
                    {
                        Check(radiation < 0 && acts.Count == 1 && steps[i].StepDelay == 0f, "radbombard: radiation step shape");
                        radiation = i;
                    }
                    else if (id == "aed_adm_strata_radbomb_impact" || (aoe != null && id == ArtilleryAoe))
                    {
                        if (aoe != null) a.AoeData = aoe;
                        shells++;
                    }
                }
            }
            Check(radiation == 3 && shells == 20, $"radbombard: radiation at {radiation}, {shells} shells (expected 3, 20)");
            steps.RemoveAt(radiation);       // delay 0: the shell timing is unchanged; the AdMech per-step shell sound stays [P]
            var ind = s.Indications?._list;  // one ground circle with StepIndex -1: removing a step shifts nothing
            for (int i = 0; ind != null && i < ind.Count; i++) Check(ind[i].StepIndex == -1, "radbombard: an indication is tied to a step");
            m.Data = s;
            string impact = aoe != null ? ArtilleryAoe : "aed_adm_strata_radbomb_impact";
            m.Sim = sim =>
            {
                var ids = AoeIds(sim);
                return ids.Count == 20 && ids.TrueForAll(x => x == impact) ? null : $"AoE ids [{string.Join(",", ids)}]";
            };
            return m;
        }

        /// <summary>Air Strike: the Space Marine bombing run (Thunderhawk fly-by and 6 AoE along the drawn line); no
        /// Imperial aircraft asset exists.</summary>
        private static StratMember AirStrike()
        {
            var s = StratClone("strat_spm_attack_bombingrun", StratAirStrike, null, "Icon_strat_spm_attack_bombingrun");
            var steps = StepsOf(s, 7);
            Check(Only<DeployReserveEntityActionConfigData>(steps[0], "bombing run step 0").DeployData?._identifier == "deploy_spm_thunderhawk_bombingrun",
                "bombing run: step 0 is not the Thunderhawk fly-by");
            for (int i = 1; i < 7; i++)
                Check(Only<CreateAreaOfEffectActionConfigData>(steps[i], "bombing run").AoeData?._identifier == "aed_spm_strata_bombingrun", "bombing run: AoE step");
            Check(s.IndicatorType == StratagemIndicatorType.LineTarget, "bombing run: not a line indicator");
            return new StratMember { Id = StratAirStrike, Data = s, Sim = sim => AoeIds(sim).Count == 6 ? null : "expected 6 AoE" };
        }

        /// <summary>Grav-chute Drop: the Terminator deep strike with a dust cloud instead of the teleport, spawning two
        /// Shock Troops squads (the second spawn action from the outrider stratagem, both with LegalizePosition).</summary>
        private static StratMember DropTroops()
        {
            var m = new StratMember { Id = StratDrop };
            var s = StratClone("strat_spm_reinforce_terminator", StratDrop, null, "Icon_tls_item_chaplainuniq_equipment_spawn_imperialguard");   // M2.7: the Guardsmen of a Last Stand item
            var steps = StepsOf(s, 2);
            Only<PlayVfxEffectActionConfigData>(steps[0], "terminator step 0").NoTargetOverrideEffect = Get<VisualEffectData>("vfx_dust_crate_spawn");
            steps[0].OnStartSfxCollection = null;  // the teleport sound; vanilla steps without one exist (terminator step 1)
            var first = Only<SpawnUnitActionConfigData>(steps[1], "terminator step 1");
            Check(first.UnitData?._identifier == "unit_spm_terminator_stormbolter_default" && first.SimulationData.LegalizePosition, "terminator spawn shape");
            // the second squad: the outrider stratagem's second spawn action, from an unregistered copy
            var donor = Object.Instantiate(Get<StratagemData>("strat_spm_reinforce_outrider").Cast<Object>()).Cast<StratagemData>();
            var donorActs = ActionsOf(StepsOf(donor, 1)[0]);
            Check(donorActs.Count == 2 && donorActs[1]?.TryCast<SpawnUnitActionConfigData>() != null, "outrider: expected two spawns");
            var second = donorActs[1].Cast<SpawnUnitActionConfigData>();
            second.SimulationData.SpawnedSource = first.SimulationData.SpawnedSource;  // Stratagem 12, as the terminator's
            ActionsOf(steps[1]).Add(second);
            // until the wargear outcome is known: the vanilla squad (registered), so the checks see a valid unit
            var vanillaShock = Get<UnitData>(ShockSource);
            first.UnitData = vanillaShock;
            second.UnitData = vanillaShock;
            m.Late = () =>
            {
                var u = Get<UnitData>(ShockTroops);  // the clone if the wargear registered
                first.UnitData = u;
                second.UnitData = u;
            };
            m.Data = s;
            m.Sim = sim =>
            {
                var ids = SpawnIds(sim);
                return ids.Count == 2 && ids.TrueForAll(x => x == ShockTroops) ? null : $"spawns [{string.Join(",", ids)}]";
            };
            return m;
        }

        /// <summary>Field Fortification: places a finished Field Ordnance Battery (a Guard copy of the Bombast battery)
        /// instead of the AdMech Kataphron delivery.</summary>
        private static StratMember Fortification()
        {
            var m = new StratMember { Id = StratFortification };
            var battery = GuardStructure("bdg_imp_ordnance_bombast_s1", Battery, null);  // faction 5 (already), source texts, no spawn tags
            Check(battery.StructurePhases._list.Count == 1 && Phase<FinishedStructurePhaseData>(battery, 0) != null,
                "bdg_imp_ordnance_bombast_s1: expected one finished phase");  // spawns finished (031B8450)
            var s = StratClone("strat_adm_reinforce_fortification", StratFortification, null, "Icon_upg_imp_ordnance_bombast");   // M2.7: the battery it places
            StepsOf(s, 1).Clear();               // the Kataphron delivery (bdg_adm_katadelivery_s1); 0 steps is valid (vanilla castellan)
            s.ConnectedStructureData = battery;  // the HUD opens placement for it; the command spawns it (031A85F9)
            // M2.4: the range-70 Bombast clone of the buildable battery, once it registered (RegisterBattery runs first). Late
            // runs before this member's leaves, so the battery is still unregistered; a failure keeps range 50, never the member
            m.Late = () =>
            {
                if (!BatteryRangeOnStratagem || !BatteryWeaponReady) return;
                try { WeaponOf(battery).WeaponSharedData = Get<WeaponSharedData>(BatteryWeapon); }
                catch (Exception e) { Plugin.Logger.LogError("Field Fortification keeps range 50: " + e); }
            };
            m.Leaves.Add(() => Register(battery));
            m.Data = s;
            m.Sim = sim =>
            {
                if (StepCount(sim) != 0) return $"{StepCount(sim)} steps (expected 0: no Kataphron delivery)";
                StructureSimulationData b = null;
                return AbstractSimulationData<StructureSimulationData>.TryGetEntry(Battery, out b) && b != null && b.Faction == F.ImperialGuard
                    ? null : "battery structure missing or not faction 5";
            };
            return m;
        }

        /// <summary>For the Emperor! (the Commander's): the AdMech electricity buff (own units take half damage for 20 s)
        /// without its 16 electric pulse steps, AoE pulses, blue VFX, force and sound. The buff's electromancer marker stays
        /// (a status visual on the slot's units [I]; a later buff clone can drop it).</summary>
        private static StratMember ForTheEmperor(UnitData commander)
        {
            var s = StratClone("strat_adm_buff_electricity", StratForTheEmperor, commander, "Icon_abi_imp_commander_battlecry");
            var steps = StepsOf(s, 17);
            while (steps.Count > 1) steps.RemoveAt(steps.Count - 1);
            var acts = ActionsOf(steps[0]);
            Check(acts.Count == 4, "electricity step 0 changed shape");
            for (int i = acts.Count - 1; i >= 0; i--) if (acts[i]?.TryCast<CreateBuffActionConfigData>() == null) acts.RemoveAt(i);
            var buff = Only<CreateBuffActionConfigData>(steps[0], "For the Emperor!");
            Check(buff.MultipleComponentBasedBuffData?._identifier == "buff_adm_strat_buff_electricity" && buff.SimulationData.BuffDuration == 20f, "electricity buff");
            steps[0].OnStartSfxCollection = null;  // the electric burst sound
            return new StratMember { Id = StratForTheEmperor, Data = s, Sim = sim => StepCount(sim) == 1 ? null : $"{StepCount(sim)} steps" };
        }

        /// <summary>Vox Intercept (the Veteran's): the Chief Librarian's global reveal (25 s), without his psychic sound and
        /// without its 0-CP skirmish override (StratClone clears it).</summary>
        private static StratMember VoxIntercept(UnitData veteran)
        {
            var s = StratClone("strat_spm_util_globalreveal", StratVox, veteran, "Icons_strat_spm_util_globalreveal");
            var step = StepsOf(s, 1)[0];
            var reveal = Only<RevealAllEnemyUnitsActionConfigData>(step, "global reveal");
            Check(reveal.SimulationData.RevealDuration == 25f, "global reveal duration");
            step.OnStartSfxCollection = null;  // [P] the Chief Librarian's psychic step sound does not fit a vox intercept
            return new StratMember { Id = StratVox, Data = s };
        }

        /// <summary>Iron Discipline (the Lord Commissar's, M2.4): the Ork More Dakka area order (+30 % damage, +20 % XP, radius
        /// 12, 20 s) for command points instead of Waaagh (StratClone clears the extra cost). Since build 7153 More Dakka has two
        /// steps: a query of the units in the area, then the buff and a status effect on each queried unit of the caster's slot
        /// (StratagemSequence.FillTargetEntityIds, 7153 0346A670). So the order goes to the units that stand in the area when it
        /// is given, and stays with them; up to 7087 it was one step, an area buff on the ground.</summary>
        private static StratMember IronDiscipline(UnitData commissar)
        {
            var s = StratClone("strat_ork_buff_moredakka", StratIronDiscipline, commissar, "Icon_abi_imp_commander_global_antiork_buff");
            var steps = StepsOf(s, -1);
            bool perUnit = steps.Count == 2;   // the 7153 form
            Check(perUnit || steps.Count == 1, $"more dakka: {steps.Count} steps, expected 2 (1 up to 7087)");
            var step = steps[steps.Count - 1];
            var acts = ActionsOf(step);
            var buff = acts.Count == (perUnit ? 2 : 1) ? acts[0]?.TryCast<CreateBuffActionConfigData>() : null;
            Check(buff?.MultipleComponentBasedBuffData?._identifier == "buff_ork_strat_moredakka" && buff.SimulationData.BuffDuration == 20f && buff.OnlyApplyToSingleTarget
                  && buff.SimulationData.BuffTarget == (perUnit ? SimAct.BuffTarget.Target : SimAct.BuffTarget.Position), "moredakka buff");
            if (perUnit)
            {
                var query = Only<QueryModelsInAreaActionConfigData>(steps[0], "more dakka query").SimulationData;
                var fx = acts[1]?.TryCast<TriggerStatusEffectActionConfigData>()?.SimulationData;
                // without the multi-target flag the buff step gets none of the queried units (StratagemSequence.Plan, 7153 03469D40)
                Check(query.Radius == 12f && (query.TypedTags?.Count ?? 0) == 0 && step.MultiTargetSelectionIfPossible
                      && fx != null && fx.EffectDuration == 20f && fx.OnTarget, "moredakka query, multi-target flag or status effect");
            }
            step.OnStartSfxCollection = null;   // the Ork step sound (vanilla steps without one exist)
            Check(s.IndicatorType == StratagemIndicatorType.AreaTarget && s.AreaIndicatorRadius == 12f, "moredakka indicator");
            return new StratMember { Id = StratIronDiscipline, Data = s, Sim = sim => IronDisciplineSim(sim, perUnit) };
        }

        /// <summary>The registered order: one buff, in the 7153 form behind one query and with the flag that hands it the queried
        /// units.</summary>
        private static string IronDisciplineSim(StratagemSimulationData sim, bool perUnit)
        {
            var queries = SimActionsOf<SimAct.QueryModelsInAreaActionSimulationData>(sim);
            var buffs = SimActionsOf<SimAct.CreateBuffActionConfigSimulationData>(sim);
            bool ok = StepCount(sim) == (perUnit ? 2 : 1) && buffs.Count == 1 && buffs[0].BuffIdentifier == "buff_ork_strat_moredakka" && buffs[0].OnlyApplyToSingleTarget
                      && (perUnit ? queries.Count == 1 && queries[0].Radius == 12f && sim.Sequences[0].Steps[1].MultiTargetSelectionIfPossible : queries.Count == 0);
            return ok ? null : $"{StepCount(sim)} steps, {queries.Count} queries, {buffs.Count} buffs, or a wrong radius, buff id or target flag";
        }

        /// <summary>
        /// Imperial Knight: the AdMech Knight Castellan drop behind the T3 research (instead of the Noosphere level). The
        /// Drop Keep and the Knight are faction-5 copies; the keep's conversion spawns the Knight clone. Not named "Knight":
        /// that is the unit const (CS0102).
        /// </summary>
        private static StratMember KnightMember(ResearchData resArmoured)
        {
            const string knightSrc = "unit_adm_knightcastellan_standard_default";
            var m = new StratMember { Id = StratKnight, Gate = resArmoured };
            var knight = Copy<UnitData>(knightSrc, Knight);
            knight.SimulationData.Faction = F.ImperialGuard;
            knight.SimulationData._requisitionUpkeep = KnightUpkeep;  // [P] per minute (UpkeepIncomeModifier 03687770); vanilla 75
            knight.SpawnlordTags.Clear();
            ShowTextOf(Find<UIEntityData>(knight.UnitySystemData), Find<UIEntityData>(Get<UnitData>(knightSrc).UnitySystemData), knightSrc);
            var keep = GuardStructure("bdg_adm_production4_s1", KnightDrop, null);  // faction 5 -> Guard faction tag (031B7CF6); keeps its phases
            // M2.7: own name (the source reads "Drop Keep"); its description fits and stays
            var kui = OwnUi(keep, "bdg_adm_production4_s1");
            if (kui != null) OwnNameOnly(kui, KnightDrop);
            else Plugin.Logger.LogError(KnightDrop + ": UIEntityData shared or missing; keeps the vanilla name");
            var conversion = Phase<ConversionStructurePhaseData>(keep, 2) ?? throw new InvalidOperationException("Dropkeep: no conversion phase at 2");
            var spawn = conversion.ConversionEffects?._list;
            Check(spawn != null && spawn.Count == 1 && spawn[0]?.TryCast<SpawnUnitActionConfigData>()?.UnitData?._identifier == knightSrc, "Dropkeep conversion shape");
            spawn[0].Cast<SpawnUnitActionConfigData>().UnitData = knight;
            var s = StratClone("strat_adm_knight_castellan", StratKnight, null, "Icon_strat_adm_knightcastellan");
            Check((s.Steps?._list?.Count ?? 0) == 0, "castellan: expected 0 steps");  // the inner list may be null
            s.ConnectedStructureData = keep;
            var conds = Conds(s.Conditions, StratKnight);
            Check(conds.Count == 1 && conds[0]?.TryCast<HasNoosphereNetworkLevelBeenAchievedConditionData>() != null, "castellan condition");
            conds.Clear();
            var gate = ResearchGate(resArmoured, onlyWhenFailing: false);  // enforced in CanExecuteStratagem (0346B5DB); tooltip "Requires research: ..."
            gate.Id = StableId(StratKnight + "/gate");                     // ResearchGate sets a random GUID
            conds.Add(gate);
            m.Leaves.Add(() => Register(knight));
            m.Leaves.Add(() => Register(keep));
            m.Data = s;
            m.Sim = sim =>
            {
                UnitSimulationData u = null;
                StructureSimulationData k = null;
                if (!AbstractSimulationData<UnitSimulationData>.TryGetEntry(Knight, out u) || u == null || u.Faction != F.ImperialGuard || u._requisitionUpkeep != KnightUpkeep)
                    return $"knight unit: faction {u?.Faction}, upkeep {u?._requisitionUpkeep}";
                if (!AbstractSimulationData<StructureSimulationData>.TryGetEntry(KnightDrop, out k) || k == null || k.Faction != F.ImperialGuard)
                    return "drop keep missing or not faction 5";
                return (sim.Conditions?.Length ?? 0) == 1
                       && sim.Conditions[0]?.TryCast<SimCond.HasResearchFulfilledConfigSimulationData>()?.ResearchIdentifier == ResArmoured
                    ? null : "research gate";
            };
            return m;
        }

        // ---- validation before Register (throws: the member is left out) -------------------------------------

        private static void CheckMember(StratMember m, UnitData commander, UnitData veteran, UnitData commissar)
        {
            var s = m.Data;
            var sim = s.SimulationData;
            var row = StratTable[m.Id];
            Check(s.Identifier == m.Id && sim.Type == row.Type && sim.TargetType == row.Target && sim.InputType == row.Input
                  && sim._commandPointsCost == row.Cp && sim._cooldown == row.Cooldown, m.Id + ": type, target, input, CP or cooldown");
            if (row.Type == StratType.Hero)
            {
                var h = s.ConnectedHero;
                bool known = h != null && (h.Pointer == commander.Pointer || h.Pointer == veteran.Pointer || (commissar != null && h.Pointer == commissar.Pointer));
                Check(known && h.Identifier == StratHero(m.Id), m.Id + ": hero link");
            }
            else Check(s.ConnectedHero == null, m.Id + ": a faction stratagem keeps a hero");
            Check(!sim.CampaignHeroOverride && !s.IsWIP && s.ShoutId == "" && (s.Icon ?? "").StartsWith("UpgradeIconsAtlas$$")
                  && (sim.ResourceCosts?.Count ?? 0) == 0, m.Id + ": flags, icon or extra costs");
            var e = sim._skirmishOverrides?._serializedOverrideEntries;
            for (int i = 0; e != null && i < e.Length; i++)
                Check(e[i] == null || (!e[i].Contains("|OVERRIDE_KEY_CommandPointsCost|") && !e[i].Contains("|OVERRIDE_KEY_Cooldown|")),
                    m.Id + ": a CP or cooldown override is left");
            Check((sim.InputType == StratagemInputType.Construction) == (s.ConnectedStructureData != null)
                  && (s.ConnectedStructureData?.Identifier ?? "") == StratStructure(m.Id), m.Id + ": construction structure");
            if (m.Gate != null) CheckConditions(s.Conditions, m.Id, IsResearchGate(m.Gate));
            else CheckConditions(s.Conditions, m.Id);
        }

        /// <summary>A text print of every vanilla object the clones copy from or read; compared before and after building
        /// the members, so an edit that reached vanilla data (a graph Instantiate did not copy) stops the batch. A donor this
        /// build lacks prints "-": only the member that copies it is left out (PrepareStratagems' Add), not the batch.</summary>
        private static string VanillaStratagemPrint()
        {
            var sb = new StringBuilder();
            foreach (var id in new[] { "strat_adm_attack_radbombard", "strat_spm_attack_bombingrun", "strat_spm_reinforce_terminator", "strat_spm_reinforce_outrider",
                                       "strat_adm_reinforce_fortification", "strat_adm_buff_electricity", "strat_spm_util_globalreveal", "strat_adm_knight_castellan",
                                       "strat_ork_buff_moredakka" })
            {
                var s = TryGet<StratagemData>(id);
                var sim = s?.SimulationData;
                if (sim == null) { sb.Append(id).Append(":-\n"); continue; }
                sb.Append(id).Append(':').Append((int)sim.Type).Append('/').Append(sim._commandPointsCost).Append('/').Append(sim._cooldown)
                  .Append('/').Append(sim.CampaignHeroOverride).Append('/').Append(s.ConnectedHero?._identifier).Append('/')
                  .Append(s.ConnectedStructureData?._identifier).Append('/').Append(s.Icon).Append('/').Append(s.ShoutId)
                  .Append("/c").Append(s.Conditions?._list?.Count ?? 0).Append("/i").Append(s.Indications?._list?.Count ?? 0);
                var steps = s.Steps?._list;
                for (int i = 0; steps != null && i < steps.Count; i++)
                {
                    sb.Append("|s").Append(steps[i].StepDelay).Append(steps[i].OnStartSfxCollection == null ? '-' : '+');
                    var acts = steps[i].StepActions?._list;
                    for (int k = 0; acts != null && k < acts.Count; k++) sb.Append(',').Append(ActionPrint(acts[k]));
                }
                var o = sim._skirmishOverrides;
                var e = o?._serializedOverrideEntries;
                for (int i = 0; e != null && i < e.Length; i++) sb.Append("|o").Append(e[i]);
                int cp = -1;
                sb.Append("|ocp").Append(o != null && o.TryGetIntOverride("OVERRIDE_KEY_CommandPointsCost", out cp) ? cp : -1).Append('\n');
            }
            foreach (var (cid, _) in VanillaCollections) sb.Append(cid).Append(':').Append(Get<StratagemCollectionData>(cid).Stratagems.Count).Append('\n');
            var rad = TryGet<AreaEffectData>("aed_adm_strata_radbomb_impact");
            sb.Append("radimpact:").Append(rad?.ImpactEffect?.Pointer.ToInt64()).Append('/').Append(rad?.ImpactSFX?.Pointer.ToInt64()).Append('\n');
            var dropkeep = TryGet<StructureData>("bdg_adm_production4_s1");
            var keep = dropkeep != null ? Phase<ConversionStructurePhaseData>(dropkeep, 2)?.ConversionEffects?._list : null;
            for (int i = 0; keep != null && i < keep.Count; i++) sb.Append("keep:").Append(ActionPrint(keep[i]));
            var kn = TryGet<UnitData>("unit_adm_knightcastellan_standard_default");
            sb.Append("|knight:").Append(kn?.SimulationData?.Faction).Append('/').Append(kn?.SpawnlordTags?.Count).Append('/').Append(kn?.SimulationData?._requisitionUpkeep);
            var bat = TryGet<StructureData>("bdg_imp_ordnance_bombast_s1");
            sb.Append("|battery:").Append(bat?.SimulationData?.Faction).Append('/').Append(bat?.SpawnlordTags?.Length ?? -1);
            return sb.ToString();
        }

        private static string ActionPrint(KingArt.Data.AbstractActionConfigData a)
        {
            if (a == null) return "null";
            string target = a.TryCast<CreateAreaOfEffectActionConfigData>()?.AoeData?._identifier
                            ?? a.TryCast<SpawnUnitActionConfigData>()?.UnitData?._identifier
                            ?? a.TryCast<DeployReserveEntityActionConfigData>()?.DeployData?._identifier
                            ?? a.TryCast<PlayVfxEffectActionConfigData>()?.NoTargetOverrideEffect?._identifier
                            ?? a.TryCast<CreateBuffActionConfigData>()?.MultipleComponentBasedBuffData?._identifier ?? "";
            return a.GetIl2CppType().Name + ":" + target + ":" + a.Pointer.ToInt64().ToString("X");  // the pointer catches a replaced element
        }

        // ---- register and arm (never throws) -------------------------------------------------------------------

        /// <summary>
        /// Registers each member with its leaves and checks its simulation data; a member that fails stays registered but
        /// unreachable (no collection lists it). Then the collection, last: only from then on can a faction-5 slot reach
        /// the members, and its member list is emptied at once (ArmStratagems(false)).
        /// </summary>
        private static void AddStratagems(StratContent c, bool tiersIn, bool commissarIn)
        {
            try
            {
                if (!tiersIn) c.Members.RemoveAll(m => m.Id == StratKnight);  // its gate's research may not exist
                if (!commissarIn) c.Members.RemoveAll(m => m.Id == StratIronDiscipline);  // its hero did not register
                var ok = new List<StratMember>();
                foreach (var m in c.Members)
                {
                    try
                    {
                        m.Late?.Invoke();
                        foreach (var leaf in m.Leaves) leaf();
                        Register(m.Data);                // UI registry + ModifySimulationData + sim registry (0117A0F0)
                        string problem = SimCheck(m);
                        if (problem != null) throw new InvalidOperationException(problem);
                        ok.Add(m);
                    }
                    catch (Exception e) { Plugin.Logger.LogError($"Imperial Guard stratagem {m.Id} could not be registered; left out: " + e); }
                }
                if (ok.Count == 0)
                {
                    Plugin.Logger.LogError("Imperial Guard stratagems: none registered; the Guard has none");
                    return;
                }
                var ids = ok.ConvertAll(m => m.Id);
                Check(new HashSet<string>(ids).Count == ids.Count, "duplicate stratagem id");  // a duplicate throws in Battle..ctor (0346D83B)
                var list = c.Collection.Stratagems;
                list.Clear();
                foreach (var m in ok) list.Add(m.Data);  // List<StratagemData>, a class: generic Add is safe
                // before Register, while nothing is registered: Register runs ModifySimulationData (01178800), which clears
                // and refills this member list, so a list shared with a vanilla collection would be rewritten by Register
                // itself (and the cleanup below could then not empty it). The post-Register OwnList stays as a second check.
                Check(OwnList(c.Collection.SimulationData), $"{StratCollection}: the copy shares its sim data or member list with a vanilla collection");
                Register(c.Collection);
                StratagemCollectionSimulationData col = null;
                Check(AbstractSimulationData<StratagemCollectionSimulationData>.TryGetEntry(StratCollection, out col) && col != null
                      && col.Faction == F.ImperialGuard && JoinIl(col.StratagemIdentifiers) == string.Join(",", ids),
                    $"{StratCollection}: faction {col?.Faction}, members [{JoinIl(col?.StratagemIdentifiers)}]");
                Check(OwnList(col), $"{StratCollection} shares its member list with a vanilla collection");  // ArmStratagems clears this list
                Stratagems.AddRange(ids);
                _guardCollection = col;
                _stratCollection = c.Collection;
                ArmStratagems(false);  // idle: no faction-5 slot gets a member until a Guard skirmish starts
                if (ids.Contains(StratKnight))
                {
                    // the Knight's AdMech pre-installs (pre-installs skip the faction check; Visible in the template)
                    foreach (var u in new[] { "upg_adm_knightcastellan_plasmadecimator_supercharged", "upg_adm_knightcastellan_shieldbreakermissile" })
                        if (!Upgrades.Contains(u)) Upgrades.Add(u);
                    if (!Buildable.Contains(Knight)) Buildable.Add(Knight);  // as the template lists the vanilla Knight
                }
                StratagemsReady = true;
                Plugin.Logger.LogInfo($"Imperial Guard stratagems added: {StratCollection} [{string.Join(", ", ids)}] (idle until a Guard skirmish starts)");
            }
            catch (Exception e)
            {
                // a registered collection that failed its checks must reach no slot (campaign included): empty its own list
                try
                {
                    StratagemCollectionSimulationData bad = null;
                    if (AbstractSimulationData<StratagemCollectionSimulationData>.TryGetEntry(StratCollection, out bad) && bad?.StratagemIdentifiers != null && OwnList(bad))
                        bad.StratagemIdentifiers.Clear();
                }
                catch (Exception e2) { Plugin.Logger.LogError("Imperial Guard stratagems (cleanup): " + e2); }
                Stratagems.Clear();
                _guardCollection = null;
                StratagemsReady = false;
                Plugin.Logger.LogError("Imperial Guard stratagems could not be added; the Guard has none: " + e);
            }
        }

        /// <summary>True if no vanilla collection shares the sim object or its member list (Instantiate must have made our
        /// own): neither the registered sim entry nor the Unity data's SimulationData. Used right after the Copy (before the
        /// faction edit), again before Register, and after Register.</summary>
        private static bool OwnList(StratagemCollectionSimulationData col)
        {
            if (col == null) return false;
            bool Shares(StratagemCollectionSimulationData v) =>
                v != null && (v.Pointer == col.Pointer || (v.StratagemIdentifiers != null && v.StratagemIdentifiers.Pointer == col.StratagemIdentifiers?.Pointer));
            foreach (var (vid, _) in VanillaCollections)
            {
                StratagemCollectionSimulationData v = null;
                if (!AbstractSimulationData<StratagemCollectionSimulationData>.TryGetEntry(vid, out v) || v == null || Shares(v)) return false;
                StratagemCollectionData d = null;
                if (AbstractScriptableData<StratagemCollectionData>.TryGetData(vid, out d) && d != null && Shares(d.SimulationData)) return false;
            }
            return true;
        }

        /// <summary>
        /// Fills (a Guard skirmish is starting) or empties the member list of strat_col_imp's sim entry, the list
        /// InitializeStratagems (0346D900) reads in Battle..ctor for every slot whose faction is 5. Called from the existing
        /// Game.StartLocal / ServiceGame.StartClient prefixes, no hook of its own. Known gap: Game.StartReplay passes neither,
        /// so a replay started right after a Guard match sees the list armed; a replay with a faction-5 slot would then
        /// register the Guard stratagems Hidden (with the game's whitelist warnings). Accepted. Never throws.
        /// </summary>
        internal static void ArmStratagems(bool on)
        {
            try
            {
                var ids = _guardCollection?.StratagemIdentifiers;
                if (ids == null) return;
                ids.Clear();
                if (on) foreach (var id in Stratagems) ids.Add(id);  // List<string>: reference elements, generic Add is safe
            }
            catch (Exception e) { Plugin.Logger.LogError($"Imperial Guard stratagems (arm {on}): " + e); }
        }

        /// <summary>What the simulation made of a registered member: null = fine, else the problem.</summary>
        private static string SimCheck(StratMember m)
        {
            StratagemSimulationData sim = null;
            if (!AbstractSimulationData<StratagemSimulationData>.TryGetEntry(m.Id, out sim) || sim == null) return "no simulation data";
            var row = StratTable[m.Id];
            // the raw fields: at startup there is no battle, and the getters read Battle.Instance (ShouldUseSkirmishOverrides)
            if (sim.Type != row.Type || sim.TargetType != row.Target || sim.InputType != row.Input || sim._commandPointsCost != row.Cp || sim._cooldown != row.Cooldown)
                return $"type {sim.Type}, target {sim.TargetType}, input {sim.InputType}, CP {sim._commandPointsCost}, cooldown {sim._cooldown}";
            if ((sim.ConnectedHeroIdentifier ?? "") != StratHero(m.Id)) return "hero " + sim.ConnectedHeroIdentifier;
            if ((sim.ConnectedStructureDataIdentifier ?? "") != StratStructure(m.Id)) return "structure " + sim.ConnectedStructureDataIdentifier;
            int iv;
            float fv;
            var o = sim._skirmishOverrides;
            if (o != null && (o.TryGetIntOverride("OVERRIDE_KEY_CommandPointsCost", out iv) || o.TryGetFloatOverride("OVERRIDE_KEY_Cooldown", out fv)))
                return "a CP or cooldown skirmish override is left";
            return m.Sim?.Invoke(sim);
        }

        // ---- self-test after registration ---------------------------------------------------------------------

        private static void SelfTestStratagems(List<string> problems)
        {
            foreach (var id in Stratagems)
            {
                StratagemData d = null;
                StratagemSimulationData s = null;
                if (!AbstractScriptableData<StratagemData>.TryGetData(id, out d) || d == null) problems.Add(id + " not in the data registry");
                if (!AbstractSimulationData<StratagemSimulationData>.TryGetEntry(id, out s) || s == null) { problems.Add(id + " not in the simulation registry"); continue; }
                string hero = s.ConnectedHeroIdentifier ?? "";
                if (hero != StratHero(id)) problems.Add($"{id}: hero '{hero}'");
            }
            var unity = new List<string>();
            var l = _stratCollection?.Stratagems;
            for (int i = 0; l != null && i < l.Count; i++) unity.Add(l[i]?.Identifier);
            if (string.Join(",", unity) != string.Join(",", Stratagems)) problems.Add($"{StratCollection} lists [{string.Join(", ", unity)}]");
            StratagemCollectionSimulationData col = null;
            if (!AbstractSimulationData<StratagemCollectionSimulationData>.TryGetEntry(StratCollection, out col) || col == null || _guardCollection == null
                || col.Pointer != _guardCollection.Pointer || col.Faction != F.ImperialGuard || (col.StratagemIdentifiers?.Count ?? -1) != 0)
                problems.Add($"{StratCollection}: faction {col?.Faction}, {col?.StratagemIdentifiers?.Count} members at boot (expected 5 and 0)");
            foreach (var (vid, n) in VanillaCollections)
            {
                StratagemCollectionSimulationData v = null;
                if (!AbstractSimulationData<StratagemCollectionSimulationData>.TryGetEntry(vid, out v) || v == null) { problems.Add(vid + " not registered"); continue; }
                string members = JoinIl(v.StratagemIdentifiers);
                if ((v.StratagemIdentifiers?.Count ?? -1) != n || members.Contains("strat_imp_")) problems.Add($"{vid}: [{members}]");
            }
        }
    }
}
