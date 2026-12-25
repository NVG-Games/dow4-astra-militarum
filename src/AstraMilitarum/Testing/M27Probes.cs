// M2.7 test plans. "m27": the Guard's building colours, texts and icons on any map the Guard can play, then what the map's match type
// adds (Maelstrom drops, Domination flags, Defence waves, other players). "m27v": reads only, without a Guard slot, in both modes: the
// same game data in a match that is none of ours. Developer test helpers (off unless the [Test] config asks for them). Game calls
// checked against build 7153.
using System;
using System.Collections.Generic;
using System.Linq;
using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using BepInEx.Logging;
using KingArt.BattleLib;
using KingArt.BattleLib.BattlePlan;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Construction;
using KingArt.BattleLib.Control.Commands;
using KingArt.BattleLib.Dropzone;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.GameModes;
using KingArt.BattleLib.Messages.Public;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Systems;
using KingArt.BattleLib.Upgrades;
using KingArt.UI.DataBindingItems.InGameHud.Strategem;
using UnityEngine;
using Vectrics;
using AstraMilitarum.Guard;
using F = KingArt.BattleLib.Config.Faction;
using IlList = Il2CppSystem.Collections.Generic.List<int>;
using KData = KingArt.Data;
using SimData = KingArt.BattleLib.Data;
using ModelInstance = KingArt.Dow.Pool.ModelInstance;
using StructureView = Assets.Code.Gameplay.Structures.StructureSystem;
using StructurePuppet = Assets.Code.Gameplay.Structures.StructureVisualPuppet;

namespace AstraMilitarum.Testing
{
    /// <summary>
    /// m27 runs after the m1 lobby flow with the lobby default hero, the Guard in the local slot, on AutoStartScenario. Every expectation
    /// logs "[M27] PASS: ..." or "[M27] FAILED: ..."; checks resting on a reading nobody has proven yet, or on chance, log "[M27] PASS (I):
    /// ..." or "[M27] UNEXPECTED (I): ..." and are counted apart, never as failed. The runner is m26's: rows in order, side chains beside
    /// them; a selection opens a quiet window in which no other sequence acts. The plan sets up its buildings with the game's debug spawn
    /// (no builder, no price) on free spots around the headquarters, so it needs no positions of its own.
    /// [Test] M27FailScheme and [General] GuardColours = false turn the colour rows around: the borrowed buildings then have to look as
    /// their donors do. The match goes on until the plan ends; only on the map of plans m21 to m26 the last row (E1) wins it, for the
    /// result screen, and a second match follows in the same session: the prologue, watched by the rows of m27v (AfterGuard). It is the only
    /// start in all plans that finds something of a Guard match to take away. Hook-free throughout.
    /// </summary>
    internal static class M27Test
    {
        internal static ManualLogSource Log;
        /// <summary>The plan has finished (TestDriver's QuitAfterScreenshots waits for it).</summary>
        internal static bool Done;
        /// <summary>The Guard match is won and judged; TestDriver goes on to AfterGuard in the same session (NextMatch), then the plan is done.</summary>
        internal static bool MatchOver { get; private set; }
        /// <summary>The match after it, without the Guard: the prologue, which has Imperial Guard slots of its own.</summary>
        internal const string AfterGuard = "DesertWasteland_NoMansLand_c00m01_OrkHunt";
        /// <summary>In that match: the Guard's colours were armed when the one before it ended.</summary>
        private static bool? _armedBefore;
        /// <summary>Enemy units closer than this to a Guard structure, or than BuilderRadius to an Enginseer, are taken off the field every
        /// 5 s (as in m26), except on Defence maps, where they are what is tested.</summary>
        private const float RaidRadius = 70f, BuilderRadius = 100f;
        private const float TicksPerSecond = 16f;

        private static float _t, _nextKill;
        /// <summary>Side chains give up then, by themselves; the last rows follow. Set per match type (Rows).</summary>
        private static float _endAt = 300f;
        private static int _passed, _failed, _unexpected;
        /// <summary>_ending: E1 has destroyed the enemy. The match ends and the simulation stops, both on purpose.</summary>
        private static bool _setup, _ending;
        // the runner
        private static List<Seq> _rows;
        private static readonly List<Seq> _side = new List<Seq>();
        private static int _row;
        private static float _rowDoneAt = -10f;
        private static Seq _current, _quietOwner;
        private static float _quietUntil = -1;
        private static bool _stopRow;
        // the heartbeat
        private static float _nextBeat = 5f, _lastBeatAt = -1, _nextRateLog = -1;
        private static int _lastTick = -1, _beats, _minBeat = int.MaxValue;
        // the match
        private static string _map = "";
        private static GameMode _mode;
        private static MissionType _mission;
        private static bool _campaign;
        private static int _slot = 1, _team = 1;
        private static readonly List<SlotInfo> _slots = new List<SlotInfo>();
        private static bool TestMap => _map == Plugin.M21Scenario;
        private static bool Maelstrom => _mode == GameMode.Dropzone;
        private static bool Domination => _mode == GameMode.Domination;
        private static bool Defence => _mission == MissionType.Protect;

        private sealed class SlotInfo
        {
            internal int Id, Team;
            internal F Faction;
            internal string Ai, Scheme, SubFaction, Hero;
            internal bool Enemy;
        }

        /// <summary>What the borrowed buildings have to look like in this run.</summary>
        private enum Look { Guard, Failed, Off }
        private static Look _look;

        // entities
        private static int _eng = -1, _hq = -1, _cad = -1, _shock = -1;

        internal static void Step(float t) => Run(t, observer: false);

        /// <summary>Plan m27v: orders nothing, spawns nothing, kills nothing; in Vanilla mode it touches nothing of IgContent.</summary>
        internal static void Observe(float t) => Run(t, observer: true);

        private static void Run(float t, bool observer)
        {
            _t = t;
            if (Done || MatchOver) return;
            try
            {
                _rows ??= observer ? ObserverRows() : Rows();
                if (_setup && !_ending)
                {
                    if (MatchEnded() || Heartbeat()) return;
                    if (!Defence && t >= _nextKill) { _nextKill = t + 5f; Guarded("raid cleanup", KillRaiders); }
                }
                if (t >= _endAt + 120f)
                {
                    Expect(false, $"the plan ends by itself (row '{(_row < _rows.Count ? _rows[_row].Name : "-")}' and [{string.Join(", ", _side.FindAll(s => !s.Done).ConvertAll(s => s.Name))}] still open at t={t:F0}s)");
                    Finish();
                    return;
                }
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

        /// <summary>A helper beside the rows: a read that throws costs this round (logged), not the plan.</summary>
        private static void Guarded(string what, Action helper)
        {
            try { helper(); }
            catch (Exception e) { if (_guarded++ < 10) Log.LogWarning($"[M27] t={_t:F0}s {what}: {First(e)}"); }
        }

        private static void Expect(bool ok, string what)
        {
            if (ok) { _passed++; Log.LogInfo("[M27] PASS: " + what); }
            else { _failed++; Log.LogError("[M27] FAILED: " + what); }
        }

        /// <summary>An inferred check, or one that depends on chance: "PASS (I)" or "UNEXPECTED (I)", counted apart, never FAILED.</summary>
        private static void ExpectI(bool ok, string what)
        {
            if (ok) { _passed++; Log.LogInfo("[M27] PASS (I): " + what); }
            else { _unexpected++; Log.LogWarning("[M27] UNEXPECTED (I): " + what); }
        }

        private static void Judge(bool hard, bool ok, string what)
        {
            if (hard) Expect(ok, what);
            else ExpectI(ok, what);
        }

        private static void Finish()
        {
            if (Done) return;
            Log.LogInfo($"[M27] done: {_passed} passed, {_failed} failed, {_unexpected} unexpected (inferred checks)");
            Done = true;
        }

        /// <summary>Ends the plan from outside (TestDriver.AbortPlan); reads nothing of the battle.</summary>
        internal static void Abort(string why)
        {
            if (Done) return;
            Expect(false, why);
            Finish();
        }

        /// <summary>From the Guard match to the one after it. The counters go on, for one summary; what belongs to a match starts anew.</summary>
        internal static void NextMatch()
        {
            _armedBefore = IgContent.GuardScheme.On;
            MatchOver = false;
            _rows = null;
            _side.Clear();
            _row = 0;
            _rowDoneAt = -10f;
            _current = _quietOwner = null;
            _quietUntil = -1;
            _setup = _ending = false;
            _slots.Clear();
            _drops.Clear();
            _firstScan = null;
            _othersFrom = -1f;
        }

        /// <summary>False (and the rest of the sequence skipped, logged) when what the row needs is not there.</summary>
        private static bool Needs(bool ready, string what)
        {
            if (ready) return true;
            Log.LogInfo($"[M27] skipped: {what}");
            _stopRow = true;
            return false;
        }

        private static string First(Exception e) => (e.Message ?? "").Split('\n')[0];
        private static string Join<T>(IEnumerable<T> items) => string.Join(", ", items);

        // ---- the runner (m26's; soft steps are new) -------------------------------------------------------------

        private sealed class StepDef
        {
            internal float Delay, Every = 1f;
            internal int Tries = 10;
            /// <summary>Running out of tries is UNEXPECTED (I), not FAILED.</summary>
            internal bool Soft;
            internal Func<bool> Act;
        }

        private sealed class Seq
        {
            internal readonly string Name;
            internal readonly float At;
            private readonly Func<bool> _trigger;
            private readonly StepDef[] _steps;
            private int _next = -1, _tries;
            private float _at;
            internal float DoneAt = -1;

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
                    Log.LogInfo($"[M27] t={t:F0}s {Name}");
                    _next = 0;
                    _at = t + _steps[0].Delay;
                }
                if (t < _at || (t < _quietUntil && _quietOwner != this)) return;
                _current = this;
                _stopRow = false;
                var step = _steps[_next];
                bool ok;
                try { ok = step.Act(); }
                catch (Exception e)
                {
                    Expect(false, $"{Name}: step {_next + 1} threw: {e}");
                    ok = true;
                    _stopRow = true;
                }
                if (!ok)
                {
                    if (++_tries < step.Tries) { _at = t + step.Every; return; }
                    Judge(!step.Soft, false, $"{Name} gave up (step {_next + 1})");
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
        private static StepDef Retry(float seconds, Func<bool> f, float every = 1f, int tries = 10, bool soft = false) =>
            new StepDef { Delay = seconds, Act = f, Every = every, Tries = tries, Soft = soft };

        /// <summary>A step that reads lists the simulation changes at the same time: a read that throws is done again at the next try, and
        /// only the third in a row fails the sequence. So these steps read first and judge at the end.</summary>
        private static StepDef Sim(float seconds, Func<bool> f, float every = 1f, int tries = 10, bool soft = false)
        {
            int missed = 0;
            return Retry(seconds, () =>
            {
                try
                {
                    bool done = f();
                    missed = 0;
                    return done;
                }
                catch (Exception e) when (++missed < 3)
                {
                    Log.LogInfo($"[M27] t={_t:F0}s {_current.Name}: a read failed, once more: {First(e)}");
                    return false;
                }
            }, every, tries, soft);
        }

        /// <summary>No other sequence runs a step until then (a selection that a scan or a request rests on).</summary>
        private static void Quiet(float seconds)
        {
            _quietUntil = _t + seconds;
            _quietOwner = _current;
        }

        // ---- the rows of m27 --------------------------------------------------------------------------------------

        private static List<Seq> Rows()
        {
            ReadMatch();
            _look = !IgContent.GuardColours ? Look.Off : IgContent.GuardScheme.FailForTest ? Look.Failed : Look.Guard;
            _endAt = Maelstrom ? 900f : 300f;   // Maelstrom: about twelve drops
            Log.LogInfo($"[M27] map {_map}, mode {_mode}, mission {_mission}, {_slots.Count} players; expected look of the borrowed buildings: {_look}; chains end by t={_endAt:F0}s");

            var looks = Row(0f, "C6 archetype and colours each building really uses", Sim(1f, ShowcaseLooks, every: 1f, tries: 400));   // ends itself
            var images = Row(0f, "C12 images without a sprite", Sim(0f, ImagesStep, every: 0.4f, tries: 1000));                          // ends itself

            // ---- side chains ----
            if (TestMap)
            {
                _side.Add(On("C14a Vox Relay on a captured requisition point", () => _setup && _t >= 8f,
                    Sim(0f, SendToRequisition),
                    Sim(5f, () => { StructureAt(_requisitionAt, out string _, out int owner); return owner == _slot; }, every: 1f, tries: 120, soft: true),
                    Sim(1f, StartRelay, every: 2f, tries: 10, soft: true),
                    Sim(1f, RelayStands, every: 1f, tries: 90, soft: true),
                    Sim(1f, () => CheckLook(_relay), every: 1f, tries: 20, soft: true),
                    Do(() => ShotAt(_requisitionAt, 0.6f, "Vox Relay"))));
                _side.Add(On("C14b Knight Drop", () => looks.Done,
                    Sim(0f, DropKnight),
                    Sim(0.5f, KeepLooks, every: 0.4f, tries: 60, soft: true),
                    Sim(12f, () => { Log.LogInfo($"[M27] Knights of slot {_slot} 12 s later: [{Join(Units(IgContent.Knight))}]"); return true; })));
            }
            if (Maelstrom)
            {
                _side.Add(On("D1 the drop configs of this battle", () => _setup, Do(CheckDropSetup)));
                _side.Add(On("D2 the drops", () => _setup, Sim(5f, CountDrops, every: 5f, tries: 400), Do(JudgeDrops)));
                _side.Add(On("D3 a Guard drop is captured", () => looks.Done, Sim(0f, Reinforce), Sim(5f, CaptureDrops, every: 1f, tries: 2000), Sim(0f, JudgeCapture)));
            }
            if (Domination)
                _side.Add(On("M1 the nearest flag", () => _setup && _t >= 10f,
                    Sim(0f, SendToFlag),
                    Sim(5f, () => OwnerOf(_flag) == _slot, every: 1f, tries: 200),
                    Sim(0f, FlagTaken),
                    Sim(20f, FlagHeld)));
            if (Defence)
            {
                _side.Add(On("W2 the waves", () => _setup, Sim(0f, CountWaves, every: 10f, tries: 100), Do(JudgeWaves)));
                _side.Add(On("W3 the base under attack", () => _t >= 240f, Sim(0f, () =>
                {
                    bool stands = SkirmishScriptingOutcome.IsHeadquarter(_hq);
                    var at = Pos(_hq);
                    Expect(stands, $"the Regimental Command #{_hq} stands at t={_t:F0}s");
                    ShotAt(at, 0.9f, "Defence: the base at 240 s");
                    return true;
                })));
            }
            if (_slots.Count > 2)
                _side.Add(On("T2 the computer players", () => _t >= 120f, Sim(0f, CheckPlayers), Sim(0f, () => { ShotAt(Pos(_hq), 0.9f, "a team match at 120 s"); return true; })));
            if (_slots.Count > 4)
                _side.Add(On("T3 six players until 295 s (the simulation rate lines)", () => _t >= 295f, Sim(0f, CheckPlayers)));

            // ---- main rows ----
            var rows = new List<Seq>
            {
                Row(2f, "R0 the Enginseer and the HUD", Sim(0f, () =>
                {
                    _eng = FirstUnit(IgContent.Enginseer);
                    _cad = FirstUnit(IgContent.Cadians);
                    _shock = FirstUnit(IgContent.ShockTroops);
                    _hq = FirstHq(_slot);
                    if (_eng < 0 || _hq < 0) return false;
                    Select(_eng);
                    Quiet(2.5f);
                    return true;
                }), After(1.5f, () => Expect(IgHud.ContextMenu != null, "IgHud stores the context menu for m27"))),
                Row(3f, "C1 the match and the switches", Sim(0f, CheckStart)),
                Row(3f, "C2 the painter's built-in schemes", Do(() => BuiltIns(armed: _look == Look.Guard, "at the start"))),
                Row(3f, "C3 the painter's archetype table", Do(Archetypes)),
                Row(3f, "C4 the colours the schemes give", Do(SchemeColours)),
                Row(5f, "C5 the buildings", Sim(0f, PlaceShowcase), Sim(2f, ShowcaseStands, every: 1f, tries: 40), After(1.5f, BuildByHand)),
                looks,
                Row(0f, "C7 pictures", Sim(0f, Pictures)),
                Row(0f, "C8 texts", Do(Texts)),
                Row(0f, "C9 stratagem icons", Do(StratagemIcons)),
                Row(0f, "C10 the other players' buildings", Sim(0f, () => OtherPlayers(_slot), every: 1f, tries: 60)),
                images,
                On("C11 nothing of it reached the vanilla schemes or the other players", () => _side.TrueForAll(s => s.Done), Sim(0f, Isolation)),
                Row(0f, "C13 off and on again", Do(Rearm)),
            };
            if (TestMap)
                rows.Add(Row(0f, "E1 victory and the result screen",
                    Do(() =>
                    {
                        _ending = true;
                        foreach (var s in _slots) if (s.Enemy) { Log.LogInfo($"[M27] destroying every structure of slot {s.Id}"); Cheats.KillAllStructures(s.Id); }
                    }),
                    Retry(2f, () => UiState() == "MatchResult", every: 1f, tries: 45),
                    After(3f, () => _firstScan = IgImages.Scan().Empty),
                    After(2f, () =>
                    {
                        Baseline("result screen", _firstScan);
                        var winners = Battle.OutcomeSystem?._winningTeams;
                        bool won = false;
                        for (int i = 0; winners != null && i < winners.Count; i++) won |= (int)winners[i] == _team;
                        Expect(won, "the match is won, and the result screen is up");
                        ShotScreen("result screen");
                    })));
            rows.Add(On("end", () => true, Do(End)));
            return rows;
        }

        // ---- the match -----------------------------------------------------------------------------------------------

        /// <summary>The scenario and the slots, from the setup the battle keeps (config data, no simulation list).</summary>
        private static void ReadMatch()
        {
            var sc = Battle.ScenarioConfig;
            var bps = Battle.BattleParticipantSystem;
            _map = sc?.Identifier ?? "";
            _mode = Battle.Instance.GameMode;
            _mission = sc?.MissionType ?? default;
            _campaign = sc != null && (sc.ScenarioType & ScenarioModes.Campaign) != 0;
            _slot = (int)bps.LocalBattleSlotId;
            _team = (int)bps.LocalTeamId;
            var slots = Battle.Instance.BattleSetup.Slots;
            for (int i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                if (s == null || (int)s.BattleSlotId <= 0) continue;   // -1 destructibles, 0 neutral
                var h = s.ChosenHeroIdentifiers;
                _slots.Add(new SlotInfo
                {
                    Id = (int)s.BattleSlotId, Faction = s.ChosenFaction, Team = (int)s.ChosenTeam, Ai = s.AIType.ToString(), Scheme = s.SetSchemeIdentifier ?? "",
                    SubFaction = s.SubFactionOverride ?? "", Hero = h != null && h.Count > 0 ? h[0] : "", Enemy = bps.IsEnemy((BattleSlotId)_slot, s.BattleSlotId),
                });
            }
            foreach (var s in _slots)
                Log.LogInfo($"[M27] slot {s.Id}{(s.Id == _slot ? " (local)" : s.Enemy ? " (enemy)" : " (ally)")}: {s.Faction}, team {s.Team}, AI {s.Ai}, scheme '{s.Scheme}', sub-faction '{s.SubFaction}', hero '{s.Hero}'");
        }

        /// <summary>The structures of the Guard that registered with a painter archetype of their own: (structure, donor archetype, ours).</summary>
        private static List<(string Id, string Donor, string Ours)> Swaps()
        {
            var r = new List<(string, string, string)>();
            foreach (var s in IgContent.PainterSwaps)
            {
                KData.StructureData d = null;
                if (KData.AbstractScriptableData<KData.StructureData>.TryGetData(s.Structure, out d) && d != null && d.Pointer == s.Clone) r.Add((s.Structure, s.Donor, s.Ours));
            }
            return r;
        }

        private static bool CheckStart()
        {
            int hqs = Hqs(_slot), cad = Units(IgContent.Cadians).Count, shock = Units(IgContent.ShockTroops).Count, eng = Units(IgContent.Enginseer).Count;
            _setup = true;
            _nextKill = 8f;
            var guard = _slots.FindAll(s => s.Faction == F.ImperialGuard);
            Expect(guard.Count == 1 && guard[0].Id == _slot, $"one Guard slot, the local one: [{Join(guard.Select(s => s.Id))}] (local {_slot}, {_slots.Count} players)");
            Expect(hqs == 1 && cad >= 1 && shock >= 1 && eng >= 1, $"the Guard starts with {hqs} headquarters, {cad} Cadian squad(s), {shock} Shock Troops, {eng} Enginseer(s)");
            // C4 rests on the last step of the scheme search: a scheme of the slot's own would come first
            if (guard.Count == 1) ExpectI(guard[0].Scheme == "", $"the lobby gives the Guard slot no scheme of its own: '{guard[0].Scheme}' (sub-faction '{guard[0].SubFaction}')");
            var swaps = Swaps();
            // every borrowed building; one missing here keeps its donor's colours. The Aegis and the emplacement (two forms) share a panel cell
            int want = _look == Look.Off ? 0 : 11 + (IgContent.AegisLook != IgContent.AegisLooks.Off ? 1 : IgContent.EmplacementOn ? 2 : 0);
            bool on = IgContent.GuardScheme.On, failed = IgContent.GuardScheme.Failed;
            int back = IgContent.Reverted;
            string flags = $"scheme armed {on}, failed {failed}, {swaps.Count} buildings with an archetype of their own (expected {want}), put back {back}";
            if (_look == Look.Guard) Expect(on && !failed && back == -1 && swaps.Count == want, $"the Guard colours are on: {flags}");
            else if (_look == Look.Failed) Expect(!on && failed && back == want && swaps.Count == want, $"the scheme failed and every building went back to its donor: {flags}");
            else Expect(!on && !failed && swaps.Count == want, $"the Guard colours are switched off: {flags}");
            Expect(IgContent.PainterProblems == 0 && IgContent.UiSpriteProblems == 0 && IgContent.UiTextProblems == 0,
                $"self-tests: {IgContent.PainterProblems} painter problems, {IgContent.UiSpriteProblems} sprite keys outside the list, {IgContent.UiTextProblems} texts missing (0 each; -1 = did not run)");
            // on every map and with the switch off, too: a saved Maelstrom match looks it up
            Expect(IgContent.DropzoneReady, $"the Guard's drop config is registered (Maelstrom switch {(IgContent.MaelstromOn ? "on" : "off")})");
            if (Defence) Expect(IgContent.DefenceMapsOn && IgContent.DefenceMaps.Contains(_map), _map + " is one of the Guard's Defence maps");
            return true;
        }

        // ---- C2: the built-in schemes (m27v, too) -----------------------------------------------------------------

        /// <summary>The presets of build 7153 [V Player.log].</summary>
        private static readonly string[] Presets =
        {
            "agripinaa", "badmoons", "blacktemplars", "bloodangels", "bloodaxes", "bloodravens", "darkangels", "deathskulls", "evilsunz", "goffs", "graia",
            "imperialfists", "lucius", "mars", "mephritdynasty", "metalica", "nephrekhdynasty", "nihilakhdynasty", "novokhdynasty", "ravenguard", "ryza",
            "sautekhdynasty", "snakebites", "stygies8", "szarekandynasty", "ultramarines", "whitescars",
        };
        private const string Cadian = "cadian";

        private static ArmyPainterSchemeService Painter() =>
            IArmyPainterSchemeService.Instance?.TryCast<ArmyPainterSchemeService>() ?? throw new InvalidOperationException("no army painter service");

        /// <summary>The 27 presets, unchanged since the game loaded them (it keeps their content checksums), and ours last, or not at all.</summary>
        private static void BuiltIns(bool armed, string when)
        {
            var svc = Painter();
            var list = svc._builtInSchemes;
            var names = new List<string>();
            var changed = new List<string>();
            int guard = 0, last = -1;
            for (int i = 0; i < list.Count; i++)
            {
                var s = list[i];
                if (s.Faction == F.ImperialGuard) { guard++; last = i; continue; }
                names.Add(s.Identifier);
                string loaded = svc._schemeContentChecksums.ContainsKey(s.Identifier) ? svc._schemeContentChecksums[s.Identifier] : null;
                if (loaded == null || loaded != ArmyPainterSchemeService.GetSchemeContentChecksum(s)) changed.Add(s.Identifier);
            }
            var extra = names.Except(Presets).ToList();
            var gone = Presets.Except(names).ToList();
            Expect(names.Count == Presets.Length && extra.Count == 0 && gone.Count == 0, $"{when}: {names.Count} vanilla schemes (expected {Presets.Length}; new [{Join(extra)}], missing [{Join(gone)}])");
            Expect(names.Count > 0 && changed.Count == 0, $"{when}: the content of every vanilla scheme is as it was loaded (changed: [{Join(changed)}])");
            var found = svc.GetScheme(Cadian, F.ImperialGuard);
            bool known = svc._schemeContentChecksums.ContainsKey(Cadian);
            if (!armed) Expect(guard == 0 && found == null && !known, $"{when}: no scheme for the Imperial Guard: {guard} in the list, '{Cadian}' found {found != null}, checksum kept {known}");
            else Expect(guard == 1 && last == list.Count - 1 && found != null && found.Pointer == IgContent.GuardScheme.Scheme?.Pointer && !known,
                $"{when}: our '{Cadian}' scheme is the last of {list.Count} and the one the game finds; checksum kept {known} (expected False)");
        }

        // ---- C3, C4: what the painter resolves ----------------------------------------------------------------------

        private static void Archetypes()
        {
            var svc = Painter();
            string Of(string id)
            {
                F f = default;
                return svc.TryGetArchetypeFaction(id, out f) ? f.ToString() : "not listed";
            }
            foreach (var (id, want) in new[]
                     {
                         ("spm_production1", "SpaceMarine"), ("adm_datasmith", "AdeptusMechanicus"), ("adm_production4", "AdeptusMechanicus"), ("ork_cover", "Ork"),
                         ("imp_guardsman", "not listed"),
                     })
            {
                string got = Of(id);
                Expect(got == want, $"vanilla archetype {id}: {got} (expected {want})");
            }
            if (_look == Look.Off) return;
            var ours = Swaps().Select(s => s.Ours).Distinct().ToList();
            var wrong = ours.FindAll(id => Of(id) != "ImperialGuard");
            Expect(ours.Count > 0 && wrong.Count == 0, $"our {ours.Count} archetypes belong to the Imperial Guard (not: [{Join(wrong.Select(id => id + " " + Of(id)))}])");
        }

        /// <summary>The structure colours an archetype of a slot resolves to, as the game asks for them; false: no scheme, nothing is
        /// painted. A null archetype goes by the slot's faction.</summary>
        private static bool SlotColours(int slot, string archetype, out Color[] c)
        {
            ArmyPainterSimpleColors s = default;
            bool ok = Painter().TryGetSchemeColors(new ModelSchemeID((BattleSlotId)slot, archetype), true, out s);
            c = new[] { s.Primary, s.Secondary, s.Tertiary };
            return ok;
        }

        /// <summary>A unit archetype of a slot gets paint: GetSchemeModifiers 009A0C60 gives an empty array without a scheme, else the scheme's
        /// iterator. Only its first step is run: the later ones would load decals. Null: it could not be read, which is no pass.</summary>
        private static bool? UnitPainted(int slot, string archetype)
        {
            try
            {
                var result = Painter().GetSchemeModifiers(new ModelSchemeID((BattleSlotId)slot, archetype));
                var array = result.TryCast<Il2CppSystem.Collections.ICollection>();
                return array != null ? array.Count > 0 : result.Cast<Il2CppSystem.Collections.IEnumerable>().GetEnumerator().MoveNext();
            }
            catch (Exception e)
            {
                Log.LogInfo($"[M27] the paint of {archetype} in slot {slot} cannot be read: {First(e)}");
                return null;
            }
        }

        private static string Said(bool? answer) => answer.HasValue ? answer.Value ? "yes" : "no" : "not readable";

        private static bool Same(Color[] a, Color[] b, float tolerance)
        {
            for (int i = 0; i < 3; i++)
                if (Math.Abs(a[i].r - b[i].r) > tolerance || Math.Abs(a[i].g - b[i].g) > tolerance || Math.Abs(a[i].b - b[i].b) > tolerance) return false;
            return true;
        }

        private static string Hex(Color c) => $"#{(int)Math.Round(c.r * 255):X2}{(int)Math.Round(c.g * 255):X2}{(int)Math.Round(c.b * 255):X2}";
        private static string Hex(Color[] c) => string.Join("/", c.Select(Hex));

        /// <summary>The structure colours of the Blood Ravens preset [V its file].</summary>
        private static readonly Color[] BloodRavens = { new Color(0.443f, 0.106f, 0.035f), new Color(0.678f, 0.580f, 0.490f), new Color(0.137f, 0.122f, 0.125f) };

        /// <summary>The three [General] GuardColour* values as the config file holds them: its text, not what the mod made of it.</summary>
        private static string ConfiguredColours()
        {
            var lines = System.IO.File.ReadAllLines(System.IO.Path.Combine(BepInEx.Paths.ConfigPath, Plugin.Guid + ".cfg"));
            return string.Join("/", new[] { "GuardColourPrimary = ", "GuardColourSecondary = ", "GuardColourTertiary = " }.Select(key =>
            {
                string line = lines.FirstOrDefault(l => l.StartsWith(key));
                return line == null ? "-" : "#" + line.Substring(key.Length).Trim().TrimStart('#').ToUpperInvariant();
            }));
        }

        private static void SchemeColours()
        {
            var ours = IgContent.GuardStructureColours;
            // the scheme is built from this array, and everything below compares with it: so it has to be the player's own three first
            string configured = ConfiguredColours();
            Expect(configured == Hex(ours), $"our colours {Hex(ours)} are the ones in the settings ({configured})");
            // our archetypes, and none at all (the headquarters, the generator, the nodes)
            var ids = Swaps().Select(s => s.Ours).Distinct().ToList();
            ids.Add(null);
            var painted = new List<string>();
            var wrong = new List<string>();
            foreach (var id in ids)
            {
                bool ok = SlotColours(_slot, id, out var c);
                if (ok) painted.Add(id ?? "(none)");
                if (ok != (_look == Look.Guard) || (ok && !Same(c, ours, 0.002f))) wrong.Add($"{id ?? "(none)"} {(ok ? Hex(c) : "nothing")}");
            }
            if (_look == Look.Guard) Expect(wrong.Count == 0, $"{ids.Count} Guard archetypes resolve to our colours {Hex(ours)} (not: [{Join(wrong)}])");
            else Expect(painted.Count == 0, $"without the scheme no Guard archetype resolves to a colour (painted: [{Join(painted)}])");
            // the controls: the same slot, vanilla archetypes
            foreach (var id in new[] { "spm_production1", "adm_datasmith" })
            {
                bool ok = SlotColours(_slot, id, out var c);
                Expect(ok && !Same(c, ours, 0.02f), $"vanilla archetype {id} of the Guard's slot keeps its faction's colours: {(ok ? Hex(c) : "nothing")} (ours {Hex(ours)})");
            }
            var enemy = _slots.Find(s => s.Enemy);
            if (enemy != null)
            {
                bool ok = SlotColours(enemy.Id, "spm_production1", out var c);
                ExpectI(ok && Same(c, BloodRavens, 0.002f), $"a Space Marine building of enemy slot {enemy.Id} is a Blood Raven: {(ok ? Hex(c) : "nothing")} ({Hex(BloodRavens)})");
            }
            var br = Painter().GetScheme("bloodravens", F.SpaceMarine)?.BaseValues;
            var preset = br == null ? null : new[] { br.GetStructureColor(br.PrimaryColor), br.GetStructureColor(br.SecondaryColor), br.GetStructureColor(br.TertiaryColor) };
            Expect(preset != null && Same(preset, BloodRavens, 0.002f), $"the Blood Ravens preset reads {(preset == null ? "-" : Hex(preset))} (expected {Hex(BloodRavens)})");
            // the units keep their own textures: our scheme says nothing about them
            var mine = _look == Look.Guard ? IgContent.GuardScheme.Scheme : null;
            if (mine != null) Expect(mine.ArchetypeDataDictionary.Count == 0 && mine.BaseValues._baseMaterialMapping.Count == 0, "our scheme holds no unit data and no materials");
            bool? guardsmen = UnitPainted(_slot, "imp_guardsman"), enginseer = UnitPainted(_slot, "adm_datasmith");
            Judge(guardsmen.HasValue, guardsmen == false, $"the painter leaves the Guardsmen alone (painted: {Said(guardsmen)})");
            ExpectI(enginseer == true, $"the reader's control, the Enginseer with his AdMech archetype, is painted: {Said(enginseer)}");
        }

        // ---- C5: ten buildings on free spots ----------------------------------------------------------------------

        /// <summary>A building whose look is checked. Donor: its donor's painter archetype (null: it has none).</summary>
        private sealed class Exhibit
        {
            internal string Id, Donor, Option, What;
            /// <summary>A vanilla building (the control): it keeps the donor's archetype in every run.</summary>
            internal bool Vanilla;
            /// <summary>Its visible army-colour materials must have the expected colours; else (tower, rock, C14) that is only expected. The
            /// archetype is checked hard for every borrowed building.</summary>
            internal bool Hard;
            internal float Zoom = 0.8f;
            internal Vector2D At;
            internal int Entity = -1;
            internal bool Read;
            internal HashSet<int> Before = new HashSet<int>();
        }

        private static readonly List<Exhibit> _show = new List<Exhibit>();
        private static readonly Exhibit _relay = new Exhibit { Id = "bdg_imp_listeningpost_s1", Donor = "spm_listeningpost", What = "Vox Relay" };
        private static readonly Exhibit _keep = new Exhibit { Id = IgContent.KnightDrop, Donor = "adm_production4", What = "Knight Drop" };
        private static List<Exhibit> _planned;
        private static float _placedAt = -1f;
        /// <summary>What the debug spawn left out: the Enginseer builds it.</summary>
        private static List<Exhibit> _byHand = new List<Exhibit>();
        private static Vector2D? _keepAt;

        /// <summary>One of every borrowed building, the battery (its own look) and the Space Marine barracks as the control.</summary>
        private static List<Exhibit> Exhibits()
        {
            var l = new List<Exhibit>
            {
                // first two: the closest spots, one picture shows both (PlaceShowcase)
                new Exhibit { Id = IgContent.Barracks, Donor = "spm_production1", Option = IgContent.ConBarracks, What = "Infantry Command", Hard = true },
                new Exhibit { Id = "bdg_spm_production1_s1", Donor = "spm_production1", What = "the Space Marine barracks it is a copy of", Vanilla = true, Hard = true },
                new Exhibit { Id = IgContent.Tarantula, Donor = "spm_turretsmall", Option = IgContent.ConTarantula, What = "Tarantula", Hard = true, Zoom = 0.5f },
            };
            void Add(bool ready, Exhibit x)
            {
                if (ready) l.Add(x);
                else Expect(false, $"{x.What} loaded (it is left out)");
            }
            Add(IgContent.TiersReady, new Exhibit { Id = IgContent.TacticaControl, Donor = "spm_researchcenter", Option = IgContent.ConTacticaControl, What = "Tactica Control", Hard = true });
            Add(IgContent.TiersReady, new Exhibit { Id = IgContent.MechCommand, Donor = "spm_production3", Option = IgContent.ConMechCommand, What = "Mechanized Command", Hard = true });
            Add(IgContent.TiersReady, new Exhibit { Id = IgContent.ArmCommand, Donor = "spm_production2", Option = IgContent.ConArmCommand, What = "Armoured Command", Hard = true });
            Add(IgContent.PadReady, new Exhibit { Id = IgContent.ValkyriePad, Donor = "spm_redeployment", Option = IgContent.ConValkyriePad, What = "Valkyrie Landing Pad", Hard = true });
            Add(IgContent.BunkerReady, new Exhibit { Id = IgContent.Bunker, Donor = "adm_shieldsmall", Option = IgContent.ConBunker, What = $"Bunker ({IgContent.BunkerLook})", Zoom = 0.5f });
            if (IgContent.AegisLook != IgContent.AegisLooks.Off)
                Add(IgContent.AegisReady, new Exhibit { Id = IgContent.Aegis, Donor = "ork_cover", Option = IgContent.ConAegis, What = $"Aegis Defence Line ({IgContent.AegisLook})", Zoom = 0.5f });
            else if (IgContent.EmplacementOn)
                Add(IgContent.EmplacementReady, new Exhibit { Id = IgContent.Emplacement, Donor = "spm_turretlarge", Option = IgContent.ConEmplacement, What = "Heavy Weapons Emplacement", Hard = true, Zoom = 0.5f });
            Add(IgContent.BatteryReady, new Exhibit { Id = IgContent.BatteryBuilt, Option = IgContent.ConBattery, What = "Field Ordnance Battery", Zoom = 0.5f });
            return l;
        }

        private static bool PlaceShowcase()
        {
            var hq = Pos(_hq) ?? throw new InvalidOperationException("no position of the headquarters");
            var show = _planned ??= Exhibits();
            var spots = Spots(hq, show.Count + (TestMap ? 1 : 0));   // one more for C14b's Knight Drop
            // the two closest spots go first
            int a = 0, b = Math.Min(1, spots.Count - 1);
            for (int i = 0; i < spots.Count; i++)
                for (int k = i + 1; k < spots.Count; k++)
                    if (Dist(spots[i], spots[k]) < Dist(spots[a], spots[b])) { a = i; b = k; }
            if (spots.Count >= 2)
            {
                var (first, second) = (spots[a], spots[b]);
                spots.RemoveAt(b);   // b > a
                spots.RemoveAt(a);
                spots.InsertRange(0, new[] { first, second });
            }
            foreach (var x in show) x.Before = new HashSet<int>(Structures(x.Id).Select(s => s.Id));
            // all reads done: from here on nothing is repeated
            var left = show.Skip(spots.Count).ToList();
            Expect(left.Count == 0, $"{Math.Min(spots.Count, show.Count)} of {show.Count} free spots around the headquarters ({hq.X:F0}, {hq.Y:F0}) (no room for: [{Join(left.Select(x => x.What))}])");
            for (int i = 0; i < show.Count && i < spots.Count; i++)
            {
                var x = show[i];
                x.At = spots[i];
                _show.Add(x);
                Battle.Instance.RequestSpawnStructure(x.Id, (BattleSlotId)_slot, StructurePhaseSpawnOption.LastPhase, x.At, 0f);
                Log.LogInfo($"[M27] spawning {x.Id} ({x.What}) at ({x.At.X:F0}, {x.At.Y:F0}), {Dist(hq, x.At):F0} m from the headquarters");
            }
            if (spots.Count > show.Count) _keepAt = spots[show.Count];
            _placedAt = _t;
            return true;
        }

        private static void FindShowcase()
        {
            foreach (var x in _show)
            {
                if (x.Entity >= 0) continue;
                // the simulation moves a spawn to the next legal position: the nearest new one of its kind
                var found = Structures(x.Id).Where(s => !x.Before.Contains(s.Id) && s.Phase == StructurePhase.FinishedStructure).OrderBy(s => Dist(s.At, x.At)).ToList();
                if (found.Count > 0) x.Entity = found[0].Id;
            }
        }

        /// <summary>Within 10 s; what is missing then is built by the Enginseer, the m25 way (the control has no option of ours).</summary>
        private static bool ShowcaseStands()
        {
            FindShowcase();
            var missing = _show.FindAll(x => x.Entity < 0);
            if (missing.Count > 0 && _t < _placedAt + 10f) return false;
            // no plan has used this debug spawn before: a miss is no fault of the mod. What the Enginseer cannot build either fails in C6
            ExpectI(_show.Count > 0 && missing.Count == 0, $"{_show.Count - missing.Count} of {_show.Count} buildings stand {_t - _placedAt:F0} s after the debug spawn (missing: [{Join(missing.Select(x => x.What))}])");
            _byHand = missing.FindAll(x => x.Option != null);
            if (_byHand.Count == 0) return true;
            // the orders follow a step later: each tick runs them before it adds resources (m22)
            Cheats.AddResource(ResourceType.Requisition, 6000f);
            Cheats.AddResource(ResourceType.Power, 1200f);
            Select(_eng);
            Quiet(5f);
            return true;
        }

        private static void BuildByHand()
        {
            if (_byHand.Count == 0) return;
            var slot = (BattleSlotId)_slot;
            for (int i = 0; i < _byHand.Count; i++)
            {
                ConstructionOptionId id = ConstructionOptionId.Invalid;
                if (Battle.ConstructionSystem.TryGetConstructionOptionId(_byHand[i].Option, slot, out id)) Battle.Instance.RequestStartConstruction(slot, id, _byHand[i].At, 0f, i > 0);
            }
            Log.LogWarning($"[M27] the Enginseer #{_eng} builds the missing ones: [{Join(_byHand.Select(x => x.Option))}]");
        }

        // ---- free spots around a headquarters -------------------------------------------------------------------------

        private static bool Inside(Vector2D p, Vector2D[] poly)
        {
            bool c = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if (poly[i].Y > p.Y != poly[j].Y > p.Y && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X) c = !c;
            return c;
        }

        private static float EdgeDistance(Vector2D p, Vector2D[] poly)
        {
            float best = float.MaxValue;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                float dx = poly[i].X - poly[j].X, dy = poly[i].Y - poly[j].Y, l = dx * dx + dy * dy;
                float t = l > 0f ? Math.Clamp(((p.X - poly[j].X) * dx + (p.Y - poly[j].Y) * dy) / l, 0f, 1f) : 0f;
                best = Math.Min(best, Dist(p, new Vector2D(poly[j].X + t * dx, poly[j].Y + t * dy)));
            }
            return best;
        }

        private static Vector2D[] Copy(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector2D> a)
        {
            var r = new Vector2D[a?.Length ?? 0];
            for (int i = 0; i < r.Length; i++) r[i] = a[i];
            return r;
        }

        /// <summary>Up to n spots around the headquarters, nearest first, on a 4 m grid from 30 to 130 m: 20 m inside the playable area, 10 m
        /// clear of the battlefield's walls, 24 m from each other and from every structure that stands. On the configs of the eight
        /// maps of the test runs: ten within 56 to 91 m (standing structures not counted). It knows walls and borders, not slopes.</summary>
        private static List<Vector2D> Spots(Vector2D hq, int n)
        {
            var field = Battle.Instance._battlefieldConfig;
            var area = Copy(field.PlayableArea);
            var walls = new List<Vector2D[]>();
            for (int i = 0; field.ConvexPolygons != null && i < field.ConvexPolygons.Count; i++) walls.Add(Copy(field.ConvexPolygons[i].Vertices));   // a struct list: read only
            for (int i = 0; field.Obstacles != null && i < field.Obstacles.Count; i++) walls.Add(Copy(field.Obstacles[i]));
            walls.RemoveAll(w => w.Length < 3);
            var taken = new List<Vector2D>();
            var ids = new IlList();
            Battle.StructureSystem.GetStructuresEntityIds(ids);
            for (int i = 0; i < ids.Count; i++) { var p = Pos(ids[i]); if (p.HasValue) taken.Add(p.Value); }
            var grid = new List<(float D, Vector2D At)>();
            for (int i = -33; i <= 33; i++)
                for (int j = -33; j <= 33; j++)
                {
                    float d = 4f * MathF.Sqrt(i * i + j * j);
                    if (d >= 30f && d <= 130f) grid.Add((d, new Vector2D(hq.X + 4f * i, hq.Y + 4f * j)));
                }
            grid.Sort((x, y) => x.D.CompareTo(y.D));
            var r = new List<Vector2D>();
            foreach (var (_, at) in grid)
            {
                if (r.Count == n) break;
                if (taken.Exists(q => Dist(q, at) < 24f) || r.Exists(q => Dist(q, at) < 24f)) continue;
                if (area.Length < 3 || !Inside(at, area) || EdgeDistance(at, area) < 20f) continue;
                if (!walls.Exists(w => Inside(at, w) || EdgeDistance(at, w) < 10f)) r.Add(at);
            }
            return r;
        }

        // ---- C6: what the buildings really use ----------------------------------------------------------------------

        /// <summary>The scheme key and the model of a building; false: it has none yet. A building off the screen or in the fog has one, too: the
        /// model comes, painted, with the puppet (StructureVisualPuppet..ctor -> StructureVisualInstance.Setup 007D2B90 ->
        /// ModelInstance.RefreshID 00EEE0A0), and the game only deactivates its object afterwards (Hide 007D5BE0).</summary>
        private static bool Visual(int entity, out string archetype, out int index, out ModelInstance model)
        {
            archetype = null;
            index = int.MinValue;
            model = null;
            var view = Battle.StructureSystem?.TryCast<StructureView>() ?? throw new InvalidOperationException("the structure system is not the view's");
            StructurePuppet p = null;
            if (!view.TryGetStructurePuppet(entity, out p) || p == null) return false;
            model = p._visualInstance?.ModelInstance;
            if (model == null || model.transform == null) return false;
            var key = model.SchemeID;
            archetype = key.Archetype;
            index = key.FactionScheme._index;   // ~slot in a battle
            return true;
        }

        /// <summary>The army colours on a model's materials.</summary>
        private sealed class Paint
        {
            internal int Renderers, Materials, Army, Off, Match, Ours;
            internal string Other = "";
            internal readonly HashSet<string> Shaders = new HashSet<string>();
            /// <summary>Materials that show their army colours.</summary>
            internal int Live => Army - Off;
            public override string ToString() =>
                $"{Renderers} renderers, {Materials} materials, {Army} with army colours ({Off} switched off), {Match} as expected, {Ours} in our colours{(Other == "" ? "" : ", another one " + Other)}; shaders [{Join(Shaders)}]";
        }

        /// <summary>Reads sharedMaterials (.materials would make copies) of the renderers the game paints: the model's own, which its outline
        /// took when the model was bound (FlatOutline.Rebind 03A74660). Not simply every child: a crew model on a building, such as the gunner
        /// of an Ork headquarters, has colours of its own. Of these, the ones that are shown when the building is: one off the screen is
        /// inactive as a whole, so only the switches below its root count.</summary>
        private static Paint ReadPaint(ModelInstance model, Color[] want)
        {
            var p = new Paint();
            var ours = OurColours();
            var root = model.transform;
            var renderers = model.Outline?._renderers;
            for (int i = 0; renderers != null && i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null || !r.enabled) continue;
                bool shown = true;
                for (var t = r.transform; shown && t != null && t.Pointer != root.Pointer; t = t.parent) shown = t.gameObject.activeSelf;
                if (!shown) continue;
                p.Renderers++;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null) continue;
                    p.Materials++;
                    if (p.Shaders.Count < 6) p.Shaders.Add(m.shader?.name ?? "-");
                    if (!m.HasProperty("_Color_Primary")) continue;
                    p.Army++;
                    if (m.HasProperty("_Enable_Army_Colors") && m.GetFloat("_Enable_Army_Colors") == 0f) { p.Off++; continue; }
                    var c = new[] { m.GetColor("_Color_Primary"), m.GetColor("_Color_Secondary"), m.GetColor("_Color_Tertiary") };
                    if (Same(c, ours, 0.01f)) p.Ours++;
                    if (Same(c, want, 0.01f)) p.Match++;
                    else if (p.Other == "") p.Other = Hex(c);
                }
            }
            return p;
        }

        /// <summary>Checks one building; false while its model is not there yet.</summary>
        private static bool CheckLook(Exhibit x)
        {
            if (!Visual(x.Entity, out string archetype, out int index, out ModelInstance model)) return false;
            string wanted = x.Donor == null || x.Vanilla || _look != Look.Guard ? x.Donor : "imp_" + x.Donor;
            bool painted = SlotColours(_slot, wanted, out var colours);
            var p = ReadPaint(model, colours);
            string what = $"{x.What} #{x.Entity}";
            // the archetype comes from the building's data, whatever model it has: only the battery's (none, a model of another kind) is inferred
            Judge(x.Donor != null || x.Entity == _hq, (archetype ?? "") == (wanted ?? "") && index == ~_slot, $"{what}: painter archetype '{archetype}' under scheme key {index} (expected '{wanted}', {~_slot})");
            string look = $"{what}: {(painted ? Hex(colours) : "no scheme")}: {p}";
            if (x.Donor == null) Log.LogInfo("[M27] " + look);   // the headquarters and the battery: the game's own Guard look
            else if (x.Hard) Expect(painted && p.Match > 0 && p.Match == p.Live, look);
            else if (p.Live == 0) Log.LogInfo($"[M27] {look} (nothing on it takes army colours)");
            else ExpectI(painted && p.Match == p.Live, look);
            if (x.Entity == _hq) ExpectI(p.Live == 0, $"{what} keeps its own textures: {p.Live} of {p.Army} materials would show army colours");
            return true;
        }

        private static bool ShowcaseLooks()
        {
            if (!_show.Exists(x => x.Entity == _hq))
            {
                // not spawned by us: the headquarters and a starting turret (it comes from the base template)
                var turret = Structures(IgContent.Tarantula).Find(s => _show.TrueForAll(x => x.Entity != s.Id));
                _show.Add(new Exhibit { Id = IgContent.Hq, What = "Regimental Command", At = Pos(_hq) ?? default, Entity = _hq });
                if (turret.Id > 0) _show.Add(new Exhibit { Id = IgContent.Tarantula, Donor = "spm_turretsmall", What = "a starting Tarantula", Hard = true, Zoom = 0.5f, At = turret.At ?? default, Entity = turret.Id });
            }
            FindShowcase();   // those the Enginseer builds come later
            foreach (var x in _show) if (!x.Read && x.Entity >= 0) x.Read = CheckLook(x);
            var open = _show.FindAll(x => !x.Read && (x.Entity >= 0 || _byHand.Contains(x)));
            if (open.Count > 0 && _t < (_byHand.Count > 0 ? 240f : _placedAt + 40f)) return false;
            Expect(open.Count == 0, $"the models of all buildings were read by t={_t:F0}s (none for: [{Join(open.Select(x => x.What + " #" + x.Entity))}])");
            // the colours above mean little without a building that must look different
            var control = _show.Find(x => x.Vanilla);
            if (control == null || !control.Read) ExpectI(false, "the colours were compared with a Space Marine barracks beside ours (it was not there)");
            return true;
        }

        private static bool Pictures()
        {
            Exhibit X(string id) => _show.Find(x => x.Id == id && x.Entity >= 0);
            var shots = new List<(Vector2D? At, float Zoom, string What)>();
            Vector2D? a = Pos(X(IgContent.Barracks)?.Entity ?? -1), b = Pos(X("bdg_spm_production1_s1")?.Entity ?? -1);
            if (a.HasValue && b.HasValue) shots.Add((new Vector2D((a.Value.X + b.Value.X) / 2f, (a.Value.Y + b.Value.Y) / 2f), 0.9f, "Infantry Command and the Space Marine barracks"));
            foreach (var x in _show) if (x.Entity >= 0 && !x.Vanilla) shots.Add((Pos(x.Entity), x.Zoom, x.What));
            shots.Add((Pos(_cad), 0.3f, "Cadians"));
            shots.Add((Pos(_eng), 0.3f, "Enginseer"));
            foreach (var (at, zoom, what) in shots) ShotAt(at, zoom, what);   // all reads done
            return true;
        }

        // ---- C10, V6: what the other players' buildings look like -------------------------------------------------------

        /// <summary>The Guard's three colours; in Vanilla mode, where nothing of IgContent may be touched, the standard ones.</summary>
        private static Color[] OurColours() => GuardMode ? IgContent.GuardStructureColours : StandardColours;
        private static readonly Color[] StandardColours = { Rgb(0x4A5532), Rgb(0x9A8E74), Rgb(0x231F20) };
        private static Color Rgb(int rgb) => new Color((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f);

        /// <summary>One building of a slot as the game shows it.</summary>
        private sealed class Sight
        {
            internal int Entity, Index;
            internal string Id, Archetype;
            /// <summary>Painted: the painter has colours for it. Simple: the game writes them into the materials, as on every building without a
            /// LOD controller (ModelInstance.RefreshID).</summary>
            internal bool Painted, Simple;
            internal Color[] Given;
            internal Paint Paint;
        }

        /// <summary>The headquarters of a slot; if it has none, or one without army colours, the first of its other buildings that wears some.
        /// Null: the slot has no finished building.</summary>
        private static Sight SightOf(int slot)
        {
            var ss = Battle.StructureSystem;
            var ids = new IlList();
            ss.GetHqEntitiesOfBattleSlot((BattleSlotId)slot, ids);
            var order = new List<int>();
            for (int i = 0; i < ids.Count; i++) order.Add(ids[i]);
            ids = new IlList();
            ss.GetBattleSlotStructuresEntityIds((BattleSlotId)slot, ids);
            for (int i = 0; i < ids.Count; i++) if (!order.Contains(ids[i])) order.Add(ids[i]);
            Sight first = null;
            foreach (int e in order.Take(20))
            {
                StructureId st = StructureId.Invalid;
                if (!ss.IsStructure(e, out st) || ss.GetCurrentPhase(st) != StructurePhase.FinishedStructure) continue;
                if (!Visual(e, out string archetype, out int index, out ModelInstance model)) continue;
                var x = new Sight { Entity = e, Id = ss.GetIdentifier(st), Archetype = archetype ?? "", Index = index, Simple = !model.HasModelLodController };
                x.Painted = SlotColours(slot, archetype, out x.Given);
                x.Paint = ReadPaint(model, x.Given);
                if (x.Simple && x.Paint.Live > 0) return x;
                first ??= x;
            }
            return first;
        }

        private static float _othersFrom = -1f;

        /// <summary>Every slot but the mod's own (except; -1: every slot): a real building of it, not the painter's lists. It has to be on the
        /// archetype of its data under its own slot's key, wear what the painter gives that slot, and nothing of ours.</summary>
        private static bool OtherPlayers(int except)
        {
            if (_othersFrom < 0f) _othersFrom = _t;
            // in a skirmish every player starts with a headquarters; the enemy of a Defence map comes in waves
            bool everyone = !_campaign && !Defence;
            var seen = _slots.FindAll(s => s.Id != except).ConvertAll(s => (Slot: s, Sight: SightOf(s.Id)));
            var none = seen.FindAll(x => x.Sight == null);
            if (none.Count > 0 && _t < _othersFrom + (everyone ? 30f : 5f)) return false;
            // the simulation's lists are read: from here on nothing is repeated
            var ours = OurColours();
            foreach (var (slot, x) in seen)
            {
                if (x == null) continue;
                KData.StructureData d = null;
                string data = KData.AbstractScriptableData<KData.StructureData>.TryGetData(x.Id, out d) ? d?.ArmyPainterArchetypeConfig?.Identifier ?? "" : "?";
                string what = $"slot {slot.Id} ({slot.Faction}): {x.Id} #{x.Entity}";
                Expect(x.Archetype == data && !x.Archetype.StartsWith("imp_") && x.Index == ~slot.Id, $"{what}: painter archetype '{x.Archetype}' under scheme key {x.Index} (expected '{data}', {~slot.Id})");
                bool bySlot = SlotColours(slot.Id, null, out var c);
                string given = $"{(x.Painted ? Hex(x.Given) : "nothing")} for this building, {(bySlot ? Hex(c) : "nothing")} for the slot";
                Expect(x.Paint.Ours == 0 && !(x.Painted && Same(x.Given, ours, 0.01f)) && !(bySlot && Same(c, ours, 0.01f)), $"{what}: nothing of ours ({Hex(ours)}) on it; the painter gives {given}");
                // a campaign may dress a building up; a slot of the four playable factions always has a scheme
                bool playable = slot.Faction == F.SpaceMarine || slot.Faction == F.Ork || slot.Faction == F.Necron || slot.Faction == F.AdeptusMechanicus;
                Judge(!_campaign && x.Simple, x.Painted ? x.Paint.Match == x.Paint.Live : !playable, $"{what}: wears what the painter gives it: {x.Paint}");
            }
            string names = Join(none.Select(x => $"slot {x.Slot.Id} {x.Slot.Faction}"));
            int worn = seen.Count(x => x.Sight != null && x.Sight.Simple && x.Sight.Paint.Live > 0);
            if (everyone) Expect(seen.Count > 0 && none.Count == 0 && worn > 0, $"every other player has a building to look at, {worn} of {seen.Count} with army colours (none for: [{names}])");
            else Log.LogInfo($"[M27] looked at a building of {seen.Count - none.Count} of {seen.Count} slots, {worn} with army colours (none for: [{names}])");
            return true;
        }

        // ---- C8, C9: texts and icons ---------------------------------------------------------------------------------

        private static KData.UIEntityData UiOf(string id)
        {
            KData.UnitData u = null;
            KData.StructureData s = null;
            var l = KData.AbstractScriptableData<KData.UnitData>.TryGetData(id, out u) && u != null ? u.UnitySystemData?._list
                  : KData.AbstractScriptableData<KData.StructureData>.TryGetData(id, out s) && s != null ? s.UnitySystemData?._list : null;
            for (int i = 0; l != null && i < l.Count; i++) { var x = l[i]?.TryCast<KData.UIEntityData>(); if (x != null) return x; }
            return null;
        }

        private static void Texts()
        {
            var missing = IgText.MissingKeys();
            Expect(missing != null && missing.Count == 0, missing == null ? "Guard texts: no text table" : $"Guard texts readable ({missing.Count} missing: [{Join(missing)}])");
            // what the HUD asks for, what it gets, and the vanilla text it replaces (which must still be there, and another one)
            foreach (var (id, name, vanilla) in new[]
                     {
                         (IgContent.Commander, false, "unit_imp_commander_default_description"), (IgContent.Veteran, false, "unit_imp_veteran_default_description"),
                         ("bdg_imp_listeningpost_s2", false, "bdg_spm_listeningpost_s2_description"), ("bdg_imp_listeningpost_s3", false, "bdg_spm_listeningpost_s3_description"),
                         (IgContent.KnightDrop, true, "bdg_adm_production4_s1_name"),
                     })
            {
                var ui = UiOf(id);
                string key = name ? ui?.LocaKeyName : ui?.LocaKeyDescription, want = id + (name ? "_name" : "_description");
                string shown = IgText.Localize(key ?? ""), mine = IgText.Text(want), old = IgText.Localize(vanilla);
                Expect(key == want && mine != null && shown == mine && old != vanilla && old != mine, $"{want}: the HUD asks for '{key}' and reads '{Flat(shown)}' (vanilla '{Flat(old)}')");
            }
            foreach (var (id, name, want) in new[] { ("bdg_imp_listeningpost_s1", false, "bdg_spm_listeningpost_s1_description"), (IgContent.KnightDrop, false, "bdg_adm_production4_s1_description") })
            {
                string key = UiOf(id)?.LocaKeyDescription;
                Expect(key == want && IgText.Localize(key) != key, $"{id} keeps the vanilla description '{key}'");
            }
            // no object names this one: the simulation builds it from the config's id when a Guard crate is taken
            string taken = IgText.Localize(IgContent.DropzoneTaken), vanillaTaken = IgText.Localize("scrolling_text_dropzone_skirmish_spm_crate_collected");
            Expect(taken != IgContent.DropzoneTaken && taken == IgText.Text(IgContent.DropzoneTaken), $"{IgContent.DropzoneTaken}: reads '{taken}'");
            ExpectI(taken == vanillaTaken, $"the text over a Guard crate is the one over a Space Marine crate ('{vanillaTaken}')");
        }

        private static string Flat(string text) => System.Text.RegularExpressions.Regex.Replace(text ?? "", "<[^>]*>", "").Replace("\n", " ");

        private static StratagemSkillViewModel Skill(string id)
        {
            var skills = IgHud.ContextMenu?.StratagemModule?.Skills;
            for (int i = 0; skills != null && i < skills.Count; i++) if (skills[i]?.Identifier == id) return skills[i];
            return null;
        }

        private static void StratagemIcons()
        {
            foreach (var (id, icon) in new[]
                     {
                         (IgContent.StratDrop, "Icon_tls_item_chaplainuniq_equipment_spawn_imperialguard"), (IgContent.StratFortification, "Icon_upg_imp_ordnance_bombast"),
                         (IgContent.StratArtillery, "Icon_abi_imp_rogaldorntank_cannon_attack"),
                     })
            {
                KData.StratagemData s = null;
                string data = KData.AbstractScriptableData<KData.StratagemData>.TryGetData(id, out s) ? s?.Icon : null, want = "UpgradeIconsAtlas$$" + icon;
                var button = Skill(id);
                Expect(data == want && button != null && (button.ImageIcon == want || button.Icon == want), $"{id}: icon {data}, on its button '{button?.ImageIcon}' / '{button?.Icon}' (expected {want})");
            }
            ShotScreen("stratagem bar (Artillery, Drop and Fortification have new icons)");
        }

        // ---- C12: images without a sprite ------------------------------------------------------------------------------

        private static HashSet<string> _firstScan;
        private static List<(string What, int Entity)> _panels;
        private static int _panel;
        private static float _scanAt = -1f;
        private static readonly HashSet<string> _seen = new HashSet<string>(), _missing = new HashSet<string>();

        /// <summary>Selects one thing after the other and scans its panel; a key of ours without a sprite is looked at again 2 s later.
        /// True when all are done.</summary>
        private static bool ImagesStep()
        {
            _panels ??= Panels();
            if (_panel >= _panels.Count)
            {
                var unseen = IgContent.GuardSpriteKeys.Except(_seen).ToList();
                Log.LogInfo($"[M27] C12: {_seen.Count} of the {IgContent.GuardSpriteKeys.Count} sprite keys of our objects were on the screen; not seen here: [{Join(unseen.Select(k => k.Substring(k.IndexOf("$$") + 2)))}]");
                // without a single one of ours on the screen the scan would be blind
                Expect(_seen.Count > 0 && _missing.Count == 0, $"{_seen.Count} Guard keys shown with a sprite, {_missing.Count} Guard keys without a sprite [{Join(_missing)}] ({_panels.Count} panels)");
                ExpectI(_seen.Count >= 20, $"the scan sees the panels: {_seen.Count} different Guard keys (20 expected at least)");
                return true;
            }
            var (what, entity) = _panels[_panel];
            if (_scanAt < 0f)
            {
                Select(entity);
                Quiet(3f);
                _scanAt = _t + 2f;
                _firstScan = null;
                return false;
            }
            if (_t < _scanAt) return false;
            var (shown, empty) = IgImages.Scan();
            empty.ExceptWith(_baseline);   // known by now, and not ours
            _seen.UnionWith(shown.Select(Models.Cards.Vanilla).Where(IgContent.GuardSpriteKeys.Contains));
            if (_firstScan == null && empty.Count > 0)
            {
                _firstScan = empty;
                _scanAt = _t + 2f;
                Quiet(3f);
                return false;
            }
            if (_firstScan != null) empty.IntersectWith(_firstScan);
            foreach (string k in empty)
            {
                bool ours = IgContent.GuardSpriteKeys.Contains(k) || Models.Cards.IsOurs(k);
                if (ours) _missing.Add($"{k} ({what})");
                else if (_baseline.Add(k)) Log.LogInfo($"[M27] C12 baseline ({what}): {k} shows no sprite (not one of ours)");
            }
            Log.LogInfo($"[M27] C12 {what}: {shown.Count} images shown, {empty.Count} without a sprite");
            _panel++;
            _scanAt = -1f;
            return false;
        }

        private static readonly HashSet<string> _baseline = new HashSet<string>();

        private static List<(string What, int Entity)> Panels()
        {
            var l = new List<(string, int)> { ("the Enginseer", FirstUnit(IgContent.Enginseer)), ("Cadians", FirstUnit(IgContent.Cadians)) };
            foreach (var x in _show) if (!x.Vanilla) l.Add((x.What, x.Entity));
            l.RemoveAll(p => p.Item2 < 0);
            return l;
        }

        /// <summary>Second scan of a screen without Guard panels: logged only (what vanilla shows there without a sprite).</summary>
        private static void Baseline(string where, HashSet<string> first)
        {
            var (shown, empty) = IgImages.Scan();
            if (first != null) empty.IntersectWith(first);
            Log.LogInfo($"[M27] C12 baseline ({where}): {shown.Count} images shown, without a sprite: [{Join(empty)}]");
        }

        /// <summary>One scan of the lobby, called by TestDriver before the start; logged only, never throws.</summary>
        internal static void LobbyImages()
        {
            try { Baseline("lobby", null); }
            catch (Exception e) { Log.LogWarning("[M27] C12 baseline (lobby): " + First(e)); }
        }

        // ---- L: the lobby ----------------------------------------------------------------------------------------------

        /// <summary>The two Defence maps that stay closed (IgContent.DefenceMaps says why).</summary>
        private static readonly string[] ClosedMaps = { "Highlands_PrismSite_WaveDefense_01", "DesertWasteland_BarrenFrontline_WaveDefense_03" };

        /// <summary>Called by TestDriver before the start, with the Guard picked. The driver starts the match past the gate the player's button
        /// asks first (MenuFooterViewModel.FullSizeStart 00A8D7F0 -> IsReadyToStartGame; ScenarioSetupViewModel.StartGame does not ask it), so
        /// a map nobody can start would pass. And the maps that offer the Guard, counted over the game's own list. Never throws.</summary>
        internal static void LobbyGate()
        {
            try
            {
                string reason = null;
                bool ready = Svc.Get<Assets.Code.GameSetupService>().IsReadyToStartGame(out reason);
                Expect(ready, $"the lobby lets the Guard start this match: {ready} ('{reason}')");

                var scenarios = new Il2CppSystem.Collections.Generic.List<ScenarioConfig>();
                Svc.Get<KingArt.Serialization.IConfigService>().GetFilteredScenarioConfigs(scenarios, new Il2CppSystem.Collections.Generic.List<string>(),
                    new Il2CppSystem.Collections.Generic.List<BattlefieldConfig>(), ScenarioModes.Skirmish);
                var open = new Dictionary<MissionType, int>();
                var closed = new List<string>();
                for (int i = 0; i < scenarios.Count; i++)
                {
                    var sc = scenarios[i];
                    if (Skirmish.Eligible(sc)) open[sc.MissionType] = open.TryGetValue(sc.MissionType, out int n) ? n + 1 : 1;
                    else if (sc.ShowInMenu == ScenarioShowMenu.Always) closed.Add(sc.Identifier);
                }
                int Of(MissionType m) => open.TryGetValue(m, out int n) ? n : 0;
                int maelstrom = IgContent.MaelstromOn ? 3 : 0, defence = IgContent.DefenceMapsOn ? 2 : 0;
                int a = Of(MissionType.Annihilation), d = Of(MissionType.Domination), z = Of(MissionType.Dropzone), p = Of(MissionType.Protect), all = open.Values.Sum();
                Expect(a == 24 && d == 3 && z == maelstrom && p == defence && all == a + d + z + p,
                    $"{all} maps are open to the Guard: {a} Annihilation, {d} Domination, {z} Maelstrom, {p} Defence (expected 24, 3, {maelstrom}, {defence})");
                Expect(ClosedMaps.All(closed.Contains) && closed.Count == ClosedMaps.Length + 3 - maelstrom + 2 - defence, $"the menu's other maps stay closed to it: [{Join(closed)}] (expected [{Join(ClosedMaps)}] and what is switched off)");
            }
            catch (Exception e) { Expect(false, "the lobby's start gate and map list can be read: " + First(e)); }
        }

        // ---- C14: the buildings no spawn gives -----------------------------------------------------------------------

        private static Vector2D _requisitionAt;

        private static bool SendToRequisition()
        {
            var hq = Pos(_hq) ?? throw new InvalidOperationException("no position of the headquarters");
            int post = Nearest("bdg_com_requisition_s1", hq, out _requisitionAt);
            if (post < 0 || _shock < 0) { ExpectI(false, $"a neutral requisition point #{post} and the Shock Troops #{_shock} to capture it"); _stopRow = true; return true; }
            Cheats.AddResource(ResourceType.Requisition, 2000f);
            Cheats.AddResource(ResourceType.Power, 500f);
            Select(_shock);
            Quiet(1.5f);
            Battle.Instance.RequestCaptureConquerable(post, false);
            Log.LogInfo($"[M27] Shock Troops #{_shock} sent to capture requisition point #{post} at ({_requisitionAt.X:F0}, {_requisitionAt.Y:F0}), {Dist(hq, _requisitionAt):F0} m from the headquarters");
            return true;
        }

        private static bool StartRelay()
        {
            int post = StructureAt(_requisitionAt, out string _, out int owner);
            var slot = (BattleSlotId)_slot;
            UpgradeOptionId option = UpgradeOptionId.Invalid;
            if (owner != _slot || !Battle.UpgradeSystem.TryGetUpgradeOptionId(slot, IgContent.ListeningPostUpgrade, out option)) return false;
            var slots = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Public.Upgrades.EntityUpgradeSlot>();
            Battle.UpgradeSystem.GetUpgradeSlotsFill(post, slots);
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i]?.UpgradeOptions == null || !slots[i].UpgradeOptions.Contains(option)) continue;   // an enum list: generic Contains is fine
                Battle.Instance.RequestStartUpgrade(post, slot, option, slots[i].Id);
                Log.LogInfo($"[M27] {IgContent.ListeningPostUpgrade} started on #{post}");
                return true;
            }
            return false;
        }

        private static bool RelayStands()
        {
            int e = StructureAt(_requisitionAt, out string id, out int _);
            if (id != _relay.Id || Phase(e) != StructurePhase.FinishedStructure) return false;
            _relay.Entity = e;
            return true;
        }

        private static bool DropKnight()
        {
            var before = new HashSet<int>(Structures(IgContent.KnightDrop).Select(s => s.Id));
            if (!Needs(IgContent.Stratagems.Contains(IgContent.StratKnight) && _keepAt.HasValue, "the Knight stratagem or a free spot for it")) return true;
            _keep.Before = before;
            Battle.Instance.RequestSpawnStructure(IgContent.KnightDrop, (BattleSlotId)_slot, StructurePhaseSpawnOption.LastPhase, _keepAt.Value, 0f);
            Log.LogInfo($"[M27] spawning {IgContent.KnightDrop} at ({_keepAt.Value.X:F0}, {_keepAt.Value.Y:F0}); Knights now: [{Join(Units(IgContent.Knight))}]");
            return true;
        }

        private static bool KeepLooks()
        {
            var keep = Structures(IgContent.KnightDrop).Find(s => !_keep.Before.Contains(s.Id));
            if (keep.Id <= 0) return false;
            if (_keep.Entity < 0) { _keep.Entity = keep.Id; ShotAt(keep.At, 0.8f, "Knight Drop"); }
            return CheckLook(_keep);
        }

        // ---- D: Maelstrom ----------------------------------------------------------------------------------------------

        private static DropzoneModeSystem Dropzone() => Battle.GameModeSystem?.CurrentModeSystem?.TryCast<DropzoneModeSystem>();

        private static readonly string[] VanillaDrops =
            { "SpaceMarine:dropzone_skirmish_spm", "Ork:dropzone_skirmish_ork", "Necron:dropzone_skirmish_nec", "AdeptusMechanicus:dropzone_skirmish_adm" };
        private const string GuardDrop = "dropzone_skirmish_imp";   // a literal: m27v reads it in Vanilla mode, too

        /// <summary>The faction configs and overrides the running battle uses, after the template pass.</summary>
        private static void DropSetup(out List<string> configs, out List<string> overrides, out string text)
        {
            configs = new List<string>();
            overrides = new List<string>();
            var d = Dropzone()?.GameModeData ?? throw new InvalidOperationException("the battle runs no Dropzone mode");
            for (int i = 0; d.FactionConfigs != null && i < d.FactionConfigs.Count; i++) configs.Add($"{d.FactionConfigs[i]?.Faction}:{d.FactionConfigs[i]?.ConfigIdentifier}");
            for (int i = 0; d.TemplateOverrides != null && i < d.TemplateOverrides.Count; i++) overrides.Add(d.TemplateOverrides[i]);
            text = $"[{Join(configs)}], {d.DropzoneMode}, template {d.TemplateIdentifier}, overrides [{Join(overrides)}], won at {d.VictoryPointWinThreshold:F0} points, first drop after {d.InitialDelay} s, then every {d.DropDelay} s";
        }

        private static void CheckDropSetup()
        {
            DropSetup(out var configs, out var overrides, out string text);
            Expect(configs.Count == 5 && configs.Contains("ImperialGuard:" + GuardDrop) && VanillaDrops.All(configs.Contains) && overrides.Contains("FactionConfigs"), $"the battle's drops: {text}");
        }

        private sealed class Drop
        {
            internal string Config;
            internal Vector2D At;
            internal float Since;
        }

        private static readonly Dictionary<int, Drop> _drops = new Dictionary<int, Drop>();
        private static float _pointsLogAt;

        /// <summary>The crates on the ground now, new ones logged and kept.</summary>
        private static List<int> DropsNow()
        {
            var dz = Dropzone();
            var ids = new IlList();
            dz.GetSpawnedDrops(ids);
            var now = new List<int>();
            for (int i = 0; i < ids.Count; i++)
            {
                DropzoneDrop d = null;
                if (!dz.TryGetSpawnedCrateData(ids[i], out d) || d == null) continue;
                now.Add(ids[i]);
                if (_drops.ContainsKey(ids[i])) continue;
                var drop = new Drop { Config = d.ConfigIdentifier, At = d.Position, Since = _t };
                _drops[ids[i]] = drop;
                Log.LogInfo($"[M27] t={_t:F0}s drop {_drops.Count}: {drop.Config} #{ids[i]} at ({drop.At.X:F0}, {drop.At.Y:F0})");
            }
            return now;
        }

        private static float Points(int team)
        {
            float v = 0f;
            var values = Dropzone()?._currentValues ?? Battle.GameModeSystem?.CurrentModeSystem?.TryCast<DominationModeSystem>()?._currentValues;
            return values != null && values.TryGetValue((TeamId)team, out v) ? v : 0f;
        }

        private static string AllPoints() => Join(_slots.Select(s => s.Team).Distinct().Select(t => $"team {t}: {Points(t):F0}"));

        private static bool CountDrops()
        {
            DropsNow();
            if (_t >= _pointsLogAt) { _pointsLogAt = _t + 60f; Log.LogInfo($"[M27] t={_t:F0}s victory points {AllPoints()}; {_drops.Count} drops so far"); }
            return _t >= _endAt - 5f;
        }

        private static void JudgeDrops()
        {
            var by = _drops.Values.GroupBy(d => d.Config).ToDictionary(g => g.Key, g => g.Count());
            string text = $"{_drops.Count} drops by t={_t:F0}s: [{Join(by.Select(kv => $"{kv.Key} {kv.Value}"))}]";
            by.TryGetValue(GuardDrop, out int ours);
            Expect(_drops.Count >= 5 && _drops.Count > ours, $"drops come, and not only the Guard's (the reader works): {text}");
            // the picker favours the team that had none: none for us by t=900 s is a chance of 0.9 % in a team match, less in a duel
            Expect(ours > 0, $"at least one drop for the Guard (by chance none in at most 1 of 100 matches: run it again before you look for a fault): {text}");
        }

        /// <summary>Two more squads: the crates come down halfway to the enemy.</summary>
        private static bool Reinforce()
        {
            var at = Pos(_hq) ?? throw new InvalidOperationException("no position of the headquarters");
            for (int i = -1; i <= 1; i += 2)
                Battle.Instance.RequestSpawnUnit(IgContent.Cadians, (BattleSlotId)_slot, -1, new Vector2D(at.X + 14f * i, at.Y + 24f), 0f, 0f, EntitySpawnedSource.Debug, 1f);
            return true;
        }

        private static List<int> Squads() => Units(IgContent.Cadians).Concat(Units(IgContent.ShockTroops)).ToList();

        // D3's crate: the entity, when the squads were sent; our points and the closest squad's distance when it was last there; when it
        // was gone
        private static int _crate = -1;
        private static float _sentAt, _orderAt, _pointsBefore, _closest, _goneAt = -1f;
        private static bool _crateShot, _tookOurs, _tookOther;

        /// <summary>Sends every squad to a crate until one meant for the Guard is taken. Taking one: a squad within 15 m for 20 s, without an
        /// order. From t = 400 s on, when none for the Guard has come, any crate will do. True when done or out of time.</summary>
        private static bool CaptureDrops()
        {
            var now = DropsNow();
            var squads = Squads();
            if (_crate >= 0)
            {
                var d = _drops[_crate];
                bool there = now.Contains(_crate);
                float points = Points(_team);
                if (there)
                {
                    _goneAt = -1f;
                    _pointsBefore = points;   // so an ally's crate on the way does not count as this one
                    _closest = squads.Count == 0 ? float.MaxValue : squads.Min(u => Dist(Pos(u), d.At));
                    if (_closest <= 25f && !_crateShot) { _crateShot = true; ShotAt(d.At, 0.6f, $"Maelstrom crate ({d.Config})"); }
                    if (_t - _sentAt < 180f && squads.Count > 0)
                    {
                        if (_t >= _orderAt && _closest > 12f) SendTo(squads, d.At);
                        return false;
                    }
                }
                else if (_goneAt < 0f) _goneAt = _t;
                if (!there && _t < _goneAt + 1.5f) return false;   // the points come with a later message
                bool took = !there && _closest <= 15f && points >= _pointsBefore + 9f;
                Log.LogInfo($"[M27] t={_t:F0}s {d.Config} #{_crate}: {(took ? "taken by us" : there ? "given up" : "gone, not ours")}; closest squad {(_closest < 1000f ? _closest : -1f):F0} m, our points {_pointsBefore:F0} -> {points:F0}, {squads.Count} squads left");
                if (took && d.Config == GuardDrop) _tookOurs = true;
                else if (took) _tookOther = true;
                _crate = -1;
            }
            if (_tookOurs || _t >= _endAt - 200f || squads.Count == 0) return true;   // no time or nobody left for another one
            var hq = Pos(_hq) ?? default;
            var next = now.Where(e => _drops[e].Config == GuardDrop || (_t >= 400f && !_tookOther)).OrderBy(e => _drops[e].Config == GuardDrop ? 0 : 1).ThenBy(e => Dist(hq, _drops[e].At)).ToList();
            if (next.Count == 0) return false;
            _crate = next[0];
            _crateShot = false;
            _closest = float.MaxValue;
            _goneAt = -1f;
            _sentAt = _t;
            _pointsBefore = Points(_team);
            // the open question of the recipe: does PerPlayer limit who may take a crate?
            var may = Join(_slots.Select(s => $"slot {s.Id} {Battle.ConquerSystem.IsConqueringPossible(_crate, (BattleSlotId)s.Id)}"));
            Log.LogInfo($"[M27] t={_t:F0}s {squads.Count} squads sent to {_drops[_crate].Config} #{_crate}, {Dist(hq, _drops[_crate].At):F0} m from the headquarters; may take it: {may}");
            SendTo(squads, _drops[_crate].At);
            return false;
        }

        private static void SendTo(List<int> squads, Vector2D at)
        {
            _orderAt = _t + 15f;   // again: a squad in a fight forgets its order
            var ids = new IlList();
            foreach (int u in squads) ids.Add(u);
            Battle.Instance.RequestSelect(SelectMode.Replace, ids, (BattleSlotId)_slot);
            Battle.Instance.RequestMove(at, new Vector2D(1f, 0f), -1, false);
            Quiet(1f);
        }

        private static bool JudgeCapture()
        {
            string points = AllPoints();
            if (!_drops.Values.Any(d => d.Config == GuardDrop)) ExpectI(_tookOther, $"no drop for the Guard came; it took another crate: {_tookOther}; {points}");
            else ExpectI(_tookOurs, $"the Guard took a crate meant for it and got the points: {_tookOurs} (another crate: {_tookOther}); {points}");
            return true;
        }

        // ---- M: Domination -----------------------------------------------------------------------------------------------

        private static int _flag = -1;
        private static Vector2D _flagAt;

        private static bool SendToFlag()
        {
            var hq = Pos(_hq) ?? throw new InvalidOperationException("no position of the headquarters");
            _flag = Nearest("bdg_com_flagpole_s1", hq, out _flagAt);
            var squads = Squads();
            Expect(_flag >= 0 && squads.Count > 0, $"a neutral flag #{_flag} and squads to take it: [{Join(squads)}]");
            if (_flag < 0 || squads.Count == 0) { _stopRow = true; return true; }
            var ids = new IlList();
            foreach (int u in squads) ids.Add(u);
            Battle.Instance.RequestSelect(SelectMode.Replace, ids, (BattleSlotId)_slot);
            Quiet(1.5f);
            Battle.Instance.RequestCaptureConquerable(_flag, false);
            Log.LogInfo($"[M27] {squads.Count} squads sent to flag #{_flag} at ({_flagAt.X:F0}, {_flagAt.Y:F0}), {Dist(hq, _flagAt):F0} m from the headquarters");
            return true;
        }

        private static bool FlagTaken()
        {
            float points = Points(_team);
            string all = AllPoints();
            _pointsBefore = points;
            Expect(true, $"the Guard took flag #{_flag} by t={_t:F0}s; {all}");   // the step before waited for it, or failed
            ShotAt(_flagAt, 0.6f, "a flag the Guard holds (without a banner: the pole has none for faction 5)");
            return true;
        }

        private static bool FlagHeld()
        {
            float points = Points(_team);
            int owner = OwnerOf(_flag);
            ExpectI(points > _pointsBefore, $"the flag gives points: {_pointsBefore:F0} -> {points:F0} in 20 s (owner now slot {owner})");
            return true;
        }

        // ---- W: Defence, T: more players --------------------------------------------------------------------------------

        private static int _waveStart = -1, _waveMost;

        private static bool CountWaves()
        {
            int n = _slots.Where(s => s.Id != _slot).Sum(s => Units(null, s.Id).Count) + Units(null, 0).Count;
            if (_waveStart < 0) _waveStart = n;
            _waveMost = Math.Max(_waveMost, n);
            Log.LogInfo($"[M27] t={_t:F0}s {n} units that are not ours, {Units(null).Count} ours, headquarters health {Health(_hq):F0}");
            return _t >= _endAt - 5f;
        }

        private static void JudgeWaves() => ExpectI(_waveMost > _waveStart, $"waves come: {_waveStart} units that are not ours at the start, {_waveMost} at the most");

        private static bool CheckPlayers()
        {
            var idle = new List<string>();
            var text = new List<string>();
            foreach (var s in _slots)
            {
                if (s.Id == _slot) continue;
                int hqs = Hqs(s.Id), units = Units(null, s.Id).Count;
                text.Add($"slot {s.Id} {s.Faction} ({(s.Enemy ? "enemy" : "ally")}): {hqs} HQ, {units} units");
                if (hqs == 0 || units == 0) idle.Add("slot " + s.Id);
            }
            ExpectI(text.Count > 0 && idle.Count == 0, $"every computer player has a headquarters and units: [{Join(text)}]");
            return true;
        }

        // ---- C11, C13: isolation ---------------------------------------------------------------------------------------

        private static bool Isolation()
        {
            // what each slot is offered; ours is the control. Our own upgrades only: the skirmish template lists vanilla upg_imp_* for everybody
            var got = new Dictionary<int, List<string>>();
            var upgrades = IgContent.OwnObjects.Where(o => o.Type == nameof(KData.UpgradeData)).Select(o => o.Id).ToList();
            foreach (var s in _slots)
            {
                var l = got[s.Id] = new List<string>();
                foreach (string id in IgContent.Constructions)
                {
                    ConstructionOptionModel m = null;
                    if (Battle.ConstructionSystem.TryGetConstructionOptionByIdentifier((BattleSlotId)s.Id, id, out m) && m != null) l.Add(id);
                }
                foreach (string id in upgrades)
                {
                    UpgradeOptionId o = UpgradeOptionId.Invalid;
                    if (Battle.UpgradeSystem.TryGetUpgradeOptionId((BattleSlotId)s.Id, id, out o)) l.Add(id);
                }
            }
            BuiltIns(armed: _look == Look.Guard, "at the end");
            var others = got.Where(kv => kv.Key != _slot && kv.Value.Count > 0).Select(kv => $"slot {kv.Key}: {Join(kv.Value)}").ToList();
            bool mine = got[_slot].Contains(IgContent.ConBarracks) && got[_slot].Contains(IgContent.ListeningPostUpgrade);
            Expect(mine && others.Count == 0, $"{got[_slot].Count} Guard construction options and upgrades for our slot (barracks and Vox Relay among them {mine}), none for another (others: [{Join(others)}])");
            return true;
        }

        /// <summary>What the next start does, and the one after it: the scheme goes, and the same one comes back. In one step: the game must
        /// not paint in between.</summary>
        private static void Rearm()
        {
            if (!Needs(_look == Look.Guard, "off and on again (no scheme is armed in this run)")) return;
            var list = Painter()._builtInSchemes;
            var ours = IgContent.GuardScheme.Scheme.Pointer;
            IgContent.GuardScheme.Apply(false, "test");
            int off = list.Count;
            bool gone = Painter().GetScheme(Cadian, F.ImperialGuard) == null && !IgContent.GuardScheme.On;
            IgContent.GuardScheme.Apply(false, "test");
            int twice = list.Count;
            IgContent.GuardScheme.Apply(true, "test");
            Expect(gone && off == Presets.Length && twice == off, $"disarmed: {off} schemes (expected {Presets.Length}), '{Cadian}' gone {gone}; a second time changes nothing ({twice})");
            Expect(IgContent.GuardScheme.On && list.Count == off + 1 && Painter().GetScheme(Cadian, F.ImperialGuard)?.Pointer == ours, $"armed again: {list.Count} schemes, the same object");
        }

        // ---- the end ------------------------------------------------------------------------------------------------------

        private static string UiState() => Svc.Get<KingArt.Ui.Public.Services.IUiStateMachine>()?.CurrentStateId ?? "";

        private static void End()
        {
            Expect(_beats > 0, $"heartbeat: {_beats} samples, at least {(_beats > 0 ? _minBeat : 0)} ticks per sample ({TicksPerSecond:F0} needed)");
            if (!TestMap) { Finish(); return; }
            // no "done" yet: a second match that does not come has to show
            MatchOver = true;
            Log.LogInfo($"[M27] the Guard match is over: {_passed} passed, {_failed} failed, {_unexpected} unexpected so far; next in this session: {AfterGuard}");
        }

        private static bool Heartbeat()
        {
            if (_t < _nextBeat) return false;
            int tick = Battle.Instance.CurrentTick;
            if (_lastTick >= 0)
            {
                int d = tick - _lastTick;
                if (d < (int)TicksPerSecond)
                {
                    Expect(false, $"simulation stalled at t={_t:F0}s: {d} ticks in {_t - _lastBeatAt:F1} s");
                    Finish();
                    return true;
                }
                _beats++;
                _minBeat = Math.Min(_minBeat, d);
                if (_t >= _nextRateLog)
                {
                    _nextRateLog = _t + 60f;
                    Log.LogInfo($"[M27] t={_t:F0}s simulation rate: {d} ticks in {_t - _lastBeatAt:F1} s (160 per 10 s nominal)");
                }
            }
            _lastTick = tick;
            _lastBeatAt = _t;
            _nextBeat = _t + 10f;
            return false;
        }

        private static bool MatchEnded()
        {
            var os = Battle.OutcomeSystem;
            if (os == null || !os.GameIsEnding) return false;
            Expect(false, $"the match goes on until the plan ends (it ended at t={_t:F0}s, state {os.CurrentState}, our headquarters {Hqs(_slot)})");
            Finish();
            return true;
        }

        // ---- raiders (m26's) ------------------------------------------------------------------------------------------------

        /// <summary>True when no Guard unit or structure is within the victim's radius + 10 m and our headquarters is farther than 40 m: the
        /// debug kill is an explosion over the victim's radius.</summary>
        private static bool SafeAround(int victim, List<Vector2D> units, List<Vector2D> structures)
        {
            Vector2D p = default;
            float r = 5f;
            if (!Battle.SpatialSystem.TryGetPositionAndRadius(victim, out p, out r)) return false;
            return Dist(Pos(_hq), p) > 40f && !units.Exists(q => Dist(q, p) <= r + 10f) && !structures.Exists(q => Dist(q, p) <= r + 10f);
        }

        private static void KillRaiders()
        {
            List<Vector2D> At(IEnumerable<int> entities) => entities.Select(Pos).Where(p => p.HasValue).Select(p => p.Value).ToList();
            var ids = new IlList();
            Battle.StructureSystem.GetBattleSlotStructuresEntityIds((BattleSlotId)_slot, ids);
            var own = new List<int>();
            for (int i = 0; i < ids.Count; i++) own.Add(ids[i]);
            var structures = At(own);
            var units = At(Units(null));
            var builders = At(Units(IgContent.Enginseer));
            var killed = new List<int>();
            var removed = new List<int>();
            foreach (var s in _slots)
            {
                if (!s.Enemy) continue;
                foreach (int u in Units(null, s.Id))
                {
                    var p = Pos(u);
                    if (!p.HasValue || !(structures.Exists(q => Dist(q, p.Value) <= RaidRadius) || builders.Exists(q => Dist(q, p.Value) <= BuilderRadius))) continue;
                    if (SafeAround(u, units, structures)) { Battle.Instance.RequestKillEntity(EntityType.Unit, u); killed.Add(u); }
                    // at the Enginseer nobody of ours shoots back: taken off the field without an explosion
                    else if (builders.Exists(q => Dist(q, p.Value) <= 25f)) { Battle.Instance.RequestRemoveUnit(u); removed.Add(u); }
                }
            }
            if (killed.Count + removed.Count > 0) Log.LogInfo($"[M27] t={_t:F0}s enemy units near the base: killed [{Join(killed)}], removed at an Enginseer [{Join(removed)}]");
        }

        // ---- units, structures, positions -----------------------------------------------------------------------------------

        private static List<int> Units(string identifier) => Units(identifier, _slot);

        private static List<int> Units(string identifier, int slot)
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

        private static List<(int Id, StructurePhase Phase, Vector2D? At)> Structures(string identifier)
        {
            var r = new List<(int, StructurePhase, Vector2D?)>();
            var ss = Battle.StructureSystem;
            var ids = new IlList();
            ss.GetBattleSlotStructuresEntityIds((BattleSlotId)_slot, ids);
            for (int i = 0; i < ids.Count; i++)
            {
                StructureId st = StructureId.Invalid;
                if (ss.IsStructure(ids[i], out st) && ss.GetIdentifier(st) == identifier) r.Add((ids[i], ss.GetCurrentPhase(st), Pos(ids[i])));
            }
            return r;
        }

        private static StructurePhase Phase(int entity)
        {
            StructureId st = StructureId.Invalid;
            return entity >= 0 && Battle.StructureSystem.IsStructure(entity, out st) ? Battle.StructureSystem.GetCurrentPhase(st) : (StructurePhase)(-1);
        }

        private static int Hqs(int slot)
        {
            var ids = new IlList();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)slot, ids);
            return ids.Count;
        }

        private static int FirstHq(int slot)
        {
            var ids = new IlList();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)slot, ids);
            return ids.Count > 0 ? ids[0] : -1;
        }

        /// <summary>The neutral structure of that kind nearest to a point; -1 if there is none.</summary>
        private static int Nearest(string identifier, Vector2D to, out Vector2D at)
        {
            at = default;
            int best = -1;
            float near = float.MaxValue;
            var ss = Battle.StructureSystem;
            foreach (int owner in new[] { 0, -1 })
            {
                var ids = new IlList();
                ss.GetBattleSlotStructuresEntityIds((BattleSlotId)owner, ids);
                for (int i = 0; i < ids.Count; i++)
                {
                    StructureId st = StructureId.Invalid;
                    var p = Pos(ids[i]);
                    if (!p.HasValue || !ss.IsStructure(ids[i], out st) || ss.GetIdentifier(st) != identifier || Dist(p, to) >= near) continue;
                    near = Dist(p, to);
                    best = ids[i];
                    at = p.Value;
                }
            }
            return best;
        }

        /// <summary>The structure that stands there now (a capture or an upgrade puts a new one on the same place); -1 if none.</summary>
        private static int StructureAt(Vector2D at, out string identifier, out int owner)
        {
            identifier = "-";
            owner = -9;
            var ss = Battle.StructureSystem;
            var ids = new IlList();
            ss.GetStructuresEntityIds(ids);
            for (int i = 0; i < ids.Count; i++)
            {
                StructureId st = StructureId.Invalid;
                if (Dist(Pos(ids[i]), at) > 2f || !ss.IsStructure(ids[i], out st)) continue;
                identifier = ss.GetIdentifier(st);
                owner = OwnerOf(ids[i]);
                return ids[i];
            }
            return -1;
        }

        private static int OwnerOf(int entity) => (int)Battle.BattleParticipantSystem.GetBattleSlotId(entity);

        private static float Health(int entity)
        {
            DamageModelId m = DamageModelId.Invalid;
            return entity >= 0 && Battle.CombatSystem.TryGetDamageModelId(entity, out m) ? Battle.CombatSystem.GetCurrentHealth(m, UnitAttachmentTargeting.Both) : -1f;
        }

        private static Vector2D? Pos(int entity)
        {
            Vector2D p = default;
            return entity >= 0 && Battle.SpatialSystem.TryGetPosition(entity, out p) ? p : (Vector2D?)null;
        }

        private static float Dist(Vector2D? a, Vector2D b) =>
            a.HasValue ? MathF.Sqrt((a.Value.X - b.X) * (a.Value.X - b.X) + (a.Value.Y - b.Y) * (a.Value.Y - b.Y)) : float.MaxValue;

        private static void Select(int entity)
        {
            if (entity < 0) return;
            var ids = new IlList();
            ids.Add(entity);
            Battle.Instance.RequestSelect(SelectMode.Replace, ids, (BattleSlotId)_slot);
        }

        private static void ShotAt(Vector2D? at, float zoom, string what)
        {
            if (!at.HasValue) { Log.LogInfo($"[M27] no position for the screenshot '{what}'"); return; }
            TestDriver.ShotAt(at.Value.X, at.Value.Y, zoom, what);
        }

        /// <summary>The screen as it is: the camera stays.</summary>
        private static void ShotScreen(string what) => TestDriver.ShotAt(float.NaN, float.NaN, float.NaN, what);

        // ---- m27v: reads only --------------------------------------------------------------------------------------------------

        private static bool GuardMode => Plugin.ModeSetting.Value == Mode.AstraMilitarum;

        private static List<Seq> ObserverRows()
        {
            ReadMatch();
            _endAt = Maelstrom ? 110f : 40f;
            int tick = -1;
            float since = 0f;
            Log.LogInfo($"[M27] observing {_map}, mode {_mode}, mission {_mission}, plugin mode {Plugin.ModeSetting.Value}{(_armedBefore.HasValue ? ", after a Guard match in the same session" : "")}");
            var rows = new List<Seq>
            {
                Row(3f, "V1 the painter without a Guard match", Do(() => { tick = Battle.Instance.CurrentTick; since = _t; PainterIdle(); })),
                Row(4f, "V2 Imperial Guard slots", Do(GuardSlots)),
                Row(5f, "V4 an Imperial Guard building", Sim(0f, GuardBuilding, every: 1f, tries: 12, soft: true)),
                Row(5f, "V6 every player's buildings", Sim(0f, () => OtherPlayers(-1), every: 1f, tries: 60)),
                Row(10f, "V1 the painter again", Do(PainterIdle)),
                Row(10f, "V5 images without a sprite", Do(() => _firstScan = IgImages.Scan().Empty), After(2f, () => Baseline("observer", _firstScan)), Do(() => ShotScreen("observer"))),
            };
            if (Maelstrom)
            {
                rows.Insert(2, Row(4f, "V3 the drop configs of a match without the Guard", Do(VanillaDropSetup)));
                rows.Add(Row(10f, "V3 the first drop", Sim(0f, () => { DropsNow(); return _drops.Count > 0 || _t >= 105f; }, every: 2f, tries: 100), Do(() =>
                    Expect(_drops.Count > 0 && _drops.Values.All(d => VanillaDrops.Any(v => v.EndsWith(":" + d.Config))), $"the first drop is one of the four vanilla configs: [{Join(_drops.Values.Select(d => d.Config))}] by t={_t:F0}s"))));
            }
            if (_armedBefore.HasValue) rows.Insert(0, Row(3f, "V0 what the Guard match left behind", Do(LeftBehind)));
            rows.Add(On("V7 the simulation runs", () => _t >= since + 7f, Do(() =>
            {
                // the rows above read the painter, buildings and images: they would not notice a simulation that stands still
                int ran = Battle.Instance.CurrentTick - tick;
                string text = $"{ran} ticks in {_t - since:F1} s ({TicksPerSecond:F0} needed)";
                if (_campaign) Log.LogInfo($"[M27] V7 {text}: no check in a campaign mission, whose opening scene may hold the simulation");
                else Expect(ran >= (int)TicksPerSecond, $"the simulation runs: {text}");
            })));
            rows.Add(On("end", () => true, Do(Finish)));
            return rows;
        }

        /// <summary>The start of this match has to take away everything the Guard match armed: Skirmish.ArmMatch, not a call of the plan.</summary>
        private static void LeftBehind()
        {
            Expect(_armedBefore == (_look == Look.Guard) && !IgContent.GuardScheme.On, $"the Guard's colours were armed when its match ended ({_armedBefore}) and are not in this one (armed {IgContent.GuardScheme.On})");
            SimData.ReserveSimulationData reserve = null;
            SimData.StratagemCollectionSimulationData stratagems = null;
            SimData.AbstractSimulationData<SimData.ReserveSimulationData>.TryGetEntry(IgContent.GuardReserve, out reserve);
            SimData.AbstractSimulationData<SimData.StratagemCollectionSimulationData>.TryGetEntry(IgContent.StratCollection, out stratagems);
            int faction = reserve == null ? -1 : (int)reserve.Faction, members = stratagems?.StratagemIdentifiers?.Count ?? -1;
            Expect(faction >= 0 && faction != (int)F.ImperialGuard && members == 0, $"its reserve and its stratagems are put away, too: reserve of faction {faction} (not 5), {members} stratagems (0; -1 = not found)");
        }

        private static void PainterIdle()
        {
            BuiltIns(armed: false, $"t={_t:F0}s");
            if (GuardMode) Expect(!IgContent.GuardScheme.On && !Skirmish.IgMatchRunning, $"no Guard match: scheme armed {IgContent.GuardScheme.On}, match flag {Skirmish.IgMatchRunning}");
        }

        private static void GuardSlots()
        {
            var guard = _slots.FindAll(s => s.Faction == F.ImperialGuard);
            if (!Needs(guard.Count > 0, "no Imperial Guard slot on this map")) return;
            foreach (var s in guard)
            {
                bool ok = SlotColours(s.Id, null, out var c);
                Expect(!ok, $"slot {s.Id}: no colours for its buildings, as in the unmodded game ({(ok ? Hex(c) : "nothing")})");
                bool? painted = UnitPainted(s.Id, "imp_guardsman");
                if (painted.HasValue) Expect(painted == false, $"slot {s.Id}: the painter leaves its Guardsmen alone (painted: {Said(painted)})");
                else Log.LogInfo($"[M27] skipped: the paint of slot {s.Id}'s Guardsmen");
            }
        }

        /// <summary>The look of the first Imperial Guard building on the map: a line to compare between runs with and without the mod.</summary>
        private static bool GuardBuilding()
        {
            var ss = Battle.StructureSystem;
            foreach (var s in _slots)
            {
                if (s.Faction != F.ImperialGuard) continue;
                var ids = new IlList();
                ss.GetBattleSlotStructuresEntityIds((BattleSlotId)s.Id, ids);
                for (int i = 0; i < ids.Count; i++)
                {
                    StructureId st = StructureId.Invalid;
                    if (!ss.IsStructure(ids[i], out st) || !Visual(ids[i], out string archetype, out int index, out ModelInstance model)) continue;
                    var p = ReadPaint(model, BloodRavens);   // any three colours: 'another one' in the line is what it has
                    Log.LogInfo($"[M27] V4 {ss.GetIdentifier(st)} #{ids[i]} of slot {s.Id}: archetype '{archetype}', scheme key {index}, {p}");
                    return true;
                }
            }
            if (_t < 14f) return false;
            Log.LogInfo("[M27] skipped: no Imperial Guard building with a model on this map");
            return true;
        }

        private static void VanillaDropSetup()
        {
            DropSetup(out var configs, out var overrides, out string text);
            Expect(configs.Count == VanillaDrops.Length && VanillaDrops.All(configs.Contains) && !overrides.Contains("FactionConfigs"), $"the four vanilla drop configs and no override: {text}");
        }
    }
}
