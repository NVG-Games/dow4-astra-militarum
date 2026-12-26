using System;
using System.Collections.Generic;
using System.Text;
using KingArt.BattleLib.AI;
using KingArt.BattleLib.AI.Skirmish;
using KingArt.BattleLib.AI.Skirmish.Purchase;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Resources;
using KingArt.Data;
using UnityEngine;
using CompData = KingArt.Data.Compositions.CompositionData;
using CompItem = KingArt.Data.Compositions.CompositionItem;
using CompSim = KingArt.BattleLib.Data.SkirmishAI.Compositions.CompositionSimulationData;
using CompTier = KingArt.BattleLib.Data.SkirmishAI.Compositions.CompositionTier;
using F = KingArt.BattleLib.Config.Faction;
using Object = UnityEngine.Object;
using PhaseComp = KingArt.Data.CompositionSet;
using UnitSettingsSim = KingArt.BattleLib.Data.SkirmishAI.UnitSettingsSimulationData;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Milestone M3: the data a computer player needs to play the Guard (build 7153, research notes m3, recipe 5). The stock
    /// skirmish AI is one engine driven by data: seven game phases per faction, unit compositions, unit settings and the plot
    /// lists of the map templates. The Guard gets private copies of the first three, registered under their own ids, so no
    /// vanilla AI object changes; IgAiHook points a Guard blackboard at them. Only the plot lists are shared: they get Guard
    /// rows while a computer player has the Guard (ArmAi). Runs last in Inject, in its own try: everything it names is
    /// registered by then and nothing refers to it, so a failure leaves the human-played Guard as it is (AiReady stays false
    /// and the lobby refuses the Guard to computer players).
    /// </summary>
    internal static partial class IgContent
    {
        internal const string AiPhaseSetup = "GamePhaseSetup_imp", AiUnitSettings = "SkirmishAI_UnitSettings_imp";
        private const string PhaseSetupSource = "GamePhaseSetupDefault", UnitSettingsSource = "SkirmishAI_UnitSettings_default",
            BuilderSource = "unit_adm_datasmith_standard_default";
        internal const string PlotBuildings = "plot_buildings", PlotForts = "plot_fortifications";

        /// <summary>Config General.GuardAi, read before the injection: false keeps the refusal of M1 to M2.</summary>
        internal static bool AiOn = true;
        /// <summary>IgAiHook is installed (Plugin.Load, before the injection).</summary>
        internal static bool AiHooked;
        /// <summary>[Test] M3FailAi: the part throws, to see the lobby's refusal.</summary>
        internal static bool AiFailForTest;
        /// <summary>A computer player can play the Guard in this session. Set once, at the end of Inject.</summary>
        internal static bool AiReady { get; private set; }
        /// <summary>Why the lobby refuses the Guard to a computer player; null: it does not.</summary>
        internal static Notice.Text AiRefusal => !AiOn ? Notice.GuardAiOff : AiReady ? null : Notice.NoGuardAi;

        /// <summary>One game phase [P]; the class that reads it is the Ork one (IgAiHook). Required strength = the phase before's
        /// desired strength, as in vanilla. The strengths are what the wanted number of squads comes to with the Guard's ratings (IgContent.CadianRating and
        /// so on; two builders are in the counts). The wish for more squads stays high until both are reached (CombatUnitAgent.GetNecessityUtilityValue
        /// 036615C0). Phase 1's target income is out of reach on purpose: its score then stays 0.5 for a small army, so a wiped-out rich player is not
        /// sent to the End phase for good (SetGamePhase 03629E30 only moves forward).
        /// Buildings: how many of AiBuildOrder. Upgrades: living unit upgrades wanted.</summary>
        private sealed class AiPhaseRow
        {
            internal string Id;
            internal int RequiredCount, DesiredCount, RequiredStrength, DesiredStrength, Buildings, Upgrades;
            internal float RequiredReq, RequiredPow, TargetReq, TargetPow, DefendBase, DefendPoint, DefendFront;
            internal bool Hero, BaseAttack;
        }

        internal const int AiPhaseCount = 7;
        /// <summary>The special weapon a computer player gives its squads, once it has an army: the best of the four against armour and elites, and about
        /// worth its price against Ork boyz (plan m3's duels). Before that another squad does more for the money.</summary>
        private const string AiWeapon = "meltagun";
        private static readonly AiPhaseRow[] AiPhases =
        {
            new AiPhaseRow { Id = "gp_imp_01_ultraearly", RequiredCount = 4, DesiredCount = 6, RequiredStrength = 5, DesiredStrength = 11, TargetReq = 9999f, TargetPow = 999f,
                             Buildings = 1 },
            new AiPhaseRow { Id = "gp_imp_02_early", RequiredCount = 6, DesiredCount = 10, RequiredStrength = 11, DesiredStrength = 18, RequiredReq = 500f, RequiredPow = 15f,
                             TargetReq = 650f, TargetPow = 40f, Buildings = 1, DefendBase = 0.6f, DefendPoint = 1f },
            new AiPhaseRow { Id = "gp_imp_03_earlymid", RequiredCount = 10, DesiredCount = 13, RequiredStrength = 18, DesiredStrength = 26, RequiredReq = 570f, RequiredPow = 30f,
                             TargetReq = 765f, TargetPow = 50f, Buildings = 2, DefendBase = 0.8f, DefendPoint = 1f, BaseAttack = true },
            new AiPhaseRow { Id = "gp_imp_04_mid", RequiredCount = 13, DesiredCount = 16, RequiredStrength = 26, DesiredStrength = 43, RequiredReq = 700f, RequiredPow = 40f,
                             TargetReq = 960f, TargetPow = 60f, Buildings = 3, Upgrades = 3, DefendBase = 0.8f, DefendPoint = 1f, BaseAttack = true, Hero = true },
            new AiPhaseRow { Id = "gp_imp_05_latemid", RequiredCount = 16, DesiredCount = 19, RequiredStrength = 43, DesiredStrength = 70, RequiredReq = 830f, RequiredPow = 45f,
                             TargetReq = 1090f, TargetPow = 70f, Buildings = 4, Upgrades = 6, DefendBase = 0.5f, DefendPoint = 0.7f, BaseAttack = true, Hero = true },
            new AiPhaseRow { Id = "gp_imp_06_late", RequiredCount = 19, DesiredCount = 22, RequiredStrength = 70, DesiredStrength = 105, RequiredReq = 930f, RequiredPow = 50f,
                             TargetReq = 1300f, TargetPow = 90f, Buildings = 4, Upgrades = 8, DefendBase = 0.5f, DefendPoint = 0.7f, BaseAttack = true, Hero = true },
            new AiPhaseRow { Id = "gp_imp_07_end", RequiredCount = 22, DesiredCount = 26, RequiredStrength = 105, DesiredStrength = 160, RequiredReq = 1030f, RequiredPow = 60f,
                             TargetReq = 1510f, TargetPow = 130f, Buildings = 4, Upgrades = 10, DefendBase = 0.6f, DefendPoint = 0.8f, DefendFront = 0.5f, BaseAttack = true, Hero = true },
        };

        /// <summary>What the AI builds, first missing one first. It checks no construction condition (0365A6F0, 0326DE40), so this
        /// order and the phase are its only tier gates. Every option named here must be Visible, or the queue stops at it.</summary>
        private static string[] AiBuildOrder => TiersReady ? new[] { Barracks, TacticaControl, MechCommand, ArmCommand } : new[] { Barracks };

        /// <summary>One source for the plot rows and the counts per phase: a fortification that is on a plot but has no count in a
        /// phase is built without limit (WantToBuild 03663550), and the AI does not see the battery's limit of 3.</summary>
        private static List<(string Id, int[] Counts)> AiForts()
        {
            // the 1 to 3 starting ones count. Few: until a builder has reached the plot the AI buys nothing else, and with fighting on the way that took
            // two and a half minutes and 2000 requisition (series e2)
            var l = new List<(string, int[])> { (Tarantula, new[] { 1, 1, 1, 1, 1, 2, 2 }) };
            if (BatteryReady) l.Add((BatteryBuilt, new[] { 0, 0, 0, 0, 0, 1, 1 }));
            return l;
        }

        /// <summary>Guard structures by plot type; the offsets put them where the map's own rows put the Space Marine donor
        /// (median error 0.12 m over the 27 maps), then the game searches the nearest legal spot within 36 m.</summary>
        private static List<(string Plot, string Structure, float X, float Y)> AiPlots()
        {
            var l = new List<(string, string, float, float)> { (PlotBuildings, Barracks, 0f, -4.55f) };
            if (TiersReady)
                l.AddRange(new[] { (PlotBuildings, TacticaControl, 0f, -5.65f), (PlotBuildings, MechCommand, 0f, -1.55f), (PlotBuildings, ArmCommand, 0f, 1.55f) });
            foreach (var (id, _) in AiForts()) l.Add((PlotForts, id, 0f, 0f));
            return l;
        }

        /// <summary>A shopping list of the AI. It starts one only if every unit in it can be produced now; Weights: per phase, 0 = not
        /// listed there. Phase 3 has no tier 2 list it can start yet (they need the Mechanized Command of phase 4); the ones that are listed there raise
        /// the wish for that building. Tier 3 needs one list without a limited unit (t3_elite, t3_lemanruss), or the tier has none while both Dorns live.</summary>
        private sealed class AiComp
        {
            internal string Id;
            internal CompTier Tier;
            internal float[] Weights;
            internal (string Unit, int Count, int Priority)[] Items;
            internal CompData Data;
        }

        private static List<AiComp> AiComps()
        {
            var l = new List<AiComp>();
            void Add(bool ready, string id, CompTier tier, float[] weights, params (string Unit, int Count, int Priority)[] items)
            {
                if (ready) l.Add(new AiComp { Id = id, Tier = tier, Weights = weights, Items = items });
            }
            float[] W(float p1, float p2, float p3, float p4, float p5, float p6) => new[] { p1, p2, p3, p4, p5, p6, p6 };   // Late and End are the same
            string cad = Cadians, shock = ShockTroops;   // the squads of this session (M2.3 clones or vanilla)
            Add(true, "comp_imp_t1_cadians", CompTier.Tier1, W(1f, 1f, 0.7f, 0.4f, 0.3f, 0.2f), (cad, 2, 1));
            Add(true, "comp_imp_t1_line", CompTier.Tier1, W(1f, 1f, 0.7f, 0.4f, 0.3f, 0.2f), (cad, 2, 1), (shock, 1, 2));
            Add(SwsReady, "comp_imp_t1_specialweapons", CompTier.Tier1, W(0f, 0.6f, 0.8f, 0.6f, 0.4f, 0.3f), (cad, 1, 1), (SpecialWeapons, 1, 1));
            Add(true, "comp_imp_t1_shock", CompTier.Tier1, W(0f, 0.5f, 0.3f, 0f, 0f, 0f), (shock, 2, 1));
            Add(TiersReady, "comp_imp_t2_sentinels", CompTier.Tier2, W(0f, 0f, 0.8f, 0.7f, 0.5f, 0.4f), (Sentinel, 2, 1));
            Add(TiersReady, "comp_imp_t2_linesupport", CompTier.Tier2, W(0f, 0f, 1f, 0.8f, 0.5f, 0.4f), (Sentinel, 1, 1), (cad, 1, 2));
            Add(KasrkinReady, "comp_imp_t2_kasrkin", CompTier.Tier2, W(0f, 0f, 0f, 1f, 0.9f, 0.7f), (Kasrkin, 2, 1));
            Add(CommandSquadReady, "comp_imp_t2_command", CompTier.Tier2, W(0f, 0f, 0f, 0.2f, 0.2f, 0.2f), (CommandSquad, 1, 1), (cad, 1, 2));
            Add(SharpshootersReady, "comp_imp_t2_marksmen", CompTier.Tier2, W(0f, 0f, 0f, 0.2f, 0.2f, 0.2f), (Sharpshooters, 1, 1), (shock, 1, 2));
            bool Has(string unit) => ArmourUnits.Contains(unit);
            Add(Has(Chimera), "comp_imp_t2_chimera", CompTier.Tier2, W(0f, 0f, 1f, 1f, 0.7f, 0.4f), (Chimera, 1, 1), (cad, 1, 2));
            Add(Has(Hellhound), "comp_imp_t2_hellhound", CompTier.Tier2, W(0f, 0f, 0f, 1.3f, 1.2f, 0.8f), (Hellhound, 1, 1), (shock, 1, 2));
            Add(Has(LemanRuss), "comp_imp_t3_lemanruss", CompTier.Tier3, W(0f, 0f, 0f, 0f, 1.3f, 1.3f), (LemanRuss, 2, 1), (cad, 1, 2));
            Add(Has(LemanRuss) && Has(Basilisk), "comp_imp_t3_siege", CompTier.Tier3, W(0f, 0f, 0f, 0f, 0.4f, 0.6f), (Basilisk, 1, 1), (LemanRuss, 1, 1), (cad, 2, 2));
            Add(TiersReady, "comp_imp_t3_rogaldorn", CompTier.Tier3, W(0f, 0f, 0f, 0f, 1f, 1f), (RogalDorn, 1, 1), (cad, 1, 2));
            Add(TiersReady, "comp_imp_t3_armoured", CompTier.Tier3, W(0f, 0f, 0f, 0f, 0.7f, 1f), (RogalDorn, 1, 1), (Sentinel, 2, 2));
            Add(TankCommanderReady, "comp_imp_t3_tankcommander", CompTier.Tier3, W(0f, 0f, 0f, 0f, 1f, 1f), (TankCommander, 1, 1));
            Add(TiersReady && KasrkinReady && SwsReady, "comp_imp_t3_elite", CompTier.Tier3, W(0f, 0f, 0f, 0f, 0.5f, 0.7f), (Kasrkin, 2, 1), (SpecialWeapons, 1, 1), (Sentinel, 1, 2));
            return l;
        }

        private sealed class AiContent
        {
            internal List<AiComp> Comps;
            internal UnitSettingsData Units;
            internal int VanillaUnits;   // distinct units of the vanilla list, not its rows
            internal readonly GamePhaseData[] Phases = new GamePhaseData[AiPhaseCount];
            internal GamePhaseSetupData Setup;
            internal readonly List<AiPlotRow> Plots = new List<AiPlotRow>();
        }

        private sealed class AiPlotRow
        {
            internal string Plot;
            internal Il2CppSystem.Collections.Generic.List<BaseTemplatePlotStructureSimulationData> List;
            internal BaseTemplatePlotStructureSimulationData Row;
        }

        /// <summary>Set by AddAi only. Also keeps the phase objects alive: the interop writes a GamePhaseSetup struct back without a GC
        /// write barrier.</summary>
        private static AiContent _ai;

        // ---- ability hints (used by the M2.6 parts while they are prepared) ---------------------------------------------

        /// <summary>Fallback switch: false leaves the orders, Armoured Fist and Aimed Shot without a hint, as in M2.6: no computer player
        /// uses them, and human players get no auto-cast toggle for them.</summary>
        internal static bool AiHints = true;

        /// <summary>The vanilla hint that tells the auto-ability system when to use an ability; null: never. Auto-cast is off for a human
        /// slot until the player switches it on (IsAbilityAbleToAutoExecuteForBattleSlot 00913040). Never throws.</summary>
        private static Code.Data.Abilities.AutoAbilityInfoData AiHint(string id)
        {
            if (!AiHints || id == null) return null;
            var h = TryGet<Code.Data.Abilities.AutoAbilityInfoData>(id);
            if (h == null) Plugin.Logger.LogError($"AI hint {id} is not in this build: computer players will not use the abilities that ask for it");
            return h;
        }

        // ---- entry ------------------------------------------------------------------------------------------------

        /// <summary>The last step of Inject. Prepares and validates everything, then registers it; never throws.</summary>
        private static void AddAi()
        {
            if (!AiOn)
            {
                Plugin.Logger.LogInfo("Imperial Guard computer player: off (General.GuardAi = false); only a human can play the Guard");
                return;
            }
            try
            {
                Check(AiHooked, "its hook is not installed");
                Check(!AiFailForTest, "[Test] M3FailAi");
                string vanilla = VanillaAiPrint();
                var c = PrepareAi();
                CheckVanilla(vanilla, VanillaAiPrint(), "computer player data");
                RegisterAi(c);
                CheckVanilla(vanilla, VanillaAiPrint(), "computer player data (registered)");
                _ai = c;
                AiReady = true;
                Plugin.Logger.LogInfo($"Imperial Guard computer player ready: {AiPhaseCount} phases, compositions [{string.Join(", ", c.Comps.ConvertAll(x => x.Id.Substring(9)))}], " +
                                      $"builds [{string.Join(", ", AiBuildOrder)}], {c.Plots.Count} plot rows");
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("Imperial Guard computer player could not be set up; only a human can play the Guard: " + e);
                return;
            }
            var problems = new List<string>();
            try { SelfTestAi(problems); }
            catch (Exception e) { problems.Add(e.Message); }
            if (problems.Count == 0) Plugin.Logger.LogInfo("Imperial Guard computer player self-test OK");
            else Plugin.Logger.LogError("Imperial Guard computer player self-test: " + string.Join("; ", problems));
        }

        // ---- prepare (nothing registered yet; throws) ----------------------------------------------------------------

        private static AiContent PrepareAi()
        {
            var c = new AiContent { Comps = AiComps() };
            var source = Get<GamePhaseSetupData>(PhaseSetupSource);
            var adm = PhasesOf(source.GamePhasesADM);
            // all 28 vanilla phases carry the identifier "UltraEarlyGameSPM", so they are taken by reference; the AdMech's first one
            // has the fewest lists to refill
            var donor = adm[0];
            Check(donor != null && donor.ArmyCompositions?.Count > 0 && donor.ArmyCompositions[0].CompositionData != null, PhaseSetupSource + " changed shape");
            string compDonor = donor.ArmyCompositions[0].CompositionData._identifier;
            foreach (var x in c.Comps) x.Data = AiCompData(x, compDonor);
            c.Units = AiUnitSettingsData(out c.VanillaUnits);
            for (int i = 0; i < AiPhaseCount; i++) c.Phases[i] = AiPhaseData(i, donor, adm[i]?.DifficultySettings, c);

            var s = c.Setup = Copy<GamePhaseSetupData>(PhaseSetupSource, AiPhaseSetup);
            s._isModified = false;
            s.SimulationData = new GamePhaseSetupSimulationData();
            // the Ork place: a Guard blackboard reads Ork from its first update on (IgAiHook). The getter returns a boxed copy of the
            // struct, so it is written back and read again
            var g = s.GamePhasesORK;
            g.UltraEarlyGame = c.Phases[0];
            g.EarlyGame = c.Phases[1];
            g.EarlyMidGame = c.Phases[2];
            g.MidGame = c.Phases[3];
            g.LateMidGame = c.Phases[4];
            g.LateGame = c.Phases[5];
            g.EndGame = c.Phases[6];
            s.GamePhasesORK = g;
            var back = PhasesOf(s.GamePhasesORK);
            for (int i = 0; i < AiPhaseCount; i++) Check(back[i]?.Pointer == c.Phases[i].Pointer, $"{AiPhaseSetup}: phase {i + 1} did not read back");

            foreach (var (plot, structure, x, y) in AiPlots())
            {
                BaseTemplatePlotSimulationData p = null;
                Check(AbstractSimulationData<BaseTemplatePlotSimulationData>.TryGetEntry(plot, out p) && p?.Structures != null && p.Structures.Count > 0, plot + ": no structures");
                Check(CountGuardRows(p.Structures) == 0, plot + " already lists a Guard structure");
                Get<StructureData>(structure);   // throws when it is not registered: the game logs an error per plot for such a row
                c.Plots.Add(new AiPlotRow
                {
                    Plot = plot, List = p.Structures,
                    Row = new BaseTemplatePlotStructureSimulationData { StructureIdentifier = structure, Offset = new Vector2(x, y), Orientation = 0f },
                });
            }
            ValidateAi(c);
            return c;
        }

        private static GamePhaseData[] PhasesOf(GamePhaseSetup g) =>
            new[] { g.UltraEarlyGame, g.EarlyGame, g.EarlyMidGame, g.MidGame, g.LateMidGame, g.LateGame, g.EndGame };

        /// <summary>The clone's own list, emptied (a new one if it came back null). Throws if Instantiate left it shared with the donor
        /// (D16).</summary>
        private static Il2CppSystem.Collections.Generic.List<T> Emptied<T>(Il2CppSystem.Collections.Generic.List<T> mine,
            Il2CppSystem.Collections.Generic.List<T> donor, string what)
        {
            Check(!SameObject(mine, donor), what + " is shared with vanilla");
            if (mine == null) return new Il2CppSystem.Collections.Generic.List<T>();
            mine.Clear();
            return mine;
        }

        private static CompData AiCompData(AiComp x, string donorId)
        {
            var d = Copy<CompData>(donorId, x.Id);
            d._isModified = false;
            d.SimulationData = new CompSim();
            d.Tier = x.Tier;
            var l = d.Composition = Emptied(d.Composition, Get<CompData>(donorId).Composition, x.Id + ": item list");
            foreach (var (unit, count, priority) in x.Items)
            {
                Check(Buildable.Contains(unit), $"{x.Id}: the Guard does not build {unit}");
                var u = Get<UnitData>(unit);
                // a struct with a reference: the interop's generic Add would store the box, IList.Add unboxes it (as SpawnHq)
                l.System_Collections_IList_Add(new CompItem { Unit = u, Count = count, Priority = priority });
                var back = l[l.Count - 1];
                Check(back.Unit?.Pointer == u.Pointer && back.Count == count && back.Priority == priority, $"{x.Id}: {unit} did not read back");
            }
            return d;
        }

        /// <summary>The vanilla unit settings plus the Enginseer, with the datasmith's row: no attacks, no scouting, build first.
        /// Without a row a unit gets the soldier defaults (TryGetUnitSettings 036288C0) and the builders join the attacks.</summary>
        private static UnitSettingsData AiUnitSettingsData(out int vanillaUnits)
        {
            var source = Get<UnitSettingsData>(UnitSettingsSource);
            var d = Copy<UnitSettingsData>(UnitSettingsSource, AiUnitSettings);
            d._isModified = false;
            d.SimulationData = new UnitSettingsSim();
            Check(d.Units != null && !SameObject(d.Units, source.Units), AiUnitSettings + ": unit list missing or shared with vanilla");
            int vanillaRows = d.Units.Count;
            UnitSettings row = null;
            // build 7153 lists the Void Dragon twice (19 rows, 18 units); the conversion (00EC43D0) overwrites by unit id
            var known = new HashSet<string>();
            for (int i = 0; i < vanillaRows; i++)
            {
                var r = d.Units[i];   // a boxed copy
                if (r.Unit == null) continue;
                known.Add(r.Unit._identifier);
                if (row == null && r.Unit._identifier == BuilderSource) row = r;
            }
            vanillaUnits = known.Count;
            Check(row != null && row.OverrideBehaviourUtility && row.BehaviourUtility.Attack == 0f && row.BehaviourUtility.Scout == 0f && row.BehaviourUtility.Build > 0f,
                $"{UnitSettingsSource}: no builder row for {BuilderSource}");
            var enginseer = Get<UnitData>(Enginseer);
            row.Unit = enginseer;     // the copy only
            d.Units.System_Collections_IList_Add(row);
            var back = d.Units[d.Units.Count - 1];
            Check(d.Units.Count == vanillaRows + 1 && back.Unit?.Pointer == enginseer.Pointer && back.OverrideBehaviourUtility && back.BehaviourUtility.Attack == 0f
                  && back.BehaviourUtility.Build == row.BehaviourUtility.Build, AiUnitSettings + ": the Enginseer's row did not read back");
            return d;
        }

        private static GamePhaseData AiPhaseData(int i, GamePhaseData donor, GamePhaseDifficultySettings difficulty, AiContent c)
        {
            var row = AiPhases[i];
            Check(difficulty != null, row.Id + ": no AdMech difficulty settings");
            var p = Object.Instantiate(donor.Cast<Object>()).Cast<GamePhaseData>();
            p.name = row.Id;
            p.hideFlags = HideFlags.DontUnloadUnusedAsset;
            p.Identifier = row.Id;                             // for the game's log lines; a phase is linked by reference, never registered
            p._isModified = false;                             // Init() converts it when the setup registers (00EC3B70)
            p.SimulationData = new GamePhaseSimulationData();  // the conversion (00EC1070) never clears FortificationToDesiredCount
            // the AdMech's own object, read only: attack caution, what stays in the bank, attack limits, the Very Hard income buff
            p.DifficultySettings = difficulty;

            p.RequiredArmyCount = row.RequiredCount;
            p.DesiredArmyCount = row.DesiredCount;
            p.RequiredArmyStrength = row.RequiredStrength;
            p.DesiredArmyStrength = row.DesiredStrength;
            p.RequiredIncome = Income(Emptied(p.RequiredIncome, donor.RequiredIncome, row.Id + ": required income"), row.RequiredReq, row.RequiredPow);
            p.TargetIncome = Income(Emptied(p.TargetIncome, donor.TargetIncome, row.Id + ": target income"), row.TargetReq, row.TargetPow);
            p.RequiredNoosphereLevel = 0;
            p.TargetNoosphereLevel = 0;
            p.BuilderUnit = Get<UnitData>(Enginseer);
            p.PurchaseHero = row.Hero;                         // the slot's first hero, 180 s after the start or his death (donor value)
            p.AllowActiveBaseAttack = row.BaseAttack;
            p.DefendBaseUtility = row.DefendBase;
            p.DefendResourcePointUtility = row.DefendPoint;
            p.DefendFrontlineUtility = row.DefendFront;
            p.SecondaryProductionBuildingUtility = 0f;

            var comps = p.ArmyCompositions = Emptied(p.ArmyCompositions, donor.ArmyCompositions, row.Id + ": compositions");
            foreach (var x in c.Comps)
            {
                if (x.Weights[i] <= 0f) continue;              // the game reads weight 0 as 1: leave it out instead
                comps.System_Collections_IList_Add(new PhaseComp { CompositionData = x.Data, RandomWeight = x.Weights[i] });
                var back = comps[comps.Count - 1];
                Check(back.CompositionData?.Pointer == x.Data.Pointer && back.RandomWeight == x.Weights[i], $"{row.Id}: {x.Id} did not read back");
            }

            var order = AiBuildOrder;
            var buildings = p.DesiredProductionStructures = Emptied(p.DesiredProductionStructures, donor.DesiredProductionStructures, row.Id + ": buildings");
            for (int k = 0; k < Math.Min(row.Buildings, order.Length); k++) buildings.Add(Get<StructureData>(order[k]));

            var forts = p.DesiredCountPerFortification = Emptied(p.DesiredCountPerFortification, donor.DesiredCountPerFortification, row.Id + ": fortifications");
            foreach (var (id, counts) in AiForts())
            {
                var s = Get<StructureData>(id);
                forts.System_Collections_IList_Add(new StructureTypeCount { Structure = s, Count = counts[i] });
                var back = forts[forts.Count - 1];
                Check(back.Structure?.Pointer == s.Pointer && back.Count == counts[i], $"{row.Id}: {id} did not read back");
            }

            // one infantry weapon only: with two in the list a full slot always offers the other one, and the AI keeps swapping. It must not cost
            // power: the AI saves for its most wanted purchase and buys nothing meanwhile (plasma guns for 5 power left 2000 requisition unspent).
            // The Commander's upgrade does cost some, but phase 4 has the income for it and he buys it once
            var upgrades = p.RequiredUnitUpgrades = Emptied(p.RequiredUnitUpgrades, donor.RequiredUnitUpgrades, row.Id + ": unit upgrades");
            if (WargearReady) upgrades.Add(Get<UpgradeData>(WeaponUpgrade(AiWeapon)));
            if (CommanderWargearReady) upgrades.Add(Get<UpgradeData>(UpgCmdPlasma));
            p.DesiredUnitUpgradeCount = upgrades.Count > 0 ? row.Upgrades : 0;

            // capture-point upgrades: how fast a price turns them down (seconds of income); both structs are plain, so Add is safe
            var res = p.ResourceUpgradeSettings = Emptied(p.ResourceUpgradeSettings, donor.ResourceUpgradeSettings, row.Id + ": resource upgrades");
            res.Add(new ResourceUpgradePurchaseSettings { ResourceType = ResourceType.Power, BaseUtility = 1f, TimeToAffordHalfUtility = i == 0 ? 30f : 40f, TimeToAffordFlatness = 3f });
            res.Add(new ResourceUpgradePurchaseSettings { ResourceType = ResourceType.Requisition, BaseUtility = 1f, TimeToAffordHalfUtility = 40f, TimeToAffordFlatness = 3f });
            return p;
        }

        private static Il2CppSystem.Collections.Generic.List<ResourceCost> Income(Il2CppSystem.Collections.Generic.List<ResourceCost> l, float req, float pow)
        {
            if (req > 0f) l.Add(new ResourceCost(ResourceType.Requisition, req));
            if (pow > 0f) l.Add(new ResourceCost(ResourceType.Power, pow));
            return l;
        }

        // ---- validation (throws) ---------------------------------------------------------------------------------------

        private static void ValidateAi(AiContent c)
        {
            Check(Array.TrueForAll(AiPhases, r => r != null) && AiPhases.Length == AiPhaseCount, "phase table");
            for (int i = 1; i < AiPhaseCount; i++)
                Check(AiPhases[i].RequiredStrength == AiPhases[i - 1].DesiredStrength && AiPhases[i].RequiredCount == AiPhases[i - 1].DesiredCount,
                    $"{AiPhases[i].Id}: its required army is not the desired army of the phase before");   // else a phase gets skipped
            for (int i = 0; i < AiPhaseCount; i++)
            {
                var p = c.Phases[i];
                int now = 0;
                foreach (var x in c.Comps) if (x.Weights[i] > 0f && x.Tier == CompTier.Tier1) now++;
                Check(now > 0, p.name + ": no tier 1 composition");   // the only ones that never need a second building
                // taken over from the donor as they are; the conversion (00EC1070) walks through all five lists without a null check
                Check(p.DesiredBuildingUpgrades != null && p.ReserveCompositions != null && p.DesiredUnitsToResurrect != null && p.DesiredCountPerProductionStructure != null
                      && p.OptionalUnitUpgrades != null, p.name + ": the clone lost a list");
                Check(p.DesiredBuildingUpgrades.Count == 0 && p.ReserveCompositions.Count == 0 && p.DesiredUnitsToResurrect.Count == 0
                      && p.DesiredCountPerProductionStructure.Count == 0 && p.OptionalUnitUpgrades.Count == 0 && p.HeroPurchaseCooldown == 180f
                      && p.OptionalUnitUpgradesUpkeepRatio == 1f && p.MinimumArmyCountForReserve == 0, p.name + ": a value taken over from the donor changed");
                Check(p.DesiredCountPerFortification.Count == AiForts().Count, p.name + ": fortification counts");
            }
            foreach (var r in c.Plots)
                Check(r.Plot != PlotForts || AiForts().Exists(f => f.Id == r.Row.StructureIdentifier), $"{r.Row.StructureIdentifier} is on a plot without a count");
        }

        /// <summary>What this part reads of the vanilla AI data (before and after).</summary>
        private static string VanillaAiPrint()
        {
            var sb = new StringBuilder();
            var s = Get<GamePhaseSetupData>(PhaseSetupSource);
            foreach (var (name, g) in new[] { ("spm", s.GamePhasesSPM), ("ork", s.GamePhasesORK), ("nec", s.GamePhasesNEC), ("adm", s.GamePhasesADM) })
                foreach (var p in PhasesOf(g))
                    sb.Append(name).Append(':').Append(p.Pointer.ToInt64()).Append('/').Append(p.name).Append('/').Append(p.BuilderUnit?._identifier).Append('/')
                      .Append(p.RequiredArmyStrength).Append('/').Append(p.DesiredArmyStrength).Append('/').Append(p.TargetIncome?.Count).Append('/')
                      .Append(p.RequiredIncome?.Count).Append('/').Append(p.ArmyCompositions?.Count).Append('/').Append(p.DesiredProductionStructures?.Count).Append('/')
                      .Append(p.DesiredCountPerFortification?.Count).Append('/').Append(p.RequiredUnitUpgrades?.Count).Append('/').Append(p.ResourceUpgradeSettings?.Count)
                      .Append('/').Append(p.DifficultySettings?.Pointer.ToInt64()).Append('/').Append(p.SimulationData?.BuilderUnitIdentifier).Append('/')
                      .Append(p.SimulationData?.UnitWhitelist?.Count).Append('\n');
            var us = Get<UnitSettingsData>(UnitSettingsSource);
            sb.Append("units:").Append(us.Units?.Count).Append('/').Append(us.SimulationData?.IdentifierToUnitSettings?.Count);
            foreach (var plot in new[] { PlotBuildings, PlotForts })
            {
                BaseTemplatePlotSimulationData p = null;
                AbstractSimulationData<BaseTemplatePlotSimulationData>.TryGetEntry(plot, out p);
                sb.Append('\n').Append(plot).Append(':').Append(p?.Structures?.Count);
            }
            return sb.ToString();
        }

        // ---- register and check (throws; whatever got registered then stays unused: no vanilla object names it) -----------

        private static void RegisterAi(AiContent c)
        {
            foreach (var x in c.Comps)
            {
                Register(x.Data);
                CompSim s = null;
                Check(AbstractSimulationData<CompSim>.TryGetEntry(x.Id, out s) && s != null && s.Tier == x.Tier && s.CompositionItems?.Count == x.Items.Length, x.Id + ": simulation data");
                for (int i = 0; i < x.Items.Length; i++)
                {
                    var item = s.CompositionItems[i];
                    Check(item.UnitIdentifier == x.Items[i].Unit && item.Count == x.Items[i].Count && item.Priority == x.Items[i].Priority,
                        $"{x.Id}: simulation item {i} is {item.UnitIdentifier} x {item.Count}, priority {item.Priority}");
                }
            }
            Register(c.Units);
            var settings = c.Units.SimulationData.IdentifierToUnitSettings;
            Check(settings.ContainsKey(Enginseer), AiUnitSettings + ": no row for the Enginseer");
            Check(settings.Count == c.VanillaUnits + 1, $"{AiUnitSettings}: {settings.Count} units, expected {c.VanillaUnits} + 1");
            Register(c.Setup);   // converts the seven phases
            for (int i = 0; i < AiPhaseCount; i++) CheckPhaseSim(c, i);
        }

        /// <summary>What the game made of a phase: no AdMech value may be left.</summary>
        private static void CheckPhaseSim(AiContent c, int i)
        {
            var row = AiPhases[i];
            var s = c.Phases[i].SimulationData;
            Check(c.Phases[i]._isModified, row.Id + " was not converted: the setup does not hold it");
            Check(s.BuilderUnitIdentifier == Enginseer && s.MinimumArmyStrength == row.RequiredStrength && s.DesiredArmyStrength == row.DesiredStrength
                  && s.MinimumArmyCount == row.RequiredCount && s.DesiredArmyCount == row.DesiredCount && s.RequiredNoosphereLevel == 0,
                $"{row.Id}: builder {s.BuilderUnitIdentifier}, army {s.MinimumArmyCount}/{s.DesiredArmyCount}, {s.MinimumArmyStrength}/{s.DesiredArmyStrength}");
            var listed = c.Comps.FindAll(x => x.Weights[i] > 0f);
            var units = new HashSet<string>();
            var tier = CompTier.Tier1;
            foreach (var x in listed)
            {
                if (x.Tier > tier) tier = x.Tier;
                foreach (var item in x.Items) units.Add(item.Unit);
            }
            var whitelist = ListOf(s.UnitWhitelist);
            Check(s.ArmyCompositions?.Count == listed.Count && units.SetEquals(whitelist) && whitelist.Count == units.Count && s.MaxCompositionTier == tier,
                $"{row.Id}: {s.ArmyCompositions?.Count} compositions, units [{string.Join(", ", whitelist)}], tier {s.MaxCompositionTier}");
            var order = new List<string>(AiBuildOrder);
            if (order.Count > row.Buildings) order.RemoveRange(row.Buildings, order.Count - row.Buildings);
            Check(string.Join(",", ListOf(s.DesiredProductionStructures)) == string.Join(",", order), $"{row.Id}: builds [{string.Join(", ", ListOf(s.DesiredProductionStructures))}]");
            Check(s.FortificationToDesiredCount?.Count == AiForts().Count, $"{row.Id}: {s.FortificationToDesiredCount?.Count} fortification counts");
            foreach (var (id, counts) in AiForts())
                Check(s.FortificationToDesiredCount.ContainsKey(id) && s.FortificationToDesiredCount[id] == counts[i], $"{row.Id}: no count for {id} (it would be built without limit)");
            Check(s.DesiredBuildingUpgrades?.Count == 0 && s.ReserveUnitWhitelist?.Count == 0 && s.DifficultySettings?.Count == 5,
                $"{row.Id}: {s.DesiredBuildingUpgrades?.Count} building upgrades, {s.ReserveUnitWhitelist?.Count} reserve units, {s.DifficultySettings?.Count} difficulties");
        }

        // ---- per match ---------------------------------------------------------------------------------------------------

        /// <summary>Adds (on) or removes (off) the Guard rows in the plot lists, by object identity as Shared.Apply, always in the same
        /// order at the end of the list. Off at every start, on only when a computer player has the Guard. The only reader is
        /// PurchaseScheduler.SetupTemplate (03677100), which skips rows of another faction. Never throws.</summary>
        internal static void ArmAi(bool on)
        {
            if (_ai == null) return;
            int changed = 0;
            try
            {
                foreach (var r in _ai.Plots)
                {
                    int at = -1;
                    for (int i = 0; i < r.List.Count && at < 0; i++) if (r.List[i] != null && r.List[i].Pointer == r.Row.Pointer) at = i;
                    if (on && at < 0) { r.List.Add(r.Row); changed++; }   // a class list: generic Add is safe
                    else if (!on && at >= 0) { r.List.RemoveAt(at); changed++; }
                }
                if (changed > 0) Plugin.Logger.LogInfo($"Imperial Guard building plots {(on ? "on" : "off")}: {PlotPrint()}");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Imperial Guard building plots {(on ? "on" : "off")} failed after {changed} changes: " + e); }
        }

        /// <summary>"plot_buildings 22 (4 Guard), plot_fortifications 12 (2 Guard)"; for the log and the test plan.</summary>
        internal static string PlotPrint()
        {
            var parts = new List<string>();
            foreach (var plot in new[] { PlotBuildings, PlotForts })
            {
                BaseTemplatePlotSimulationData p = null;
                AbstractSimulationData<BaseTemplatePlotSimulationData>.TryGetEntry(plot, out p);
                parts.Add($"{plot} {p?.Structures?.Count} ({(p?.Structures == null ? -1 : CountGuardRows(p.Structures))} Guard)");
            }
            return string.Join(", ", parts);
        }

        /// <summary>How many Guard structures every plot of this kind must offer a computer player; for the test plan.</summary>
        internal static int AiRowsOn(string plot) => _ai == null ? 0 : _ai.Plots.FindAll(r => r.Plot == plot).Count;

        private static int CountGuardRows(Il2CppSystem.Collections.Generic.List<BaseTemplatePlotStructureSimulationData> l)
        {
            int n = 0;
            for (int i = 0; i < l.Count; i++) if (l[i]?.StructureIdentifier?.StartsWith("bdg_imp_") == true) n++;
            return n;
        }

        // ---- self-test after registration (non-fatal) ---------------------------------------------------------------------

        private static void SelfTestAi(List<string> problems)
        {
            GamePhaseSetupSimulationData s = null;
            if (!AbstractSimulationData<GamePhaseSetupSimulationData>.TryGetEntry(AiPhaseSetup, out s) || s == null) { problems.Add(AiPhaseSetup + " has no simulation data"); return; }
            var own = s.GamePhasesPerFaction[F.Ork];   // the key the blackboard asks for
            if (own.Count != AiPhaseCount) problems.Add($"{AiPhaseSetup}: {own.Count} phases");
            for (int i = 0; i < AiPhaseCount; i++)
                if (own[(GamePhaseType)i]?.Pointer != _ai.Phases[i].SimulationData.Pointer) problems.Add($"{AiPhaseSetup}: phase {i + 1} is not the Guard's");
            var row = _ai.Units.SimulationData.IdentifierToUnitSettings[Enginseer];
            if (!row.OverrideBehaviourUtility || row.BehaviourUtility.Attack != 0f || row.BehaviourUtility.Build <= 0f)
                problems.Add($"{Enginseer}: attack {row.BehaviourUtility.Attack}, build {row.BehaviourUtility.Build}");
            foreach (var con in new[] { (Barracks, ConBarracks), (TacticaControl, ConTacticaControl), (MechCommand, ConMechCommand), (ArmCommand, ConArmCommand),
                                        (Tarantula, ConTarantula), (BatteryBuilt, ConBattery) })
                if (_ai.Plots.Exists(r => r.Row.StructureIdentifier == con.Item1) && !Constructions.Contains(con.Item2))
                    problems.Add(con.Item2 + " is not on the Guard's construction list: the build queue would stop there");
            if (CountGuardRows(_ai.Plots[0].List) != 0) problems.Add("Guard plot rows are on at boot");
        }
    }
}
