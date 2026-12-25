// Plan m3 / m4: matches between computer players, started from code one after another in one session, sampled per tick, results
// in CSV files. Developer test code, off unless [Test] Plan = m3. Build 7153 facts used here (m3/4-match.md):
// - BattleView.NextTick(tick) runs on the main thread after the simulation finished the tick and before it starts the next one
//   (PlaybackBuffer.UpdateLocal 03799210), so its postfix may read simulation objects and view actors without a race.
// - LocalCommandHandler.Update caps the frame time at one tick (1/16 s): at most one tick per call of Game.Update.
// - The checksum switch must be set before a battle starts and never for a loaded save (ClientStateVerification needs every tick).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using KingArt.BattleLib;
using KingArt.BattleLib.AI;
using KingArt.BattleLib.BattlePlan;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Config.OperatorConfigs;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Messages.Public;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Statistic;
using KingArt.BattleLib.Systems;
using UnityEngine;
using Vectrics;
using GameConfiguration = Configs.Configurations.GameConfiguration;
using HuntConfiguration = Configs.Configurations.AsyncHuntingConfiguration;
using IlInts = Il2CppSystem.Collections.Generic.List<int>;

namespace AstraMilitarum.Testing
{
    internal static class M3Runner
    {
        internal static ManualLogSource Log;

        // [Test] settings (Plugin.cs)
        internal static string ListFile = "";
        internal static float Speed = 5f;        // game speed; up to 5 the game's own table is used, above it its last entry is raised
        internal static int ExtraTicks;          // further ticks per frame (Game.Update calls); 0 = none
        internal static int SampleTicks = 160;   // 10 s of game time
        internal static bool LowGraphics = true;
        internal static int MaxFps;              // with LowGraphics; 0 = no limit. At least 16 x Speed, or the simulation falls behind
        internal static int SessionMatches = 10; // then the game quits; the run script starts it again until the list is done
        internal static bool NoTelemetry;        // owner's decision (default off): the game's match_result event is not sent for these matches

        internal static bool On => TestDriver.Plan == "m3" && !_notOurs;
        /// <summary>run_m3.sh puts BepInEx/m3/go there right before each start. Without it somebody started the game by hand while the
        /// config was still in test state (a killed run): then the game is left alone.</summary>
        private static bool _notOurs;

        private const int TicksPerMinute = 960;  // TickRate 16

        /// <summary>Short names for the maps the matrices use; any other scenario id is taken as it is.</summary>
        private static readonly Dictionary<string, string> Maps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["H"] = "HiveCity_Manufactorum_HiveCity_Skirmish_2P_02_reduced10",
            ["N"] = "DesertWasteland_NecronRuins_NecronRuins_2p_01",
            ["F"] = "Iceland_FrozenTombs_mp_2p_01",
            ["H4"] = "HiveCity_Manufactorum_HiveCity_Skirmish_4P_01",
            ["N4"] = "DesertWasteland_NecronRuins_mp_4p_01",
            ["DOM"] = "Highlands_SwampLands_mp_2p_01_domination",
            ["DROP"] = "HiveCity_Manufactorum_mp_2P_02_dropzone",
        };

        private sealed class Player
        {
            internal int Slot, Difficulty, Team;   // difficulty 0..4; -1 = a human slot nobody plays
            internal Faction Faction;
            internal string Hero;
            public override string ToString() => $"{Slot}={Short(Faction)}:{(Difficulty < 0 ? "h" : Difficulty.ToString())}";
        }

        private sealed class Match
        {
            internal string Id, Map, Error;
            internal int Seed, Sum, Sample, Dump = -1, Extra;
            internal float Minutes, Speed;
            internal bool Screen, Replay, Fresh;
            internal string Duels = "";            // fights from BepInEx/m3/duels/<name>.tsv instead of a match; the slots are human ones
            internal readonly List<int> Shots = new List<int>();   // ticks
            internal readonly List<Player> Players = new List<Player>();
            internal string Factions => string.Join("+", Players.Select(p => Short(p.Faction)).OrderBy(x => x, StringComparer.Ordinal));
            internal bool HasGuard => Players.Exists(p => p.Faction == Faction.ImperialGuard);
        }

        /// <summary>One started match: what the tick postfix records and the frame step writes out.</summary>
        private sealed class Run
        {
            internal Match M;
            internal IntPtr Battle;
            internal int Tick = -1, ActualSeed, Frames;
            internal float AskedAt, LoadedAt = -1, LastTickAt, EndedAt = -1;
            internal string End;                   // won, limit, crash, stuck, gone, load
            internal string Winners = "", Losers = "", Kind = "", Crash = "";
            internal readonly List<uint> Sums = new List<uint>();
            internal readonly Dictionary<int, HashSet<string>> Seen = new Dictionary<int, HashSet<string>>();
            internal readonly Dictionary<int, int> MaxPhase = new Dictionary<int, int>();
            internal readonly Dictionary<string, int> First = new Dictionary<string, int>();   // "slot|event" -> tick
            internal readonly Dictionary<int, string> Setup = new Dictionary<int, string>();   // Guard AI slots: "ok" or what is wrong
            internal List<uint> Reference;         // the recorded match's checksums, while its replay runs
            internal int FirstDiff = -1, InvalidTick = -1;
            internal bool EndPicture;
            internal readonly StringBuilder Samples = new StringBuilder();
            internal readonly Dictionary<int, (int Last, int Most)> Men = new Dictionary<int, (int, int)>();   // by unit
            internal readonly Dictionary<int, int> Back = new Dictionary<int, int>();   // by slot
        }

        private enum S { Menu, Starting, Running, Ended, Leaving, Finished }

        private static readonly List<Match> Todo = new List<Match>();
        private static S _state = S.Menu;
        private static Run _run;
        private static float _menuSince = -1, _nextPoll, _speedAt;
        private static int _played;
        private static string _dir, _buildId;
        private static bool _lowSet;
        private static readonly Dictionary<string, bool> HuntBefore = new Dictionary<string, bool>();

        // ---- set-up ------------------------------------------------------------------------------------------

        internal static void Install(Harmony h)
        {
            Log = Plugin.Logger;
            _dir = Path.Combine(Paths.BepInExRootPath, "m3");
            Directory.CreateDirectory(Path.Combine(_dir, "sums"));
            string go = Path.Combine(_dir, "go");
            if (!File.Exists(go)) { _notOurs = true; Log.LogWarning("[M3] Plan = m3, but run_m3.sh did not start this game: leaving it alone"); return; }
            File.Delete(go);
            _buildId = typeof(Plugin).Module.ModuleVersionId.ToString("N").Substring(0, 8);
            // all targets: one alias on 7153; int, class or no parameters
            h.Patch(AccessTools.Method(typeof(BattleView), nameof(BattleView.NextTick)),                                        // 030D9A80
                postfix: new HarmonyMethod(typeof(M3Runner), nameof(TickAfter)));
            h.Patch(AccessTools.Method(typeof(Assets.Code.Gameplay.GameResultService), "IsGameFinished"),                       // 00775520
                postfix: new HarmonyMethod(typeof(M3Runner), nameof(ResultAfter)) { priority = Priority.Last });
            h.Patch(AccessTools.Method(typeof(KingArt.Application.ServiceGame), "OnGameCrashed"),                               // 00F638C0
                postfix: new HarmonyMethod(typeof(M3Runner), nameof(CrashAfter)));
            if (NoTelemetry)
                h.Patch(AccessTools.Method(typeof(Assets.Code.Telemetry.MatchResultTelemetryProcessor), "Process"),             // 006817C0
                    prefix: new HarmonyMethod(typeof(M3Runner), nameof(NoMatchTelemetry)));
            ReadList();
        }

        private static void ReadList()
        {
            string file = Path.IsPathRooted(ListFile) ? ListFile : Path.Combine(_dir, string.IsNullOrEmpty(ListFile) ? "matches.tsv" : ListFile);
            if (!File.Exists(file)) { Log.LogError("[M3] no match list " + file); return; }
            var done = new HashSet<string>(StringComparer.Ordinal);
            string results = Path.Combine(_dir, "results.csv");
            if (File.Exists(results)) foreach (var l in File.ReadLines(results).Skip(1)) done.Add(l.Split(',')[0]);
            foreach (var raw in File.ReadLines(file))
            {
                string line = raw.Trim();
                if (line == "" || line[0] == '#') continue;
                var m = Parse(line);
                if (m.Error != null) { Log.LogError($"[M3] FAILED: match line '{line}': {m.Error}"); continue; }
                if (!done.Contains(m.Id)) Todo.Add(m);
            }
            Log.LogInfo($"[M3] {Todo.Count} matches to play, {done.Count} in results.csv, build id {_buildId}, mode {(Plugin.ModeSetting.Value)}");
        }

        /// <summary>id TAB map TAB seed TAB minutes TAB "1=IG:3 2=ORK:3[:hero[:team]]" TAB "sum=1 speed=5 extra=0 sample=160 dump=-1 end=screen shot=4,10 replay=1 fresh=1 duels=ork"</summary>
        private static Match Parse(string line)
        {
            var m = new Match { Speed = Speed, Extra = ExtraTicks, Sample = SampleTicks };
            try
            {
                var f = line.Split('\t');
                if (f.Length < 5) { m.Error = "needs id, map, seed, minutes, players"; return m; }
                m.Id = f[0].Trim();
                m.Map = Maps.TryGetValue(f[1].Trim(), out var full) ? full : f[1].Trim();
                m.Seed = int.Parse(f[2], CultureInfo.InvariantCulture);
                m.Minutes = float.Parse(f[3], CultureInfo.InvariantCulture);
                foreach (var part in f[4].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = part.Split('=');
                    var v = kv[1].Split(':');
                    m.Players.Add(new Player
                    {
                        Slot = int.Parse(kv[0], CultureInfo.InvariantCulture),
                        Faction = Long(v[0]),
                        Difficulty = v[1] == "h" ? -1 : int.Parse(v[1], CultureInfo.InvariantCulture),
                        Hero = v.Length > 2 ? v[2] : "",
                        Team = v.Length > 3 ? int.Parse(v[3], CultureInfo.InvariantCulture) : 0,
                    });
                }
                if (f.Length > 5)
                    foreach (var part in f[5].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var kv = part.Split('=');
                        switch (kv[0])
                        {
                            case "sum": m.Sum = int.Parse(kv[1]); break;
                            case "speed": m.Speed = float.Parse(kv[1], CultureInfo.InvariantCulture); break;
                            case "extra": m.Extra = int.Parse(kv[1]); break;
                            case "sample": m.Sample = int.Parse(kv[1]); break;
                            case "dump": m.Dump = int.Parse(kv[1]); break;
                            case "end": m.Screen = kv[1] == "screen"; break;
                            case "shot": foreach (var x in kv[1].Split(',')) m.Shots.Add(int.Parse(x) * TicksPerMinute); break;   // game minutes; only when slot 1 plays the Guard
                            case "replay": m.Replay = kv[1] == "1"; break;
                            case "duels": m.Duels = kv[1]; break;
                            case "fresh": m.Fresh = kv[1] == "1"; break;   // over the main menu, never straight from the last battle
                            default: m.Error = "unknown option " + kv[0]; break;
                        }
                    }
                if (m.Seed < 0) m.Error = "a seed below 0 means the clock (ServiceGame.StartLocal)";
                if (m.Replay && m.Sum == 0) m.Sum = 1;   // SaveReplay writes the checksums only then
                if (m.HasGuard && Plugin.ModeSetting.Value != Mode.AstraMilitarum) m.Error = "a Guard slot needs Mode = AstraMilitarum";
            }
            catch (Exception e) { m.Error = e.Message; }
            return m;
        }

        private static string Short(Faction f) => f == Faction.SpaceMarine ? "SPM" : f == Faction.Ork ? "ORK" : f == Faction.Necron ? "NEC"
            : f == Faction.AdeptusMechanicus ? "ADM" : f == Faction.ImperialGuard ? "IG" : f.ToString();
        private static Faction Long(string s) => s == "SPM" ? Faction.SpaceMarine : s == "ORK" ? Faction.Ork : s == "NEC" ? Faction.Necron
            : s == "ADM" ? Faction.AdeptusMechanicus : s == "IG" ? Faction.ImperialGuard : throw new FormatException("faction " + s);

        // ---- hooks -------------------------------------------------------------------------------------------

        private static void TickAfter(BattleView __instance, int __0)
        {
            if (!On || _run == null || _run.End != null) return;
            try { OnTick(__instance, __0); }
            catch (Exception e) { Log.LogError($"[M3] FAILED: tick {__0}: {e}"); _run.End = "probe"; }
        }

        /// <summary>A test match never reaches the results: no XP, no statistics, no upload; with end=screen the screen shows, without progress.</summary>
        private static void ResultAfter(ref bool __result, ref GameFinishedMessage __0)
        {
            if (!On || !__result || _run == null) return;
            if (__0 != null) __0.ShouldGrantAchievementProgress = false;
            if (!_run.M.Screen) __result = false;
        }

        private static void CrashAfter(GameCrashedMessage __0)
        {
            if (!On || _run == null || _run.End != null) return;
            _run.Crash = (__0?.CrashedReason ?? "?").Split('\n')[0].Trim();
            _run.End = "crash";
        }

        private static bool NoMatchTelemetry()
        {
            if (!On) return true;
            Log.LogInfo("[M3] match report not sent (M3NoTelemetry)");   // the proof that the game asked and got nothing
            return false;
        }

        // ---- the frame step ----------------------------------------------------------------------------------

        /// <summary>Called every frame by the test driver once the start-up grace is over.</summary>
        internal static void Frame(float now)
        {
            try { Step(now); }
            catch (Exception e)
            {
                if (++_frameErrors <= 3) Log.LogError($"[M3] FAILED: frame step in state {_state}: {e}");
                if (_run != null && _run.End == null) _run.End = "probe";                    // the next step writes the result
                else if (_frameErrors > 100 && _state != S.Finished) Finish("the frame step keeps failing");
            }
        }

        private static int _frameErrors;

        private static void Step(float now)
        {
            if (_state == S.Finished) return;
            if (_pictureAt > 0 && now >= _pictureAt) { _pictureAt = -1; TakePicture(_picture); }
            var lm = Svc.Get<KingArt.Application.ILoadingManager>();
            if (lm == null) return;
            if (_state == S.Running && _run.End == null)
            {
                _run.Frames++;
                if (_run.M.Extra > 0 && !lm.IsLoading)
                {
                    var game = Svc.Get<KingArt.GameLib.Game>();
                    for (int i = 0; i < _run.M.Extra && _run.End == null; i++) game.Update(1f / 16f);   // one tick each
                }
            }
            if (now < _nextPoll) return;
            _nextPoll = now + 0.2f;
            var ui = Svc.Get<KingArt.Ui.Public.Services.IUiStateMachine>();
            string ustate = ui?.CurrentStateId;
            switch (_state)
            {
                case S.Menu:
                    if ((ustate != "IIS" && ustate != "MainMenu") || ui.InTransition || lm.IsLoading) { _menuSince = -1; return; }
                    if (_menuSince < 0) _menuSince = now;
                    if (now - _menuSince < 3f) return;
                    Next(now, lm);
                    return;
                case S.Starting:
                    if (_run.End == null && now - _run.AskedAt > 300f) _run.End = "load";   // longest load in the saved logs: 211 s
                    if (_run.End != null) { _state = S.Ended; return; }
                    if (lm.IsLoading || _run.Battle == IntPtr.Zero || !ui.IsIngameState(ustate)) return;
                    _run.LoadedAt = _run.LastTickAt = now;
                    _state = S.Running;
                    SetSpeed(_run.M.Speed);
                    Log.LogInfo($"[M3] {_run.M.Id}: running after {now - _run.AskedAt:F0} s, seed {_run.ActualSeed}");
                    return;
                case S.Running:
                    if (_run.End == null && now - _run.LastTickAt > 60f) _run.End = Battle.Instance == null ? "gone" : "stuck";
                    if (_run.End != null) { _run.EndedAt = now; _state = S.Ended; return; }
                    if (now >= _speedAt) { _speedAt = now + 2f; SetSpeed(_run.M.Speed); KeepSmall(); }   // a pause or a new battle resets the speed
                    return;
                case S.Ended:
                    if (_run.EndedAt < 0) _run.EndedAt = now;
                    if (_run.M.Screen && now - _run.EndedAt < 15f)
                    {
                        if (!_run.EndPicture && now - _run.EndedAt > 8f) { _run.EndPicture = true; TakePicture(Id(_run) + ".end.png"); }
                        return;
                    }
                    WriteResult(now);
                    bool clean = _run.End == "won" || _run.End == "limit";
                    if (_run.M.Replay && _run.Reference == null && clean) { StartReplay(now, lm); return; }
                    if (_run.End == "crash" || _run.End == "probe") { Finish("a match crashed; the run script goes on in a new session"); return; }
                    if (_played >= SessionMatches) { Finish("session limit"); return; }
                    // Play Again and Restart start a new battle straight from a running or finished one (RestartScenario 00F5CCF0). That
                    // path keeps the map and skips PrewarmPools, so it is only used for the same map and factions. The checksum level must
                    // be the same too: switched on under a running battle, ClientStateVerification.VerifyState (033409A0) finds no states
                    // from tick 0 and posts a GameCrashedMessage.
                    var next = Todo.Count > 0 ? Todo[0] : null;
                    if (next != null && next.Map == _run.M.Map && next.Factions == _run.M.Factions && next.Sum == _run.M.Sum && !next.Fresh && clean) { Next(now, lm); return; }
                    SetSpeed(1f);
                    Cheats.BackToMainMenu();
                    _menuSince = -1;
                    _state = S.Menu;
                    return;
            }
        }

        private static void Next(float now, KingArt.Application.ILoadingManager lm)
        {
            if (Todo.Count == 0) { Finish("the list is done"); return; }
            var m = Todo[0];
            Todo.RemoveAt(0);
            _run = new Run { M = m, AskedAt = now };
            _played++;
            LowerGraphics();
            try
            {
                Checksums(m.Sum);
                KingArt.BattleLib.AI.Skirmish.SkirmishAiSettings.LogPurchases = true;   // "B2: Executed purchase UnitUpgradeAgent upg_... Utility: ..." in Player.log
                string text = $"[M3] MATCH {m.Id} BEGIN {m.Map} seed {m.Seed} {string.Join(" ", m.Players)} sum {m.Sum} speed {m.Speed} extra {m.Extra}";
                Log.LogInfo(text);
                Debug.Log(text);   // the same marker in Player.log, so its lines can be split by match
                var bs = Setup(m);
                lm.StartSingleplayerScenario(m.Map, bs, GameDifficulty.Normal,
                    new Il2CppSystem.Nullable<KingArt.Lights.Public.SceneLighting>(), 0, false, true, m.Seed);
                _state = S.Starting;
            }
            catch (Exception e)
            {
                Log.LogError($"[M3] FAILED: {m.Id} could not be started: {e}");
                _run.End = "start";
                WriteResult(now);
                _state = S.Menu;
            }
        }

        /// <summary>A setup as the lobby builds it. A slot with an AIType other than None gets an AIOperatorConfig from
        /// ServiceGame.CreateOperatorsConfig (00F67CD0), slot 1 too; the local operator is then operator 0, i.e. slot 1's AI.</summary>
        private static BattleSetup Setup(Match m)
        {
            ScenarioConfig sc = null;
            var cfg = Svc.Get<KingArt.Serialization.IConfigService>();
            if (cfg == null || !cfg.TryGetScenarioConfig(m.Map, out sc, true) || sc == null) throw new InvalidOperationException("unknown scenario " + m.Map);
            var bs = new BattleSetup(ScenarioModes.Singleplayer | ScenarioModes.Skirmish, GameDifficulty.Normal);
            bs.InitFromBattleSlotsConfig(sc.BattleSlotsConfig);   // re-templates every slot: fresh whitelists for this match
            foreach (var p in m.Players)
            {
                BattleSetup.Slot s = null;
                if (!bs.TryGetBattleSlotByID((BattleSlotId)p.Slot, out s) || s == null) throw new InvalidOperationException("no slot " + p.Slot);
                s.ChosenFaction = p.Faction;
                s.AIType = p.Difficulty < 0 ? AIType.None : AIType.Skirmish;
                s.AIDifficulty = p.Difficulty < 0 ? AIDifficulty.Medium : (AIDifficulty)p.Difficulty;
                if (p.Team > 0) s.ChosenTeam = (TeamId)p.Team;
                string hero = p.Hero != "" ? p.Hero : p.Faction == Faction.ImperialGuard ? Guard.IgContent.LobbyHeroes[0] : SkirmishStart.FirstHero(sc, p.Faction);
                var heroes = new Il2CppSystem.Collections.Generic.List<string>();   // never null: RegisterFactionHeroes reads it
                if (!string.IsNullOrEmpty(hero) && hero != "none") heroes.Add(hero);
                s.ChosenHeroIdentifiers = heroes;
                s.SetSchemeIdentifier = SkirmishStart.DefaultScheme(p.Faction);
                if (heroes.Count > 0) global::Code.GameSetup.Multiplayer.MultiplayerGameSetupUtil.ApplyHeroSchemeToSlot(s, hero);
                global::Code.GameSetup.Multiplayer.MultiplayerGameSetupUtil.AssignModelVariantSchemeToSlot(s);
            }
            return bs;
        }

        private static void StartReplay(float now, KingArt.Application.ILoadingManager lm)
        {
            string file = Path.Combine(_dir, _run.M.Id + ".replay.json");
            try
            {
                lm.SaveLocalReplayAsServerReplay(file);   // before the battle is unloaded; the only writer of single-player replays
                var r = new Run { M = _run.M, AskedAt = now, Reference = _run.Sums };
                _run = r;
                Log.LogInfo($"[M3] {r.M.Id}: replay of {r.Reference.Count} ticks from {file}");
                string text = $"[M3] MATCH {Id(r)} BEGIN replay";   // its lines belong to it, not to nothing
                Log.LogInfo(text);
                Debug.Log(text);
                lm.LoadServerReplay(file, "local");       // Game.StartReplay: the Guard is armed by Skirmish.StartReplayPrefix
                _state = S.Starting;
            }
            catch (Exception e) { Log.LogError($"[M3] FAILED: {_run.M.Id}: replay: {e}"); _run.End = "replay"; }
        }

        private static void Finish(string why)
        {
            Log.LogInfo($"[M3] session over: {why}; {_played} played, {Todo.Count} left");
            Checksums(0);              // off is safe under a running battle, on is not
            SetSpeed(1f);              // also puts the last entry of the speed table back to 5
            RestoreGraphics();
            _state = S.Finished;
            if (TestDriver.QuitAfterShots) Application.Quit();
        }

        // ---- speed, graphics, checksums ----------------------------------------------------------------------

        /// <summary>The game's own table is 0.1 0.5 0.7 0.8 0.9 1 1.25 2 5 (default index 5). The simulation gets fixed ticks whatever the
        /// speed; more than one tick per frame needs ExtraTicks.</summary>
        private static void SetSpeed(float speed)
        {
            var tsm = Svc.Get<KingArt.TimeScale.ITimeScaleManager>();
            var table = tsm?.PossibleTimeScales;
            if (table == null || tsm.IsPaused) return;
            int last = table.Length - 1, best = 5;
            if (speed > 5f) { table[last] = speed; best = last; }
            else
            {
                table[last] = 5f;
                for (int i = 0; i < table.Length; i++) if (Math.Abs(table[i] - speed) < Math.Abs(table[best] - speed)) best = i;
            }
            if (tsm.CurrentTimeIndex != best || Math.Abs(Time.timeScale - table[best]) > 0.001f) tsm.SetTimeIndex(best);
            if (!LowGraphics) return;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = MaxFps > 0 ? Math.Max(MaxFps, (int)Math.Ceiling(17f * table[best])) : -1;
            AudioListener.volume = 0f;   // hours of battle noise; the game sets its own volume at the next start
        }

        /// <summary>For this session only: the game applies its own settings again at the next start.</summary>
        private static void LowerGraphics()
        {
            if (!LowGraphics || _lowSet) return;
            _lowSet = true;
            _width = Screen.width; _height = Screen.height; _full = Screen.fullScreenMode; _quality = QualitySettings.GetQualityLevel();
            Screen.SetResolution(960, 540, FullScreenMode.Windowed);
            QualitySettings.SetQualityLevel(0, false);
        }

        /// <summary>The game applies the player's display settings once more when it gets to it; after a slow start that was after LowerGraphics, and the
        /// match ran in full size with the graphics card at 97 %.</summary>
        private static void KeepSmall()
        {
            if (!_lowSet || (Screen.width == 960 && Screen.fullScreenMode == FullScreenMode.Windowed)) return;
            Log.LogInfo($"[M3] the game went to {Screen.width} x {Screen.height} ({Screen.fullScreenMode}); back to the small window");
            Screen.SetResolution(960, 540, FullScreenMode.Windowed);
            if (QualitySettings.GetQualityLevel() != 0) QualitySettings.SetQualityLevel(0, false);
        }

        /// <summary>Unity keeps the last window size for the next start, so the user's own size goes back before the game quits.</summary>
        private static void RestoreGraphics()
        {
            if (!_lowSet) return;
            _lowSet = false;
            QualitySettings.SetQualityLevel(_quality, false);
            Screen.SetResolution(_width, _height, _full);
        }

        private static int _width, _height, _quality;
        private static FullScreenMode _full;

        /// <summary>0 = off as shipped; 1 = the systems the game checks in multiplayer (spatial, entity, outcome, resource); 2 = every
        /// system. Only between battles.</summary>
        private static void Checksums(int level)
        {
            GameConfiguration.MainGameConfig.ForceComputeChecksumAlwaysActive = level > 0;
            var hunt = HuntConfiguration.Config;
            foreach (var p in typeof(HuntConfiguration).GetProperties())
            {
                if (p.PropertyType != typeof(bool) || !(p.Name.StartsWith("Checksum_") || p.Name.StartsWith("Chechsum_"))) continue;
                if (!HuntBefore.TryGetValue(p.Name, out bool shipped)) HuntBefore[p.Name] = shipped = (bool)p.GetValue(hunt);
                p.SetValue(hunt, level == 2 || shipped);
            }
        }

        // ---- the tick step (main thread, the simulation is idle) ---------------------------------------------

        private static void OnTick(BattleView view, int tick)
        {
            var battle = Battle.Instance;
            if (battle == null) return;
            var r = _run;
            if (r.Battle == IntPtr.Zero)
            {
                if (battle.Pointer == _lastBattle && tick >= _lastTick) { _lastTick = tick; return; }   // still the previous match
                r.Battle = _lastBattle = battle.Pointer;   // (a new battle at the old address starts its ticks again)
                r.ActualSeed = battle.RandomSeed;
                if (r.Reference == null && r.ActualSeed != r.M.Seed) Log.LogError($"[M3] FAILED: {r.M.Id}: seed {r.ActualSeed}, asked {r.M.Seed}");
            }
            if (battle.Pointer != r.Battle || tick < r.Tick) { r.End = "gone"; return; }
            r.Tick = _lastTick = tick;
            r.LastTickAt = Time.realtimeSinceStartup;
            if (r.M.Sum > 0)
            {
                uint sum = battle._checksumValidator.Checksum;   // this tick's 32-bit value, a plain read (03340030)
                while (r.Sums.Count < tick) r.Sums.Add(0);
                if (r.Sums.Count == tick) r.Sums.Add(sum);   // index = tick
                if (r.Reference != null)
                {
                    if (r.FirstDiff < 0 && tick < r.Reference.Count && r.Reference[tick] != sum) r.FirstDiff = tick;
                    if (r.InvalidTick < 0 && !battle._clientStateVerifier.IsValid) r.InvalidTick = tick;   // the game's own verdict
                    if (tick >= r.Reference.Count - 1) r.End = "replayed";
                }
            }
            if (tick == r.M.Dump)
                File.WriteAllText(Path.Combine(_dir, $"{r.M.Id}.t{tick}.state.txt"), Svc.Get<KingArt.GameLib.Game>().GameStateToString());
            if (r.M.Sample > 0 && tick > 0 && tick % r.M.Sample == 0) Sample(view, tick);   // tick 0 is before the grant and, on some maps, the first builder
            if (r.Reference == null && r.M.Shots.Contains(tick)) AimPicture(tick);
            if (r.M.Duels != "" && Duels.Step(r.M.Id, _dir, r.M.Duels, r.M.Players.ConvertAll(p => (p.Slot, p.Faction)), tick)) { r.End = "limit"; return; }
            var os = Battle.OutcomeSystem;
            if (os != null && os.CurrentState == OutcomeSystemState.GameFinished)
            {
                r.Winners = Teams(os._winningTeams);
                r.Losers = Teams(os._losingTeams);
                r.Kind = $"{os._finishedResult}/{os._finishedTypeOnWin}";
                if (r.M.Sample > 0 && tick % r.M.Sample != 0) Sample(view, tick);
                r.End = "won";
            }
            else if (r.Reference == null && tick >= (int)(r.M.Minutes * TicksPerMinute)) r.End = "limit";
        }

        private static IntPtr _lastBattle;
        private static int _lastTick = -1;

        private static string Teams(Il2CppSystem.Collections.Generic.List<TeamId> l)
        {
            var parts = new List<string>();
            for (int i = 0; l != null && i < l.Count; i++) parts.Add(((int)l[i]).ToString());
            return string.Join("+", parts);
        }

        private const string SampleHeader = "id,tick,slot,faction,difficulty,req,pow,cp,pop,inc_req,inc_pow,phase,situation,units_ai,army_ai,want_units,want_army,"
            + "builders,prod_buildings,nodes_req,nodes_pow,nodes_upgraded,produced,lost,killed,bld_made,bld_lost,bld_destroyed,earned_req,earned_pow,spent_req,spent_pow,"
            + "research,damage,hqs,next_buy,units,structures,men,men_back,squads_low\n";

        private static void Sample(BattleView view, int tick)
        {
            if (tick <= _run.M.Sample)
                try
                {
                    int rows = UnitTable.Write(Path.Combine(_dir, "static.csv"));
                    if (rows >= 0) Log.LogInfo($"[M3] {rows} units written to static.csv");
                }
                catch (Exception e) { Log.LogWarning("[M3] the unit table could not be written: " + e.Message); }
            var bps = Battle.BattleParticipantSystem;
            var rs = Battle.ResourceSystem;
            var st = view.SystemActorsReady ? view.StatisticSystemActor : null;
            foreach (var p in _run.M.Players)
            {
                var sid = (BattleSlotId)p.Slot;
                SkirmishAIPlanner ai = null;
                if (p.Difficulty >= 0 && !bps.IsBattleSlotRemoved(sid)) Battle.AiSystem?.TryGetSkirmishAIPlanner(sid, out ai);
                var bb = ai?.Blackboard;
                if (p.Difficulty >= 0 && tick <= _run.M.Sample && (bb == null || (int)bb.Difficulty != p.Difficulty))   // bb.Faction is not judged: the Guard's may be a proxy
                    Log.LogError($"[M3] FAILED: {_run.M.Id}: slot {p.Slot} should be {p}, the AI is {(bb == null ? "missing" : "difficulty " + (int)bb.Difficulty)}");
                if (ai != null && !_run.Setup.ContainsKey(p.Slot))
                {
                    bool guard = p.Faction == Faction.ImperialGuard;
                    string seenAs;
                    _run.Setup[p.Slot] = guard ? GuardSetup(ai, sid, out seenAs) : StockSetup(ai, p.Faction, out seenAs);
                    string line = $"[M3] {_run.M.Id}: slot {p.Slot} {(guard ? "Guard" : "stock")} AI setup {_run.Setup[p.Slot]}: {seenAs}";
                    if (_run.Setup[p.Slot] == "ok") Log.LogInfo(line); else Log.LogError("[M3] FAILED: " + line);
                }
                if (p.Difficulty < 0 && p.Faction == Faction.ImperialGuard && !_run.Setup.ContainsKey(p.Slot))
                {
                    // a human Guard beside a computer player: no planner, and the Armoured Command research is his to pay for
                    SkirmishAIPlanner none = null;
                    bool planner = Battle.AiSystem != null && Battle.AiSystem.TryGetSkirmishAIPlanner(sid, out none) && none != null;
                    bool granted = Guard.IgContent.TiersReady && Battle.ResearchSystem.IsResearched(sid, Guard.IgContent.ResArmoured);
                    _run.Setup[p.Slot] = planner || granted ? "wrong" : "ok";
                    string line = $"[M3] {_run.M.Id}: slot {p.Slot} human Guard setup {_run.Setup[p.Slot]}: computer player {planner}, T3 research {granted}";
                    if (_run.Setup[p.Slot] == "ok") Log.LogInfo(line); else Log.LogError("[M3] FAILED: " + line);
                }
                var units = CountUnits(sid, out int men, out int low);
                if (tick % (2 * TicksPerMinute) < _run.M.Sample) LogReinforcement(p, sid, tick);
                var structures = CountStructures(sid, out int hqs);
                var c = new List<string>
                {
                    _run.M.Id + (_run.Reference != null ? "r" : ""), tick.ToString(), p.Slot.ToString(), Short(p.Faction), p.Difficulty.ToString(),
                    N(rs.GetResource(sid, ResourceType.Requisition)), N(rs.GetResource(sid, ResourceType.Power)), N(rs.GetResource(sid, ResourceType.CommandPoints)),
                    N(rs.GetResource(sid, ResourceType.Population)), N(rs.GetLastNetIncomePerSecond(sid, ResourceType.Requisition)), N(rs.GetLastNetIncomePerSecond(sid, ResourceType.Power)),
                    bb != null ? bb.GamePhaseIndex.ToString() : "", bb?.ActiveGameSituation != null ? "1" : "0",
                    bb != null ? bb.UnitCount.ToString() : "", bb != null ? bb.ArmyRating.ToString() : "", bb != null ? bb.DesiredArmyCount.ToString() : "", bb != null ? bb.DesiredArmyRating.ToString() : "",
                    bb != null ? bb.GetOwnedBuilderUnitCount().ToString() : "", bb != null ? bb.GetOwnedProductionBuildingCount().ToString() : "",
                    bb != null ? bb.GetCapturedResourcePointCount(ResourceType.Requisition).ToString() : "", bb != null ? bb.GetCapturedResourcePointCount(ResourceType.Power).ToString() : "",
                    bb != null ? bb.GetUpgradedResourcePointsCount().ToString() : "",
                };
                foreach (var (type, entity) in new[] { (StatisticType.EntityProduced, EntityType.Unit), (StatisticType.EntityLost, EntityType.Unit), (StatisticType.EntityKilled, EntityType.Unit),
                                                       (StatisticType.EntityProduced, EntityType.Structure), (StatisticType.EntityLost, EntityType.Structure) })
                    c.Add(st != null ? N(st.GetStatistic(type, sid, entity)) : "");
                c.Add(st != null ? N(st.GetStatistic(StatisticType.StructuresDestroyed, sid)) : "");   // EntityKilled counts no structures (final test)
                foreach (var (type, res) in new[] { (StatisticType.ResourceEarn, ResourceType.Requisition), (StatisticType.ResourceEarn, ResourceType.Power),
                                                    (StatisticType.ResourceSpent, ResourceType.Requisition), (StatisticType.ResourceSpent, ResourceType.Power) })
                    c.Add(st != null ? N(st.GetStatistic(type, sid, res)) : "");
                c.Add(st != null ? N(st.GetStatistic(StatisticType.ResearchCompleted, sid)) : "");
                c.Add(st != null ? N(st.GetStatistic(StatisticType.DamageDealt, sid)) : "");
                c.Add(hqs.ToString());
                c.Add((ai?.ScheduledPurchase?.BestOptionDescription ?? "").Replace(',', ';').Replace('\n', ' '));
                c.Add(Join(units));
                c.Add(Join(structures));
                c.Add(men.ToString());
                c.Add((_run.Back.TryGetValue(p.Slot, out int back) ? back : 0).ToString());
                c.Add(low.ToString());
                _run.Samples.Append(string.Join(",", c)).Append('\n');

                if (bb != null) _run.MaxPhase[p.Slot] = Math.Max(_run.MaxPhase.TryGetValue(p.Slot, out int was) ? was : 0, bb.GamePhaseIndex);
                if (!_run.Seen.TryGetValue(p.Slot, out var seen)) _run.Seen[p.Slot] = seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var id in units.Keys) seen.Add(id);
                foreach (var id in structures.Keys) { string plain = id.TrimEnd('*'); seen.Add(plain); First(p.Slot, plain, tick); }
                foreach (var id in units.Keys) First(p.Slot, id, tick);
                if (st != null && st.GetStatistic(StatisticType.StructuresDestroyed, sid) > 0) First(p.Slot, "structure_kill", tick);
                foreach (var id in StratagemsUsed(sid)) { seen.Add("strat:" + id); First(p.Slot, "strat:" + id, tick); }
            }
            if (_run.Samples.Length > 65536) FlushSamples();
        }

        /// <summary>What the hook and the plot rows must have done by the first sample: the Ork proxy, our phases and unit settings, the
        /// granted research, and a Guard option for every listed structure on every plot ("25x4" = 25 plots, 4 structures each).</summary>
        private static string GuardSetup(SkirmishAIPlanner ai, BattleSlotId slot, out string seenAs)
        {
            seenAs = "?";
            try
            {
                var bb = ai.Blackboard;
                var ps = ai._purchaseScheduler;
                string prod = Plots(ps._productionBuildingAgent._plotOptions, Guard.IgContent.AiRowsOn(Guard.IgContent.PlotBuildings), out bool prodOk),
                       fort = Plots(ps._fortificationAgent._plotOptions, Guard.IgContent.AiRowsOn(Guard.IgContent.PlotForts), out bool fortOk);
                bool granted = !Guard.IgContent.TiersReady || Battle.ResearchSystem.IsResearched(slot, Guard.IgContent.ResArmoured);
                seenAs = $"faction {bb.Faction}, real {Battle.BattleParticipantSystem.GetFaction(slot)}, phases {bb._gamePhaseSetupIdentifier} ({bb._gamePhases?.Count}), " +
                         $"units {bb._unitSettingsIdentifier}, building plots {prod}, turret plots {fort}, T3 research {granted}, {Guard.IgContent.PlotPrint()}";
                bool ok = bb.Faction == Faction.Ork && Battle.BattleParticipantSystem.GetFaction(slot) == Faction.ImperialGuard && bb._gamePhaseSetupIdentifier == Guard.IgContent.AiPhaseSetup
                          && bb._gamePhases?.Count == Guard.IgContent.AiPhaseCount && bb._unitSettingsIdentifier == Guard.IgContent.AiUnitSettings && prodOk && fortOk && granted;
                return ok ? "ok" : "wrong";
            }
            catch (Exception e) { seenAs = e.Message; return "unread"; }
        }

        /// <summary>A stock AI keeps its own faction, the vanilla phases and unit settings, and sees no Guard building; also while a Guard AI plays.</summary>
        private static string StockSetup(SkirmishAIPlanner ai, Faction faction, out string seenAs)
        {
            seenAs = "?";
            try
            {
                var bb = ai.Blackboard;
                var ps = ai._purchaseScheduler;
                int guard = GuardOptions(ps._productionBuildingAgent._plotOptions, out string prod) + GuardOptions(ps._fortificationAgent._plotOptions, out string fort);
                seenAs = $"faction {bb.Faction}, phases {bb._gamePhaseSetupIdentifier}, units {bb._unitSettingsIdentifier}, building plots {prod}, turret plots {fort}, Guard options {guard}";
                return bb.Faction == faction && bb._gamePhaseSetupIdentifier == "GamePhaseSetupDefault" && bb._unitSettingsIdentifier == "SkirmishAI_UnitSettings_default" && guard == 0 ? "ok" : "wrong";
            }
            catch (Exception e) { seenAs = e.Message; return "unread"; }
        }

        private static int GuardOptions(Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.AI.Skirmish.Purchase.PurchaseScheduler.PlotOption> plots, out string shape)
        {
            int guard = 0, options = 0;
            for (int i = 0; plots != null && i < plots.Count; i++)
                for (int k = 0; k < (plots[i]?.StructureOptions?.Count ?? 0); k++)
                {
                    options++;
                    if (plots[i].StructureOptions[k]?.StructureIdentifier?.StartsWith("bdg_imp_") == true) guard++;
                }
            shape = $"{plots?.Count ?? -1} with {options} options";
            return guard;
        }

        /// <summary>ok: at least one plot, every option a Guard structure, on each plot as many as there are rows (more: the rows were doubled; fewer: a
        /// structure without a construction option).</summary>
        private static string Plots(Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.AI.Skirmish.Purchase.PurchaseScheduler.PlotOption> plots, int want, out bool ok)
        {
            int each = -1;
            ok = plots != null && plots.Count > 0;
            for (int i = 0; plots != null && i < plots.Count; i++)
            {
                var options = plots[i]?.StructureOptions;
                int n = options?.Count ?? 0;
                if (each < 0) each = n;
                ok &= n > 0 && n == want;
                for (int k = 0; k < n; k++) ok &= options[k]?.StructureIdentifier?.StartsWith("bdg_imp_") == true;
            }
            return $"{plots?.Count ?? -1}x{each}" + (each == want ? "" : $" (expected x{want})");
        }

        /// <summary>The slot's stratagems that are not ready, i.e. were cast (every one has a cooldown).</summary>
        private static List<string> StratagemsUsed(BattleSlotId slot)
        {
            var r = new List<string>();
            var ids = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Stratagem.StratagemId>();
            var ss = Battle.StratagemSystem;
            ss.FillBattleSlotStratagemsInto(slot, ids);
            for (int i = 0; i < ids.Count; i++)
            {
                var s = ss.GetStratagem(ids[i]);
                if (s != null && s.CurrentCooldown > 0f) r.Add(ss.GetStratagemIdentifier(ids[i]));
            }
            return r;
        }

        private static void First(int slot, string what, int tick)
        {
            string key = slot + "|" + what;
            if (!_run.First.ContainsKey(key)) _run.First[key] = tick;
        }

        /// <summary>One line per slot every two minutes: the squads that have lost men, and what the game says about refilling them.</summary>
        private static void LogReinforcement(Player p, BattleSlotId slot, int tick)
        {
            try
            {
                KingArt.Utils.Collections.Readonly.ReadonlyList<UnitId> ids = null;
                if (!Battle.UnitSystem.TryGetUnitsForBattleSlot(slot, out ids) || ids == null) return;
                int full = 0;
                var parts = new List<string>();
                for (int i = 0; i < ids.Count; i++)
                {
                    var u = Battle.UnitSystem.GetUnit(ids[i]);
                    if (u?.Identifier == null || !_run.Men.TryGetValue((int)ids[i], out var men)) continue;
                    if (men.Last >= men.Most) { full++; continue; }
                    string text = "no such ability";
                    var found = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Systems.AbilityId>();
                    if (Battle.AbilitySystem.HasAbility(KingArt.BattleLib.Abilities.AbilityType.Aid, u.EntityId, found))
                        for (int k = 0; k < found.Count; k++)
                        {
                            KingArt.BattleLib.Abilities.AbstractAbilityState s = null;
                            if (!Battle.AbilitySystem.TryGetAbility(KingArt.BattleLib.Abilities.AbilityType.Aid, found[k], out s) || s == null || !s.Identifier.Contains("reinforcement")) continue;
                            var a = s.TryCast<KingArt.BattleLib.Abilities.AidAbilityState>();
                            text = $"{s.Identifier} {s.State}, enabled {s.Enabled}, valid {s.ExecutionConditionsValid}, auto {Battle.AbilitySystem.IsAbilityAutoExecuting(KingArt.BattleLib.Abilities.AbilityType.Aid, found[k])}, "
                                 + $"allowed {Battle.AbilitySystem.IsAbilityAbleToAutoExecuteForBattleSlot(slot, s.Identifier)}, cost {Price(a?.AidCost)} of {Price(a?.BuildCost)}, stacks {a?.ReinforceStacks?.Count}";
                        }
                    parts.Add($"{u.Identifier.Replace("unit_", "")} {men.Last}/{men.Most}: {text}");
                }
                Log.LogInfo($"[M3] {_run.M.Id} t={tick / (float)TicksPerMinute:F1}: slot {p.Slot} {Short(p.Faction)}: {full} units are full; short of men: [{string.Join("; ", parts)}]");
            }
            catch (Exception e) { Log.LogWarning("[M3] reinforcement not readable: " + e.Message); }
        }

        private static string Price(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<ResourceCost> c)
        {
            if (c == null) return "-";
            var parts = new List<string>();
            for (int i = 0; i < c.Length; i++) parts.Add($"{c[i].Amount:F0}{(c[i].TypeOfResource == ResourceType.Requisition ? "R" : "P")}");
            return parts.Count == 0 ? "nothing" : string.Join("+", parts);
        }

        /// <param name="men">Members of all units. Run.Back adds up by how much a unit has grown between two samples: men that were reinforced
        /// (and a hero who joined).</param>
        /// <param name="low">Squads with at most half of the members they have had.</param>
        private static SortedDictionary<string, int> CountUnits(BattleSlotId slot, out int men, out int low)
        {
            men = low = 0;
            var r = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var us = Battle.UnitSystem;
            KingArt.Utils.Collections.Readonly.ReadonlyList<UnitId> ids = null;
            if (!us.TryGetUnitsForBattleSlot(slot, out ids) || ids == null) return r;
            for (int i = 0; i < ids.Count; i++)
            {
                var u = us.GetUnit(ids[i]);
                string id = u?.Identifier;
                if (id == null) continue;
                r[id] = r.TryGetValue(id, out int n) ? n + 1 : 1;
                int now = u.MemberCount, key = (int)ids[i];
                men += now;
                bool known = _run.Men.TryGetValue(key, out var was);
                if (known && now > was.Last) _run.Back[(int)slot] = (_run.Back.TryGetValue((int)slot, out int b) ? b : 0) + now - was.Last;
                int most = known ? Math.Max(was.Most, now) : now;
                _run.Men[key] = (now, most);
                if (most > 1 && 2 * now <= most) low++;
            }
            return r;
        }

        /// <summary>Finished structures by id; one that is still being built is counted under "id*".</summary>
        private static SortedDictionary<string, int> CountStructures(BattleSlotId slot, out int hqs)
        {
            var r = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var ss = Battle.StructureSystem;
            var ids = new IlInts();
            ss.GetHqEntitiesOfBattleSlot(slot, ids);
            hqs = ids.Count;
            ids.Clear();
            ss.GetBattleSlotStructuresEntityIds(slot, ids);
            for (int i = 0; i < ids.Count; i++)
            {
                StructureId st = StructureId.Invalid;
                if (!ss.IsStructure(ids[i], out st)) continue;
                string id = ss.GetIdentifier(st) + ((int)ss.GetCurrentPhase(st) < 3 ? "*" : "");   // 3 = FinishedStructure
                r[id] = r.TryGetValue(id, out int n) ? n + 1 : 1;
            }
            return r;
        }

        private static string Join(SortedDictionary<string, int> d) => string.Join(";", d.Select(k => k.Key + ":" + k.Value));
        private static string N(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        // ---- pictures ----------------------------------------------------------------------------------------

        private static float _pictureAt = -1;
        private static string _picture;

        /// <summary>Turns the camera to the headquarters of slot 1 when the Guard plays it (the local slot; anything else is under the fog of war) and
        /// takes a picture a moment later. Camera only.</summary>
        private static void AimPicture(int tick)
        {
            try
            {
                if (_run.M.Players.Find(x => x.Slot == 1)?.Faction != Faction.ImperialGuard) return;
                var ids = new IlInts();
                Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)1, ids);
                Vector2D at = default;
                var cam = Svc.Get<KingArt.RTSCamera.Public.ICameraManager>();
                if (cam == null || ids.Count == 0 || !Battle.SpatialSystem.TryGetPosition(ids[0], out at)) return;
                cam.FocusOnPosition(new Vector3(at.X, 0f, -at.Y), true);
                cam.LerpToZoom(0.9f, 0f, null, true);
                _picture = $"{Id(_run)}.min{tick / TicksPerMinute}.png";
                _pictureAt = Time.realtimeSinceStartup + 1.5f;
            }
            catch (Exception e) { Log.LogWarning($"[M3] {_run.M.Id}: no picture at tick {tick}: {e.Message}"); }
        }

        private static void TakePicture(string name)
        {
            try { ScreenCapture.CaptureScreenshot(Path.Combine(_dir, name)); Log.LogInfo("[M3] picture " + name); }   // written at the end of the frame
            catch (Exception e) { Log.LogWarning($"[M3] no picture {name}: {e.Message}"); }
        }

        // ---- output ------------------------------------------------------------------------------------------

        private const string ResultHeader = "id,build,mode,map,seed,players,end,winners,losers,kind,ticks,minutes,load_s,run_s,ticks_per_s,fps,mem_mb,sum,first_diff,invalid_tick,crash,per_slot\n";

        private static void WriteResult(float now)
        {
            var r = _run;
            try
            {
                FlushSamples();
                float run = r.LoadedAt < 0 ? 0 : Math.Max(0.001f, r.EndedAt - r.LoadedAt);
                var per = new List<string>();
                var st = Svc.Get<KingArt.GameLib.Game>()?.BattleView?.StatisticSystemActor;
                foreach (var p in r.M.Players)
                {
                    per.Add($"{p}|phase {(r.MaxPhase.TryGetValue(p.Slot, out int ph) ? ph : -1)}" + (r.Setup.TryGetValue(p.Slot, out var su) ? "|setup " + su : ""));
                    if (st == null || !r.Seen.TryGetValue(p.Slot, out var seen)) continue;
                    var sb = new StringBuilder();
                    foreach (var id in seen.OrderBy(x => x, StringComparer.Ordinal))
                    {
                        int first = r.First.TryGetValue(p.Slot + "|" + id, out int f) ? f : -1;
                        sb.Append($"{Id(r)},{p.Slot},{Short(p.Faction)},{id},{N(st.GetStatistic(StatisticType.EntityProduced, (BattleSlotId)p.Slot, id))},{N(st.GetStatistic(StatisticType.EntityLost, (BattleSlotId)p.Slot, id))},{first}\n");   // kills and damage are not kept by id
                    }
                    Append("units.csv", "id,slot,faction,identifier,produced,lost,first_tick\n", sb.ToString());
                }
                long mem = System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64 >> 20;
                uint sum = r.Sums.Count > 0 ? r.Sums[r.Sums.Count - 1] : 0;
                Append("results.csv", ResultHeader, string.Join(",", Id(r), _buildId, Plugin.ModeSetting.Value, r.M.Map, r.ActualSeed, string.Join(" ", r.M.Players), r.End, r.Winners, r.Losers,
                    r.Kind, r.Tick, N(r.Tick / (float)TicksPerMinute), N(r.LoadedAt < 0 ? -1 : r.LoadedAt - r.AskedAt), N(run), N(r.Tick / Math.Max(run, 0.001f)), N(r.Frames / Math.Max(run, 0.001f)),
                    mem, sum.ToString("x8"), r.FirstDiff, r.InvalidTick, r.Crash.Replace(',', ';'), string.Join("; ", per)) + "\n");
                if (r.Sums.Count > 0)
                    using (var w = new BinaryWriter(File.Create(Path.Combine(_dir, "sums", Id(r) + ".u32"))))
                        foreach (uint v in r.Sums) w.Write(v);
                string text = $"[M3] MATCH {Id(r)} END {r.End} winners [{r.Winners}] tick {r.Tick} ({r.Tick / (float)TicksPerMinute:F1} min) in {run:F0} s, {r.Tick / Math.Max(run, 0.001f):F0} ticks/s, {r.Frames / Math.Max(run, 0.001f):F0} fps, {mem} MB"
                              + (r.Reference != null ? $", first difference {r.FirstDiff}, game verdict {r.InvalidTick}" : "") + (r.Crash != "" ? ", " + r.Crash : "");
                if (r.End == "won" || r.End == "limit" || (r.End == "replayed" && r.FirstDiff < 0)) Log.LogInfo(text); else Log.LogError("[M3] FAILED: " + text);
                Debug.Log(text);
            }
            catch (Exception e) { Log.LogError($"[M3] FAILED: {r.M.Id}: result not written: {e}"); }
        }

        private static string Id(Run r) => r.M.Id + (r.Reference != null ? "r" : "");

        private static void FlushSamples()
        {
            if (_run.Samples.Length == 0) return;
            Append("samples.csv", SampleHeader, _run.Samples.ToString());
            _run.Samples.Clear();
        }

        private static void Append(string name, string header, string text)
        {
            if (text == "") return;
            string file = Path.Combine(_dir, name);
            if (!File.Exists(file)) File.WriteAllText(file, header);
            File.AppendAllText(file, text);
        }
    }
}
