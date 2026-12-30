// M2.5 test plan ("m25"): the 10-cell Enginseer panel and the Guard names, Bunker, Aegis Defence Line, Mine Field, Forward
// Command, Valkyrie Landing Pad and its reserve (and the switch-gated emplacement). Developer test helpers (off unless the
// [Test] config asks for them). Game calls checked against build 7087.
using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Logging;
using Il2CppInterop.Runtime;
using KingArt.BattleLib;
using KingArt.BattleLib.Abilities;
using KingArt.BattleLib.BattlePlan;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Conditions;
using KingArt.BattleLib.Construction;
using KingArt.BattleLib.Control.Commands;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.ManableStructure;
using KingArt.BattleLib.Messages.Public;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Public.Upgrades;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Systems;
using KingArt.BattleLib.Upgrades;
using KingArt.UI.DataBindingItems.InGameHud;
using KingArt.UI.DataBindingItems.InGameHud.Construction;
using Vectrics;
using AstraMilitarum.Guard;
using IlList = Il2CppSystem.Collections.Generic.List<int>;
using KData = KingArt.Data;
using CbdData = Assets.Code.Data.Entities.ComponentBasedData;
using DamageType = KingArt.BattleLib.Public.Combat.DamageCause.DamageType;
using Tag = KingArt.BattleLib.Public.Tag;

namespace AstraMilitarum.Testing
{
    /// <summary>
    /// Runs after the m1 lobby flow with the lobby default hero (the Commander), slot 1 (the local Guard player) on
    /// HiveCity_Manufactorum_HiveCity_Skirmish_2P_02_reduced10. Every expectation logs "[M25] PASS: ..." or "[M25] FAILED: ...";
    /// checks resting on a game reading not proven yet log "[M25] PASS (I): ..." or "[M25] UNEXPECTED (I): ..." and are counted
    /// apart, never as failed. Rows run in order, each at its time or on its event, at least 1 s after the previous one; side
    /// chains (the mine purchase, the mine persistence and trigger, the pad and emplacement builds, the Forward Command's
    /// production) run beside them. The runner is m24's. Three Enginseers: A (the starting one) builds Tactica Control and the
    /// Forward Command, then (fix2) a second Bunker and Aegis (R13c) and the rebuilt Bunker (R16b), B (spawned) the Bunker, the
    /// Aegis and the pad, C (spawned) buys the mines, plants them and builds the emplacement; every construction selects its
    /// builder first (RequestStartConstruction acts on the selection). The plan never ends the match: the only kills are single
    /// requests on Ork raiders and on the one spawned Ork probe, and our own bunker goes by the vanilla Self-Destruct command
    /// (RequestRemoveStructure); no KillAllStructures (KillEnemyAtSeconds is forced off), never the Ork HQ or our main HQ.
    /// Hook-free throughout.
    /// </summary>
    internal static class M25Test
    {
        internal static ManualLogSource Log;
        /// <summary>The plan has finished (TestDriver's QuitAfterScreenshots waits for it).</summary>
        internal static bool Done;
        private const int Slot = 1, Enemy = 2;
        /// <summary>Event rows give up then.</summary>
        private const float GiveUpAt = 480f;
        /// <summary>Ork units closer than this to a Guard structure are killed (as in m22), except while the mine test runs.</summary>
        private const float RaidRadius = 70f;
        /// <summary>Gate checks wait this long after their event (conditions are refreshed once per tick, m22).</summary>
        private const float GateDelay = 1f;
        /// <summary>ProductionOptionModel.BuildTime is in simulation ticks.</summary>
        private const float TicksPerSecond = 16f;
        // positions near slot 1's base (m22/m24); the simulation does not check placement (0326D720)
        private static readonly Vector2D TacticaAt = new Vector2D(-309.9f, -117.1f);     // m22/m24, built
        private static readonly Vector2D BunkerAt = new Vector2D(-229.9677f, -137.8f);   // m22 MechAt / m24 Battery1At, built
        private static readonly Vector2D AegisAt = new Vector2D(-229.9677f, -117.8f);    // m24 Battery2At, placed
        private static readonly Vector2D EmplAt = new Vector2D(-209.9677f, -137.8f);     // m24 Battery3At, placed
        private static readonly Vector2D PadAt = new Vector2D(-229.9f, -46.2f);          // m22/m24 BarracksAt (no barracks in m25)
        private static readonly Vector2D FwdAt = new Vector2D(-103.7f, -33.3f);          // m22 ArmAt / m24 FortAt, a production2 plot
        private static readonly Vector2D DeployFwd = new Vector2D(-103.7f, -8.3f);       // FwdAt + (0, 25): in the FC's vision [I]
        private static readonly Vector2D DeployBase = new Vector2D(-229.9f, -76.2f);     // PadAt + (0, -30): inside the base [I free]
        private static readonly Vector2D PadStage = new Vector2D(-229.9f, -71.2f);       // fix3: PadAt + (0, -25), R14's second recovery [I free]
        private static readonly Vector2D Mine1At = new Vector2D(-284.9f, -117.1f);       // TacticaAt + (25, 0), inside the base [I free]
        private static readonly Vector2D Mine2At = new Vector2D(-284.9f, -105.1f);       // Mine1At + (0, 12)
        private static readonly Vector2D Mine3At = new Vector2D(-284.9f, -93.1f);        // the cap row's refused plant
        private static readonly Vector2D Bunker2At = new Vector2D(-209.9677f, -137.8f);  // fix2 R13c: EmplAt, free while the emplacement is off
        private static readonly Vector2D Aegis2At = new Vector2D(-209.9677f, -117.8f);   // fix2 R13c: AegisAt + (20, 0) [I free]
        private const string OrkProbe = "unit_ork_shootaboy_shoota_default";

        private static float _t, _nextKill, _nextScan, _nextLog, _raidsPausedUntil = -1;
        private static int _passed, _failed, _unexpected, _orkHqs = -1;
        private static bool _setup;
        // the runner
        private static List<Seq> _rows;
        private static readonly List<Seq> _side = new List<Seq>();
        private static int _row;
        private static float _rowDoneAt = -10f;
        private static Seq _current, _quietOwner;
        private static float _quietUntil = -1;
        private static bool _stopRow, _hudFallbackLogged;
        // the heartbeat
        private static float _nextBeat = 5f, _lastBeatAt = -1, _nextRateLog = -1;
        private static int _lastTick = -1, _beats, _minBeat = int.MaxValue;
        // read at setup
        private static string _vanilla;
        // entities: the three Enginseers, the main HQ (read once: the HQ list holds the Forward Command from its ghost on),
        // the starting squads, the M2.5 structures
        private static int _a = -1, _b = -1, _c = -1, _hq = -1, _cad = -1, _shock = -1, _tactica = -1;
        private static int _bunker = -1, _aegis = -1, _fc = -1, _pad = -1, _empl = -1, _ork = -1;
        private static ManableStructureId _bunkerSid, _aegisSid;
        private static bool _bunkerSidOk;
        // fix2: the second Bunker and Aegis (R13c), the rebuilt Bunker (R16b); _bunkerGone: R16 saw the first one leave the list
        private static int _bunker2 = -1, _aegis2 = -1, _bunker3 = -1;
        private static ManableStructureId _bunker2Sid, _aegis2Sid, _bunker3Sid;
        private static bool _bunkerGone;
        /// <summary>fix2: Lay Mines' charges just before the first plant (R9).</summary>
        private static int _ch0 = -1;
        /// <summary>fix2: a plant waits this many seconds at most for a charge (the refill is MineRefill, 40 s).</summary>
        private const int ChargeWait = 50;
        // row state
        private static int _n0, _sidTries, _orkHp0 = -1, _capCharges = -1, _deployTries, _killTries, _emptyTries;
        private static float _padEnterAt = -1, _padEntry = -1, _fourthAt = -1, _fourthWait = 10f;
        /// <summary>PadWhyEvery logs at most every 5 s; 0 right after an enter order (the first wait logs at once).</summary>
        private static float _padWhyNext;
        /// <summary>fix3: PadStallWatch's state (recoveries so far; where and since when the squad stands; walking back to
        /// PadStage) and R14b's move of R14's squad away from the spawn points (-1: none).</summary>
        private static int _padReorders;
        private static Vector2D? _padStillAt;
        private static float _padStillSince, _shockAwayAt = -1f;
        private static bool _padStaging;
        private static float _minesBuyAt = -1, _plantedAt = -1, _fcQueuedAt = -1;
        private static bool _skipTrigger, _padOrdered, _emplOrdered;
        private static Vector2D _deployAt;
        private static KingArt.BattleLib.Production.DeployableReservistId _reservist;
        private static int _flights;
        private static readonly List<int> _cadiansBefore = new List<int>(), _fcCadiansBefore = new List<int>(), _padSquads = new List<int>();
        private static int _fourth = -1;
        /// <summary>R16: the Cadians' health just before the Self-Destruct order.</summary>
        private static float _cadHp0 = -1f;
        /// <summary>The phase each slot-1 structure was first seen in, and when (NotePhases, every step, 0.2 s apart). The "placed
        /// as a ghost" checks judge this, not the phase when their row runs: in run 1 the Bunker was GhostPreview at t=17 and
        /// already a site when R6 ran at t=23 (R6 starts only after R5 ends).</summary>
        private static readonly Dictionary<int, (StructurePhase Phase, float At)> _firstSeen = new Dictionary<int, (StructurePhase Phase, float At)>();
        private static readonly HashSet<int> _seenNow = new HashSet<int>();
        /// <summary>When NotePhases last saw each id of _firstSeen.</summary>
        private static readonly Dictionary<int, float> _lastSeenAt = new Dictionary<int, float>();

        internal static void Step(float t)
        {
            _t = t;
            if (Done) return;
            try
            {
                _rows ??= Rows();
                if (_setup && t >= 8f)
                {
                    if (BattleEnded(t)) return;
                    // the Ork AI's units would attack the base and the test units; paused while the mine trigger runs
                    if (t >= _nextKill && t >= _raidsPausedUntil) { _nextKill = t + 5f; KillRaiders(); }
                }
                if (Heartbeat(t)) return;
                if (_setup) NotePhases();   // every step, before any row reads a first phase
                if (_setup) NoteSceneKeys();   // fix2: never throws
                if (_setup && t >= _nextScan) { _nextScan = t + 1f; FindBuildings(); }
                if (_setup && t >= _nextLog && t < 400f) { _nextLog = t + 6f; LogBuild(); }
                while (_row < _rows.Count && _rows[_row].Done) { _rowDoneAt = _rows[_row].DoneAt; _row++; }
                if (_row < _rows.Count)
                {
                    var r = _rows[_row];
                    if (r.Started || (t >= r.At && t >= _rowDoneAt + 1f)) r.Tick(t);
                }
                foreach (var s in _side) s.Tick(t);
            }
            catch (Exception e)
            {
                Expect(false, $"the plan runs to its end (stopped at t={t:F0}s): {e}");
                Finish();
            }
        }

        private static void Expect(bool ok, string what)
        {
            if (ok) { _passed++; Log.LogInfo("[M25] PASS: " + what); }
            else { _failed++; Log.LogError("[M25] FAILED: " + what); }
        }

        /// <summary>An inferred check: "PASS (I)" or "UNEXPECTED (I)", counted apart, never FAILED.</summary>
        private static void ExpectI(bool ok, string what)
        {
            if (ok) { _passed++; Log.LogInfo("[M25] PASS (I): " + what); }
            else { _unexpected++; Log.LogWarning("[M25] UNEXPECTED (I): " + what); }
        }

        private static void Finish()
        {
            if (Done) return;
            Log.LogInfo($"[M25] done: {_passed} passed, {_failed} failed, {_unexpected} unexpected (inferred checks)");
            Done = true;
        }

        /// <summary>Ends the plan from outside (TestDriver.AbortPlan); reads nothing of the battle.</summary>
        internal static void Abort(string why)
        {
            if (Done) return;
            Expect(false, why);
            Finish();
        }

        /// <summary>False (and the rest of the sequence skipped, logged) when the part under test did not load.</summary>
        private static bool Needs(bool ready, string part)
        {
            if (ready) return true;
            Log.LogInfo($"[M25] skipped: {part} not available");
            _stopRow = true;
            return false;
        }

        // ---- the runner (m24's) ----------------------------------------------------------------------------------

        private sealed class StepDef
        {
            internal float Delay, Every = 1f;
            internal int Tries = 10;
            internal Func<bool> Act;
        }

        private sealed class Seq
        {
            internal readonly string Name;
            internal readonly float At;
            private readonly Func<bool> _trigger;
            private readonly StepDef[] _steps;
            private int _next = -1, _tries, _raced;
            private float _at;
            internal float DoneAt = -1;
            /// <summary>This sequence's payment baseline (Snapshot): a side chain has its own.</summary>
            internal float BaseReq, BasePow, BaseAt, ReqRate, PowRate;

            internal Seq(string name, float at, Func<bool> trigger, params StepDef[] steps)
            {
                Name = name;
                At = at;
                _trigger = trigger;
                _steps = steps;
            }

            internal bool Started => _next >= 0;
            internal bool Done => _next >= _steps.Length;

            internal void Tick(float t)
            {
                if (Done) return;
                if (_next < 0)
                {
                    if (_trigger != null && !_trigger()) return;
                    Log.LogInfo($"[M25] t={t:F0}s {Name}");
                    _next = 0;
                    _at = t + _steps[0].Delay;
                }
                if (t < _at || (t < _quietUntil && _quietOwner != this)) return;
                _current = this;
                _stopRow = false;
                var step = _steps[_next];
                bool ok;
                try { ok = step.Act(); }
                // the simulation changed a list while this step read it: read it again (at most three times a row)
                catch (Exception e) when (_raced < 3 && e.Message.Contains("Collection was modified"))
                {
                    _raced++;
                    _at = t + 0.3f;
                    Log.LogInfo($"[M25] t={t:F0}s {Name}: step {_next + 1} read a list that was changing; once more");
                    return;
                }
                catch (Exception e)
                {
                    Expect(false, $"{Name}: step {_next + 1} threw: {e}");
                    ok = true;
                    _stopRow = true;
                }
                if (!ok)
                {
                    if (++_tries < step.Tries) { _at = t + step.Every; return; }
                    Expect(false, $"{Name} gave up (step {_next + 1})");
                    _stopRow = true;
                }
                _tries = 0;
                if (_stopRow || ++_next >= _steps.Length)
                {
                    _next = _steps.Length;
                    DoneAt = t;
                }
                else _at = t + _steps[_next].Delay;
            }
        }

        private static Seq Row(float at, string name, params StepDef[] steps) => new Seq(name, at, null, steps);
        private static Seq On(string name, Func<bool> trigger, params StepDef[] steps) => new Seq(name, 0f, trigger, steps);
        private static StepDef Do(Action a) => new StepDef { Act = () => { a(); return true; } };
        private static StepDef After(float seconds, Action a) => new StepDef { Delay = seconds, Act = () => { a(); return true; } };
        private static StepDef Retry(float seconds, Func<bool> f, float every = 1f, int tries = 10) =>
            new StepDef { Delay = seconds, Act = f, Every = every, Tries = tries };

        /// <summary>An event trigger that also fires at the give-up time (the first step then reports the missing event).</summary>
        private static Func<bool> When(Func<bool> ev) => () => ev() || _t >= GiveUpAt;

        /// <summary>The first step of an event row: skipped when its part did not load, FAILED when the trigger fired only at the
        /// give-up time. ready is read when the row runs.</summary>
        private static StepDef Happened(Func<bool> ready, string part, Func<bool> ev, string what) => Do(() =>
        {
            if (!Needs(ready(), part)) return;
            if (ev()) return;
            Expect(false, $"{what} (not seen by t={_t:F0}s)");
            _stopRow = true;
        });

        private static List<Seq> Rows()
        {
            var r5 = Row(12f, "R5 T1 spends (Tactica Control, Bunker, Aegis, Mine Field)",
                Do(() => { Select(_a); Quiet(2f); }),
                After(1f, () => Construct(IgContent.ConTacticaControl, TacticaAt, false)),   // no payment check (as m24)
                After(1f, () =>
                {
                    if (!IgContent.BunkerReady) { Log.LogInfo("[M25] skipped: the Bunker order (not available)"); return; }
                    if (_b < 0) { Expect(false, "Enginseer B for the Bunker"); return; }   // never A by accident (orders act on the selection)
                    Select(_b);
                    Snapshot();
                    Quiet(2.5f);
                    Construct(IgContent.ConBunker, BunkerAt, false);
                }),
                After(1.5f, () => { if (IgContent.BunkerReady && _b >= 0) ExpectPaid("Bunker", 125f, 15f); }),
                After(0.5f, () =>
                {
                    if (!IgContent.AegisReady) { Log.LogInfo("[M25] skipped: the Aegis order (not available)"); return; }
                    if (_b < 0) return;
                    Select(_b);   // still B: queued behind the Bunker
                    Snapshot();
                    Quiet(2.5f);
                    Construct(IgContent.ConAegis, AegisAt, true);
                }),
                After(1.5f, () => { if (IgContent.AegisReady && _b >= 0) ExpectPaid("Aegis Defence Line", 60f, 0f); }),
                After(0.5f, () =>
                {
                    if (!IgContent.MinesReady) { Log.LogInfo("[M25] skipped: the Mine Field purchase (not available)"); return; }
                    // R9a (i): no ability before the purchase
                    Expect(_c >= 0 && !HasAbilityAny(_c, IgContent.AbiMines), $"Enginseer C #{_c} has no {IgContent.AbiMines} before the purchase");
                    LogSlots(_c, "Enginseer C");
                }),
                Retry(0.5f, () =>
                {
                    if (!IgContent.MinesReady) return true;
                    Buy(_c, IgContent.UpgMines);   // snapshots and opens the quiet window itself; reports a failure and sets _stopRow
                    if (!_stopRow) _minesBuyAt = _t;
                    _stopRow = false;              // the row's last step then checks nothing
                    return true;
                }),
                After(1.5f, () => { if (_minesBuyAt >= 0) ExpectPaid("Mine Field", IgContent.MineReq, IgContent.MinePow); }));
            var r9a = On("R9a Mine Field installed", () => r5.Done && (!IgContent.MinesReady || _minesBuyAt < 0 || HasAbilityAny(_c, IgContent.AbiMines)
                                                                       || _t >= _minesBuyAt + IgContent.MineTime + 20f),
                Do(MinesInstalled));
            _side.Add(r9a);
            var r9 = On("R9 Lay Mines", () => r9a.Done,
                Do(() =>
                {
                    if (!Needs(IgContent.MinesReady && _c >= 0 && HasAbilityAny(_c, IgContent.AbiMines), "the Lay Mines ability")) return;
                    if (!Needs(MineCacheOk(), $"a component cache on {IgContent.MineCbd} (without it the first plant ends the match)")) return;
                    _n0 = MineCount();
                    Expect(_n0 == 0, $"{IgContent.MineCbd} count before planting: {_n0} (0 expected)");
                }),
                // fix2: run 2 read 1 charge at the first plant, 36 s after the install (MaxCharges 3, refill 40 s): the ability does
                // not start full [I]. Every plant waits for a charge, so a refusal for want of one cannot fail the row.
                Retry(0f, () => ChargeReady("the first plant"), every: 1f, tries: ChargeWait),
                Do(() =>
                {
                    _ch0 = Charges(_c, IgContent.AbiMines);
                    Plant(Mine1At);
                }),
                Retry(1f, () =>
                {
                    int n = MineCount();
                    if (n != _n0 + 1) return false;
                    Expect(true, $"first mine planted at t={_t:F0}s: count {n}");
                    int ch = Charges(_c, IgContent.AbiMines);
                    ExpectI(ch == _ch0 - 1, $"Lay Mines charges after one plant: {_ch0} -> {ch} (one used; at most {IgContent.MineCharges})");
                    return true;
                }, every: 1f, tries: 30),
                Retry(4f, () => ChargeReady("the second plant"), every: 1f, tries: ChargeWait),
                Do(() => Plant(Mine2At)),
                Retry(1f, () =>
                {
                    int n = MineCount();
                    if (n != _n0 + 2) return false;
                    Expect(true, $"second mine planted at t={_t:F0}s: count {n}");
                    _plantedAt = _t;
                    return true;
                }, every: 1f, tries: 30),
                // the cap row: 6 s after the second mine, past its 3 s cooldown and 1.5 s step, and with a charge (fix2: waited
                // for), so only the cap can refuse the third plant
                Retry(6f, () =>
                {
                    if (IgContent.MineCap != _n0 + 2) { Log.LogInfo($"[M25] skipped: cap row (it needs M25MineCap = {_n0 + 2}; the cap is {IgContent.MineCap})"); return true; }
                    if (!ChargeReady("the third plant")) return false;
                    var a = Ability(_c, IgContent.AbiMines);
                    _capCharges = Charges(_c, IgContent.AbiMines);
                    Log.LogInfo($"[M25] Lay Mines before the third plant: state {a?.State}, cooldown {a?.Cooldown}, enabled {a?.Enabled}, conditions valid {a?.Valid}, charges {_capCharges}");
                    ExpectI(_capCharges >= 1, $"Lay Mines has a charge left for the third plant: {_capCharges} (a refusal for want of charges would prove nothing)");
                    Plant(Mine3At);
                    return true;
                }, every: 1f, tries: ChargeWait),
                After(1.5f, () =>
                {
                    if (IgContent.MineCap != _n0 + 2) return;
                    // PlanPending (01C3A7F0) stores ExecutionConditionsValid when it plans the order and leaves on false (m25 3-mines
                    // §2.2); [I] that the state read here holds that flag after the refused order
                    var a = Ability(_c, IgContent.AbiMines);
                    ExpectI(a.HasValue && !a.Value.Valid, $"the cap condition refused the third plant: Lay Mines conditions valid {a?.Valid}, state {a?.State}, cooldown {a?.Cooldown}");
                }),
                After(6.5f, () =>
                {
                    if (IgContent.MineCap != _n0 + 2) return;
                    int n = MineCount(), ch = Charges(_c, IgContent.AbiMines);
                    Expect(n == _n0 + 2, $"a third plant is refused at the cap {IgContent.MineCap}: count {n} 8 s after the order");
                    ExpectI(ch >= _capCharges, $"the refused plant used no charge: {_capCharges} -> {ch}");
                }),
                Do(() => ShotAt(Mine1At, float.NaN, "mines")));
            var r9b = On("R9b mines persist", () => r9.Done && (_plantedAt < 0 || _t >= _plantedAt + 130f),
                Do(() =>
                {
                    if (!Needs(_plantedAt >= 0, "two planted mines")) { _skipTrigger = true; return; }
                    int n = MineCount(), want = _n0 + 2;
                    float age = _t - _plantedAt;
                    if (n == want) { Expect(true, $"mines persist {age:F0} s after planting (a vanilla mine expires at 120 s): count {n}"); return; }
                    _skipTrigger = true;   // the trigger row needs exactly the two mines
                    if (n == _n0 + 1)
                        ExpectI(false, $"one mine gone before the persistence check: count {n} (expected {want}); a raider likely set it off (see the kill lines); the trigger row is skipped");
                    else if (n <= _n0)
                        Expect(false, $"both mines gone {age:F0} s after planting: count {n} (expected {want}); expired? (a vanilla mine lasts 120 s; raiders are killed 70 m out and the mines are 12 m apart); the trigger row is skipped");
                    else Expect(false, $"more mines than the two planted: count {n} (expected {want}); the trigger row is skipped");
                }));
            _side.Add(r9b);
            _side.Add(On("R9c mine trigger", () => r9b.Done,
                Do(MineTriggerStart),
                Retry(1f, MineTriggerCount, every: 1f, tries: 15),
                Do(MineTriggerEnd)));
            var r10 = On("R10 T2 spends (Forward Command, pad, emplacement)", When(() => !IgContent.TiersReady || Finished(_tactica)),
                Happened(() => IgContent.TiersReady, "the tiers", () => Finished(_tactica), "Tactica Control finished"),
                After(GateDelay, TacticaGates),
                Do(() => { if (IgContent.ForwardReady) { Select(_a); Quiet(3.5f); } }),
                After(1f, () => { if (IgContent.ForwardReady) { Snapshot(); Construct(IgContent.ConForward, FwdAt, false); } }),
                After(1.5f, () => { if (IgContent.ForwardReady) ExpectPaid("Forward Command", 400f, 40f); }),
                After(0.5f, () =>
                {
                    if (!IgContent.PadReady) return;
                    // queued: B may still be building the Aegis; a queued placement still places the ghost and pays at once (m24 R18)
                    Select(_b);
                    Snapshot();
                    Quiet(2.5f);
                    Construct(IgContent.ConValkyriePad, PadAt, true);
                    _padOrdered = true;
                }),
                After(1.5f, () => { if (IgContent.PadReady) ExpectPaid("Valkyrie Landing Pad", 200f, 30f); }),
                After(0.5f, () =>
                {
                    if (!IgContent.EmplacementReady) return;
                    Select(_c);
                    Snapshot();
                    Quiet(2.5f);
                    Construct(IgContent.ConEmplacement, EmplAt, true);
                    _emplOrdered = true;
                }),
                After(1.5f, () => { if (IgContent.EmplacementReady) ExpectPaid("Heavy Weapons Emplacement", 450f, 80f); }));
            var padBuild = BuildChain("R14a pad build", r10, () => _padOrdered, IgContent.ValkyriePad, PadAt, () => _b, "B", id => _pad = id);
            _side.Add(padBuild);
            var emplBuild = BuildChain("R15a emplacement build", r10, () => _emplOrdered, IgContent.Emplacement, EmplAt, () => _c, "C", id => _empl = id);
            _side.Add(emplBuild);
            var r13 = On("R13 Forward Command finished", When(() => !IgContent.ForwardReady || _fc < 0 || Finished(_fc)),
                Happened(() => IgContent.ForwardReady && _fc >= 0, "the placed Forward Command", () => Finished(_fc), "the Forward Command finished"),
                After(GateDelay, ForwardFinished),
                Do(() => { Select(_fc); Quiet(3.5f); }),
                Retry(1.5f, ForwardCards),
                After(1f, () =>
                {
                    _fcCadiansBefore.Clear();
                    _fcCadiansBefore.AddRange(Units(IgContent.Cadians));
                    ProductionProbe.LogAndQueueAt(Log, Slot, _fc, IgContent.Cadians);
                    _fcQueuedAt = _t;
                    ShotAt(Pos(_fc), float.NaN, "Forward Command");
                }));
            _side.Add(On("R13b Forward Command production", () => r13.Done,
                Do(() => Needs(_fcQueuedAt >= 0, "the Forward Command's Cadian order")),
                Retry(1f, () =>
                {
                    foreach (int u in Units(IgContent.Cadians))
                        if (!_fcCadiansBefore.Contains(u) && Dist(Pos(u), FwdAt) <= 40f)
                        {
                            Expect(true, $"a Cadian squad #{u} trained at the Forward Command {_t - _fcQueuedAt:F0} s after the order ({Dist(Pos(u), FwdAt):F1} from it)");
                            return true;
                        }
                    return false;
                }, every: 1f, tries: 30)));
            // fix2: a second Bunker and Aegis beside the first ones (Enginseer A is idle once the Forward Command stands): own
            // registrations, own scene objects, no scene key while a ghost or site, independent occupancy. R16 waits for it.
            var r13c = On("R13c second Bunker and Aegis", () => r13.Done,
                Do(() =>
                {
                    if (!Needs(IgContent.BunkerReady && IgContent.AegisReady && _a >= 0, "the Bunker, the Aegis or Enginseer A")) return;
                    if (!Needs(!IgContent.EmplacementReady, "a free plot for the second Bunker (the emplacement's)")) return;
                    Select(_a);
                    Quiet(2.5f);
                    Construct(IgContent.ConBunker, Bunker2At, false);
                }),
                After(1f, () =>
                {
                    Select(_a);   // queued behind the second Bunker
                    Quiet(2.5f);
                    Construct(IgContent.ConAegis, Aegis2At, true);
                }),
                Retry(1f, () =>
                {
                    _bunker2 = Near(IgContent.Bunker, Bunker2At);
                    _aegis2 = Near(IgContent.Aegis, Aegis2At);
                    if (_bunker2 < 0 || _aegis2 < 0 || _bunker2 == _bunker || _aegis2 == _aegis) return false;
                    Log.LogInfo($"[M25] second Bunker #{_bunker2} ({Phase(_bunker2)}), second Aegis #{_aegis2} ({Phase(_aegis2)})");
                    if (Phase(_bunker2) == StructurePhase.GhostPreview) ShotAt(Bunker2At, float.NaN, "second Bunker ghost (Hammerfall hologram)");
                    return true;
                }, every: 1f, tries: 15),
                Retry(0f, () => FinishedIn(_bunker2, "second Bunker"), every: 1f, tries: 150),
                Retry(0f, () => FinishedIn(_aegis2, "second Aegis"), every: 1f, tries: 90),
                Do(() => _sidTries = 0),
                Retry(0f, () => { bool ok = false; return Registered(_bunker2, "second Bunker", out _bunker2Sid, ref ok); }, every: 1f, tries: 30),
                Do(() => _sidTries = 0),
                Retry(0f, () => { bool ok = false; return Registered(_aegis2, "second Aegis", out _aegis2Sid, ref ok); }, every: 1f, tries: 30),
                Do(TwoFortifications));
            _side.Add(r13c);
            return new List<Seq>
            {
                Row(2f, "R1 select Enginseer A (IgHud keeps the HUD reference)", Do(() =>
                {
                    _a = FirstUnit(IgContent.Enginseer);
                    if (_a < 0) { Expect(false, "an Enginseer on the field"); return; }
                    Select(_a);
                }), After(1.5f, () => Expect(IgHud.ContextMenu != null, "IgHud stores the context menu for m25"))),
                Row(3f, "R2 setup", Do(Setup)),
                Row(5f, "R3 resources and Enginseers B and C", Do(SpawnEnginseers), Retry(1f, FindEnginseers)),
                Row(8f, "R4 Enginseer panel", Do(() => { Select(_a); Quiet(3.5f); }), Retry(1.5f, PanelCards, every: 1f, tries: 8), After(2f, () => { })),
                r5,
                On("R6 Bunker build", When(() => !IgContent.BunkerReady || (_bunker = Near(IgContent.Bunker, BunkerAt)) >= 0),
                    Happened(() => IgContent.BunkerReady, "the Bunker", () => _bunker >= 0, "a Bunker placed at the target"),
                    Do(() => ExpectPlacedAsGhost(_bunker, "Bunker")),
                    Retry(0f, () => BuiltBy(_bunker, _b, "B", "Bunker"), every: 1f, tries: 60),
                    Retry(0f, () => FinishedIn(_bunker, "Bunker"), every: 1f, tries: 60)),
                On("R7 Bunker garrison", When(() => !IgContent.BunkerReady || Finished(_bunker)),
                    Happened(() => IgContent.BunkerReady && _bunker >= 0, "the Bunker", () => Finished(_bunker), "the Bunker finished"),
                    Do(() => _sidTries = 0),
                    Retry(0f, () => Registered(_bunker, "Bunker", out _bunkerSid, ref _bunkerSidOk), every: 1f, tries: 30),
                    Do(() => ExpectSceneKey(_bunker, "Bunker", IgContent.BunkerLook == IgContent.BunkerLooks.Dome)),   // fix2
                    Do(BunkerGarrisonOrder),
                    Retry(1f, BunkerGarrisoned, every: 1f, tries: 30),
                    Do(BunkerProtection)),
                On("R8 Aegis cover", When(() => !IgContent.AegisReady || ((_aegis = Near(IgContent.Aegis, AegisAt)) >= 0 && Finished(_aegis))),
                    Happened(() => IgContent.AegisReady, "the Aegis Defence Line", () => _aegis >= 0 && Finished(_aegis), "the Aegis Defence Line finished"),
                    Do(() => { ExpectPlacedAsGhost(_aegis, "Aegis"); _sidTries = 0; }),
                    Retry(0f, () => { bool ok = false; return Registered(_aegis, "Aegis", out _aegisSid, ref ok); }, every: 1f, tries: 30),
                    Do(() => ExpectSceneKey(_aegis, "Aegis", IgContent.AegisLook == IgContent.AegisLooks.Cuvva)),   // fix2
                    Do(AegisCoverOrder),
                    Retry(1f, () =>
                    {
                        if (!Battle.ManableStructureSystem.IsInManableStructureOfType(_shock, ManableStructureType.Cover)) return false;
                        Expect(true, $"Shock Troops #{_shock} in cover at the Aegis #{_aegis} (t={_t:F0}s)");
                        return true;
                    }, every: 1f, tries: 30),
                    Do(AegisFacing)),
                r9,
                r10,
                On("R11 Forward Command placed", When(() => !IgContent.ForwardReady || (_fc = Near(IgContent.ForwardCommand, FwdAt)) >= 0),
                    Happened(() => IgContent.ForwardReady, "the Forward Command", () => _fc >= 0, "a Forward Command placed at the target"),
                    Do(ForwardGhost),
                    After(GateDelay, () =>
                    {
                        var g = ConGate(IgContent.ConForward);
                        Expect(g.Count == 2 && g.Parts[0] && !g.Parts[1], $"Forward Command gates with its ghost placed (the limit counts ghosts): {g.Text}");
                        ShotAt(FwdAt, float.NaN, "Forward Command ghost and outline");
                    })),
                On("R12 Forward Command site", When(() => !IgContent.ForwardReady || _fc < 0 || Phase(_fc) == StructurePhase.ConstructionSite || Finished(_fc)),
                    Happened(() => IgContent.ForwardReady && _fc >= 0, "the placed Forward Command", () => Phase(_fc) == StructurePhase.ConstructionSite,
                        "the Forward Command site"),
                    Retry(0f, () =>
                    {
                        if (!BuiltBy(_fc, _a, "A", "Forward Command")) return false;
                        // in the same step as the site was seen: it may be finished, and an HQ, before the next one runs
                        if (Phase(_fc) == StructurePhase.ConstructionSite)
                            Expect(!SkirmishScriptingOutcome.IsHeadquarter(_fc), $"the Forward Command site #{_fc} is no headquarters for the defeat rule (current phase)");
                        return true;
                    }, every: 1f, tries: 15)),
                r13,
                On("R14 Valkyrie Landing Pad", () => padBuild.Done,
                    Do(PadFinished),
                    // fix3: still ordered straight from the Aegis cover, as a player would. Run 3: the squad walked from 63.6 m to
                    // 15.2 m and stood there for 54 s, never an occupant, while fresh squads entered from 14 m; the enter order's
                    // path gates were not logged, so the cause is open (fix3-pad.md §3). PadStallWatch now logs them (PathWhy) when
                    // the squad stands still and recovers: a plain re-order (a player's re-click), then a step back to PadStage
                    Do(() => { _padReorders = 0; _padStillAt = null; _padStaging = false; PadEnterOrder(_shock, "Shock Troops"); }),
                    // run 1 fix: the order gate run 1 never showed (without it the order ends at once, no move, no log)
                    After(1.5f, () => Expect(UnitOf(_shock)?.CanEnterStructure == true,
                        $"Shock Troops #{_shock} may enter structures (EntererData sign-in): {PadWhy(_shock)}")),
                    Retry(0f, () =>
                    {
                        if (!Battle.ReserveSystem.IsUnitInReserve(_shock)) { PadWhyEvery(_shock); PadStallWatch(_shock, "Shock Troops"); return false; }
                        Expect(true, $"Shock Troops #{_shock} entered the pad and are in the reserve (t={_t:F0}s, {_padReorders} recovery order(s), entries by the front rank: {IgContent.PadDoor.Entries})");
                        // from the Aegis, 62 m away: the way on which every squad stood still before the pad until the final test
                        Expect(_padReorders == 0, $"one order is enough to bring Shock Troops #{_shock} into the pad");
                        // fix3: a reservist that entered through the pad keeps its place there until it deploys (007CF7E0)
                        ExpectI(PadOccupant(_shock), $"Shock Troops #{_shock} stay an occupant of the pad while in the reserve: occupants [{Occupants(PadState())}]");
                        return true;
                    }, every: 1f, tries: 80),   // run 3: 16 s from the Aegis to the stop; + two 8 s stalls and the walk back
                    Do(PadReservist),
                    Retry(0f, PadDeploy, every: 1f, tries: PadDeployTries + 2),   // PadDeploy itself deploys at its PadDeployTries-th call
                    Do(() => { _flights = Models.ModelSwap.Flights; ShotAt(PadAt, 0.45f, "the pick-up at the pad"); }),
                    // the craft that brings them comes 25 to 29 s after the order, and the game only draws it where the camera looks
                    After(18f, () => ShotAt(_deployAt, 0.9f, "the landing zone")),
                    Retry(1f, () =>
                    {
                        if (Battle.ReserveSystem.IsUnitInReserve(_shock)) return false;
                        Expect(true, $"Shock Troops #{_shock} left the reserve by air (t={_t:F0}s)");
                        ShotAt(_deployAt, 0.9f, "the craft unloads");
                        return true;
                    }, every: 1f, tries: 40),
                    After(5f, () =>
                    {
                        bool known = Stats(_shock, out float _, out float max);
                        float hp = Health(_shock);
                        ExpectI(Dist(Pos(_shock), _deployAt) <= 25f && known && hp >= max - 1f,
                            $"Shock Troops #{_shock} delivered at the target: {Dist(Pos(_shock), _deployAt):F1} away, health {hp}/{max}");
                        // fix3: read after the delivery, not when the reserve lets go (the deployed message may come later [I])
                        ExpectI(!PadOccupant(_shock), $"the pad frees Shock Troops #{_shock}'s place on deployment (007CF7E0): occupants [{Occupants(PadState())}]");
                        if (Models.ModelSwap.Loaded.Contains("valkyrie")) ExpectI(Models.ModelSwap.Flights > _flights, $"a Valkyrie brings Shock Troops #{_shock} ({Models.ModelSwap.Flights - _flights} flights seen)");
                        ShotAt(_deployAt, 0.45f, "delivered by air");
                    })),
                On("R14b pad capacity", () => true,
                    Do(() => { if (Needs(IgContent.PadReady && _pad >= 0 && Finished(_pad), "the finished pad")) { _emptyTries = 0; _shockAwayAt = -1f; } }),
                    // R14's squad must be gone and the pad empty: reserved units stay occupants of the pad until they deploy (fix3,
                    // 007CF7E0), else only two Cadian squads fit and the capacity check would fail for another reason (run 3 waited
                    // for reserve slots instead, which pad entries never use). Up to 30 s (the place frees after the delivery); then
                    // the row stops, saying why
                    Retry(0f, () =>
                    {
                        bool shockIn = _shock >= 0 && Battle.ReserveSystem.IsUnitInReserve(_shock);
                        int occ = PadOccupants();
                        if (shockIn || occ > 0)
                        {
                            if (++_emptyTries < 30) return false;
                            if (!shockIn) ExpectI(false, $"the pad keeps {occ} occupant(s) 30 s after R14's squad left: [{Occupants(PadState())}]");
                            Needs(false, $"an empty pad (Shock Troops in the reserve {shockIn}, {occ} occupants)");
                            return true;
                        }
                        // fix3: R14's squad, if it still stands by the pad (R14 failed), walks away first (up to 6 s), so it can neither
                        // enter with the Cadian squads nor stand on their spawn points (run 3: on the middle one)
                        if (_shock >= 0 && Dist(Pos(_shock), new Vector2D(PadAt.X, PadAt.Y - 14f)) <= 12f)
                        {
                            if (_shockAwayAt < 0f)
                            {
                                _shockAwayAt = _t;
                                Select(_shock);
                                Quiet(3f);
                                Battle.Instance.RequestMove(DeployBase, new Vector2D(1f, 0f), -1, false);
                                Log.LogInfo($"[M25] Shock Troops #{_shock} sent away from the pad to ({DeployBase.X:F1}, {DeployBase.Y:F1}) before the Cadians spawn");
                            }
                            if (_t - _shockAwayAt < 6f) return false;
                        }
                        _cadiansBefore.Clear();
                        _cadiansBefore.AddRange(Units(IgContent.Cadians));
                        for (int i = 0; i < 3; i++) Spawn(IgContent.Cadians, Slot, new Vector2D(PadAt.X - 6f + 6f * i, PadAt.Y - 14f));
                        return true;
                    }, every: 1f, tries: 40),
                    Retry(1f, () =>
                    {
                        _padSquads.Clear();
                        foreach (int u in Units(IgContent.Cadians)) if (!_cadiansBefore.Contains(u)) _padSquads.Add(u);
                        if (_padSquads.Count < 3) return false;
                        _padSquads.Sort();
                        _padSquads.RemoveRange(3, _padSquads.Count - 3);
                        Log.LogInfo($"[M25] spawned Cadians for the pad: #{string.Join(", #", _padSquads)}");
                        return true;
                    }, every: 1f, tries: 10),
                    Do(() => { _padEnterAt = _t; EnterPad(0); }),
                    After(1f, () => EnterPad(1)),
                    After(1f, () => EnterPad(2)),
                    After(1.5f, () =>
                    {
                        _padWhyNext = 0f;
                        // the first squad (14 m out, ordered 3.5 s ago) may already be in the reserve, which proves the flag; a
                        // reservist's Unit need not stay readable (AddUnit 0322C6C0 moves its members to the deploy system)
                        foreach (int u in _padSquads)
                        {
                            bool inRes = Battle.ReserveSystem.IsUnitInReserve(u);
                            Expect(inRes || UnitOf(u)?.CanEnterStructure == true,
                                $"Cadians #{u} may enter structures (EntererData sign-in){(inRes ? ", already in the reserve" : "")}: {PadWhy(u)}");
                        }
                    }),
                    Retry(0f, () =>
                    {
                        // fix3 (run 3 waited for IsReserveFull, which pad entries never reach): the pad is full by its own occupants
                        // (UnitSlots 3); its entries take no reserve slot (a Thunderhawk reservist with an entrance, 031BA9D2)
                        int occ = PadOccupants();
                        bool full = occ >= 0 ? occ >= IgContent.PadCapacity : PadBlocked();
                        if (!_padSquads.TrueForAll(u => Battle.ReserveSystem.IsUnitInReserve(u)) || !full)
                        { PadWhyEvery(_padSquads.ToArray()); return false; }
                        _padEntry = _t - _padEnterAt;   // the fourth squad's refusal is watched for twice this (FourthRefused)
                        int used = Battle.ReserveSystem.GetUsedReserveSlotsCount((BattleSlotId)Slot);
                        bool resFull = Battle.ReserveSystem.IsReserveFull((BattleSlotId)Slot);
                        Expect(true, $"three Cadian squads in the reserve and the pad full ({occ} occupants of {IgContent.PadCapacity}: " +
                                     $"[{Occupants(PadState())}], full or cooling {PadBlocked()}, t={_t:F0}s, {_padEntry:F0} s after the first order)");
                        Expect(used == 0 && !resFull, $"pad entries take no reserve slot (Thunderhawk with an entrance, 031BA9D2): {used} used, reserve full {resFull}");
                        return true;
                    }, every: 1f, tries: 30),
                    Do(() =>
                    {
                        _cadiansBefore.Clear();
                        _cadiansBefore.AddRange(Units(IgContent.Cadians));
                        Spawn(IgContent.Cadians, Slot, new Vector2D(PadAt.X, PadAt.Y - 14f));
                    }),
                    Retry(1f, () =>
                    {
                        foreach (int u in Units(IgContent.Cadians)) if (!_cadiansBefore.Contains(u)) { _fourth = u; break; }
                        return _fourth >= 0;
                    }, every: 1f, tries: 10),
                    Do(() =>
                    {
                        Select(_fourth);
                        Quiet(3f);
                        Battle.Instance.RequestEnterStructure(_pad);
                        _fourthAt = _t;
                        _fourthWait = Math.Max(10f, 2f * _padEntry + 2f);
                        Log.LogInfo($"[M25] a fourth Cadian squad #{_fourth} ordered into the full pad; watched for {_fourthWait:F0} s (twice the {_padEntry:F0} s the first three took, + 2; at least 10)");
                    }),
                    Retry(1f, FourthRefused, every: 1f, tries: 90),
                    After(10f, () =>
                    {
                        float moved = _fourthFrom.HasValue ? Dist(Pos(_fourth), _fourthFrom.Value) : -1f;
                        ExpectI(moved >= 5f, $"the refused squad #{_fourth} is not stuck: moved {moved:F1} in 10 s");
                    })),
                On("R15 Heavy Weapons Emplacement", () => emplBuild.Done,
                    Do(() =>
                    {
                        if (!Needs(IgContent.EmplacementReady && _empl >= 0 && Finished(_empl), "the finished emplacement")) return;
                        bool known = Stats(_empl, out float armour, out float hp);
                        ExpectI(known && Near(hp, 3000f) && Near(armour, 8f), $"emplacement #{_empl}: max health {hp} (current {Health(_empl):F0}), armour {armour} (expected 3000, 8)");
                    }),
                    Retry(0f, () => Buy(_empl, IgContent.UpgEmplacementFlamer)),
                    After(1.5f, () => ExpectPaid("heavy flamer refit", 100f, 0f)),
                    After(17f, () =>
                    {
                        var found = Structures(IgContent.EmplacementFlamer);
                        var f = found.Find(x => Dist(x.At, EmplAt) <= 15f);
                        StructureSimulationData sim = null;
                        AbstractSimulationData<StructureSimulationData>.TryGetEntry(IgContent.EmplacementFlamer, out sim);
                        Expect(f.At.HasValue && f.Phase == StructurePhase.FinishedStructure && sim?.Faction == KingArt.BattleLib.Config.Faction.ImperialGuard,
                            $"the emplacement converted to {IgContent.EmplacementFlamer}: {Describe(found, EmplAt)}, faction {sim?.Faction}");
                        ShotAt(EmplAt, float.NaN, "heavy flamer emplacement");
                    })),
                // fix2: after R13c (it reads the first Bunker's occupants); BunkerKilled ends itself
                On("R16 bunker loss", () => r13c.Done || _t >= GiveUpAt, Do(BunkerKill), Retry(1f, BunkerKilled, every: 1f, tries: BunkerKillTries + 2)),
                // fix2: the lost Bunker rebuilt on its plot (its tower model may come back from the pool with the first one's scene id)
                On("R16b rebuilt Bunker", () => true,
                    Do(() =>
                    {
                        if (!Needs(IgContent.BunkerReady && _bunkerGone && _a >= 0, "a lost Bunker to rebuild")) return;
                        Select(_a);
                        Quiet(2.5f);
                        Construct(IgContent.ConBunker, BunkerAt, false);
                    }),
                    Retry(1f, () =>
                    {
                        // the first one left the list (_bunkerGone), so any Bunker on its plot is the new one (even with a reused id)
                        var b = Structures(IgContent.Bunker).Find(x => x.Id != _bunker2 && Dist(x.At, BunkerAt) <= 15f);
                        if (!b.At.HasValue) return false;
                        _bunker3 = b.Id;
                        Log.LogInfo($"[M25] rebuilt Bunker #{_bunker3} ({b.Phase})");
                        return true;
                    }, every: 1f, tries: 15),
                    Retry(0f, () => FinishedIn(_bunker3, "rebuilt Bunker"), every: 1f, tries: 120),
                    Do(() => _sidTries = 0),
                    Retry(0f, () => { bool ok = false; return Registered(_bunker3, "rebuilt Bunker", out _bunker3Sid, ref ok); }, every: 1f, tries: 30),
                    Do(RebuiltBunkerOrder),
                    Retry(1f, () =>
                    {
                        int e = -1;
                        if (!Battle.ManableStructureSystem.IsInManableStructure(_cad, out e) || e != _bunker3) return false;
                        Expect(true, $"Cadians #{_cad} garrison the rebuilt Bunker #{_bunker3} (t={_t:F0}s)");
                        return true;
                    }, every: 1f, tries: 30)),
                Row(0f, "R17 isolation", Do(Isolation)),
                On("R18 end", () => _side.TrueForAll(s => s.Done) || _t >= Math.Max(GiveUpAt, _plantedAt + 170f), Do(End)),
            };
        }

        private static Vector2D? _fourthFrom;

        // ---- the heartbeat -----------------------------------------------------------------------------------

        private static bool Heartbeat(float t)
        {
            if (t < _nextBeat) return false;
            int tick = Battle.Instance.CurrentTick;
            if (_lastTick >= 0)
            {
                int d = tick - _lastTick;
                if (d < (int)TicksPerSecond)
                {
                    Expect(false, $"simulation stalled at t={t:F0}s: {d} ticks in {t - _lastBeatAt:F1} s");
                    Finish();
                    return true;
                }
                _beats++;
                _minBeat = Math.Min(_minBeat, d);
                if (t >= _nextRateLog)
                {
                    _nextRateLog = t + 60f;
                    Log.LogInfo($"[M25] t={t:F0}s simulation rate: {d} ticks in {t - _lastBeatAt:F1} s (160 per 10 s nominal)");
                }
            }
            _lastTick = tick;
            _lastBeatAt = t;
            _nextBeat = t + 10f;
            return false;
        }

        // ---- R2 setup (t = 3) -----------------------------------------------------------------------------------

        private static void Part(string name, Action a)
        {
            try { a(); }
            catch (Exception e) { Expect(false, $"setup {name} threw: {e}"); }
        }

        private static void Setup()
        {
            _setup = true;
            _nextKill = 8f;
            _orkHqs = OrkHqs();
            _cad = FirstUnit(IgContent.Cadians);
            _shock = FirstUnit(IgContent.ShockTroops);
            Log.LogInfo($"[M25] starting squads: Cadians #{_cad} ({Units(IgContent.Cadians).Count}), Shock Troops #{_shock} ({Units(IgContent.ShockTroops).Count})");
            FindBuildings();
            // (a) the parts
            Log.LogInfo($"[M25] switches: ForwardCommandIsHq {IgContent.ForwardCommandIsHq}, BunkerLook {IgContent.BunkerLook}, AegisLook {IgContent.AegisLook}, " +
                        $"Emplacement {IgContent.EmplacementOn}; mine cap {IgContent.MineCap} ({IgContent.MineCapGuards} guards)");
            var parts = new List<(bool, string)>
            {
                (IgContent.ForwardReady, "the Forward Command"), (IgContent.PadReady, "the Valkyrie Landing Pad"), (IgContent.BunkerReady, "the Bunker"),
                (IgContent.MinesReady, "the Mine Field"), (IgContent.TiersReady, "the M2.2 tiers"), (IgContent.WargearReady, "the M2.3 wargear"),
            };
            if (IgContent.AegisLook != IgContent.AegisLooks.Off) parts.Add((IgContent.AegisReady, "the Aegis Defence Line"));
            if (IgContent.AegisLook == IgContent.AegisLooks.Off && IgContent.EmplacementOn) parts.Add((IgContent.EmplacementReady, "the Heavy Weapons Emplacement"));
            foreach (var (ready, what) in parts) Expect(ready, $"{what} loaded");
            // (b) texts
            Part("(b)", SetupTexts);
            // (c) the simulation panel
            Part("(c)", () =>
            {
                var listed = EnginseerConstructions(_a);
                var want = LayoutB();
                Expect(string.Join(",", listed) == string.Join(",", want) && string.Join(",", want) == string.Join(",", IgContent.EnginseerPanel) && listed.Count <= 10,
                    $"Enginseer A's options [{string.Join(", ", listed)}] (expected {string.Join(", ", want)}; registered {string.Join(", ", IgContent.EnginseerPanel)}; at most 10)");
            });
            // (d) the M2.5 construction options
            Part("(d)", () =>
            {
                foreach (var (con, ready, r, p, gate) in new[]
                         {
                             (IgContent.ConBunker, IgContent.BunkerReady, 125f, 15f, ""), (IgContent.ConAegis, IgContent.AegisReady, 60f, 0f, ""),
                             (IgContent.ConForward, IgContent.ForwardReady, 400f, 40f, "FT"), (IgContent.ConValkyriePad, IgContent.PadReady, 200f, 30f, "FT"),
                             (IgContent.ConEmplacement, IgContent.EmplacementReady, 450f, 80f, "F"),
                         })
                {
                    if (!ready) continue;
                    var m = ConOption(con);
                    var d = m?._data;
                    Expect(m != null && m.Status == ConstructionOptionModel.ConstructionOptionStatus.Visible && d != null && d.Faction == KingArt.BattleLib.Config.Faction.ImperialGuard
                           && d.Provider == ConstructionOptionProvider.Unit && CostOf(m.BuildCost, ResourceType.Requisition) == r && CostOf(m.BuildCost, ResourceType.Power) == p,
                        $"{con}: status {m?.Status}, faction {d?.Faction}, provider {d?.Provider}, cost {(m == null ? "-" : CostText(m.BuildCost))} (expected Visible, 5, Unit, {r}/{p})");
                    var g = ConGate(con);
                    string parts2 = string.Join("", g.Parts.ConvertAll(x => x ? "T" : "F"));
                    Expect(gate == "" ? !g.Has : g.Has && parts2 == gate, $"{con} gates at the start: {g.Text} (expected {(gate == "" ? "none" : gate)})");
                }
            });
            // (e) slot 2
            Part("(e)", () =>
            {
                var has = new List<string>();
                foreach (var con in M25Cons)
                {
                    ConstructionOptionModel m = null;
                    if (Battle.ConstructionSystem.TryGetConstructionOptionByIdentifier((BattleSlotId)Enemy, con, out m)) has.Add(con);
                }
                UpgradeOptionId o = UpgradeOptionId.Invalid;
                bool mines = Battle.UpgradeSystem.TryGetUpgradeOptionId((BattleSlotId)Enemy, IgContent.UpgMines, out o);
                ReserveId r = default;
                bool reserve = Battle.ReserveSystem.HasReserve((BattleSlotId)Enemy, out r);
                Expect(has.Count == 0 && !mines && !reserve, $"slot 2 has no M2.5 option [{string.Join(", ", has)}], no {IgContent.UpgMines} ({mines}), no reserve ({reserve})");
            });
            // (f) the reserve: handed out at tick 0 by faction, so it is there before any pad
            Part("(f)", () =>
            {
                ReserveId r = default;
                bool has = Battle.ReserveSystem.HasReserve((BattleSlotId)Slot, out r);
                Expect(has == IgContent.PadReady, $"slot 1 has a reserve: {has} (expected {IgContent.PadReady}: armed at the start)");
                if (!has) return;
                int slots = Battle.ReserveSystem.GetMaxReserveSlots(r);
                ReserveSimulationData d = null;
                bool data = Battle.ReserveSystem.TryGetReserveSimulationData((BattleSlotId)Slot, out d);
                Expect(slots == IgContent.PadReserveSlots && data && d != null && d.Faction == KingArt.BattleLib.Config.Faction.ImperialGuard,
                    $"slot 1's reserve: {slots} slots, data faction {d?.Faction} (expected {IgContent.PadReserveSlots}, ImperialGuard)");
            });
            // (g) the main HQ, read once
            Part("(g)", () =>
            {
                var hqs = new IlList();
                Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)Slot, hqs);
                _hq = hqs.Count > 0 ? hqs[0] : -1;
                Expect(_hq >= 0 && hqs.Count == 1 && SkirmishScriptingOutcome.IsHeadquarter(_hq), $"slot 1 has one headquarters #{_hq} ({hqs.Count} in the HQ list)");
            });
            // (h) the keys the rows spawn or count
            Part("(h)", () =>
            {
                UnitSimulationData u = null;
                ComponentBasedSimulationData c = null;
                Expect(AbstractSimulationData<UnitSimulationData>.TryGetEntry(OrkProbe, out u) && u != null, OrkProbe + " is registered");
                if (IgContent.MinesReady)
                {
                    Expect(AbstractSimulationData<ComponentBasedSimulationData>.TryGetEntry(IgContent.MineCbd, out c) && c != null, IgContent.MineCbd + " is registered");
                    CbdData d = null;
                    bool own = KData.AbstractScriptableData<CbdData>.TryGetData(IgContent.MineCbd, out d) && d != null && c?._authoring?.Pointer == d.Pointer;
                    Expect(own && MineCacheOk(), $"{IgContent.MineCbd}: spawns its own components {own}, component cache {MineCacheOk()} (GetComponent<T> 0148E950 has no null check)");
                }
            });
            // (i) vanilla data untouched
            Part("(i)", () => _vanilla = VanillaReads(check: true));
        }

        private static readonly string[] M25Cons =
            { IgContent.ConBunker, IgContent.ConAegis, IgContent.ConForward, IgContent.ConValkyriePad, IgContent.ConEmplacement };

        /// <summary>The vanilla texts the Guard content still shows: the stems of the clones' sources with the suffixes in use.</summary>
        private static readonly (string[] Stems, string[] Suffixes)[] BorrowedTexts =
        {
            (new[] { "unit_imp_commander_default", "unit_imp_veteran_default", "unit_imp_guardsman_lasgun_default", "unit_imp_sentinel_multilas_default",
                     "unit_imp_sentinel_missile", "unit_imp_sentinel_plasmacannon", "unit_imp_rogaldorntank_oppressor_default",
                     "unit_adm_knightcastellan_standard_default", "bdg_adm_production4_s1", "bdg_imp_ordnance_bombast_s1", "bdg_spm_listeningpost_s1",
                     "bdg_spm_powergenerator_s1", "bdg_spm_powernode_open_s1", "bdg_spm_powernode_edge_s1", "bdg_spm_powernode_corner_s1" },
                new[] { "_name", "_description", "_role" }),
            (new[] { "bdg_imp_production1_s1", "bdg_spm_production1_s1" }, new[] { "_name", "_role" }),
            (new[] { "bdg_spm_listeningpost_s2", "bdg_spm_listeningpost_s3", "bdg_spm_turretsmall_base_s1" }, new[] { "_description", "_role" }),
            (new[] { "unit_adm_datasmith_standard_default", "bdg_spm_researchcenter_s1", "bdg_spm_production2_s1", "bdg_spm_production3_s1",
                     "bdg_adm_shieldsmall_s1", "bdg_ork_cover_s1", "bdg_spm_redeployment_s1", "bdg_spm_turretlarge_base_s1",
                     "bdg_spm_turretlarge_heavyflamer_s1" }, new[] { "_role" }),
            (new[] { "upg_imp_guardsman_flamer", "upg_imp_guardsman_grenadelauncher", "upg_imp_guardsman_meltagun", "upg_imp_guardsman_plasmagun",
                     "upg_spm_turretlarge_heavyflamer" }, new[] { "_name", "_description" }),
            (new[] { "upg_spm_powergenerator1", "upg_spm_powergenerator2", "upg_spm_powergenerator3", "upg_spm_listeningpost",
                     "upg_spm_listeningpost_upgrade1", "upg_spm_listeningpost_upgrade2" }, new[] { "_description" }),
            (new[] { "faction_imperialguard" }, new[] { "_name" }),
        };

        /// <summary>(b): the texts are in, the structures read their own keys, the vanilla keys differ, the donors are untouched.</summary>
        private static void SetupTexts()
        {
            var missing = IgText.MissingKeys();
            Expect(missing != null && missing.Count == 0, missing == null ? "Guard texts: no text table"
                : $"Guard texts readable ({missing.Count} missing{(missing.Count > 0 ? ": " + string.Join(", ", missing) : "")})");
            // a game update can drop a vanilla text (7153 changed the text files). The game reads the fallback language next, so only a
            // key missing from both shows as a raw key
            var borrowed = new List<string>();
            foreach (var (stems, suffixes) in BorrowedTexts)
                foreach (var stem in stems)
                    foreach (var suffix in suffixes) borrowed.Add(stem + suffix);
            var gone = borrowed.FindAll(k => !IgText.HasText(k, orFallback: true));
            Expect(gone.Count == 0, $"the {borrowed.Count} vanilla texts the Guard shows are readable ({gone.Count} missing{(gone.Count > 0 ? ": " + string.Join(", ", gone) : "")})");
            var fallback = borrowed.FindAll(k => !IgText.HasText(k, orFallback: false) && !gone.Contains(k));
            if (fallback.Count > 0) Log.LogInfo($"[M25] shown in the fallback language, no text in the current one: {string.Join(", ", fallback)}");
            var own = new List<string> { IgContent.Hq, IgContent.Barracks, IgContent.Tarantula };
            if (IgContent.ForwardReady) own.Add(IgContent.ForwardCommand);
            if (IgContent.PadReady) own.Add(IgContent.ValkyriePad);
            if (IgContent.BunkerReady) own.Add(IgContent.Bunker);
            if (IgContent.AegisReady) own.Add(IgContent.Aegis);
            if (IgContent.EmplacementReady) { own.Add(IgContent.Emplacement); own.Add(IgContent.EmplacementFlamer); }
            foreach (var id in own)
            {
                var ui = Ui(id);
                string shown = IgText.Localize(id + "_name"), mine = IgText.Text(id + "_name");
                Expect(ui?.LocaKeyNameOverride == id && shown == mine, $"{id}: name stem '{ui?.LocaKeyNameOverride}', shows '{shown}' (expected '{mine}')");
            }
            foreach (var (vanilla, ours) in new[]
                     {
                         ("bdg_imp_production1_s1_name", IgContent.Hq + "_name"), ("bdg_spm_production1_s1_name", IgContent.Barracks + "_name"),
                         ("bdg_spm_listeningpost_s1_name", "bdg_imp_listeningpost_s1_name"), ("bdg_spm_powergenerator_s1_name", IgContent.Generator + "_name"),
                     })
            {
                string v = IgText.Localize(vanilla), o = IgText.Localize(ours);   // a missing key reads as the key itself
                Expect(v != vanilla && o != ours && v != o, $"vanilla '{vanilla}' reads '{v}', ours '{ours}' reads '{o}' (different, both real texts)");
            }
            // the deliberate reuse: the vanilla Forward Command keeps its campaign name, which is our Forward Command's
            string fc = IgText.Localize(IgContent.ForwardCommand + "_name"), p1 = IgText.Localize("bdg_imp_production1_s1_name");
            Expect(fc == p1, $"our Forward Command reads the vanilla Forward Command's name: '{fc}' / '{p1}'");
            if (IgContent.ForwardReady)
            {
                // the role follows ForwardCommandIsHq: "Headquarters" only when it counts as one
                string role = Ui(IgContent.ForwardCommand)?.LocaKeyRoleOverride, want = IgContent.ForwardCommandIsHq ? IgContent.ForwardRoleHq : IgContent.ForwardRoleNotHq;
                string shown = IgText.Localize(role + "_role");
                Expect(role == want && shown != role + "_role", $"the Forward Command's role stem '{role}' reads '{shown}' (expected '{want}' for ForwardCommandIsHq {IgContent.ForwardCommandIsHq})");
            }
            foreach (var id in IgContent.UiDonorsEmpty)
            {
                var ui = Ui(id);
                Expect(ui != null && ui.LocaKeyName == id + "_name" && ui.LocaKeyNameOverride == "" && ui.LocaKeyDescriptionOverride == "",
                    $"vanilla {id} reads its own keys: name key {ui?.LocaKeyName}, overrides '{ui?.LocaKeyNameOverride}'/'{ui?.LocaKeyDescriptionOverride}'");
            }
        }

        /// <summary>(i) and R17: vanilla data the M2.5 clones copy from; returns a print (checked when asked).</summary>
        private static string VanillaReads(bool check)
        {
            var sb = new StringBuilder();
            void Read(string what, string got, string want)
            {
                sb.Append(what).Append('=').Append(got).Append(';');
                if (check) Expect(got == want, $"vanilla {what}: {got} (expected {want})");
            }
            foreach (var (id, want) in new[] { ("rsv_spm_main", "1/5"), ("rsv_nec_main", "3/10") })
            {
                ReserveSimulationData r = null;
                Read(id + " sim", AbstractSimulationData<ReserveSimulationData>.TryGetEntry(id, out r) && r != null ? $"{(int)r.Faction}/{r.MaxReserveSlots}" : "-", want);
            }
            // the converter (AbstractAbilityData.ModifySimulationData 00EB3430) gives every ability one sim condition more than its
            // Unity list, last: an Inverse IsUnitInTransit check. The vanilla planter's Unity list is empty: 1 = 0 + transit.
            // "Before" is IgContent.VanillaPlanterSim (PrepareMines, before any Guard data registered); this read is "after".
            string planterSim = IgContent.PlanterSimPrint();
            Read("abi_spm_phoboscptuniq_bomb_plant", planterSim, IgContent.PlanterSimWant);
            if (check && IgContent.VanillaPlanterSim != null)
                Expect(planterSim == IgContent.VanillaPlanterSim,
                    $"vanilla abi_spm_phoboscptuniq_bomb_plant as before the injection: {planterSim} (before: {IgContent.VanillaPlanterSim})");
            CbdData mine = null;
            Read("com_haywire_mine_cbd components", KData.AbstractScriptableData<CbdData>.TryGetData("com_haywire_mine_cbd", out mine) && mine != null
                ? mine.Components?._list?.Count.ToString() : "-", "12");
            StructureSimulationData sh = null;
            Read("bdg_adm_shieldsmall_s1 finished tags", AbstractSimulationData<StructureSimulationData>.TryGetEntry("bdg_adm_shieldsmall_s1", out sh) && sh?.StructureSimPhases != null
                ? sh.StructureSimPhases[sh.StructureSimPhases.Count - 1]?.GameplayTags?.Length.ToString() : "-", "4");
            Read("bdg_ork_cover_s1 members", Structure("bdg_ork_cover_s1")?.StructureMembers?._list?.Count.ToString() ?? "-", "5");
            var relay = EnterableOf("bdg_spm_redeployment_s1")?.SimulationData;
            Read("bdg_spm_redeployment_s1 enterable", relay == null ? "-" : $"max one {relay.MaxOneUnitIdentifiers?.Count}, conditions {relay.Conditions?.Length ?? 0}", "max one 2, conditions 0");
            // the pad's BuilderPhases edits a copy of the relay's phases: the vanilla relay still drops in and builds itself
            // (a marker first and a self-building site, auto 1.0 [V dump], is what 032C0CA0 reads)
            StructureSimulationData rl = null;
            Read("bdg_spm_redeployment_s1 builds itself", AbstractSimulationData<StructureSimulationData>.TryGetEntry("bdg_spm_redeployment_s1", out rl) && rl != null
                ? rl.CanConstructByItself.ToString() : "-", "True");
            StructureSimulationData tl = null;
            Read("bdg_spm_turretlarge_base_s1 builds itself", AbstractSimulationData<StructureSimulationData>.TryGetEntry("bdg_spm_turretlarge_base_s1", out tl) && tl != null
                ? tl.CanConstructByItself.ToString() : "-", "True");
            foreach (var (id, want) in new[] { ("unit_adm_datasmith_standard_default", "6"), (IgContent.CadiansSource, "5") })
            {
                KData.UnitData u = null;
                Read(id + " cover configurations", KData.AbstractScriptableData<KData.UnitData>.TryGetData(id, out u) && u != null ? u.CoverConfigurations?.Count.ToString() : "-", want);
            }
            foreach (var id in IgContent.UiDonorsEmpty) Read(id + " name key", Ui(id)?.LocaKeyName ?? "-", id + "_name");
            return sb.ToString();
        }

        // ---- R3: Enginseers B and C -------------------------------------------------------------------------

        private static readonly List<int> _engBefore = new List<int>();

        private static void SpawnEnginseers()
        {
            Log.LogInfo("[M25] adding 6000 requisition and 1200 power");
            Cheats.AddResource(ResourceType.Requisition, 6000f);
            Cheats.AddResource(ResourceType.Power, 1200f);
            _engBefore.Clear();
            _engBefore.AddRange(Units(IgContent.Enginseer));
            var at = Pos(_a);
            if (!at.HasValue) { Expect(false, "Enginseer A has a position"); _stopRow = true; return; }
            Spawn(IgContent.Enginseer, Slot, new Vector2D(at.Value.X + 4f, at.Value.Y));
            Spawn(IgContent.Enginseer, Slot, new Vector2D(at.Value.X - 4f, at.Value.Y));
        }

        private static bool FindEnginseers()
        {
            var all = Units(IgContent.Enginseer);
            if (all.Count < 3) return false;
            var added = all.FindAll(u => !_engBefore.Contains(u));
            added.Sort();
            Expect(all.Count == 3 && added.Count == 2, $"three Enginseers: [{string.Join(", ", all)}] (A #{_a})");
            if (added.Count >= 2) { _b = added[0]; _c = added[1]; }
            Log.LogInfo($"[M25] Enginseers: A #{_a}, B #{_b}, C #{_c}");
            return true;
        }

        // ---- R4: the build panel ----------------------------------------------------------------------------

        /// <summary>The card title key of an option: its registered structure's UIEntityData.LocaKeyName (00B70500 -> 00EC7920).</summary>
        private static string TitleKey(string con)
        {
            ConstructionOptionSimulationData c = null;
            if (!AbstractSimulationData<ConstructionOptionSimulationData>.TryGetEntry(con, out c) || c == null) return null;
            return Ui(c.StructureIdentifier)?.LocaKeyName;
        }

        /// <summary>The name keys the cards should show (layout B; the battery keeps its source stem).</summary>
        private static readonly Dictionary<string, string> CardKeys = new Dictionary<string, string>
        {
            [IgContent.ConBarracks] = "bdg_imp_barracks_s1_name", [IgContent.ConTacticaControl] = "bdg_imp_researchcenter_s1_name",
            [IgContent.ConMechCommand] = "bdg_imp_mechanizedcommand_s1_name", [IgContent.ConArmCommand] = "bdg_imp_armouredcommand_s1_name",
            [IgContent.ConForward] = "bdg_imp_forwardcommand_s1_name", [IgContent.ConTarantula] = "bdg_imp_tarantula_s1_name",
            [IgContent.ConBunker] = "bdg_imp_bunker_s1_name", [IgContent.ConAegis] = "bdg_imp_aegis_s1_name",
            [IgContent.ConEmplacement] = "bdg_imp_emplacement_s1_name", [IgContent.ConBattery] = "bdg_imp_ordnance_bombast_s1_name",
            [IgContent.ConValkyriePad] = "bdg_imp_valkyriepad_s1_name",
        };
        /// <summary>The panel as decided (recipe D2, keys I O P [ ] and L ; ' , .), written out here: IgContent.ExpectedPanel comes
        /// from the array the Enginseer is built from, so it agrees with any order. A part that is not in is skipped and the
        /// later cards shift left; the Aegis and the emplacement share a cell (never both).</summary>
        private static List<string> LayoutB()
        {
            bool tiers = IgContent.TiersReady;
            var cells = new[]
            {
                (IgContent.ConBarracks, true), (IgContent.ConTacticaControl, tiers), (IgContent.ConMechCommand, tiers), (IgContent.ConArmCommand, tiers),
                (IgContent.ConForward, IgContent.ForwardReady),
                (IgContent.ConTarantula, true), (IgContent.ConBunker, IgContent.BunkerReady), (IgContent.ConAegis, IgContent.AegisReady),
                (IgContent.ConEmplacement, IgContent.EmplacementReady), (IgContent.ConBattery, IgContent.BatteryReady), (IgContent.ConValkyriePad, IgContent.PadReady),
            };
            return new List<string>(Array.ConvertAll(Array.FindAll(cells, c => c.Item2), c => c.Item1));
        }

        /// <summary>Options gated on Tactica Control or its research, locked at t 8.</summary>
        private static readonly HashSet<string> Gated = new HashSet<string>
        {
            IgContent.ConMechCommand, IgContent.ConArmCommand, IgContent.ConForward, IgContent.ConEmplacement, IgContent.ConBattery, IgContent.ConValkyriePad,
        };

        private static bool PanelCards()
        {
            var items = Hud()?.Construction?.ConstructionItems;
            var cards = new List<ConstructionItemViewModel>();
            var sb = new StringBuilder("[M25] build panel:");
            for (int i = 0; items != null && i < items.Count; i++)
            {
                var c = items[i]?.TryCast<ConstructionItemViewModel>();
                if (c == null || string.IsNullOrEmpty(c.Identifier)) continue;
                cards.Add(c);
                sb.Append($" [{c.Identifier} '{c.Title}' {c._inputAction} image {c.ImageIcon} locked {c.IsLocked} unavailable {c.IsUnavailable}]");
            }
            if (cards.Count == 0) return false;   // the panel may fill a moment after the selection [I]
            Log.LogInfo(sb.ToString());
            var want = LayoutB();
            var ids = cards.ConvertAll(c => c.Identifier);
            Expect(string.Join(",", ids) == string.Join(",", want), $"build panel cards [{string.Join(", ", ids)}] (expected {string.Join(", ", want)})");
            bool keys = true, titles = true, keyStems = true, images = true;
            var bad = new List<string>();
            for (int i = 0; i < cards.Count; i++)
            {
                var c = cards[i];
                keys &= c._inputAction == "Building_Slot_" + i;
                string key = TitleKey(c.Identifier), title = IgText.Localize(key ?? "");
                bool ok = !string.IsNullOrEmpty(c.Title) && !c.Title.EndsWith("_name") && c.Title == title;
                titles &= ok;
                if (!ok) bad.Add($"{c.Identifier} '{c.Title}' vs '{title}'");
                if (!CardKeys.TryGetValue(c.Identifier, out var wantKey) || key != wantKey) { keyStems = false; bad.Add($"{c.Identifier} key {key}"); }
                KData.ConstructionOptionData con = null;
                string card = KData.AbstractScriptableData<KData.ConstructionOptionData>.TryGetData(c.Identifier, out con) ? con?.CardIdentifier : null;
                if (c.ImageIcon != card) { images = false; bad.Add($"{c.Identifier} image {c.ImageIcon} vs {card}"); }
            }
            Expect(keys, $"build panel hotkeys [{string.Join(", ", cards.ConvertAll(c => c._inputAction))}] (expected Building_Slot_0..{cards.Count - 1})");
            Expect(titles && keyStems, $"build panel titles [{string.Join(" | ", cards.ConvertAll(c => c.Title))}]{(bad.Count > 0 ? "; wrong: " + string.Join("; ", bad) : "")}");
            string first = IgText.Text(IgContent.Barracks + "_name");
            Expect(cards[0].Title == first, $"the first card reads '{cards[0].Title}' (expected '{first}')");
            Expect(images, "build panel card images are the options' cards");
            var open = cards.FindAll(c => Gated.Contains(c.Identifier) && !c.IsLocked && !c.IsUnavailable).ConvertAll(c => c.Identifier);
            ExpectI(open.Count == 0, $"the T2/T3 cards are locked or unavailable before Tactica Control{(open.Count > 0 ? ": open [" + string.Join(", ", open) + "]" : "")}");
            ShotAt(Pos(_a), float.NaN, "Enginseer panel");
            return true;
        }

        // ---- R6, R7, R8: Bunker and Aegis ---------------------------------------------------------------------

        /// <summary>True once the structure is a site the given Enginseer works on; a FAILED and true if it finished first.</summary>
        private static bool BuiltBy(int structure, int builder, string name, string what)
        {
            StructureId site = StructureId.Invalid, building = StructureId.Invalid;
            var p = Phase(structure);
            if (p == StructurePhase.FinishedStructure)
            {
                Expect(false, $"{what} #{structure} finished before Enginseer {name} #{builder} was seen building it");
                return true;
            }
            if (p != StructurePhase.ConstructionSite || !Battle.StructureSystem.IsStructure(structure, out site)) return false;
            if (builder < 0 || !Battle.ConstructorSystem.TryGetStructureUnderConstruction(builder, out building) || building != site) return false;
            Expect(true, $"Enginseer {name} #{builder} builds the {what} site #{structure} (t={_t:F0}s)");
            return true;
        }

        private static bool FinishedIn(int structure, string what)
        {
            if (!Finished(structure)) return false;
            Expect(true, $"{what} #{structure} finished (t={_t:F0}s)");
            return true;
        }

        /// <summary>The structure's manable registration: both halves (structure phase, prefab scene information) join in the next
        /// tick, and the prefab half needs the visual model: after 15 s the camera goes there, after 25 s it is a failure.</summary>
        private static bool Registered(int structure, string what, out ManableStructureId sid, ref bool ok)
        {
            sid = default;
            if (Battle.ManableStructureSystem.IsManableStructure(structure, out sid))
            {
                ok = true;
                Expect(true, $"{what} #{structure} registered as a manable structure (t={_t:F0}s)");
                return true;
            }
            if (++_sidTries == 15) { Log.LogInfo($"[M25] {what} #{structure} not manable yet; camera to it"); ShotAt(Pos(structure), float.NaN, what + " (camera for its registration)"); }
            if (_sidTries < 25) return false;
            Expect(false, $"the {what} #{structure} never registered as a {(what.Contains("Bunker") ? "garrison" : "cover")}");
            _stopRow = true;
            return true;
        }

        private static GarrisonType? GarrisonTypeOf(ManableStructureId sid) =>
            Battle.ManableStructureSystem?.TryCast<Assets.Code.Gameplay.ManableStructure.ManableStructureSystem>()?.GetGarrisonType(sid);

        private static void BunkerGarrisonOrder()
        {
            var ms = Battle.ManableStructureSystem;
            var sid = _bunkerSid;
            Expect(ms.GetStructureType(sid) == ManableStructureType.Garrison && ms.IsStructureEmpty(sid) && (int)ms.GetStructureBattleSlotId(sid) == Slot,
                $"Bunker #{_bunker}: type {ms.GetStructureType(sid)}, empty {ms.IsStructureEmpty(sid)}, slot {(int)ms.GetStructureBattleSlotId(sid)} (expected Garrison, empty, 1)");
            var gt = GarrisonTypeOf(sid);
            var wantGt = IgContent.BunkerLook == IgContent.BunkerLooks.Tower ? GarrisonType.Tower : GarrisonType.ShieldSmall;
            ExpectI(gt == wantGt, $"Bunker #{_bunker} garrison type {gt} (expected {wantGt} for the {IgContent.BunkerLook} look)");
            bool known = Stats(_bunker, out float armour, out float hp);
            ExpectI(known && Near(hp, 2000f) && Near(armour, 7f), $"Bunker #{_bunker}: max health {hp} (current {Health(_bunker):F0}), armour {armour} (expected 2000, 7)");
            if (!Needs(_cad >= 0, "the starting Cadians")) return;
            Expect(ms.HasUnitManableStructureConfig(sid, _cad), $"the starting Cadians #{_cad} have a configuration for the Bunker");
            Select(_cad);
            Quiet(3f);
            Battle.Instance.RequestManableStructureInteraction(_bunker, false);
            Log.LogInfo($"[M25] Cadians #{_cad} ordered into the Bunker #{_bunker} ({IgContent.BunkerLook})");
        }

        private static bool BunkerGarrisoned()
        {
            var ms = Battle.ManableStructureSystem;
            int e = -1;
            if (!ms.IsInManableStructureOfType(_cad, ManableStructureType.Garrison) || !ms.IsInManableStructure(_cad, out e) || e != _bunker || ms.IsStructureEmpty(_bunkerSid))
                return false;
            Expect(true, $"Cadians #{_cad} garrison the Bunker #{_bunker} (t={_t:F0}s)");
            return true;
        }

        private static void BunkerProtection()
        {
            var ms = Battle.ManableStructureSystem;
            var at = Pos(_bunker) ?? BunkerAt;
            // The vanilla rule [V 00833E60, 00839150]: for a garrison, IsPositionFacingProtectedSide is "the attacker is OUTSIDE the
            // DefenseInfo arc" (for a cover: inside it), and an arc >= 360 puts every position inside. A garrison gives Full only
            // against an attacker outside its arc, Partial otherwise; AoE is always Partial. Both looks have a 360-degree arc
            // (bdg_com_garrisontower and the AdM shield: direction 0, arc 360, offset (0, 0) [V prefab dumps]), so the occupants get
            // Partial from every side (the weapon's garrisoned-unit fraction, fallback 0.5) and never Full. A broken registration
            // reads otherwise: a zero arc gives Full on every side, a 90/220-degree donor arc Full on some side, no state throws.
            var got = new List<string>();
            bool partial = true, facing = false;
            foreach (var (dx, dy, side) in new[] { (40f, 0f, "+X"), (-40f, 0f, "-X"), (0f, 40f, "+Y"), (0f, -40f, "-Y") })
            {
                var p = new Vector2D(at.X + dx, at.Y + dy);
                var prot = ms.CalculateProtection(_bunkerSid, p, DamageType.WeaponRanged);
                bool f = ms.IsPositionFacingProtectedSide(_bunkerSid, p, false);
                partial &= prot == ManableStructureProtection.PartialProtection;
                facing |= f;
                got.Add($"{side} {prot}{(f ? " (facing)" : "")}");
            }
            var aoe = ms.CalculateProtection(_bunkerSid, new Vector2D(at.X + 40f, at.Y), DamageType.AreaOfEffect);
            Expect(partial && !facing && aoe == ManableStructureProtection.PartialProtection,
                $"Bunker occupants partly protected from every side 40 m out (a 360-degree garrison: Partial, never Full): {string.Join(", ", got)}; AoE {aoe}");
            ExpectI(ms.GarrisonedUnitsHaveLineOfFire(_bunkerSid, new Vector2D(at.X + 20f, at.Y)), "the garrison has a line of fire 20 m out");
            Log.LogInfo($"[M25] Bunker look {IgContent.BunkerLook}");
            ShotAt(at, float.NaN, "bunker garrisoned");
        }

        private static void AegisCoverOrder()
        {
            var ms = Battle.ManableStructureSystem;
            Expect(ms.GetStructureType(_aegisSid) == ManableStructureType.Cover, $"Aegis #{_aegis}: type {ms.GetStructureType(_aegisSid)} (expected Cover)");
            bool known = Stats(_aegis, out float armour, out float hp);
            ExpectI(known && Near(hp, 1500f) && Near(armour, 6f), $"Aegis #{_aegis}: max health {hp} (current {Health(_aegis):F0}), armour {armour} (expected 1500, 6)");
            if (!Needs(_shock >= 0, "the starting Shock Troops")) return;
            Expect(ms.HasUnitManableStructureConfig(_aegisSid, _shock), $"the starting Shock Troops #{_shock} have a configuration for the Aegis");
            Select(_shock);
            Quiet(3f);
            Battle.Instance.RequestManableStructureInteraction(_aegis, false);
            Log.LogInfo($"[M25] Shock Troops #{_shock} ordered into the Aegis #{_aegis} ({IgContent.AegisLook})");
        }

        private static void AegisFacing()
        {
            var ms = Battle.ManableStructureSystem;
            var at = Pos(_aegis) ?? AegisAt;
            bool Facing(float dx, float dy) => ms.IsPositionFacingProtectedSide(_aegisSid, new Vector2D(at.X + dx, at.Y + dy), false);
            bool x1 = Facing(20f, 0f), x2 = Facing(-20f, 0f), y1 = Facing(0f, 20f), y2 = Facing(0f, -20f);
            ExpectI(x1 != x2 || y1 != y2, $"the Aegis protects one side: +X {x1}, -X {x2}, +Y {y1}, -Y {y2}");
            ShotAt(at, float.NaN, "Aegis with a squad");
        }

        // ---- fix2: scene information keys, R13c, R16b ------------------------------------------------------------

        /// <summary>fix2: Bunkers and Aegis lines seen as a ghost or site (NoteSceneKeys), and those whose key
        /// "RuntimeEntityId&lt;id&gt;" was already in the scene-information dictionary then. In runs 1-2 the field generator's
        /// ghost model put it there (ModelInstance.RefreshID 00EECD00 -> 00835050) before the finished tower, whose Start
        /// then logged "Different manableStructures have the same GUID" (AddStructureInfo 0083E250).</summary>
        private static readonly HashSet<int> _keySampled = new HashSet<int>(), _keyEarly = new HashSet<int>();
        private static bool _keyErrorLogged;

        /// <summary>ManableStructureSystem.ScenarioManableStructures: a static Dictionary&lt;string, MSSI&gt; written on the main
        /// thread by MSSI.Start (a signal to AddStructureInfo); string keys, class values.</summary>
        private static Il2CppSystem.Collections.Generic.Dictionary<string, Assets.Code.Gameplay.ManableStructure.ManableStructureSceneInformation> SceneInfos =>
            Assets.Code.Gameplay.ManableStructure.ManableStructureSystem.ScenarioManableStructures;

        /// <summary>Every step (fix2). Never throws: a failure is logged once and the sampling stops.</summary>
        private static void NoteSceneKeys()
        {
            if (_keyErrorLogged) return;
            try
            {
                var d = SceneInfos;
                if (d == null) return;
                foreach (var id in new[] { IgContent.Bunker, IgContent.Aegis })
                    foreach (var b in Structures(id))
                    {
                        if (b.Phase != StructurePhase.GhostPreview && b.Phase != StructurePhase.ConstructionSite) continue;
                        _keySampled.Add(b.Id);
                        if (d.ContainsKey("RuntimeEntityId" + b.Id) && _keyEarly.Add(b.Id))
                            Log.LogInfo($"[M25] t={_t:F0}s scene information key RuntimeEntityId{b.Id} present while {id} #{b.Id} is {b.Phase}");
                    }
            }
            catch (Exception e)
            {
                _keyErrorLogged = true;
                Log.LogWarning($"[M25] scene information keys not readable; sampling stopped: {e.Message}");
            }
        }

        /// <summary>fix2: hard, no key while a ghost or site (the looks with a vanilla ghost, Dome and Cuvva: inferred, the key
        /// is expected early, the vanilla pattern); inferred, the registered scene object holds the key. Not for a rebuilt
        /// Bunker (a pooled tower keeps the first one's id).</summary>
        private static void ExpectSceneKey(int s, string what, bool vanillaGhost)
        {
            bool sampled = _keySampled.Contains(s), early = _keyEarly.Contains(s);
            if (_keyErrorLogged) ExpectI(false, $"{what} #{s}: scene information keys not sampled (see the warning)");
            else if (vanillaGhost) ExpectI(sampled && early, $"{what} #{s}: the vanilla ghost registered its scene information early (the vanilla assertion pattern): sampled {sampled}, early {early}");
            else Expect(sampled && !early, $"{what} #{s}: no scene information key while a ghost or site (no duplicate-GUID assertion): sampled {sampled}, early {early}");
            var go = SceneObject(s);
            bool keyed = false;
            int holder = 0;
            string holderName = "-";
            try
            {
                Assets.Code.Gameplay.ManableStructure.ManableStructureSceneInformation info = null;
                keyed = SceneInfos != null && SceneInfos.TryGetValue("RuntimeEntityId" + s, out info) && info != null;
                if (keyed) { holder = info.gameObject.GetInstanceID(); holderName = info.gameObject.name; }
            }
            catch (Exception e) { Log.LogWarning($"[M25] scene information key of #{s} not readable: {e.Message}"); }
            ExpectI(go != null && keyed && holder == go.GetInstanceID(),
                $"{what} #{s}: its scene object '{(go != null ? go.name : "-")}' holds RuntimeEntityId{s} (keyed {keyed}, by '{holderName}')");
        }

        /// <summary>The scene object a manable structure registered with: _structureEntityIdToStructureVisuals[entity].SceneInfo
        /// .gameObject (00833E00; +0x28, ManableStructureVisuals +0x18). Null if none (get_Item throws for an entity without
        /// visuals).</summary>
        private static UnityEngine.GameObject SceneObject(int structure)
        {
            try { return Battle.ManableStructureSystem?.TryCast<Assets.Code.Gameplay.ManableStructure.ManableStructureSystem>()?.GetManableStructureSceneObject(structure); }
            catch (Exception) { return null; }
        }

        private static int SceneId(UnityEngine.GameObject go) => go != null ? go.GetInstanceID() : 0;

        /// <summary>R13c: two Bunkers and two Aegis lines side by side, each registered with its own scene object and state.</summary>
        private static void TwoFortifications()
        {
            var ms = Battle.ManableStructureSystem;
            Expect(ms.GetStructureType(_bunker2Sid) == ManableStructureType.Garrison && ms.GetStructureType(_aegis2Sid) == ManableStructureType.Cover
                   && ms.GetManableStructureEntityId(_bunker2Sid) == _bunker2 && ms.GetManableStructureEntityId(_aegis2Sid) == _aegis2,
                $"second Bunker #{_bunker2}: {ms.GetStructureType(_bunker2Sid)} of #{ms.GetManableStructureEntityId(_bunker2Sid)}; second Aegis #{_aegis2}: " +
                $"{ms.GetStructureType(_aegis2Sid)} of #{ms.GetManableStructureEntityId(_aegis2Sid)} (expected Garrison, Cover, each its own)");
            var wantGt = IgContent.BunkerLook == IgContent.BunkerLooks.Tower ? GarrisonType.Tower : GarrisonType.ShieldSmall;
            ExpectI(GarrisonTypeOf(_bunker2Sid) == wantGt, $"second Bunker #{_bunker2} garrison type {GarrisonTypeOf(_bunker2Sid)} (expected {wantGt})");
            // [V 00833E00] the scene object = _structureEntityIdToStructureVisuals[entity].SceneInfo.gameObject; [I] filled by now
            int b1 = SceneId(SceneObject(_bunker)), b2 = SceneId(SceneObject(_bunker2)), a1 = SceneId(SceneObject(_aegis)), a2 = SceneId(SceneObject(_aegis2));
            ExpectI(b1 != 0 && b2 != 0 && b1 != b2 && a1 != 0 && a2 != 0 && a1 != a2,
                $"each fortification has its own scene object: Bunkers {b1}/{b2}, Aegis lines {a1}/{a2} (instance ids; 0 = none)");
            float d1 = _bunkerSidOk ? Dist(Pos(_bunker), ms.GetStructurePosition(_bunkerSid)) : -1f;
            float d2 = Dist(Pos(_bunker2), ms.GetStructurePosition(_bunker2Sid)), d3 = Dist(Pos(_aegis2), ms.GetStructurePosition(_aegis2Sid));
            ExpectI(d1 <= 3f && d2 <= 3f && d3 <= 3f, $"manable positions at their own structures: first Bunker {d1:F1}, second Bunker {d2:F1}, second Aegis {d3:F1} m off");
            int e = -1;
            bool inFirst = _cad >= 0 && ms.IsInManableStructure(_cad, out e) && e == _bunker;
            Expect(ms.IsStructureEmpty(_bunker2Sid), $"the second Bunker #{_bunker2} is empty (the first one's occupants are not shared)");
            ExpectI(ms.IsStructureEmpty(_aegis2Sid), $"the second Aegis #{_aegis2} is empty");
            ExpectI(inFirst && _bunkerSidOk && !ms.IsStructureEmpty(_bunkerSid), $"the Cadians #{_cad} still hold the first Bunker #{_bunker} (in #{e}), not the second");
            ExpectSceneKey(_bunker2, "second Bunker", IgContent.BunkerLook == IgContent.BunkerLooks.Dome);
            ExpectSceneKey(_aegis2, "second Aegis", IgContent.AegisLook == IgContent.AegisLooks.Cuvva);
            ShotAt(Pos(_bunker2), float.NaN, "second Bunker and Aegis");
        }

        /// <summary>R16b: the rebuilt Bunker on the first one's plot, checked as R7 does, then the Cadians ordered in.</summary>
        private static void RebuiltBunkerOrder()
        {
            var ms = Battle.ManableStructureSystem;
            var wantGt = IgContent.BunkerLook == IgContent.BunkerLooks.Tower ? GarrisonType.Tower : GarrisonType.ShieldSmall;
            Expect(ms.GetStructureType(_bunker3Sid) == ManableStructureType.Garrison && ms.IsStructureEmpty(_bunker3Sid) && ms.GetManableStructureEntityId(_bunker3Sid) == _bunker3,
                $"rebuilt Bunker #{_bunker3}: {ms.GetStructureType(_bunker3Sid)} of #{ms.GetManableStructureEntityId(_bunker3Sid)}, empty {ms.IsStructureEmpty(_bunker3Sid)}");
            ExpectI(GarrisonTypeOf(_bunker3Sid) == wantGt, $"rebuilt Bunker #{_bunker3} garrison type {GarrisonTypeOf(_bunker3Sid)} (expected {wantGt})");
            float d = Dist(Pos(_bunker3), ms.GetStructurePosition(_bunker3Sid));
            var go = SceneObject(_bunker3);
            ExpectI(d <= 3f && go != null, $"rebuilt Bunker #{_bunker3}: manable position {d:F1} m off, scene object '{(go != null ? go.name : "-")}' (a pooled tower keeps its first scene id [I])");
            if (!Needs(_cad >= 0 && Units(IgContent.Cadians).Contains(_cad) && !ms.IsInManableStructure(_cad), "the starting Cadians, alive and outside")) return;
            Expect(ms.HasUnitManableStructureConfig(_bunker3Sid, _cad), $"the starting Cadians #{_cad} have a configuration for the rebuilt Bunker");
            Select(_cad);
            Quiet(3f);
            Battle.Instance.RequestManableStructureInteraction(_bunker3, false);
            Log.LogInfo($"[M25] Cadians #{_cad} ordered into the rebuilt Bunker #{_bunker3}");
        }

        // ---- R9a, R9, R9b, R9c: the mines -----------------------------------------------------------------------

        private static int MineCount() => Battle.ComponentBasedEntitiesSystem.GetCount(IgContent.MineCbd);

        /// <summary>[V 7087] The registered mine has the cache GetComponent&lt;T&gt; 0148E950 reads without a null check.</summary>
        private static bool MineCacheOk()
        {
            CbdData d = null;
            return KData.AbstractScriptableData<CbdData>.TryGetData(IgContent.MineCbd, out d) && d != null && d._componentMap != null;
        }

        /// <summary>The current charges of an ability (AbstractAbilityState is a class); -1 if none.</summary>
        private static int Charges(int unit, string ability)
        {
            AbilityId id = AbilityId.Invalid;
            AbstractAbilityState s = null;
            if (unit < 0 || !Battle.AbilitySystem.HasAbility(AbilityType.MultiStep, unit, ability, out id, false)) return -1;
            return Battle.AbilitySystem.TryGetAbility(AbilityType.MultiStep, id, out s) && s != null ? s.CurrentCharges : -1;
        }

        /// <summary>fix2: true once Lay Mines has a charge (logged with the count).</summary>
        private static bool ChargeReady(string what)
        {
            int ch = Charges(_c, IgContent.AbiMines);
            if (ch < 1) return false;
            Log.LogInfo($"[M25] t={_t:F0}s Lay Mines has {ch} charge(s) for {what}");
            return true;
        }

        private static void Plant(Vector2D at)
        {
            if (_c < 0) return;
            Select(_c);
            Quiet(3f);
            Battle.Instance.RequestUseAbility(AbilityType.MultiStep, IgContent.AbiMines, -1, at, new Vector2D(1f, 0f), false, false);
            Log.LogInfo($"[M25] Enginseer C #{_c}: Lay Mines at ({at.X:F1}, {at.Y:F1}); count {MineCount()}, charges {Charges(_c, IgContent.AbiMines)}");
        }

        /// <summary>R9a (ii), (iii): the bought ability is there, the Repair survives, the slots read as expected.</summary>
        private static void MinesInstalled()
        {
            if (!Needs(IgContent.MinesReady && _minesBuyAt >= 0, "the Mine Field purchase")) return;
            Expect(HasAbilityAny(_c, IgContent.AbiMines), $"Enginseer C #{_c} has {IgContent.AbiMines} {_t - _minesBuyAt:F0} s after the purchase ({IgContent.MineTime} s upgrade)");
            Expect(Ability(_c, "abi_adm_datasmith_repair") != null, $"Enginseer C #{_c} keeps the Repair: abilities [{string.Join(", ", Abilities(_c).ConvertAll(a => a.Id))}]");
            LogSlots(_c, "Enginseer C");
            bool repair = false, mines = false;
            foreach (var s in Slots(_c))
            {
                if (s.SlotTag == "starterskill" && s.SlotState == UpgradeSlotState.Installed && OptionName(s.SlottedUpgrade) == IgContent.RepairUpgrade) repair = true;
                if (s.SlotTag == "ability" && OptionNames(s) == IgContent.UpgMines && s.SlotState == UpgradeSlotState.Installed
                    && OptionName(s.SlottedUpgrade) == IgContent.UpgMines) mines = true;
            }
            Expect(repair && mines, $"Enginseer C #{_c} slots: starterskill with {IgContent.RepairUpgrade} installed {repair}, ability with {IgContent.UpgMines} installed {mines}");
        }

        private static readonly List<int> _orksBefore = new List<int>();

        private static void MineTriggerStart()
        {
            if (_skipTrigger) { Log.LogInfo("[M25] skipped: the mine trigger (a mine is already gone or none was planted)"); _stopRow = true; return; }
            _raidsPausedUntil = _t + 20f;
            _orksBefore.Clear();
            _orksBefore.AddRange(Units(OrkProbe, Enemy));
            Spawn(OrkProbe, Enemy, new Vector2D(Mine1At.X + 2f, Mine1At.Y));
            Log.LogInfo($"[M25] Ork probe spawned at the first mine; raider kills paused until t={_raidsPausedUntil:F0}s");
        }

        private static bool MineTriggerCount()
        {
            if (_ork < 0)
            {
                foreach (int u in Units(OrkProbe, Enemy)) if (!_orksBefore.Contains(u)) { _ork = u; break; }
                if (_ork >= 0)
                {
                    // read after the blast (the probe spawns inside the 4 m trigger radius): logged only; MineTriggerEnd judges
                    // against baselines the blast cannot change
                    _orkHp0 = Stats(_ork, out float _, out float max) ? (int)max : -1;
                    var pu = UnitOf(_ork);
                    Log.LogInfo($"[M25] Ork probe #{_ork} at identification: members {pu?.MemberCount}/{pu?.MaxMemberCount} ({pu?.DeadMemberCount} dead), health {Health(_ork)}/{FullHealth(_ork)}");
                    string config = "no bunker";
                    try
                    {
                        if (_bunkerSidOk && Structures(IgContent.Bunker).Exists(s => s.Id == _bunker))
                            config = Battle.ManableStructureSystem.HasUnitManableStructureConfig(_bunkerSid, _ork).ToString();
                    }
                    catch (Exception e) { config = "? " + e.Message; }
                    // information for the open question Q3b: a matching configuration, not whether it may enter
                    Log.LogInfo($"[M25] Ork probe #{_ork}, max health {_orkHp0}; has a configuration for our Bunker: {config}");
                }
            }
            int n = MineCount();
            if (n != _n0 + 1) return false;
            Expect(true, $"an enemy set off the first mine: count {_n0 + 2} -> {n} (the second, 12 m away, stays)");
            return true;
        }

        private static void MineTriggerEnd()
        {
            bool alive = _ork >= 0 && Units(null, Enemy).Contains(_ork);
            float hp = alive ? Health(_ork) : 0f, full = alive ? FullHealth(_ork) : -1f;
            var u = alive ? UnitOf(_ork) : null;
            int members = u?.MemberCount ?? 0, maxMembers = u?.MaxMemberCount ?? 0, dead = u?.DeadMemberCount ?? 0;
            // baselines the blast cannot change: the squad's full size and its full max health (GetMaxHealth) [I both]; the old
            // baseline (max health with the members left, read after the blast) missed a blast that killed some boyz
            bool hurt = alive && (dead > 0 || (maxMembers > 0 && members < maxMembers) || (full > 0f && hp < full - 0.5f));
            ExpectI(_ork >= 0 && (!alive || hurt),
                $"the Ork probe #{_ork} is dead or hurt: alive {alive}, members {members}/{maxMembers} ({dead} dead), health {hp}/{full} (max with the members left at identification {_orkHp0})");
            if (alive) Battle.Instance.RequestKillEntity(EntityType.Unit, _ork);
            _raidsPausedUntil = -1;
            ShotAt(Mine1At, float.NaN, "mine detonation");
        }

        // ---- R10 to R13: the Forward Command --------------------------------------------------------------------

        private static void TacticaGates()
        {
            foreach (var (con, ready) in new[] { (IgContent.ConForward, IgContent.ForwardReady), (IgContent.ConValkyriePad, IgContent.PadReady) })
            {
                if (!ready) continue;
                var g = ConGate(con);
                Expect(g.Count == 2 && g.Parts[0] && g.Parts[1], $"{con} gates open with Tactica Control: {g.Text}");
            }
            if (IgContent.EmplacementReady)
            {
                var g = ConGate(IgContent.ConEmplacement);
                Expect(g.Count == 1 && g.Parts[0], $"{IgContent.ConEmplacement} gate open with Tactica Control: {g.Text}");
            }
        }

        private static int HqCount()
        {
            var hqs = new IlList();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)Slot, hqs);
            return hqs.Count;
        }

        private static void ForwardGhost()
        {
            ExpectPlacedAsGhost(_fc, "Forward Command");
            Expect(!SkirmishScriptingOutcome.IsHeadquarter(_fc), $"the Forward Command ghost #{_fc} is no headquarters for the defeat rule (current phase)");
            int n = HqCount(), want = IgContent.ForwardCommandIsHq ? 2 : 1;
            Expect(n == want, $"slot 1's HQ list has {n} entries with the ghost placed (expected {want}: the list reads the last phase)");
        }

        private static void ForwardFinished()
        {
            bool hq = SkirmishScriptingOutcome.IsHeadquarter(_fc);
            bool tag = Battle.StructureSystem.HasTagTypeSimulation(_fc, Il2CppType.Of<Tag.TypeStructure_HQ>());
            Expect(hq == IgContent.ForwardCommandIsHq && tag == IgContent.ForwardCommandIsHq && SkirmishScriptingOutcome.IsHeadquarter(_hq),
                $"the finished Forward Command #{_fc} is a headquarters: {hq}, HQ tag {tag} (expected {IgContent.ForwardCommandIsHq}); the Regimental Command #{_hq} still is: {SkirmishScriptingOutcome.IsHeadquarter(_hq)}");
            bool known = Stats(_fc, out float armour, out float hpMax);
            ExpectI(known && Near(hpMax, 4000f) && Near(armour, 8f), $"Forward Command #{_fc}: max health {hpMax} (current {Health(_fc):F0}), armour {armour} (expected 4000, 8)");
            var hqCad = Option(_hq, IgContent.Cadians);
            float sec = hqCad == null ? -1f : hqCad.BuildTime / TicksPerSecond;
            float r = -1, p = 0;
            for (int i = 0; hqCad?.BuildCosts != null && i < hqCad.BuildCosts.Count; i++)
            {
                if (hqCad.BuildCosts[i].TypeOfResource == ResourceType.Requisition) r = hqCad.BuildCosts[i].Amount;
                if (hqCad.BuildCosts[i].TypeOfResource == ResourceType.Power) p = hqCad.BuildCosts[i].Amount;
            }
            CheckOption(_fc, IgContent.Cadians, sec, r, p);
            CheckOption(_fc, IgContent.Enginseer, 10f, 90f, 0f);
            var heroes = IgContent.LobbyHeroes.FindAll(h => Option(_fc, h) != null);
            Expect(heroes.Count == 0, $"the Forward Command offers no hero{(heroes.Count > 0 ? ": " + string.Join(", ", heroes) : "")}");
            var abilities = Abilities(_fc).ConvertAll(a => a.Id);
            ExpectI(abilities.Contains("abi_com_general_reinforcement_area_large"), $"Forward Command #{_fc} abilities [{string.Join(", ", abilities)}]");
        }

        private static bool ForwardCards()
        {
            var cards = Cards(out int padding);
            if (cards.Count == 0) return false;   // the panel may fill a moment after the selection [I]
            var ids = cards.ConvertAll(c => c.Id);
            Expect(string.Join(",", ids) == string.Join(",", new[] { IgContent.Cadians, IgContent.Enginseer }),
                $"Forward Command panel cards [{string.Join(", ", ids)}] (expected {IgContent.Cadians}, {IgContent.Enginseer})");
            Expect(cards.TrueForAll(c => !string.IsNullOrEmpty(c.Title) && !c.Title.EndsWith("_name")), $"Forward Command card titles [{string.Join(" | ", cards.ConvertAll(c => c.Title))}]");
            return true;
        }

        // ---- R14: the pad ---------------------------------------------------------------------------------------

        /// <summary>A builder chain beside the rows: from the order to the finished structure (ghost, the builder at its site,
        /// finished), so a later row finds it done.</summary>
        private static Seq BuildChain(string name, Seq after, Func<bool> ordered, string id, Vector2D at, Func<int> builder, string builderName, Action<int> found) =>
            On(name, () => after.Done && (!ordered() || Near(id, at) >= 0 || _t >= GiveUpAt),
                Do(() =>
                {
                    if (!Needs(ordered(), id + " (ordered)")) return;
                    int s = Near(id, at);
                    found(s);
                    if (s < 0) { Expect(false, $"{id} placed at the target (not seen by t={_t:F0}s)"); _stopRow = true; return; }
                    ExpectPlacedAsGhost(s, id);
                }),
                Retry(0f, () => BuiltBy(Near(id, at), builder(), builderName, id), every: 1f, tries: 150),
                Retry(0f, () => FinishedIn(Near(id, at), id), every: 1f, tries: 120));

        private static void PadFinished()
        {
            if (!Needs(IgContent.PadReady && _pad >= 0 && Finished(_pad), "the finished pad")) return;
            bool known = Stats(_pad, out float armour, out float hp);
            ExpectI(known && Near(hp, 3000f) && Near(armour, 6f), $"pad #{_pad}: max health {hp} (current {Health(_pad):F0}), armour {armour} (expected 3000, 6)");
            ReserveId r = default;
            bool has = Battle.ReserveSystem.HasReserve((BattleSlotId)Slot, out r);
            Expect(has && !Battle.ReserveSystem.IsReserveFull((BattleSlotId)Slot), $"slot 1 has a reserve with room: {has}, full {Battle.ReserveSystem.IsReserveFull((BattleSlotId)Slot)}");
            var g = ConGate(IgContent.ConValkyriePad);
            Expect(g.Count == 2 && g.Parts[0] && !g.Parts[1], $"pad gates with one pad (limit 1): {g.Text}");
            bool fwd = IgContent.ForwardReady && Finished(_fc);
            _deployAt = fwd ? DeployFwd : DeployBase;
            Log.LogInfo($"[M25] deployment point: {(fwd ? "at the Forward Command" : "in the base")} ({_deployAt.X:F1}, {_deployAt.Y:F1})");
            if (!Needs(_shock >= 0, "the starting Shock Troops")) return;
        }

        private static KingArt.BattleLib.Production.DeployableReservistModel Reservist()
        {
            KingArt.BattleLib.Production.DeployableReservistModel m = null;
            return Battle.ReserveSystem.TryGetDeployableReservistModel(_reservist, out m) ? m : null;
        }

        private static void PadReservist()
        {
            _reservist = Battle.ReserveSystem.GetDeployableForUnitEntityId(_shock);
            _deployTries = 0;
            var m = Reservist();
            Expect(m != null && m.EntranceStructureEntityId == _pad, $"reservist {(int)_reservist}: entrance #{m?.EntranceStructureEntityId} (expected the pad #{_pad})");
            ExpectI(m?.DeployTypeId == "thunderhawk", $"reservist {(int)_reservist}: deploy type '{m?.DeployTypeId}' (expected thunderhawk)");
            ShotAt(PadAt, float.NaN, "pad entered");
        }

        /// <summary>PadDeploy waits this many calls (1 s apart) for ReadyToDeploy, then deploys anyway.</summary>
        private const int PadDeployTries = 30;

        /// <summary>Waits for ReadyToDeploy ([I] that it means "ready in the reserve"), logging the readings every 5 s; at its
        /// PadDeployTries-th call it deploys anyway (TriggerDeployment 0322D3E0 checks only DeploymentTriggered, m25
        /// 6-check-data), so the delivery checks still run. No model at all: the runner gives up (FAILED).</summary>
        private static bool PadDeploy()
        {
            var m = Reservist();
            int n = ++_deployTries;
            string state = m == null ? "no reservist model"
                : $"ready to deploy {m.ReadyToDeploy}, prepared {m.Prepared} ({m.PreparationProgress}/{m.PreparationTime}), deployment ready {m.DeploymentReady}, triggered {m.DeploymentTriggered}";
            if (m == null || (!m.ReadyToDeploy && n < PadDeployTries))
            {
                if (n % 5 == 1) Log.LogInfo($"[M25] reservist {(int)_reservist} waiting ({n}/{PadDeployTries}): {state}");
                return false;
            }
            if (m.ReadyToDeploy) Log.LogInfo($"[M25] reservist {(int)_reservist} ready to deploy: {state}");
            else ExpectI(false, $"reservist {(int)_reservist}: ReadyToDeploy never set in {PadDeployTries} s ({state}); deploying anyway");
            Battle.Instance.RequestDeployReservist(_reservist, _deployAt, 0f);
            Log.LogInfo($"[M25] deploying reservist {(int)_reservist} at ({_deployAt.X:F1}, {_deployAt.Y:F1})");
            return true;
        }

        /// <summary>R14b: the fourth squad stays refused over the whole window (twice the time the first three took, + 2 s, at
        /// least 10 s); an entry at any moment fails at once. Refused by the full pad (3 occupants, CanUnitEnterStructure
        /// 007CA900; its order then ends at once, 034FC7C0), not by the reserve (fix3: pad entries use no slot). Then it is
        /// ordered away (the "not stuck" check).</summary>
        private static bool FourthRefused()
        {
            bool inRes = Battle.ReserveSystem.IsUnitInReserve(_fourth);
            int occ = PadOccupants();
            bool full = occ >= 0 ? occ == IgContent.PadCapacity && !PadOccupant(_fourth) : PadBlocked();
            bool onField = Units(IgContent.Cadians).Contains(_fourth);
            float watched = _t - _fourthAt;
            if (!inRes && full && onField && watched < _fourthWait) return false;   // still refused: keep watching
            Expect(!inRes && full && onField,
                $"the fourth squad #{_fourth} is refused and not consumed over {watched:F0} s: in reserve {inRes}, pad occupants {occ}/{IgContent.PadCapacity}, on the field {onField}; {PadWhy(_fourth)}");
            _fourthFrom = Pos(_fourth);
            Select(_fourth);
            Quiet(3f);
            Battle.Instance.RequestMove(DeployBase, new Vector2D(1f, 0f), -1, false);
            return true;
        }

        private static void EnterPad(int i)
        {
            if (i < _padSquads.Count) PadEnterOrder(_padSquads[i], "Cadians");
        }

        /// <summary>fix3: one enter order (the request acts on the selection); the next PadWhyEvery logs at once.</summary>
        private static void PadEnterOrder(int unit, string what)
        {
            Select(unit);
            Quiet(3f);
            Battle.Instance.RequestEnterStructure(_pad);
            _padWhyNext = 0f;
            Log.LogInfo($"[M25] {what} #{unit} ordered into the pad #{_pad}");
        }

        /// <summary>fix3: a squad that stands still for 8 s outside any structure, not an occupant, while its enter order waits
        /// (run 3: 54 s at 15.2 m). Logs UNEXPECTED (I) with the order's own gates (PathWhy) and the units within 8 m, then
        /// recovers as a player would, at most twice: first a plain re-order (a re-click), then a walk back to PadStage (25 m
        /// south of the pad: a fresh approach from open ground, as run 3's Cadians made from 14 m) and a new order there (or
        /// after 3 s standing on the way).</summary>
        private static void PadStallWatch(int unit, string what)
        {
            var p = Pos(unit);
            int ms = -1;
            if (!p.HasValue || PadOccupant(unit) || Battle.ManableStructureSystem.IsInManableStructure(unit, out ms))
            { _padStillAt = null; return; }   // gone, in transit, or still leaving the cover
            bool moved = !_padStillAt.HasValue || Dist(p, _padStillAt.Value) > 1f;
            if (moved) { _padStillAt = p; _padStillSince = _t; }
            if (_padStaging)
            {
                if (Dist(p, PadStage) > 6f && (moved || _t - _padStillSince < 3f)) return;   // still walking back
                _padStaging = false;
                _padStillAt = null;
                Log.LogInfo($"[M25] {what} #{unit} at ({p.Value.X:F1}, {p.Value.Y:F1}), {Dist(p, PadStage):F1} m from the staging point, {Dist(p, Pos(_pad) ?? PadAt):F1} m from the pad");
                PadEnterOrder(unit, what);
                return;
            }
            if (moved || _t - _padStillSince < 8f || _padReorders >= 2) return;
            _padReorders++;
            ExpectI(false, $"{what} #{unit} stood still 8 s at {Dist(p, Pos(_pad) ?? PadAt):F1} m from the pad without entering " +
                           $"({(_padReorders == 1 ? "ordered in again" : $"sent back to ({PadStage.X:F1}, {PadStage.Y:F1}) to be ordered in from there")}, " +
                           $"{_padReorders}/2): {PathWhy(unit)}; units within 8 m: [{UnitsNear(p.Value, 8f, unit)}]");
            _padStillAt = null;
            if (_padReorders == 1) { PadEnterOrder(unit, what); return; }
            Select(unit);
            Quiet(3f);
            Battle.Instance.RequestMove(PadStage, new Vector2D(0f, 1f), -1, false);
            _padStaging = true;
        }

        /// <summary>fix3: the units of both slots within r of a point (for a stalled squad: who stands at the entrance).</summary>
        private static string UnitsNear(Vector2D at, float r, int except)
        {
            var found = new List<string>();
            foreach (int s in new[] { Slot, Enemy })
                foreach (int e in Units(null, s))
                {
                    if (e == except) continue;
                    float d = Dist(Pos(e), at);
                    if (d <= r) found.Add($"#{e} {UnitOf(e)?.Identifier} (slot {s}, {d:F1} m)");
                }
            return string.Join(", ", found);
        }

        /// <summary>fix3: the pad's EnterableStructureSimState (StructureSystem._enterableStructures): its occupants (units in
        /// transit or held in the reserve by this pad, until they deploy), the max-one flag, the cooldown ticks. Null when
        /// unreadable; never throws.</summary>
        private static Assets.Code.Gameplay.Structures.EnterableStructureSimState PadState()
        {
            try
            {
                StructureId st = StructureId.Invalid;
                if (_pad < 0 || !Battle.StructureSystem.IsStructure(_pad, out st)) return null;
                var sys = Battle.StructureSystem?.TryCast<Assets.Code.Gameplay.Structures.StructureSystem>();
                Assets.Code.Gameplay.Structures.EnterableStructureSimState s = null;
                return sys?._enterableStructures != null && sys._enterableStructures.TryGetValue(st, out s) ? s : null;
            }
            catch { return null; }
        }

        /// <summary>fix3: the pad's occupant count, -1 when unreadable.</summary>
        private static int PadOccupants() => PadState()?.OccupyingEntityIds?.Count ?? -1;

        private static bool PadOccupant(int unit) => PadState()?.OccupyingEntityIds?.Contains(unit) == true;

        private static string Occupants(Assets.Code.Gameplay.Structures.EnterableStructureSimState s)
        {
            var l = s?.OccupyingEntityIds;
            var ids = new List<string>();
            for (int i = 0; l != null && i < l.Count; i++) ids.Add("#" + l[i]);
            return string.Join(", ", ids);
        }

        /// <summary>fix3: IsEnterableStructureBlocked 007CA820 = cooldown ticks > 0 or occupants >= UnitSlots (not the max-one
        /// flag).</summary>
        private static bool PadBlocked()
        {
            StructureId st = StructureId.Invalid;
            return _pad >= 0 && Battle.StructureSystem.IsStructure(_pad, out st) && Battle.StructureSystem.IsEnterableStructureBlocked(st);
        }

        /// <summary>fix3: EnterStructureOrder.IsCompleted's own gates (034FC7C0), which run 3 did not log: the enter order is the
        /// unit's order (GivenOrderType InStructure = 3, EnterStructureOrder.get_OrderType 006C5770), then the unit's path
        /// sampler (UnitSystem.GetPathId -> NavigationSystem.GetPathSampler) aims at the pad entity (TargetEntityId), its request
        /// is Success and less than 1 m of it is left (IsMoveTargetReached(unit, 1) 032A2500). Only then is EnterStructure
        /// called. Never throws.
        /// verify3: field reads only. PathSampler.TryGetPathInfos 030EC020 (which IsMoveTargetReached calls) stores a fresh
        /// SnapAhead result in _snapResult (+0x88..+0xA7, 030EC0BC) whose NodeIndex (+0x90) is the next call's minIndex, so
        /// calling it from this (main) thread wrote the simulation's path state while the simulation thread runs (a stale index
        /// after a path change makes SnapToPath throw on the simulation thread, 030E77DB). The same
        /// test is rebuilt here from what the simulation last stored: TryGetPathInfos is false, so the order never sees
        /// "reached", with no current nodes, _isWaitingIdle or _shouldStand (030EC048-030EC060); else the distance left is
        /// _snapResult.DistanceToGoal (+0xA0) when the request is Success, float.MaxValue otherwise.</summary>
        private static string PathWhy(int unit)
        {
            try
            {
                bool order = Battle.OrderSystem.HasOrderOfType(unit, KingArt.BattleLib.Entities.Control.GivenOrderType.InStructure);
                var bo = KingArt.BattleLib.Entities.Control.UnitOrderType.Stationary;
                bool hasBo = Battle.BehaviourSystem.TryGetActiveOrder(unit, out bo);
                // verify3: InStructure (3) is also EnterManableStructureOrder's type (the same getter 006C5770), so "True" may be a
                // Bunker or Aegis order; the path target below tells them apart
                var sb = new StringBuilder($"enter order (pad or cover) {order}, behaviour order {(hasBo ? bo.ToString() : "?")}");
                UnitId uid = UnitId.Invalid;
                if (!Battle.UnitSystem.TryGetUnitId(unit, out uid)) return sb.Append(", no unit id").ToString();
                var ps = Battle.NavigationSystem.GetPathSampler(Battle.UnitSystem.GetPathId(uid));
                if (ps == null) return sb.Append(", no path sampler").ToString();
                var tp = ps.TargetPosition;
                var req = ps._requestState;
                bool stand = ps._shouldStand, idle = ps._isWaitingIdle;
                int nodes = PathNodes(ps);
                float toGoal = ps._snapResult.DistanceToGoal;   // a struct copy of the field (blittable in the interop)
                bool reached = nodes != 0 && !idle && !stand && req == KingArt.BattleLib.Navigation.PathRequestState.Success && toGoal < 1f;
                sb.Append($", path target #{ps.TargetEntityId} (pad #{_pad}) at ({tp.X:F1}, {tp.Y:F1}), {Dist(Pos(unit), tp):F1} m from it, request {req}")
                  .Append($", nodes {(nodes < 0 ? "?" : nodes.ToString())}, should stand {stand}, waiting {ps._isWaiting}, waiting idle {idle}")
                  .Append($", last snap {toGoal:F1} m to goal, reached (1 m) {reached}");
                return sb.ToString();
            }
            // one line: an il2cpp exception's message carries its stack trace (GetPathSampler 036E93B0 throws "{0} is not a
            // valid Path ID" for an inactive id)
            catch (Exception e) { return "path: " + (e.Message ?? "").Split('\n')[0].Trim(); }
        }

        /// <summary>verify3: the path sampler's current node count (List._size, a field read), -1 when unreadable.</summary>
        private static int PathNodes(KingArt.BattleLib.Navigation.PathSampler ps)
        {
            try { var l = ps._currentNodes; return l == null ? 0 : l._size; }
            catch { return -1; }
        }

        /// <summary>run 1 fix: why a unit is (not) entering the pad, in one line. The order gate (Unit.CanEnterStructure, set only
        /// by the EntererSimulationData sign-in; false = the order ends at once, 034FC7C0), the structure gate
        /// (CanUnitEnterStructure 007CA900: slot, ongoing deployment, already an occupant, max-one, cooldown, occupants), the
        /// EnterStructure condition (the reserve), the pad's occupants (fix3), cover, distance and the order's path gates
        /// (PathWhy, fix3). Never throws.</summary>
        private static string PadWhy(int unit)
        {
            try
            {
                var sb = new StringBuilder();
                var u = UnitOf(unit);
                string id = u?.Identifier;
                EntererSimulationData es = null;
                bool enterer = id != null && AbstractSystemData<EntererSimulationData>.TryGetFirstEntry(id, out es) && es != null;
                sb.Append($"#{unit} {id ?? "(no unit)"}: CanEnterStructure {u?.CanEnterStructure}, enterer data {enterer}");
                var ss = Battle.StructureSystem;
                StructureId st = StructureId.Invalid;
                if (_pad >= 0 && ss.IsStructure(_pad, out st))
                {
                    // fix3: "blocked" was IsEnterableStructureBlocked = full or cooling down (007CA820), not the max-one flag;
                    // "cooldown" was occupants / UnitSlots while EnteringCooldown is 0 (007CADD0), the pad's case
                    sb.Append($"; pad enterable {ss.IsEnterableStructure(st)}, full or cooling {ss.IsEnterableStructureBlocked(st)}, can enter {u != null && ss.CanUnitEnterStructure(st, unit)}")
                      .Append($", fill {ss.GetEnterCooldownProgressNormalized(st):F2}, slots {ss.GetEnterableStructureMaxOccupants(st)}")
                      .Append($", deployment under way {Battle.ReserveSystem.HasStructureOngoingDeployment(_pad)}");
                    var pst = PadState();
                    if (pst != null) sb.Append($", occupants [{Occupants(pst)}], max-one inside {pst.IsMaxUnitOccupying}, cooldown ticks {pst.TicksUntilCooldownIsOver}");
                }
                else sb.Append("; the pad is no structure");
                var rs = Battle.ReserveSystem;
                ReserveId r = default;
                bool has = rs.HasReserve((BattleSlotId)Slot, out r);
                sb.Append($"; reserve {has}, slots used {rs.GetUsedReserveSlotsCount((BattleSlotId)Slot)}/{(has ? rs.GetMaxReserveSlots(r) : -1)} (pad entries use none), unit in reserve {rs.IsUnitInReserve(unit)}");
                int ms = -1;
                bool inMs = u != null && Battle.ManableStructureSystem.IsInManableStructure(unit, out ms);
                var p = Pos(unit);
                sb.Append($"; in manable structure {inMs}{(inMs ? " #" + ms : "")}; at {(p.HasValue ? $"({p.Value.X:F1}, {p.Value.Y:F1}), {Dist(p, Pos(_pad) ?? PadAt):F1} from the pad" : "? (no position: in the reserve)")}");
                if (u != null && p.HasValue) sb.Append("; ").Append(PathWhy(unit));   // not for a reservist (no position)
                return sb.ToString();
            }
            catch (Exception e) { return $"#{unit}: PadWhy failed: {e.Message}"; }
        }

        /// <summary>PadWhy for each unit, at most every 5 s (called from a waiting Retry).</summary>
        private static void PadWhyEvery(params int[] units)
        {
            if (_t < _padWhyNext) return;
            _padWhyNext = _t + 5f;
            foreach (int u in units) Log.LogInfo($"[M25] pad entry t={_t:F0}s: {PadWhy(u)}");
        }

        // ---- R16, R17, R18 ----------------------------------------------------------------------------------------

        private static void BunkerKill()
        {
            // never a kill with a stale or -1 id
            if (!(_bunker >= 0 && Structures(IgContent.Bunker).Exists(s => s.Id == _bunker))) { Log.LogInfo("[M25] skipped: the bunker loss (no bunker of ours)"); _stopRow = true; return; }
            // Not RequestKillEntity: that is KillEntityWithDebugExplosion (030BC150 -> 030BC370), a "debug_explosion" over the
            // structure's radius with blast = its max health + 20000 and AP 20000, which kills the occupants itself (run 1). The
            // vanilla Self-Destruct order (SelfDestructionOrder.Execute 0073EC50) sends RemoveStructureCommand, i.e. this request:
            // RemoveStructureAction (031D89D0, removal type Remove) -> ManableStructureSystem.HandleEntityRemovedMessage ->
            // DestroyStructure, which ejects the occupants alive, as a garrison destroyed by damage does (CheckAndUpdateHealth).
            bool inside = Battle.ManableStructureSystem.IsInManableStructure(_cad);
            _cadHp0 = Health(_cad);
            Log.LogInfo($"[M25] self-destructing our Bunker #{_bunker} (RequestRemoveStructure); the Cadians #{_cad} inside {inside}, health {_cadHp0:F0}");
            _killTries = 0;
            Battle.Instance.RequestRemoveStructure(_bunker);
        }

        /// <summary>R16 waits this many seconds for the bunker to leave the structure list and the Cadians to walk out.</summary>
        private const int BunkerKillTries = 10;

        /// <summary>The vanilla rule [V 00839EF0, 03297590, 0083BF19, 0083C656]: a destroyed garrison posts
        /// ManableStructureDestroyedMessage (UnitSystem.HandleCoverDestroyed orders the occupant to halt) and queues the occupant
        /// in _unitsToRemove, which exits it through RemoveStructurePuppet(causeIsDeath false, causeIsStructureGone true); nothing
        /// in that path damages it. Alive is a hard check; gone from the list, out and unhurt stay inferred (timing).</summary>
        private static bool BunkerKilled()
        {
            bool listed = Structures(IgContent.Bunker).Exists(s => s.Id == _bunker);
            bool alive = Units(IgContent.Cadians).Contains(_cad);
            bool inside = alive && Battle.ManableStructureSystem.IsInManableStructure(_cad);
            // alive: wait for the exit; not alive: read twice more before the hard verdict (a dead squad stays dead; the unit
            // list is read while the simulation thread ticks)
            bool wait = alive ? listed || inside : _killTries < 2;
            if (wait && ++_killTries < BunkerKillTries) return false;
            float hp = alive ? Health(_cad) : 0f, away = alive ? Dist(Pos(_cad), BunkerAt) : -1f;
            _bunkerGone = !listed;   // R16b rebuilds it then
            ExpectI(!listed, $"our Bunker #{_bunker} is gone after the Self-Destruct order (phase {Phase(_bunker)}, {_killTries} s)");
            Expect(alive, $"the Cadians #{_cad} survive the Bunker's loss (a destroyed garrison ejects its occupants): alive {alive}");
            ExpectI(alive && !inside && hp >= _cadHp0 - 1f && away <= 25f,
                $"the Cadians #{_cad} are out and unhurt: inside {inside}, health {_cadHp0:F0} -> {hp:F0}, {away:F1} from the Bunker");
            ShotAt(BunkerAt, float.NaN, "bunker destroyed");
            return true;
        }

        private static void Isolation()
        {
            var has = new List<string>();
            foreach (var con in M25Cons)
            {
                ConstructionOptionModel m = null;
                if (Battle.ConstructionSystem.TryGetConstructionOptionByIdentifier((BattleSlotId)Enemy, con, out m)) has.Add(con);
            }
            UpgradeOptionId o = UpgradeOptionId.Invalid;
            bool mines = Battle.UpgradeSystem.TryGetUpgradeOptionId((BattleSlotId)Enemy, IgContent.UpgMines, out o);
            Expect(has.Count == 0 && !mines, $"slot 2 has no M2.5 option [{string.Join(", ", has)}] and no {IgContent.UpgMines} ({mines})");
            int eng = Units(IgContent.Enginseer, Enemy).Count;
            Expect(eng == 0, $"slot 2 has no Enginseer ({eng})");
            string now = VanillaReads(check: false);
            Expect(_vanilla != null && now == _vanilla, _vanilla == now ? "vanilla reads unchanged since the setup" : $"vanilla reads changed: {_vanilla} -> {now}");
            int orkHqs = OrkHqs();
            Expect(orkHqs >= 1 && !Battle.OutcomeSystem.GameIsEnding, $"the Ork HQ stands ({orkHqs} in its HQ list, which counts ghosts too) and the match goes on");
            Expect(SkirmishScriptingOutcome.IsHeadquarter(_hq), $"the Regimental Command #{_hq} is still a headquarters");
        }

        private static void End()
        {
            var open = _side.FindAll(s => !s.Done);
            if (open.Count > 0) Expect(false, $"the side chains finished before the end (t={_t:F0}s): open [{string.Join(", ", open.ConvertAll(s => s.Name))}]");
            Expect(_beats > 0, $"heartbeat: {_beats} samples, at least {(_beats > 0 ? _minBeat : 0)} ticks per sample (16 needed)");
            Finish();
        }

        // ---- payments (m23's) ----------------------------------------------------------------------------------

        private static void Snapshot()
        {
            var b = _current ?? throw new InvalidOperationException("Snapshot outside a sequence");
            var rs = Battle.ResourceSystem;
            var slot = (BattleSlotId)Slot;
            b.BaseReq = rs.GetResource(slot, ResourceType.Requisition);
            b.BasePow = rs.GetResource(slot, ResourceType.Power);
            b.BaseAt = _t;
            b.ReqRate = Math.Max(0f, rs.GetLastNetIncomePerSecond(slot, ResourceType.Requisition));
            b.PowRate = Math.Max(0f, rs.GetLastNetIncomePerSecond(slot, ResourceType.Power));
        }

        private static Seq Base => _current ?? throw new InvalidOperationException("no running sequence");

        /// <summary>No other sequence runs a step until then (a purchase's payment check, a selection that a request acts on).</summary>
        private static void Quiet(float seconds = 2.5f)
        {
            _quietUntil = _t + seconds;
            _quietOwner = _current;
        }

        /// <summary>What the slot paid since the snapshot, in a two-sided band (the income of the window is allowed).</summary>
        private static void ExpectPaid(string what, float requisition, float power)
        {
            var b = Base;
            var rs = Battle.ResourceSystem;
            float r = b.BaseReq - rs.GetResource((BattleSlotId)Slot, ResourceType.Requisition);
            float p = b.BasePow - rs.GetResource((BattleSlotId)Slot, ResourceType.Power);
            float window = Math.Max(0f, _t - b.BaseAt) + 0.5f;
            float lowR = requisition - (Math.Max(b.ReqRate, 6f) * window + 2f);
            float lowP = power - (Math.Max(b.PowRate, 0.7f) * window + 0.5f);
            bool ok = r >= lowR && r <= requisition + 1f && p >= lowP && p <= power + 0.5f;
            Expect(ok, $"{what}: paid (requisition {-r:+0.0;-0.0;0}, power {-p:+0.0;-0.0;0} since the request; the price is {requisition:F0}/{power:F0}" +
                       $"; band {lowR:F1}..{requisition + 1f:F0} / {lowP:F1}..{power + 0.5f:F1} for income {b.ReqRate:F2}/{b.PowRate:F2} per s over {_t - b.BaseAt:F1} s)");
        }

        private static float CostOf(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ResourceCost> costs, ResourceType type)
        {
            float sum = 0f;
            for (int i = 0; costs != null && i < costs.Length; i++) if (costs[i].TypeOfResource == type) sum += costs[i].Amount;
            return sum;
        }

        private static string CostText(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ResourceCost> costs)
        {
            if (costs == null) return "-";
            var sb = new StringBuilder();
            for (int i = 0; i < costs.Length; i++) sb.Append($"{costs[i].TypeOfResource} {costs[i].Amount:F0} ");
            return sb.ToString().Trim();
        }

        /// <summary>The context menu IgHud stored, else the InGameHud view model's.</summary>
        private static SelectedEntityContextMenuViewModel Hud()
        {
            if (IgHud.ContextMenu != null) return IgHud.ContextMenu;
            try
            {
                var hud = Svc.Get<KingArt.Ui.Public.Services.IUiService>()?.TryCast<KingArt.Ui.Internal.Services.UiService>()?.GetViewModel("InGameHud")
                          ?.TryCast<KingArt.UI.ViewModels.InGameHudViewModel>();
                if (!_hudFallbackLogged)
                {
                    _hudFallbackLogged = true;
                    Log.LogInfo($"[M25] IgHud holds no context menu; the InGameHud view model {(hud == null ? "is not there either" : "is used")}");
                }
                return hud?.SelectedEntityContextMenu;
            }
            catch (Exception e)
            {
                Log.LogWarning("[M25] no InGameHud view model: " + e.Message);
                return null;
            }
        }

        /// <summary>The HUD production cards of the selected building: (id, image, title, input action, locked); padding =
        /// empty cells (m24's).</summary>
        private static List<(string Id, string Icon, string Title, string Action, bool Locked)> Cards(out int padding)
        {
            var r = new List<(string, string, string, string, bool)>();
            padding = 0;
            var units = Hud()?.ProductionModule?.ProductionUnits;
            var sb = new StringBuilder("[M25] production cards:");
            for (int i = 0; units != null && i < units.Count; i++)
            {
                var p = units[i]?.TryCast<ProductionUnitsViewModel>();
                if (p == null) { padding++; sb.Append(" [empty]"); continue; }
                bool locked = p.IsLocked || p.IsUnavailable;
                r.Add((p.Identifier, p.ImageIcon, p.Title, p._inputAction, locked));
                sb.Append($" [{p.Identifier} image {p.ImageIcon} '{p.Title}' {p._inputAction} locked {p.IsLocked} unavailable {p.IsUnavailable}]");
            }
            Log.LogInfo(sb.ToString());
            return r;
        }

        // ---- abilities ----------------------------------------------------------------------------------------

        private static readonly AbilityType[] AbilityTypes =
            { AbilityType.Buff, AbilityType.MultiStep, AbilityType.TriggerWeapon, AbilityType.Charge, AbilityType.Aid, AbilityType.Retreat };

        private static List<(string Id, AbilityState State, float Cooldown, bool Enabled, bool Valid)> Abilities(int entity)
        {
            var r = new List<(string, AbilityState, float, bool, bool)>();
            if (entity < 0) return r;
            foreach (var type in AbilityTypes)
            {
                var ids = new Il2CppSystem.Collections.Generic.List<AbilityId>();
                if (!Battle.AbilitySystem.HasAbility(type, entity, ids)) continue;
                for (int i = 0; i < ids.Count; i++)
                {
                    AbstractAbilityState s = null;
                    if (Battle.AbilitySystem.TryGetAbility(type, ids[i], out s) && s != null)
                        r.Add((s.Identifier, s.State, s.CurrentCooldown, s.Enabled, s.ExecutionConditionsValid));
                }
            }
            return r;
        }

        private static (string Id, AbilityState State, float Cooldown, bool Enabled, bool Valid)? Ability(int entity, string id)
        {
            foreach (var a in Abilities(entity)) if (a.Id == id) return a;
            return null;
        }

        private static bool HasAbilityAny(int entity, string ability)
        {
            if (entity < 0) return false;
            foreach (var type in AbilityTypes)
            {
                AbilityId id = AbilityId.Invalid;
                if (Battle.AbilitySystem.HasAbility(type, entity, ability, out id, false)) return true;
            }
            return false;
        }

        // ---- units and upgrades ----------------------------------------------------------------------------

        private static Unit UnitOf(int entity)
        {
            Unit u = null;
            return entity >= 0 && Battle.UnitSystem.TryGetUnit(entity, out u) ? u : null;
        }

        private static float Health(int entity)
        {
            if (entity < 0) return -1f;
            var combat = Battle.CombatSystem;
            DamageModelId m = DamageModelId.Invalid;
            if (!combat.TryGetDamageModelId(entity, out m))
            {
                var u = UnitOf(entity);
                if (u == null || u.MemberCount == 0 || !combat.TryGetDamageModelId(u.GetMemberEntityId(0), out m)) return -1f;
            }
            return combat.GetCurrentHealth(m, UnitAttachmentTargeting.Both);
        }

        /// <summary>The damage model's max health (GetMaxHealth, not the "with current members" reading); -1 if unknown. [I] that it
        /// counts the full squad.</summary>
        private static float FullHealth(int entity)
        {
            if (entity < 0) return -1f;
            var combat = Battle.CombatSystem;
            DamageModelId m = DamageModelId.Invalid;
            if (!combat.TryGetDamageModelId(entity, out m))
            {
                var u = UnitOf(entity);
                if (u == null || u.MemberCount == 0 || !combat.TryGetDamageModelId(u.GetMemberEntityId(0), out m)) return -1f;
            }
            return combat.GetMaxHealth(m, UnitAttachmentTargeting.Both);
        }

        private static string OptionName(UpgradeOptionId o) => Battle.UpgradeSystem.GetUpgradeOption((BattleSlotId)Slot, o)?.Identifier ?? "?";

        private static List<EntityUpgradeSlot> Slots(int entity)
        {
            var r = new List<EntityUpgradeSlot>();
            if (entity < 0) return r;
            var l = new Il2CppSystem.Collections.Generic.List<EntityUpgradeSlot>();
            Battle.UpgradeSystem.GetUpgradeSlotsFill(entity, l);
            for (int i = 0; i < l.Count; i++) if (l[i] != null) r.Add(l[i]);
            return r;
        }

        private static string OptionNames(EntityUpgradeSlot s)
        {
            var r = new List<string>();
            for (int i = 0; s.UpgradeOptions != null && i < s.UpgradeOptions.Count; i++) r.Add(OptionName(s.UpgradeOptions[i]));
            return string.Join(",", r);
        }

        private static void LogSlots(int entity, string what)
        {
            var sb = new StringBuilder($"[M25] {what} #{entity} slots:");
            foreach (var s in Slots(entity))
                sb.Append($" [{s.Id} {s.SlotTag} {s.SlotType} {s.SlotState} {(s.SlottedUpgrade == UpgradeOptionId.Invalid ? "-" : OptionName(s.SlottedUpgrade))} opts {OptionNames(s)}]");
            Log.LogInfo(sb.ToString());
        }

        /// <summary>Starts the upgrade in a Free slot offering it (m24's Buy); opens the quiet window. A failure is reported and
        /// sets _stopRow; always true (one try).</summary>
        private static bool Buy(int entity, string upgrade)
        {
            var bs = (BattleSlotId)Slot;
            if (entity < 0) { Expect(false, $"a unit on the field to buy {upgrade} for"); _stopRow = true; return true; }
            UpgradeOptionId o = UpgradeOptionId.Invalid;
            if (!Battle.UpgradeSystem.TryGetUpgradeOptionId(bs, upgrade, out o)) { Expect(false, $"slot 1 offers {upgrade}"); _stopRow = true; return true; }
            foreach (var s in Slots(entity))
            {
                if (s.UpgradeOptions == null || !s.UpgradeOptions.Contains(o) || s.SlotState != UpgradeSlotState.Free) continue;  // an enum list: generic Contains is fine
                Snapshot();
                Quiet();
                Battle.Instance.RequestStartUpgrade(entity, bs, o, s.Id);
                Log.LogInfo($"[M25] start {upgrade} on #{entity} (slot id {s.Id}, {s.SlotTag}, {s.SlotType})");
                return true;
            }
            Expect(false, $"#{entity} has a free slot for {upgrade}");
            _stopRow = true;
            return true;
        }

        /// <summary>Armour and max health of an entity's damage model; a squad may keep it on its members. A structure reads
        /// StructureSystem.GetMaxHealth (007CA3C0 = CombatSystem.GetMaxHealth(model, Both) = the stats Health._modifiedMax, which
        /// StructureSimState.SetupPhase 007C4620 sets from the current phase's MaxHealth). GetMaxHealthWithCurrentMembers
        /// (DamageModel 0328A680) is max x the member-health segment of the effective member count and reads 0 with no members,
        /// as every structure did in run 1 (and M2.4's battery). Current health: Health() (GetCurrentHealth, Both) for both.</summary>
        private static bool Stats(int unit, out float armour, out float maxHealth)
        {
            armour = maxHealth = -1f;
            if (unit < 0) return false;
            var combat = Battle.CombatSystem;
            DamageModelId model = DamageModelId.Invalid;
            if (!combat.TryGetDamageModelId(unit, out model))
            {
                var u = UnitOf(unit);
                if (u == null || u.MemberCount == 0 || !combat.TryGetDamageModelId(u.GetMemberEntityId(0), out model)) return false;
            }
            armour = combat.GetArmor(model);
            StructureId st = StructureId.Invalid;
            maxHealth = Battle.StructureSystem.IsStructure(unit, out st)
                ? Battle.StructureSystem.GetMaxHealth(st)
                : combat.GetMaxHealthWithCurrentMembers(model);
            return true;
        }

        private static List<int> Units(string identifier, int slot = Slot)
        {
            var found = new List<int>();
            KingArt.Utils.Collections.Readonly.ReadonlyList<UnitId> units = null;
            if (!Battle.UnitSystem.TryGetUnitsForBattleSlot((BattleSlotId)slot, out units) || units == null) return found;
            for (int i = 0; i < units.Count; i++)
            {
                var u = Battle.UnitSystem.GetUnit(units[i]);
                if (u != null && (identifier == null || u.Identifier == identifier)) found.Add(u.EntityId);
            }
            return found;
        }

        private static int FirstUnit(string identifier)
        {
            var ids = Units(identifier);
            return ids.Count > 0 ? ids[0] : -1;
        }

        private static void Spawn(string unit, int slot, Vector2D at)
        {
            Battle.Instance.RequestSpawnUnit(unit, (BattleSlotId)slot, -1, at, 0f, 0f, EntitySpawnedSource.Debug, 1f);
            Log.LogInfo($"[M25] spawning {unit} for slot {slot} at ({at.X:F1}, {at.Y:F1})");
        }

        // ---- data reads ------------------------------------------------------------------------------------------

        private static KData.StructureData Structure(string id)
        {
            KData.StructureData s = null;
            return KData.AbstractScriptableData<KData.StructureData>.TryGetData(id, out s) ? s : null;
        }

        private static T SystemOf<T>(KData.StructureData s) where T : Il2CppSystem.Object
        {
            var l = s?.UnitySystemData?._list;
            for (int i = 0; l != null && i < l.Count; i++) { var x = l[i]?.TryCast<T>(); if (x != null) return x; }
            return null;
        }

        /// <summary>A registered structure's UIEntityData.</summary>
        private static KData.UIEntityData Ui(string id) => SystemOf<KData.UIEntityData>(Structure(id));
        private static KData.EnterableData EnterableOf(string id) => SystemOf<KData.EnterableData>(Structure(id));

        // ---- structures and construction ----------------------------------------------------------------------

        private static List<(int Id, StructurePhase Phase, Vector2D? At)> Structures(string identifier)
        {
            var r = new List<(int, StructurePhase, Vector2D?)>();
            var ss = Battle.StructureSystem;
            var ids = new IlList();
            ss.GetBattleSlotStructuresEntityIds((BattleSlotId)Slot, ids);
            for (int i = 0; i < ids.Count; i++)
            {
                StructureId st = StructureId.Invalid;
                if (!ss.IsStructure(ids[i], out st) || ss.GetIdentifier(st) != identifier) continue;
                r.Add((ids[i], ss.GetCurrentPhase(st), Pos(ids[i])));
            }
            return r;
        }

        /// <summary>The slot's structure of this id within 15 of the target; -1 if none.</summary>
        private static int Near(string identifier, Vector2D target)
        {
            var b = Structures(identifier).Find(x => Dist(x.At, target) <= 15f);
            return b.At.HasValue ? b.Id : -1;
        }

        private static string Describe(List<(int Id, StructurePhase Phase, Vector2D? At)> found, Vector2D target)
        {
            if (found.Count == 0) return "none";
            var sb = new StringBuilder();
            foreach (var b in found) sb.Append($" #{b.Id} {b.Phase} {Dist(b.At, target):F1} away");
            return sb.ToString().Trim();
        }

        private static StructurePhase Phase(int entity)
        {
            StructureId st = StructureId.Invalid;
            return entity >= 0 && Battle.StructureSystem.IsStructure(entity, out st) ? Battle.StructureSystem.GetCurrentPhase(st) : (StructurePhase)(-1);
        }

        private static bool Finished(int entity) => entity >= 0 && Phase(entity) == StructurePhase.FinishedStructure;

        /// <summary>Records the first phase of every slot-1 structure (see _firstSeen). An id missing from the list for more than
        /// 1 s is forgotten, so a reused entity id starts afresh; a shorter gap is not (the simulation ticks on its own thread,
        /// SimulationThreadRunner in Player.log, so one read may race a list update; forgetting then would re-record a site).</summary>
        private static void NotePhases()
        {
            var ss = Battle.StructureSystem;
            var ids = new IlList();
            ss.GetBattleSlotStructuresEntityIds((BattleSlotId)Slot, ids);
            _seenNow.Clear();
            for (int i = 0; i < ids.Count; i++)
            {
                int e = ids[i];
                if (!_firstSeen.ContainsKey(e))
                {
                    StructureId st = StructureId.Invalid;
                    if (!ss.IsStructure(e, out st)) continue;
                    _firstSeen[e] = (ss.GetCurrentPhase(st), _t);
                }
                _seenNow.Add(e);
                _lastSeenAt[e] = _t;
            }
            if (_firstSeen.Count > _seenNow.Count)
                foreach (int e in new List<int>(_firstSeen.Keys))
                    if (!_seenNow.Contains(e) && (!_lastSeenAt.TryGetValue(e, out float last) || _t - last > 1f))
                    {
                        _firstSeen.Remove(e);
                        _lastSeenAt.Remove(e);
                    }
        }

        /// <summary>"placed as a ghost" (R6, R8, R11, R14a, R15a): the first phase the 0.2 s scan saw for it was GhostPreview.</summary>
        private static void ExpectPlacedAsGhost(int s, string what)
        {
            bool seen = _firstSeen.TryGetValue(s, out var f);
            Expect(seen && f.Phase == StructurePhase.GhostPreview,
                $"{what} #{s} placed as a ghost: first seen {(seen ? $"as {f.Phase} at t={f.At:F1}s" : "never")}, now {Phase(s)}");
        }

        /// <summary>Remembers the first Tactica Control the slot gets.</summary>
        private static void FindBuildings()
        {
            if (_tactica < 0) _tactica = Structures(IgContent.TacticaControl).Count > 0 ? Structures(IgContent.TacticaControl)[0].Id : -1;
        }

        /// <summary>Phase of every Guard building of the slot, what the Enginseers work on, the resources, the mines.</summary>
        private static void LogBuild()
        {
            var slot = (BattleSlotId)Slot;
            var ss = Battle.StructureSystem;
            var ids = new IlList();
            ss.GetBattleSlotStructuresEntityIds(slot, ids);
            var sb = new StringBuilder($"[M25] t={_t:F0}s buildings:");
            for (int i = 0; i < ids.Count; i++)
            {
                StructureId st = StructureId.Invalid;
                if (ss.IsStructure(ids[i], out st)) sb.Append($" {ss.GetIdentifier(st)}#{ids[i]}({ss.GetCurrentPhase(st)})");
            }
            foreach (var (e, n) in new[] { (_a, "A"), (_b, "B"), (_c, "C") })
            {
                if (e < 0) continue;
                StructureId building = StructureId.Invalid;
                bool working = Battle.ConstructorSystem.TryGetStructureUnderConstruction(e, out building);
                sb.Append($" | {n} #{e} building {(working ? ss.GetIdentifier(building) : "nothing")}");
            }
            var rs = Battle.ResourceSystem;
            sb.Append($" | requisition {rs.GetResource(slot, ResourceType.Requisition):F0}, power {rs.GetResource(slot, ResourceType.Power):F0}");
            if (IgContent.MinesReady) sb.Append($" | mines {MineCount()}");
            Log.LogInfo(sb.ToString());
        }

        private static List<string> EnginseerConstructions(int enginseer)
        {
            var slot = (BattleSlotId)Slot;
            var cs = Battle.ConstructionSystem;
            var listed = new List<string>();
            Il2CppSystem.Collections.Generic.List<ConstructionOptionId> options = null;
            if (enginseer >= 0 && cs._entityIdToConstructionOptions.TryGetValue(enginseer, out options) && options != null)
                for (int i = 0; i < options.Count; i++) listed.Add(cs.GetConstructionOption(slot, options[i])?.Identifier);
            return listed;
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
            Log.LogInfo($"[M25] placing {option} at ({at.X:F1}, {at.Y:F1}), queued {queued}; requisition {rs.GetResource(slot, ResourceType.Requisition):F0}, power {rs.GetResource(slot, ResourceType.Power):F0}");
            Battle.Instance.RequestStartConstruction(slot, id, at, 0f, queued);
        }

        // ---- gates (m22's) ------------------------------------------------------------------------------------

        private sealed class GateState
        {
            internal bool Has, All;
            internal readonly List<bool> Parts = new List<bool>();
            internal readonly List<string> Names = new List<string>();
            internal string Text = "none";
            internal int Count => Parts.Count;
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
            return m == null ? new GateState { Text = "no such option" } : Gate(m.ConditionsModelId, true);
        }

        private static ProductionOptionModel Option(int building, string unit)
        {
            var ps = Battle.ProductionSystem;
            ProductionProviderId provider = ProductionProviderId.Invalid;
            ProductionOptionId option = ProductionOptionId.Invalid;
            if (building < 0 || !ps.IsProductionProvider(building, out provider) || !ps.TryGetProductionOptionModelId(provider, unit, out option)) return null;
            return ps.GetProductionOption(option);
        }

        private static void CheckOption(int building, string unit, float seconds, float requisition, float power)
        {
            var m = Option(building, unit);
            float r = -1, p = 0;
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

        // ---- positions, selection, screenshots -------------------------------------------------------------

        private static Vector2D? Pos(int entity)
        {
            Vector2D p = default;
            return entity >= 0 && Battle.SpatialSystem.TryGetPosition(entity, out p) ? p : (Vector2D?)null;
        }

        private static float Dist(Vector2D? a, Vector2D b) =>
            a.HasValue ? (float)Math.Sqrt((a.Value.X - b.X) * (a.Value.X - b.X) + (a.Value.Y - b.Y) * (a.Value.Y - b.Y)) : float.MaxValue;

        private static void ShotAt(Vector2D? at, float zoom, string what)
        {
            if (!at.HasValue) { Log.LogInfo($"[M25] no position for the screenshot '{what}'"); return; }
            TestDriver.ShotAt(at.Value.X, at.Value.Y, zoom, what);
        }

        private static void Select(int entity)
        {
            if (entity < 0) { Log.LogInfo("[M25] nothing to select"); return; }
            var ids = new IlList();
            ids.Add(entity);
            Battle.Instance.RequestSelect(SelectMode.Replace, ids, (BattleSlotId)Slot);
            Log.LogInfo($"[M25] selected #{entity}");
        }

        private static bool Near(float value, float expected) => Math.Abs(value - expected) < 0.01f;

        // ---- the opponent (m23's) --------------------------------------------------------------------------------

        /// <summary>Stops the plan if the match ended (the battle stays loaded on the result screen).</summary>
        private static bool BattleEnded(float t)
        {
            int hqs = OrkHqs();
            if (hqs != _orkHqs) { Log.LogInfo($"[M25] t={t:F0}s Ork HQs {_orkHqs} -> {hqs}"); _orkHqs = hqs; }
            var os = Battle.OutcomeSystem;
            if (os == null || !os.GameIsEnding) return false;
            Expect(false, $"the match goes on until the plan ends (it ended at t={t:F0}s, state {os.CurrentState}, Ork HQs {hqs})");
            Finish();
            return true;
        }

        private static int OrkHqs()
        {
            var ids = new IlList();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)Enemy, ids);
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
                var b = Pos(ids[i]);
                if (b.HasValue) bases.Add(b.Value);
            }
            if (bases.Count == 0) return;
            var kill = new List<int>();
            var names = new StringBuilder();
            foreach (int u in Units(null, Enemy))
            {
                var p = Pos(u);
                if (!p.HasValue || !bases.Exists(b => Dist(p, b) <= RaidRadius)) continue;
                kill.Add(u);
                // evidence for R9b: a raider this close may have set a mine off
                bool atMine = IgContent.MinesReady && (Dist(p, Mine1At) <= 10f || Dist(p, Mine2At) <= 10f);
                names.Append($" #{u}{(atMine ? " (at a mine)" : "")}");
            }
            if (kill.Count == 0) return;
            Log.LogInfo($"[M25] t={_t:F0}s killing Ork units near the base:{names}");
            foreach (int id in kill) Battle.Instance.RequestKillEntity(EntityType.Unit, id);
        }
    }
}
