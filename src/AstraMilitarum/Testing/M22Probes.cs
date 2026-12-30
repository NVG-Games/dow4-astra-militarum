// M2.2 test plan ("m22"): tiers (Tactica Control, Mechanized and Armoured Command), the research, the vehicles.
// Developer test helpers (off unless the [Test] config asks for them). Game calls checked against build 7087.
using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Logging;
using KingArt.BattleLib;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Conditions;
using KingArt.BattleLib.Construction;
using KingArt.BattleLib.Control.Commands;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Research;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Systems;
using Vectrics;
using AstraMilitarum.Guard;
using IlList = Il2CppSystem.Collections.Generic.List<int>;

namespace AstraMilitarum.Testing
{
    /// <summary>
    /// Runs in the battle after the m1 lobby flow, slot 1 (the local Guard player) on
    /// HiveCity_Manufactorum_HiveCity_Skirmish_2P_02_reduced10. Every expectation logs "[M22] PASS: ..." or
    /// "[M22] FAILED: ...". Construction gates are UI locks the simulation does not enforce, so the plan checks their
    /// validity rather than refused requests. Two refused requests are tested: the T3 research without its building, and
    /// a third Rogal Dorn (unit options are enforced since build 7153, StartProductionAction 0320C200). Requests go out
    /// at least a second apart: each tick runs the start actions before AddResourceAction.
    /// </summary>
    internal static class M22Test
    {
        internal static ManualLogSource Log;
        /// <summary>The plan has ended and logged its summary (TestDriver's QuitAfterScreenshots waits for it).</summary>
        internal static bool Done;
        private const int Slot = 1;
        // Space Marine placement rows near slot 1's base (base template HC_MF_2P_01_BP_Template_01). Direction 0 is passed,
        // as in m21: Tactica Control (row rotation 90) and the Mechanized Command (180) face otherwise than in vanilla; the
        // simulation does not check placement (0326D720), so judge a clean vehicle exit only by eye.
        private static readonly Vector2D BarracksAt = new Vector2D(-229.9f, -46.2f);  // plot 2, production1 row
        private static readonly Vector2D TacticaAt = new Vector2D(-309.9f, -117.1f);  // plot 3, researchcenter row
        private static readonly Vector2D MechAt = new Vector2D(-229.9677f, -137.8f);  // plot 1, production3 row
        private static readonly Vector2D ArmAt = new Vector2D(-103.7f, -33.3f);       // plot 12, production2 row
        /// <summary>The Enginseer's panel: the one order the content builds it in (M2.5, IgContent.PanelOrder via ExpectedPanel).</summary>
        private static string[] EnginseerOptions => IgContent.ExpectedPanel().ToArray();
        /// <summary>ProductionOptionModel.BuildTime is in simulation ticks (the 12 s Cadian option logs as 192 in m21).</summary>
        private const float TicksPerSecond = 16f;
        /// <summary>The end checks run then even if an earlier event never came.</summary>
        private const float GiveUpAt = 800f;
        /// <summary>
        /// Gate checks wait this long after their event. A gate's validity is cached and refreshed once per tick by
        /// ConditionSystem.UpdateConditions (Battle.ComputeTick +0x2E93; IsGlobalConditionValid 03278890 only reads the
        /// cached byte). Research finishes later in the same tick (ResearchSystem.Plan +0x3BE0 -> FinishResearch), so a
        /// check in the first frame that sees it researched reads the value from before. Structure phases change earlier
        /// (StructureSystem.Plan +0x2679), but every event-triggered check waits the same, 16 ticks [V order, I timing].
        /// </summary>
        private const float GateDelay = 1f;

        private static int _step, _enginseer = -1, _barracks = -1, _tactica = -1, _mech = -1, _arm = -1, _passed, _failed;
        private static float _t, _nextLog, _nextScan, _nextKill;
        private static int _orkHqs = -1;
        /// <summary>Ork units closer than this to any Guard structure are killed (one request each). A bulk
        /// RequestKillEntitiesForBattleSlot(Unit, 2) every 20 s coincided with the Ork HQ's loss and the match's end at
        /// 90 s in the first full run (a unit still spawning at the HQ was among the targets) [I].</summary>
        private const float RaidRadius = 70f;
        private static List<Chain> _chains;
        // resources before a request whose payment is checked; other chains wait meanwhile, so they spend nothing
        private static float _requisition, _power, _quietUntil = -1;
        private static Chain _current, _quietOwner;
        // Cadian training time at the barracks, before and after Drill Sergeants
        private static int _cadianRound, _cadianBaseline;
        private static float _cadianSince = -1, _firstCadians = -1;

        internal static void Step(float t)
        {
            _t = t;
            if (Done) return;
            try
            {
                if (_step >= 2)
                {
                    if (BattleEnded(t)) return;
                    // the Ork AI's units would attack the base and the test units
                    if (t >= _nextKill) { _nextKill = t + 5f; KillRaiders(); }
                }
                switch (_step)
                {
                    case 0:
                        if (t < 3f) return;
                        if (Setup()) _step = 1;
                        else Finish();
                        return;
                    case 1:
                        if (t < 8f) return;
                        Log.LogInfo("[M22] adding 6000 requisition and 1200 power");
                        Cheats.AddResource(ResourceType.Requisition, 6000f);
                        Cheats.AddResource(ResourceType.Power, 1200f);
                        _nextKill = t + 5f;
                        _orkHqs = OrkHqs();
                        Log.LogInfo($"[M22] Ork HQs at the start: {_orkHqs}");
                        _step = 2;
                        return;
                    case 2:
                        if (t < 10f) return;
                        if (!SelectEnginseer()) { Finish(); return; }
                        _step = 3;
                        return;
                    case 3:
                        if (t < 11f) return;
                        Construct(IgContent.ConBarracks, BarracksAt, false);
                        _step = 4;
                        return;
                    case 4:
                        if (t < 12f) return;
                        Construct(IgContent.ConTacticaControl, TacticaAt, true);
                        _chains = Chains();
                        _step = 5;
                        return;
                    case 5:
                        if (t >= _nextScan) { _nextScan = t + 1f; FindBuildings(); }
                        if (t >= _nextLog && t < 600f) { _nextLog = t + 3f; LogBuild(t); }
                        WatchCadians(t);
                        foreach (var chain in _chains) chain.Tick(t);
                        return;
                }
            }
            catch (Exception e)
            {
                Expect(false, $"step {_step} threw: {e}");
                Finish();
            }
        }

        private static void Expect(bool ok, string what)
        {
            if (ok) { _passed++; Log.LogInfo("[M22] PASS: " + what); }
            else { _failed++; Log.LogError("[M22] FAILED: " + what); }
        }

        /// <summary>Logs the summary, once; from then on the plan does nothing (no kills, no second summary).</summary>
        private static void Finish()
        {
            if (Done) return;
            Log.LogInfo($"[M22] done: {_passed} passed, {_failed} failed");
            Done = true;
        }

        /// <summary>Ends the plan from outside (TestDriver.AbortPlan); reads nothing of the battle.</summary>
        internal static void Abort(string why)
        {
            if (Done) return;
            Expect(false, why);
            Finish();
        }

        // ---- the events -------------------------------------------------------------------------------------

        private static (float, Action) After(float seconds, Action act) => (seconds, act);

        private static List<Chain> Chains()
        {
            var slot = (BattleSlotId)Slot;
            var rs = Battle.ResearchSystem;
            var sentinel = new Chain("Scout Sentinel spawned", () => Units(IgContent.Sentinel).Count > 0,
                After(1f, CheckSentinel));
            var dorns = new Chain("2 Rogal Dorns spawned", () => Units(IgContent.RogalDorn).Count >= 2,
                After(1f, () =>
                {
                    foreach (int dorn in Units(IgContent.RogalDorn))
                    {
                        bool known = Stats(dorn, out float armour, out float health);
                        Expect(known && Near(health, IgContent.DornHp) && Near(armour, 9f), $"Rogal Dorn #{dorn}: max health {health}, armour {armour} (expected {IgContent.DornHp}, 9)");
                    }
                    ExpectLimit("2 Rogal Dorns alive", open: false);
                    int first = Units(IgContent.RogalDorn)[0];
                    Log.LogInfo($"[M22] killing Rogal Dorn #{first}");
                    Battle.Instance.RequestKillEntity(EntityType.Unit, first);
                }),
                After(3f, () => ExpectLimit("1 Rogal Dorn alive after the kill", open: true)));
            return new List<Chain>
            {
                new Chain("Infantry Command finished", () => Finished(_barracks),
                    After(0f, () => { LogBuildTime(_barracks, IgContent.Cadians, "before Drill Sergeants"); QueueCadians(1); }),
                    After(1f, () => StartResearch(_barracks, IgContent.ResDrill, quiet: false)),
                    After(2f, () => Expect(rs.IsResearching(slot, IgContent.ResDrill), $"{IgContent.ResDrill} researching at the Infantry Command"))),
                new Chain("Drill Sergeants researched", () => rs.IsResearched(slot, IgContent.ResDrill),
                    // a second later, so the research's build-time buff is surely active for the measured squad [I]
                    After(1f, () => { LogBuildTime(_barracks, IgContent.Cadians, "after Drill Sergeants"); QueueCadians(2); }),
                    After(1f, () => StartResearch(_barracks, IgContent.ResFlak, quiet: false)),
                    After(2f, () => Expect(rs.IsResearching(slot, IgContent.ResFlak), $"{IgContent.ResFlak} researching at the Infantry Command"))),
                new Chain("Flak Armour researched", () => rs.IsResearched(slot, IgContent.ResFlak),
                    After(2f, () => CheckArmour(3f, 2f, "after Flak Armour"))),
                new Chain("Tactica Control finished", () => Finished(_tactica),
                    After(GateDelay, () =>
                    {
                        var g = ConGate(IgContent.ConMechCommand);
                        Expect(g.Has && g.All, $"T2 gate on {IgContent.ConMechCommand} open with Tactica Control: {g.Text}");
                        // negative test: the research needs a finished Mechanized Command, which the simulation checks
                        StartResearch(_tactica, IgContent.ResArmoured, quiet: true);
                    }),
                    After(3f, () =>
                    {
                        Expect(!rs.IsResearching(slot, IgContent.ResArmoured) && !rs.IsResearched(slot, IgContent.ResArmoured),
                            $"{IgContent.ResArmoured} refused without a Mechanized Command");
                        ExpectPaid($"refused {IgContent.ResArmoured}", false, 250f, 75f);
                        SelectEnginseer();
                    }),
                    After(1f, () => Construct(IgContent.ConMechCommand, MechAt, false))),
                new Chain("Mechanized Command finished", () => Finished(_mech),
                    After(GateDelay, () =>
                    {
                        Expect(rs.CanBeResearched(slot, IgContent.ResArmoured), $"{IgContent.ResArmoured} can be researched with a Mechanized Command");
                        StartResearch(_tactica, IgContent.ResArmoured, quiet: true);
                    }),
                    After(2f, () =>
                    {
                        Expect(rs.IsResearching(slot, IgContent.ResArmoured), $"{IgContent.ResArmoured} researching at Tactica Control");
                        ExpectPaid(IgContent.ResArmoured, true, 250f, 75f);
                    }),
                    After(1f, () =>
                    {
                        CheckOption(_mech, IgContent.Sentinel, 22f, IgContent.SentinelPrice.Req, IgContent.SentinelPrice.Pow);
                        var g = OptionGate(_mech, IgContent.Sentinel);
                        Expect(g.Has && g.All && g.Count == 1, $"Sentinel option open with Tactica Control: {g.Text}");
                        ProductionProbe.LogAndQueueAt(Log, Slot, _mech, IgContent.Sentinel);
                    })),
                sentinel,
                new Chain("Armoured Regiment Mobilisation researched", () => rs.IsResearched(slot, IgContent.ResArmoured),
                    // research finishes in ResearchSystem.Plan, after UpdateConditions of the same tick: right away the
                    // gate would still read the value from before the research
                    After(GateDelay, () =>
                    {
                        var g = ConGate(IgContent.ConArmCommand);
                        Expect(g.Has && g.All, $"T3 gate on {IgContent.ConArmCommand} open after the research: {g.Text}");
                        SelectEnginseer();
                    }),
                    After(1f, () => Construct(IgContent.ConArmCommand, ArmAt, false))),
                new Chain("Armoured Command finished", () => Finished(_arm),
                    After(GateDelay, () =>
                    {
                        CheckOption(_arm, IgContent.RogalDorn, 45f, IgContent.DornPrice.Req, IgContent.DornPrice.Pow);
                        var g = OptionGate(_arm, IgContent.RogalDorn);
                        Expect(g.Has && g.All && g.Count == 2 && g.Name(0).StartsWith("HasResearchFulfilled") && g.Name(1).StartsWith("HasUnitAmount"),
                            $"Rogal Dorn option open before queuing: {g.Text}");
                    }),
                    After(1f, () => ProductionProbe.LogAndQueueAt(Log, Slot, _arm, IgContent.RogalDorn)),
                    After(2f, () => ExpectLimit("1 Rogal Dorn queued", open: true)),
                    After(1f, () => ProductionProbe.LogAndQueueAt(Log, Slot, _arm, IgContent.RogalDorn)),
                    After(2f, () => ExpectLimit("2 Rogal Dorns queued", open: false)),
                    // a third, with the resources for it: only the limit can refuse it (up to 7087 the simulation accepted it)
                    After(1f, () =>
                    {
                        Snapshot(quiet: true);
                        ProductionProbe.LogAndQueueAt(Log, Slot, _arm, IgContent.RogalDorn);
                    }),
                    After(2f, () =>
                    {
                        int queued = Battle.ProductionSystem.GetUnitInProductionCountForBattleSlotWithIdentifier(slot, IgContent.RogalDorn);
                        Expect(queued == 2 && _requisition >= IgContent.DornPrice.Req && _power >= IgContent.DornPrice.Pow,
                            $"a third Rogal Dorn refused by the limit: {queued} in production (expected 2), {_requisition:F0} requisition and {_power:F0} power at the request");
                        ExpectPaid("refused third Rogal Dorn", false, IgContent.DornPrice.Req, IgContent.DornPrice.Pow);
                    })),
                dorns,
                new Chain(EndChain, () => StillOpen().Count == 0 || _t >= GiveUpAt,
                    After(1f, () =>
                    {
                        var open = StillOpen();
                        Expect(open.Count == 0, $"every event came before the end (t={_t:F0}s){(open.Count > 0 ? "; still open: " + string.Join(", ", open) : "")}");
                        if (_tactica < 0) return;
                        Log.LogInfo($"[M22] destroying Tactica Control #{_tactica}");
                        Battle.Instance.RequestKillEntity(EntityType.Structure, _tactica);
                    }),
                    After(3f, () =>
                    {
                        var mech = ConGate(IgContent.ConMechCommand);
                        Expect(mech.Has && !mech.All, $"T2 gate on {IgContent.ConMechCommand} closed again without Tactica Control: {mech.Text}");
                        var option = OptionGate(_mech, IgContent.Sentinel);
                        Expect(option.Has && !option.All, $"Sentinel option locked without Tactica Control: {option.Text}");
                        Expect(rs.IsResearched(slot, IgContent.ResArmoured), $"{IgContent.ResArmoured} stays researched");
                        var arm = ConGate(IgContent.ConArmCommand);
                        Expect(arm.Has && arm.All, $"T3 gate on {IgContent.ConArmCommand} stays open: {arm.Text}");
                        Finish();
                    })),
            };
        }

        private const string EndChain = "end";

        /// <summary>What the end still waits for: every other chain, and the Cadian squad being timed. A research that starts
        /// but never finishes would otherwise only leave its checks, and those of the chains after it, out of the summary.</summary>
        private static List<string> StillOpen()
        {
            var open = _chains.FindAll(c => !c.Done && c.Name != EndChain).ConvertAll(c => c.Name);
            if (_cadianSince >= 0) open.Add($"Cadians (round {_cadianRound})");
            return open;
        }

        /// <summary>A one-shot sequence: starts when its trigger holds, then runs each step the given seconds after the
        /// previous one (one step per poll).</summary>
        private sealed class Chain
        {
            internal readonly string Name;
            private readonly Func<bool> _trigger;
            private readonly (float Delay, Action Act)[] _steps;
            private int _next = -1;
            private float _at;

            internal Chain(string name, Func<bool> trigger, params (float, Action)[] steps)
            {
                Name = name;
                _trigger = trigger;
                _steps = steps;
            }

            internal bool Done => _next >= _steps.Length;

            internal void Tick(float t)
            {
                if (Done) return;
                if (_next < 0)
                {
                    if (!_trigger()) return;
                    Log.LogInfo($"[M22] t={t:F0}s {Name}");
                    _next = 0;
                    _at = t + _steps[0].Delay;
                }
                if (t < _at || (t < _quietUntil && _quietOwner != this)) return;
                _current = this;
                _steps[_next].Act();
                if (++_next < _steps.Length) _at = t + _steps[_next].Delay;
            }
        }

        // ---- setup ------------------------------------------------------------------------------------------

        private static bool Setup()
        {
            if (!IgContent.TiersReady)
            {
                Expect(false, "the M2.2 content is loaded (see 'Imperial Guard tiers (M2.2)' in the log)");
                return false;
            }
            var slot = (BattleSlotId)Slot;
            foreach (var id in IgContent.Constructions)
            {
                var m = ConOption(id);
                if (m == null) { Expect(false, $"the slot has construction option {id}"); continue; }
                var d = m._data;
                Log.LogInfo($"[M22] option {id}: status {m.Status}, provider {d?.Provider}, faction {d?.Faction}, structure {d?.StructureIdentifier}, " +
                            $"cost {Cost(m.BuildCost)}, conditions {Gate(m.ConditionsModelId, true).Text}");
            }
            var mech = ConGate(IgContent.ConMechCommand);
            Expect(mech.Has && !mech.All && mech.Count == 1 && mech.Name(0).StartsWith("HasStructure"),
                $"T2 gate on {IgContent.ConMechCommand} closed at the start: {mech.Text}");
            var arm = ConGate(IgContent.ConArmCommand);
            Expect(arm.Has && !arm.All && arm.Count == 1 && arm.Name(0).StartsWith("HasResearchFulfilled"),
                $"T3 gate on {IgContent.ConArmCommand} closed at the start: {arm.Text}");
            foreach (var id in new[] { IgContent.ConTacticaControl, IgContent.ConBarracks, IgContent.ConTarantula })
            {
                var g = ConGate(id);
                Expect(!g.Has, $"{id} has no gate: {g.Text}");
            }
            foreach (var id in IgContent.Research)
            {
                var m = ResearchModel(id);
                Expect(m != null && m.Status == ResearchOptionModel.ResearchOptionStatus.Visible,
                    $"research {id} Visible for the Guard: status {m?.Status}, conditions {(m == null ? "-" : Gate(m.ConditionsModelId, true).Text)}");
            }
            Expect(!Battle.ResearchSystem.CanBeResearched(slot, IgContent.ResArmoured), $"{IgContent.ResArmoured} cannot be researched at the start");

            var listed = EnginseerConstructions();
            Expect(string.Join(",", listed) == string.Join(",", EnginseerOptions), $"Enginseer build panel [{string.Join(", ", listed)}]");
            var missing = IgText.MissingKeys();
            Expect(missing != null && missing.Count == 0, missing == null ? "Guard texts: no text table"
                : $"Guard texts readable ({missing.Count} missing{(missing.Count > 0 ? ": " + string.Join(", ", missing) : "")})");
            CheckArmour(1f, 1f, "at the start");
            return true;
        }

        private static List<string> EnginseerConstructions()
        {
            var slot = (BattleSlotId)Slot;
            var cs = Battle.ConstructionSystem;
            var listed = new List<string>();
            int enginseer = FirstUnit(IgContent.Enginseer);
            Il2CppSystem.Collections.Generic.List<ConstructionOptionId> options = null;
            if (enginseer >= 0 && cs._entityIdToConstructionOptions.TryGetValue(enginseer, out options) && options != null)
                for (int i = 0; i < options.Count; i++) listed.Add(cs.GetConstructionOption(slot, options[i])?.Identifier);
            return listed;
        }

        // ---- gates ------------------------------------------------------------------------------------------

        /// <summary>A conditions model's state, read only for a valid id (the validity calls index a pool with it).</summary>
        private sealed class GateState
        {
            internal bool Has, All;
            internal readonly List<bool> Parts = new List<bool>();
            internal readonly List<string> Names = new List<string>();
            internal string Text = "none";
            internal int Count => Parts.Count;
            internal string Name(int i) => i < Names.Count ? Names[i] ?? "" : "";
        }

        private static GateState Gate(ConditionsModelId id, bool global)
        {
            var g = new GateState();
            if ((int)id == -1) return g;  // no conditions: no model
            var cs = Battle.ConditionSystem;
            g.Has = true;
            g.All = global ? cs.IsGlobalConditionValid(id) : cs.IsConditionValid(id);
            var parts = global ? cs.GetGlobalConditionsModel(id)?.Conditions : cs.GetConditionsModel(id)?.Conditions;
            var sb = new StringBuilder(g.All ? "valid" : "INVALID");
            for (int i = 0; parts != null && i < parts.Length; i++)
            {
                g.Parts.Add(parts[i]?.IsValid == true);
                g.Names.Add(parts[i]?.Condition?.GetIl2CppType().Name);
                sb.Append($" [{i} {g.Names[i]}={g.Parts[i]}]");
            }
            g.Text = sb.ToString();
            return g;
        }

        private static ConstructionOptionModel ConOption(string id)
        {
            ConstructionOptionModel m = null;
            return Battle.ConstructionSystem.TryGetConstructionOptionByIdentifier((BattleSlotId)Slot, id, out m) ? m : null;
        }

        private static GateState ConGate(string id)
        {
            var m = ConOption(id);
            if (m == null) return new GateState { Text = "no such option" };
            return Gate(m.ConditionsModelId, true);
        }

        private static ResearchOptionModel ResearchModel(string id)
        {
            try
            {
                var rs = Battle.ResearchSystem;
                return rs.GetResearchOption((BattleSlotId)Slot, rs.GetResearchOptionId((BattleSlotId)Slot, id));
            }
            catch (Exception e)
            {
                Log.LogWarning($"[M22] no research model for {id}: {e.Message}");
                return null;
            }
        }

        private static ProductionOptionModel Option(int building, string unit)
        {
            var ps = Battle.ProductionSystem;
            ProductionProviderId provider = ProductionProviderId.Invalid;
            ProductionOptionId option = ProductionOptionId.Invalid;
            if (building < 0 || !ps.IsProductionProvider(building, out provider) || !ps.TryGetProductionOptionModelId(provider, unit, out option)) return null;
            return ps.GetProductionOption(option);
        }

        /// <summary>The per-producer conditions of a unit option.</summary>
        private static GateState OptionGate(int building, string unit)
        {
            var m = Option(building, unit);
            return m == null ? new GateState { Text = $"#{building} offers no {unit}" } : Gate(m.ConditionsModelId, false);
        }

        /// <summary>The Rogal Dorn limit (part 1 of the option's conditions) with the counts it is made of.</summary>
        private static void ExpectLimit(string when, bool open)
        {
            var g = OptionGate(_arm, IgContent.RogalDorn);
            var slot = (BattleSlotId)Slot;
            int queued = Battle.ProductionSystem.GetUnitInProductionCountForBattleSlotWithIdentifier(slot, IgContent.RogalDorn);
            int alive = Battle.UnitSystem.GetUnitCountForBattleSlotWithIdentifier(slot, IgContent.RogalDorn);
            bool limitOpen = g.Count == 2 && g.Parts[1];
            // the research gate (part 0) is met by now, so the option as a whole follows the limit
            Expect(g.Has && limitOpen == open && g.All == open,
                $"Rogal Dorn limit {(open ? "open" : "closed")} with {when} (in production {queued}, alive {alive}): {g.Text}");
        }

        // ---- research, production, units --------------------------------------------------------------------

        private static void StartResearch(int building, string id, bool quiet)
        {
            var slot = (BattleSlotId)Slot;
            var rs = Battle.ResearchSystem;
            var option = rs.GetResearchOptionId(slot, id);
            Snapshot(quiet);
            Log.LogInfo($"[M22] requesting {id} at #{building} (option {(int)option}, can be researched {rs.CanBeResearched(slot, id)}); " +
                        $"requisition {_requisition:F0}, power {_power:F0}");
            Battle.Instance.RequestStartResearch(building, slot, option);
        }

        /// <summary>The resources before a request whose payment ExpectPaid checks; quiet: the other chains wait meanwhile.</summary>
        private static void Snapshot(bool quiet)
        {
            var res = Battle.ResourceSystem;
            _requisition = res.GetResource((BattleSlotId)Slot, ResourceType.Requisition);
            _power = res.GetResource((BattleSlotId)Slot, ResourceType.Power);
            if (!quiet) return;
            _quietUntil = _t + 3.5f;
            _quietOwner = _current;
        }

        /// <summary>What the slot paid since Snapshot; income runs meanwhile, hence the margins.</summary>
        private static void ExpectPaid(string what, bool paid, float requisition, float power)
        {
            var res = Battle.ResourceSystem;
            float r = _requisition - res.GetResource((BattleSlotId)Slot, ResourceType.Requisition);
            float p = _power - res.GetResource((BattleSlotId)Slot, ResourceType.Power);
            bool ok = paid ? r > requisition - 60f && p > power - 20f : r < requisition / 2f && p < power / 2f;
            Expect(ok, $"{what}: {(paid ? "paid" : "nothing paid")} (requisition {-r:+0;-0;0}, power {-p:+0;-0;0} since the request; the price is {requisition:F0}/{power:F0})");
        }

        private static void LogBuildTime(int building, string unit, string when)
        {
            var m = Option(building, unit);
            Log.LogInfo($"[M22] {unit} option at #{building} {when}: build time {(m == null ? "-" : $"{m.BuildTime:F0} ticks = {m.BuildTime / TicksPerSecond:F1} s")}");
        }

        private static bool Near(float value, float expected) => Math.Abs(value - expected) < 0.01f;

        /// <summary>Status, build time and cost of a vehicle option.</summary>
        private static void CheckOption(int building, string unit, float seconds, float requisition, float power)
        {
            var m = Option(building, unit);
            float r = -1, p = -1;
            var costs = m?.BuildCosts;
            for (int i = 0; costs != null && i < costs.Count; i++)
            {
                if (costs[i].TypeOfResource == ResourceType.Requisition) r = costs[i].Amount;
                if (costs[i].TypeOfResource == ResourceType.Power) p = costs[i].Amount;
            }
            float time = m == null ? -1f : m.BuildTime / TicksPerSecond;
            Expect(m != null && m.Status == ProductionOptionModel.ProductionOptionStatus.Visible && Math.Abs(time - seconds) < 0.5f && Near(r, requisition) && Near(p, power),
                $"{unit} option at #{building}: status {m?.Status}, {time:F1} s, {r:F0} requisition, {p:F0} power (expected Visible, {seconds} s, {requisition}/{power})");
        }

        private static void QueueCadians(int round)
        {
            _cadianRound = round;
            _cadianBaseline = Battle.UnitSystem.GetUnitCountForBattleSlotWithIdentifier((BattleSlotId)Slot, IgContent.Cadians);
            _cadianSince = _t;
            ProductionProbe.LogAndQueueAt(Log, Slot, _barracks, IgContent.Cadians);
        }

        /// <summary>Time from queuing to the new squad. Drill Sergeants (-25 % build time) should shorten it; the
        /// multiplier is applied when production starts, so only squads queued after the research count [I].</summary>
        private static void WatchCadians(float t)
        {
            if (_cadianSince < 0) return;
            if (Battle.UnitSystem.GetUnitCountForBattleSlotWithIdentifier((BattleSlotId)Slot, IgContent.Cadians) > _cadianBaseline)
            {
                float took = t - _cadianSince;
                _cadianSince = -1;
                if (_cadianRound == 1)
                {
                    _firstCadians = took;
                    Expect(true, $"Cadians trained at the Infantry Command {took:F1} s after queuing (option 12 s)");
                }
                else Expect(_firstCadians > 0 && took < _firstCadians - 1.5f,
                    $"Drill Sergeants: Cadians trained {took:F1} s after queuing, {_firstCadians:F1} s before (expected about 9 s [I])");
            }
            else if (t - _cadianSince > 90f)
            {
                Expect(false, $"Cadians (round {_cadianRound}) trained within 90 s");
                _cadianSince = -1;
            }
        }

        /// <summary>Armour of every Cadian and Shock Troops squad (Flak Armour: Cadians 1 -> 3, Shock Troops 1 -> 2 [I]).</summary>
        private static void CheckArmour(float cadians, float shock, string when)
        {
            foreach (var (unit, expected) in new[] { (IgContent.Cadians, cadians), (IgContent.ShockTroops, shock) })
            {
                var ids = Units(unit);
                var sb = new StringBuilder();
                bool ok = ids.Count > 0;
                foreach (int id in ids)
                {
                    bool known = Stats(id, out float armour, out float _);
                    sb.Append($" #{id}={(known ? armour.ToString("F1") : "?")}");
                    ok &= known && Near(armour, expected);
                }
                Expect(ok, $"{unit} armour {when}: expected {expected}, got{(ids.Count == 0 ? " no squads" : sb.ToString())}");
            }
        }

        private static void CheckSentinel()
        {
            int id = Units(IgContent.Sentinel)[0];
            float expected = IgContent.SentinelCloned ? 1300f : 700f;
            bool known = Stats(id, out float armour, out float health);
            Expect(known && Near(health, expected) && Near(armour, 5f),
                $"Scout Sentinel #{id}: max health {health}, armour {armour} (expected {expected}, 5; vehicle {(IgContent.SentinelCloned ? "clone" : "vanilla")})");
        }

        /// <summary>Armour and max health of a unit's damage model; a squad may keep it on its members.</summary>
        private static bool Stats(int unit, out float armour, out float maxHealth)
        {
            armour = maxHealth = -1f;
            var combat = Battle.CombatSystem;
            DamageModelId model = DamageModelId.Invalid;
            if (!combat.TryGetDamageModelId(unit, out model))
            {
                Unit u = null;
                if (!Battle.UnitSystem.TryGetUnit(unit, out u) || u == null || u.MemberCount == 0
                    || !combat.TryGetDamageModelId(u.GetMemberEntityId(0), out model)) return false;
            }
            armour = combat.GetArmor(model);
            maxHealth = combat.GetMaxHealthWithCurrentMembers(model);
            return true;
        }

        // ---- the opponent -------------------------------------------------------------------------------------

        /// <summary>Stops the plan if the match ended (the battle stays loaded on the result screen).</summary>
        private static bool BattleEnded(float t)
        {
            int hqs = OrkHqs();
            if (hqs != _orkHqs) { Log.LogInfo($"[M22] t={t:F0}s Ork HQs {_orkHqs} -> {hqs}"); _orkHqs = hqs; }
            var os = Battle.OutcomeSystem;
            if (os == null || !os.GameIsEnding) return false;
            Expect(false, $"the match goes on until the plan ends (it ended at t={t:F0}s, state {os.CurrentState}, Ork HQs {hqs})");
            Finish();
            return true;
        }

        private static int OrkHqs()
        {
            var ids = new IlList();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)2, ids);
            return ids.Count;
        }

        /// <summary>Kills slot 2's units within <see cref="RaidRadius"/> of a Guard structure, one RequestKillEntity each.</summary>
        private static void KillRaiders()
        {
            var ids = new IlList();
            Battle.StructureSystem.GetBattleSlotStructuresEntityIds((BattleSlotId)Slot, ids);
            var bases = new List<Vector2D>();
            for (int i = 0; i < ids.Count; i++)
            {
                Vector2D b = default;
                if (Battle.SpatialSystem.TryGetPosition(ids[i], out b)) bases.Add(b);
            }
            if (bases.Count == 0) return;
            KingArt.Utils.Collections.Readonly.ReadonlyList<UnitId> units = null;
            if (!Battle.UnitSystem.TryGetUnitsForBattleSlot((BattleSlotId)2, out units) || units == null) return;
            var kill = new List<int>();
            var names = new StringBuilder();
            for (int i = 0; i < units.Count; i++)
            {
                var u = Battle.UnitSystem.GetUnit(units[i]);
                Vector2D p = default;
                if (u == null || !Battle.SpatialSystem.TryGetPosition(u.EntityId, out p)) continue;
                bool near = false;
                foreach (var b in bases)
                {
                    float dx = p.X - b.X, dy = p.Y - b.Y;
                    if (dx * dx + dy * dy <= RaidRadius * RaidRadius) { near = true; break; }
                }
                if (!near) continue;
                kill.Add(u.EntityId);
                names.Append($" {u.Identifier}#{u.EntityId}");
            }
            if (kill.Count == 0) return;
            Log.LogInfo($"[M22] t={_t:F0}s killing Ork units near the base:{names}");
            foreach (int id in kill) Battle.Instance.RequestKillEntity(EntityType.Unit, id);
        }

        private static List<int> Units(string identifier)
        {
            var found = new List<int>();
            KingArt.Utils.Collections.Readonly.ReadonlyList<UnitId> units = null;
            if (!Battle.UnitSystem.TryGetUnitsForBattleSlot((BattleSlotId)Slot, out units) || units == null) return found;
            for (int i = 0; i < units.Count; i++)
            {
                var u = Battle.UnitSystem.GetUnit(units[i]);
                if (u != null && u.Identifier == identifier) found.Add(u.EntityId);
            }
            return found;
        }

        private static int FirstUnit(string identifier)
        {
            var ids = Units(identifier);
            return ids.Count > 0 ? ids[0] : -1;
        }

        // ---- construction -----------------------------------------------------------------------------------

        private static bool SelectEnginseer()
        {
            _enginseer = FirstUnit(IgContent.Enginseer);
            if (_enginseer < 0) { Expect(false, "an Enginseer on the field"); return false; }
            var ids = new IlList();
            ids.Add(_enginseer);
            Battle.Instance.RequestSelect(SelectMode.Replace, ids, (BattleSlotId)Slot);
            Log.LogInfo($"[M22] selected the Enginseer #{_enginseer}");
            return true;
        }

        private static void Construct(string option, Vector2D at, bool queued)
        {
            var slot = (BattleSlotId)Slot;
            ConstructionOptionId id = ConstructionOptionId.Invalid;
            if (!Battle.ConstructionSystem.TryGetConstructionOptionId(option, slot, out id))
            {
                Expect(false, $"a construction option id for {option}");
                return;
            }
            var rs = Battle.ResourceSystem;
            Log.LogInfo($"[M22] placing {option} at ({at.X:F1}, {at.Y:F1}), queued {queued}; requisition {rs.GetResource(slot, ResourceType.Requisition):F0}, power {rs.GetResource(slot, ResourceType.Power):F0}");
            Battle.Instance.RequestStartConstruction(slot, id, at, 0f, queued);
        }

        private static StructurePhase Phase(int entity)
        {
            StructureId st = StructureId.Invalid;
            return Battle.StructureSystem.IsStructure(entity, out st) ? Battle.StructureSystem.GetCurrentPhase(st) : (StructurePhase)(-1);
        }

        private static bool Finished(int entity) => entity >= 0 && Phase(entity) == StructurePhase.FinishedStructure;

        /// <summary>Remembers the first Guard building of each kind the slot gets.</summary>
        private static void FindBuildings()
        {
            var ss = Battle.StructureSystem;
            var ids = new IlList();
            ss.GetBattleSlotStructuresEntityIds((BattleSlotId)Slot, ids);
            for (int i = 0; i < ids.Count; i++)
            {
                StructureId st = StructureId.Invalid;
                if (!ss.IsStructure(ids[i], out st)) continue;
                string id = ss.GetIdentifier(st);
                if (id == IgContent.Barracks && _barracks < 0) _barracks = ids[i];
                else if (id == IgContent.TacticaControl && _tactica < 0) _tactica = ids[i];
                else if (id == IgContent.MechCommand && _mech < 0) _mech = ids[i];
                else if (id == IgContent.ArmCommand && _arm < 0) _arm = ids[i];
            }
        }

        /// <summary>Phase of every Guard building of the slot, what the Enginseer works on, the resources.</summary>
        private static void LogBuild(float t)
        {
            var slot = (BattleSlotId)Slot;
            var ss = Battle.StructureSystem;
            var ids = new IlList();
            ss.GetBattleSlotStructuresEntityIds(slot, ids);
            var sb = new StringBuilder($"[M22] t={t:F0}s buildings:");
            for (int i = 0; i < ids.Count; i++)
            {
                StructureId st = StructureId.Invalid;
                if (ss.IsStructure(ids[i], out st)) sb.Append($" {ss.GetIdentifier(st)}#{ids[i]}({ss.GetCurrentPhase(st)})");
            }
            if (_enginseer >= 0)
            {
                StructureId building = StructureId.Invalid;
                bool working = Battle.ConstructorSystem.TryGetStructureUnderConstruction(_enginseer, out building);
                sb.Append($" | Enginseer building {(working ? ss.GetIdentifier(building) : "nothing")}");
            }
            var rs = Battle.ResourceSystem;
            sb.Append($" | requisition {rs.GetResource(slot, ResourceType.Requisition):F0}, power {rs.GetResource(slot, ResourceType.Power):F0}");
            Log.LogInfo(sb.ToString());
        }

        private static string Cost(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ResourceCost> costs)
        {
            if (costs == null) return "-";
            var sb = new StringBuilder();
            for (int i = 0; i < costs.Length; i++) sb.Append($"{costs[i].TypeOfResource} {costs[i].Amount:F0} ");
            return sb.ToString().Trim();
        }
    }
}
