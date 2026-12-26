// M2.4 test plan ("m24"): Special Weapons Squad, Kasrkin, Command Squad, the Lord Commissar, the buildable Field Ordnance
// Battery. Developer test helpers (off unless the [Test] config asks for them). Game calls checked against build 7087.
using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Logging;
using KingArt.BattleLib;
using KingArt.BattleLib.Abilities;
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
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Stratagem;
using KingArt.BattleLib.Systems;
using KingArt.BattleLib.Upgrades;
using KingArt.Input.InputModes;
using KingArt.UI.DataBindingItems.InGameHud;
using KingArt.UI.DataBindingItems.InGameHud.Construction;
using Vectrics;
using AstraMilitarum.Guard;
using IlList = Il2CppSystem.Collections.Generic.List<int>;
using StratagemActor = KingArt.BattleLib.Actors.Stratagem.StratagemActor;
using StratagemModel = KingArt.BattleLib.Stratagem.Stratagem;

namespace AstraMilitarum.Testing
{
    /// <summary>
    /// Runs after the m1 lobby flow (with the Lord Commissar picked when he loaded, TestDriver.WantedHero), slot 1 (the local
    /// Guard player) on HiveCity_Manufactorum_HiveCity_Skirmish_2P_02_reduced10. Every expectation logs "[M24] PASS: ..." or
    /// "[M24] FAILED: ..."; checks resting on a game reading not proven yet log "[M24] PASS (I): ..." or
    /// "[M24] UNEXPECTED (I): ..." and are counted apart, never as failed. Rows run in order, each at its time or on its
    /// event, at least 1 s after the previous one; the Flak Armour research runs beside them. The runner is m23's: a step may
    /// answer "not yet" and is retried (1 s apart, 10 times, unless the step says otherwise); a purchase or a selection opens
    /// a quiet window in which no other sequence acts. A row whose part did not load is skipped at once. Hook-free throughout.
    /// </summary>
    internal static class M24Test
    {
        internal static ManualLogSource Log;
        /// <summary>The plan has finished (TestDriver's QuitAfterScreenshots waits for it).</summary>
        internal static bool Done;
        private const int Slot = 1, Enemy = 2;
        /// <summary>Event rows and the end row give up then.</summary>
        private const float GiveUpAt = 420f;
        /// <summary>The Flak Armour check waits up to FlakBudget after the request; the end row waits up to FlakEndCap.</summary>
        private const float FlakBudget = 70f, FlakEndCap = 80f;
        /// <summary>Ork units closer than this to a Guard structure are killed (as in m22).</summary>
        private const float RaidRadius = 70f;
        /// <summary>Gate checks wait this long after their event (conditions are refreshed once per tick, m22).</summary>
        private const float GateDelay = 1f;
        /// <summary>ProductionOptionModel.BuildTime is in simulation ticks.</summary>
        private const float TicksPerSecond = 16f;
        /// <summary>Both batteries' range (ROSTER 1.2 row 9), written out like the prices and health checked here: read from
        /// IgContent.BatteryRange it would agree with any value set there.</summary>
        private const float BatteryRange = 70f;
        // placement rows near slot 1's base (m22); the simulation does not check placement (0326D720)
        private static readonly Vector2D BarracksAt = new Vector2D(-229.9f, -46.2f);       // m22
        private static readonly Vector2D TacticaAt = new Vector2D(-309.9f, -117.1f);       // m22
        private static readonly Vector2D Battery1At = new Vector2D(-229.9677f, -137.8f);   // m22 MechAt (built there)
        private static readonly Vector2D Battery2At = new Vector2D(-229.9677f, -117.8f);   // [I free]
        private static readonly Vector2D Battery3At = new Vector2D(-209.9677f, -137.8f);   // [I free]
        private static readonly Vector2D FortAt = new Vector2D(-103.7f, -33.3f);           // m22 ArmAt / m23 KnightAt
        // the melta volley (R9): a squad in the base gate, where m26's Sharpshooters shoot, and a target 34 m in front of it (melta range
        // 40). The line is free (map polygons: a stand within 6 m, a target within 8 m). Not closer: the Tarantula at (-240, -90) fires
        // 65 m through the gate, 54 damage a second, and the volley's count must be the squad's alone (74 m to this spot)
        private static readonly Vector2D VolleyStand = new Vector2D(-200f, -96f), VolleySpot = new Vector2D(-166f, -96f);
        /// <summary>The target: the game's own dummy deff dread (Debug set: stationary, its weapons disabled, 5000 health, armour 6 [V data]),
        /// else the dread without a gun.</summary>
        private static readonly string[] VolleyTargets = { "unit_ork_deffdread_dummy", "unit_ork_deffdread_melee" };

        private static float _t, _nextKill, _nextScan, _nextLog;
        private static int _passed, _failed, _unexpected, _orkHqs = -1;
        private static bool _setup, _lobbyListed;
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
        private static string _hero = "";        // slot 1's chosen hero
        private static bool _commissar;          // _hero == Commissar && CommissarReady
        private static bool _squadTotals = true; // squad health reads are totals (else per model)
        private static string _vanilla;          // the setup (j) reads, compared again at the end
        private static string _testExplosion = "";  // the setup (l): a registered explosion for the R13 medic hit ("" = none)
        private static readonly Dictionary<string, int> Cost = new Dictionary<string, int>();  // runtime CP cost of slot 1's stratagems
        // entities
        private static int _enginseer = -1, _hq = -1, _barracks = -1, _tactica = -1, _heroUnit = -1, _sws = -1, _kasrkin = -1, _cmd = -1, _battery1 = -1;
        // row state
        private static float _hp0, _plasmaAt = -1, _killAt = -1, _medicH0, _medicH1, _flakStartedAt = -1;
        private static int _members0, _batteryKilled = -1, _fortBuilt0 = -1;
        private static ConstructionPlacementInputMode _placement;
        private static bool _fortGate0, _medicHit;
        private static string _plasmaUpgrade;
        private static readonly Dictionary<string, float> ArmourBefore = new Dictionary<string, float>();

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
                    // the Ork AI's units would attack the base and the test units
                    if (t >= _nextKill) { _nextKill = t + 5f; KillRaiders(); }
                }
                if (Heartbeat(t)) return;
                if (_setup && t >= _nextScan) { _nextScan = t + 1f; FindBuildings(); }
                if (_setup && t >= _nextLog && t < 360f) { _nextLog = t + 6f; LogBuild(); }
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
            if (ok) { _passed++; Log.LogInfo("[M24] PASS: " + what); }
            else { _failed++; Log.LogError("[M24] FAILED: " + what); }
        }

        /// <summary>An inferred check: "PASS (I)" or "UNEXPECTED (I)", counted apart, never FAILED. For readings whose game
        /// behaviour is not proven yet (the experience rate, the medic heal, structure health); a check moves to Expect once a
        /// run has shown the reading works.</summary>
        private static void ExpectI(bool ok, string what)
        {
            if (ok) { _passed++; Log.LogInfo("[M24] PASS (I): " + what); }
            else { _unexpected++; Log.LogWarning("[M24] UNEXPECTED (I): " + what); }
        }

        private static void Finish()
        {
            if (Done) return;
            Log.LogInfo($"[M24] done: {_passed} passed, {_failed} failed, {_unexpected} unexpected (inferred checks)");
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
            Log.LogInfo($"[M24] skipped: {part} not available");
            _stopRow = true;
            return false;
        }

        // ---- the lobby (called by TestDriver before the start; checks only, never a stop) ----------------------

        private static void LobbyExpect(bool ok, string what) => Expect(ok, "lobby: " + what);

        /// <summary>L1, once: the Commissar loaded, the hero dropdown lists LobbyHeroes in order with their cards and names.</summary>
        internal static void LobbyList()
        {
            if (_lobbyListed) return;
            _lobbyListed = true;
            try
            {
                LobbyExpect(IgContent.CommissarReady, "Lord Commissar loaded (see 'Lord Commissar' in the log)");
                if (!IgContent.CommissarReady) Log.LogInfo("[M24] m24 continues with the Commander; Commissar rows skipped");
                var entries = DropdownProbe.HeroEntries();
                if (entries == null) { LobbyExpect(false, "slot 1's hero dropdown captured"); return; }
                var ids = entries.ConvertAll(e => e.Text);
                LobbyExpect(string.Join(",", ids) == string.Join(",", IgContent.LobbyHeroes),
                    $"hero dropdown lists [{string.Join(", ", ids)}] (expected {string.Join(", ", IgContent.LobbyHeroes)})");
                foreach (var e in entries)
                {
                    string icon = e.Text == IgContent.Commander ? "UnitCardSpriteAtlas$$Square_UnitCard_IMP_Guardsman"
                                  : e.Text == IgContent.Veteran ? "UnitCardSpriteAtlas$$Square_UnitCard_IMP_Veteran"
                                  : e.Text == IgContent.Commissar ? IgContent.CommissarCard : "?";
                    LobbyExpect(Models.Cards.Vanilla(e.Icon) == icon && !string.IsNullOrEmpty(e.TooltipTitle) && !e.TooltipTitle.EndsWith("_name"),
                        $"hero entry '{e.Text}': icon {e.Icon} (expected {icon}), name '{e.TooltipTitle}'");
                }
            }
            catch (Exception e) { LobbyExpect(false, "the hero list check threw: " + e); }
        }

        /// <summary>L2, about 4 s after the pick: slot 1 plays the wanted hero, and the dropdown alone chose him.</summary>
        internal static void LobbyChosen(string expected)
        {
            try
            {
                string chosen = DropdownProbe.ChosenHero();
                LobbyExpect(chosen == expected, $"slot 1 chose hero '{chosen}' (expected {expected})");
                if (DropdownProbe.HeroByDropdown != null)
                    LobbyExpect(DropdownProbe.HeroByDropdown == true, $"the hero dropdown itself picks {expected} (else see '[M1Test] hero ...' in the log)");
            }
            catch (Exception e) { LobbyExpect(false, "the chosen hero check threw: " + e); }
        }

        // ---- the runner (m23's, with a retry interval per step) ------------------------------------------------

        private sealed class StepDef
        {
            internal float Delay, Every = 1f;
            internal int Tries = 10;
            internal Func<bool> Act;
        }

        /// <summary>A sequence of steps: a row (starts at its time, in order) or a side chain (starts on its trigger). Each
        /// step runs the given seconds after the previous one; a step returning false is retried after its interval (10 times
        /// unless set); a step that throws or sets _stopRow ends the sequence.</summary>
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
                    Log.LogInfo($"[M24] t={t:F0}s {Name}");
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
                    Log.LogInfo($"[M24] t={t:F0}s {Name}: step {_next + 1} read a list that was changing; once more");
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

        /// <summary>The first step of an event row: skipped when its part did not load, FAILED when the trigger fired only
        /// at the give-up time. ready is read when the row runs (the rows are built before the setup).</summary>
        private static StepDef Happened(Func<bool> ready, string part, Func<bool> ev, string what) => Do(() =>
        {
            if (!Needs(ready(), part)) return;
            if (ev()) return;
            Expect(false, $"{what} (not seen by t={_t:F0}s)");
            _stopRow = true;
        });

        private static List<Seq> Rows()
        {
            var r13 = On("R13 Command Squad spawned", When(() => !IgContent.CommandSquadReady || (_cmd = FirstUnit(IgContent.CommandSquad)) >= 0),
                Happened(() => IgContent.CommandSquadReady, "the Command Squad", () => _cmd >= 0, "a Command Squad spawned"),
                After(1f, CommandSquadSpawned),
                Do(MedicHit),
                After(1f, MedicAfterHit),
                After(4f, MedicCheck));
            // R13b, beside the rows: the research takes 60 s
            var flak = On("R13b Flak Armour", () => r13.Done, Do(FlakStart));
            _side.Add(flak);
            _side.Add(On("R13b Flak Armour researched", () => flak.Done && (_flakStartedAt < 0 || (_flakInTime = FlakDone()) || _t >= _flakStartedAt + FlakBudget),
                After(GateDelay, () => { if (_flakStartedAt >= 0) FlakCheck(); })));
            return new List<Seq>
            {
                Row(2f, "R1 select the Enginseer (IgHud keeps the HUD reference)", Do(() => SelectEnginseer())),
                Row(3f, "R2 setup", Do(Setup)),
                Row(5f, "R3 resources", Do(() =>
                {
                    Log.LogInfo("[M24] adding 6000 requisition and 1200 power");
                    Cheats.AddResource(ResourceType.Requisition, 6000f);
                    Cheats.AddResource(ResourceType.Power, 1200f);
                })),
                Row(7f, "R4 HQ panel", Do(() => { if (_hq >= 0) { Select(_hq); Quiet(3f); } }),
                    Retry(1.5f, HqCards), After(3f, () => { })),   // keep the HQ selected for the plan screenshot
                Row(10f, "R5 queue the hero", Do(() => { if (Needs(_hero != "", "a chosen hero")) ProductionProbe.LogAndQueue(Log, Slot, _hero); })),
                Row(13f, "R6 Infantry Command and Tactica Control", Do(() => SelectEnginseer()),
                    After(1f, () => Construct(IgContent.ConBarracks, BarracksAt, false)),
                    After(1f, () => Construct(IgContent.ConTacticaControl, TacticaAt, true))),
                On("R7 Infantry Command finished", When(() => Finished(_barracks)),
                    Happened(() => true, "", () => Finished(_barracks), "the Infantry Command finished"),
                    After(GateDelay, BarracksOptions),
                    Do(() => { Select(_barracks); Quiet(3f); }),
                    Retry(1.5f, BarracksCards),
                    After(1f, () => { if (IgContent.SwsReady) ProductionProbe.LogAndQueueAt(Log, Slot, _barracks, IgContent.SpecialWeapons); }),
                    After(2f, () => { })),   // keep the barracks selected for the plan screenshot
                On("R8 hero spawned", When(() => _hero == "" || (_heroUnit = FirstUnit(_hero)) >= 0),
                    Happened(() => _hero != "", "a chosen hero", () => _heroUnit >= 0, "the hero spawned"),
                    After(1f, HeroSpawned),
                    Do(() => { Select(_heroUnit); Quiet(4f); }),
                    After(1f, ExecutionUse),
                    After(1.5f, ExecutionCheck),
                    After(10.5f, ExecutionCooldown)),
                Row(0f, "R8b Voice of Command (another hero than the Commissar)", Do(VoiceSelect), After(1f, VoiceUse), After(3f, VoiceCheck)),
                On("R9 Special Weapons Squad spawned", When(() => !IgContent.SwsReady || (_sws = FirstUnit(IgContent.SpecialWeapons)) >= 0),
                    Happened(() => IgContent.SwsReady, "the Special Weapons Squad", () => _sws >= 0, "a Special Weapons Squad spawned"),
                    After(1f, SwsSpawned),
                    Do(VolleySpawn),
                    Retry(0f, VolleyRun, every: 0f, tries: 200),   // ends by its own limits (VolleyWait, MaxVolleys)
                    Do(VolleyCheck)),
                On("R10 Tactica Control finished", When(() => Finished(_tactica)),
                    Happened(() => true, "", () => Finished(_tactica), "Tactica Control finished"),
                    After(GateDelay, TacticaGates),
                    Do(() => { if (IgContent.KasrkinReady) ProductionProbe.LogAndQueueAt(Log, Slot, _barracks, IgContent.Kasrkin); }),
                    After(1f, () => { if (IgContent.CommandSquadReady) ProductionProbe.LogAndQueueAt(Log, Slot, _barracks, IgContent.CommandSquad); }),
                    After(1f, () => { if (Needs(IgContent.BatteryReady, "the Field Ordnance Battery")) SelectEnginseer(); }),
                    After(1f, () => { Snapshot(); Quiet(2.5f); Construct(IgContent.ConBattery, Battery1At, false); }),
                    After(1.5f, BatteryPlaced)),
                On("R11 battery under construction", When(() => !IgContent.BatteryReady || _battery1 < 0 || Phase(_battery1) != StructurePhase.GhostPreview),
                    Happened(() => IgContent.BatteryReady && _battery1 >= 0, "the placed battery", () => Phase(_battery1) != StructurePhase.GhostPreview,
                        "the battery left its ghost phase"),
                    Do(BatteryFirstPhase),
                    Retry(0f, BatteryBuilder)),
                On("R12 Kasrkin spawned", When(() => !IgContent.KasrkinReady || (_kasrkin = FirstUnit(IgContent.Kasrkin)) >= 0),
                    Happened(() => IgContent.KasrkinReady, "the Kasrkin", () => _kasrkin >= 0, "a Kasrkin squad spawned"),
                    After(1f, KasrkinSpawned),
                    Retry(0f, KasrkinBuy),
                    After(1.5f, () => { ExpectPaid($"Kasrkin: {_plasmaUpgrade}", PriceOf(_plasmaUpgrade, true), PriceOf(_plasmaUpgrade, false)); _plasmaAt = _t; })),
                r13,
                AttachRow("R14 attach the hero to the Kasrkin", () => _kasrkin, IgContent.KasrkinReady, "Kasrkin"),
                // with Summary Execution while he leads. Not in R14: the squad pays most of its price, and R16 counts the Kasrkin
                AttachRow("R15 attach the hero to the Command Squad", () => _cmd, IgContent.CommandSquadReady, "Command Squad",
                    After(1f, () => { Select(_heroUnit); Quiet(4f); }),
                    After(1f, LedExecutionUse),
                    After(1.5f, LedExecutionCheck),
                    After(10.5f, LedExecutionOver)),
                // a time wait, bounded by itself: no When (after t 420 it would read the slots at once, mid-upgrade)
                On("R16 Kasrkin plasma gun installed", () => _plasmaAt < 0 || _t >= _plasmaAt + 22f,
                    Do(KasrkinPlasma)),
                On("R17 battery finished", When(() => !IgContent.BatteryReady || _battery1 < 0 || Finished(_battery1)),
                    Happened(() => IgContent.BatteryReady && _battery1 >= 0, "the placed battery", () => Finished(_battery1), "the battery finished"),
                    Do(BatteryFinished)),
                Row(0f, "R18 battery limit",
                    Do(() => { if (Needs(IgContent.BatteryReady && _battery1 >= 0, "the Field Ordnance Battery")) SelectEnginseer(); }),
                    After(1f, () => { Snapshot(); Quiet(6f); Construct(IgContent.ConBattery, Battery2At, false); }),
                    After(1f, OpenBatteryPlacement),
                    After(0.5f, () => Construct(IgContent.ConBattery, Battery3At, true)),
                    After(GateDelay + 0.5f, ClickPastTheLimit),
                    After(0.5f, () => { PlacementEnded(); LimitCheck(); }),
                    Retry(1f, () => Structures(IgContent.BatteryBuilt).Count <= 2 || _t >= _killAt + 3f),
                    After(GateDelay, LimitAfterKill)),
                Row(0f, "R19 command points", Do(() => { _cpBefore = Cp(); Log.LogInfo("[M24] adding 80 command points"); Cheats.AddResource(ResourceType.CommandPoints, 80f); }),
                    After(1.5f, () => { float got = Cp() - _cpBefore; Expect(got >= 79f, $"CP grant arrived: +{got:F1}"); })),
                Row(0f, "R20 Field Fortification", Do(FortSend), After(3f, FortCheck)),
                Row(0f, "R21 Iron Discipline", Do(IronSend), After(1.5f, IronCheck)),
                Row(0f, "R22 isolation", Do(Isolation)),
                // the Flak chain is bounded by its own FlakBudget (+ GateDelay and a quiet window or two): rows that ran past
                // the give-up time must not cut it short
                On("R23 end", () => _side.TrueForAll(s => s.Done) || _t >= Math.Max(GiveUpAt, _flakStartedAt + FlakEndCap), Do(End)),
            };
        }

        private static float _cpBefore;

        // ---- the heartbeat -----------------------------------------------------------------------------------

        /// <summary>Every 10 s from t 5: the simulation tick must have advanced by at least 1 s of simulation (16 ticks); a
        /// low bar, since the plan's clock is real time and a loaded machine may simulate slower. True when it stalled
        /// (the plan ends).</summary>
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
                    Log.LogInfo($"[M24] t={t:F0}s simulation rate: {d} ticks in {t - _lastBeatAt:F1} s (160 per 10 s nominal)");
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
            _enginseer = FirstUnit(IgContent.Enginseer);
            _hq = OwnHq();
            FindBuildings();
            // (a) the parts
            Log.LogInfo($"[M24] parts: SWS {IgContent.SwsReady} (cloned {IgContent.SwsCloned}), Kasrkin {IgContent.KasrkinReady} (cloned " +
                        $"{IgContent.KasrkinCloned}, slots {IgContent.KasrkinSlots}, armed {IgContent.KasrkinArmed}), Command Squad " +
                        $"{IgContent.CommandSquadReady} (cloned {IgContent.CommandSquadCloned}, medic {IgContent.CommandSquadMedic}), Lord Commissar " +
                        $"{IgContent.CommissarReady} (cloned {IgContent.CommissarCloned}), battery {IgContent.BatteryReady} (weapon {IgContent.BatteryWeaponReady}); " +
                        $"tiers {IgContent.TiersReady}, wargear {IgContent.WargearReady}, stratagems {IgContent.StratagemsReady} [{string.Join(", ", IgContent.Stratagems)}]");
            foreach (var (ready, what) in new[]
                     {
                         (IgContent.SwsReady, "the Special Weapons Squad"), (IgContent.KasrkinReady, "the Kasrkin"), (IgContent.CommandSquadReady, "the Command Squad"),
                         (IgContent.CommissarReady, "the Lord Commissar"), (IgContent.BatteryReady, "the Field Ordnance Battery"), (IgContent.TiersReady, "the M2.2 tiers"),
                         (IgContent.WargearReady, "the M2.3 wargear"), (IgContent.StratagemsReady, "the M2.3 stratagems"),
                     })
                Expect(ready, $"{what} loaded");
            // the vanilla models are a fallback (weaker units), never a pass: the later rows follow the Cloned flags
            foreach (var (on, cloned, what) in new[]
                     {
                         (IgContent.SquadModelClones && IgContent.SwsReady, IgContent.SwsCloned, "the Special Weapons Squad"),
                         (IgContent.SquadModelClones && IgContent.KasrkinReady, IgContent.KasrkinCloned, "the Kasrkin"),
                         (IgContent.SquadModelClones && IgContent.CommandSquadReady, IgContent.CommandSquadCloned, "the Command Squad"),
                         (IgContent.CommissarModelClone && IgContent.CommissarReady, IgContent.CommissarCloned, "the Lord Commissar"),
                     })
                if (on) Expect(cloned, $"{what} on the mod's model clones (else see 'model clone' in the log)");

            // (b) the hero
            var slot1 = Battle.BattleParticipantSystem.GetBattleSlotById((BattleSlotId)Slot);
            var heroes = slot1.ChosenHeroIdentifiers;
            _hero = heroes != null && heroes.Count > 0 ? heroes[0] ?? "" : "";
            string wanted = TestDriver.WantedHero();
            if (wanted == "") wanted = IgContent.Commander;
            Expect(_hero == wanted, $"slot 1 plays hero '{_hero}' (expected {wanted})");
            _commissar = _hero == IgContent.Commissar && IgContent.CommissarReady;
            Log.LogInfo($"[M24] Commissar rows {(_commissar ? "on" : "skipped (another hero)")}");

            // (c) texts
            Part("(c)", () =>
            {
                var missing = IgText.MissingKeys();
                Expect(missing != null && missing.Count == 0, missing == null ? "Guard texts: no text table"
                    : $"Guard texts readable ({missing.Count} missing{(missing.Count > 0 ? ": " + string.Join(", ", missing) : "")})");
            });
            // (d), (e) stratagems
            Part("(d)", SetupStratagems);
            // (f) the Commissar's upgrades
            Part("(f)", () =>
            {
                if (!IgContent.CommissarReady) return;
                foreach (var id in new[] { IgContent.UpgExecution, IgContent.UpgCommissarAttach })
                {
                    UpgradeOptionModel m = null;
                    bool own = Battle.UpgradeSystem.TryGetUpgradeOption((BattleSlotId)Slot, id, out m) && m != null;
                    Expect(own && m.Status == UpgradeOptionModel.UpgradeOptionStatus.Visible, $"slot 1 offers {id}: {(own ? m.Status.ToString() : "missing")}");
                    UpgradeOptionId o = UpgradeOptionId.Invalid;
                    Expect(!Battle.UpgradeSystem.TryGetUpgradeOptionId((BattleSlotId)Enemy, id, out o), $"slot 2 has no {id}");
                }
            });
            // (g) the battery's construction option
            Part("(g)", () =>
            {
                if (!IgContent.BatteryReady) return;
                var m = ConOption(IgContent.ConBattery);
                var d = m?._data;
                Expect(m != null && m.Status == ConstructionOptionModel.ConstructionOptionStatus.Visible && d != null && d.Faction == KingArt.BattleLib.Config.Faction.ImperialGuard
                       && d.Provider == ConstructionOptionProvider.Unit && CostOf(m.BuildCost, ResourceType.Requisition) == 400f && CostOf(m.BuildCost, ResourceType.Power) == 60f,
                    $"{IgContent.ConBattery}: status {m?.Status}, faction {d?.Faction}, provider {d?.Provider}, cost {(m == null ? "-" : CostText(m.BuildCost))} (expected Visible, 5, Unit, 400/60)");
                var g = ConGate(IgContent.ConBattery);
                Expect(g.Has && !g.All && g.Count == 2 && !g.Parts[0] && g.Parts[1] && g.Name(0).StartsWith("HasStructure") && g.Name(1).StartsWith("HasStructure"),
                    $"battery gates at the start (Tactica missing, limit open): {g.Text}");
                ConstructionOptionModel m2 = null;
                Expect(!Battle.ConstructionSystem.TryGetConstructionOptionByIdentifier((BattleSlotId)Enemy, IgContent.ConBattery, out m2), $"slot 2 has no {IgContent.ConBattery}");
            });
            // (h) the Enginseer's panel
            Part("(h)", () =>
            {
                var want = IgContent.ExpectedPanel();   // M2.5: the one order the content builds the panel in
                var listed = EnginseerConstructions();
                Expect(string.Join(",", listed) == string.Join(",", want), $"Enginseer build panel [{string.Join(", ", listed)}] (expected {string.Join(", ", want)})");
            });
            // (i) the HQ's hero options
            Part("(i)", () =>
            {
                if (_hq < 0) { Expect(false, "the Guard HQ is on the field"); return; }
                ProductionProbe.LogAndQueueAt(Log, Slot, _hq);   // log only
                if (_hero == "") return;
                var (sec, r, p) = _hero == IgContent.Veteran ? (30f, 350f, 25f) : _hero == IgContent.Commissar ? (30f, 360f, 30f) : (35f, 380f, 30f);
                CheckOption(_hq, _hero, sec, r, p);
                var g = OptionGate(_hq, _hero);
                Expect(g.All, $"HQ option {_hero} open: {g.Text}");
                foreach (var other in IgContent.LobbyHeroes)
                {
                    if (other == _hero) continue;
                    // closed, not missing: every hero option carries [IsHeroUnspawned, HasResearchFulfilled(Inverse)]
                    // (a missing option or one without conditions also reads All false)
                    var o = OptionGate(_hq, other);
                    Expect(o.Has && !o.All, $"HQ option {other} (not chosen) closed: {o.Text}");
                }
            });
            // (j) vanilla data untouched (simulation side)
            Part("(j)", () => _vanilla = VanillaReads(check: true));
            // (k) control: is a squad's max health the total or one model's?
            Part("(k)", () =>
            {
                var cadians = Units(IgContent.Cadians);
                Log.LogInfo($"[M24] starting squads: {cadians.Count} x {IgContent.Cadians}, {Units(IgContent.ShockTroops).Count} x {IgContent.ShockTroops}");
                bool known = Stats(cadians.Count > 0 ? cadians[0] : -1, out float armour, out float health);
                if (known && Math.Abs(health - 900f) <= 1f) { _squadTotals = true; Expect(true, $"squad health reads are totals: starting Cadians {health} (20 x 45)"); }
                else if (known && Math.Abs(health - 45f) <= 1f) { _squadTotals = false; Expect(true, $"squad health reads are per model: starting Cadians {health}"); Log.LogInfo("[M24] squad health is per model"); }
                else Expect(false, $"squad health read: starting Cadians max health {health} (expected 900 total or 45 per model)");
            });
            // (l) a registered explosion for the R13 medic hit (log only; R13 skips the hit without one)
            Part("(l)", () =>
            {
                _testExplosion = "";
                foreach (var id in TestExplosions)
                {
                    ExplosionSimulationData e = null;
                    var area = AbstractSimulationData<ExplosionSimulationData>.TryGetEntry(id, out e) ? e?.AreaOfEffect : null;
                    // the area effect is looked up again by its own id in the sim tick (SetInfo 032803E0 -> ForEntity -> op_Explicit)
                    string aoe = area?.Identifier;
                    if (string.IsNullOrEmpty(aoe) || !AbstractSimulationData<AreaEffectSimulationData>.HasEntry(aoe)) continue;
                    _testExplosion = id;
                    Log.LogInfo($"[M24] medic test explosion: {id}, area {aoe} (damage target {area.DamageTarget}, impact damage {area.ImpactDamage})");
                    break;
                }
                if (_testExplosion == "") Log.LogInfo($"[M24] medic test explosion: none of [{string.Join(", ", TestExplosions)}] is registered");
            });
        }

        /// <summary>Explosions for the R13 medic hit, in order. An empty id never explodes ("ExplosionIdentifier is NULL!",
        /// 03504C80) and an unregistered one throws KeyNotFoundException in the action launcher (op_Explicit 01D1F4E0, called
        /// at 03504CC5), so the hit uses a registered entry whose area effect (ExplosionData.ModifySimulationData 0116D8B0
        /// registers it as "aoe_" + id) is registered too: SetInfo (032803E0) reads it through ForEntity. The 11-parameter RequestCreateExplosion sets radius, blast damage, AP, force and delay; the impact
        /// damage is -1 (031A5DA0), which takes the entry's (032803E0). The damage target goes in as None, as for every
        /// ExplosionAction (03504C80), and is resolved later [I]. Both debug entries have DamageTarget 1 (All), impact damage 0
        /// and no damage efficiencies; the first has no effects. [V Base bundle 402c3a3a…, I registered: logged at (l)]</summary>
        private static readonly string[] TestExplosions = { "debug_explosion_no_visual", "debug_explosion" };

        /// <summary>(d), (e): the slot's stratagems for this hero; the runtime costs the rows expect.</summary>
        private static void SetupStratagems()
        {
            if (IgContent.StratagemsReady)
            {
                var expected = new List<string>(IgContent.Stratagems);
                expected.RemoveAll(id => IgContent.StratHero(id) != "" && IgContent.StratHero(id) != _hero);
                var listed = SlotStratagems(Slot);
                Expect(SameSet(listed, expected), $"slot 1 stratagems [{string.Join(", ", listed)}] (expected {string.Join(", ", expected)}, any order)");
                foreach (var id in expected)
                {
                    var s = Strat(id);
                    if (s != null) Cost[id] = s.GetCommandPointsCost();
                }
                if (_commissar)
                {
                    var s = Strat(IgContent.StratIronDiscipline);
                    Expect(s != null && s.Status == StratagemActor.StratagemLockStatus.Visible && s.State == StratagemState.ReadyToExecute
                           && s.BaseCommandPointsCost == 5 && s.Cooldown == 240f,
                        $"{IgContent.StratIronDiscipline}: {s?.Status}, {s?.State}, CP {s?.BaseCommandPointsCost}, cooldown {s?.Cooldown} (expected Visible, ready, 5, 240)");
                    Expect(!listed.Contains(IgContent.StratForTheEmperor) && !listed.Contains(IgContent.StratVox), "the other heroes' stratagems are absent");
                }
            }
            var enemy = SlotStratagems(Enemy);
            Expect(!enemy.Exists(x => (x ?? "").StartsWith("strat_imp_")), $"slot 2 has no Guard stratagem: [{string.Join(", ", enemy)}]");
        }

        /// <summary>(j) and R22: vanilla simulation data the M2.4 clones copy from; returns a print (checked when asked).</summary>
        private static string VanillaReads(bool check)
        {
            var sb = new StringBuilder();
            void Read(string what, string got, string want)
            {
                sb.Append(what).Append('=').Append(got).Append(';');
                if (check) Expect(got == want, $"vanilla {what}: {got} (expected {want})");
            }
            UnitSimulationData shock = null;
            AbstractSimulationData<UnitSimulationData>.TryGetEntry(IgContent.ShockSource, out shock);
            Read(IgContent.ShockSource + " models", SimModels(shock), "imp_guardsman_lasgun 9, imp_guardsmansgt_lasgun 1");
            Read(IgContent.ShockSource + " armour", shock?._armor.ToString() ?? "-", "1");
            UnitSimulationData melta = null;
            AbstractSimulationData<UnitSimulationData>.TryGetEntry(IgContent.MeltaSquadSource, out melta);
            Read(IgContent.MeltaSquadSource + " model entries", (melta?.Models?.Length ?? -1).ToString(), "3");
            foreach (var (id, hp) in new[] { (IgContent.Trooper, "45"), (IgContent.MeltaModel, "45"), (IgContent.CommanderModel, "700") })
            {
                ModelSimulationData m = null;
                Read(id + " max health", AbstractSimulationData<ModelSimulationData>.TryGetEntry(id, out m) && m != null ? m._maxHealth.ToString() : "-", hp);
            }
            Read("wpn_imp_guardsman_lasgun", WeaponText("wpn_imp_guardsman_lasgun"), "100/AP 1");
            Read("wpn_imp_guardsman_meltagun AP", WeaponAp("wpn_imp_guardsman_meltagun"), "5");
            Read("wpn_imp_commander_melee damage", WeaponDamage("wpn_imp_commander_melee"), "300");
            Read("wpn_imp_ordnance_bombast range", SimRange("wpn_imp_ordnance_bombast").ToString("F0"), "50");
            AbstractAbilitySimulationData a = null;
            var regen = AbstractSimulationData<AbstractAbilitySimulationData>.TryGetEntry("abi_ork_general_regenerate_hp", out a) ? a?.TryCast<AidAbilitySimulationData>() : null;
            Read("abi_ork_general_regenerate_hp", regen == null ? "-" : $"{regen.AidAmount:F0}/living only {regen.LimitAidToModelsHealth}", "20/living only False");
            foreach (var w in new[] { "flamer", "grenadelauncher", "meltagun", "plasmagun" })
            {
                string id = IgContent.WeaponSource(w);
                UpgradeSimulationData u = null;
                string swap = null;
                if (AbstractSimulationData<UpgradeSimulationData>.TryGetEntry(id, out u) && u?.UpgradeEffects != null)
                    for (int i = 0; i < u.UpgradeEffects.Length && swap == null; i++)
                    {
                        var rm = u.UpgradeEffects[i]?.TryCast<KingArt.BattleLib.Data.Actions.ReplaceModelInUnitActionConfigSimulationData>();
                        if (rm != null) swap = $"{rm.ReplacementModelIdentifier}, {rm.AffectedModelIdentifiers?.Count ?? 0} replaceable models";
                    }
                Read(id + " swaps in", swap ?? "-", IgContent.CarrierSource(w) + ", 0 replaceable models");
            }
            // only our model clones give each man a weapon: the vanilla squads (campaign, Last Stand) keep their shared one
            foreach (var w in IgContent.OwnCarriers)
                Read($"{IgContent.CarrierSource(w)} mount of wpn_imp_guardsman_{w}", IgContent.MountShare(IgContent.CarrierSource(w), "wpn_imp_guardsman_" + w), "shared");
            return sb.ToString();
        }

        private static string SimModels(UnitSimulationData u)
        {
            var r = new List<string>();
            for (int i = 0; u?.Models != null && i < u.Models.Length; i++) r.Add($"{u.Models[i]?.ModelDataIdentifier} {u.Models[i]?.Amount}");
            return string.Join(", ", r);
        }

        private static WeaponSharedSimulationData WeaponSim(string id)
        {
            WeaponSharedSimulationData w = null;
            return AbstractSimulationData<WeaponSharedSimulationData>.TryGetEntry(id, out w) ? w : null;
        }

        private static string WeaponText(string id) { var w = WeaponSim(id); return w == null ? "-" : $"{w._damage:F0}/AP {w._armorPenetration}"; }
        private static string WeaponAp(string id) => WeaponSim(id)?._armorPenetration.ToString() ?? "-";
        private static string WeaponDamage(string id) => WeaponSim(id)?._damage.ToString("F0") ?? "-";
        private static float SimRange(string weapon) => WeaponSim(weapon)?._maxRange ?? -1f;

        // ---- R4, R7: production panels --------------------------------------------------------------------------

        /// <summary>The HUD production cards of the selected building: (id, image, title, input action, locked); padding =
        /// empty cells.</summary>
        private static List<(string Id, string Icon, string Title, string Action, bool Locked)> Cards(out int padding)
        {
            var r = new List<(string, string, string, string, bool)>();
            padding = 0;
            var units = Hud()?.ProductionModule?.ProductionUnits;
            var sb = new StringBuilder("[M24] production cards:");
            for (int i = 0; units != null && i < units.Count; i++)
            {
                var p = units[i]?.TryCast<ProductionUnitsViewModel>();
                if (p == null) { padding++; sb.Append(" [empty]"); continue; }
                bool locked = p.IsLocked || p.IsUnavailable;
                r.Add((p.Identifier, p.ImageIcon, p.Title, p._inputAction, locked));
                sb.Append($" [{p.Identifier} image {p.ImageIcon} icon {p.Icon} '{p.Title}' {p._inputAction} locked {p.IsLocked} unavailable {p.IsUnavailable}]");
            }
            Log.LogInfo(sb.ToString());
            return r;
        }

        /// <summary>Card ids in order, hotkeys Structure_Slot_0..n, localized titles.</summary>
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

        private static bool HqCards()
        {
            if (!Needs(_hq >= 0 && _hero != "", "the HQ and a chosen hero")) return true;
            var cards = Cards(out int padding);
            if (cards.Count == 0) return false;   // the panel may fill a moment after the selection [I]
            ExpectCards("HQ panel", cards, new List<string> { IgContent.Cadians, IgContent.Enginseer, _hero }, padding, 2);
            if (_commissar)
            {
                var hero = cards.Find(c => c.Id == IgContent.Commissar);
                Expect(Models.Cards.Vanilla(hero.Icon) == IgContent.CommissarTallCard, $"Lord Commissar card {hero.Icon} (expected {IgContent.CommissarTallCard})");
            }
            ShotAt(Pos(_hq), float.NaN, "HQ panel");
            return true;
        }

        private static List<string> BarracksIds()
        {
            var ids = new List<string> { IgContent.Cadians, IgContent.ShockTroops };
            if (IgContent.SwsReady) ids.Add(IgContent.SpecialWeapons);
            if (IgContent.KasrkinReady) ids.Add(IgContent.Kasrkin);
            if (IgContent.CommandSquadReady) ids.Add(IgContent.CommandSquad);
            if (IgContent.SharpshootersReady) ids.Add(IgContent.Sharpshooters);   // M2.6: card 6 (second row)
            return ids;
        }

        /// <summary>R7: the three options (status, time, cost) and their gates before Tactica Control.</summary>
        private static void BarracksOptions()
        {
            ProductionProbe.LogAndQueueAt(Log, Slot, _barracks);   // log only
            if (IgContent.SwsReady)
            {
                CheckOption(_barracks, IgContent.SpecialWeapons, 15f, IgContent.SwsPrice.Req, IgContent.SwsPrice.Pow);
                var g = OptionGate(_barracks, IgContent.SpecialWeapons);
                Expect(!g.Has, $"Special Weapons Squad option has no gate (T1): {g.Text}");
            }
            foreach (var (id, ready, sec, r, p) in new[] { (IgContent.Kasrkin, IgContent.KasrkinReady, 20f, IgContent.KasrkinPrice.Req, IgContent.KasrkinPrice.Pow), (IgContent.CommandSquad, IgContent.CommandSquadReady, 18f, 160f, 15f) })
            {
                if (!ready) continue;
                CheckOption(_barracks, id, sec, r, p);
                var g = OptionGate(_barracks, id);
                Expect(g.Has && !g.All && g.Count == 1 && g.Name(0).StartsWith("HasStructure"), $"{id} option locked before Tactica Control: {g.Text}");
            }
            if (IgContent.BatteryReady)
            {
                var b = ConGate(IgContent.ConBattery);
                Expect(b.Has && !b.All, $"battery gate still closed before Tactica Control: {b.Text}");
            }
        }

        private static bool BarracksCards()
        {
            var cards = Cards(out int padding);
            if (cards.Count == 0) return false;
            var ids = BarracksIds();
            ExpectCards("Infantry Command panel", cards, ids, padding, (5 - ids.Count % 5) % 5);   // M2.6: rows of 5
            // which view-model flag reflects the option conditions is not proven [I]
            foreach (var (id, locked) in new[] { (IgContent.SpecialWeapons, false), (IgContent.Kasrkin, true), (IgContent.CommandSquad, true) })
            {
                int i = cards.FindIndex(c => c.Id == id);
                if (i >= 0) ExpectI(cards[i].Locked == locked, $"{id} card {(cards[i].Locked ? "locked" : "open")} before Tactica Control (expected {(locked ? "locked" : "open")})");
            }
            ShotAt(Pos(_barracks), float.NaN, "Infantry Command panel");
            return true;
        }

        // ---- R8: the hero, Summary Execution ----------------------------------------------------------------

        private static void HeroSpawned()
        {
            var members = Members(_heroUnit);
            bool known = Stats(_heroUnit, out float armour, out float health);
            var weapons = Weapons(_heroUnit);
            var abilities = Abilities(_heroUnit);
            var installed = Installed(_heroUnit);
            Log.LogInfo($"[M24] hero {_hero} #{_heroUnit}: members [{string.Join(", ", members)}], max health {health}, armour {armour}, weapons [{string.Join(", ", weapons)}], " +
                        $"abilities [{string.Join(", ", abilities.ConvertAll(a => $"{a.Id} {a.State} cd {a.Cooldown:F1} enabled {a.Enabled} valid {a.Valid}"))}], installed [{string.Join(", ", installed)}]");
            if (!Needs(_commissar, "the Lord Commissar (chosen and loaded)")) return;
            string model = IgContent.CommissarCloned ? IgContent.CommissarModel : IgContent.CommanderModel;
            Expect(members.Count == 1 && members[0] == model, $"Lord Commissar #{_heroUnit} model [{string.Join(", ", members)}] (expected {model})");
            float hp = IgContent.CommissarCloned ? IgContent.CommissarHp : 700f;
            Expect(known && Math.Abs(health - hp) <= 1f && Near(armour, 5f), $"Lord Commissar #{_heroUnit}: max health {health}, armour {armour} (expected {hp}, 5)");
            if (IgContent.CommissarCloned)
                Expect(weapons.Contains("wpn_spm_bladeguard_hvyboltpistol") && weapons.Contains(IgContent.WpnCommissarSword)
                       && !weapons.Contains("wpn_imp_commander_plasmagun") && !weapons.Contains("wpn_imp_commander_melee"),
                    $"Lord Commissar #{_heroUnit} weapons [{string.Join(", ", weapons)}] (heavy bolt pistol and power sword clone expected)");
            var ids = abilities.ConvertAll(a => a.Id);
            Expect(ids.Contains(IgContent.AbiExecution) && ids.Contains(IgContent.AbiCommissarAttach) && ids.Contains("abi_imp_commander_attach_character")
                   && !ids.Contains("abi_imp_commander_battlecry_multistep"), $"Lord Commissar #{_heroUnit} abilities [{string.Join(", ", ids)}]");
            Expect(installed.SetEquals(new[] { IgContent.UpgExecution, IgContent.UpgCommissarAttach }),
                $"Lord Commissar #{_heroUnit} installed [{string.Join(", ", installed)}] (expected {IgContent.UpgExecution}, {IgContent.UpgCommissarAttach})");
            Log.LogInfo($"[M24] HQ hero option gate now: {OptionGate(_hq, _hero).Text}");
            ShotAt(Pos(_heroUnit), 0.3f, "Lord Commissar");
        }

        private static void ExecutionUse()
        {
            _hp0 = Health(_heroUnit);
            var a = Ability(_heroUnit, IgContent.AbiExecution);
            Log.LogInfo($"[M24] Summary Execution before: health {_hp0}, state {a?.State}, enabled {a?.Enabled}, valid {a?.Valid}");
            ReadBefore();
            UseExecution();
        }

        private static void UseExecution()
        {
            Battle.Instance.RequestUseAbility(AbilityType.Buff, IgContent.AbiExecution, _heroUnit, Pos(_heroUnit) ?? default, new Vector2D(1f, 0f), false, false);
            Log.LogInfo($"[M24] using {IgContent.AbiExecution} on #{_heroUnit}");
        }

        private static void ExecutionCheck()
        {
            float hp = Health(_heroUnit), drop = _hp0 - hp;
            // 150 at AP 100 ignores armour; x1.4 if the +40 % buff is on when the damage resolves (ApplyAttackerBuffsToDamageStat)
            Expect(drop >= 100f && drop <= 220f, $"Summary Execution self-damage {drop:F1} ({_hp0:F0} -> {hp:F0}; expected 100..220)");
            var a = Ability(_heroUnit, IgContent.AbiExecution);
            Expect(a != null && (a.Value.State == AbilityState.Executing || a.Value.State == AbilityState.Cooldown),
                $"Summary Execution state {a?.State}, cooldown {a?.Cooldown:F1} (Executing or Cooldown expected)");
            ExpectStats("Summary Execution, he leads nobody", (_himself, ExecutionDamage, 0f), (_notLed, 0f, 0f));
        }

        private static void ExecutionCooldown()
        {
            var a = Ability(_heroUnit, IgContent.AbiExecution);
            Expect(a != null && a.Value.State == AbilityState.Cooldown && a.Value.Cooldown > 0f && a.Value.Cooldown <= 45f,
                $"Summary Execution 12 s after use: state {a?.State}, cooldown {a?.Cooldown:F1} (Cooldown, 0..45 expected)");
            ExpectStats("Summary Execution over", (_himself, 0f, 0f));
        }

        // ---- R8b: Voice of Command, when another hero plays ------------------------------------------------------

        // The Commander and the Veteran keep this vanilla ability; the Commissar has Summary Execution in its place. Its buff should give the
        // Guard within 40 m +100 % damage and -20 % damage taken for 20 s [V 7153 data]. By the code it reaches nobody: a buff for one target
        // with a tag filter, which no modifier system of these two stats takes [I]. No run has measured it, so the check is inferred.
        private const string AbiVoice = "abi_imp_commander_battlecry_multistep";
        private const float VoiceRange = 40f, VoiceDamage = 1f, VoiceTaken = -0.2f;
        private static readonly List<StatsBefore> _voice = new List<StatsBefore>();

        private static void VoiceSelect()
        {
            if (!Needs(_heroUnit >= 0 && HasAbilityAny(_heroUnit, AbiVoice), "Voice of Command (the Commissar has none)")) return;
            Select(_heroUnit);
            Quiet(5f);
        }

        private static void VoiceUse()
        {
            var at = Pos(_heroUnit) ?? default;
            _voice.Clear();
            foreach (var (id, name) in new[] { (IgContent.Cadians, "Cadians"), (IgContent.ShockTroops, "Shock Troops") })
                foreach (int u in Units(id)) if (Dist(Pos(u), at) <= VoiceRange - 5f) _voice.Add(new StatsBefore(name, u));
            if (!Needs(_voice.Count > 0, $"a Guard squad within {VoiceRange:F0} m of the hero")) return;
            Battle.Instance.RequestUseAbility(AbilityType.MultiStep, AbiVoice, _heroUnit, at, new Vector2D(1f, 0f), false, false);
            Log.LogInfo($"[M24] using {AbiVoice} on #{_heroUnit}; before: {string.Join("; ", _voice)}");
        }

        private static void VoiceCheck()
        {
            var a = Ability(_heroUnit, AbiVoice);
            foreach (var u in _voice)
            {
                var (_, ok, text) = Changed(u, VoiceDamage, VoiceTaken);
                ExpectI(ok, $"Voice of Command ({a?.State}, cooldown {a?.Cooldown:F1}): {text}");
            }
        }

        // ---- R9, R12, R13: the squads ---------------------------------------------------------------------------

        private static float SquadHp(int models, float perModel, float total) => _squadTotals ? total : perModel;

        private static void SwsSpawned()
        {
            var members = Members(_sws);
            string melta = IgContent.SwsCloned ? IgContent.MdlSwsMelta : IgContent.MeltaModel;
            int men = IgContent.SwsTroopers + 4;
            Expect(members.Count == men && Count(members, IgContent.Trooper) == IgContent.SwsTroopers && Count(members, IgContent.SergeantModel) == 1 && Count(members, melta) == 3,
                $"Special Weapons Squad #{_sws} members [{string.Join(", ", members)}] (expected {IgContent.SwsTroopers} lasguns, 1 sergeant, 3 x {melta})");
            // one melta weapon model per man: its damage is per shot, so one that the squad shares hits once for all three (runs up to m24b)
            var weapons = Weapons(_sws);
            int meltas = Count(weapons, IgContent.WpnSwsMelta);
            if (IgContent.SwsCloned)
                Expect(meltas == 3 && !weapons.Contains("wpn_imp_guardsman_meltagun"), $"Special Weapons Squad #{_sws} weapons [{string.Join(", ", weapons)}]: {meltas} meltaguns (expected 3, one per carrier)");
            else Log.LogInfo($"[M24] Special Weapons Squad #{_sws} weapons [{string.Join(", ", weapons)}] (vanilla models)");
            bool known = Stats(_sws, out float armour, out float health);
            float hp = SquadHp(men, 45f, 45f * men);
            Expect(known && Math.Abs(health - hp) <= 1f && Near(armour, 1f), $"Special Weapons Squad #{_sws}: max health {health}, armour {armour} (expected {hp}, 1)");
            if (IgContent.SwsCloned)
            {
                var w = WeaponSim(IgContent.WpnSwsMelta);
                Expect(w != null && w._armorPenetration == 10, $"{IgContent.WpnSwsMelta}: sim AP {w?._armorPenetration} (expected 10)");
            }
            Expect(Slots(_sws).Count == 0, $"Special Weapons Squad #{_sws}: {Slots(_sws).Count} upgrade slots (expected none)");
            ShotAt(Pos(_sws), 0.3f, "Special Weapons Squad");
        }

        // ---- R9: a volley of three meltaguns -------------------------------------------------------------------

        // Three carriers must do three times the damage of one: 240 a volley, 80 when they share the weapon. Measured on the target's
        // health, volley by volley. The three fire in step (no random part in the burst [V data]), so the first one usually tells. A man
        // who is being shoved in that tick loses his shot (SetPuppetAttackTarget 0078E600 leaves him out [V 7153]), so the best of three
        // volleys counts; a shared weapon never does more than one hit in any of them. The squad's seven lasguns add about 10 a volley.
        /// <summary>A volley in ticks, from its first hit on: less than half of the break after it (3 s, 49 ticks).</summary>
        private const int OneVolley = 24, MaxVolleys = 3;
        /// <summary>Seconds from the spawn request: both units on the field, the last volley begun.</summary>
        private const float VolleyFound = 6f, VolleyWait = 12f;
        private static bool _volleyOpen;
        private static string _volleyUnit, _volleySkip;
        private static List<int> _volleySquads, _volleyDreads;
        private static int _volleySquad, _volleyTarget, _volleyTick, _volleyFrom, _volleys;
        private static float _volleyAt, _volleyHp, _volleyLoss, _volleyBest, _volleyFirst;

        private static void VolleySpawn()
        {
            if (!Needs(IgContent.SwsCloned, "the melta volley (the squad runs on the vanilla models)")) return;
            _volleyUnit = Array.Find(VolleyTargets, id => { UnitSimulationData u = null; return AbstractSimulationData<UnitSimulationData>.TryGetEntry(id, out u) && u != null; });
            _volleySquad = _volleyTarget = _volleyTick = _volleyFrom = -1;
            _volleys = 0;
            _volleyBest = 0f;
            _volleySkip = _volleyUnit == null ? $"none of [{string.Join(", ", VolleyTargets)}] is registered" : null;
            if (_volleySkip != null) return;
            _volleySquads = Units(IgContent.SpecialWeapons);
            _volleyDreads = Units(_volleyUnit, Enemy);
            _volleyAt = _t;
            _volleyOpen = true;   // KillRaiders leaves the target alone
            // a second squad, spawned in place: the trained one stands behind a wall of the base, 40 m away. It must face the target: the
            // meltas shoot 70 degrees to each side (AttackConeAngle 140), and the direction is in radians from (0, -1) (FromRadian 03C5DC10)
            Battle.Instance.RequestSpawnUnit(IgContent.SpecialWeapons, (BattleSlotId)Slot, -1, VolleyStand, (float)(Math.PI / 2), 0f, EntitySpawnedSource.Debug, 1f);
            Battle.Instance.RequestSpawnUnit(_volleyUnit, (BattleSlotId)Enemy, -1, VolleySpot, 0f, 0f, EntitySpawnedSource.Debug, 1f);
            Log.LogInfo($"[M24] volley: spawning {IgContent.SpecialWeapons} at ({VolleyStand.X:F0}, {VolleyStand.Y:F0}) and {_volleyUnit} for slot {Enemy} at ({VolleySpot.X:F0}, {VolleySpot.Y:F0})");
        }

        private static int Newcomer(List<int> now, List<int> before)
        {
            int i = now.FindIndex(u => !before.Contains(u));
            return i < 0 ? -1 : now[i];
        }

        /// <summary>One sample of the target's health (every step, 0.2 s); true when the loss can be judged or never will be.</summary>
        private static bool VolleyRun()
        {
            if (_volleySkip != null) return true;
            if (_volleySquad < 0) _volleySquad = Newcomer(Units(IgContent.SpecialWeapons), _volleySquads);
            if (_volleyTarget < 0) _volleyTarget = Newcomer(Units(_volleyUnit, Enemy), _volleyDreads);
            float hp = Hp(_volleyTarget);
            if (_volleySquad < 0 || hp < 0f)
            {
                if (_volleyTick < 0 && _t - _volleyAt <= VolleyFound) return false;   // spawned a few ticks after the request
                _volleySkip = $"squad #{_volleySquad} and target #{_volleyTarget} on the field (health {hp:F0})";
                return true;
            }
            int tick = Battle.Instance.CurrentTick, gap = _volleyTick < 0 ? 0 : tick - _volleyTick;
            float drop = _volleyTick < 0 ? 0f : _volleyHp - hp;
            _volleyTick = tick;
            _volleyHp = hp;
            if (gap > OneVolley || (_volleyFrom >= 0 && tick - _volleyFrom > OneVolley)) _volleyFrom = -1;   // over, or a long frame may hide some of it
            if (gap <= OneVolley && _volleyFrom >= 0) _volleyLoss += drop;
            else if (gap <= OneVolley && drop >= 60f)   // the first hit of a volley
            {
                if (++_volleys == 1) _volleyFirst = _t - _volleyAt;
                _volleyFrom = tick;
                _volleyLoss = drop;
            }
            if (_volleyFrom >= 0) _volleyBest = Math.Max(_volleyBest, _volleyLoss);
            if (_volleyBest >= 2.5f * MeltaShot) return true;
            if (_volleyFrom >= 0 || (_volleys < MaxVolleys && _t - _volleyAt <= VolleyWait)) return false;
            if (_volleys == 0)
                _volleySkip = $"a melta hit on the target within {VolleyWait:F0} s: squad #{_volleySquad} and target #{_volleyTarget} {Dist(Pos(_volleySquad), Pos(_volleyTarget) ?? default):F0} m apart, health {hp:F0}";
            return true;
        }

        /// <summary>What one meltagun takes off the target a shot: its armour (6) is below the AP (10).</summary>
        private static float MeltaShot => WeaponSim(IgContent.WpnSwsMelta)?._damage ?? 80f;

        private static void VolleyCheck()
        {
            _volleyOpen = false;
            if (_volleySkip != null) Expect(false, "melta volley, precondition (test setup): " + _volleySkip);
            else
            {
                float times = _volleyBest / MeltaShot;
                Expect(times >= 2.5f && times <= 3.5f, $"three meltaguns do three times the damage of one: {_volleyBest:F0} off the target in the best of {_volleys} volley(s), {times:F1} x the {MeltaShot:F0} of one " +
                       $"(shared by the squad: 1.0 x); squad #{_volleySquad} with {Count(Weapons(_volleySquad), IgContent.WpnSwsMelta)} meltaguns, first hit {_volleyFirst:F1} s after the spawn");
            }
            // the later rows find the field as before
            foreach (int u in new[] { _volleyTarget, _volleySquad }) if (UnitOf(u) != null) Battle.Instance.RequestKillEntity(EntityType.Unit, u);
        }

        private static void KasrkinSpawned()
        {
            var members = Members(_kasrkin);
            string trooper = IgContent.KasrkinCloned ? IgContent.MdlKasrkin : IgContent.Trooper;
            string sgt = IgContent.KasrkinCloned ? IgContent.MdlKasrkinSgt : IgContent.SergeantModel;
            Expect(members.Count == 10 && Count(members, trooper) == 9 && Count(members, sgt) == 1,
                $"Kasrkin #{_kasrkin} members [{string.Join(", ", members)}] (expected 9 x {trooper}, 1 x {sgt})");
            var weapons = Weapons(_kasrkin);
            if (IgContent.KasrkinCloned)
                Expect(weapons.Contains(IgContent.WpnHellgun) && weapons.Contains(IgContent.WpnHellgunMoving)
                       && !weapons.Contains("wpn_imp_guardsman_lasgun") && !weapons.Contains("wpn_imp_guardsman_lasgun_moving"),
                    $"Kasrkin #{_kasrkin} weapons [{string.Join(", ", weapons)}] (hellguns, no lasgun)");
            bool known = Stats(_kasrkin, out float armour, out float health);
            float hp = IgContent.KasrkinCloned ? SquadHp(10, IgContent.KasrkinHp, 10f * IgContent.KasrkinHp) : SquadHp(10, 45f, 450f);
            float ar = IgContent.KasrkinArmour;
            Expect(known && Math.Abs(health - hp) <= 1f && Near(armour, ar), $"Kasrkin #{_kasrkin}: max health {health}, armour {armour} (expected {hp}, {ar})");
            LogSlots(_kasrkin, "Kasrkin");
            var slots = Slots(_kasrkin);
            if (IgContent.KasrkinSlots)
            {
                var want = new List<string>(Array.ConvertAll(IgContent.KasrkinWeapons, IgContent.WeaponUpgrade));
                want.Sort(StringComparer.Ordinal);
                var equipment = slots.FindAll(s => s.SlotTag == "equipment");
                // M2.6: plus the pre-installed Krak slot when Krak Grenades loaded
                bool ok = slots.Count == (IgContent.KrakReady ? 3 : 2) && equipment.Count == 2 && (!IgContent.KrakReady || KrakSlot(slots));
                foreach (var s in equipment)
                {
                    var opts = new List<string>(OptionNames(s).Split(','));
                    opts.Sort(StringComparer.Ordinal);
                    ok &= string.Join(",", opts) == string.Join(",", want);
                }
                Expect(ok, $"Kasrkin #{_kasrkin}: {equipment.Count} equipment slots of {slots.Count}, each offering [{string.Join(", ", want)}]");
            }
            else Expect(slots.Count == (IgContent.KrakReady ? 1 : 0) && (!IgContent.KrakReady || KrakSlot(slots)),
                $"Kasrkin #{_kasrkin}: {slots.Count} upgrade slots (expected {(IgContent.KrakReady ? "the Krak slot only" : "none")}: no wargear)");
            ShotAt(Pos(_kasrkin), 0.3f, "Kasrkin");
        }

        /// <summary>M2.6: one "ability" slot holding Krak Grenades.</summary>
        private static bool KrakSlot(List<EntityUpgradeSlot> slots) =>
            slots.FindAll(s => s.SlotTag == "ability" && s.SlottedUpgrade != UpgradeOptionId.Invalid && OptionName(s.SlottedUpgrade) == IgContent.UpgKrak).Count == 1;

        private static bool KasrkinBuy()
        {
            if (!Needs(IgContent.KasrkinSlots, "the Kasrkin equipment slots")) return true;
            string weapon = Array.IndexOf(IgContent.KasrkinWeapons, "plasmagun") >= 0 ? "plasmagun" : IgContent.KasrkinWeapons[0];
            _plasmaUpgrade = IgContent.WeaponUpgrade(weapon);
            return Buy(_kasrkin, _plasmaUpgrade);
        }

        /// <summary>The Guard price of an M2.3 weapon copy (IgContent.GuardsmanWeapons).</summary>
        private static float PriceOf(string upgrade, bool requisition)
        {
            foreach (var (w, r, p, _) in IgContent.GuardsmanWeapons)
                if (IgContent.WeaponUpgrade(w) == upgrade) return requisition ? r : p;
            return -1f;
        }

        private static void CommandSquadSpawned()
        {
            var members = Members(_cmd);
            string sgt = IgContent.CommandSquadCloned ? IgContent.MdlCmdSgt : IgContent.SergeantModel;
            string plasma = IgContent.CommandSquadCloned ? IgContent.MdlCmdPlasma : IgContent.PlasmaModel;
            Expect(members.Count == 5 && Count(members, sgt) == 4 && Count(members, plasma) == 1,
                $"Command Squad #{_cmd} members [{string.Join(", ", members)}] (expected 4 x {sgt}, 1 x {plasma})");
            bool known = Stats(_cmd, out float armour, out float health);
            float hp = IgContent.CommandSquadCloned ? SquadHp(5, 60f, 300f) : SquadHp(5, 45f, 225f);
            Expect(known && Math.Abs(health - hp) <= 1f && Near(armour, 2f), $"Command Squad #{_cmd}: max health {health}, armour {armour} (expected {hp}, 2)");
            // M2.6: the ready orders and the Auspex skull, pre-installed (none without them)
            var want = new List<string>();
            if (IgContent.OrdersReady) foreach (var k in IgContent.OrderKeys) want.Add(IgContent.OrderUpgrade(k));
            if (IgContent.AuspexReady) want.Add(IgContent.UpgAuspex);
            var got = Slots(_cmd).ConvertAll(s => OptionName(s.SlottedUpgrade));
            Expect(SameSet(got, want), $"Command Squad #{_cmd}: slots [{string.Join(", ", got)}] (expected [{string.Join(", ", want)}])");
            if (IgContent.CommandSquadMedic)
            {
                Expect(HasAbilityAny(_cmd, IgContent.AbiMedic), $"Command Squad #{_cmd} has {IgContent.AbiMedic}");
                var a = Ability(_cmd, IgContent.AbiMedic);
                Log.LogInfo($"[M24] medic: state {a?.State}, enabled {a?.Enabled}, valid {a?.Valid}; abilities [{string.Join(", ", Abilities(_cmd).ConvertAll(x => x.Id))}]");
            }
            ShotAt(Pos(_cmd), 0.3f, "Command Squad");
        }

        /// <summary>Optional medic measurement [I]: a small test explosion on the squad, then its health 1 s and 5 s later.</summary>
        private static void MedicHit()
        {
            _medicHit = false;
            if (!IgContent.CommandSquadMedic) { Log.LogInfo("[M24] skipped: the medic heal (medic off)"); _stopRow = true; return; }
            _members0 = MemberCount(_cmd);
            _medicH0 = Health(_cmd);
            var at = Pos(_cmd);
            if (!at.HasValue) { Log.LogInfo("[M24] skipped: the medic heal (no squad position)"); _stopRow = true; return; }
            // never an empty or unregistered id (TestExplosions)
            if (_testExplosion == "") { Log.LogInfo("[M24] skipped: the medic heal (no explosion id)"); _stopRow = true; return; }
            // owner, identifier, origin, direct hit, force, radius, blast damage, AP, invulnerability penetration, force randomness, delay
            Battle.Instance.RequestCreateExplosion(-1, _testExplosion, at.Value, -1, 0f, 3f, 20f, 0f, 0f, 0f, 0f);
            _medicHit = true;
            Log.LogInfo($"[M24] test explosion {_testExplosion} on the Command Squad #{_cmd}: health {_medicH0}, {_members0} members");
        }

        private static void MedicAfterHit()
        {
            _medicH1 = Health(_cmd);
            Log.LogInfo($"[M24] Command Squad health 1 s after the explosion: {_medicH0} -> {_medicH1}");
        }

        private static void MedicCheck()
        {
            float h2 = Health(_cmd);
            if (!_medicHit || _medicH1 >= _medicH0 - 0.5f) { Log.LogInfo($"[M24] skipped: the medic heal (no test damage: {_medicH0} -> {_medicH1} -> {h2})"); return; }
            // 4 HP per s; the out-of-combat heal pauses 10 s after damage, so this is the medic
            ExpectI(h2 - _medicH1 >= 8f, $"medic heals in combat: health {_medicH1} -> {h2} in 4 s (+8 or more expected)");
            int n = MemberCount(_cmd);
            ExpectI(n <= _members0, $"medic revives nobody: {_members0} -> {n} members");
        }

        // ---- R13b: Flak Armour (beside the rows) -------------------------------------------------------------

        private static readonly (Func<string> Id, Func<float> Base, float Delta)[] FlakSquads =
        {
            (() => IgContent.Cadians, () => 1f, 2f),
            (() => IgContent.ShockTroops, () => 1f, 1f),
            (() => IgContent.SpecialWeapons, () => 1f, 1f),
            (() => IgContent.Kasrkin, () => IgContent.KasrkinArmour, 1f),
            (() => IgContent.CommandSquad, () => 2f, 1f),
        };

        private static void FlakStart()
        {
            if (!Needs(IgContent.TiersReady && IgContent.BarracksHostsResearch && _barracks >= 0, "Flak Armour at the Infantry Command")) return;
            ArmourBefore.Clear();
            foreach (var (id, _, _) in FlakSquads) ArmourBefore[id()] = SquadArmour(id());
            Log.LogInfo($"[M24] armour before Flak Armour: {string.Join(", ", new List<string>(ArmourBefore.Keys).ConvertAll(k => $"{k} {ArmourBefore[k]}"))}");
            StartResearch(_barracks, IgContent.ResFlak);
            _flakStartedAt = _t;
        }

        private static bool FlakDone() => Battle.ResearchSystem.IsResearched((BattleSlotId)Slot, IgContent.ResFlak);

        /// <summary>Read at the deadline, not after the pause that follows it.</summary>
        private static bool _flakInTime;

        private static void FlakCheck()
        {
            if (!_flakInTime) { Expect(false, $"Flak Armour researched within {FlakBudget:F0} s (t={_t:F0}s)"); return; }
            foreach (var (id, @base, delta) in FlakSquads)
            {
                string unit = id();
                if (Units(unit).Count == 0) { Log.LogInfo($"[M24] skipped: Flak Armour on {unit} (none on the field)"); continue; }
                float before = ArmourBefore.TryGetValue(unit, out var b) ? b : -1f, after = SquadArmour(unit);
                Expect(Near(before, @base()) && Near(after, @base() + delta),
                    $"Flak Armour on {unit}: armour {before} -> {after} (expected {@base()} -> {@base() + delta})");
            }
        }

        /// <summary>The armour of the slot's squads with this id if they all agree, else -1.</summary>
        private static float SquadArmour(string unit)
        {
            float found = float.NaN;
            foreach (int u in Units(unit))
            {
                if (!Stats(u, out float armour, out float _)) return -1f;
                if (float.IsNaN(found)) found = armour;
                else if (!Near(found, armour)) return -1f;
            }
            return float.IsNaN(found) ? -1f : found;
        }

        // ---- R14, R15: attach the hero ------------------------------------------------------------------------

        /// <summary>The attach worked; without it the reads while he leads, and after it, would say nothing about his buffs.</summary>
        private static bool _leads;

        /// <summary>The hero joins the squad and leaves it again. With the Commissar, Iron Will is measured on the way: on the squad while he
        /// leads it and after he left, on himself and on a squad he does not lead. whileHeLeads: further steps before he leaves.</summary>
        private static Seq AttachRow(string name, Func<int> target, bool ready, string what, params StepDef[] whileHeLeads)
        {
            var steps = new List<StepDef>
            {
                Do(() =>
                {
                    _leads = false;
                    if (!Needs(ready && _heroUnit >= 0 && target() >= 0, $"the hero and the {what}")) return;
                    int t = target();
                    if (_commissar) ReadBefore(what, t);
                    _attachTries = 0;
                    var own = Members(_heroUnit);
                    _heroModel = own.Count == 1 ? own[0] : null;
                    Select(_heroUnit);
                    Quiet(3f);
                    // a player attaches by right-clicking the squad: a move aimed at it fires the hero's attach ability
                    // (AbilityTag Attach, auto-executed on such an order); m24 run 1 sent only RequestUseAbility, which
                    // left the hero unattached
                    MoveHeroTo(t, aimAt: true);
                    Log.LogInfo($"[M24] attaching hero #{_heroUnit} to the {what} #{t} (move aimed at the squad); attach ability {AttachState()}");
                }),
                Retry(3f, () =>
                {
                    int t = target();
                    if (Attached(t)) return true;
                    if (++_attachTries >= 10) return true;  // the next step reports the failure with the readings
                    float d = Dist(Pos(_heroUnit), Pos(t) ?? default);
                    Select(_heroUnit);
                    if (d <= 9f && _attachTries % 2 == 0)
                    {
                        // fallback: the explicit ability request, in range
                        Battle.Instance.RequestUseAbility(AbilityType.MultiStep, "abi_imp_commander_attach_character", t, Pos(t) ?? default, new Vector2D(1f, 0f), false, false);
                        Log.LogInfo($"[M24] hero #{_heroUnit} {d:F1} from the {what}, not attached; ability request sent (attach ability {AttachState()})");
                    }
                    else
                    {
                        MoveHeroTo(t, aimAt: true);
                        Log.LogInfo($"[M24] hero #{_heroUnit} {d:F1} from the {what}, not attached; move aimed at #{t} again (attach ability {AttachState()})");
                    }
                    return false;
                }, every: 3f, tries: 10),
                After(1f, () =>
                {
                    int t = target();
                    _leads = Attached(t);
                    Expect(_leads, $"hero #{_heroUnit} leads the {what} #{t}: {AttachReading(t)}");
                    if (_commissar && _leads)
                    {
                        Log.LogInfo($"[M24] Iron Will while he leads the {what}: {IronWill()}");
                        ExpectStats($"Iron Will, he leads the {what}", (_led, IronWillDamage, IronWillTaken), (_himself, 0f, 0f), (_notLed, 0f, 0f));
                    }
                    ShotAt(Pos(t), 0.3f, $"hero leads the {what}");
                }),
            };
            steps.AddRange(whileHeLeads);
            steps.Add(After(whileHeLeads.Length > 0 ? 0f : 3f, () =>   // after the plan screenshot
            {
                Battle.Instance.RequestDetachUnit(_heroUnit);
                Log.LogInfo($"[M24] detaching hero #{_heroUnit}");
            }));
            steps.Add(After(2f, () =>
            {
                Expect(!Attached(target()) && Members(_heroUnit).Count == 1, $"hero #{_heroUnit} detached from the {what}: {AttachReading(target())}");
                if (!_commissar || !_leads) return;
                Log.LogInfo($"[M24] Iron Will after he left the {what}: {IronWill()}");
                ExpectStats($"Iron Will over, he left the {what}", (_led, 0f, 0f));
            }));
            return Row(0f, name, steps.ToArray());
        }

        /// <summary>Iron Will as the game keeps it; for the log, to tell an ability that applied nothing from a buff no system took. The state proves
        /// nothing: an endless passive reads Executing whether he leads or not. IsAttachedUnitBuffed follows the squad
        /// (BuffAbilitySubSystem.PlanExecutionInternal 7153 00921970). Never throws: he must not stay attached for a log line.</summary>
        private static string IronWill()
        {
            try
            {
                AbilityId id = AbilityId.Invalid;
                AbstractAbilityState s = null;
                if (!Battle.AbilitySystem.HasAbility(AbilityType.Buff, _heroUnit, IgContent.AbiCommissarAttach, out id, false)
                    || !Battle.AbilitySystem.TryGetAbility(AbilityType.Buff, id, out s) || s == null) return "not found";
                return $"{s.State}, a led squad buffed: {s.TryCast<BuffAbilityState>()?.IsAttachedUnitBuffed}";
            }
            catch (Exception e) { return "not readable: " + e.Message; }
        }

        // ---- R15: Summary Execution while he leads ----------------------------------------------------------------

        private static bool _ledExecution;
        private static float _ledHp0;
        private static int _ledModels0;

        private static void LedExecutionUse()
        {
            _ledExecution = _commissar && _leads;
            if (!_ledExecution) return;   // another hero, or the attach failed (reported above)
            var a = Ability(_heroUnit, IgContent.AbiExecution);
            _ledExecution = a?.State == AbilityState.ReadyToExecute;
            Expect(_ledExecution, $"Summary Execution ready again while he leads the squad: {a?.State}, cooldown {a?.Cooldown:F1} (used in R8, 45 s cooldown)");
            if (!_ledExecution) return;
            _hp0 = Hp(_heroUnit);
            _ledHp0 = Hp(_cmd);
            _ledModels0 = MemberCount(_heroUnit);
            UseExecution();
        }

        private static void LedExecutionCheck()
        {
            if (!_ledExecution) return;
            ExpectStats("Summary Execution while he leads", (_led, IronWillDamage + ExecutionDamage, IronWillTaken), (_himself, ExecutionDamage, 0f), (_notLed, 0f, 0f));
            LogLedHealth("1.5 s after");
        }

        private static void LedExecutionOver()
        {
            if (!_ledExecution) return;
            ExpectStats("Summary Execution over, Iron Will goes on", (_led, IronWillDamage, IronWillTaken), (_himself, 0f, 0f));
            LogLedHealth("12 s after");
        }

        /// <summary>For the log: who pays. A hit on a hero who leads a squad is split (DamageModel.DetermineDamageSplit 7153 03288E60): two thirds of
        /// the 150 go to the squad, more when it is much healthier than he is.</summary>
        private static void LogLedHealth(string when) =>
            Log.LogInfo($"[M24] the price of Summary Execution {when}: he {_hp0:F0} -> {Hp(_heroUnit):F0}, the squad {_ledHp0:F0} -> {Hp(_cmd):F0}, " +
                        $"{_ledModels0} -> {MemberCount(_heroUnit)} models");

        private static int _attachTries;
        private static string _heroModel;

        /// <summary>An attach merges the two units: the hero's unit takes the squad's members (the HUD shows the hero card
        /// with 11/11 for the Kasrkin) and leaves the squad none (run 3: 11 and 0), or the squad takes the hero's model. A squad
        /// that still has its members is not led by him, whoever else he leads. Unit.AttachedToUnit / AttachedUnit stay
        /// empty for this merge (m24 runs 1-2, while the screenshot showed the hero leading the Kasrkin).</summary>
        private static bool Attached(int squad)
        {
            var hero = Members(_heroUnit);
            var sq = Members(squad);
            return (hero.Count > 1 && sq.Count == 0) || (_heroModel != null && sq.Contains(_heroModel));
        }

        private static string AttachReading(int squad)
        {
            var hero = Members(_heroUnit);
            var sq = Members(squad);
            return $"hero unit {hero.Count} members [{string.Join(", ", hero)}], squad {sq.Count} members (hero model {_heroModel ?? "?"} in the squad: {(_heroModel != null && sq.Contains(_heroModel))})";
        }

        /// <summary>RequestMove acts on the selection (the hero); aimAt passes the squad as the order's target entity,
        /// as a right-click on it does.</summary>
        private static void MoveHeroTo(int unit, bool aimAt = false)
        {
            var at = Pos(unit);
            if (!at.HasValue) return;
            Battle.Instance.RequestMove(at.Value, new Vector2D(1f, 0f), aimAt ? unit : -1, false);
        }

        private static string AttachState()
        {
            var a = Ability(_heroUnit, "abi_imp_commander_attach_character");
            return a == null ? "not found" : $"{a.Value.State}, valid {a.Value.Valid}";
        }

        // ---- R16: the Kasrkin plasma gun --------------------------------------------------------------------

        private static void KasrkinPlasma()
        {
            if (!Needs(IgContent.KasrkinSlots && _plasmaAt >= 0 && _kasrkin >= 0, "the Kasrkin purchase")) return;
            var installed = EquipmentInstalled(_kasrkin);
            Expect(installed.SetEquals(new[] { _plasmaUpgrade }), $"Kasrkin #{_kasrkin} equipment [{string.Join(", ", installed)}] (expected {_plasmaUpgrade})");
            var members = Members(_kasrkin);
            string weapon = _plasmaUpgrade.Replace("upg_imp_guardsman_", "").Replace("_skm", "");
            string special = IgContent.KasrkinCloned ? IgContent.KasrkinCarrier(weapon) : IgContent.Carrier(weapon);
            string trooper = IgContent.KasrkinCloned ? IgContent.MdlKasrkin : IgContent.Trooper;
            string sgt = IgContent.KasrkinCloned ? IgContent.MdlKasrkinSgt : IgContent.SergeantModel;
            Expect(Count(members, special) == 1 && Count(members, sgt) == 1 && Count(members, trooper) == 8,
                $"Kasrkin #{_kasrkin} members after the purchase [{string.Join(", ", members)}] (expected 1 x {special}, 1 x {sgt}, 8 x {trooper})");
            if (IgContent.KasrkinCloned && special == IgContent.KasrkinCarrierId(weapon))
            {
                bool known = Stats(_kasrkin, out float _, out float health);
                float hp = SquadHp(10, IgContent.KasrkinHp, 10f * IgContent.KasrkinHp);
                Expect(known && Math.Abs(health - hp) <= 1f, $"Kasrkin #{_kasrkin}: max health {health} after the purchase (expected {hp}: the gunner stays a Kasrkin)");
            }
            ShotAt(Pos(_kasrkin), 0.3f, "Kasrkin with a plasma gun");
        }

        // ---- R10, R11, R17, R18: the battery ------------------------------------------------------------------

        private static void TacticaGates()
        {
            foreach (var (id, ready) in new[] { (IgContent.Kasrkin, IgContent.KasrkinReady), (IgContent.CommandSquad, IgContent.CommandSquadReady) })
            {
                if (!ready) continue;
                var g = OptionGate(_barracks, id);
                Expect(g.Has && g.All, $"{id} option open with Tactica Control: {g.Text}");
            }
            if (IgContent.BatteryReady)
            {
                var b = ConGate(IgContent.ConBattery);
                Expect(b.Has && b.All && b.Count == 2 && b.Parts[0] && b.Parts[1], $"battery gates open with Tactica Control: {b.Text}");
            }
        }

        private static void BatteryPlaced()
        {
            ExpectPaid("battery placed", 400f, 60f);
            var found = Structures(IgContent.BatteryBuilt);
            var ghost = found.Find(b => Dist(b.At, Battery1At) <= 15f);
            _battery1 = ghost.At.HasValue ? ghost.Id : -1;
            Expect(_battery1 >= 0 && ghost.Phase == StructurePhase.GhostPreview, $"battery ghost at the target: {Describe(found, Battery1At)}");
            ShotAt(Battery1At, float.NaN, "battery ghost (and the placement outline)");
        }

        private static void BatteryFirstPhase()
        {
            var p = Phase(_battery1);
            Expect(p == StructurePhase.ConstructionSite, $"battery #{_battery1} after its ghost: {p} (ConstructionSite expected; FinishedStructure would be an instant build)");
            if (p != StructurePhase.ConstructionSite) _stopRow = true;
        }

        private static bool BatteryBuilder()
        {
            StructureId site = StructureId.Invalid, building = StructureId.Invalid;
            bool own = Battle.StructureSystem.IsStructure(_battery1, out site);
            bool working = _enginseer >= 0 && Battle.ConstructorSystem.TryGetStructureUnderConstruction(_enginseer, out building);
            if (!own || !working || building != site) return false;
            Expect(true, $"Enginseer #{_enginseer} building the battery #{_battery1}");
            ShotAt(Pos(_battery1), float.NaN, "battery site");
            return true;
        }

        private static void BatteryFinished()
        {
            float range = MaxRange(_battery1);
            Expect(Math.Abs(range - BatteryRange) <= 0.5f, $"battery #{_battery1} max weapon range {range} (expected {BatteryRange})");
            Expect(Near(SimRange(IgContent.BatteryWeapon), BatteryRange) && Near(SimRange("wpn_imp_ordnance_bombast"), 50f),
                $"sim ranges: {IgContent.BatteryWeapon} {SimRange(IgContent.BatteryWeapon)}, wpn_imp_ordnance_bombast {SimRange("wpn_imp_ordnance_bombast")} (expected {BatteryRange}, 50)");
            bool known = Stats(_battery1, out float armour, out float health);
            ExpectI(known && Near(health, 3000f) && Near(armour, 4f), $"battery #{_battery1}: max health {health}, armour {armour} (expected 3000, 4)");
            var g = ConGate(IgContent.ConBattery);
            Expect(g.Count == 2 && g.Parts[0] && g.Parts[1], $"battery gates with one battery: {g.Text}");
            ShotAt(Pos(_battery1), float.NaN, "battery finished");
        }

        /// <summary>The battery's card, clicked with two of three batteries placed: the placement mode opens and stays open while
        /// the third one is ordered, as it does for a player who holds the queue key.</summary>
        private static void OpenBatteryPlacement()
        {
            _placement = null;
            var items = Hud()?.Construction?.ConstructionItems;
            for (int i = 0; items != null && i < items.Count && _placement == null; i++)
            {
                var card = items[i]?.TryCast<ConstructionItemViewModel>();
                if (card?.Identifier != IgContent.ConBattery) continue;
                card.OnClick();
                _placement = card._constructionPlacementInputMode;
            }
            Expect(_placement != null && _placement.Active, "the battery's card opens the placement mode with two batteries placed");
        }

        /// <summary>The click after that (IgHud.PlacementLimit): refused, the placement ends. Without the hook a fourth battery
        /// would be placed where the cursor is. Over the HUD or the minimap the game ignores the click, hook or not.</summary>
        private static void ClickPastTheLimit()
        {
            if (_placement == null) return;
            if (_placement.IsOverMiniMap() || _placement.PickingSystem?.OverUI != false)
            {
                Log.LogInfo("[M24] not judged: the placement click at the limit and the end of the placement mode (the cursor is over the HUD, cancelled without a click)");
                _placement.CancelBuildingPlacement(false, false);
                _placement = null;   // PlacementEnded judges what a click did, not this cleanup
                return;
            }
            int before = IgHud.PlacementLimit.Cancelled;
            _placement._placementButtonPressed = true;   // the press; the release places
            _placement.LeftMouseButton(false, false);
            Expect(IgHud.PlacementLimit.Cancelled == before + 1, "a placement click past the battery limit is refused");
        }

        private static void PlacementEnded()
        {
            if (_placement != null) Expect(!_placement.Active, "the placement mode ended after the click");   // LimitCheck: still 3 batteries
            _placement = null;
        }

        private static void LimitCheck()
        {
            var found = Structures(IgContent.BatteryBuilt);
            Expect(found.Count == 3, $"3 batteries placed: {Describe(found, Battery1At)}");
            var g = ConGate(IgContent.ConBattery);
            Expect(g.Has && !g.All && g.Count == 2 && g.Parts[0] && !g.Parts[1], $"battery limit closed at 3 (ghosts and sites count): {g.Text}");
            ExpectPaid("two more batteries", 800f, 120f);
            var finished = found.Find(b => b.Phase == StructurePhase.FinishedStructure && b.At.HasValue);
            _batteryKilled = finished.At.HasValue ? finished.Id : -1;
            if (_batteryKilled < 0) { Log.LogInfo("[M24] skipped: the limit reopening (no finished battery)"); _stopRow = true; return; }
            Log.LogInfo($"[M24] destroying the finished battery #{_batteryKilled}");
            Battle.Instance.RequestKillEntity(EntityType.Structure, _batteryKilled);
            _killAt = _t;
        }

        private static void LimitAfterKill()
        {
            // exactly two: the gate reopens at two, and only from there can R20 tell whether the stratagem's battery counts. No
            // longer a skip: the kill request on a structure worked in every m24 run
            var left = Structures(IgContent.BatteryBuilt);
            Expect(left.Count == 2 && !left.Exists(b => b.Id == _batteryKilled), $"battery #{_batteryKilled} destroyed, two left: {Describe(left, Battery1At)}");
            if (left.Count > 2) return;
            var g = ConGate(IgContent.ConBattery);
            Expect(g.All, $"battery limit open again with {left.Count} batteries: {g.Text}");
        }

        // ---- R20, R21: stratagems -----------------------------------------------------------------------------

        private static void FortSend()
        {
            if (!Needs(Cost.ContainsKey(IgContent.StratFortification), "the Field Fortification")) return;
            _fortGate0 = ConGate(IgContent.ConBattery).All;
            _fortBuilt0 = IgContent.BatteryReady ? Structures(IgContent.BatteryBuilt).Count : -1;
            Snapshot();
            Quiet(3.5f);
            Trigger(IgContent.StratFortification, FortAt, new Vector2D(0f, 1f), IgContent.Battery);
        }

        private static void FortCheck()
        {
            ExpectCp("Field Fortification", Cost[IgContent.StratFortification]);
            var found = Structures(IgContent.Battery);
            var b = found.Find(x => x.Phase == StructurePhase.FinishedStructure && Dist(x.At, FortAt) <= 15f);
            Expect(b.At.HasValue, $"Field Fortification battery placed finished at the target: {Describe(found, FortAt)}");
            if (b.At.HasValue)
            {
                float want = IgContent.BatteryRangeOnStratagem && IgContent.BatteryWeaponReady ? BatteryRange : 50f;
                float range = MaxRange(b.Id);
                Expect(Math.Abs(range - want) <= 0.5f, $"Field Fortification battery #{b.Id} max weapon range {range} (expected {want})");
            }
            if (IgContent.BatteryReady)
            {
                // the limit gate only tells 2 counted batteries (open) from 3 (closed): a counted stratagem battery shows only
                // when the gate was open with BatteryLimit - 1 built batteries
                bool g = ConGate(IgContent.ConBattery).All;
                if (_fortGate0 && _fortBuilt0 == IgContent.BatteryLimit - 1)
                    Expect(g, $"the stratagem battery does not count toward the limit: gate {_fortGate0} -> {g} with {_fortBuilt0} built batteries");
                else
                    Log.LogInfo($"[M24] skipped: the stratagem battery and the limit (gate {_fortGate0} with {_fortBuilt0} built batteries before; " +
                                $"testable only open with {IgContent.BatteryLimit - 1}); gate now {g}");
            }
            ShotAt(FortAt, float.NaN, "Field Fortification");
        }

        /// <summary>The Kasrkin before the order: +30 % damage and +20 % experience for the units that stand in the area when it is given.</summary>
        private static StatsBefore _ordered;
        private static float _xpRate0;

        private static void IronSend()
        {
            if (!Needs(_commissar && Cost.ContainsKey(IgContent.StratIronDiscipline) && _kasrkin >= 0, "the Lord Commissar's Iron Discipline (and the Kasrkin)")) return;
            Snapshot();
            Quiet(2.5f);
            _ordered = new StatsBefore("Kasrkin", _kasrkin);
            _xpRate0 = XpRate(_kasrkin);
            Log.LogInfo($"[M24] before Iron Discipline: {_ordered}, experience x{_xpRate0:F2}");
            Trigger(IgContent.StratIronDiscipline, Pos(_kasrkin) ?? FortAt, new Vector2D(1f, 0f));
        }

        private static void IronCheck()
        {
            var s = Strat(IgContent.StratIronDiscipline);
            ExpectCp("Iron Discipline", Cost[IgContent.StratIronDiscipline], s != null && s.State != StratagemState.ReadyToExecute, $"state {s?.State}");
            ExpectStats("Iron Discipline", (_ordered, 0.3f, 0f));
            float xp = XpRate(_kasrkin);
            ExpectI(_xpRate0 >= 0f && Near(xp - _xpRate0, 0.2f), $"Iron Discipline: {_ordered.Name} earn experience x{_xpRate0:F2} -> x{xp:F2} (expected {Share(0.2f)})");
            ShotAt(Pos(_kasrkin), float.NaN, "Iron Discipline");
        }

        // ---- R22: isolation, R23: end --------------------------------------------------------------------------

        private static readonly string[] NewUnits = { IgContent.SpecialWeapons, IgContent.Kasrkin, IgContent.CommandSquad, IgContent.Commissar };

        private static void Isolation()
        {
            var ork = new List<string>();
            var hqs = new IlList();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)Enemy, hqs);
            var ps = Battle.ProductionSystem;
            ProductionProviderId provider = ProductionProviderId.Invalid;
            if (hqs.Count > 0 && ps.IsProductionProvider(hqs[0], out provider))
            {
                var options = new Il2CppSystem.Collections.Generic.List<ProductionOptionId>();
                ps.GetAvailableProductionOptionsFill(provider, options);
                for (int i = 0; i < options.Count; i++) ork.Add(ps.GetProductionOption(options[i])?.Identifier);
            }
            Expect(hqs.Count > 0 && !ork.Exists(x => Array.IndexOf(NewUnits, x) >= 0), $"the Ork HQ ({hqs.Count}) builds none of the new units: {ork.Count} options [{string.Join(", ", ork)}]");
            ConstructionOptionModel m = null;
            Expect(!Battle.ConstructionSystem.TryGetConstructionOptionByIdentifier((BattleSlotId)Enemy, IgContent.ConBattery, out m), $"slot 2 has no {IgContent.ConBattery}");
            foreach (var id in new[] { IgContent.UpgExecution, IgContent.UpgCommissarAttach })
            {
                UpgradeOptionId o = UpgradeOptionId.Invalid;
                Expect(!Battle.UpgradeSystem.TryGetUpgradeOptionId((BattleSlotId)Enemy, id, out o), $"slot 2 has no {id}");
            }
            var units = new List<string>();
            foreach (var id in NewUnits) { int n = Units(id, Enemy).Count; if (n > 0) units.Add($"{id} x {n}"); }
            Expect(units.Count == 0, $"slot 2 has none of the new units{(units.Count > 0 ? ": " + string.Join(", ", units) : "")}");
            var enemy = SlotStratagems(Enemy);
            Expect(!enemy.Exists(x => (x ?? "").StartsWith("strat_imp_")), $"slot 2 has no Guard stratagem: [{string.Join(", ", enemy)}]");
            string now = VanillaReads(check: false);
            Expect(_vanilla != null && now == _vanilla, _vanilla == now ? "vanilla reads unchanged since the setup" : $"vanilla reads changed: {_vanilla} -> {now}");
            int orkHqs = OrkHqs();
            Expect(orkHqs == 1, $"the Ork HQ stands ({orkHqs})");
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

        /// <summary>What the slot paid since the snapshot, in a two-sided band (m23's: the income of the window is allowed).</summary>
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

        private static void ExpectCp(string what, float drop, bool alsoOk = true, string also = "")
        {
            float d = Base.BaseCp - Cp();
            Expect(Math.Abs(d - drop) <= 0.5f && alsoOk, $"{what}: CP {-d:+0.0;-0.0;0.0} (expected {-drop:+0;-0;0}){(also != "" ? "; " + also : "")}");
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

        // ---- stratagems (m23's) ----------------------------------------------------------------------------------

        private static StratagemModel Strat(string id, int slot = Slot)
        {
            StratagemModel s = null;
            return Battle.StratagemSystem.TryGetStratagemForIdentifier((BattleSlotId)slot, id, out s) ? s : null;
        }

        private static List<string> SlotStratagems(int slot)
        {
            var ids = new Il2CppSystem.Collections.Generic.List<StratagemId>();
            Battle.StratagemSystem.FillBattleSlotStratagemsInto((BattleSlotId)slot, ids);
            var r = new List<string>();
            for (int i = 0; i < ids.Count; i++) r.Add(Battle.StratagemSystem.GetStratagemIdentifier(ids[i]));
            return r;
        }

        /// <summary>What the HUD button sends (m23's Trigger): global, ground or construction; the list fallback adds the
        /// non-blittable struct through IList.Add.</summary>
        private static void Trigger(string id, Vector2D? at, Vector2D dir, string structure = "")
        {
            var info = new StratagemTargetInputInfo(-1, at ?? Vector2D.Void, at.HasValue ? dir : Vector2D.Void, structure ?? "");
            var game = Hud()?.StratagemModule?.Game ?? Svc.Get<KingArt.GameLib.Game>();
            string path = "Game.TriggerStratagem";
            if (game != null) game.TriggerStratagem((BattleSlotId)Slot, id, info, false, false);
            else
            {
                var l = new Il2CppSystem.Collections.Generic.List<StratagemTargetInputInfo>();
                l.System_Collections_IList_Add(info);
                Battle.Instance.RequestTriggerStratagem((BattleSlotId)Slot, id, l, false, false);
                path = "Battle.RequestTriggerStratagem";
            }
            Log.LogInfo($"[M24] trigger {id} at {(at.HasValue ? $"({at.Value.X:F1}, {at.Value.Y:F1})" : "-")} structure '{structure}' via {path}; CP {Cp():F2}");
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
                    Log.LogInfo($"[M24] IgHud holds no context menu; the InGameHud view model {(hud == null ? "is not there either" : "is used")}");
                }
                return hud?.SelectedEntityContextMenu;
            }
            catch (Exception e)
            {
                Log.LogWarning("[M24] no InGameHud view model: " + e.Message);
                return null;
            }
        }

        // ---- abilities, buffs, ranges -------------------------------------------------------------------------

        private static readonly AbilityType[] AbilityTypes =
            { AbilityType.Buff, AbilityType.MultiStep, AbilityType.TriggerWeapon, AbilityType.Charge, AbilityType.Aid, AbilityType.Retreat };

        /// <summary>Every ability of an entity: per type, HasAbility(type, entity, List&lt;AbilityId&gt;) (AbilityId is an enum: the
        /// generic list is safe), then TryGetAbility. AbstractAbilityState is a class.</summary>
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
            foreach (var type in AbilityTypes)
            {
                AbilityId id = AbilityId.Invalid;
                if (Battle.AbilitySystem.HasAbility(type, entity, ability, out id, false)) return true;
            }
            return false;
        }

        // For a buff on one unit the affecting-buffs list of the BuffSystem (PopulateAffectingBuffs) is no evidence: the single-entity systems
        // enter only buffs with a BuffUi component there (7153 0295D610, 0295D080), one of the 301 in the data. Area buffs do show in it
        // (m26). So these buffs are measured on the stats they change.

        /// <summary>What the texts promise (IgText), as shares of the base value: Iron Will for the squad he leads, Summary Execution for him
        /// and that squad. Relative modifiers add up (FinalizeValueWithVolatileModifierBurst 7153 01578BD0) and every vanilla damage buff
        /// is relative (7153 data), so each buff adds its own share whatever else runs.</summary>
        private const float IronWillDamage = 0.2f, IronWillTaken = -0.1f, ExecutionDamage = 0.4f;

        /// <summary>What a buff can change on a unit, read before it: the damage of each weapon and the damage the unit takes.</summary>
        private sealed class StatsBefore
        {
            internal readonly string Name;
            internal readonly int Unit;
            internal readonly Dictionary<int, (string Id, float Base, float Value)> Damage;
            internal readonly float Taken;

            internal StatsBefore(string name, int unit)
            {
                Name = $"{name} #{unit}";
                Unit = unit;
                Damage = DamageStats(unit);
                Taken = Incoming(unit);
            }

            public override string ToString()
            {
                var ids = new List<string>();
                foreach (var w in Damage.Values) ids.Add(w.Id);
                return $"{Name} takes x{Taken:F2}, weapons [{string.Join(", ", ids)}]";
            }
        }

        /// <summary>The Commissar, the squad he is about to lead, and the control: a squad he does not lead, which none of his buffs may reach.</summary>
        private static StatsBefore _himself, _led, _notLed;

        private static void ReadBefore(string squad = null, int unit = -1)
        {
            _himself = new StatsBefore("Lord Commissar", _heroUnit);
            _notLed = new StatsBefore("Cadians (not led)", FirstUnit(IgContent.Cadians));
            _led = squad == null ? null : new StatsBefore(squad, unit);
            Log.LogInfo($"[M24] stats before: {(_led == null ? "" : _led + "; ")}{_himself}; {_notLed}");
        }

        /// <summary>A hard check per unit (both readings are proven: m24 R21, m26 R1b): since the reads before the buff, every weapon has gained this
        /// share of its base damage, and the damage the unit takes has changed by that share. A unit that cannot be read proves nothing:
        /// UNEXPECTED (I) then, never a PASS.</summary>
        private static void ExpectStats(string what, params (StatsBefore Unit, float Damage, float Taken)[] units)
        {
            foreach (var (unit, damage, taken) in units)
            {
                var (read, ok, text) = Changed(unit, damage, taken);
                if (read) Expect(ok, $"{what}: {text}");
                else ExpectI(false, $"{what}: {text}; not readable");
            }
        }

        /// <summary>The unit against its reads before the buff. Read: at least one weapon and the damage taken could be compared.</summary>
        private static (bool Read, bool Ok, string Text) Changed(StatsBefore before, float damage, float taken)
        {
            var now = DamageStats(before.Unit);
            float takes = Incoming(before.Unit);
            int weapons = 0;
            var off = new List<string>();
            foreach (var (model, was) in before.Damage)
            {
                // a weapon model in only one of the two reads cannot be compared: a purchase swaps some, a casualty may take his along
                if (was.Base <= 0f || !now.TryGetValue(model, out var w)) continue;
                weapons++;
                float rise = (w.Value - was.Value) / was.Base;
                if (Math.Abs(rise - damage) > 0.01f) off.Add($"{was.Id} {Share(rise)}");
            }
            bool read = weapons > 0 && before.Taken >= 0f && takes >= 0f;
            int left = before.Damage.Count - weapons;
            return (read, read && off.Count == 0 && Near(takes - before.Taken, taken),
                $"{before.Name}: {weapons - off.Count} of {weapons} weapons at {Share(damage)} damage{(off.Count > 0 ? $" (off: {string.Join(", ", off)})" : "")}" +
                $"{(left > 0 ? $" ({left} more not comparable)" : "")}, damage taken x{before.Taken:F2} -> x{takes:F2} (expected {Share(taken)})");
        }

        private static string Share(float f) => $"{f * 100f:+0;-0;+0}%";

        /// <summary>Main and member weapons, WeaponModel.MaxRange (0x325F530).</summary>
        private static float MaxRange(int entity) =>
            entity < 0 ? -1f : Battle.CombatSystem.GetMaxWeaponRange(entity, WeaponIterationMode.IncludeMembers, CombatInteractionType.Ranged, false);

        // ---- units and upgrades (m23's) ----------------------------------------------------------------------------

        private static Unit UnitOf(int entity)
        {
            Unit u = null;
            return entity >= 0 && Battle.UnitSystem.TryGetUnit(entity, out u) ? u : null;
        }

        private static int MemberCount(int unit) => UnitOf(unit)?.MemberCount ?? -1;

        /// <summary>The current health of an entity's damage model; a squad may keep it on its members (as Stats).</summary>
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

        /// <summary>A unit's health from its damage model, -1 when gone; for the readings of every step (m26's): Health() clears and fills a
        /// scratch list of the CombatSystem that the simulation thread uses too.</summary>
        private static float Hp(int unit)
        {
            if (unit < 0 || UnitOf(unit) == null) return -1f;
            DamageModelId m = DamageModelId.Invalid;
            return Battle.CombatSystem.TryGetDamageModelId(unit, out m) ? Battle.CombatSystem.GetDamageModel(m)?.CurrentHealth ?? -1f : -1f;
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
            Battle.CombatSystem.CollectAllWeaponsBelongingToUnit(unit, l, Battle.UnitSystem);
            var r = new List<string>();
            for (int i = 0; i < l.Count; i++) r.Add(l[i]?.Identifier ?? "");
            return r;
        }

        /// <summary>The Damage stat of each weapon of the unit, by weapon model: base value and value with all modifiers (per tick for a
        /// per-minute weapon). SimpleDamage.get_Damage (7153 032B7820), what a weapon hits with, reads the same component. Never
        /// throws: a failing read leaves the weapon out.</summary>
        private static Dictionary<int, (string Id, float Base, float Value)> DamageStats(int unit)
        {
            var r = new Dictionary<int, (string, float, float)>();
            if (unit < 0) return r;
            try
            {
                var l = new Il2CppSystem.Collections.Generic.List<WeaponModel>();
                Battle.CombatSystem.CollectAllWeaponsBelongingToUnit(unit, l, Battle.UnitSystem);
                for (int i = 0; i < l.Count; i++)
                {
                    if (l[i] == null) continue;
                    var handle = l[i].StatsHandle;
                    if (Battle.Stats.TryGet<KingArt.BattleLib.Public.Combat.Components.Damage>(ref handle, out var d))
                        r[(int)l[i].ModelId] = (l[i].Identifier, d.BaseValue, d.Value);
                }
            }
            catch (Exception e) { Log.LogWarning($"[M24] damage stats of #{unit}: {e.Message}"); }
            return r;
        }

        /// <summary>What the damage a unit takes is multiplied with (m26's reader): its own damage model's IncomingDamageMultiplier, on 1.0. A led
        /// squad keeps its model, the attach only links it to the hero's (AttachUnit 7153 0329CE80). -1 if unreadable; never throws.</summary>
        private static float Incoming(int unit)
        {
            try
            {
                DamageModelId m = DamageModelId.Invalid;
                if (unit < 0 || !Battle.CombatSystem.TryGetDamageModelId(unit, out m)) return -1f;
                float x = 1f;
                Battle.CombatSystem.GetDamageModel(m).ApplyIncomingDamageMultiplier(ref x);
                return x;
            }
            catch (Exception e) { Log.LogWarning($"[M24] damage taken by #{unit}: {e.Message}"); return -1f; }
        }

        /// <summary>What the experience a unit earns is multiplied with (VeterancySystem.Update 7153 03499B40); every unit with veterancy has it
        /// (CreateVeterancy 03499060). -1 if unreadable; never throws.</summary>
        private static float XpRate(int unit)
        {
            try { return unit >= 0 && Battle.Stats.TryGet<KingArt.BattleLib.Veterancy.XpAccumulationMultiplier>(unit, out var c) ? c.Value : -1f; }
            catch (Exception e) { Log.LogWarning($"[M24] experience rate of #{unit}: {e.Message}"); return -1f; }
        }

        private static string OptionName(UpgradeOptionId o) => Battle.UpgradeSystem.GetUpgradeOption((BattleSlotId)Slot, o)?.Identifier ?? "?";

        private static HashSet<string> Installed(int entity)
        {
            var l = new Il2CppSystem.Collections.Generic.List<UpgradeOptionId>();
            Battle.UpgradeSystem.FillInstalledUpgrades(entity, l);
            var r = new HashSet<string>();
            for (int i = 0; i < l.Count; i++) r.Add(OptionName(l[i]));
            return r;
        }

        private static List<EntityUpgradeSlot> Slots(int entity)
        {
            var r = new List<EntityUpgradeSlot>();
            if (entity < 0) return r;
            var l = new Il2CppSystem.Collections.Generic.List<EntityUpgradeSlot>();
            Battle.UpgradeSystem.GetUpgradeSlotsFill(entity, l);
            for (int i = 0; i < l.Count; i++) if (l[i] != null) r.Add(l[i]);
            return r;
        }

        private static HashSet<string> EquipmentInstalled(int entity)
        {
            var r = new HashSet<string>();
            foreach (var s in Slots(entity))
                if (s.SlotTag == "equipment" && s.SlotState == UpgradeSlotState.Installed && s.SlottedUpgrade != UpgradeOptionId.Invalid) r.Add(OptionName(s.SlottedUpgrade));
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
            var sb = new StringBuilder($"[M24] {what} #{entity} slots:");
            foreach (var s in Slots(entity))
                sb.Append($" [{s.Id} {s.SlotTag} {s.SlotType} {s.SlotState} {(s.SlottedUpgrade == UpgradeOptionId.Invalid ? "-" : OptionName(s.SlottedUpgrade))} opts {OptionNames(s)}]");
            Log.LogInfo(sb.ToString());
        }

        /// <summary>Start into a Free slot offering the upgrade (m23's Buy, start only). Opens the quiet window.</summary>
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
                Log.LogInfo($"[M24] start {upgrade} on #{entity} (slot id {s.Id}, {s.SlotTag}, {s.SlotType})");
                return true;
            }
            Expect(false, $"#{entity} has a free slot for {upgrade}");
            _stopRow = true;
            return true;
        }

        /// <summary>Armour and max health of a unit's damage model; a squad may keep it on its members.</summary>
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
            // a structure (the battery): its phase's max health; GetMaxHealthWithCurrentMembers reads 0 without members (m25 fix1)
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

        // ---- structures and construction (m22's) ---------------------------------------------------------------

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

        private static int OwnHq()
        {
            var hqs = new IlList();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)Slot, hqs);
            return hqs.Count > 0 ? hqs[0] : -1;
        }

        /// <summary>Remembers the first Guard barracks and Tactica Control the slot gets.</summary>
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
            }
        }

        /// <summary>Phase of every Guard building of the slot, what the Enginseer works on, the resources.</summary>
        private static void LogBuild()
        {
            var slot = (BattleSlotId)Slot;
            var ss = Battle.StructureSystem;
            var ids = new IlList();
            ss.GetBattleSlotStructuresEntityIds(slot, ids);
            var sb = new StringBuilder($"[M24] t={_t:F0}s buildings:");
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
            sb.Append($" | requisition {rs.GetResource(slot, ResourceType.Requisition):F0}, power {rs.GetResource(slot, ResourceType.Power):F0}, CP {Cp():F1}");
            Log.LogInfo(sb.ToString());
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
            Log.LogInfo($"[M24] placing {option} at ({at.X:F1}, {at.Y:F1}), queued {queued}; requisition {rs.GetResource(slot, ResourceType.Requisition):F0}, power {rs.GetResource(slot, ResourceType.Power):F0}");
            Battle.Instance.RequestStartConstruction(slot, id, at, 0f, queued);
        }

        private static void StartResearch(int building, string id)
        {
            var slot = (BattleSlotId)Slot;
            var rs = Battle.ResearchSystem;
            var option = rs.GetResearchOptionId(slot, id);
            Log.LogInfo($"[M24] requesting {id} at #{building} (option {(int)option}, can be researched {rs.CanBeResearched(slot, id)})");
            Battle.Instance.RequestStartResearch(building, slot, option);
        }

        // ---- gates (m22's) ------------------------------------------------------------------------------------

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

        private static GateState OptionGate(int building, string unit)
        {
            var m = Option(building, unit);
            return m == null ? new GateState { Text = $"#{building} offers no {unit}" } : Gate(m.ConditionsModelId, false);
        }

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
            if (!at.HasValue) { Log.LogInfo($"[M24] no position for the screenshot '{what}'"); return; }
            TestDriver.ShotAt(at.Value.X, at.Value.Y, zoom, what);
        }

        private static void Select(int entity)
        {
            var ids = new IlList();
            ids.Add(entity);
            Battle.Instance.RequestSelect(SelectMode.Replace, ids, (BattleSlotId)Slot);
            Log.LogInfo($"[M24] selected #{entity}");
        }

        private static bool SelectEnginseer()
        {
            _enginseer = FirstUnit(IgContent.Enginseer);
            if (_enginseer < 0) { Expect(false, "an Enginseer on the field"); return false; }
            Select(_enginseer);
            return true;
        }

        private static bool Near(float value, float expected) => Math.Abs(value - expected) < 0.01f;
        private static int Count(List<string> l, string id) => l.FindAll(x => x == id).Count;

        private static bool SameSet(List<string> a, List<string> b)
        {
            var x = new HashSet<string>(a);
            return a.Count == b.Count && x.SetEquals(b);
        }

        // ---- the opponent (m23's) --------------------------------------------------------------------------------

        /// <summary>Stops the plan if the match ended (the battle stays loaded on the result screen).</summary>
        private static bool BattleEnded(float t)
        {
            int hqs = OrkHqs();
            if (hqs != _orkHqs) { Log.LogInfo($"[M24] t={t:F0}s Ork HQs {_orkHqs} -> {hqs}"); _orkHqs = hqs; }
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
                if (_volleyOpen && UnitOf(u)?.Identifier == _volleyUnit) continue;   // the target of the melta volley
                kill.Add(u);
                names.Append($" #{u}");
            }
            if (kill.Count == 0) return;
            Log.LogInfo($"[M24] t={_t:F0}s killing Ork units near the base:{names}");
            foreach (int id in kill) Battle.Instance.RequestKillEntity(EntityType.Unit, id);
        }
    }
}
