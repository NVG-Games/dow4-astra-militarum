// M2.6 test plan ("m26"): the eight research items, the Cadian Sharpshooters, the Tank Commander, the Rogal Dorn Castigator, the
// regimental orders, Krak Grenades and the Auspex Servo-skull. Developer test helpers (off unless the [Test] config asks for them).
// Game calls checked against build 7087; those of the m26 fix 2 parts (R8, R21b, R22, the site watch) against build 7153.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BepInEx.Logging;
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
using KingArt.BattleLib.Messages.Public;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Public.Upgrades;
using KingArt.BattleLib.Research;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Systems;
using KingArt.BattleLib.Upgrades;
using KingArt.UI.DataBindingItems.InGameHud;
using KingArt.UI.DataBindingItems.InGameHud.Research;
using Vectrics;
using AstraMilitarum.Guard;
using IlList = Il2CppSystem.Collections.Generic.List<int>;
using KData = KingArt.Data;

namespace AstraMilitarum.Testing
{
    /// <summary>
    /// Runs after the m1 lobby flow with the lobby default hero (the Commander), slot 1 (the local Guard player) on
    /// HiveCity_Manufactorum_HiveCity_Skirmish_2P_02_reduced10. Every expectation logs "[M26] PASS: ..." or "[M26] FAILED: ...";
    /// checks resting on a game reading not proven yet log "[M26] PASS (I): ..." or "[M26] UNEXPECTED (I): ..." and are counted apart,
    /// never as failed. The runner is m25's: rows in order (each at its time or on its event, at least 1 s after the previous one),
    /// side chains beside them; a purchase or a selection opens a quiet window in which no other sequence acts. Three Enginseers:
    /// A builds Tactica Control, B the Infantry Command and the Mechanized Command, C the battery and the Armoured Command; when one is
    /// lost, WatchSites lets another continue his site. Ability uses act on the selection (RequestUseAbility has no caster parameter).
    /// The plan never ends the match: every kill goes through SafeAround (debug explosions only far from every Guard unit and
    /// structure; a raider at an Enginseer is removed without one), no KillAllStructures, never an HQ; the only kill of a
    /// Guard unit is the Tank Commander's (R25, last). With [General] TankCommanderHero = false (the H3 run, final recipe §15.6) only
    /// the tank rows run. Hook-free throughout.
    /// </summary>
    internal static class M26Test
    {
        internal static ManualLogSource Log;
        /// <summary>The plan has finished (TestDriver's QuitAfterScreenshots waits for it).</summary>
        internal static bool Done;
        private const int Slot = 1, Enemy = 2;
        /// <summary>Event rows give up then; R26 runs at the latest then, R27 at EndAt.</summary>
        private const float GiveUpAt = 660f, EndAt = 720f;
        /// <summary>Every 5 s KillRaiders takes Ork units off the field that are closer than RaidRadius to a Guard structure, or closer
        /// than BuilderRadius to an Enginseer or an open site: a deff dread shoots from 60 m, a kannon gunwagon from 65 m
        /// (_rangedCombatRange [V dump 7153]), and an Ork unit covers up to about 37 m between two scans (5.5-7.5 m/s [I]).</summary>
        private const float RaidRadius = 70f, BuilderRadius = 100f;
        private const float GateDelay = 1f;
        private const float TicksPerSecond = 16f;
        // build plots (m22/m24/m25, all built in earlier runs); the simulation does not check placement (0326D720)
        private static readonly Vector2D BarracksAt = new Vector2D(-229.9f, -46.2f);
        private static readonly Vector2D TacticaAt = new Vector2D(-309.9f, -117.1f);
        private static readonly Vector2D MechAt = new Vector2D(-229.9677f, -137.8f);
        private static readonly Vector2D ArmAt = new Vector2D(-103.7f, -33.3f);
        private static readonly Vector2D Battery2At = new Vector2D(-229.9677f, -117.8f);
        private static readonly Vector2D Battery3At = new Vector2D(-209.9677f, -137.8f);
        private static readonly Vector2D FogAt = new Vector2D(0f, 0f);   // [I] in fog
        private const string OrkProbe = "unit_ork_shootaboy_shoota_default", DeffDread = "unit_ork_deffdread_bigshoota_default",
            DeffDreadMelee = "unit_ork_deffdread_melee",   // R8: it cannot shoot back
            Gunwagon = "unit_ork_gunwagon_kannon_default";

        private static float _t, _nextKill, _nextScan, _nextLog;
        private static int _passed, _failed, _unexpected, _orkHqs = -1;
        private static bool _setup;
        /// <summary>The full plan; false in the H3 run ([General] TankCommanderHero = false): the tank rows only.</summary>
        private static bool Full => IgContent.TankCommanderHero;
        // the runner
        private static List<Seq> _rows;
        private static readonly List<Seq> _side = new List<Seq>();
        /// <summary>The side chains that check a payment (R4, R9, R12b, R14b).</summary>
        private static readonly List<Seq> _payers = new List<Seq>();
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
        private static readonly HashSet<string> _probeKeys = new HashSet<string>();
        // entities
        private static int _a = -1, _b = -1, _c = -1, _hq = -1, _cad = -1, _shock = -1, _tarantula = -1;
        private static int _barracks = -1, _tactica = -1, _mech = -1, _arm = -1, _battery = -1;
        private static int _snipers = -1, _cmd = -1, _kasrkin = -1, _sentinel = -1, _dorn = -1, _tc = -1, _hero = -1, _newCad = -1, _farCad = -1;
        /// <summary>R15b's Rogal Dorn (the padlock comparison); R17-R20 use _dorn.</summary>
        private static int _dornFirst = -1;
        /// <summary>The Ork controls of R1b and R4: a squad of the Ork AI's own (OrkSquad), read only.</summary>
        private static int _fteOrk = -1, _foOrk = -1;
        // one field per row's Ork probe: R17 (main row) and R22 (side chain) may overlap in time
        private static int _orkControl = -1, _dreadControl = -1, _aimedProbe = -1, _krakProbe = -1, _fistProbe = -1, _ablativeProbe = -1;
        /// <summary>The spawned Ork probes in use, each with the end of its time. KillRaiders leaves them alone; their rows kill them right
        /// after the last read, and ReapProbes kills one its row left behind. The Ork AI commands a probe like any unit of its own: run
        /// 2's deff dread walked from FogAt to the Armoured Command's site in two minutes.</summary>
        private static readonly Dictionary<int, float> _probes = new Dictionary<int, float>();
        private const float ProbeHold = 90f;
        // row state
        private static bool _r1bPassed, _batteryOrdered;
        private static int _stdOldCad = -1, _stdOldLevel = -9;
        // R11 and R21 each keep their own "Cadians before" list (R21 also waits for R11: its far control is a Cadian squad too)
        private static readonly List<int> _cadBefore = new List<int>(), _cadBeforeStd = new List<int>(), _skullsBefore = new List<int>();
        private static readonly Dictionary<string, float> _base = new Dictionary<string, float>();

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
                    if (t >= _nextKill) { _nextKill = t + 5f; Guarded("raid cleanup", KillRaiders); }
                }
                if (Heartbeat(t)) return;
                if (t >= EndAt)
                {
                    // R27 by the clock (final recipe §15.4): rows still open have reported themselves at GiveUpAt
                    var open = _side.FindAll(s => s.Started && !s.Done).ConvertAll(s => s.Name);
                    if (_row < _rows.Count) open.Insert(0, _rows[_row].Name);
                    Expect(open.Count == 0, $"nothing is still running at the time limit (t={t:F0}s): [{string.Join(", ", open)}]");
                    End();
                    return;
                }
                if (_setup && t >= _nextScan) { _nextScan = t + 1f; Guarded("building and probe scan", FindBuildings); }
                if (_setup && t >= _nextLog && t < GiveUpAt) { _nextLog = t + 10f; Guarded("buildings line", LogBuild); }
                // a side chain's payment check before any purchase of this step: after a long frame its quiet window is over too, and a
                // row's purchase would count as its own. Only the paying chains: R15b must stay last (see there)
                if (_payers.Contains(_quietOwner)) _quietOwner.Tick(t);
                _watch.Tick(t);   // before the rows: the quiet window its order opens then holds in this step too (WatchSites)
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

        private static int _guarded;

        /// <summary>A helper beside the rows. It reads lists the simulation changes at the same time: a read that throws costs this round
        /// (logged), not the plan as an exception in Step would.</summary>
        private static void Guarded(string what, Action helper)
        {
            try { helper(); }
            catch (Exception e) { if (_guarded++ < 10) Log.LogWarning($"[M26] t={_t:F0}s {what}: {First(e)}"); }
        }

        private static void Expect(bool ok, string what)
        {
            if (ok) { _passed++; Log.LogInfo("[M26] PASS: " + what); }
            else { _failed++; Log.LogError("[M26] FAILED: " + what); }
        }

        /// <summary>An inferred check: "PASS (I)" or "UNEXPECTED (I)", counted apart, never FAILED.</summary>
        private static void ExpectI(bool ok, string what)
        {
            if (ok) { _passed++; Log.LogInfo("[M26] PASS (I): " + what); }
            else { _unexpected++; Log.LogWarning("[M26] UNEXPECTED (I): " + what); }
        }

        private static void Finish()
        {
            if (Done) return;
            Log.LogInfo($"[M26] done: {_passed} passed, {_failed} failed, {_unexpected} unexpected (inferred checks)");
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
            Log.LogInfo($"[M26] skipped: {part} not available");
            _stopRow = true;
            return false;
        }

        // ---- the runner (m25's) ----------------------------------------------------------------------------------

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
            internal float BaseReq, BasePow, BaseCp, BaseAt, ReqRate, PowRate;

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
                    Log.LogInfo($"[M26] t={t:F0}s {Name}");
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
                    Log.LogInfo($"[M26] t={t:F0}s {Name}: step {_next + 1} read a list that was changing; once more");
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

        /// <summary>SafeKill of a row's probe, retried once a second: 20 tries outlast SafeKill's own 15 s give-up, so an unsafe
        /// probe ends in its "skipped: killing ..." line, never in "gave up".</summary>
        private static StepDef KillStep(Func<int> probe, string what) => Retry(0f, () => SafeKill(probe(), what), every: 1f, tries: 20);

        /// <summary>An event trigger that also fires at the give-up time (the first step then reports the missing event).</summary>
        private static Func<bool> When(Func<bool> ev) => () => ev() || _t >= GiveUpAt;

        /// <summary>As When, and at once when the part under test is not there (its Happened step then logs the skip): a row
        /// never holds the rows after it waiting for an event that cannot come.</summary>
        private static Func<bool> When(Func<bool> ready, Func<bool> ev) => () => !ready() || ev() || _t >= GiveUpAt;

        /// <summary>The first step of an event row: skipped when its part did not load (or the H3 run skips it), FAILED when the
        /// trigger fired only at the give-up time.</summary>
        private static StepDef Happened(Func<bool> ready, string part, Func<bool> ev, string what) => Do(() =>
        {
            if (!Needs(ready(), part)) return;
            if (ev()) return;
            Expect(false, $"{what} (not seen by t={_t:F0}s)");
            _stopRow = true;
        });

        private static List<Seq> Rows()
        {
            // ---- side chains ----
            // the Commander (for R21b) is queued 1.5 s after the resources: each tick runs the start actions before AddResourceAction
            // (m22), so a queue in SpawnEnginseers' own tick met power 0 < 30 and was refused (m26 run 1: never paid, never spawned)
            var r1 = Row(5f, "R1 resources, Enginseers B and C, the Commander", Do(SpawnEnginseers),
                After(1.5f, QueueCommander),
                After(1.5f, () => { if (Full) ExpectPaid("the Commander queued at the HQ (for R21b)", CommanderReq, CommanderPow); }),
                Retry(0f, FindEnginseers));
            // its own sequence, not in _side: R26 waits for those, and this one never ends
            _watch = On("the Enginseer and site watch", () => r1.Done, Retry(0f, WatchSites, every: 1f, tries: int.MaxValue));
            // after the Commander is on the field: a hero stratagem may need its hero [I]
            var r1b = On("R1b For the Emperor! (validates the incoming-damage reader)", () => r1.Done && (FirstUnit(IgContent.Commander) >= 0 || _t >= 90f),
                Do(() =>
                {
                    if (!Needs(Full && IgContent.Stratagems.Contains(IgContent.StratForTheEmperor), "For the Emperor! (or the H3 run)")) return;
                    _cad = FirstUnit(IgContent.Cadians);
                    _fteOrk = OrkSquad();
                    _base["fte cad"] = Incoming(_cad);
                    _base["fte ork"] = Incoming(_fteOrk);
                    Log.LogInfo($"[M26] For the Emperor! baseline: Cadians #{_cad} incoming {_base["fte cad"]:F3}, Ork control #{_fteOrk} {_base["fte ork"]:F3}");
                    Snapshot();
                    Quiet(2.5f);
                    Trigger(IgContent.StratForTheEmperor, null, new Vector2D(1f, 0f));
                }),
                After(1.5f, () =>
                {
                    float cad = Incoming(_cad);
                    _r1bPassed = Near2(_base["fte cad"], 1f) && Near2(cad, 0.5f);
                    Expect(_r1bPassed, $"For the Emperor! on the Cadians #{_cad}: incoming {_base["fte cad"]:F3} -> {cad:F3} (expected 1.0 -> 0.5; validates the reader)");
                    ExpectControl(_fteOrk, _base["fte ork"], Incoming(_fteOrk), 0.01f, "For the Emperor! leaves");
                }),
                After(22f, () => Expect(Near2(Incoming(_cad), 1f), $"For the Emperor! over: Cadians #{_cad} incoming {Incoming(_cad):F3} (expected 1.0)")));
            _side.Add(r1b);
            var r9a = On("R9a Shock Troops capture a power node (the Supply Lines precondition)", () => r1.Done && _t >= 12f,
                Do(() => { if (Needs(Full, "the full plan")) CaptureNode(); }),
                Retry(5f, () => Producers().Count > 0, every: 2f, tries: 60),
                Do(() => Log.LogInfo($"[M26] t={_t:F0}s slot 1 power producers: [{string.Join(", ", Producers())}]")));
            _side.Add(r9a);
            var r3 = On("R3 Infantry Command panel", When(() => !Full || Finished(_barracks)),
                Happened(() => Full, "the full plan", () => Finished(_barracks), "the Infantry Command finished"),
                Do(() => Expect(_tactica < 0, $"Tactica Control not placed yet (#{_tactica}): the research gates are still closed")),
                Do(() => { Select(_barracks); Quiet(3.5f); }),
                Retry(1.5f, BarracksPanel, every: 1f, tries: 8),
                After(2f, () => { }));
            var r4 = On("R4 Forward Observers", () => r3.Done,
                Do(() =>
                {
                    if (!Needs(Full && IgContent.ObserversReady && _barracks >= 0, "Forward Observers")) return;
                    _cad = FirstUnit(IgContent.Cadians);
                    _base["fo cad"] = Conquer(_cad, out string how);
                    _foOrk = OrkSquad();
                    _base["fo ork"] = Conquer(_foOrk, out string _);
                    Log.LogInfo($"[M26] Forward Observers baseline: Cadians #{_cad} conquer speed {_base["fo cad"]:F3} ({how}), Ork control #{_foOrk} {_base["fo ork"]:F3}");
                    Snapshot();
                    Quiet(2f);
                    StartResearch(_barracks, IgContent.ResObservers);
                }),
                After(1.5f, () => ExpectPaid("Forward Observers (free)", 0f, 0f)),
                Retry(0f, () => Researched(IgContent.ResObservers), every: 1f, tries: IgContent.Secs(IgContent.ResObservers) + 3),
                After(1f, () =>
                {
                    float now = Conquer(_cad, out string how), ork = Conquer(_foOrk, out string _);
                    bool generic = how.StartsWith("generic");
                    string text = $"Forward Observers: Cadians #{_cad} conquer speed {_base["fo cad"]:F3} -> {now:F3} ({how}; expected x1.5)";
                    bool ok = _base["fo cad"] > 0f && Math.Abs(now / _base["fo cad"] - 1f - IgContent.ObserversRel) <= 0.02f;
                    if (generic) ExpectI(ok, text); else Expect(ok, text);
                    ExpectControl(_foOrk, _base["fo ork"], ork, 0.01f, "Forward Observers leave");
                }));
            _side.Add(r4);
            var r9 = On("R9 Munitorum Supply Lines I", () => (!Full || Finished(_tactica)) && (!Full || r9a.Done),
                Do(() => { if (Needs(Full && IgContent.SupplyReady, "Supply Lines")) SupplyStart(IgContent.ResSupply1); }),
                After(1.5f, () => ExpectPaid("Supply Lines I (free)", 0f, 0f)),
                Retry(0f, () => Researched(IgContent.ResSupply1), every: 1f, tries: IgContent.Secs(IgContent.ResSupply1) + 20),
                After(3f, () => SupplyCheck("Supply Lines I")));
            _side.Add(r9);
            var r6b = On("R6b battery build", () => _batteryOrdered,
                // WatchSites goes on to the second plot when the first is refused (§15.3), and to another Enginseer when the builder is lost
                Retry(2f, () =>
                {
                    _battery = NearStructure(IgContent.BatteryBuilt, Battery2At, Battery3At);
                    if (_battery < 0) return false;
                    Log.LogInfo($"[M26] battery #{_battery} placed ({Phase(_battery)})");
                    return true;
                }, every: 1f, tries: 30),
                Retry(0f, () => Finished(_battery = NearStructure(IgContent.BatteryBuilt, Battery2At, Battery3At)), every: 1f, tries: 200),
                Do(() =>
                {
                    // its base for the Entrenchment rows: the levels done by now come off (3000 expected [I: the M2.4 reading is inferred])
                    int done = (Researched(IgContent.ResEntrench1) ? 1 : 0) + (Researched(IgContent.ResEntrench2) ? 1 : 0);
                    _base["battery"] = MaxHp(_battery) - (IgContent.EntrenchBattery ? IgContent.EntrenchAbs * done : 0f);
                    Log.LogInfo($"[M26] t={_t:F0}s battery #{_battery} finished: max health {MaxHp(_battery)} with {done} Entrenchment level(s), base {_base["battery"]}");
                }));
            _side.Add(r6b);
            var r12b = On("R12b Armoured Command build", () => Researched(IgContent.ResArmoured) || _t >= GiveUpAt,
                Happened(() => IgContent.TiersReady, "the tiers", () => Researched(IgContent.ResArmoured), "Armoured Regiment Mobilisation researched"),
                Retry(0f, () => TakeBuilder(ref _c, "C", ArmAt), every: 1f, tries: BuilderTries),
                After(1f, () => { Snapshot(); Build("the Armoured Command", IgContent.ConArmCommand, IgContent.ArmCommand, _c, ArmAt); }),
                After(1.5f, () => ExpectPaid("Armoured Command", 450f, 50f)));
            _side.Add(r12b);
            var r14b = On("R14b Munitorum Supply Lines II", () => Full && r9.Done && Researched(IgContent.ResSupply1) && Finished(_mech),   // R9 has measured the income by then
                Do(() => SupplyStart(IgContent.ResSupply2)),
                After(1.5f, () => ExpectPaid("Supply Lines II (free)", 0f, 0f)),
                Retry(0f, () => Researched(IgContent.ResSupply2), every: 1f, tries: IgContent.Secs(IgContent.ResSupply2) + 20),
                After(3f, () => SupplyCheck("Supply Lines II")));
            _side.Add(r14b);
            _payers.AddRange(new[] { r4, r9, r12b, r14b });
            var r7 = On("R7 Cadian Sharpshooters", When(() => Full && IgContent.SharpshootersReady, () => (_snipers = FirstUnit(IgContent.Sharpshooters)) >= 0),
                Happened(() => Full && IgContent.SharpshootersReady, "the Sharpshooters", () => _snipers >= 0, "a Sharpshooter squad spawned"),
                After(1f, SnipersSpawned),
                Do(() => { Select(_snipers); Quiet(3.5f); }),
                Retry(1.5f, () => SectionCheck(_snipers, "Sharpshooters", new List<string> { IgContent.AbiAimedShot }), every: 1f, tries: 5));
            var r8 = On("R8 Aimed Shot", () => r7.Done,
                Happened(() => Full && IgContent.SharpshootersReady && IgContent.SharpshootersAimedShot, "the Sharpshooters' Aimed Shot", () => _snipers >= 0, "Sharpshooters spawned"),
                // fix2: a wall stood between the rally point and the probe in runs 1 and 2; the squad walks to a measured firing lane.
                // The Retry steps of R8 end by themselves: one that runs out would stop the row before its KillStep
                Do(AimedWalk),
                Retry(1f, AimedArrived, every: 0.5f, tries: 80),
                // the selection settles before the probe exists; one padlock read of the cells (fix1 diagnostics)
                Do(() => { if (_aimedSkip == null) { Select(_snipers); Quiet(3f); } }),
                Retry(1.5f, () => _aimedSkip != null || LockProbe(_snipers, "Sharpshooters (before Aimed Shot)", 1), every: 1f, tries: 3),
                Retry(0f, AimedShotRun, every: 0f, tries: AimedSteps),
                Do(AimedShotCheck),
                Retry(0f, AimedShotSilent, every: 0f, tries: AimedSteps),
                KillStep(() => _aimedProbe, "the deff dread probe"),
                Do(AimedBack));
            _side.Add(r8);
            // a main row (in the list below), declared here for R21's trigger: R21 spawns its far Cadian control only after R11 has
            // found its newly trained Cadians, so R11 never takes the debug-spawned control for them
            var r11 = On("R11 Regimental Standard", When(() => Full && IgContent.StandardReady, () => Researched(IgContent.ResStandard)),
                Happened(() => Full && IgContent.StandardReady, "the Regimental Standard", () => Researched(IgContent.ResStandard), "the Regimental Standard researched"),
                Do(StandardQueue),
                Retry(5f, StandardFound, every: 1f, tries: 60),
                After(1f, StandardCheck));
            // R21, R21b, R22, R23 run beside the tank rows (they need the Command Squad, the Kasrkin and the Shock Troops)
            var r21 = On("R21 regimental orders", () => r8.Done && r9a.Done && (r11.Done || _t >= GiveUpAt) && (_cmd >= 0 || _t >= GiveUpAt) && (_kasrkin >= 0 || _t >= GiveUpAt),
                Do(() => { if (Needs(Full && IgContent.OrdersReady && _cmd >= 0, "the regimental orders")) OrdersGather(); }),
                // ends by itself after OrdersWait s (a WARNING, the reads go on with the squads that arrived): never "gave up"
                Retry(2f, OrdersGathered, every: 1f, tries: (int)OrdersWait + 20),   // the Shock Troops walk back from the power node
                Do(() => { Select(_cmd); Quiet(3f); }),
                Retry(1.5f, OrdersSectionStep, every: 1f, tries: OrdersSectionTries + 1),
                Do(() => OrderPrep("frfsrf")), After(1.5f, () => OrderCast("frfsrf")),
                After(1.5f, () => OrderRead("frfsrf", early: true)), After(10.5f, () => OrderRead("frfsrf", early: false)),
                Do(() => OrderPrep("takecover")), After(1.5f, () => OrderCast("takecover")),
                After(1.5f, () => OrderRead("takecover", early: true)), After(15.5f, () => OrderRead("takecover", early: false)),
                Do(() => OrderPrep("forward")), After(1.5f, () => OrderCast("forward")),
                After(1.5f, () => OrderRead("forward", early: true)), After(10.5f, () => OrderRead("forward", early: false)),
                Do(() => ShotAt(Pos(_cmd), float.NaN, "Command Squad orders")));
            _side.Add(r21);
            var r21b = On("R21b the Commander attached to the Command Squad", () => r21.Done, AttachSteps());
            _side.Add(r21b);
            var r22 = On("R22 Krak Grenades", () => r21b.Done,
                Do(() =>
                {
                    DetachIfAttached("R22");   // R21b's own detach step is skipped when a step of it threw
                    if (Needs(Full && IgContent.KrakReady && _kasrkin >= 0, "Krak Grenades and the Kasrkin")) KrakProbe();
                }),
                Retry(0.5f, ProbesSettled, every: 0.5f, tries: 14),
                Retry(0f, KrakPreWindow, every: 0.2f, tries: 30),
                Do(() => { Select(_kasrkin); Quiet(2.5f); }),
                After(1.5f, KrakUse),
                Retry(0f, KrakPostWindow, every: 0.2f, tries: 30),
                Do(KrakCheck),
                KillStep(() => _krakProbe, "the gunwagon probe"),   // its last read was the window above
                Do(() => { Select(_kasrkin); Quiet(3.5f); }),
                // fix1: [equipment, equipment, Krak] with the M2.4 slots (Krak on E = Order_Slot_7 [V run 1, screenshot 204]), else
                // [Krak] in its own holder; run 1 expected 3 ability items, but an equipment cell carries none
                Retry(1.5f, () => SectionCheck(_kasrkin, "Kasrkin", new List<string> { IgContent.AbiKrak },
                    firstKey: IgContent.KasrkinSlots ? 7 : 5, cells: IgContent.KasrkinSlots ? 3 : 1), every: 1f, tries: 5));
            _side.Add(r22);
            var r23 = On("R23 Auspex Servo-skull", () => r22.Done,
                Do(() => { if (Needs(Full && IgContent.AuspexReady && _cmd >= 0, "the Auspex and the Command Squad")) SpawnProbe(OrkProbe, FogAt, id => _orkControl = id); }),
                Retry(0.5f, ProbesSettled, every: 0.5f, tries: 14),
                After(1f, AuspexStart),
                After(1.5f, AuspexUse),
                Retry(0f, AuspexSpawned, every: 1f, tries: 4),
                Retry(0f, AuspexVision, every: 1f, tries: 15),
                // its last read: a raider like any other from here on. Killed below: the skull beside it would stand in the explosion
                Do(() => _probes.Remove(_orkControl)),
                Retry(1f, AuspexGone, every: 1f, tries: 55),
                KillStep(() => _orkControl, "the Ork control"));
            _side.Add(r23);
            // fix1 diagnostics: the padlock comparison for R16. The first Rogal Dorn is no hero but rolls out of the same Armoured
            // Command with the vanilla cannon shot, retreat and repair: probed 2 s after it appears, as the Tank Commander is.
            // Each LockProbe read holds Quiet (no other row runs a step), up to ~16 s: never while R21 or R21b runs (their timed
            // order reads would slip past the 10-15 s buffs), and last in _side so a timed step of another row goes first when a
            // quiet ends (fix1 verification).
            var r15bWhen = When(() => IgContent.TiersReady, () => (_dornFirst = FirstUnit(IgContent.RogalDorn)) >= 0);
            var r15b = On("R15b the Rogal Dorn's first selection (padlock comparison)",
                () => !(r21.Started && !r21.Done) && !(r21b.Started && !r21b.Done) && r15bWhen(),
                Happened(() => IgContent.TiersReady, "the tiers", () => _dornFirst >= 0, "a Rogal Dorn rolled out"),
                After(2f, () => { Select(_dornFirst); Quiet(3.5f); }),
                Retry(1.5f, () => LockProbe(_dornFirst, "Rogal Dorn (first selection)", 15), every: 1f, tries: 20));
            _side.Add(r15b);

            // ---- main rows ----
            return new List<Seq>
            {
                Row(2f, "R0a select Enginseer A (IgHud keeps the HUD reference)", Do(() =>
                {
                    _a = FirstUnit(IgContent.Enginseer);
                    if (_a < 0) { Expect(false, "an Enginseer on the field"); return; }
                    Select(_a);
                }), After(1.5f, () => Expect(IgHud.ContextMenu != null, "IgHud stores the context menu for m26"))),
                Row(3f, "R0 setup", Do(Setup)),
                r1,
                Row(8f, "R2 Infantry Command (Enginseer B)",
                    Do(() => Needs(Full, "the full plan")),
                    Retry(0f, () => TakeBuilder(ref _b, "B", BarracksAt), every: 1f, tries: BuilderTries),
                    After(1f, () => { Snapshot(); Build("the Infantry Command", IgContent.ConBarracks, IgContent.Barracks, _b, BarracksAt); }),
                    After(1.5f, () => ExpectPaid("Infantry Command", 175f, 0f))),
                r3,
                Row(0f, "R3b Tactica Control (Enginseer A)",
                    Retry(0f, () => TakeBuilder(ref _a, "A", TacticaAt), every: 1f, tries: BuilderTries),
                    After(1f, () => { Snapshot(); Build("Tactica Control", IgContent.ConTacticaControl, IgContent.TacticaControl, _a, TacticaAt); }),
                    After(1.5f, () => ExpectPaid("Tactica Control", 120f, 10f))),
                On("R5 T2 gates", When(() => Finished(_tactica)),
                    Happened(() => IgContent.TiersReady, "the tiers", () => Finished(_tactica), "Tactica Control finished"),
                    After(GateDelay, TacticaGates),
                    Do(() => { Select(_tactica); Quiet(3.5f); }),
                    Retry(1.5f, () => TacticaPanel(3, "with Tactica Control"), every: 1f, tries: 8)),
                Row(0f, "R6 queue (squads, research, Mechanized Command, battery)",
                    Do(() => { if (Full) QueueSquad(IgContent.Sharpshooters, IgContent.SharpshootersReady, 150f, 10f); }),
                    After(1.5f, () => { if (Full && IgContent.SharpshootersReady) ExpectPaid("Sharpshooters queued", 150f, 10f); }),
                    After(0.5f, () => { if (Full) QueueSquad(IgContent.CommandSquad, IgContent.CommandSquadReady, 160f, 15f); }),
                    After(1.5f, () => { if (Full && IgContent.CommandSquadReady) ExpectPaid("Command Squad queued", 160f, 15f); }),
                    After(0.5f, () => { if (Full) QueueSquad(IgContent.Kasrkin, IgContent.KasrkinReady, IgContent.KasrkinPrice.Req, IgContent.KasrkinPrice.Pow); }),
                    After(1.5f, () => { if (Full && IgContent.KasrkinReady) ExpectPaid("Kasrkin queued", IgContent.KasrkinPrice.Req, IgContent.KasrkinPrice.Pow); }),
                    After(0.5f, () =>
                    {
                        if (!Full) return;
                        _tarantula = FirstStructure(IgContent.Tarantula);
                        _base["tarantula"] = MaxHp(_tarantula);
                        _base["hq"] = MaxHp(_hq);
                        _base["barracks"] = MaxHp(_barracks);
                        _base["ork hq"] = OrkHqMaxHp();
                        if (IgContent.EntrenchReady) { Snapshot(); Quiet(2f); StartResearch(_tactica, IgContent.ResEntrench1); }
                        if (IgContent.StandardReady && _barracks >= 0)
                        {
                            // R11's "old squad" baseline: its level when the Standard is requested (it may have earned one before)
                            _stdOldCad = FirstUnit(IgContent.Cadians);
                            _stdOldLevel = Level(_stdOldCad);
                            StartResearch(_barracks, IgContent.ResStandard);
                        }
                        bool can = Battle.ResearchSystem.CanBeResearched((BattleSlotId)Slot, IgContent.ResArmoured);
                        Expect(!can, $"{IgContent.ResArmoured} refused before the Mechanized Command (the gate the simulation enforces): can be researched {can}");
                    }),
                    After(1.5f, () => { if (Full && IgContent.EntrenchReady) ExpectPaid("Entrenchment I and the Regimental Standard (free)", 0f, 0f); }),
                    Retry(0.5f, () => TakeBuilder(ref _b, "B", MechAt), every: 1f, tries: BuilderTries),
                    After(1f, () => { Snapshot(); Build("the Mechanized Command", IgContent.ConMechCommand, IgContent.MechCommand, _b, MechAt); }),
                    After(1.5f, () => ExpectPaid("Mechanized Command", 300f, 30f)),
                    Retry(0.5f, () =>
                    {
                        if (!Full || !IgContent.BatteryReady) return true;
                        if (!TakeBuilder(ref _c, "C", Battery2At)) return false;
                        Build("the battery", IgContent.ConBattery, IgContent.BatteryBuilt, _c, Battery2At, Battery3At);
                        _batteryOrdered = true;
                        return true;
                    }, every: 1f, tries: BuilderTries)),
                r7,
                On("R10 Entrenchment I", When(() => Full && IgContent.EntrenchReady, () => Researched(IgContent.ResEntrench1)),
                    Happened(() => Full && IgContent.EntrenchReady, "Entrenchment", () => Researched(IgContent.ResEntrench1), "Entrenchment I researched"),
                    After(1f, () => EntrenchCheck(1))),
                r11,
                On("R12 Mechanized Command", When(() => Finished(_mech)),
                    Happened(() => IgContent.TiersReady, "the tiers", () => Finished(_mech), "the Mechanized Command finished"),
                    Do(() => { Select(_mech); Quiet(3.5f); }),
                    Retry(1.5f, MechPanel, every: 1f, tries: 8),
                    Do(() =>
                    {
                        if (Full && IgContent.ChassisReady) SpawnProbe(DeffDread, FogAt, id => { _dreadControl = id; if (id >= 0) _base["dread"] = Stats(id, out float _, out float hp) ? hp : -1f; });
                        ProductionProbe.LogAndQueueAt(Log, Slot, _mech, IgContent.Sentinel);
                        if (Full && IgContent.ChassisReady) StartResearch(_mech, IgContent.ResChassis);
                    }),
                    After(1f, () =>
                    {
                        bool can = Battle.ResearchSystem.CanBeResearched((BattleSlotId)Slot, IgContent.ResArmoured);
                        Expect(can, $"{IgContent.ResArmoured} can be researched with the Mechanized Command: {can}");
                        Snapshot();
                        Quiet(2f);
                        StartResearch(_tactica, IgContent.ResArmoured);
                    }),
                    After(1.5f, () => ExpectPaid("Armoured Regiment Mobilisation", 250f, 75f)),
                    After(0.5f, () =>
                    {
                        if (!Full || !IgContent.EntrenchReady) return;
                        _base["tarantula 1"] = MaxHp(_tarantula);
                        StartResearch(_tactica, IgContent.ResEntrench2);
                    })),
                On("R13 Reinforced Chassis", When(() => Full && IgContent.ChassisReady, () => (_sentinel = FirstUnit(IgContent.Sentinel)) >= 0 && Researched(IgContent.ResChassis)),
                    Happened(() => Full && IgContent.ChassisReady, "Reinforced Chassis", () => _sentinel >= 0 && Researched(IgContent.ResChassis),
                        "a Sentinel and Reinforced Chassis"),
                    Retry(0f, ProbesSettled, every: 0.5f, tries: 14),
                    After(GateDelay, () =>   // as R10/R18: the trigger fires on the Sentinel's first frame
                    {
                        bool known = Stats(_sentinel, out float armour, out float hp);
                        Expect(known && Math.Abs(hp - 1495f) <= 1f, $"Sentinel #{_sentinel} with Reinforced Chassis: max health {hp} (expected 1300 x 1.15 = 1495), armour {armour}");
                        Stats(_dreadControl, out float _, out float dread);
                        ExpectControl(_dreadControl, _base.GetValueOrDefault("dread", -1f), dread, 1f, "Reinforced Chassis (max health) leaves");
                    }),
                    KillStep(() => _dreadControl, "the deff dread control")),
                // Supply Lines II by its side chain's end (r14b gives up on its own), so the panel shows both II items
                On("R14 Entrenchment II and the Tactica panel", When(() => Full && IgContent.EntrenchReady, () => Researched(IgContent.ResEntrench2)
                    && (!IgContent.SupplyReady || r14b.Done || (r9.Done && !Researched(IgContent.ResSupply1)))),
                    Happened(() => Full && IgContent.EntrenchReady, "Entrenchment", () => Researched(IgContent.ResEntrench2), "Entrenchment II researched"),
                    After(1f, () => EntrenchCheck(2)),
                    Do(() => { Select(_tactica); Quiet(3.5f); }),
                    Retry(1.5f, () => TacticaPanel(5, "after the II items"), every: 1f, tries: 8),
                    After(0.5f, () => ShotAt(Pos(_tactica), float.NaN, "Tactica Control research"))),
                On("R15 Armoured Command panel", When(() => Finished(_arm)),
                    Happened(() => IgContent.TiersReady, "the tiers", () => Finished(_arm), "the Armoured Command finished"),
                    Do(() => { Select(_arm); Quiet(3.5f); Log.LogInfo($"[M26] IsSpawnable(1, {IgContent.TankCommander}) {Battle.HeroSystem.IsSpawnable((BattleSlotId)Slot, IgContent.TankCommander)}"); }),
                    Retry(1.5f, ArmPanel, every: 1f, tries: 8),
                    After(2f, () =>
                    {
                        ProductionProbe.LogAndQueueAt(Log, Slot, _arm, IgContent.RogalDorn);
                        if (IgContent.TankCommanderReady) ProductionProbe.LogAndQueueAt(Log, Slot, _arm, IgContent.TankCommander);
                        if (Full && IgContent.AblativeReady) StartResearch(_arm, IgContent.ResAblative);
                    })),
                On("R16 Tank Commander", When(() => IgContent.TankCommanderReady, () => (_tc = FirstUnit(IgContent.TankCommander)) >= 0),
                    Happened(() => IgContent.TankCommanderReady, "the Tank Commander", () => _tc >= 0, "the Tank Commander spawned"),
                    After(2f, TankSpawned),
                    Do(() => { Select(_tc); Quiet(3.5f); }),
                    Retry(1.5f, () => SectionCheck(_tc, "Tank Commander", new List<string> { "abi_imp_rogaldorntank_cannon_attack", IgContent.AbiTankOrder }), every: 1f, tries: 5),
                    // fix1 diagnostics: run 1's padlocks on Q, W, F and D at his first selection (screenshot 207), at most 15 reads
                    Retry(0f, () => LockProbe(_tc, "Tank Commander (first selection)", 15), every: 1f, tries: 20),
                    After(0.5f, () => { Select(_arm); Quiet(3.5f); }),
                    Retry(1.5f, TankHidden, every: 1f, tries: 5),
                    // a second one, with the resources for it: refused by his option's conditions since build 7153, nothing paid
                    After(0.5f, () => { Snapshot(); Quiet(3f); ProductionProbe.LogAndQueueAt(Log, Slot, _arm, IgContent.TankCommander); }),
                    After(2f, () =>
                    {
                        int queued = Battle.ProductionSystem.GetUnitInProductionCountForBattleSlotWithIdentifier((BattleSlotId)Slot, IgContent.TankCommander);
                        Expect(queued == 0 && Base.BaseReq >= IgContent.TankCommanderPrice.Req && Base.BasePow >= IgContent.TankCommanderPrice.Pow,
                            $"a second Tank Commander refused: {queued} in production (expected 0), {Base.BaseReq:F0} requisition and {Base.BasePow:F0} power at the request");
                        ExpectPaid("refused second Tank Commander", 0f, 0f);
                    })),
                On("R17 Armoured Fist", When(() => IgContent.TankCommanderReady, () => _tc >= 0 && (_dorn = FirstUnit(IgContent.RogalDorn)) >= 0),
                    Happened(() => IgContent.TankCommanderReady, "the Tank Commander", () => _tc >= 0 && _dorn >= 0, "the Tank Commander and a Rogal Dorn"),
                    Do(FistGather),
                    Retry(2f, FistGathered, every: 1f, tries: (int)FistWait + 10),   // FistGathered ends itself after FistWait s
                    Do(FistBaselines),
                    Retry(0f, ProbesSettled, every: 0.5f, tries: 14),
                    Do(() => { Select(_tc); Quiet(2.5f); }),
                    Retry(1.5f, () => LockProbe(_tc, "Tank Commander (before Armoured Fist)", 1), every: 1f, tries: 3),   // fix1: one read
                    Do(FistUse),
                    After(2f, FistRead),
                    After(20f, FistOver),
                    // the one probe that outlives its last read (FistRead): R19/R20 can see a heal by the swap only on a damaged Dorn, and its
                    // fire is what damages him (run 1: 0.635 of his health left). Nothing is under construction any more
                    KillStep(() => _fistProbe, "the gunwagon control")),
                On("R18 Ablative Plating", When(() => Full && IgContent.AblativeReady, () => Researched(IgContent.ResAblative)),
                    Happened(() => Full && IgContent.AblativeReady, "Ablative Plating", () => Researched(IgContent.ResAblative), "Ablative Plating researched"),
                    After(1f, AblativeCheck),
                    Retry(0f, ProbesSettled, every: 0.5f, tries: 14),
                    Do(AblativeOrk),
                    KillStep(() => _ablativeProbe, "the Ablative Plating control")),
                On("R19 Castigator Pattern", When(() => Full && IgContent.CastigatorReady, () => (_dorn = FirstUnit(IgContent.RogalDorn)) >= 0),
                    Happened(() => Full && IgContent.CastigatorReady, "the Castigator", () => _dorn >= 0, "a Rogal Dorn"),
                    Do(CastigatorStart),
                    // fix1: the swap is read across the member change, after the fight around the tanks is over (run 1 read 22 s of
                    // combat and repair: the R17 gunwagon control and a raider were still shooting the Dorn until t=453)
                    Retry(0f, SwapQuiet, every: 1f, tries: (int)SwapQuietWait + 5),
                    Do(SwapReset),
                    Retry(0f, () => Buy(_dorn, IgContent.UpgCastigator, IgContent.UpgOppressor), every: 1f, tries: 10),
                    After(1.5f, () => ExpectPaid("Castigator Pattern", 100f, 20f)),
                    Retry(0f, () => SwapWatch(OppressorVehicle, IgContent.CastigatorVehicle, 20f), every: 0f, tries: 1000),   // ends itself at SwapWait
                    After(1.5f, CastigatorCheck),
                    Do(() => Select(_dorn)),   // run 1's shot showed the Tank Commander's panel: the Dorn was never selected
                    After(1.5f, () => ShotAt(Pos(_dorn), float.NaN, "Castigator wargear")),
                    After(0.5f, () => ProductionProbe.LogAndQueueAt(Log, Slot, _arm, IgContent.RogalDorn)),
                    After(GateDelay + 0.5f, () =>
                    {
                        var g = OptionGate(_arm, IgContent.RogalDorn);
                        Expect(g.Count == 2 && !g.Parts[1], $"the Rogal Dorn limit with one alive and one queued (the Castigator is the same unit id): {g.Text}");
                    })),
                Row(0f, "R20 back to the Oppressor",
                    Do(() => Needs(Full && IgContent.CastigatorReady && _dorn >= 0, "the Castigator row")),
                    Retry(0f, SwapQuiet, every: 1f, tries: (int)SwapQuietWait + 5),
                    Do(SwapReset),
                    Retry(0f, () => Buy(_dorn, IgContent.UpgOppressor, IgContent.UpgCastigator), every: 1f, tries: 10),
                    After(1.5f, () => ExpectPaid("Oppressor Pattern", 60f, 0f)),
                    Retry(0f, () => SwapWatch(IgContent.CastigatorVehicle, OppressorVehicle, 15f), every: 0f, tries: 1000),
                    After(1.5f, () =>
                    {
                        var members = Members(_dorn);
                        Expect(UnitOf(_dorn) != null && members.Count == 1 && members[0] == OppressorVehicle,
                            $"Rogal Dorn #{_dorn} back on [{string.Join(", ", members)}] (expected {OppressorVehicle}), the same entity");
                        SwapHealthCheck(OppressorVehicle);
                        LogWindowRatio();
                    })),
                // the infantry chain ends with R23; chains that never started by now cannot matter any more
                On("R26 isolation", () => (!Full || r23.Done) && _side.TrueForAll(s => s.Done || !s.Started) || _t >= GiveUpAt, Do(Isolation)),
                Row(0f, "R25 the Tank Commander downed (H2)",
                    Do(() => { if (Needs(IgContent.TankCommanderReady && IgContent.TankCommanderIsHero && (_tc = FirstUnit(IgContent.TankCommander)) >= 0, "the H2 Tank Commander on the field")) DownedStart(); }),
                    Retry(1f, DownedReady, every: 1f, tries: 75),   // about 125 m from the rally point
                    Retry(0f, DownedKill, every: 2f, tries: 4),
                    Retry(0f, DownedSeen, every: 1f, tries: 10),
                    Retry(0f, DownedLive, every: 1f, tries: 11),
                    Retry(0f, DownedRevive, every: 1f, tries: (int)(ReviveWalk + ReviveStand) + 15)),   // ends itself
                On("R27 end", () => true, Do(End)),
            };
        }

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
                    Log.LogInfo($"[M26] t={t:F0}s simulation rate: {d} ticks in {t - _lastBeatAt:F1} s (160 per 10 s nominal)");
                }
            }
            _lastTick = tick;
            _lastBeatAt = t;
            _nextBeat = t + 10f;
            return false;
        }

        // ---- R0 setup ---------------------------------------------------------------------------------------------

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
            var hqs = new IlList();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)Slot, hqs);
            _hq = hqs.Count > 0 ? hqs[0] : -1;
            _tarantula = FirstStructure(IgContent.Tarantula);
            FindBuildings();
            // (a) the parts
            Log.LogInfo($"[M26] switches: TankCommanderHero {IgContent.TankCommanderHero}, M26ResearchSeconds {IgContent.M26ResearchSeconds}; plan {(Full ? "full" : "H3 (tank rows only)")}");
            Log.LogInfo($"[M26] parts: research {IgContent.Research26Count}/8 (chassis {IgContent.ChassisReady}, ablative {IgContent.AblativeReady}, supply {IgContent.SupplyReady}, " +
                        $"observers {IgContent.ObserversReady}, entrench {IgContent.EntrenchReady} (battery {IgContent.EntrenchBattery}), standard {IgContent.StandardReady}); " +
                        $"Sharpshooters {IgContent.SharpshootersReady}; Tank Commander {IgContent.TankCommanderReady} (hero {IgContent.TankCommanderIsHero}); " +
                        $"Castigator {IgContent.CastigatorReady}; orders {IgContent.OrdersReady}; Krak {IgContent.KrakReady}; Auspex {IgContent.AuspexReady} (reveal {IgContent.AuspexReveal})");
            var parts = new List<(bool, string)> { (IgContent.TankCommanderReady, "the Tank Commander"), (IgContent.TiersReady, "the M2.2 tiers") };
            if (Full)
                parts.AddRange(new[]
                {
                    (IgContent.Research26Count == 8, "all eight M2.6 research items"), (IgContent.SharpshootersReady, "the Cadian Sharpshooters"),
                    (IgContent.CastigatorReady, "the Rogal Dorn Castigator"), (IgContent.OrdersReady, "the regimental orders"), (IgContent.KrakReady, "Krak Grenades"),
                    (IgContent.AuspexReady, "the Auspex Servo-skull"), (IgContent.TankCommanderIsHero, "the Tank Commander as a hero (H2)"),
                });
            foreach (var (ready, what) in parts) Expect(ready, $"{what} loaded");
            Part("(b)", SetupIds);
            Part("(c)", SetupTexts);
            Part("(d)", () =>
            {
                foreach (var id in IgContent.Research)
                {
                    if (!IgContent.Research26Seconds.ContainsKey(id)) continue;
                    ResearchSimulationData s = null;
                    bool has = AbstractSimulationData<ResearchSimulationData>.TryGetEntry(id, out s) && s != null;
                    int want = IgContent.M26ResearchSeconds > 0 ? IgContent.M26ResearchSeconds : IgContent.Research26Seconds[id];
                    Expect(has && s._duration == want && (s.Cost?.Length ?? 0) == 0, $"{id}: {s?._duration} s, {s?.Cost?.Length ?? 0} costs (expected {want} s, free)");
                }
            });
            Part("(e)", SetupSlots);
            Part("(f)", () => _vanilla = VanillaReads(check: true));
            Part("(g)", () =>
            {
                // the generic stats reader against the non-generic ones (K10): every hard check uses the non-generic readers.
                // Read on the damage model's own entity, not a member: Armor and IncomingDamageMultiplier sit there
                // (CacheStats 03282B80 copies Armor.Value into DamageModel.Armor; ApplyIncomingDamageMultiplier 03289A20 reads
                // DamageModel._statsHandle [V]); run 1 read member #1112 and found neither (m26 fix 1)
                int e = StatsEntity(_cad);
                string inc = GenericIncoming(e), arm = GenericArmor(e);
                float incN = Incoming(_cad);
                Stats(_cad, out float armN, out float _);
                ExpectI(inc != null && Near2(float.Parse(inc, System.Globalization.CultureInfo.InvariantCulture), incN),
                    $"StatsSystem.TryGet<IncomingDamageMultiplier> on #{e}: {inc ?? "unreadable"} vs ApplyIncomingDamageMultiplier {incN:F3}");
                ExpectI(arm != null && Near2(float.Parse(arm, System.Globalization.CultureInfo.InvariantCulture), armN),
                    $"StatsSystem.TryGet<Armor> on #{e}: {arm ?? "unreadable"} vs GetArmor {armN:F2}");
            });
            Part("(h)", () =>
            {
                HeroId h = HeroId.Invalid;
                bool tc = Battle.HeroSystem.TryGetHeroId((BattleSlotId)Slot, IgContent.TankCommander, out h);
                bool cmd = Battle.HeroSystem.TryGetHeroId((BattleSlotId)Slot, IgContent.Commander, out h);
                bool hero = IgContent.TankCommanderReady && IgContent.TankCommanderIsHero;
                Expect(tc == hero && cmd, $"slot 1 heroes: Tank Commander registered {tc} (expected {hero}), Commander {cmd}");
            });
        }

        /// <summary>(b) every M2.6 id of a loaded part is in its registry; the Ork probes exist (a missing one skips its rows).</summary>
        private static void SetupIds()
        {
            var missing = new List<string>();
            void Unit(string id, bool ready) { UnitSimulationData u = null; if (ready && !(AbstractSimulationData<UnitSimulationData>.TryGetEntry(id, out u) && u != null)) missing.Add(id); }
            void Upg(string id, bool ready) { UpgradeSimulationData u = null; if (ready && !(AbstractSimulationData<UpgradeSimulationData>.TryGetEntry(id, out u) && u != null)) missing.Add(id); }
            void Abi(string id, bool ready) { AbstractAbilitySimulationData a = null; if (ready && !(AbstractSimulationData<AbstractAbilitySimulationData>.TryGetEntry(id, out a) && a != null)) missing.Add(id); }
            void Buff(string id, bool ready) { Assets.Code.Data.Buff.MultipleComponentBasedBuffData b = null; if (ready && !(KData.AbstractScriptableData<Assets.Code.Data.Buff.MultipleComponentBasedBuffData>.TryGetData(id, out b) && b != null)) missing.Add(id); }
            Unit(IgContent.Sharpshooters, IgContent.SharpshootersReady);
            Upg(IgContent.UpgAimedShot, IgContent.SharpshootersReady); Abi(IgContent.AbiAimedShot, IgContent.SharpshootersReady);
            Unit(IgContent.TankCommander, IgContent.TankCommanderReady); Upg(IgContent.UpgTankOrder, IgContent.TankCommanderReady);
            Abi(IgContent.AbiTankOrder, IgContent.TankCommanderReady); Buff(IgContent.BuffTankOrder, IgContent.TankCommanderReady);
            Upg(IgContent.UpgOppressor, IgContent.CastigatorReady); Upg(IgContent.UpgCastigator, IgContent.CastigatorReady);
            foreach (var k in IgContent.OrderKeys) { Upg(IgContent.OrderUpgrade(k), IgContent.OrdersReady); Abi(IgContent.OrderAbility(k), IgContent.OrdersReady); Buff(IgContent.OrderBuff(k), IgContent.OrdersReady); }
            Upg(IgContent.UpgKrak, IgContent.KrakReady); Abi(IgContent.AbiKrak, IgContent.KrakReady);
            Unit(IgContent.Beacon, IgContent.AuspexReady); Upg(IgContent.UpgAuspex, IgContent.AuspexReady); Abi(IgContent.AbiAuspex, IgContent.AuspexReady);
            Buff(IgContent.BuffAuspexReveal, IgContent.AuspexReveal);
            foreach (var id in IgContent.Research)
            {
                if (!IgContent.Research26Seconds.ContainsKey(id)) continue;
                ResearchSimulationData r = null;
                if (!(AbstractSimulationData<ResearchSimulationData>.TryGetEntry(id, out r) && r != null)) missing.Add(id);
            }
            Expect(missing.Count == 0, $"every M2.6 id of a loaded part is registered{(missing.Count > 0 ? "; missing: " + string.Join(", ", missing) : "")}");
            foreach (var p in new[] { OrkProbe, DeffDread, DeffDreadMelee, Gunwagon })
            {
                UnitSimulationData u = null;
                bool has = AbstractSimulationData<UnitSimulationData>.TryGetEntry(p, out u) && u != null;
                if (has) _probeKeys.Add(p);
                Expect(has, p + " is registered (an Ork probe)");
            }
        }

        /// <summary>(c) the texts are in and every M2.6 key reads the mod's text.</summary>
        private static void SetupTexts()
        {
            var missing = IgText.MissingKeys();
            Expect(missing != null && missing.Count == 0, missing == null ? "Guard texts: no text table"
                : $"Guard texts readable ({missing.Count} missing{(missing.Count > 0 ? ": " + string.Join(", ", missing) : "")})");
            var bad = new List<string>();
            var keys = IgContent.M26TextKeys();   // built from the ids: a key missing from the mod's table reads as itself here
            foreach (var k in keys) if (IgText.Text(k) == null || IgText.Localize(k) != IgText.Text(k)) bad.Add($"{k} reads '{IgText.Localize(k)}'");
            Expect(bad.Count == 0, $"all {keys.Count} M2.6 text keys localize to the mod's text{(bad.Count > 0 ? ": " + string.Join("; ", bad) : "")}");
        }

        /// <summary>(e) slot 1 sees the M2.6 research Visible; slot 2 has none of it, no M2.6 upgrade and no M2.6 unit option.</summary>
        private static void SetupSlots()
        {
            foreach (var id in IgContent.Research)
            {
                if (!IgContent.Research26Seconds.ContainsKey(id)) continue;
                var m = ResearchModel(Slot, id);
                Expect(m != null && m.Status == ResearchOptionModel.ResearchOptionStatus.Visible, $"research {id} Visible for the Guard: {m?.Status}");
            }
            SlotTwoClean("at the start");
        }

        private static readonly string[] M26Upgrades =
        {
            IgContent.UpgAimedShot, IgContent.UpgTankOrder, IgContent.UpgOppressor, IgContent.UpgCastigator, IgContent.UpgKrak, IgContent.UpgAuspex,
            IgContent.OrderUpgrade("frfsrf"), IgContent.OrderUpgrade("takecover"), IgContent.OrderUpgrade("forward"),
        };
        private static readonly string[] M26Units = { IgContent.Sharpshooters, IgContent.TankCommander, IgContent.Beacon };

        private static void SlotTwoClean(string when)
        {
            var visible = new List<string>();
            foreach (var id in IgContent.Research26Seconds.Keys)
            {
                var m = ResearchModel(Enemy, id);
                if (m != null && m.Status != ResearchOptionModel.ResearchOptionStatus.Hidden) visible.Add($"{id} {m.Status}");
            }
            var upgrades = new List<string>();
            foreach (var id in M26Upgrades)
            {
                UpgradeOptionId o = UpgradeOptionId.Invalid;
                if (Battle.UpgradeSystem.TryGetUpgradeOptionId((BattleSlotId)Enemy, id, out o)) upgrades.Add(id);
            }
            var ork = new List<string>();
            var hqs = new IlList();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)Enemy, hqs);
            var ps = Battle.ProductionSystem;
            ProductionProviderId provider = ProductionProviderId.Invalid;
            if (hqs.Count > 0 && ps.IsProductionProvider(hqs[0], out provider))
            {
                var options = new Il2CppSystem.Collections.Generic.List<ProductionOptionId>();
                ps.GetAvailableProductionOptionsFill(provider, options);
                for (int i = 0; i < options.Count; i++)
                {
                    string id = ps.GetProductionOption(options[i])?.Identifier;
                    if (Array.IndexOf(M26Units, id) >= 0) ork.Add(id);
                }
            }
            Expect(visible.Count == 0 && upgrades.Count == 0 && ork.Count == 0,
                $"slot 2 {when}: no M2.6 research [{string.Join(", ", visible)}], no M2.6 upgrade [{string.Join(", ", upgrades)}], no M2.6 unit option [{string.Join(", ", ork)}]");
        }

        private static ResearchOptionModel ResearchModel(int slot, string id)
        {
            try
            {
                var rs = Battle.ResearchSystem;
                var o = rs.GetResearchOptionId((BattleSlotId)slot, id);
                return o == ResearchOptionId.Invalid ? null : rs.GetResearchOption((BattleSlotId)slot, o);
            }
            catch { return null; }
        }

        /// <summary>(f) and R26: the vanilla data the M2.6 clones copy from (final recipe §15.7); returns a print (checked when asked).</summary>
        private static string VanillaReads(bool check)
        {
            var sb = new StringBuilder();
            void Read(string what, string got, string want)
            {
                sb.Append(what).Append('=').Append(got).Append(';');
                if (check && want != null) Expect(got == want, $"vanilla {what}: {got} (expected {want})");
            }
            foreach (var (id, want) in new[]
                     {
                         ("res_spm_walker_toughness_1", "180/1/0"), ("res_spm_tank_invulsave_1", "180/1/0"), ("res_spm_power_income_1", "210/1/0"),
                         ("res_spm_conquerspeed_1", "60/1/0"), ("res_spm_veterancy_common_1", "150/1/1"),
                     })
            {
                ResearchSimulationData r = null;
                Read(id, AbstractSimulationData<ResearchSimulationData>.TryGetEntry(id, out r) && r != null
                    ? $"{r._duration}/{r.ResearchEffects?.Length}/{r.Conditions?.Length ?? 0}" : "-", want);
            }
            var fusil = WeaponSim("wpn_spm_eliminator_lasfusil");
            Read("wpn_spm_eliminator_lasfusil", fusil == null ? "-" : $"{fusil._damage:F0}/{fusil._armorPenetration}/{fusil._maxRange:F0}", "105/6/90");
            Read("wpn_spm_eliminator_lasfusil extensions", KData.AbstractScriptableData<KData.WeaponSharedData>.TryGetData("wpn_spm_eliminator_lasfusil", out var wf) && wf != null
                ? ((int)wf.Extensions).ToString() : "-", "1450154");
            var gat = WeaponSim("wpn_imp_rogaldorntank_castigatorgatling");
            float fv = -1f;
            int iv = -1;
            bool fo = gat?._skirmishOverrides != null && gat._skirmishOverrides.TryGetFloatOverride("OVERRIDE_KEY_Damage", out fv);
            bool io = gat?._skirmishOverrides != null && gat._skirmishOverrides.TryGetIntOverride("OVERRIDE_KEY_ArmorPenetration", out iv);
            Read("wpn_imp_rogaldorntank_castigatorgatling", gat == null ? "-" : $"{gat._damage:F0}/{fo} {fv:F0}/{io} {iv}", "3500/True 3500/True 5");
            foreach (var (id, want) in new[]
                     {
                         ("abi_spm_phoboscptuniq_snipershot", "15"), ("abi_spm_general_grenade_throw", "20"), ("abi_adm_tchnoarchuniq_infoslaveskull", "70"),
                         ("abi_imp_commander_battlecry_multistep", "40"),
                     })
            {
                AbstractAbilitySimulationData a = null;
                Read(id + " cooldown", AbstractSimulationData<AbstractAbilitySimulationData>.TryGetEntry(id, out a) && a != null ? a._cooldown.ToString("F0") : "-", want);
            }
            AbstractAbilitySimulationData bc = null;
            var b = AbstractSimulationData<AbstractAbilitySimulationData>.TryGetEntry("abi_spm_termcptuniq_battlecry", out bc) ? bc?.TryCast<BuffAbilitySimulationData>() : null;
            Read("abi_spm_termcptuniq_battlecry", b == null ? "-" : $"{b._radius:F0}/{b._duration:F0}/{b._cooldown:F0}", "30/10/30");
            UnitSimulationData dorn = null;
            Read("unit_imp_rogaldorntank_oppressor_default", AbstractSimulationData<UnitSimulationData>.TryGetEntry("unit_imp_rogaldorntank_oppressor_default", out dorn) && dorn != null
                ? $"slots {SimSlotCount("unit_imp_rogaldorntank_oppressor_default")}, hero {dorn.IsHeroUnit}" : "-", "slots 1, hero False");
            VehicleSimulationData v = null;
            Read("imp_rogaldorntank_oppressor", AbstractSimulationData<VehicleSimulationData>.TryGetEntry("imp_rogaldorntank_oppressor", out v) && v != null
                ? $"hero {v.IsHero}, {v._maxHealth}" : "-", "hero False, 4000");
            UnitSimulationData skull = null;
            Read("unit_adm_infoslaveskull_ability faction", AbstractSimulationData<UnitSimulationData>.TryGetEntry("unit_adm_infoslaveskull_ability", out skull) && skull != null
                ? ((int)skull.Faction).ToString() : "-", "4");
            Read("unit_imp_commander_default slots", SimSlotCount("unit_imp_commander_default").ToString(), "2");
            Read("unit_imp_veteran_default slots", SimSlotCount("unit_imp_veteran_default").ToString(), "3");
            UpgradeSimulationData ph = null;
            string phv = null;
            if (AbstractSimulationData<UpgradeSimulationData>.TryGetEntry("upg_adm_tchnoarchuniq_weapon_phosphorblaster", out ph) && ph?.UpgradeEffects != null && ph.UpgradeEffects.Length > 0)
                phv = ph.UpgradeEffects[0]?.TryCast<KingArt.BattleLib.Data.Actions.ReplaceVehicleEnableDisableSubMeshesActionConfigSimulationData>()?.VehicleIdentifier;
            Read("upg_adm_tchnoarchuniq_weapon_phosphorblaster", ph == null ? "-" : $"{(int)ph.Faction}/{phv}", "4/adm_tchnoarchuniq_phosphorblaster");
            StructureSimulationData bo = null;
            Read("bdg_imp_ordnance_bombast_s1 finished tags", AbstractSimulationData<StructureSimulationData>.TryGetEntry("bdg_imp_ordnance_bombast_s1", out bo) && bo?.StructureSimPhases != null
                ? bo.StructureSimPhases[bo.StructureSimPhases.Count - 1]?.GameplayTags?.Length.ToString() : "-", "0");
            Read("Guard lobby heroes", string.Join(",", IgContent.LobbyHeroes), null);
            return sb.ToString();
        }

        private static int SimSlotCount(string unit)
        {
            KData.UnitData u = null;
            if (!KData.AbstractScriptableData<KData.UnitData>.TryGetData(unit, out u) || u == null) return -1;
            var l = u.UnitySystemData?._list;
            for (int i = 0; l != null && i < l.Count; i++)
            {
                var h = l[i]?.TryCast<KData.UpgradeSlotsData>();
                if (h != null) return h.SimulationData?.UpgradeSlots?.Length ?? -1;
            }
            return 0;
        }

        private static WeaponSharedSimulationData WeaponSim(string id)
        {
            WeaponSharedSimulationData w = null;
            return AbstractSimulationData<WeaponSharedSimulationData>.TryGetEntry(id, out w) ? w : null;
        }

        // ---- R1 ------------------------------------------------------------------------------------------------

        private static readonly List<int> _engBefore = new List<int>();

        private static void SpawnEnginseers()
        {
            Log.LogInfo("[M26] adding 8000 requisition, 1500 power and 80 command points");
            Cheats.AddResource(ResourceType.Requisition, 8000f);
            Cheats.AddResource(ResourceType.Power, 1500f);
            Cheats.AddResource(ResourceType.CommandPoints, 80f);
            _engBefore.Clear();
            _engBefore.AddRange(Units(IgContent.Enginseer));
            var at = Pos(_a);
            if (!at.HasValue) { Expect(false, "Enginseer A has a position"); _stopRow = true; return; }
            Spawn(IgContent.Enginseer, Slot, new Vector2D(at.Value.X + 4f, at.Value.Y));
            Spawn(IgContent.Enginseer, Slot, new Vector2D(at.Value.X - 4f, at.Value.Y));
        }

        /// <summary>The Commander's price at the HQ (m26 run 1: "unit_imp_commander_skm(Visible, 560s, Requisition 380 Power 30)").</summary>
        private const float CommanderReq = 380f, CommanderPow = 30f;

        /// <summary>R1, a step after the resources: the Commander (the lobby hero) for R21b, at the HQ (the M24 hero pattern).</summary>
        private static void QueueCommander()
        {
            if (!Full) return;
            Snapshot();
            Quiet(2f);
            ProductionProbe.LogAndQueue(Log, Slot, IgContent.Commander);
        }

        private static bool FindEnginseers()
        {
            var all = Units(IgContent.Enginseer);
            if (all.Count < 3) return false;
            var added = all.FindAll(u => !_engBefore.Contains(u));
            added.Sort();
            Expect(all.Count == 3 && added.Count == 2, $"three Enginseers: [{string.Join(", ", all)}] (A #{_a})");
            if (added.Count >= 2) { _b = added[0]; _c = added[1]; }
            Log.LogInfo($"[M26] Enginseers: A #{_a}, B #{_b}, C #{_c}");
            return true;
        }

        // ---- the incoming-damage, fire-rate, speed, conquer and veterancy readers (calls only) -------------------------

        private static DamageModelId Model(int entity)
        {
            var combat = Battle.CombatSystem;
            DamageModelId m = DamageModelId.Invalid;
            if (entity < 0) return m;
            if (combat.TryGetDamageModelId(entity, out m)) return m;
            var u = UnitOf(entity);
            if (u != null && u.MemberCount > 0 && combat.TryGetDamageModelId(u.GetMemberEntityId(0), out m)) return m;
            return DamageModelId.Invalid;
        }

        /// <summary>DamageModel.ApplyIncomingDamageMultiplier on 1.0 (squad, else first member); -1 if unreadable.</summary>
        private static float Incoming(int entity)
        {
            try
            {
                var m = Model(entity);
                if (m == DamageModelId.Invalid) return -1f;
                float x = 1f;
                Battle.CombatSystem.GetDamageModel(m).ApplyIncomingDamageMultiplier(ref x);
                return x;
            }
            catch (Exception e) { Log.LogWarning($"[M26] incoming-damage reader on #{entity}: {First(e)}"); return -1f; }
        }

        private static float Invuln(int entity)
        {
            var m = Model(entity);
            return m == DamageModelId.Invalid ? -1f : Battle.CombatSystem.GetInvulnerabilitySave(m);
        }

        /// <summary>The firing rate of every ranged weapon of the unit (WeaponModel.WeaponType has the Ranged bit), by weapon model.</summary>
        private static Dictionary<int, (string Id, float Rate)> FireRates(int unit)
        {
            var r = new Dictionary<int, (string, float)>();
            if (unit < 0) return r;
            var l = new Il2CppSystem.Collections.Generic.List<WeaponModel>();
            Battle.CombatSystem.CollectAllWeaponsBelongingToUnit(unit, l, Battle.UnitSystem);
            for (int i = 0; i < l.Count; i++)
            {
                var w = l[i];
                if (w == null || ((int)w.WeaponType & (int)CombatInteractionType.Ranged) == 0) continue;
                r[(int)w.ModelId] = (w.Identifier, Battle.CombatSystem.GetWeaponFiringRate(w.ModelId));
            }
            return r;
        }

        private static float Speed(int unit)
        {
            try { return UnitOf(unit)?.GetCurrentSpeed() ?? -1f; }
            catch (Exception e) { Log.LogWarning($"[M26] speed reader on #{unit}: {First(e)}"); return -1f; }
        }

        private static float MotionSpeed(int unit)
        {
            try
            {
                KingArt.BattleLib.Navigation.SteeringId sid = KingArt.BattleLib.Navigation.SteeringId.Invalid;
                int e = unit;
                if (!Battle.NavigationSystem.HasSteeringId(e, out sid)) { e = FirstMember(unit); if (!Battle.NavigationSystem.HasSteeringId(e, out sid)) return -1f; }
                return Battle.NavigationSystem.GetMotionSpeed(sid);
            }
            catch (Exception e) { Log.LogWarning($"[M26] motion-speed reader on #{unit}: {First(e)}"); return -1f; }
        }

        /// <summary>The conqueror's ConquerSpeed (squad, else first member) through the pool (struct-keyed generic [I]); when that throws,
        /// the generic StatsSystem.TryGet&lt;ConquerSpeed&gt; (how starts with "generic").</summary>
        private static float Conquer(int entity, out string how)
        {
            how = "pool";
            if (entity < 0) { how = "no unit"; return -1f; }
            try
            {
                var cs = Battle.ConquerSystem;
                KingArt.BattleLib.Conquer.ConquerorId cid = KingArt.BattleLib.Conquer.ConquerorId.Invalid;
                if (!cs.TryGetConquerorId(entity, out cid) && !cs.TryGetConquerorId(FirstMember(entity), out cid)) { how = "no conqueror"; return -1f; }
                return cs._conquerors[cid].ConquerSpeed;
            }
            catch (Exception e)
            {
                Log.LogWarning($"[M26] conquer-speed pool reader unavailable: {First(e)}");
                try
                {
                    how = "generic StatsSystem.TryGet<ConquerSpeed>";
                    if (Battle.Stats.TryGet<KingArt.BattleLib.Public.Entities.Entities.Components.ConquerSpeed>(entity, out var c)
                        || Battle.Stats.TryGet(FirstMember(entity), out c)) return c.Value;
                }
                catch (Exception e2) { how = "generic reader unavailable: " + First(e2); }
                return -1f;
            }
        }

        private static string GenericIncoming(int entity)
        {
            try
            {
                return Battle.Stats.TryGet<KingArt.BattleLib.Public.Entities.Entities.Components.IncomingDamageMultiplier>(entity, out var c)
                    ? c.Value.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) : null;
            }
            catch (Exception e) { Log.LogWarning("[M26] generic stats reader (IncomingDamageMultiplier): " + First(e)); return null; }
        }

        /// <summary>The entity of the unit's damage model (CombatSystem.GetEntityId = DamageModel._entityId +0x4C [V 032444D0]): the
        /// one that carries Armor and IncomingDamageMultiplier. -1 without a damage model.</summary>
        private static int StatsEntity(int unit)
        {
            // GetEntityId throws on a freed model (null entry / index check, 032444D0): -1 then, as for no model; its callers are
            // diagnostics and an ExpectI (fix1 verification)
            try
            {
                var m = Model(unit);
                return m == DamageModelId.Invalid ? -1 : Battle.CombatSystem.GetEntityId(m);
            }
            catch (Exception) { return -1; }
        }

        /// <summary>Diagnostics only (m26 fix 1): the Armor component of the unit's stats entity, its base, modifiers and value.</summary>
        private static string ArmorParts(int unit)
        {
            int e = StatsEntity(unit);
            if (e < 0) return $"#{unit}: no damage model";
            try
            {
                return Battle.Stats.TryGet<KingArt.BattleLib.Entities.Entities.Components.Armor>(e, out var c)
                    ? $"#{unit} (stats #{e}): base {c.BaseValue:F2}, abs {c.AbsoluteModifier:F2}, rel {c.RelativeModifier:F2}, mult {c.MultiplicativeModifier:F2}, " +
                      $"volatile {c.VolatileAbsoluteModifier:F2}/{c.VolatileRelativeModifier:F2}/{c.VolatileMultiplicativeModifier:F2}, value {c.Value:F2}, dirty {c.IsDirty}"
                    : $"#{unit} (stats #{e}): no Armor component";
            }
            catch (Exception x) { return $"#{unit} (stats #{e}): reader failed: {First(x)}"; }
        }

        /// <summary>Diagnostics only: BuffSystem.PopulateAffectingBuffs on the entity (M23's BuffsOn: only Count is read, the struct
        /// items are never touched). Area buffs show in it (1 -> 2 under Armoured Fist), a buff on one unit does not (M24Probes, at
        /// IronWillDamage); -1 if unreadable.</summary>
        private static int BuffsOn(int entity)
        {
            if (entity < 0) return -1;
            try
            {
                var l = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Buffs.BuffAffectedInfo>();
                Battle.BuffSystem.PopulateAffectingBuffs(entity, l);
                return l.Count;
            }
            catch (Exception x) { Log.LogWarning($"[M26] affecting-buffs reader on #{entity}: {First(x)}"); return -1; }
        }

        private static string GenericArmor(int entity)
        {
            try
            {
                return Battle.Stats.TryGet<KingArt.BattleLib.Entities.Entities.Components.Armor>(entity, out var c)
                    ? c.Value.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) : null;
            }
            catch (Exception e) { Log.LogWarning("[M26] generic stats reader (Armor): " + First(e)); return null; }
        }

        private static int Level(int unit)
        {
            if (unit < 0) return -1;
            KingArt.BattleLib.Public.Veterancy.VeterancyId vid = KingArt.BattleLib.Public.Veterancy.VeterancyId.Invalid;
            int lvl = -1, max = -1;
            if (!Battle.VeterancySystem.HasVeterancy(unit, out vid) && !Battle.VeterancySystem.HasVeterancy(FirstMember(unit), out vid)) return -2;
            return Battle.VeterancySystem.TryGetLevel(vid, out lvl, out max) ? lvl : -3;
        }

        private static string First(Exception e) => (e.Message ?? "").Split('\n')[0];
        private static bool Near2(float a, float b) => Math.Abs(a - b) <= 0.01f;

        // ---- R3, R5, R12, R14, R15: panels -----------------------------------------------------------------------

        private static List<string> BarracksIds()
        {
            var ids = new List<string> { IgContent.Cadians, IgContent.ShockTroops };
            if (IgContent.SwsReady) ids.Add(IgContent.SpecialWeapons);
            if (IgContent.KasrkinReady) ids.Add(IgContent.Kasrkin);
            if (IgContent.CommandSquadReady) ids.Add(IgContent.CommandSquad);
            if (IgContent.SharpshootersReady) ids.Add(IgContent.Sharpshooters);
            return ids;
        }

        private static bool BarracksPanel()
        {
            var cards = Cards(out int padding);
            if (cards.Count == 0) return false;
            var ids = BarracksIds();
            ExpectCards("Infantry Command panel", cards, ids, padding, (5 - ids.Count % 5) % 5);
            int i = cards.FindIndex(c => c.Id == IgContent.Sharpshooters);
            if (i >= 0) ExpectI(cards[i].Locked, $"the Sharpshooters card is locked before Tactica Control (locked or unavailable {cards[i].Locked})");
            var want = new List<string> { IgContent.ResFlak, IgContent.ResDrill };
            if (IgContent.ObserversReady) want.Add(IgContent.ResObservers);
            if (IgContent.StandardReady) want.Add(IgContent.ResStandard);
            ResearchCards("Infantry Command", want);
            if (IgContent.StandardReady)
            {
                bool can = Battle.ResearchSystem.CanBeResearched((BattleSlotId)Slot, IgContent.ResStandard);
                Expect(!can, $"{IgContent.ResStandard} refused before Tactica Control (the simulation's gate): can be researched {can}");
            }
            ShotAt(Pos(_barracks), float.NaN, "Infantry Command panel");
            return true;
        }

        /// <summary>The selected building's research cards: ids in order, hotkeys Structure_Research_0..n, titles = IgText, icons.</summary>
        private static void ResearchCards(string panel, List<string> want)
        {
            var items = Hud()?.ResearchModule?.ResearchItems;
            var cards = new List<ResearchItemViewModel>();
            var sb = new StringBuilder($"[M26] {panel} research cards:");
            for (int i = 0; items != null && i < items.Count; i++)
            {
                var c = items[i]?.TryCast<KingArt.UI.DataBindingItems.InGameHud.Research.ResearchItemViewModel>();
                if (c == null || string.IsNullOrEmpty(c.ResearchIdentifier)) continue;
                cards.Add(c);
                sb.Append($" [{c.ResearchIdentifier} '{c.Title}' {c._inputAction} image {c.ImageIcon} icon {c.Icon} locked {c.IsLocked} unavailable {c.IsUnavailable}]");
            }
            Log.LogInfo(sb.ToString());
            var ids = cards.ConvertAll(c => c.ResearchIdentifier);
            Expect(string.Join(",", ids) == string.Join(",", want), $"{panel} research cards [{string.Join(", ", ids)}] (expected {string.Join(", ", want)})");
            bool keys = true, titles = true, icons = true;
            for (int i = 0; i < cards.Count; i++)
            {
                var c = cards[i];
                keys &= c._inputAction == "Structure_Research_" + i;
                titles &= c.Title == IgText.Localize(c.ResearchIdentifier + "_name") && !c.Title.EndsWith("_name");
                KData.ResearchData r = null;
                string icon = KData.AbstractScriptableData<KData.ResearchData>.TryGetData(c.ResearchIdentifier, out r) ? r?.Icon : null;
                if (IgContent.Research26Seconds.ContainsKey(c.ResearchIdentifier) && !IgContent.M26Icons.Contains(icon ?? "")) icons = false;
                if (c.ImageIcon != icon && c.Icon != icon) icons = false;
            }
            Expect(keys, $"{panel} research hotkeys [{string.Join(", ", cards.ConvertAll(c => c._inputAction))}] (expected Structure_Research_0..{cards.Count - 1})");
            Expect(titles, $"{panel} research titles [{string.Join(" | ", cards.ConvertAll(c => c.Title))}] (the mod's names)");
            ExpectI(icons, $"{panel} research icons are the research's own, M2.6 ones in the allow-list");
        }

        private static bool TacticaPanel(int n, string when)
        {
            var items = Hud()?.ResearchModule?.ResearchItems;
            if (items == null || items.Count == 0) return false;
            var want = new List<string> { IgContent.ResArmoured };
            if (IgContent.SupplyReady) want.Add(IgContent.ResSupply1);
            if (IgContent.EntrenchReady) want.Add(IgContent.ResEntrench1);
            if (n == 5)
            {
                // a finished I item is Hidden: ResearchSystem.Plan -> HideDependencies (0369DEC9 -> 0369E010) sets the finished id
                // Hidden (SetResearchOptionStatus status 1) when an option's DependsOnResearch (+0x40) names it, and nothing sets it
                // back (the only other caller is the scripted SetResearchOptionStatusAction). So the panel shows, in host order
                // [ResArmoured, SL I, Ent I, SL II, Ent II], each I item until it is done and each II item after.
                want.Clear();
                want.Add(IgContent.ResArmoured);
                var hidden = new List<string>();
                bool hiddenOk = true;
                var pairs = new[] { (IgContent.SupplyReady, IgContent.ResSupply1, IgContent.ResSupply2), (IgContent.EntrenchReady, IgContent.ResEntrench1, IgContent.ResEntrench2) };
                foreach (var (on, one, _) in pairs)
                    if (on && !Researched(one)) want.Add(one);
                foreach (var (on, one, two) in pairs)
                {
                    if (!on || !Researched(one)) continue;
                    want.Add(two);
                    var status = ResearchModel(Slot, one)?.Status;
                    hidden.Add($"{one} {status}");
                    hiddenOk &= status == ResearchOptionModel.ResearchOptionStatus.Hidden;
                }
                if (hidden.Count > 0) Expect(hiddenOk, $"a finished I item is Hidden (HideDependencies): [{string.Join(", ", hidden)}]");
                var ids = new List<string>();
                var shown = new List<string>();
                for (int i = 0; i < items.Count; i++)
                {
                    var c = items[i]?.TryCast<KingArt.UI.DataBindingItems.InGameHud.Research.ResearchItemViewModel>();
                    if (c != null && !string.IsNullOrEmpty(c.ResearchIdentifier)) { ids.Add(c.ResearchIdentifier); shown.Add($"{c.ResearchIdentifier}/{c._inputAction}"); }
                }
                // K11 [I]: whether the HUD drops Hidden items and keeps the host order
                ExpectI(string.Join(",", ids) == string.Join(",", want),
                    $"Tactica Control research cards {when} [{string.Join(", ", shown)}] (expected [{string.Join(", ", want)}]: the finished I items hidden)");
                return true;
            }
            ResearchCards("Tactica Control " + when, want);
            if (IgContent.SupplyReady || IgContent.EntrenchReady)
            {
                bool s2 = Battle.ResearchSystem.CanBeResearched((BattleSlotId)Slot, IgContent.ResSupply2), e2 = Battle.ResearchSystem.CanBeResearched((BattleSlotId)Slot, IgContent.ResEntrench2);
                Expect(!s2 && !e2, $"the II items refused before I (DependsOnResearch): Supply Lines II {s2}, Entrenchment II {e2}");
            }
            ShotAt(Pos(_tactica), float.NaN, "Tactica Control at T2");
            return true;
        }

        private static void TacticaGates()
        {
            foreach (var (id, ready) in new[] { (IgContent.Sharpshooters, IgContent.SharpshootersReady), (IgContent.Kasrkin, IgContent.KasrkinReady), (IgContent.CommandSquad, IgContent.CommandSquadReady) })
            {
                if (!ready || !Full) continue;
                var g = OptionGate(_barracks, id);
                Expect(g.Has && g.All, $"{id} option open with Tactica Control: {g.Text}");
            }
            if (Full && IgContent.StandardReady)
            {
                bool can = Battle.ResearchSystem.CanBeResearched((BattleSlotId)Slot, IgContent.ResStandard);
                Expect(can, $"{IgContent.ResStandard} can be researched with Tactica Control: {can}");
            }
        }

        private static bool MechPanel()
        {
            var cards = Cards(out int padding);
            if (cards.Count == 0) return false;
            var ids = new List<string> { IgContent.Sentinel };
            ids.AddRange(new[] { IgContent.Chimera, IgContent.Hellhound }.Where(IgContent.ArmourUnits.Contains));
            ExpectCards("Mechanized Command panel", cards, ids, padding, 5 - ids.Count);
            if (Full && IgContent.ChassisReady) ResearchCards("Mechanized Command", new List<string> { IgContent.ResChassis });
            return true;
        }

        private static bool ArmPanel()
        {
            var cards = Cards(out int padding);
            if (cards.Count == 0) return false;
            var ids = new List<string> { IgContent.RogalDorn };
            if (IgContent.TankCommanderReady) ids.Add(IgContent.TankCommander);
            ids.AddRange(new[] { IgContent.LemanRuss, IgContent.Basilisk }.Where(IgContent.ArmourUnits.Contains));
            ExpectCards("Armoured Command panel", cards, ids, padding, 5 - ids.Count);
            if (Full && IgContent.AblativeReady) ResearchCards("Armoured Command", new List<string> { IgContent.ResAblative });
            ShotAt(Pos(_arm), float.NaN, "Armoured Command");
            return true;
        }

        private static void ExpectCards(string panel, List<(string Id, string Icon, string Title, string Action, bool Locked)> cards, List<string> ids, int padding, int wantPadding)
        {
            var got = cards.ConvertAll(c => c.Id);
            Expect(string.Join(",", got) == string.Join(",", ids) && padding == wantPadding,
                $"{panel} cards [{string.Join(", ", got)}], {padding} empty (expected {string.Join(", ", ids)}, {wantPadding} empty)");
            bool keys = true, titles = true;
            for (int i = 0; i < cards.Count; i++)
            {
                keys &= cards[i].Action == "Structure_Slot_" + i;
                titles &= !string.IsNullOrEmpty(cards[i].Title) && !cards[i].Title.EndsWith("_name");
            }
            Expect(keys, $"{panel} hotkeys [{string.Join(", ", cards.ConvertAll(c => c.Action))}] (expected Structure_Slot_0..{cards.Count - 1})");
            Expect(titles, $"{panel} titles localized: [{string.Join(" | ", cards.ConvertAll(c => c.Title))}]");
        }

        /// <summary>The selected unit's main ability section as the player sees it (m26 fix 1). UpgradeSlotItems keeps every cell view
        /// model the section ever made: GetPooledOrCreateSlot (00B418D0 +0x1FF) appends new ones, and a cell of an earlier selection
        /// is only hidden (IsVisible false) and pooled, never removed (SetUpgradeSlotsForEntity 00B44990 +0x97E..+0x9CF), its ability
        /// id reset ("-"), its Identifier, InputAction and icon kept [V]; run 1 counted those as slots (R7, R16). So only visible
        /// cells count. Cells = the visible upgrade cells (not the EmptyInteractableViewModel padding); with the padding they make 5
        /// [V 4-ui F9]. The abilities are the visible cells' ability ids in hotkey order, the i-th expected one on
        /// Order_Slot_(firstKey + i) [V 4-ui F10]; a visible cell without an ability is an equipment cell. cells &lt; 0: one cell per
        /// ability.</summary>
        private static bool SectionCheck(int unit, string what, List<string> abilities, int firstKey = 5, int cells = -1)
        {
            var items = Hud()?.UnitActionGridModule?.UpgradeModule?.MainUpgradeSection?._UpgradeSlotItems_k__BackingField;
            if (items == null || items.Count == 0) return false;
            if (cells < 0) cells = abilities.Count;
            var got = new List<(int Key, string Ab)>();
            int shown = 0, pads = 0, pooled = 0;
            var sb = new StringBuilder($"[M26] {what} #{unit} ability section:");
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (it == null) continue;
                var s = it.TryCast<UpgradeSlotItemViewModel>();
                var single = it.TryCast<SingleUpgradeSlotItemViewModel>();
                string ab = single?.AbilityIdentifier ?? it.TryCast<AbilityUpgradeSlotItemViewModel>()?.AbilityIdentifier;
                bool visible = it.IsVisible;
                sb.Append($" [{s?.Identifier} ability '{ab}' {s?.InputAction} empty {s?.IsEmpty} visible {visible} lock {it.IsLocked}/{single?.IsMeleeLocked} icon {it.Icon}/{it.ImageIcon}]");
                if (!visible) { pooled++; continue; }                 // a pooled cell of an earlier selection
                if (s == null) { pads++; continue; }                  // EmptyInteractableViewModel padding
                shown++;
                if (string.IsNullOrEmpty(ab) || ab == "-") continue;  // an equipment cell: no ability
                string key = s.InputAction ?? "";
                got.Add((key.StartsWith("Order_Slot_") && int.TryParse(key.Substring(11), out int n) ? n : -1, ab));
            }
            sb.Append($" | visible {shown} cells + {pads} padding, {pooled} pooled");
            Log.LogInfo(sb.ToString());
            if (got.Count == 0 && abilities.Count > 0) return false;   // the section may fill a moment after the selection [I]
            got.Sort((x, y) => x.Key.CompareTo(y.Key));
            bool ok = got.Count == abilities.Count && shown == cells && shown + pads == 5;
            for (int i = 0; ok && i < got.Count; i++) ok = got[i].Ab == abilities[i] && got[i].Key == firstKey + i;
            var want = new List<string>();
            for (int i = 0; i < abilities.Count; i++) want.Add($"{abilities[i]}/Order_Slot_{firstKey + i}");
            Expect(ok, $"{what} #{unit}: ability section [{string.Join(", ", got.ConvertAll(g => $"{g.Ab}/Order_Slot_{g.Key}"))}], {shown} cells + {pads} padding " +
                       $"(expected [{string.Join(", ", want)}], {cells} cells + {5 - cells} padding)");
            return true;
        }

        private static int _lockReads;
        private static string _lockLast;

        /// <summary>m26 fix 1, read-only: why the HUD draws padlocks on a unit's ability cells (screenshot 207: Q, W, F and D locked on
        /// the Tank Commander, cleared by itself before Armoured Fist; cause not found statically). IsLocked is set by
        /// SingleUpgradeSlotItemViewModel.Update (00B26AC0 +0xE6E; IsMeleeLocked +0xE43 when the failing condition is IsMeleeBound)
        /// and UnitSkillViewModel.Update (00B17620 +0x454) when the cell is visible and interactable and its ability actor's
        /// IsConditionValid() (AbstractAbilityActor._isConditionValid, 01C27F60) is false [V]; not a research lock. Logs on every
        /// change each visible ability cell of the section and of the command grid (lock flags, the actor's ConditionsValid, State
        /// and UnavailableReasons) and the unit's behaviour order. True once no cell is locked; after `reads` reads an ExpectI names
        /// the cells still locked (a HUD probe: never a hard failure). Holds the selection with Quiet.</summary>
        private static bool LockProbe(int unit, string what, int reads)
        {
            // a diagnostic: an exception in a HUD or actor read must not end the row it sits in (R8, R16, R17 hard checks follow)
            try { return LockProbeRead(unit, what, reads); }
            catch (Exception e)
            {
                Log.LogWarning($"[M26] padlocks: {what} #{unit}: reader failed: {First(e)}");
                _lockReads = 0;
                return true;
            }
        }

        private static bool LockProbeRead(int unit, string what, int reads)
        {
            var grid = Hud()?.UnitActionGridModule;
            if (unit < 0 || grid == null) { Log.LogInfo($"[M26] padlocks: {what}: no unit or no HUD"); _lockReads = 0; return true; }
            Quiet(1.5f);
            var cells = new List<string>();
            int locked = 0;
            var sec = grid.UpgradeModule?.MainUpgradeSection?._UpgradeSlotItems_k__BackingField;
            for (int i = 0; sec != null && i < sec.Count; i++)
            {
                var c = sec[i]?.TryCast<SingleUpgradeSlotItemViewModel>();
                if (c == null || !c.IsVisible || string.IsNullOrEmpty(c.AbilityIdentifier) || c.AbilityIdentifier == "-") continue;
                var a = c.AbilityActor;
                if (c.IsLocked || c.IsMeleeLocked) locked++;
                cells.Add($"{c.AbilityIdentifier}/{c.InputAction} lock {c.IsLocked}/{c.IsMeleeLocked} conditions {a?.ConditionsValid} {a?.State} [{Reasons(a?.UnavailableReasons)}]");
            }
            var skills = grid.Skills;
            for (int i = 0; skills != null && i < skills.Count; i++)
            {
                var k = skills[i]?.TryCast<UnitSkillViewModel>();
                var a = k?._activeOrder?.TryCast<Assets.Code.Data.EntityOrders.ExecuteAbilityOrder>()?._abilityActor;
                if (k == null || !k.IsVisible || a == null) continue;   // attack-move, halt, stance: no ability behind them
                if (k.IsLocked) locked++;
                cells.Add($"{a.Identifier}/{k.InputAction} lock {k.IsLocked} conditions {a.ConditionsValid} {a.State} [{Reasons(a.UnavailableReasons)}]");
            }
            var bo = KingArt.BattleLib.Entities.Control.UnitOrderType.Stationary;
            bool hasBo = Battle.BehaviourSystem.TryGetActiveOrder(unit, out bo);
            string line = $"{what} #{unit} (HUD entity {grid._mainSelectionEntityId}): behaviour order {(hasBo ? bo.ToString() : "?")}, " +
                          $"{locked} of {cells.Count} cells locked: {string.Join("; ", cells)}";
            if (line != _lockLast) { Log.LogInfo($"[M26] t={_t:F1}s padlocks: {line}"); _lockLast = line; }
            ++_lockReads;
            if (cells.Count > 0 && locked == 0) { Log.LogInfo($"[M26] padlocks: {what} #{unit} unlocked at read {_lockReads}"); _lockReads = 0; return true; }
            if (_lockReads < reads) return false;
            ExpectI(cells.Count > 0 && locked == 0, $"{what} #{unit}: ability cells unlocked within {reads} read(s) (padlock = IsConditionValid false): {line}");
            _lockReads = 0;
            return true;
        }

        private static string Reasons(Il2CppSystem.Collections.Generic.List<string> l)
        {
            var r = new List<string>();
            for (int i = 0; l != null && i < l.Count; i++) r.Add(l[i]);
            return string.Join(",", r);
        }

        // ---- R6: production ---------------------------------------------------------------------------------------

        private static void QueueSquad(string unit, bool ready, float r, float p)
        {
            if (!ready || _barracks < 0) { Log.LogInfo($"[M26] skipped: queueing {unit} (not available)"); return; }
            Snapshot();
            Quiet(2f);
            ProductionProbe.LogAndQueueAt(Log, Slot, _barracks, unit);
        }

        // ---- R11: the Regimental Standard ---------------------------------------------------------------------------

        /// <summary>The per-slot starting level, then one Cadian squad queued where nothing waits: the Regimental Command (the
        /// Infantry Command still trains the R6 squads one after the other, 15 + 18 + 20 s), else the Infantry Command.</summary>
        private static void StandardQueue()
        {
            int lvl = Battle.VeterancySystem.DetermineStartingVeterancyLevel((BattleSlotId)Slot, IgContent.Cadians, 0, -1);
            Expect(lvl == 1, $"starting veterancy for {IgContent.Cadians} in slot 1: {lvl} (expected 1)");
            int ork = Battle.VeterancySystem.DetermineStartingVeterancyLevel((BattleSlotId)Enemy, IgContent.Cadians, 0, -1);
            Expect(ork == 0, $"starting veterancy for {IgContent.Cadians} in slot 2: {ork} (expected 0: per slot)");
            _cadBeforeStd.Clear();
            _cadBeforeStd.AddRange(Units(IgContent.Cadians));
            _newCad = -1;
            int at = Option(_hq, IgContent.Cadians) != null ? _hq : _barracks;
            Log.LogInfo($"[M26] Regimental Standard: training {IgContent.Cadians} at #{at} ({(at == _hq ? "the Regimental Command" : "the Infantry Command")})");
            ProductionProbe.LogAndQueueAt(Log, Slot, at, IgContent.Cadians);
        }

        /// <summary>A Cadian squad R11 did not see before its queue (R21's far control spawns only after R11, and is excluded too).</summary>
        private static bool StandardFound()
        {
            foreach (int u in Units(IgContent.Cadians)) if (!_cadBeforeStd.Contains(u) && u != _farCad) { _newCad = u; break; }
            return _newCad >= 0;
        }

        private static void StandardCheck()
        {
            int now = Level(_newCad);
            Expect(now == 1, $"Cadians #{_newCad} trained after the Regimental Standard: veterancy level {now} (expected 1)");
            if (!Alive(_stdOldCad)) { Log.LogInfo($"[M26] skipped: the older Cadians #{_stdOldCad} (gone)"); return; }
            int old = Level(_stdOldCad);
            Expect(old >= 0 && old == _stdOldLevel,
                $"the older Cadians #{_stdOldCad}: veterancy level {old} (expected {_stdOldLevel}, its level when the Standard was requested: trained squads only)");
        }

        // ---- R7, R8: the Sharpshooters ------------------------------------------------------------------------------

        private static void SnipersSpawned()
        {
            var members = Members(_snipers);
            Expect(members.Count == 3 && members.TrueForAll(m => m == IgContent.MdlSharpshooter), $"Sharpshooters #{_snipers} members [{string.Join(", ", members)}] (expected 3 x {IgContent.MdlSharpshooter})");
            bool known = Stats(_snipers, out float armour, out float hp);
            bool flak = Researched(IgContent.ResFlak);
            Expect(known && (Math.Abs(hp - 135f) <= 1f || Math.Abs(hp - 45f) <= 1f) && Near(armour, flak ? 2f : 1f),
                $"Sharpshooters #{_snipers}: max health {hp} (135 total or 45 per model), armour {armour} (expected {(flak ? 2 : 1)})");
            // one weapon model of each per marksman (fix 2): a weapon with damage per shot hits once per model, so one that the squad shares
            // fires a third of what it should (runs 1 and 2 listed one las-fusil and one aimed weapon)
            var weapons = Weapons(_snipers);
            int fusils = weapons.FindAll(w => w == IgContent.WpnLasFusil).Count, aimed = weapons.FindAll(w => w == IgContent.WpnAimedShot).Count;
            Expect(fusils == 3 && aimed == 3 && !weapons.Contains("wpn_imp_guardsman_lasgun"),
                $"Sharpshooters #{_snipers} weapons [{string.Join(", ", weapons)}]: {fusils} las-fusils, {aimed} aimed weapons (expected 3 and 3, one per marksman; no lasgun)");
            var f = WeaponSim(IgContent.WpnLasFusil);
            var a = WeaponSim(IgContent.WpnAimedShot);
            Expect(f != null && a != null && f._damage == 105f && f._armorPenetration == 6 && f._maxRange == 90f && a._damage == 300f && a._armorPenetration == 8 && a._maxRange == 90f,
                $"weapon sims: {IgContent.WpnLasFusil} {f?._damage}/{f?._armorPenetration}/{f?._maxRange}, {IgContent.WpnAimedShot} {a?._damage}/{a?._armorPenetration}/{a?._maxRange} (expected 105/6/90, 300/8/90)");
            Expect(HasAbilityAny(_snipers, IgContent.AbiAimedShot), $"Sharpshooters #{_snipers} have {IgContent.AbiAimedShot}");
            LogSlots(_snipers, "Sharpshooters");
            ShotAt(Pos(_snipers), 0.3f, "Cadian Sharpshooters");
        }

        private static float _lastHp, _windowEnd, _cp0;
        private const int Attacking = 32, Fired = Attacking | 128 | 32768;   // WeaponState Attacking | CoolingDown | Bursting

        // ---- R8: Aimed Shot (m26 fix 2; engine addresses: build 7153) --------------------------------------------------

        // Runs 1 and 2 could not pass where they were played. The squad's rally point (-230, -68) has a wall of the map to its east
        // (BattlefieldConfig.ConvexPolygons, LineOfSightHeight 3: x -217..-183, y -84..-17), and the probe stood behind it. Sight is a
        // plain 70 m circle (03257850), so slot 1 could see the probe; a shot needs a free line: both weapons carry the LineOfSight
        // extension (03523F80), and the ability waits in Pending without one (PlanPendingInternal 00934E80 +0x577 -> 035A1B80) [V].
        // The squad now walks into the gate passage: the lane is free for marksmen within 5 m of the stand and a probe within 15 m of
        // its spot (computed from the map's polygons and small obstacles).
        // The probe is the melee deff dread: 6000 health in a skirmish (its override; 4000 is the campaign's), armour 6, no save [V dump
        // 7153], no gun, 5.5 m/s, so it needs 8 s or more for the 64 m. The big shoota one opens fire at 60 m and kills three marksmen of
        // 45 health in about 5 s.
        // The use comes first, in the step that finds the probe shootable: the Ork AI commands a spawned unit like its own, and run 2's
        // had walked off by the time of the use. The window without a trigger follows on a second probe, while the ability cools down.
        private static readonly Vector2D AimedStand = new Vector2D(-200f, -96f), AimedSpot = new Vector2D(-136f, -96f);
        /// <summary>A probe serves between these distances from the squad: the dread charges from 30 m, the weapons reach 90.</summary>
        private const float AimedNear = 25f, AimedFar = 85f;
        /// <summary>Limits in seconds: the walk (42 m, about 8 s), a probe in the lane, the pending use, its execution (up to 1 s of
        /// aim, the shot, 4 s of recovery), and the window without a trigger (a las-fusil volley every 4 to 5 s).</summary>
        private const float AimedWalkMax = 25f, AimedProbeMax = 20f, AimedPendingMax = 6f, AimedExecMax = 10f, AimedSilentMin = 5f, AimedSilentMax = 12f;
        /// <summary>The aimed weapons come to rest within this many s of the use (a burst whose target is gone: 4 s of recovery and 5 s of
        /// ResetCooldown). A dread closer than AimedClose is about to charge; from AimedHold m on no other row may take a quiet window
        /// (up to 3.5 s: the dread walks 19 m in it).</summary>
        private const float AimedRestMax = 12f, AimedClose = AimedNear + 5f, AimedHold = 45f;
        private const int AimedUsesMax = 3, AimedSpawnsMax = 4;
        /// <summary>R8's own steps end by the limits above; at 0.2 s a step this only keeps a Retry from stopping the row first.</summary>
        private const int AimedSteps = 400;

        private static string _aimedSkip, _aimedHitLog, _aimedReadError;
        private static Vector2D? _aimedHome, _aimedLast;
        private static float _aimedAt, _useAt, _aimedSpawnAt, _aimedSeenAt, _aimedHitAt, _execFrom, _restFrom, _silentAt, _silentFrom, _hpLast, _rateLast;
        private static float _aimedDrop, _aimedLost, _fusilRise;
        private static int _aimedSpawns, _aimedUses, _aimedStates, _abiSeen, _aimedSight, _aimedSamples;
        private static bool _abiFired, _aimedHit, _fusilHit;
        private static AbilityState? _abiLast;

        /// <summary>The unit's weapon models with this identifier.</summary>
        private static List<WeaponModel> WeaponsOf(int unit, string id)
        {
            var found = new List<WeaponModel>();
            var l = new Il2CppSystem.Collections.Generic.List<WeaponModel>();
            if (unit >= 0) Battle.CombatSystem.CollectAllWeaponsBelongingToUnit(unit, l, Battle.UnitSystem);
            for (int i = 0; i < l.Count; i++) if (l[i]?.Identifier == id) found.Add(l[i]);
            return found;
        }

        /// <summary>The OR of the aimed-shot weapon models' states (every Sharpshooter carries one).</summary>
        private static int AimedStates()
        {
            int acc = 0;
            foreach (var w in WeaponsOf(_snipers, IgContent.WpnAimedShot)) acc |= (int)w.State;
            return acc;
        }

        /// <summary>The ability is not under way and no aimed weapon attacks, recovers or has a burst open; false when unreadable.</summary>
        private static bool AimedAtRest()
        {
            try
            {
                var state = AimedState()?.State;
                int w = AimedStates();
                return w != 0 && (w & Fired) == 0 && state != AbilityState.Pending && state != AbilityState.Executing;
            }
            catch (Exception) { return false; }
        }

        /// <summary>How many of the squad's weapons of this type could shoot the probe now (in range, in line of sight, visible): the
        /// question the ability asks before it fires (IsWeaponAimingAtTarget 033BF5C0 -> HasPossibleAttackTarget 0325AA40, a read of
        /// WeaponModel.PossibleTargets [V]). -1 when the simulation rebuilt the list during the read.</summary>
        private static int Shootable(string weapon)
        {
            try
            {
                var target = Model(_aimedProbe);
                return target == DamageModelId.Invalid ? 0 : WeaponsOf(_snipers, weapon).FindAll(w => Battle.CombatSystem.HasPossibleAttackTarget(w.ModelId, target)).Count;
            }
            catch (Exception) { return -1; }
        }

        /// <summary>Slot 1 sees the probe: the gate TryResolveTarget applies (CombatSystem.HasBattleSlotVision ->
        /// BattleSlotsVision.HasVision [V]; a read, as in R23).</summary>
        private static bool Sees(int probe)
        {
            var m = Model(probe);
            return m != DamageModelId.Invalid && Battle.CombatSystem.HasBattleSlotVision((BattleSlotId)Slot, m);
        }

        /// <summary>The weapon, attacker and damage of the last hit on a unit. A hitscan hit carries its weapon's identifier
        /// (SimpleDamage.Attack 03529CD0 +0x650 -> InternalApplyDamage 03288540 -> DamageMetrics.AddIncomingDamage 03515C10), and it stays
        /// until the next hit (the per-tick Collect 035159E0 leaves it) [V]: no shot can fall between two samples.</summary>
        private static (string Weapon, int Attacker, float Damage) LastHit(int unit)
        {
            KingArt.BattleLib.Public.Combat.DamageMetrics m = null;
            if (unit < 0 || !Battle.CombatSystem.TryGetDamageMetrics(unit, out m) || m == null) return (null, -1, 0f);
            var cause = m.LastDamageCause;
            return cause == null ? (null, -1, 0f) : (cause.WeaponIdentifier, cause.AttackerEntityId, cause.ActualWeaponDamage);
        }

        /// <summary>A unit's health from its damage model; -1 when gone. For the readings of every step (R8, R22): Health() clears and fills a
        /// scratch list of the CombatSystem (+0x170) that the simulation thread uses too. The same number without an attached unit.</summary>
        private static float Hp(int unit)
        {
            var m = Model(unit);
            var d = m == DamageModelId.Invalid ? null : Battle.CombatSystem.GetDamageModel(m);
            return d == null ? -1f : d.CurrentHealth;
        }

        /// <summary>The Aimed Shot's ability state; null when not found.</summary>
        private static AbstractAbilityState AimedState()
        {
            AbilityId id = AbilityId.Invalid;
            if (_snipers < 0 || !Battle.AbilitySystem.HasAbility(AbilityType.TriggerWeapon, _snipers, IgContent.AbiAimedShot, out id, false)) return null;
            AbstractAbilityState s = null;
            return Battle.AbilitySystem.TryGetAbility(AbilityType.TriggerWeapon, id, out s) ? s : null;
        }

        /// <summary>From the squad to the probe; MaxValue when one of them is gone.</summary>
        private static float AimedGap()
        {
            var p = Pos(_aimedProbe);
            return p.HasValue ? Dist(Pos(_snipers), p.Value) : float.MaxValue;
        }

        /// <summary>Diagnostics: positions, sight, which weapons could shoot, the ability's state.</summary>
        private static string AimedSetup()
        {
            try   // a failed read must not end R8 before its hard checks
            {
                Vector2D? s = Pos(_snipers), d = Pos(_aimedProbe);
                var a = Ability(_snipers, IgContent.AbiAimedShot);
                string Can(string weapon) => $"{Shootable(weapon)} of {WeaponsOf(_snipers, weapon).Count}";
                return $"snipers #{_snipers} at ({s?.X:F1}, {s?.Y:F1}) health {Hp(_snipers):F0}, dread #{_aimedProbe} at ({d?.X:F1}, {d?.Y:F1}) health {Hp(_aimedProbe):F0}, " +
                       $"distance {(d.HasValue ? Dist(s, d.Value) : -1f):F1} m, the squad's sight {(_snipers >= 0 ? Battle.CombatSystem.GetVisionRange(_snipers) : -1f):F0}, slot {Slot} sees it {Sees(_aimedProbe)}, " +
                       $"it can be shot by {Can(IgContent.WpnLasFusil)} las-fusils and {Can(IgContent.WpnAimedShot)} aimed weapons; " +
                       $"ability {a?.State}, enabled {a?.Enabled}, conditions valid {a?.Valid}, cooldown {a?.Cooldown:F1}";
            }
            catch (Exception e) { return "reader failed: " + First(e); }
        }

        /// <summary>For the log (should K4 fail): each aimed weapon's state, current and possible targets (counts only), enabled.</summary>
        private static string AimedWeapons()
        {
            try
            {
                return string.Join(", ", WeaponsOf(_snipers, IgContent.WpnAimedShot).ConvertAll(w =>
                    $"#{(int)w.ModelId} {(int)w.State} targets {w.CurrentTargets?.Count}/{w.PossibleTargets?.Count} enabled {w.Enabled}"));
            }
            catch (Exception e) { return "reader failed: " + First(e); }
        }

        /// <summary>R8 has nothing to judge: one FAILED line that names the test setup; the steps after it skip themselves and the row
        /// still reaches its KillStep.</summary>
        private static void AimedSkip(string why)
        {
            _aimedSkip = why;
            Expect(false, "R8 precondition (test setup): " + why);
        }

        private static void AimedWalk()
        {
            _aimedSkip = _aimedHitLog = _aimedReadError = null;
            _aimedSpawns = _aimedUses = _aimedStates = _abiSeen = _aimedSight = _aimedSamples = 0;
            _abiFired = _aimedHit = _fusilHit = false;
            _abiLast = null;
            _aimedDrop = _aimedLost = _fusilRise = 0f;
            _useAt = _aimedSeenAt = _aimedHitAt = _execFrom = _restFrom = _silentAt = _silentFrom = -1f;
            _aimedAt = _t;
            _aimedHome = Pos(_snipers);
            _aimedLast = null;
            Select(_snipers);
            Battle.Instance.RequestMove(AimedStand, new Vector2D(1f, 0f), -1, false);
            Quiet(1f);
            var home = _aimedHome ?? default;
            Log.LogInfo($"[M26] Aimed Shot: the Sharpshooters #{_snipers} walk {Dist(home, AimedStand):F0} m from ({home.X:F1}, {home.Y:F1}) to the firing lane at ({AimedStand.X:F0}, {AimedStand.Y:F0})");
        }

        private static bool AimedArrived()
        {
            var at = Pos(_snipers);
            float off = Dist(at, AimedStand);
            bool still = at.HasValue && _aimedLast.HasValue && Dist(_aimedLast, at.Value) < 0.3f;
            _aimedLast = at;
            if (!(off <= 4f && still) && at.HasValue && _t - _aimedAt < AimedWalkMax) return false;
            if (off > 5f) AimedSkip($"the Sharpshooters #{_snipers} in the firing lane within {AimedWalkMax:F0} s ({(at.HasValue ? $"{off:F0} m short of it" : "the squad is gone")})");
            else { Log.LogInfo($"[M26] Aimed Shot: in the lane after {_t - _aimedAt:F0} s, {off:F1} m from the stand"); _aimedAt = _t; }
            return true;
        }

        /// <summary>Keeps a probe in the lane; true when one stands there, seen by slot 1 and a possible target of an aimed weapon (that
        /// reading is new, so it is waited for at most 1.5 s). A probe out of the lane or too close is killed and replaced.</summary>
        private static bool AimedTarget()
        {
            if (!ProbesSettled()) return false;
            if (Alive(_aimedProbe))
            {
                float d = AimedGap();
                bool sees = Sees(_aimedProbe);
                if (d >= AimedNear && d <= AimedFar && sees)
                {
                    if (_aimedSeenAt < 0f) _aimedSeenAt = _t;
                    return Shootable(IgContent.WpnAimedShot) > 0 || _t - _aimedSeenAt >= 1.5f;
                }
                _aimedSeenAt = -1f;
                if (d >= AimedNear && _t - _aimedSpawnAt < 3f) return false;   // a new unit is seen a few ticks later [I]
                if (!SafeKill(_aimedProbe, $"the deff dread probe ({Metres(d)} from the squad, seen {sees}; replaced)")) return false;
            }
            if (_aimedSpawns >= AimedSpawnsMax) return false;
            _aimedSpawns++;
            _aimedSpawnAt = _t;
            _aimedSeenAt = -1f;
            SpawnProbe(_probeKeys.Contains(DeffDreadMelee) ? DeffDreadMelee : DeffDread, AimedSpot, id => _aimedProbe = id);
            return false;
        }

        /// <summary>The use and its readings, one sample a step. A use the game drops before the shot (the target left slot 1's sight while
        /// it was pending: no message, no cooldown) is logged and repeated. Every other row waits: the request acts on the selection, and
        /// a quiet window of theirs would stretch a sample.</summary>
        private static bool AimedShotRun()
        {
            if (_aimedSkip != null) return true;
            Quiet(1f);
            if (_useAt < 0f)
            {
                if (AimedTarget()) { AimedShotUse(); return false; }
                if (Alive(_snipers) && _t - _aimedAt < AimedProbeMax) return false;
                if (_aimedUses == 0) AimedSkip($"a deff dread to shoot at in the lane within {AimedProbeMax:F0} s: {AimedSetup()}");
                return true;   // after a use: AimedShotCheck judges it
            }
            var state = AimedSample();
            float since = _t - _useAt;
            if (state == AbilityState.Cooldown) return true;
            if (state == AbilityState.Executing)
            {
                // every shot leaves within 1 s of the trigger. A dread that has come close then has served: it is about to charge, and the
                // window after this needs the squad. A distant one stays, as in play: the recovery wants a target in reach
                if (_execFrom < 0f) _execFrom = _t;
                if (_aimedHit && _t - _aimedHitAt >= 1.2f && AimedGap() < AimedClose) SafeKill(_aimedProbe, "the deff dread probe of the use (hit, and close to the squad)");
                // triggered, a free line, and no shot for 3.5 s: K4 is answered before the dread arrives
                bool dud = !_abiFired && !_aimedHit && _t - _execFrom >= 3.5f && Shootable(IgContent.WpnAimedShot) > 0;
                return dud || since >= AimedExecMax;
            }
            // pending takes a few ticks with a free line; none with the dread this close means there is none
            if (state == AbilityState.Pending) return since >= AimedPendingMax || (since >= 1.5f && AimedGap() < AimedClose);
            if (since < 1f) return false;                   // not picked up yet
            Log.LogWarning($"[M26] Aimed Shot use {_aimedUses} was dropped before a shot: {AimedSetup()}");
            _useAt = -1f;
            return _aimedUses >= AimedUsesMax;
        }

        private static void AimedShotUse()
        {
            if (_aimedUses++ == 0)
            {
                var a = Ability(_snipers, IgContent.AbiAimedShot);
                Expect(a.HasValue && a.Value.State == AbilityState.ReadyToExecute, $"Aimed Shot ready before the use: {a?.State}");
                _cp0 = Cp();
            }
            Log.LogInfo($"[M26] Aimed Shot use {_aimedUses}: {AimedSetup()}");
            _useAt = _t;
            _execFrom = -1f;
            _abiLast = null;
            _hpLast = Hp(_aimedProbe);
            Battle.Instance.RequestUseAbility(AbilityType.TriggerWeapon, IgContent.AbiAimedShot, _aimedProbe, Pos(_aimedProbe) ?? default, new Vector2D(1f, 0f), false, false);
        }

        /// <summary>One sample of the use; the ability's state (the last known one when a read fails). The las-fusils are off from the
        /// first pending tick to the end of the execution, so what the dread loses between two samples that both read Executing is the
        /// aimed weapons' work.</summary>
        private static AbilityState? AimedSample()
        {
            try
            {
                var s = AimedState();
                var before = _abiLast;
                _abiLast = s?.State;
                _aimedSamples++;
                if (s != null) _abiSeen |= 1 << (int)s.State;
                if (Sees(_aimedProbe)) _aimedSight++;
                _aimedStates |= AimedStates();
                if (!_abiFired && s?.TryCast<TriggerWeaponAbilityState>()?.HasFiredFirstShot == true)
                {
                    _abiFired = true;
                    Log.LogInfo($"[M26] Aimed Shot: the first shot has left {_t - _useAt:F1} s after the request (state {s.State})");
                }
                float hp = Hp(_aimedProbe);
                if (_abiLast == AbilityState.Executing && hp >= 0f && hp < _hpLast)
                {
                    _aimedLost += _hpLast - hp;
                    if (before == AbilityState.Executing) _aimedDrop = Math.Max(_aimedDrop, _hpLast - hp);
                }
                if (hp >= 0f) _hpLast = hp;
                var hit = LastHit(_aimedProbe);
                if (!_aimedHit && hit.Weapon == IgContent.WpnAimedShot)
                {
                    _aimedHit = true;
                    _aimedHitAt = _t;
                    _aimedHitLog = $"{hit.Damage:F0} by #{hit.Attacker}, {_t - _useAt:F1} s after the request";
                }
            }
            catch (Exception e) { _aimedReadError ??= First(e); }
            return _abiLast;
        }

        private static void AimedShotCheck()
        {
            if (_aimedSkip == null)
            {
                Quiet(1f);   // until the probe is dead (AimedShotSilent): it may be on its way to the squad
                var seen = new List<string>();
                for (int v = 0; v <= 4; v++) if ((_abiSeen & (1 << v)) != 0) seen.Add(((AbilityState)v).ToString());
                Log.LogInfo($"[M26] Aimed Shot diagnostics: {_aimedUses} use(s), ability states seen [{string.Join(", ", seen)}], slot {Slot} saw the dread in {_aimedSight}/{_aimedSamples} samples, " +
                            $"the aimed weapons' states {_aimedStates}, first aimed hit {_aimedHitLog ?? "none"}, the dread lost {_aimedLost:F0} while the ability executed (largest sample {_aimedDrop:F0}); " +
                            $"now {AimedSetup()}; aimed weapons [{AimedWeapons()}]{(_aimedReadError == null ? "" : "; reader failed: " + _aimedReadError)}");
                var a = Ability(_snipers, IgContent.AbiAimedShot);
                Expect(Used(a, IgContent.AimedShotCooldown),
                    $"Aimed Shot used: state {a?.State}, cooldown {a?.Cooldown:F1} (Executing or Cooldown, 0..{IgContent.AimedShotCooldown})");
                // K4. Bursting is not enough here: the burst opens up to 1 s before its shot
                Expect(_abiFired || _aimedHit || (_aimedStates & Attacking) != 0,
                    $"Aimed Shot fires on the trigger (K4): first shot fired {_abiFired}, the aimed weapons' states {_aimedStates} (Attacking {Attacking})");
                Expect(_aimedHit || _aimedDrop >= 299f, $"Aimed Shot hits the deff dread: first aimed hit {_aimedHitLog ?? "none"}, largest one-sample loss while executing {_aimedDrop:F0}");
                ExpectI(_aimedDrop >= 299f, $"an aimed hit does its full 300 to the dread (AP 8 against armour 6): largest one-sample loss while executing {_aimedDrop:F0}");
                // the tooltip's "each marksman fires one shot"; a miss against a big target is 2 %
                ExpectI(_aimedLost >= 599f, $"each marksman fires his own aimed shot: the dread lost {_aimedLost:F0} while the ability executed (three hits 900, one of them a miss 600; one weapon for the squad 300)");
                float cp = Cp() - _cp0;
                ExpectI(cp <= 2f, $"no CP side effect: command points {cp:+0.0;-0.0;0} over the use (the Phobos strategist buff is never referenced)");
            }
            ShotAt(Pos(_snipers), float.NaN, "Aimed Shot");
        }

        /// <summary>No shot without the trigger: a fresh probe (nothing has hit it yet) stands in the lane while the ability cools down. At
        /// least AimedSilentMin s, and up to AimedSilentMax until a las-fusil has hit: the control that shows the squad was shooting. (Run
        /// 2's control passed on "states 40962" = Bursting | Setuped | Idle: a burst opened at some target, no shot, no hit.) It opens
        /// with the aimed weapons at rest: the ability ends with the last weapon it triggered (PlanExecutionInternal 00935AA0), the other
        /// two may recover up to 1 s longer, and their open bursts would read as shots.</summary>
        private static bool AimedShotSilent()
        {
            if (_aimedSkip != null) return true;
            if (!Alive(_snipers)) { AimedSkip("the Sharpshooters alive for the window without a trigger"); return true; }
            if (AimedGap() < AimedHold || (_silentAt < 0f && Alive(_aimedProbe))) Quiet(1f);
            if (_silentAt < 0f)
            {
                if (_restFrom < 0f) _restFrom = _t;
                bool rest = AimedAtRest();
                // the old probe waits for that while it is far: a burst whose target is gone needs ResetCooldown, 5 s more (Prepare 032B2030)
                if (!rest && _t - _restFrom < 2.5f && Alive(_aimedProbe) && AimedGap() >= AimedClose) return false;
                if (!SafeKill(_aimedProbe, "the deff dread probe of the use")) return false;   // gives up by itself after KillGiveUp s
                if (!rest && _t - _restFrom < AimedRestMax) return false;   // never at rest: the window opens all the same, and its check fails
                _aimedProbe = -1;
                _aimedSpawns = 0;
                _silentAt = _t;
            }
            bool target = AimedTarget();
            if (_silentFrom < 0f)
            {
                var state = AimedState()?.State;
                if (target && state != AbilityState.Pending && state != AbilityState.Executing)
                {
                    _silentFrom = _t;
                    _aimedStates = 0;
                    _aimedHit = false;
                    _rateLast = Dealt(_snipers);
                }
                else if (_t - _silentAt >= AimedProbeMax)
                {
                    AimedSkip($"a deff dread in the lane for the window without a trigger within {AimedProbeMax:F0} s (ability {state}): {AimedSetup()}");
                    return true;
                }
                return false;
            }
            float len = _t - _silentFrom;
            try   // the simulation runs beside these reads: one that fails costs a sample, not the row
            {
                var hit = LastHit(_aimedProbe);
                _aimedHit |= hit.Weapon == IgContent.WpnAimedShot;
                _fusilHit |= hit.Weapon == IgContent.WpnLasFusil;
                _aimedStates |= AimedStates();
                float rate = Dealt(_snipers);
                _fusilRise = Math.Max(_fusilRise, rate - _rateLast);
                _rateLast = rate;
            }
            catch (Exception e) { _aimedReadError ??= First(e); }
            bool shooting = _fusilHit || _fusilRise >= 40f;   // a las-fusil hit is 105, at least 80 of it left one sample later
            if (len < AimedSilentMin || (!shooting && len < AimedSilentMax)) return false;
            Expect(shooting, $"the las-fusils shoot during the window without a trigger (its control): a hit on the dread #{_aimedProbe} {_fusilHit}, " +
                             $"largest rise of the squad's damage rate {_fusilRise:F0}, over {len:F1} s; {AimedSetup()}");
            Expect(_aimedStates != 0 && (_aimedStates & Fired) == 0 && !_aimedHit,
                $"no aimed shot without the trigger: over {len:F1} s the aimed weapons' states {_aimedStates} (no Attacking/CoolingDown/Bursting), an aimed hit on the dread {_aimedHit}");
            if (_aimedReadError != null) Log.LogInfo("[M26] Aimed Shot: a reader failed at least once: " + _aimedReadError);
            return true;
        }

        /// <summary>Back to where the squad stood, so the later rows find the base as before.</summary>
        private static void AimedBack()
        {
            if (!Alive(_snipers) || !_aimedHome.HasValue) return;
            Select(_snipers);
            Battle.Instance.RequestMove(_aimedHome.Value, new Vector2D(1f, 0f), -1, false);
            Quiet(1f);
        }

        // ---- R9, R14b: Supply Lines ----------------------------------------------------------------------------

        private static List<string> _producers0 = new List<string>();

        /// <summary>The slot's power producers: Guard power nodes and Plasma Generators (ids, sorted).</summary>
        private static List<string> Producers()
        {
            var l = new List<string>();
            var ss = Battle.StructureSystem;
            var ids = new IlList();
            ss.GetBattleSlotStructuresEntityIds((BattleSlotId)Slot, ids);
            for (int i = 0; i < ids.Count; i++)
            {
                StructureId st = StructureId.Invalid;
                if (!ss.IsStructure(ids[i], out st)) continue;
                string id = ss.GetIdentifier(st);
                if (id.StartsWith("bdg_imp_powernode") || id == IgContent.Generator) l.Add($"{id}#{ids[i]}");
            }
            l.Sort(StringComparer.Ordinal);
            return l;
        }

        private static void CaptureNode()
        {
            if (Producers().Count > 0) { Log.LogInfo("[M26] slot 1 owns a power producer already"); return; }
            var ss = Battle.StructureSystem;
            Vector2D hq = Pos(_hq) ?? default;
            int node = -1;
            float best = float.MaxValue;
            foreach (int owner in new[] { 0, -1 })
            {
                var ids = new IlList();
                ss.GetBattleSlotStructuresEntityIds((BattleSlotId)owner, ids);
                for (int i = 0; i < ids.Count; i++)
                {
                    StructureId st = StructureId.Invalid;
                    if (!ss.IsStructure(ids[i], out st) || !ss.GetIdentifier(st).StartsWith("bdg_com_powernode")) continue;
                    float d = Dist(Pos(ids[i]), hq);
                    if (d < best) { best = d; node = ids[i]; }
                }
            }
            if (node < 0 || _shock < 0) { Expect(false, $"a neutral power node #{node} and the Shock Troops #{_shock} to capture it"); return; }
            Select(_shock);
            Quiet(2.5f);
            Battle.Instance.RequestCaptureConquerable(node, false);
            Log.LogInfo($"[M26] Shock Troops #{_shock} sent to capture the power node #{node} ({best:F0} from the HQ)");
        }

        private static float Gross(int slot) => Battle.ResourceSystem.GetLastGrossIncomePerSecond((BattleSlotId)slot, ResourceType.Power);
        private static float Unmodified(int slot) => Battle.ResourceSystem.GetLastUnmodifiedGrossIncomePerSecond((BattleSlotId)slot, ResourceType.Power);

        private static void SupplyStart(string id)
        {
            _producers0 = Producers();
            _base["g0"] = Gross(Slot);
            _base["u0"] = Unmodified(Slot);
            _base["g2"] = Gross(Enemy);
            _base["u2"] = Unmodified(Enemy);
            Log.LogInfo($"[M26] {id} baseline: slot 1 gross {_base["g0"]:F4}, unmodified {_base["u0"]:F4}, producers [{string.Join(", ", _producers0)}] (produce {ProducerOutput():F4}); " +
                        $"slot 2 gross {_base["g2"]:F4}, unmodified {_base["u2"]:F4}");
            Snapshot();
            Quiet(2f);
            StartResearch(_tactica, id);
        }

        private static void SupplyCheck(string what)
        {
            float g = Gross(Slot), u = Unmodified(Slot), g2 = Gross(Enemy), u2 = Unmodified(Enemy);
            var producers = Producers();
            float p = ProducerOutput();
            Log.LogInfo($"[M26] {what}: slot 1 gross {_base["g0"]:F4} -> {g:F4}, unmodified {_base["u0"]:F4} -> {u:F4}, producers [{string.Join(", ", producers)}] produce {p:F4}; slot 2 {g2:F4}/{u2:F4}");
            if (string.Join(",", producers) != string.Join(",", _producers0) || producers.Count == 0)
                ExpectI(false, $"{what}: the producer set changed or is empty ([{string.Join(", ", _producers0)}] -> [{string.Join(", ", producers)}]); the gross check is not valid");
            else Expect(g - _base["g0"] > 0.01f, $"{what} raises the slot's gross power income: {_base["g0"]:F4} -> {g:F4} (producer set unchanged)");
            ExpectI(g - u > 0.01f, $"{what}: gross {g:F4} above the unmodified {u:F4} (K9: what 'unmodified' leaves out is [I])");
            float r2a = _base["u2"] > 0f ? _base["g2"] / _base["u2"] : 1f, r2b = u2 > 0f ? g2 / u2 : 1f;
            ExpectI(Math.Abs(r2a - r2b) <= 0.01f, $"{what} leaves slot 2 alone: gross/unmodified {r2a:F3} -> {r2b:F3}");
        }

        /// <summary>Σ of GetResourceProductionForEntity over the producers (logged only; -1 if the reader is unavailable).</summary>
        private static float ProducerOutput()
        {
            try
            {
                float sum = 0f;
                var ss = Battle.StructureSystem;
                var ids = new IlList();
                ss.GetBattleSlotStructuresEntityIds((BattleSlotId)Slot, ids);
                for (int i = 0; i < ids.Count; i++)
                {
                    StructureId st = StructureId.Invalid;
                    if (!ss.IsStructure(ids[i], out st)) continue;
                    string id = ss.GetIdentifier(st);
                    if (!id.StartsWith("bdg_imp_powernode") && id != IgContent.Generator) continue;
                    var d = new Il2CppSystem.Collections.Generic.Dictionary<ResourceType, float>();
                    Battle.ResourceSystem.GetResourceProductionForEntity(ids[i], d);
                    float v = 0f;
                    if (d.TryGetValue(ResourceType.Power, out v)) sum += v;
                }
                return sum;
            }
            catch (Exception e) { Log.LogWarning("[M26] producer output reader: " + First(e)); return -1f; }
        }

        // ---- R10, R14: Entrenchment ---------------------------------------------------------------------------------

        private static float MaxHp(int structure) => Stats(structure, out float _, out float hp) ? hp : -1f;

        private static float OrkHqMaxHp()
        {
            var orkHq = new IlList();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)Enemy, orkHq);
            return orkHq.Count > 0 ? MaxHp(orkHq[0]) : -1f;
        }

        private static void EntrenchCheck(int level)
        {
            float add = IgContent.EntrenchAbs * level;
            if (_tarantula < 0) _tarantula = FirstStructure(IgContent.Tarantula);
            float tar = MaxHp(_tarantula), tar0 = _base.GetValueOrDefault("tarantula", -1f);
            Expect(tar0 > 0f && Math.Abs(tar - (tar0 + add)) <= 1f, $"Entrenchment {level}: Tarantula #{_tarantula} max health {tar0} -> {tar} (expected +{add}; 2000 -> {2000f + add})");
            if (IgContent.EntrenchBattery && Finished(_battery))
            {
                float bat = MaxHp(_battery), bat0 = _base.GetValueOrDefault("battery", 3000f);
                Expect(Math.Abs(bat - (bat0 + add)) <= 1f, $"Entrenchment {level}: the battery #{_battery} (tagged a fortification) max health {bat} (expected {bat0} + {add})");
                ExpectI(Near(bat0, 3000f), $"the battery's base max health {bat0} (3000)");
            }
            else Log.LogInfo($"[M26] Entrenchment {level}: battery not read (tag {IgContent.EntrenchBattery}, battery #{_battery} {Phase(_battery)})");
            float hq = MaxHp(_hq), bar = MaxHp(_barracks), ork = OrkHqMaxHp();
            Expect(Near(hq, _base.GetValueOrDefault("hq", -2f)) && Near(bar, _base.GetValueOrDefault("barracks", -2f)),
                $"Entrenchment {level} leaves the HQ ({_base.GetValueOrDefault("hq", -1f)} -> {hq}) and the Infantry Command ({_base.GetValueOrDefault("barracks", -1f)} -> {bar}) alone");
            Expect(ork > 0f && Near(ork, _base.GetValueOrDefault("ork hq", -2f)), $"Entrenchment {level} leaves the Ork HQ alone: max health {_base.GetValueOrDefault("ork hq", -1f)} -> {ork} (read only)");
        }

        // ---- R16, R17, R18: the Tank Commander, Armoured Fist, Ablative Plating ----------------------------------------------

        private static void TankSpawned()
        {
            var members = Members(_tc);
            bool known = Stats(_tc, out float armour, out float hp);
            Expect(members.Count == 1 && members[0] == IgContent.TankCommanderVehicle && known && Math.Abs(hp - IgContent.TankCommanderHp) <= 1f && Near(armour, 9f),
                $"Tank Commander #{_tc}: [{string.Join(", ", members)}], max health {hp}, armour {armour} (expected {IgContent.TankCommanderVehicle}, {IgContent.TankCommanderHp}, 9)");
            var slots = Slots(_tc);
            var text = slots.ConvertAll(s => $"{s.SlotTag}: {(s.SlottedUpgrade == UpgradeOptionId.Invalid ? "-" : OptionName(s.SlottedUpgrade))}");
            Expect(string.Join("; ", text) == $"ability: {IgContent.CannonShotUpgrade}; ability: {IgContent.UpgTankOrder}", $"Tank Commander #{_tc} slots [{string.Join("; ", text)}]");
            if (IgContent.TankCommanderIsHero)
            {
                bool downed = Battle.HeroSystem.IsHeroDowned((BattleSlotId)Slot, IgContent.TankCommander), spawnable = Battle.HeroSystem.IsSpawnable((BattleSlotId)Slot, IgContent.TankCommander);
                KData.UnitData u = null;
                var ui = KData.AbstractScriptableData<KData.UnitData>.TryGetData(IgContent.TankCommander, out u) ? UiOf(u) : null;
                Expect(!downed && !spawnable && ui?.HealthBarType == KData.HealthBarType.Hero,
                    $"H2 Tank Commander: downed {downed}, spawnable {spawnable} (both false while he lives), health bar {ui?.HealthBarType} (Hero)");
            }
            else
            {
                HeroId h = HeroId.Invalid;
                bool hero = Battle.HeroSystem.TryGetHeroId((BattleSlotId)Slot, IgContent.TankCommander, out h);
                var g = OptionGate(_arm, IgContent.TankCommander);
                Expect(!hero && g.Count == 2 && g.Parts[0] && !g.Parts[1], $"H3 Tank Commander: no hero ({hero}); the limit fails with one alive: {g.Text}");
            }
            ShotAt(Pos(_tc), 0.3f, "Tank Commander");
        }

        private static bool TankHidden()
        {
            var cards = Cards(out int _);
            if (cards.Count == 0) return false;
            int i = cards.FindIndex(c => c.Id == IgContent.TankCommander);
            if (IgContent.TankCommanderIsHero) Expect(i < 0, $"the Armoured Command hides the hero's card while he lives: [{string.Join(", ", cards.ConvertAll(c => c.Id))}]");
            else ExpectI(i >= 0 && cards[i].Locked, $"the Tank Commander card locked with \"Build limit: 1\": {(i < 0 ? "no card" : $"locked {cards[i].Locked}")}");
            return true;
        }

        private static Vector2D _fistAt;
        /// <summary>The Dorn, the Sentinel and the Cadians sent to the Tank Commander; after the walk only those that arrived.</summary>
        private static readonly List<int> _fistUnits = new List<int>();
        /// <summary>R17: gathered = within FistNear m of the Tank Commander (the order reaches 40 m). The walk gets FistWait s (the
        /// Cadians come 130-190 m from the barracks or the HQ at about 5 m/s, the Sentinel about 170 m at 7.5 m/s); then the row goes
        /// on with the units that arrived, the others logged and left out of the reads.</summary>
        private const float FistNear = 30f, FistWait = 90f;
        private static float _fistGatherAt = -1f;
        /// <summary>R17's own Cadians (never the shared _cad: R21's Forward! walk moves _cad).</summary>
        private static int _fistCad = -1;

        /// <summary>R17's Cadians: the infantry chain (R21-R23) may still run when the Tank Commander spawns, and R21 gathers and
        /// moves FirstUnit(Cadians) (_near) and reads the far control. So R11's trained squad if it lives, else a Cadian squad
        /// that is neither in R21's lists nor the first one (R21 takes that one when it starts later), else any, else the first.</summary>
        private static int FistCadians()
        {
            int first = FirstUnit(IgContent.Cadians);
            var free = Units(IgContent.Cadians).FindAll(u => !_near.Contains(u) && u != _farCad);
            if (free.Contains(_newCad)) return _newCad;
            int i = free.FindIndex(u => u != first);
            return i >= 0 ? free[i] : free.Count > 0 ? free[0] : first;
        }

        private static void FistGather()
        {
            _sentinel = FirstUnit(IgContent.Sentinel);
            _fistCad = FistCadians();
            _fistAt = Pos(_tc) ?? default;
            _fistUnits.Clear();
            foreach (int u in new[] { _dorn, _sentinel, _fistCad }) if (u >= 0) _fistUnits.Add(u);
            for (int i = 0; i < _fistUnits.Count; i++)
            {
                // one at a time: a move acts on the selection
                Select(_fistUnits[i]);
                Battle.Instance.RequestMove(new Vector2D(_fistAt.X + 8f * (i - 1), _fistAt.Y - 8f), new Vector2D(1f, 0f), -1, false);
            }
            Quiet(2f);
            _fistGatherAt = _t;
            Log.LogInfo($"[M26] Armoured Fist: [{string.Join(", ", _fistUnits.ConvertAll(u => $"#{u} {Dist(Pos(u), _fistAt):F0} m"))}] sent to the Tank Commander #{_tc} " +
                        $"(gathered within {FistNear:F0} m, at most {FistWait:F0} s)");
        }

        private static bool FistGathered()
        {
            var far = _fistUnits.FindAll(u => Dist(Pos(u), Pos(_tc) ?? _fistAt) > FistNear);
            if (far.Count == 0) { Log.LogInfo($"[M26] Armoured Fist: all within {FistNear:F0} m after {_t - _fistGatherAt:F0} s"); return true; }
            string list = string.Join(", ", far.ConvertAll(u => $"#{u} {Dist(Pos(u), Pos(_tc) ?? _fistAt):F0}"));
            if (_t - _fistGatherAt >= FistWait)
            {
                Log.LogWarning($"[M26] Armoured Fist: not within {FistNear:F0} m after {FistWait:F0} s [{list}]; the reads go on without them");
                _fistUnits.RemoveAll(far.Contains);
                return true;
            }
            if (_t % 5f < 1f) Log.LogInfo($"[M26] Armoured Fist: still more than {FistNear:F0} m away [{list}]");
            return false;
        }

        /// <summary>The caster, or a unit that reached the Tank Commander.</summary>
        private static bool FistIn(int u) => u >= 0 && (u == _tc || _fistUnits.Contains(u));

        private static void FistBaselines()
        {
            foreach (int u in new[] { _tc, _dorn, _sentinel, _fistCad }) _base["armour " + u] = Armour(u);
            if (Full && _probeKeys.Contains(Gunwagon))
            {
                var at = Pos(_tc) ?? _fistAt;
                SpawnProbe(Gunwagon, new Vector2D(at.X + 25f, at.Y), id => _fistProbe = id);
            }
            Log.LogInfo($"[M26] Armoured Fist baselines: TC {_base["armour " + _tc]}, Dorn {_base["armour " + _dorn]}, Sentinel {_base["armour " + _sentinel]}, Cadians #{_fistCad} {_base["armour " + _fistCad]}");
            foreach (int u in new[] { _tc, _dorn, _sentinel }) if (u >= 0) Log.LogInfo($"[M26] Armoured Fist armour parts before: {ArmorParts(u)}; affecting buffs {BuffsOn(StatsEntity(u))}");
        }

        private static float Armour(int unit) => Stats(unit, out float a, out float _) ? a : -1f;

        private static void FistUse()
        {
            if (_fistProbe >= 0) _base["armour gunwagon"] = Armour(_fistProbe);
            var a = Ability(_tc, IgContent.AbiTankOrder);
            Expect(a.HasValue && a.Value.State == AbilityState.ReadyToExecute, $"Armoured Fist ready before the use: {a?.State}");
            Battle.Instance.RequestUseAbility(AbilityType.Buff, IgContent.AbiTankOrder, _tc, Pos(_tc) ?? default, new Vector2D(1f, 0f), false, false);
            Log.LogInfo($"[M26] Armoured Fist used by #{_tc}");
        }

        /// <summary>The game holds every armour value at 10 (Game.xml MaxArmor): a tank with armour 9 gains only 1 (run 3).</summary>
        private const float ArmourCap = 10f;

        private static void FistRead()
        {
            foreach (var (u, name) in new[] { (_dorn, "Rogal Dorn"), (_sentinel, "Sentinel"), (_tc, "Tank Commander") })
            {
                if (!FistIn(u)) { if (u >= 0) Log.LogInfo($"[M26] Armoured Fist: the {name} #{u} did not arrive; not read"); continue; }
                Log.LogInfo($"[M26] Armoured Fist armour parts during ({name}, {Dist(Pos(u), Pos(_tc) ?? _fistAt):F0} m from the Tank Commander): {ArmorParts(u)}; affecting buffs {BuffsOn(StatsEntity(u))}");
                float b = _base["armour " + u], now = Armour(u), want = Math.Min(ArmourCap, b + 2f);
                Expect(Near(now, want), $"Armoured Fist on the {name} #{u}: armour {b} -> {now} (expected {want}: +2, at most {ArmourCap})");
            }
            if (FistIn(_fistCad))
            {
                float cad = Armour(_fistCad);
                Expect(Near(cad, _base["armour " + _fistCad]), $"Armoured Fist leaves the Cadians #{_fistCad} alone (vehicles only): armour {_base["armour " + _fistCad]} -> {cad}");
            }
            else Log.LogInfo($"[M26] Armoured Fist: the Cadians #{_fistCad} did not arrive; the vehicles-only read is skipped");
            if (_fistProbe >= 0 && _base.ContainsKey("armour gunwagon"))
                ExpectI(Near(Armour(_fistProbe), _base["armour gunwagon"]), $"Armoured Fist leaves the Ork gunwagon #{_fistProbe} alone: armour {_base["armour gunwagon"]} -> {Armour(_fistProbe)}");
            var a = Ability(_tc, IgContent.AbiTankOrder);
            Expect(Used(a, IgContent.TankOrderCooldown), $"Armoured Fist used: state {a?.State}, cooldown {a?.Cooldown:F1} (Executing, or Cooldown 0..{IgContent.TankOrderCooldown})");
            ShotAt(Pos(_tc), float.NaN, "Armoured Fist");
        }

        private static void FistOver()
        {
            foreach (var (u, name) in new[] { (_dorn, "Rogal Dorn"), (_sentinel, "Sentinel"), (_tc, "Tank Commander") })
                if (FistIn(u)) Expect(Near(Armour(u), _base["armour " + u]), $"Armoured Fist over: the {name} #{u} armour {Armour(u)} (expected {_base["armour " + u]})");
            var a = Ability(_tc, IgContent.AbiTankOrder);
            Expect(a.HasValue && a.Value.State == AbilityState.Cooldown && a.Value.Cooldown > 0f && a.Value.Cooldown <= IgContent.TankOrderCooldown,
                $"Armoured Fist after its {IgContent.TankOrderDuration} s: state {a?.State}, cooldown {a?.Cooldown:F1} (Cooldown, 0..{IgContent.TankOrderCooldown})");
        }

        /// <summary>Executing, or on cooldown within (0, max]: whether the cooldown runs during the execution is not known [I].</summary>
        private static bool Used((string Id, AbilityState State, float Cooldown, bool Enabled, bool Valid)? a, float max) =>
            a.HasValue && (a.Value.State == AbilityState.Executing || (a.Value.State == AbilityState.Cooldown && a.Value.Cooldown > 0f && a.Value.Cooldown <= max));

        private static void AblativeCheck()
        {
            _dorn = FirstUnit(IgContent.RogalDorn);
            _sentinel = FirstUnit(IgContent.Sentinel);
            float dorn = Invuln(_dorn), tc = Invuln(_tc), sen = Invuln(_sentinel);
            Expect(Near(dorn, IgContent.AblativeAbs) && (_tc < 0 || Near(tc, IgContent.AblativeAbs)) && (_sentinel < 0 || Near(sen, 0f)),
                $"Ablative Plating: invulnerable save Dorn #{_dorn} {dorn:F2}, Tank Commander #{_tc} {tc:F2} (expected {IgContent.AblativeAbs}), Sentinel #{_sentinel} {sen:F2} (expected 0)");
            // the Ork side (recipe R18): a gunwagon of its own (R13's dread and R17's gunwagon die right after their own reads)
            SpawnProbe(Gunwagon, FogAt, id => _ablativeProbe = id);
        }

        private static bool Alive(int unit) => unit >= 0 && UnitOf(unit) != null;

        /// <summary>R18, the hard Ork-side read (after ProbesSettled), then the spawned control is killed (KillStep).</summary>
        private static void AblativeOrk()
        {
            int ork = _ablativeProbe;
            if (Alive(ork)) Expect(Near(Invuln(ork), 0f), $"Ablative Plating leaves the Ork vehicle #{ork} alone: invulnerable save {Invuln(ork):F2}");
            else Log.LogInfo("[M26] skipped: Ablative Plating on an Ork vehicle (its control did not show)");
        }

        // ---- R19: the Castigator ----------------------------------------------------------------------------------

        private static void CastigatorStart()
        {
            LogSlots(_dorn, "Rogal Dorn");
            var w = Slots(_dorn).Find(s => s.SlotTag == "weapon");
            Expect(w != null && w.SlotType == KingArt.BattleLib.Data.UpgradeSlotType.Loadout && OptionName(w.SlottedUpgrade) == IgContent.UpgOppressor
                   && OptionNames(w) == $"{IgContent.UpgOppressor},{IgContent.UpgCastigator}",
                $"Rogal Dorn #{_dorn} Loadout cell: {w?.SlotType}, installed {(w == null ? "-" : OptionName(w.SlottedUpgrade))}, options [{(w == null ? "" : OptionNames(w))}]");
            _base["dorns"] = Units(IgContent.RogalDorn).Count;
        }

        private static float HealthRatio(int unit)
        {
            float hp = Health(unit), max = Stats(unit, out float _, out float m) ? m : -1f;
            return max > 0f ? hp / max : -1f;
        }

        // fix1 (m26 run 1, R19/R20): the swap itself is read, not the 15-20 s upgrade window around it. Both forms have DornHp
        // (CheckCastigatorSim); UnitSystem.ReplaceVehicle 032A06C0 adds the new member with its own full health (CombatSystem.AddMember
        // 03247690, health = the new IUnitMember.MaxHealth) and never touches the unit's Health stat, which GetCurrentHealth 03243590
        // sums [V static]; so the swap should keep max health and damage. Run 1 measured 22 s of fighting and repair instead.
        private const string OppressorVehicle = IgContent.DornHull;
        /// <summary>Quiet = no slot-2 unit within SwapQuietRadius m of the Dorn (waited for at most SwapQuietWait s); the swap must
        /// happen within SwapWait s of the purchase (20 s upgrade); the damage may differ by SwapTol of the max across the two reads
        /// (about 0.4 s apart: an Enginseer repair, abi_adm_datasmith_repair AidAmount 30 per AidPeriod 0.5 s scaled by a time curve
        /// [V dump], is far inside; a heal by the swap would be the whole missing health).</summary>
        private const float SwapQuietRadius = 60f, SwapQuietWait = 30f, SwapWait = 40f, SwapTol = 0.03f, SwapLead = 4f;
        private struct HpRead { internal float T, Hp, Max; }
        private static HpRead? _swapPre, _swapPost;
        private static float _swapFrom = -1f, _swapSeenAt = -1f, _quietFrom = -1f;

        /// <summary>R19/R20: waits until no slot-2 unit is within SwapQuietRadius of the Dorn (KillRaiders and our fire clear them),
        /// at most SwapQuietWait s; then the swap is read anyway, said so in the log.</summary>
        private static bool SwapQuiet()
        {
            if (_quietFrom < 0f) _quietFrom = _t;
            var p = Pos(_dorn);
            if (!p.HasValue) { _quietFrom = -1f; return true; }   // the checks after report the missing Dorn
            var near = Units(null, Enemy).FindAll(u => Dist(Pos(u), p.Value) <= SwapQuietRadius);
            float waited = _t - _quietFrom;
            if (near.Count == 0)
            {
                Log.LogInfo($"[M26] t={_t:F0}s no Ork unit within {SwapQuietRadius:F0} m of the Rogal Dorn #{_dorn} (waited {waited:F0} s)");
                _quietFrom = -1f;
                return true;
            }
            string list = string.Join(", ", near.ConvertAll(u => $"#{u} {Dist(Pos(u), p.Value):F0} m"));
            if (waited < SwapQuietWait)
            {
                if (waited % 5f < 1f) Log.LogInfo($"[M26] Ork units within {SwapQuietRadius:F0} m of the Rogal Dorn #{_dorn}: [{list}]; waiting");
                return false;
            }
            Log.LogWarning($"[M26] Ork units still within {SwapQuietRadius:F0} m of the Rogal Dorn #{_dorn} after {SwapQuietWait:F0} s: [{list}]; the swap is read under fire");
            _quietFrom = -1f;
            return true;
        }

        private static void SwapReset()
        {
            _swapPre = _swapPost = null;
            _swapSeenAt = -1f;
            _swapFrom = _t;
            _base["dorn ratio"] = HealthRatio(_dorn);
        }

        private static HpRead ReadHp(int unit) => new HpRead { T = _t, Hp = Health(unit), Max = Stats(unit, out float _, out float m) ? m : -1f };

        /// <summary>Polled every plan step (0.2 s): the last read on the old vehicle, then the second read on the new one (the first
        /// poll that sees the new member only marks it). Health is read only from SwapLead s before the upgrade time on (seconds:
        /// 20 Castigator, 15 Oppressor, checked by ValidateCastigator): GetCurrentHealth fills a scratch list of the CombatSystem
        /// (+0x170) that the simulation thread uses too, so the main thread calls it as rarely as it can. True once read, or SwapWait
        /// s after the purchase (logged).</summary>
        private static bool SwapWatch(string from, string to, float seconds)
        {
            var m = Members(_dorn);
            string now = m.Count == 1 ? m[0] : $"{m.Count} members";
            if (now == from) { if (_t - _swapFrom >= seconds - SwapLead) _swapPre = ReadHp(_dorn); }
            else if (now == to)
            {
                if (_swapSeenAt < 0f) { _swapSeenAt = _t; return false; }
                _swapPost = ReadHp(_dorn);
                Log.LogInfo($"[M26] Rogal Dorn #{_dorn} on {to} {_swapSeenAt - _swapFrom:F1} s after the purchase");
                return true;
            }
            if (_t - _swapFrom < SwapWait) return false;
            Log.LogWarning($"[M26] Rogal Dorn #{_dorn}: still [{now}] {SwapWait:F0} s after the purchase");
            return true;
        }

        /// <summary>The swap neither heals nor damages: the same max health, and the same damage (max - health) within SwapTol of the
        /// max, between the last read on the old vehicle and the second read on the new one. A heal shows only on a damaged Dorn.</summary>
        private static void SwapHealthCheck(string to)
        {
            if (!_swapPre.HasValue || !_swapPost.HasValue)
            {
                Expect(false, $"Rogal Dorn #{_dorn}: health read across the swap to {to} (before {_swapPre.HasValue}, after {_swapPost.HasValue})");
                return;
            }
            var a = _swapPre.Value;
            var b = _swapPost.Value;
            float dmgA = a.Max - a.Hp, dmgB = b.Max - b.Hp, tol = SwapTol * Math.Max(a.Max, 1f);
            bool ok = a.Max > 0f && a.Hp > 0f && Math.Abs(b.Max - a.Max) <= 1f && Math.Abs(dmgB - dmgA) <= tol;
            Expect(ok, $"Rogal Dorn #{_dorn} across the swap to {to} (reads {b.T - a.T:F1} s apart): max health {a.Max:F0} -> {b.Max:F0}, health {a.Hp:F0} -> {b.Hp:F0} " +
                       $"(damage {dmgA:F0} -> {dmgB:F0}, tolerance {tol:F0}){(dmgA < 2f * tol ? "; nearly undamaged before: a heal by the swap would not show" : "")}");
        }

        /// <summary>Information only: the ratio over the whole purchase (combat, repair and veterancy included).</summary>
        private static void LogWindowRatio() =>
            Log.LogInfo($"[M26] Rogal Dorn #{_dorn} health ratio from the purchase to now {_base.GetValueOrDefault("dorn ratio", -1f):F3} -> {HealthRatio(_dorn):F3} (not a check)");

        private static void CastigatorCheck()
        {
            var members = Members(_dorn);
            int dorns = Units(IgContent.RogalDorn).Count;
            Expect(UnitOf(_dorn) != null && dorns == (int)_base["dorns"] && members.Count == 1 && members[0] == IgContent.CastigatorVehicle,
                $"Rogal Dorn #{_dorn} on [{string.Join(", ", members)}] (expected {IgContent.CastigatorVehicle}), the same entity, {dorns} Dorns");
            SwapHealthCheck(IgContent.CastigatorVehicle);
            LogWindowRatio();
            float armour = Armour(_dorn);
            Expect(Near(armour, 9f) || Near(armour, ArmourCap), $"Rogal Dorn #{_dorn} armour {armour} (9, or {ArmourCap} under Armoured Fist)");
            var weapons = Weapons(_dorn);
            Expect(weapons.Contains(IgContent.WpnCastigator) && !weapons.Contains("wpn_imp_rogaldorntank_castigatorgatling"),
                $"Rogal Dorn #{_dorn} weapons [{string.Join(", ", weapons)}] (the gatling clone; co-axial autocannon listed {weapons.Contains("wpn_imp_rogaldorntank_coxialautocannon")})");
            Expect(HasAbilityAny(_dorn, "abi_imp_rogaldorntank_cannon_attack"), $"Rogal Dorn #{_dorn} keeps the cannon shot");
        }

        // ---- R21: the orders ----------------------------------------------------------------------------------------

        /// <summary>R21's near squads: the Command Squad first (the caster: infantry inside its own order), then the Cadians and the
        /// Shock Troops that reached it.</summary>
        private static readonly List<int> _near = new List<int>();
        /// <summary>R21: gathered = within OrdersNear m of the Command Squad (each order reaches IgContent.OrderRadius = 30 m). Each
        /// squad gets its own spot OrderSpotGap m beside the caster, well inside OrdersNear (m26 run 1 sent the Shock Troops to 16 m,
        /// waited for 15 m and "gave up (step 2)": no order was read). The walk gets OrdersWait s (the Shock Troops come about 150 m
        /// from the power node), one re-sent move at OrdersResend s; then a WARNING and the reads go on with the squads that arrived
        /// (the caster always counts). The far control is read only when it stands at least FarMin m from the caster.</summary>
        private const float OrdersNear = 15f, OrdersWait = 75f, OrdersResend = 30f, OrderSpotGap = 7f, OrderWalk = 22f, FarMin = IgContent.OrderRadius + 10f;
        private const int OrdersSectionTries = 5;
        private static float _gatherAt = -1f, _gatherLogAt = -1f;
        private static bool _gatherResent, _farOk;
        private static int _walker = -1, _sectionTries;
        private static Vector2D _ordersAt, _ordersAway;
        private static readonly Dictionary<int, Vector2D> _spots = new Dictionary<int, Vector2D>();

        private static void OrdersGather()
        {
            _cmd = FirstUnit(IgContent.CommandSquad);
            _cad = FirstUnit(IgContent.Cadians);
            _shock = FirstUnit(IgContent.ShockTroops);
            var at = Pos(_cmd);
            if (!at.HasValue) { Needs(false, "a Command Squad position"); return; }
            _ordersAt = at.Value;
            // "away": from the Infantry Command to the caster (the squad stands at the barracks' exit); the spots lie across it, the
            // Forward! walk goes along it, so neither aims into the building
            var bar = Pos(_barracks) ?? BarracksAt;
            float dx = _ordersAt.X - bar.X, dy = _ordersAt.Y - bar.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
            _ordersAway = len > 1f ? new Vector2D(dx / len, dy / len) : new Vector2D(0f, -1f);
            _near.Clear();
            foreach (int u in new[] { _cmd, _cad, _shock }) if (u >= 0) _near.Add(u);
            PlaceSpots();
            SendToSpots(_near.FindAll(u => u != _cmd));
            Quiet(2f);
            _gatherAt = _t;
            _gatherLogAt = _t + 5f;
            _gatherResent = false;
            _farCad = -1;
            _farOk = false;
            _walker = -1;
            _sectionTries = 0;
            _cadBefore.Clear();
            _cadBefore.AddRange(Units(IgContent.Cadians));
            Spawn(IgContent.Cadians, Slot, new Vector2D(_ordersAt.X - 50f, _ordersAt.Y));   // the far control
            Log.LogInfo($"[M26] orders: near [{string.Join(", ", _near.ConvertAll(u => $"#{u} {Dist(Pos(u), _ordersAt):F0} m"))}] sent to spots {OrderSpotGap:F0} m beside the " +
                        $"Command Squad #{_cmd} at ({_ordersAt.X:F1}, {_ordersAt.Y:F1}) (gathered within {OrdersNear:F0} m, at most {OrdersWait:F0} s); a far Cadian squad spawns 50 m away");
        }

        /// <summary>Each near squad's spot (by its index in _near): OrderSpotGap m beside _ordersAt, across the "away" line.</summary>
        private static void PlaceSpots()
        {
            _spots.Clear();
            for (int i = 1; i < _near.Count; i++)
            {
                float side = i % 2 == 1 ? OrderSpotGap : -OrderSpotGap;
                _spots[_near[i]] = new Vector2D(_ordersAt.X - _ordersAway.Y * side, _ordersAt.Y + _ordersAway.X * side);
            }
        }

        /// <summary>One at a time: a move acts on the selection.</summary>
        private static void SendToSpots(List<int> units)
        {
            foreach (int u in units)
            {
                if (!_spots.TryGetValue(u, out var spot)) continue;
                Select(u);
                Battle.Instance.RequestMove(spot, new Vector2D(1f, 0f), -1, false);
            }
        }

        /// <summary>The far control by its own spawn record: the Cadian squad that was not there before OrdersGather's spawn (R11's
        /// trained squad is in _cadBefore: R21 starts after R11), wherever it stands.</summary>
        private static int FarControl()
        {
            foreach (int u in Units(IgContent.Cadians)) if (!_cadBefore.Contains(u) && u != _newCad) return u;
            return -1;
        }

        private static string Metres(float d) => d >= float.MaxValue ? "? m" : $"{d:F0} m";

        private static bool OrdersGathered()
        {
            var at = Pos(_cmd) ?? _ordersAt;
            if (_farCad < 0) _farCad = FarControl();
            var gone = _near.FindAll(u => u != _cmd && !Alive(u));
            if (gone.Count > 0)
            {
                Log.LogWarning($"[M26] orders: [{string.Join(", ", gone.ConvertAll(u => "#" + u))}] gone; the reads go on without them");
                _near.RemoveAll(gone.Contains);
            }
            var far = _near.FindAll(u => u != _cmd && Dist(Pos(u), at) > OrdersNear);
            float waited = _t - _gatherAt;
            string list = string.Join(", ", far.ConvertAll(u => $"#{u} {Metres(Dist(Pos(u), at))}"));
            if (far.Count > 0 && waited < OrdersWait)
            {
                if (!_gatherResent && waited >= OrdersResend)
                {
                    _gatherResent = true;
                    _ordersAt = at;   // the spots follow the Command Squad if it moved
                    PlaceSpots();
                    Log.LogInfo($"[M26] orders: [{list}] still more than {OrdersNear:F0} m away after {waited:F0} s; their moves are sent again (Command Squad at ({at.X:F1}, {at.Y:F1}))");
                    SendToSpots(far);
                    Quiet(1f);
                }
                else if (_t >= _gatherLogAt)
                {
                    _gatherLogAt = _t + 5f;
                    Log.LogInfo($"[M26] orders: still more than {OrdersNear:F0} m from the Command Squad #{_cmd} [{list}]");
                }
                return false;
            }
            if (_farCad < 0 && waited < 15f) return false;   // the debug spawn shows within a tick or two
            if (far.Count > 0)
            {
                Log.LogWarning($"[M26] orders: not within {OrdersNear:F0} m of the Command Squad #{_cmd} after {OrdersWait:F0} s [{list}]; the reads go on without them");
                _near.RemoveAll(far.Contains);
            }
            float fd = Dist(Pos(_farCad), at);
            _farOk = _farCad >= 0 && fd >= FarMin && fd < float.MaxValue;
            if (_farCad < 0) Log.LogWarning("[M26] orders: the far Cadian control did not show; its reads are skipped");
            else if (!_farOk) Log.LogWarning($"[M26] orders: the far control #{_farCad} stands {Metres(fd)} from the caster (at least {FarMin:F0} m wanted); its reads are skipped");
            _walker = _cad >= 0 && _cad != _cmd && _near.Contains(_cad) ? _cad : -1;
            if (_walker < 0) { int k = _near.FindIndex(u => u != _cmd); _walker = k >= 0 ? _near[k] : -1; }
            Log.LogInfo($"[M26] orders: gathered [{string.Join(", ", _near.ConvertAll(u => $"#{u} {Metres(Dist(Pos(u), at))}"))}] after {waited:F0} s; " +
                        $"far control #{_farCad} at {Metres(fd)}; Forward! walker #{_walker}");
            return true;
        }

        /// <summary>The Command Squad's section: the three orders and the Auspex skull, 4 cells (Order_Slot_5..8 [I]).</summary>
        private static bool OrdersSection()
        {
            var want = new List<string>();
            foreach (var k in IgContent.OrderKeys) want.Add(IgContent.OrderAbility(k));
            if (IgContent.AuspexReady) want.Add(IgContent.AbiAuspex);
            return SectionCheck(_cmd, "Command Squad", want);
        }

        /// <summary>OrdersSection, retried while the section is still empty; after OrdersSectionTries empty reads a FAILED, and the
        /// row goes on (the order reads below do not use the HUD), never "gave up".</summary>
        private static bool OrdersSectionStep()
        {
            if (OrdersSection()) return true;
            if (++_sectionTries < OrdersSectionTries) return false;
            Expect(false, $"Command Squad #{_cmd}: the ability section stayed empty after the selection ({OrdersSectionTries} reads)");
            return true;
        }

        private static readonly Dictionary<string, Dictionary<int, (string Id, float Rate)>> _rates = new Dictionary<string, Dictionary<int, (string, float)>>();

        /// <summary>Baselines (fire rates, incoming damage, motion speed of the near squads and the far one); for Forward! the walker
        /// starts a walk (GetCurrentSpeed reads a moving unit) OrderWalk m from the caster, away from the Infantry Command (about 23 m
        /// from its spot: still walking at the early read, 3 s later), inside the order's radius; the Command Squad selected.</summary>
        private static void OrderPrep(string key)
        {
            foreach (int u in _near) { _rates["b" + u] = FireRates(u); _base["inc " + u] = Incoming(u); _base["speed " + u] = MotionSpeed(u); }
            if (_farOk) { _rates["b" + _farCad] = FireRates(_farCad); _base["inc " + _farCad] = Incoming(_farCad); }
            if (key == "forward" && _walker >= 0)
            {
                var c = Pos(_cmd) ?? _ordersAt;
                Select(_walker);
                Battle.Instance.RequestMove(new Vector2D(c.X + _ordersAway.X * OrderWalk, c.Y + _ordersAway.Y * OrderWalk), new Vector2D(1f, 0f), -1, false);
            }
            else if (key == "forward") Log.LogWarning("[M26] Forward!: no near squad besides the Command Squad arrived; the walk reads are skipped");
            Select(_cmd);
            Quiet(3f);
        }

        private static void OrderCast(string key)
        {
            if (key == "forward") _base["walk"] = Speed(_walker);
            var a = Ability(_cmd, IgContent.OrderAbility(key));
            Expect(a.HasValue && a.Value.State == AbilityState.ReadyToExecute, $"{key} ready before the use: {a?.State}");
            Battle.Instance.RequestUseAbility(AbilityType.Buff, IgContent.OrderAbility(key), _cmd, Pos(_cmd) ?? default, new Vector2D(1f, 0f), false, false);
            Log.LogInfo($"[M26] {key} used by the Command Squad #{_cmd}; baselines: incoming [{string.Join(", ", _near.ConvertAll(u => $"#{u} {_base["inc " + u]:F3}"))}], " +
                        $"walking speed of #{_walker} {_base.GetValueOrDefault("walk", -1f):F2}");
        }

        private static void OrderRead(string key, bool early)
        {
            string when = early ? "1.5 s after the order" : "after its duration";
            var (dur, cd) = IgContent.OrderTimes[key];
            if (key == "frfsrf")
            {
                foreach (int u in _near)
                {
                    var b = _rates["b" + u];
                    var now = FireRates(u);
                    var bad = new List<string>();
                    int compared = 0;
                    foreach (var kv in now)
                    {
                        if (!b.TryGetValue(kv.Key, out var was) || was.Rate <= 0f) continue;
                        compared++;
                        float ratio = kv.Value.Rate / was.Rate, want = early ? 1f + IgContent.FrfsrfRel : 1f;
                        if (Math.Abs(ratio - want) > 0.01f) bad.Add($"{kv.Value.Id} {was.Rate:F3}->{kv.Value.Rate:F3}");
                    }
                    // at least one weapon compared: an empty or unreadable baseline must not pass
                    Expect(compared > 0 && bad.Count == 0, $"FRFSRF {when}: every ranged weapon of #{u} at x{(early ? 1f + IgContent.FrfsrfRel : 1f):F1} " +
                                                           $"({compared} of {now.Count} weapons compared{(bad.Count > 0 ? "; off: " + string.Join(", ", bad) : "")})");
                }
                if (_farOk && early)
                {
                    var b = _rates["b" + _farCad];
                    var now = FireRates(_farCad);
                    int compared = 0;
                    bool same = true;
                    foreach (var kv in now)
                    {
                        if (!b.TryGetValue(kv.Key, out var was) || was.Rate <= 0f) continue;
                        compared++;
                        if (Math.Abs(kv.Value.Rate - was.Rate) > 0.01f) same = false;
                    }
                    Expect(compared > 0 && same, $"FRFSRF leaves the far Cadians #{_farCad} ({Metres(Dist(Pos(_farCad), Pos(_cmd) ?? _ordersAt))}) alone ({compared} weapons compared)");
                }
            }
            else if (key == "takecover")
            {
                foreach (int u in _near)
                {
                    float was = _base["inc " + u], now = Incoming(u), want = early ? was * (1f + IgContent.TakeCoverRel) : was;
                    string text = $"Take Cover! {when}: #{u} incoming {was:F3} -> {now:F3} (expected {want:F3})";
                    bool ok = was > 0f && Near2(now, want);   // an unreadable baseline (-1) must not pass
                    if (_r1bPassed) Expect(ok, text); else ExpectI(ok, text + " (the reader is not validated: R1b did not pass)");
                }
                if (_farOk && early) ExpectI(_base["inc " + _farCad] > 0f && Near2(Incoming(_farCad), _base["inc " + _farCad]), $"Take Cover! leaves the far Cadians #{_farCad} alone: {Incoming(_farCad):F3}");
            }
            else if (_walker < 0) Log.LogInfo($"[M26] skipped: Forward! {when} on a walking squad (none besides the Command Squad arrived)");
            else
            {
                float speed = Speed(_walker), motion = MotionSpeed(_walker);
                Log.LogInfo($"[M26] Forward! {when}: #{_walker} speed {speed:F2} (walking before {_base.GetValueOrDefault("walk", -1f):F2}), motion speed {_base["speed " + _walker]:F2} -> {motion:F2}");
                if (early)
                {
                    ExpectI(_base["walk"] > 0f && speed > 0f && Math.Abs(speed / _base["walk"] - 1f - IgContent.ForwardRel) <= 0.1f,
                        $"Forward!: the near squad #{_walker} walks x{(_base["walk"] > 0f ? speed / _base["walk"] : 0f):F2} (expected x{1f + IgContent.ForwardRel:F1})");
                    Select(_walker);
                    var back = _spots.TryGetValue(_walker, out var spot) ? spot : Pos(_cmd) ?? _ordersAt;
                    Battle.Instance.RequestMove(back, new Vector2D(1f, 0f), -1, false);   // back to its spot
                    Select(_cmd);
                }
                else ExpectI(Math.Abs(motion - _base["speed " + _walker]) <= 0.05f, $"Forward! over: #{_walker} motion speed {motion:F2} (expected {_base["speed " + _walker]:F2})");
            }
            if (!early)
            {
                var a = Ability(_cmd, IgContent.OrderAbility(key));
                Expect(a.HasValue && a.Value.State == AbilityState.Cooldown && a.Value.Cooldown > 0f && a.Value.Cooldown <= cd, $"{key}: state {a?.State}, cooldown {a?.Cooldown:F1} after its {dur} s (Cooldown, 0..{cd})");
            }
        }

        // ---- R21b: the Commander attached --------------------------------------------------------------------------

        private static int _attachTries;
        private static string _heroModel;
        /// <summary>R21b waits at most this long for a Commander not on the field yet (560 ticks = 35 s at the HQ, plus the walk out).</summary>
        private const float HeroWait = 50f;
        private static float _heroWaitFrom = -1f;

        /// <summary>R21b's lookups, each reported on its own: the orders loaded (else skipped), the Command Squad R21 used (else the
        /// first one), the Commander that R1 queued. A Commander not on the field yet is waited for (HeroWait s) and, when the hero
        /// system says he can be bought (R1's queue refused, as in m26 run 1), queued here once; FAILED with the hero state when he
        /// never shows: R21b is part of the plan, never a silent skip.</summary>
        private static bool AttachFind()
        {
            if (!Needs(Full && IgContent.OrdersReady, "the regimental orders (R21b)")) return true;
            if (!Alive(_cmd)) _cmd = FirstUnit(IgContent.CommandSquad);
            if (_cmd < 0) { Expect(false, "R21b: a Command Squad on the field"); _stopRow = true; return true; }
            _hero = FirstUnit(IgContent.Commander);
            var slot = (BattleSlotId)Slot;
            bool spawnable = Battle.HeroSystem.IsSpawnable(slot, IgContent.Commander), downed = Battle.HeroSystem.IsHeroDowned(slot, IgContent.Commander);
            if (_hero >= 0 && !downed)
            {
                if (_heroWaitFrom >= 0f) Log.LogInfo($"[M26] R21b: the Commander #{_hero} on the field after {_t - _heroWaitFrom:F0} s");
                return true;
            }
            if (_heroWaitFrom < 0f)
            {
                // a downed Commander is waited for too (infantry next to a downed hero may revive him [I: m26 run 1 R25 saw no revive])
                _heroWaitFrom = _t;
                Log.LogWarning($"[M26] R21b: no Commander ready on the field (#{_hero}, spawnable {spawnable}, downed {downed}); " +
                               $"{(spawnable ? "queued at the HQ now" : "waiting")}, at most {HeroWait:F0} s");
                if (spawnable) { Quiet(2f); ProductionProbe.LogAndQueue(Log, Slot, IgContent.Commander); }
                return false;
            }
            if (_t - _heroWaitFrom < HeroWait) return false;
            Expect(false, $"R21b: the Commander (queued at R1) ready on the field: none {HeroWait:F0} s after the row started (#{_hero}, spawnable {spawnable}, downed {downed})");
            _stopRow = true;
            return true;
        }

        private static StepDef[] AttachSteps() => new[]
        {
            Retry(0f, AttachFind, every: 1f, tries: (int)HeroWait + 10),
            Do(() =>
            {
                var own = Members(_hero);
                _heroModel = own.Count == 1 ? own[0] : null;
                _attachTries = 0;
                _attachReadTries = 0;
                _attachReady = false;
                Select(_hero);
                Quiet(3f);
                MoveHeroTo(_cmd);
                Log.LogInfo($"[M26] attaching the Commander #{_hero} to the Command Squad #{_cmd} (move aimed at the squad)");
            }),
            Retry(3f, () =>
            {
                if (Attached(_cmd)) return true;
                if (++_attachTries >= 10) return true;   // the next step reports it
                Select(_hero);
                if (Dist(Pos(_hero), Pos(_cmd) ?? default) <= 9f && _attachTries % 2 == 0)
                    Battle.Instance.RequestUseAbility(AbilityType.MultiStep, "abi_imp_commander_attach_character", _cmd, Pos(_cmd) ?? default, new Vector2D(1f, 0f), false, false);
                else MoveHeroTo(_cmd);
                return false;
            }, every: 3f, tries: 10),
            Do(() =>
            {
                Expect(Attached(_cmd), $"the Commander #{_hero} leads the Command Squad #{_cmd}: hero members [{string.Join(", ", Members(_hero))}]");
                // the merged unit: the hero's unit holds the squad's members (M2.4)
                int caster = HasAbilityAny(_hero, IgContent.OrderAbility("frfsrf")) ? _hero : _cmd;
                Log.LogInfo($"[M26] after the attach: FRFSRF on the hero unit {HasAbilityAny(_hero, IgContent.OrderAbility("frfsrf"))}, on the squad {HasAbilityAny(_cmd, IgContent.OrderAbility("frfsrf"))}; caster #{caster}");
                _base["caster"] = caster;
                Select(caster);
                Quiet(3f);
            }),
            // FRFSRF ready on the merged unit (its R21 cooldown): an inferred reading (recipe R21b: exception check + ExpectI), so
            // this step ends by itself after AttachReadyTries reads and never gives the row up; the detach below always runs
            Retry(1f, () =>
            {
                if (!Attached(_cmd)) { _attachReady = false; return true; }   // nothing to cast from (reported above)
                int caster = (int)_base["caster"];
                var both = new List<string>();
                var main = Hud()?.UnitActionGridModule?.UpgradeModule?.MainUpgradeSection?._UpgradeSlotItems_k__BackingField;
                var second = Hud()?.UnitActionGridModule?.UpgradeModule?.SecondaryUpgradeSection?._UpgradeSlotItems_k__BackingField;
                foreach (var (name, items) in new[] { ("main", main), ("secondary", second) })
                    for (int i = 0; items != null && i < items.Count; i++)
                    {
                        string ab = items[i]?.TryCast<SingleUpgradeSlotItemViewModel>()?.AbilityIdentifier ?? items[i]?.TryCast<AbilityUpgradeSlotItemViewModel>()?.AbilityIdentifier;
                        if (!string.IsNullOrEmpty(ab)) both.Add($"{name}: {ab}");
                    }
                var a = Ability(caster, IgContent.OrderAbility("frfsrf"));
                _attachReady = a.HasValue && a.Value.State == AbilityState.ReadyToExecute;
                if (_attachReady) { Log.LogInfo($"[M26] the attached Commander's sections: [{string.Join(", ", both)}]; FRFSRF ready on #{caster}"); return true; }
                if (++_attachReadTries < AttachReadyTries) return false;
                Log.LogInfo($"[M26] the attached Commander's sections: [{string.Join(", ", both)}]; FRFSRF on #{caster}: {a?.State}");
                ExpectI(false, $"FRFSRF ready on the attached Commander's unit #{caster} within {AttachReadyTries * 2} s: state {a?.State}");
                return true;
            }, every: 2f, tries: AttachReadyTries + 5),
            // the wait above may outlast the quiet window, and the cast acts on the selection: selected again, quiet until the read is done
            Do(() => { if (_attachReady) { Select((int)_base["caster"]); Quiet(4f); } }),
            After(1f, () =>
            {
                if (!_attachReady) return;
                int caster = (int)_base["caster"];
                // m26 fix 2 (see AttachRates): the attached Command Squad first, then R21's other squads still within AttachNear
                var at = Pos(caster) ?? default;
                _attachSquads.Clear();
                _attachSquads.Add(_cmd);
                foreach (int u in _near) if (u != _cmd && u != _hero && Alive(u) && Dist(Pos(u), at) <= AttachNear) _attachSquads.Add(u);
                foreach (int u in _attachSquads) _rates["attach " + u] = FireRates(u);
                _rates["attach " + _hero] = FireRates(_hero);
                Battle.Instance.RequestUseAbility(AbilityType.Buff, IgContent.OrderAbility("frfsrf"), caster, at, new Vector2D(1f, 0f), false, false);
                Log.LogInfo($"[M26] FRFSRF cast from the merged selection #{caster}; read on [{string.Join(", ", _attachSquads.ConvertAll(u => $"#{u} {Metres(Dist(Pos(u), at))}"))}] and the Commander #{_hero}");
            }),
            After(1.5f, () =>
            {
                if (_attachReady) AttachRates((int)_base["caster"]);
                DetachIfAttached("R21b");
            }),
            After(2f, () =>
            {
                Log.LogInfo($"[M26] after the detach: hero members [{string.Join(", ", Members(_hero))}], squad #{_cmd} members [{string.Join(", ", Members(_cmd))}]");
                ExpectI(!Attached(_cmd), $"the Commander #{_hero} detached from the Command Squad #{_cmd} (R23 casts from the squad)");
            }),
        };

        private const int AttachReadyTries = 30;
        private static int _attachReadTries;
        private static bool _attachReady;
        /// <summary>R21's squads this close to the merged unit at the cast are read too (OrderRadius 30, less what they may walk).</summary>
        private const float AttachNear = IgContent.OrderRadius - 8f;
        private static readonly List<int> _attachSquads = new List<int>();

        /// <summary>R21b, 1.5 s after the cast (m26 fix 2). The recipe reads the rate "on a near squad"; run 2 read the Commander's own two
        /// weapons (0 of 2 at x1.5) while the order had run on the Command Squad (Player.log: "Add the abi_imp_order_frfsrf_skm-Buff!"
        /// right after the sound module named unit #1215 as its owner).
        /// - The Commander is a hero, no Type_Infantry; the orders are "your infantry" (Has[Type_Infantry]): his own weapons stay x1.0.
        /// - The squad's own weapons stay readable through the merge: CollectAllWeaponsBelongingToUnit (7153: 03255F10) walks the host's
        ///   weapons and keeps those with the asked source unit (+0xC0). The order reaches a weapon through the same id: its OwnerEntityId
        ///   is the source unit (WeaponModel.Init 032A9370 +0x52B), which the attach leaves alone (AttachUnit 0329CE80 moves only the
        ///   managing entity), and the attached unit stands where its host stands (Unit.UpdateResolvedSpatial 03175260) [V].</summary>
        private static void AttachRates(int caster)
        {
            var a = Ability(caster, IgContent.OrderAbility("frfsrf"));
            Expect(Used(a, IgContent.OrderTimes["frfsrf"].Cooldown), $"FRFSRF cast from the merged selection #{caster} runs: state {a?.State}, cooldown {a?.Cooldown:F1}, " +
                                                                     $"the ability's owner #{OwnerOf(AbilityType.Buff, caster, IgContent.OrderAbility("frfsrf"))} (Command Squad #{_cmd})");
            float want = 1f + IgContent.FrfsrfRel;
            foreach (int u in _attachSquads)
            {
                var (ok, all, off) = RatesAt("attach " + u, u, want);
                ExpectI(all > 0 && ok == all, $"FRFSRF from the attached Commander: {(u == _cmd ? "his Command Squad" : "the near squad")} #{u} at x{want:F1} ({ok} of {all} ranged weapons{off})");
            }
            var (same, own, moved) = RatesAt("attach " + _hero, _hero, 1f);
            ExpectI(own > 0 && same == own, $"FRFSRF is for infantry: the Commander #{_hero}'s own weapons stay at x1.0 ({same} of {own}{moved})");
        }

        /// <summary>How many of the unit's ranged weapons stand at `want` times their baseline rate: (those, all compared, the others).</summary>
        private static (int Ok, int All, string Off) RatesAt(string baseline, int unit, float want)
        {
            int ok = 0, all = 0;
            var off = new List<string>();
            var b = _rates[baseline];
            foreach (var kv in FireRates(unit))
            {
                if (!b.TryGetValue(kv.Key, out var was) || was.Rate <= 0f) continue;
                all++;
                if (Math.Abs(kv.Value.Rate / was.Rate - want) <= 0.01f) ok++;
                else off.Add($"{kv.Value.Id} {was.Rate:F3}->{kv.Value.Rate:F3}");
            }
            return (ok, all, off.Count > 0 ? "; off: " + string.Join(", ", off) : "");
        }

        /// <summary>The entity that owns the ability the game finds on this unit (its own, else an attached unit's); -1 when none.</summary>
        private static int OwnerOf(AbilityType type, int entity, string ability)
        {
            AbilityId id = AbilityId.Invalid;
            AbstractAbilityState s = null;
            return entity >= 0 && Battle.AbilitySystem.HasAbility(type, entity, ability, out id, false) && Battle.AbilitySystem.TryGetAbility(type, id, out s) && s != null ? s.OwnerEntityId : -1;
        }

        /// <summary>Detaches the Commander when he still leads the Command Squad (R21b's end; R22's start covers a step of R21b that
        /// threw and so skipped the rest of it).</summary>
        private static void DetachIfAttached(string row)
        {
            if (_hero < 0 || _cmd < 0 || !Attached(_cmd)) return;
            Battle.Instance.RequestDetachUnit(_hero);
            Log.LogInfo($"[M26] {row}: detaching the Commander #{_hero} from the Command Squad #{_cmd}");
        }

        private static bool Attached(int squad)
        {
            var hero = Members(_hero);
            var sq = Members(squad);
            return (hero.Count > 1 && sq.Count == 0) || (_heroModel != null && sq.Contains(_heroModel));   // as m24: a squad that keeps its members is not led by him
        }

        private static void MoveHeroTo(int unit)
        {
            var at = Pos(unit);
            if (at.HasValue) Battle.Instance.RequestMove(at.Value, new Vector2D(1f, 0f), unit, false);
        }

        // ---- R22: Krak -------------------------------------------------------------------------------------------

        // m26 fix 2: every Guard unit around shoots the gunwagon, and the field battery 36-43 m away (range 70) can land 154 a shell, so its
        // health alone cannot show one grenade. Run 1 "passed" on 941: about a second after the throw R14 selected Tactica Control, and its
        // quiet window (3.5 s) made the rest of the window one sample. Run 2 read 244 against 183 before, which names nobody.
        // Read is the thrower's own damage: CombatSystem.GetOutgoingAppliedDPS (7153: 03244B00) = DamageMetrics.Outgoing
        // .AppliedDamagePerSecond, what the Kasrkin applied themselves, whoever else shoots.
        // DamageModel.InternalApplyDamage (03288540 +0x353..+0x3BB) adds every applied hit to the attacker's metrics (a member counts for its
        // unit, HasDamageMetrics 03246630); FinalizeTick (03240DB0) makes it rate = rate x 15/16 - 0.01 + this tick's damage [V].
        // So the grenade is one jump of the rate, then a fall of 1/16 per tick.
        // The hit: impact 10 x 20 vs Vehicle = 200, AP 7 against the gunwagon's armour 7. The blast (2 x 20) does not add to it: a unit hit
        // directly gets no splash (ApplyAreaEffectDirectHitDamage 0324C780 +0x206 [V]; the recipe's (10 + 2) x 20 was wrong). The throw is
        // never a "miss" (SpawnProjectileBySize passes isMiss false) and its precision roll moves the impact by 4 m at most, inside the 5 m blast.
        // Ten hellguns (270 a minute each, 0.84 a shot with AP 5 vs 7) make about 38 a second: a full volley moves the rate by 14.
        private const float KrakHit = 200f, KrakJump = 120f;   // a sample is 3-4 ticks: the hit shows as 165-200; 7 ticks old it is still 127
        /// <summary>One entry per poll (0.2 s): the gunwagon's health loss, the change of the Kasrkin's own damage rate, the seconds covered.</summary>
        private static readonly List<(float Drop, float Jump, float Gap)> _krakPre = new List<(float, float, float)>(), _krakPost = new List<(float, float, float)>();
        private static float _dealtLast, _dealtPre, _sampledAt;
        private static int _dealtErrors;

        /// <summary>The damage per second the unit applied itself, to whatever target (R8, R22; a pure read, its members' hits included). It
        /// only falls between hits, so a rise is a hit. -1 if unreadable.</summary>
        private static float Dealt(int unit)
        {
            try
            {
                var m = Model(unit);
                return m == DamageModelId.Invalid ? -1f : Battle.CombatSystem.GetOutgoingAppliedDPS(m);
            }
            catch (Exception e) { if (_dealtErrors++ < 3) Log.LogWarning($"[M26] damage-dealt reader on #{unit}: {First(e)}"); return -1f; }
        }

        private static void KrakBase()
        {
            _lastHp = Hp(_krakProbe);
            _dealtLast = Dealt(_kasrkin);
            _sampledAt = _t;
        }

        private static void KrakSample(List<(float Drop, float Jump, float Gap)> to)
        {
            float hp = _lastHp, dealt = _dealtLast, at = _sampledAt;
            KrakBase();
            to.Add((hp >= 0f && _lastHp >= 0f ? hp - _lastHp : 0f, dealt >= 0f && _dealtLast >= 0f ? _dealtLast - dealt : 0f, _t - at));
        }

        private static void KrakProbe()
        {
            _kasrkin = FirstUnit(IgContent.Kasrkin);
            var at = Pos(_kasrkin);
            if (!at.HasValue || !_probeKeys.Contains(Gunwagon)) { Needs(false, "a Kasrkin position and the gunwagon probe"); return; }
            LogSlots(_kasrkin, "Kasrkin");
            var slots = Slots(_kasrkin);
            Expect(slots.Exists(s => s.SlotTag == "ability" && OptionName(s.SlottedUpgrade) == IgContent.UpgKrak), $"Kasrkin #{_kasrkin} carry the Krak slot");
            SpawnProbe(Gunwagon, new Vector2D(at.Value.X + 20f, at.Value.Y), id => _krakProbe = id);
        }

        private static bool KrakPreWindow()
        {
            if (_krakProbe < 0) { Needs(false, "the probe (it did not show)"); return true; }
            if (_windowEnd <= 0f)
            {
                _windowEnd = _t + 3f;
                _krakPre.Clear();
                KrakBase();
                _dealtPre = _dealtLast;
                return false;
            }
            KrakSample(_krakPre);
            _dealtPre = Math.Max(_dealtPre, _dealtLast);
            if (_t < _windowEnd) return false;
            _windowEnd = 0f;
            return true;
        }

        private static void KrakUse()
        {
            var a = Ability(_kasrkin, IgContent.AbiKrak);
            Expect(a.HasValue && a.Value.State == AbilityState.ReadyToExecute, $"Krak Grenades ready before the throw: {a?.State}");
            _krakPost.Clear();
            KrakBase();
            Battle.Instance.RequestUseAbility(AbilityType.MultiStep, IgContent.AbiKrak, _krakProbe, Pos(_krakProbe) ?? default, new Vector2D(1f, 0f), false, false);
            Quiet(KrakWindow + 1f);   // no other row's quiet window may stretch a sample (run 1)
            Log.LogInfo($"[M26] Krak Grenades at the gunwagon #{_krakProbe} (health {_lastHp:F0}, {Metres(Dist(Pos(_kasrkin), Pos(_krakProbe) ?? default))} away); the Kasrkin deal {_dealtLast:F1} per s");
        }

        private const float KrakWindow = 4f;   // the throw 0.2 s into its step, the flight up to 1 s

        private static bool KrakPostWindow()
        {
            if (_windowEnd <= 0f) _windowEnd = _t + KrakWindow;
            KrakSample(_krakPost);
            if (_t < _windowEnd) return false;
            _windowEnd = 0f;
            return true;
        }

        private static void KrakCheck()
        {
            var a = Ability(_kasrkin, IgContent.AbiKrak);
            Expect(Used(a, IgContent.KrakCooldown),
                $"Krak Grenades thrown: state {a?.State}, cooldown {a?.Cooldown:F1} (0..{IgContent.KrakCooldown})");
            int hit = 0;
            for (int i = 1; i < _krakPost.Count; i++) if (_krakPost[i].Jump > _krakPost[hit].Jump) hit = i;
            float jump = _krakPost.Count > 0 ? _krakPost[hit].Jump : 0f, drop = 0f, jumpPre = 0f, dropPre = 0f, gap = 0f;
            // the health and the rate are two reads beside a running simulation: the gunwagon's loss may show one sample off
            for (int i = Math.Max(0, hit - 1); i <= hit + 1 && i < _krakPost.Count; i++) drop = Math.Max(drop, _krakPost[i].Drop);
            foreach (var x in _krakPre) { jumpPre = Math.Max(jumpPre, x.Jump); dropPre = Math.Max(dropPre, x.Drop); }
            foreach (var x in _krakPost) gap = Math.Max(gap, x.Gap);
            string Samples(List<(float Drop, float Jump, float Gap)> l) => string.Join(" ", l.ConvertAll(x => $"{x.Drop:F0}/{x.Jump:F0}"));
            Log.LogInfo($"[M26] krak samples (gunwagon's loss / change of the Kasrkin's damage rate): before [{Samples(_krakPre)}], after [{Samples(_krakPost)}]; the longest sample after the throw {gap:F1} s");
            ExpectI(jump - jumpPre >= KrakJump && drop >= KrakJump, $"the krak grenade hurts the gunwagon: the Kasrkin's own damage rate jumps by {jump:F0} at sample {hit + 1} after the throw " +
                $"(at most {jumpPre:F0} before, their fire {_dealtPre:F0} per s) and the gunwagon loses {drop:F0} there (at most {dropPre:F0} before); a direct hit is {KrakHit:F0}, at least {KrakJump:F0} expected");
        }

        // ---- R23: the Auspex skull --------------------------------------------------------------------------------

        private static void AuspexStart()
        {
            _cmd = FirstUnit(IgContent.CommandSquad);
            _skullsBefore.Clear();
            _skullsBefore.AddRange(Units(IgContent.Beacon));
            var m = Model(_orkControl);
            bool seen = m != DamageModelId.Invalid && Battle.CombatSystem.HasBattleSlotVision((BattleSlotId)Slot, m);
            if (!Needs(m != DamageModelId.Invalid && !seen, $"an unseen Ork control #{_orkControl} in the fog (seen {seen})")) return;
            _base["invisible"] = Battle.CombatSystem.GetDamageModel(m)._invisibleRange;
            Select(_cmd);
            Quiet(3f);
        }

        private static void AuspexUse()
        {
            var a = Ability(_cmd, IgContent.AbiAuspex);
            Expect(a.HasValue && a.Value.State == AbilityState.ReadyToExecute, $"the Auspex skull ready before the use: {a?.State}");
            Battle.Instance.RequestUseAbility(AbilityType.MultiStep, IgContent.AbiAuspex, -1, FogAt, new Vector2D(1f, 0f), false, false);
            _base["skull at"] = _t;
            Log.LogInfo($"[M26] Auspex Servo-skull sent to ({FogAt.X}, {FogAt.Y}) by #{_cmd}; the Ork control #{_orkControl} invisible range {_base["invisible"]:F1}");
        }

        private static int _skull = -1;

        private static bool AuspexSpawned()
        {
            foreach (int u in Units(IgContent.Beacon)) if (!_skullsBefore.Contains(u)) { _skull = u; break; }
            if (_skull < 0) return false;
            Expect(true, $"one new {IgContent.Beacon} #{_skull} of slot 1 ({_t - _base["skull at"]:F1} s after the order)");
            var a = Ability(_cmd, IgContent.AbiAuspex);
            Expect(Used(a, IgContent.AuspexCooldown), $"the Auspex skull used: state {a?.State}, cooldown {a?.Cooldown:F1} (Executing, or Cooldown 0..{IgContent.AuspexCooldown})");
            return true;
        }

        private static bool AuspexVision()
        {
            var m = Model(_orkControl);
            bool seen = m != DamageModelId.Invalid && Battle.CombatSystem.HasBattleSlotVision((BattleSlotId)Slot, m);
            if (!seen && _t - _base["skull at"] < 15f) return false;
            ExpectI(seen, $"the skull reveals the Ork control #{_orkControl} at the target: vision {seen} ({_t - _base["skull at"]:F0} s after the order)");
            if (IgContent.AuspexReveal && m != DamageModelId.Invalid)
            {
                float inv = Battle.CombatSystem.GetDamageModel(m)._invisibleRange;
                ExpectI(inv <= 0f, $"the reveal strips the Ork control's stealth: invisible range {_base["invisible"]:F1} -> {inv:F1} (<= 0 while the skull lives)");
            }
            ShotAt(Pos(_skull) ?? FogAt, float.NaN, "skull");
            return true;
        }

        private static bool AuspexGone()
        {
            if (UnitOf(_skull) != null && _t - _base["skull at"] < 52f) return false;
            Expect(UnitOf(_skull) == null, $"the skull #{_skull} is gone by {_t - _base["skull at"]:F0} s ({IgContent.AuspexLife} s lifetime)");
            return true;   // the Ork control: R23's KillStep (retried; its 15 s give-up releases it to KillRaiders)
        }

        // ---- R25: the Tank Commander downed (H2) ----------------------------------------------------------------

        // R8's free lane at the base gate, empty by now. Not north of the Armoured Command: new tanks drive to its rally point there, and
        // R17 gathered the others there (run 3: a Sentinel 15 m away, then a third Rogal Dorn)
        private static readonly Vector2D TankAlone = new Vector2D(-150f, -96f);
        private static int _killTries;
        private static float _downedAt = -1f, _liveFrom = -1f, _arriveAt = -1f;
        private static int _liveTick = -1;
        private static Vector2D _downedPos;

        private static void DownedStart()
        {
            // the debug kill is an explosion over his radius (max health + 20000, AP 20000): he walks away from everything first
            Select(_tc);
            Battle.Instance.RequestMove(TankAlone, new Vector2D(1f, 0f), -1, false);
            Quiet(2f);
            _killTries = 0;
            _base["population"] = Battle.ResourceSystem.GetResource((BattleSlotId)Slot, ResourceType.Population);
            Log.LogInfo($"[M26] the Tank Commander #{_tc} moves to ({TankAlone.X:F1}, {TankAlone.Y:F1}) for the downed row; population {_base["population"]}");
        }

        private static bool DownedReady()
        {
            if (!SafeAround(_tc, out string why)) { Log.LogInfo($"[M26] t={_t:F0}s the Tank Commander is not alone yet: {why}"); return false; }
            var none = new IlList();
            Battle.Instance.RequestSelect(SelectMode.Replace, none, (BattleSlotId)Slot);   // select nothing
            _selected = -1;
            return true;
        }

        private static bool DownedKill()
        {
            if (Battle.HeroSystem.IsHeroDowned((BattleSlotId)Slot, IgContent.TankCommander)) return true;
            if (_killTries > 0 && UnitOf(_tc) == null) return true;
            if (++_killTries > 3) return true;
            if (!SafeAround(_tc, out string why)) { Log.LogWarning($"[M26] the Tank Commander kill skipped: {why}"); return false; }
            Log.LogInfo($"[M26] killing the Tank Commander #{_tc} (try {_killTries}; his invulnerable save {Invuln(_tc):F2})");
            Battle.Instance.RequestKillEntity(EntityType.Unit, _tc);
            return false;
        }

        private static bool DownedSeen()
        {
            bool downed = Battle.HeroSystem.IsHeroDowned((BattleSlotId)Slot, IgContent.TankCommander);
            if (!downed && _killTries <= 3 && _t < GiveUpAt + 50f) return false;
            Expect(downed, $"the Tank Commander is downed (a hero): IsHeroDowned {downed}");
            if (!downed) { _stopRow = true; return true; }
            int e = -1;
            Vector2D p = default;
            bool hasE = Battle.HeroSystem.TryGetDownedHeroEntityId((BattleSlotId)Slot, IgContent.TankCommander, out e);
            bool hasP = Battle.HeroSystem.TryGetDownedHeroPosition(e, out p);
            _downedPos = hasP ? p : (Pos(e) ?? TankAlone);
            _downedAt = _t;
            _liveFrom = _t;
            _liveTick = Battle.Instance.CurrentTick;
            Log.LogInfo($"[M26] downed Tank Commander #{e} at ({_downedPos.X:F1}, {_downedPos.Y:F1}) (entity {hasE}, position {hasP}); population {Battle.ResourceSystem.GetResource((BattleSlotId)Slot, ResourceType.Population)}");
            ShotAt(_downedPos, 0.3f, "downed Tank Commander");
            return true;
        }

        private static bool DownedLive()
        {
            // liveness: the simulation advances and the reads keep working for 10 s
            int units = Units(IgContent.TankCommander).Count;
            bool downed = Battle.HeroSystem.IsHeroDowned((BattleSlotId)Slot, IgContent.TankCommander);
            if (_t - _liveFrom < 10f) return false;
            int ticks = Battle.Instance.CurrentTick - _liveTick;
            Expect(ticks >= (int)(TicksPerSecond * 5f), $"the match lives on with a downed Tank Commander: {ticks} ticks in {_t - _liveFrom:F0} s, units {units}, downed {downed}");
            // fix1: the on-field revive is automatic (HeroSystem.PlanDownedHero 00848790 / IsValidReviver 00848BB0 [V static]): any
            // enabled reviver (a unit with ReviverData, registered enabled by RegisterReviver 0084BE90) of the slot or an ally, not
            // melee-bound, not retreating (order 6), within the hero's ReviveRadius (10 m, the TLS HeroData) takes him; ReviveTime
            // 5 s. No order and no vehicle-specific reviver (the UI's revive input mode 00E158A0 sends a plain Game.Move). The mode's
            // HeroReviveOption decides: without ReviveOnField the downed hero is intangible (CreateDownedHero 0084940B [V]).
            var slot = (BattleSlotId)Slot;
            HeroReviveOption opt = HeroReviveOption.None;
            bool hasOpt = false;
            // first use of these two hero reads: a failure must not end the row before its revive check (fix1 verification)
            try { hasOpt = Battle.HeroSystem.TryGetHeroReviveOption(slot, out opt); }
            catch (Exception e) { Log.LogWarning("[M26] revive option reader failed: " + First(e)); }
            _reviveOnField = !hasOpt || ((int)opt & (int)HeroReviveOption.ReviveOnField) != 0;
            // run 1 sent FirstUnit (130 m away, 28 s walk) and ended 40 s after the downing, 1 s after it arrived: the nearest squad now
            _cad = -1;
            float best = float.MaxValue;
            foreach (int u in Units(IgContent.Cadians)) { float d = Dist(Pos(u), _downedPos); if (d < best) { best = d; _cad = u; } }
            ReviverId rid = ReviverId.Invalid;
            try { _cadReviver = _cad >= 0 && Battle.HeroSystem.TryGetReviverId(_cad, out rid); }
            catch (Exception e) { _cadReviver = false; Log.LogWarning("[M26] reviver id reader failed: " + First(e)); }
            _cadRid = rid;
            Log.LogInfo($"[M26] downed Tank Commander: revive option {(hasOpt ? opt.ToString() : "none read")} (on the field {_reviveOnField}), " +
                        $"re-buy offered (IsSpawnable) {Battle.HeroSystem.IsSpawnable(slot, IgContent.TankCommander)}");
            if (_cad < 0) { Expect(false, "a Cadian squad on the field to revive the Tank Commander"); _stopRow = true; return true; }
            ExpectI(_cadReviver, $"the Cadians #{_cad} are a registered reviver (TryGetReviverId; vanilla Cadians carry ReviverData and the clone keeps it): {_cadReviver}");
            Select(_cad);
            Battle.Instance.RequestMove(_downedPos, new Vector2D(1f, 0f), -1, false);
            Quiet(2f);
            _arriveAt = -1f;
            _sentAt = _t;
            Log.LogInfo($"[M26] Cadians #{_cad} ({best:F0} m away) sent to revive the Tank Commander (within {ReviveNear:F0} m; at most {ReviveWalk:F0} s walk, then {ReviveStand:F0} s)");
            return true;
        }

        /// <summary>R25: the walk may take ReviveWalk s; once the Cadians are within ReviveNear m (the TLS HeroData ReviveRadius) the
        /// revive (ReviveTime 5 s) gets ReviveStand s.</summary>
        private const float ReviveNear = 10f, ReviveWalk = 60f, ReviveStand = 15f;
        private static float _sentAt = -1f;
        private static bool _reviveOnField = true, _cadReviver;
        private static ReviverId _cadRid = ReviverId.Invalid;

        private static bool DownedRevive()
        {
            var slot = (BattleSlotId)Slot;
            bool downed = Battle.HeroSystem.IsHeroDowned(slot, IgContent.TankCommander);
            float d = Dist(Pos(_cad), _downedPos);
            if (_arriveAt < 0f && d <= ReviveNear) { _arriveAt = _t; Log.LogInfo($"[M26] t={_t:F0}s the Cadians #{_cad} within {d:F0} m of the downed Tank Commander after {_t - _sentAt:F0} s"); }
            bool reviving = false;
            if (_cadReviver) { try { reviving = Battle.HeroSystem.IsReviving(_cadRid); } catch (Exception) { _cadReviver = false; } }
            if (downed)
            {
                bool walking = _arriveAt < 0f && _t - _sentAt < ReviveWalk, standing = _arriveAt >= 0f && _t - _arriveAt < ReviveStand;
                if (walking || standing)
                {
                    if (_t % 5f < 1f) Log.LogInfo($"[M26] t={_t:F0}s Tank Commander downed; the Cadians #{_cad} {d:F0} m away, reviving {reviving}");
                    return false;
                }
            }
            string arrived = _arriveAt < 0f ? $"never within {ReviveNear:F0} m ({d:F0} m after {_t - _sentAt:F0} s)" : $"within {ReviveNear:F0} m after {_arriveAt - _sentAt:F0} s";
            if (!_reviveOnField)
                // the mode revives heroes only in a structure: no field revive for any hero (a mode rule, not ours)
                Expect(downed, $"on-field revive is off in this mode: the Tank Commander stays downed beside the Cadians: downed {downed} (Cadians {arrived})");
            else if (_arriveAt < 0f && downed)
                // the walk failed (blocked or fighting): the revive itself was never tried
                ExpectI(false, $"the Cadians #{_cad} reach the downed Tank Commander: {arrived}; downed {downed}");
            else
                Expect(!downed, $"the Cadians #{_cad} revive the Tank Commander on the field: downed {downed} (Cadians {arrived}" +
                                $"{(downed ? $", {_t - _arriveAt:F0} s standing there, reviving {reviving}, registered reviver {_cadReviver}" : $", revived by t={_t:F0}s")})");
            // no cleanup revive: HeroSystem.InstantlyReviveDownedHero (0084A940) changes the hero pools and spawns the unit directly,
            // not through the battle's command queue, and the plan runs on the main thread beside the simulation thread. No later
            // row needs him (R26 ran before, R27 reads the clock and the heartbeat).
            if (downed) Log.LogInfo("[M26] the Tank Commander is left downed (no cleanup revive)");
            else Log.LogInfo($"[M26] the Tank Commander revived: units {Units(IgContent.TankCommander).Count}, downed {downed}");
            Log.LogInfo($"[M26] population after the downed row: {Battle.ResourceSystem.GetResource(slot, ResourceType.Population)} (before {_base["population"]}; K23)");
            return true;
        }

        // ---- R26, R27 -----------------------------------------------------------------------------------------

        private static void Isolation()
        {
            SlotTwoClean("at the end");
            string now = VanillaReads(check: false);
            Expect(_vanilla != null && now == _vanilla, _vanilla == now ? "vanilla reads unchanged since the setup" : $"vanilla reads changed: {_vanilla} -> {now}");
            foreach (var (key, ours) in new[]
                     {
                         ("res_spm_tank_invulsave_1_name", IgContent.ResAblative + "_name"), ("res_spm_conquerspeed_1_name", IgContent.ResObservers + "_name"),
                         ("tooltip_abi_spm_phoboscptuniq_snipershot_title", "tooltip_" + IgContent.AbiAimedShot + "_title"),
                     })
            {
                string v = IgText.Localize(key), o = IgText.Localize(ours);
                Expect(v != key && v != o, $"vanilla '{key}' reads its own text '{v}' (ours '{ours}' reads '{o}')");
            }
            int orkHqs = OrkHqs();
            Expect(orkHqs >= 1 && !Battle.OutcomeSystem.GameIsEnding, $"the Ork HQ stands ({orkHqs}) and the match goes on");
            Expect(SkirmishScriptingOutcome.IsHeadquarter(_hq), $"the Regimental Command #{_hq} is still a headquarters");
        }

        private static void End()
        {
            var open = _side.FindAll(s => !s.Done && s.Started);
            if (open.Count > 0) Log.LogWarning($"[M26] side chains still running at the end (t={_t:F0}s): [{string.Join(", ", open.ConvertAll(s => s.Name))}]");
            var never = _side.FindAll(s => !s.Started);
            if (never.Count > 0) Log.LogInfo($"[M26] side chains never triggered: [{string.Join(", ", never.ConvertAll(s => s.Name))}]");
            Expect(_beats > 0, $"heartbeat: {_beats} samples, at least {(_beats > 0 ? _minBeat : 0)} ticks per sample (16 needed)");
            Finish();
        }

        // ---- SafeKill (final recipe §15.5) ------------------------------------------------------------------------

        /// <summary>True when no Guard unit or structure (except the victim) is within the victim's radius + 10 m and our HQ is farther
        /// than 40 m: the debug kill is an explosion over the victim's radius (max health + 20000, AP 20000 [V 030BC370]).</summary>
        private static bool SafeAround(int victim, out string why)
        {
            why = "";
            Vector2D p = default;
            float r = 5f;
            if (!Battle.SpatialSystem.TryGetPositionAndRadius(victim, out p, out r)) { var q = Pos(victim); if (!q.HasValue) { why = "no position"; return false; } p = q.Value; r = 5f; }
            if (Dist(Pos(_hq), p) <= 40f) { why = $"{Dist(Pos(_hq), p):F0} m from our HQ"; return false; }
            foreach (int u in Units(null))
                if (u != victim && Dist(Pos(u), p) <= r + 10f) { why = $"Guard unit #{u} {Dist(Pos(u), p):F0} m away (radius {r:F1})"; return false; }
            var ids = new IlList();
            Battle.StructureSystem.GetBattleSlotStructuresEntityIds((BattleSlotId)Slot, ids);
            for (int i = 0; i < ids.Count; i++)
                if (Dist(Pos(ids[i]), p) <= r + 10f) { why = $"Guard structure #{ids[i]} {Dist(Pos(ids[i]), p):F0} m away (radius {r:F1})"; return false; }
            return true;
        }

        private static readonly Dictionary<int, float> _killWait = new Dictionary<int, float>();

        private const float KillGiveUp = 15f;   // KillStep retries 20 times once a second: past this

        /// <summary>Kills an Ork probe only when SafeAround; else waits (our fire usually finishes it) and gives up after KillGiveUp s,
        /// logged. True when done (killed, gone or given up). Rows call it through KillStep.</summary>
        private static bool SafeKill(int probe, string what)
        {
            if (probe < 0 || UnitOf(probe) == null) { _probes.Remove(probe); return true; }
            if (!_killWait.ContainsKey(probe)) _killWait[probe] = _t;
            if (SafeAround(probe, out string why))
            {
                Battle.Instance.RequestKillEntity(EntityType.Unit, probe);
                Log.LogInfo($"[M26] killing {what} #{probe}");
                _probes.Remove(probe);
                return true;
            }
            if (_t - _killWait[probe] < KillGiveUp) return false;
            Log.LogInfo($"[M26] skipped: killing {what} #{probe} ({why}); left to our fire");
            _probes.Remove(probe);
            return true;
        }

        // ---- payments (m23's) ----------------------------------------------------------------------------------

        private static void Snapshot()
        {
            var b = _current ?? throw new InvalidOperationException("Snapshot outside a sequence");
            var rs = Battle.ResourceSystem;
            var slot = (BattleSlotId)Slot;
            b.BaseReq = rs.GetResource(slot, ResourceType.Requisition);
            b.BasePow = rs.GetResource(slot, ResourceType.Power);
            b.BaseCp = Cp();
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

        private static float Cp() => Battle.ResourceSystem.GetResource((BattleSlotId)Slot, ResourceType.CommandPoints);

        // ---- stratagems (m24's) --------------------------------------------------------------------------------

        /// <summary>What the HUD button sends (m23's Trigger): global, ground or construction; the list fallback adds the
        /// non-blittable struct through IList.Add.</summary>
        private static void Trigger(string id, Vector2D? at, Vector2D dir, string structure = "")
        {
            var info = new KingArt.BattleLib.Stratagem.StratagemTargetInputInfo(-1, at ?? Vector2D.Void, at.HasValue ? dir : Vector2D.Void, structure ?? "");
            var game = Hud()?.StratagemModule?.Game ?? Svc.Get<KingArt.GameLib.Game>();
            string path = "Game.TriggerStratagem";
            if (game != null) game.TriggerStratagem((BattleSlotId)Slot, id, info, false, false);
            else
            {
                var l = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Stratagem.StratagemTargetInputInfo>();
                l.System_Collections_IList_Add(info);
                Battle.Instance.RequestTriggerStratagem((BattleSlotId)Slot, id, l, false, false);
                path = "Battle.RequestTriggerStratagem";
            }
            Log.LogInfo($"[M26] trigger {id} at {(at.HasValue ? $"({at.Value.X:F1}, {at.Value.Y:F1})" : "-")} via {path}; CP {Cp():F2}");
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
                    Log.LogInfo($"[M26] IgHud holds no context menu; the InGameHud view model {(hud == null ? "is not there either" : "is used")}");
                }
                return hud?.SelectedEntityContextMenu;
            }
            catch (Exception e)
            {
                Log.LogWarning("[M26] no InGameHud view model: " + e.Message);
                return null;
            }
        }

        /// <summary>The HUD production cards of the selected building: (id, image, title, input action, locked); padding = empty cells.</summary>
        private static List<(string Id, string Icon, string Title, string Action, bool Locked)> Cards(out int padding)
        {
            var r = new List<(string, string, string, string, bool)>();
            padding = 0;
            var units = Hud()?.ProductionModule?.ProductionUnits;
            var sb = new StringBuilder("[M26] production cards:");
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
            var m = Model(entity);
            return m == DamageModelId.Invalid ? -1f : Battle.CombatSystem.GetCurrentHealth(m, UnitAttachmentTargeting.Both);
        }

        private static int FirstMember(int unit)
        {
            var u = UnitOf(unit);
            return u != null && u.MemberCount > 0 ? u.GetMemberEntityId(0) : unit;
        }

        private static List<string> Members(int unit)
        {
            var r = new List<string>();
            var u = UnitOf(unit);
            for (int i = 0; u != null && i < u.MemberCount; i++)
            {
                int e = -1;
                EntityType type = default;
                string ident = null;
                if (Battle.UnitSystem.TryGetMemberInfo(unit, i, out e, out type, out ident)) r.Add(ident);
            }
            return r;
        }

        private static List<string> Weapons(int unit)
        {
            var l = new Il2CppSystem.Collections.Generic.List<WeaponModel>();
            if (unit >= 0) Battle.CombatSystem.CollectAllWeaponsBelongingToUnit(unit, l, Battle.UnitSystem);
            var r = new List<string>();
            for (int i = 0; i < l.Count; i++) r.Add(l[i]?.Identifier ?? "");
            return r;
        }

        private static string OptionName(UpgradeOptionId o) => o == UpgradeOptionId.Invalid ? "-" : Battle.UpgradeSystem.GetUpgradeOption((BattleSlotId)Slot, o)?.Identifier ?? "?";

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
            var sb = new StringBuilder($"[M26] {what} #{entity} slots:");
            foreach (var s in Slots(entity))
                sb.Append($" [{s.Id} {s.SlotTag} {s.SlotType} {s.SlotState} {OptionName(s.SlottedUpgrade)} opts {OptionNames(s)}]");
            Log.LogInfo(sb.ToString());
        }

        /// <summary>Start into a Free slot offering the upgrade, or Replace in the Installed slot holding `replacing` (m23's Buy).
        /// False while that slot is still Upgrading (retried). Opens the quiet window.</summary>
        private static bool Buy(int entity, string upgrade, string replacing = null)
        {
            var bs = (BattleSlotId)Slot;
            if (entity < 0) { Expect(false, $"a unit on the field to buy {upgrade} for"); _stopRow = true; return true; }
            UpgradeOptionId o = UpgradeOptionId.Invalid, old = UpgradeOptionId.Invalid;
            if (!Battle.UpgradeSystem.TryGetUpgradeOptionId(bs, upgrade, out o)) { Expect(false, $"slot 1 offers {upgrade}"); _stopRow = true; return true; }
            if (replacing != null && !Battle.UpgradeSystem.TryGetUpgradeOptionId(bs, replacing, out old)) { Expect(false, $"slot 1 offers {replacing}"); _stopRow = true; return true; }
            foreach (var s in Slots(entity))
            {
                if (s.UpgradeOptions == null || !s.UpgradeOptions.Contains(o)) continue;   // an enum list: generic Contains is fine
                if (replacing == null)
                {
                    if (s.SlotState != UpgradeSlotState.Free) continue;
                    Snapshot();
                    Quiet();
                    Battle.Instance.RequestStartUpgrade(entity, bs, o, s.Id);
                }
                else
                {
                    if (s.SlottedUpgrade != old) continue;
                    if (s.SlotState != UpgradeSlotState.Installed) { Log.LogInfo($"[M26] #{entity}: {replacing} still {s.SlotState}; retrying"); return false; }
                    Snapshot();
                    Quiet();
                    Battle.Instance.RequestReplaceUpgrade(entity, bs, o, s.Id);
                }
                Log.LogInfo($"[M26] {(replacing != null ? "replace " + replacing + " by" : "start")} {upgrade} on #{entity} (slot id {s.Id}, {s.SlotTag}, {s.SlotType})");
                return true;
            }
            Expect(false, $"#{entity} has a slot for {upgrade}{(replacing != null ? " holding " + replacing : " that is free")}");
            _stopRow = true;
            return true;
        }

        /// <summary>Armour and max health (structures: StructureSystem.GetMaxHealth, m25 fix1; units: GetMaxHealthWithCurrentMembers).</summary>
        private static bool Stats(int unit, out float armour, out float maxHealth)
        {
            armour = maxHealth = -1f;
            if (unit < 0) return false;
            var model = Model(unit);
            if (model == DamageModelId.Invalid) return false;
            var combat = Battle.CombatSystem;
            armour = combat.GetArmor(model);
            StructureId st = StructureId.Invalid;
            maxHealth = Battle.StructureSystem.IsStructure(unit, out st) ? Battle.StructureSystem.GetMaxHealth(st) : combat.GetMaxHealthWithCurrentMembers(model);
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
            Log.LogInfo($"[M26] spawning {unit} for slot {slot} at ({at.X:F1}, {at.Y:F1})");
        }

        private sealed class PendingProbe
        {
            internal string Unit;
            internal Vector2D Where;
            internal List<int> Before;
            internal Action<int> Assign;
            internal float At;
        }

        private static readonly List<PendingProbe> _pending = new List<PendingProbe>();
        /// <summary>Every unit ever taken for a probe: two pending spawns of one type never take the same unit.</summary>
        private static readonly HashSet<int> _claimed = new HashSet<int>();

        /// <summary>A squad of the Ork AI's own as the control of a slot-wide effect (R1b, R4): read only, wherever it stands, so nothing
        /// has to be spawned, protected and killed. Run 2 spawned one at FogAt for R1b, never killed it, and it reached our base.</summary>
        private static int OrkSquad()
        {
            var l = Units(OrkProbe, Enemy);
            return l.Count > 0 ? l[0] : -1;
        }

        /// <summary>An inferred check that an effect of ours leaves an Ork control alone. Without a living control or a baseline it is skipped
        /// (logged), never passed: run 2 passed Forward Observers on "the Ork control #-1".</summary>
        private static void ExpectControl(int ork, float was, float now, float tolerance, string what)
        {
            string text = $"{what} the Ork control #{ork} alone: {was:F3} -> {now:F3}";
            if (!Alive(ork) || was < 0f) Log.LogInfo($"[M26] skipped: {text} (no living control with a baseline)");
            else ExpectI(Math.Abs(now - was) <= tolerance, text);
        }

        /// <summary>Spawns an Ork probe for slot 2 (registry-checked at R0); assign gets -1 now and the entity once it shows
        /// (ProbesSettled), or stays -1 when it does not within 6 s.</summary>
        private static void SpawnProbe(string unit, Vector2D at, Action<int> assign)
        {
            assign(-1);
            if (!_probeKeys.Contains(unit)) { Log.LogInfo($"[M26] skipped: probe {unit} (not registered)"); return; }
            _pending.Add(new PendingProbe { Unit = unit, Where = at, Before = Units(unit, Enemy), Assign = assign, At = _t });
            Spawn(unit, Enemy, at);
        }

        /// <summary>True when no probe spawn is pending (each found, or given up after 6 s, logged).</summary>
        private static bool ProbesSettled()
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                var p = _pending[i];
                // the nearest new unit of its type: the Ork AI trains the same types at its own base, 320 m from FogAt; FogAt itself is not
                // walkable, a unit asked for there shows up 61-65 m away [V runs 1, 2]
                int found = -1;
                float near = 100f;
                foreach (int u in Units(p.Unit, Enemy))
                {
                    float d = p.Before.Contains(u) || _claimed.Contains(u) ? float.MaxValue : Dist(Pos(u), p.Where);
                    if (d < near) { near = d; found = u; }
                }
                if (found >= 0)
                {
                    _claimed.Add(found);
                    _probes[found] = _t + ProbeHold;
                    p.Assign(found);
                    var at = Pos(found) ?? default;
                    Log.LogInfo($"[M26] probe {p.Unit} #{found} at ({at.X:F1}, {at.Y:F1})");
                    _pending.RemoveAt(i);
                }
                else if (_t - p.At > 6f)
                {
                    Log.LogWarning($"[M26] probe {p.Unit} did not show within 6 s; its reads are skipped");
                    _pending.RemoveAt(i);
                }
            }
            return _pending.Count == 0;
        }

        /// <summary>Once a second: a probe whose row stopped before its kill (a step threw, an event never came) is killed when its time is
        /// up, wherever it stands; a dead one is forgotten.</summary>
        private static void ReapProbes()
        {
            foreach (int p in new List<int>(_probes.Keys))
            {
                if (!Alive(p)) { _probes.Remove(p); continue; }
                if (_t < _probes[p]) continue;
                if (!_killWait.ContainsKey(p)) Log.LogWarning($"[M26] t={_t:F0}s probe #{p} ({UnitOf(p)?.Identifier}) was left behind by its row for {ProbeHold:F0} s");
                SafeKill(p, "the probe left behind,");
            }
        }

        private static KData.UIEntityData UiOf(KData.UnitData u)
        {
            var l = u?.UnitySystemData?._list;
            for (int i = 0; l != null && i < l.Count; i++) { var x = l[i]?.TryCast<KData.UIEntityData>(); if (x != null) return x; }
            return null;
        }

        // ---- research --------------------------------------------------------------------------------------------

        private static bool Researched(string id) => Battle.ResearchSystem.IsResearched((BattleSlotId)Slot, id);

        private static void StartResearch(int building, string id)
        {
            var slot = (BattleSlotId)Slot;
            var rs = Battle.ResearchSystem;
            var option = rs.GetResearchOptionId(slot, id);
            Log.LogInfo($"[M26] requesting {id} at #{building} (option {(int)option}, can be researched {rs.CanBeResearched(slot, id)})");
            Battle.Instance.RequestStartResearch(building, slot, option);
        }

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

        private static int FirstStructure(string identifier)
        {
            var s = Structures(identifier);
            return s.Count > 0 ? s[0].Id : -1;
        }

        private static int NearStructure(string identifier, params Vector2D[] at)
        {
            foreach (var s in Structures(identifier)) foreach (var p in at) if (Dist(s.At, p) <= 15f) return s.Id;
            return -1;
        }

        private static StructurePhase Phase(int entity)
        {
            StructureId st = StructureId.Invalid;
            return entity >= 0 && Battle.StructureSystem.IsStructure(entity, out st) ? Battle.StructureSystem.GetCurrentPhase(st) : (StructurePhase)(-1);
        }

        private static bool Finished(int entity) => entity >= 0 && Phase(entity) == StructurePhase.FinishedStructure;

        /// <summary>Remembers the first Guard building of each kind the slot gets near its plot; a destroyed one is looked up again
        /// (WatchSites places a lost site anew).</summary>
        private static void FindBuildings()
        {
            if (Missing(_barracks)) _barracks = NearStructure(IgContent.Barracks, BarracksAt);
            if (Missing(_tactica)) _tactica = FirstStructure(IgContent.TacticaControl);
            if (Missing(_mech)) _mech = FirstStructure(IgContent.MechCommand);
            if (Missing(_arm)) _arm = FirstStructure(IgContent.ArmCommand);
            if (_cmd < 0) _cmd = FirstUnit(IgContent.CommandSquad);
            if (_kasrkin < 0) _kasrkin = FirstUnit(IgContent.Kasrkin);
            ProbesSettled();
            ReapProbes();
        }

        private static bool Missing(int structure) => (int)Phase(structure) < 0;

        private static void LogBuild()
        {
            var slot = (BattleSlotId)Slot;
            var ss = Battle.StructureSystem;
            var ids = new IlList();
            ss.GetBattleSlotStructuresEntityIds(slot, ids);
            var sb = new StringBuilder($"[M26] t={_t:F0}s buildings:");
            for (int i = 0; i < ids.Count; i++)
            {
                StructureId st = StructureId.Invalid;
                if (ss.IsStructure(ids[i], out st)) sb.Append($" {ss.GetIdentifier(st)}#{ids[i]}({ss.GetCurrentPhase(st)})");
            }
            foreach (int e in Units(IgContent.Enginseer)) sb.Append($" | Enginseer #{e} {Doing(e)}");
            var rs = Battle.ResourceSystem;
            sb.Append($" | requisition {rs.GetResource(slot, ResourceType.Requisition):F0}, power {rs.GetResource(slot, ResourceType.Power):F0}, CP {Cp():F1}");
            sb.Append($" | researched [{string.Join(", ", new List<string>(IgContent.Research26Seconds.Keys).FindAll(Researched))}]");
            Log.LogInfo(sb.ToString());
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
            Log.LogInfo($"[M26] placing {option} at ({at.X:F1}, {at.Y:F1}), queued {queued}; requisition {rs.GetResource(slot, ResourceType.Requisition):F0}, power {rs.GetResource(slot, ResourceType.Power):F0}");
            Battle.Instance.RequestStartConstruction(slot, id, at, 0f, queued);
        }

        // ---- the Enginseers and their sites (m26 fix 2) ----------------------------------------------------------------

        /// <summary>A building the plan has ordered, until it is finished.</summary>
        private sealed class Site
        {
            internal string What, Option, Structure;
            internal Vector2D[] Plots;
            internal int Plot, Entity = -1, Builder, Orders;
            internal float PlacedAt, LifeAt, SaidAt = -100f, Progress;
            internal Vector2D? BuilderAt;
        }

        private static readonly List<Site> _sites = new List<Site>();
        private static readonly Dictionary<int, Vector2D?> _enginseersAt = new Dictionary<int, Vector2D?>();
        /// <summary>WatchSites' sequence.</summary>
        private static Seq _watch;
        /// <summary>What the plan selected last, and what WatchSites has to select again after its own order.</summary>
        private static int _selected = -1, _reselect = -1;
        private static float _trainAt = -1f;
        private static int _watchErrors;
        /// <summary>A placed building shows up within ShowAfter s; a site shows a sign of life (progress, or its builder on the way) at
        /// least every StallAfter s. A build row waits BuilderTries s for a free Enginseer; after MaxOrders further orders a site is
        /// given up (the row that waits for the building then reports it).</summary>
        private const float ShowAfter = 10f, StallAfter = 8f;
        private const int BuilderTries = 60, MaxOrders = 10;

        /// <summary>First step of a building, retried while nobody is free: the planned Enginseer when he lives and has no open site, else
        /// the nearest free one (a WARNING). Selects him and opens the quiet window. Nothing else may be selected in the step of the
        /// construction request or before the next tick: its action keeps a reference to the live selection list and reads it when it
        /// runs (OrderConstructStructureAction 0326D440, 0326D680 and Execute 0326D7D0 [V 7153]; a move copies the list).</summary>
        private static bool TakeBuilder(ref int planned, string name, Vector2D at)
        {
            int want = planned;
            int e = Alive(want) && !Busy(want) ? want : FreeEnginseer(at);
            if (e < 0) return false;
            if (e != want) Log.LogWarning($"[M26] t={_t:F0}s Enginseer {name} #{want} is {(Alive(want) ? "busy" : "gone")}; #{e} builds instead");
            planned = e;
            Select(e);
            Quiet(2.5f);
            return true;
        }

        /// <summary>Places a building with the selected Enginseer and hands it to WatchSites. More plots: tried in turn when one is
        /// refused.</summary>
        private static void Build(string what, string option, string structure, int builder, params Vector2D[] plots)
        {
            Construct(option, plots[0], false);
            Quiet(2.5f);   // until the row has read the payment, a long frame included: WatchSites may buy an Enginseer
            _sites.Add(new Site { What = what, Option = option, Structure = structure, Plots = plots, Builder = builder, PlacedAt = _t, LifeAt = _t });
        }

        /// <summary>The builder of an open site (other than `mine`).</summary>
        private static bool Busy(int enginseer, Site mine = null) =>
            _sites.Exists(s => s != mine && s.Builder == enginseer && !Finished(s.Entity));

        /// <summary>The nearest living Enginseer without an open site; the builder who stalled at `mine` only when nobody else is free;
        /// -1 when none is.</summary>
        private static int FreeEnginseer(Vector2D at, Site mine = null)
        {
            int best = -1, stalled = -1;
            float near = float.MaxValue;
            foreach (int e in Units(IgContent.Enginseer))
            {
                if (Busy(e, mine)) continue;
                if (mine != null && e == mine.Builder) { stalled = e; continue; }
                float d = Dist(Pos(e), at);
                if (d < near) { near = d; best = e; }
            }
            return best >= 0 ? best : stalled;
        }

        /// <summary>Once a second, outside the quiet windows of the rows; never ends by itself. A site gets points only from the Enginseer
        /// registered on it (ConstructorSystem.AdvanceState 00859DA0 +0xDC -> SetPointsToAddNextTick; our sites gain none by
        /// themselves). When he dies or gets another order the site keeps its phase and progress for ever (HandleUnitRemoved
        /// 00857320, HandleOrderChanged 00856F50): run 2's Armoured Command, and with it R15 to R20 and R25. Another Enginseer goes on
        /// with Battle.RequestContinueConstruction, the command the HUD sends for a right click on a site
        /// (ConstructionSiteInputMode 006D7230): a construct order for the existing ghost or site. One works at a time; a second one
        /// waits there and takes over by itself (UnitSystem.TryToSwitchToConstructorSystem 03298EC0) [V 7153].</summary>
        private static bool WatchSites()
        {
            try
            {
                if (_reselect >= 0 && (Alive(_reselect) || !Missing(_reselect))) Select(_reselect);
                _reselect = -1;
                if (NoteEnginseers()) return false;
                foreach (var s in _sites.ToArray()) if (WatchSite(s)) break;   // one order a second
            }
            catch (Exception e) { if (_watchErrors++ < 5) Log.LogWarning($"[M26] t={_t:F0}s site watch: {First(e)}"); }
            return false;
        }

        /// <summary>Reports a lost Enginseer with the Ork units around the place he was last seen at, and trains one at the HQ (10 s, 90
        /// requisition) while fewer than two live and the plan still has something to build. True when it ordered one.</summary>
        private static bool NoteEnginseers()
        {
            var alive = Units(IgContent.Enginseer);
            foreach (int e in new List<int>(_enginseersAt.Keys))
            {
                if (Alive(e)) continue;
                var at = _enginseersAt[e] ?? default;
                _enginseersAt.Remove(e);
                var near = Units(null, Enemy).FindAll(u => Dist(Pos(u), at) <= BuilderRadius);
                Log.LogWarning($"[M26] t={_t:F0}s Enginseer #{e} lost near ({at.X:F1}, {at.Y:F1}); Ork units within {BuilderRadius:F0} m: " +
                               $"[{string.Join(", ", near.ConvertAll(u => $"#{u} {UnitOf(u)?.Identifier} {Dist(Pos(u), at):F0} m"))}]");
            }
            foreach (int e in alive) _enginseersAt[e] = Pos(e);
            if (alive.Count >= 2 || _hq < 0 || _t < _trainAt || (Finished(_arm) && _sites.Count == 0)) return false;
            _trainAt = _t + 60f;   // one at a time, behind what the HQ trains now; asked again when he has not come by then
            Quiet(2f);             // paid before another row takes its payment baseline
            Log.LogWarning($"[M26] t={_t:F0}s {alive.Count} Enginseer(s) left; training one at the Regimental Command #{_hq}");
            ProductionProbe.LogAndQueueAt(Log, Slot, _hq, IgContent.Enginseer);
            return true;
        }

        /// <summary>One look at a site; true when it gave an order.</summary>
        private static bool WatchSite(Site s)
        {
            if (s.Entity < 0) s.Entity = FirstStructure(s.Structure);   // the plan builds one of each kind
            StructureId st = StructureId.Invalid;
            bool there = s.Entity >= 0 && Battle.StructureSystem.IsStructure(s.Entity, out st);
            string why = null;
            if (!there)
            {
                if (s.Entity < 0 && _t - s.PlacedAt < ShowAfter) return false;
                why = s.Entity < 0 ? $"not on the field {_t - s.PlacedAt:F0} s after its order" : "destroyed";
            }
            else
            {
                var phase = Battle.StructureSystem.GetCurrentPhase(st);
                if (phase == StructurePhase.FinishedStructure)
                {
                    Log.LogInfo($"[M26] t={_t:F0}s {s.What} #{s.Entity} finished {_t - s.PlacedAt:F0} s after its order (last builder #{s.Builder}, {s.Orders} further order(s))");
                    _sites.Remove(s);
                    return false;
                }
                float p = phase == StructurePhase.ConstructionSite ? Battle.StructureSystem.GetPhaseProgressNormalized(st) : 0f;
                foreach (int e in Units(IgContent.Enginseer))
                {
                    StructureId on = StructureId.Invalid;
                    if (Battle.ConstructorSystem.TryGetStructureUnderConstruction(e, out on) && on == st) s.Builder = e;
                }
                var at = Pos(s.Builder);
                bool walks = Ordered(s.Builder, s.Entity) && (!s.BuilderAt.HasValue || Dist(at, s.BuilderAt.Value) > 0.5f);
                if (p > s.Progress || walks) s.LifeAt = _t;
                s.Progress = p;
                s.BuilderAt = at;
                if (!Alive(s.Builder)) why = $"its builder #{s.Builder} is gone";
                else if (_t - s.LifeAt >= StallAfter) why = $"no progress for {_t - s.LifeAt:F0} s, its builder #{s.Builder} {Doing(s.Builder)}";
                if (why == null) return false;
                why += $" ({phase}, {100f * p:F0} %)";
            }
            if (s.Orders >= MaxOrders)
            {
                Log.LogWarning($"[M26] t={_t:F0}s {s.What} #{s.Entity}: {why}; given up after {s.Orders} further orders");
                _sites.Remove(s);
                return false;
            }
            int next = FreeEnginseer(s.Plots[s.Plot], s);
            if (next < 0)
            {
                if (_t >= s.SaidAt + 10f) { s.SaidAt = _t; Log.LogWarning($"[M26] t={_t:F0}s {s.What}: {why}; no Enginseer is free yet"); }
                return false;
            }
            s.Orders++;
            Log.LogWarning($"[M26] t={_t:F0}s {s.What} #{s.Entity}: {why}; Enginseer #{next} {(there ? "continues it" : "places it again")} (further order {s.Orders})");
            _reselect = _selected;
            Select(next);
            Quiet(there ? 1.2f : 2.5f);   // nothing else is selected before the order has run (TakeBuilder); a new building is paid meanwhile
            if (there) Battle.Instance.RequestContinueConstruction(s.Entity, false);
            else
            {
                if (s.Entity < 0) s.Plot = (s.Plot + 1) % s.Plots.Length;   // refused there: the next plot
                s.Entity = -1;
                s.PlacedAt = _t;
                Construct(s.Option, s.Plots[s.Plot], false);
            }
            s.Builder = next;
            s.BuilderAt = null;
            s.LifeAt = _t;
            return true;
        }

        /// <summary>He has the construct order for this structure (UnitBehaviour +0x10, +0x14).</summary>
        private static bool Ordered(int enginseer, int structure)
        {
            var o = KingArt.BattleLib.Entities.Control.UnitOrderType.Stationary;
            return Alive(enginseer) && Battle.BehaviourSystem.TryGetActiveOrder(enginseer, out o)
                   && o == KingArt.BattleLib.Entities.Control.UnitOrderType.Construct && Battle.BehaviourSystem.GetTargetEntityId(enginseer) == structure;
        }

        /// <summary>For the log: the site he works on and its progress, else his order and position.</summary>
        private static string Doing(int enginseer)
        {
            try
            {
                var at = Pos(enginseer);
                string where = $"at ({at?.X:F0}, {at?.Y:F0})";
                StructureId on = StructureId.Invalid;
                if (Battle.ConstructorSystem.TryGetStructureUnderConstruction(enginseer, out on))
                    return $"{where} builds {Battle.StructureSystem.GetIdentifier(on)} {100f * Battle.StructureSystem.GetPhaseProgressNormalized(on):F0} %";
                var o = KingArt.BattleLib.Entities.Control.UnitOrderType.Stationary;
                return $"{where} order {(Battle.BehaviourSystem.TryGetActiveOrder(enginseer, out o) ? o.ToString() : "?")}";
            }
            catch (Exception e) { return "unreadable: " + First(e); }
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
            if ((int)id == -1) return g;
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

        private static ProductionOptionModel Option(int building, string unit)
        {
            var ps = Battle.ProductionSystem;
            ProductionProviderId provider = ProductionProviderId.Invalid;
            ProductionOptionId option = ProductionOptionId.Invalid;
            if (building < 0 || !ps.IsProductionProvider(building, out provider) || !ps.TryGetProductionOptionModelId(provider, unit, out option)) return null;
            return ps.GetProductionOption(option);
        }

        private static GateState OptionGate(int building, string unit)
        {
            var m = Option(building, unit);
            return m == null ? new GateState { Text = $"#{building} offers no {unit}" } : Gate(m.ConditionsModelId, false);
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
            if (!at.HasValue) { Log.LogInfo($"[M26] no position for the screenshot '{what}'"); return; }
            TestDriver.ShotAt(at.Value.X, at.Value.Y, zoom, what);
        }

        private static void Select(int entity)
        {
            if (entity < 0) { Log.LogInfo("[M26] nothing to select"); return; }
            var ids = new IlList();
            ids.Add(entity);
            Battle.Instance.RequestSelect(SelectMode.Replace, ids, (BattleSlotId)Slot);
            _selected = entity;
            Log.LogInfo($"[M26] selected #{entity}");
        }

        private static bool Near(float value, float expected) => Math.Abs(value - expected) < 0.01f;

        // ---- the opponent (m23's) --------------------------------------------------------------------------------

        private static bool BattleEnded(float t)
        {
            int hqs = OrkHqs();
            if (hqs != _orkHqs) { Log.LogInfo($"[M26] t={t:F0}s Ork HQs {_orkHqs} -> {hqs}"); _orkHqs = hqs; }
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

        /// <summary>Slot 2's units within RaidRadius of a Guard structure or BuilderRadius of an Enginseer or an open site, the probes in use
        /// excepted. Every 5 s and never paused: in run 2 the probe rows R21 and R22 held it off from t=158 to t=250, and the
        /// Armoured Command lost its builder. The debug explosion would hurt our units, a structure or a probe beside the raider:
        /// that raider is left to our fire. At an Enginseer or an open site nobody of ours shoots back, so there it is taken off the
        /// field without an explosion (RequestRemoveUnit -> RemoveUnitAction, EntityRemovalType.Remove 031F2940 [V 7153 static]; its
        /// last model queues a second action for the unit, which finds it gone (031DA510 +0x2EA) after writing one "BattleSlotId ...
        /// could not be resolved" into Player.log).</summary>
        private static void KillRaiders()
        {
            ProbesSettled();   // a probe that has just shown up is ours, not a raider
            var guarded = new List<(Vector2D At, float Radius)>();
            var ids = new IlList();
            Battle.StructureSystem.GetBattleSlotStructuresEntityIds((BattleSlotId)Slot, ids);
            for (int i = 0; i < ids.Count; i++)
            {
                int id = ids[i];
                var b = Pos(id);
                if (b.HasValue) guarded.Add((b.Value, _sites.Exists(s => s.Entity == id) ? BuilderRadius : RaidRadius));
            }
            foreach (int e in Units(IgContent.Enginseer)) { var b = Pos(e); if (b.HasValue) guarded.Add((b.Value, BuilderRadius)); }
            var probes = new List<int>(_probes.Keys);
            var killed = new List<int>();
            var removed = new List<int>();
            var left = new List<int>();
            foreach (int u in Units(null, Enemy))
            {
                if (probes.Contains(u)) continue;
                var p = Pos(u);
                if (!p.HasValue || !guarded.Exists(g => Dist(p, g.At) <= g.Radius)) continue;
                if (SafeAround(u, out string _) && !probes.Exists(q => Dist(Pos(q), p.Value) <= 20f)) { Battle.Instance.RequestKillEntity(EntityType.Unit, u); killed.Add(u); }
                else if (guarded.Exists(g => g.Radius == BuilderRadius && Dist(p, g.At) <= 25f)) { Battle.Instance.RequestRemoveUnit(u); removed.Add(u); }
                else left.Add(u);
            }
            if (killed.Count + removed.Count + left.Count > 0)
                Log.LogInfo($"[M26] t={_t:F0}s Ork units near the base: killed [{string.Join(", ", killed.ConvertAll(x => "#" + x))}], left to our fire (Guard units close) [{string.Join(", ", left.ConvertAll(x => "#" + x))}]" +
                            (removed.Count > 0 ? $", removed at an Enginseer or a site [{string.Join(", ", removed.ConvertAll(x => "#" + x))}]" : ""));
        }
    }
}
