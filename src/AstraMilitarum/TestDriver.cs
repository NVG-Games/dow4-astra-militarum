using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;

namespace AstraMilitarum
{
    /// <summary>
    /// Developer test driver (off by default): starts a scenario straight from the title screen, moves and zooms
    /// the camera, takes screenshots on a schedule and can quit afterwards, so a visual test needs no clicking.
    /// Configured in the [Test] section of the plugin config.
    ///
    /// It ticks from a Harmony postfix on UnitySynchronizationContext.ExecuteTasks, which Unity runs once per frame.
    /// An injected MonoBehaviour is not used: on build 6984 Il2CppInterop's class injection falls back to a
    /// substitute Class::Init hook and the game then hangs during startup. Actions that stand in for a click run from
    /// a postfix on EventSystem.Update instead, where the game's own button handlers run.
    /// </summary>
    internal static class TestDriver
    {
        internal static string Scenario = "";
        internal static int Difficulty = -2;
        internal static float StartDelay = 3f, StartupGrace = 60f, WaitShotEvery;
        internal static float FocusX = float.NaN, FocusY = float.NaN;
        internal static float[] ShotDelays = Array.Empty<float>();
        internal static float[] ShotZooms = Array.Empty<float>();
        /// <summary>Optional camera target per screenshot: X0,Y0,X1,Y1,... (nan,nan = keep), set 1.5 s before each one.</summary>
        internal static float[] ShotFocus = Array.Empty<float>();
        internal static bool QuitAfterShots;
        /// <summary>[Test] MaxFps: frames a second at most, to spare the PC; 0 = the player's own setting. The simulation needs 16.</summary>
        internal static int MaxFps;
        /// <summary>[Test] Windowed: 1600 x 900 instead of the player's own size, so that a long run leaves the screen to him.</summary>
        internal static bool Windowed;
        private static float _nextFpsCheck, _nextSizeCheck;
        private static (int Width, int Height, FullScreenMode Mode)? _ownSize;

        /// <summary>"m1": open the skirmish setup screen of <see cref="Scenario"/>, pick the Imperial Guard, press Start,
        /// log the battle state every <see cref="ProbeEvery"/> s, queue Cadians and the Guard commander at the HQ after
        /// 15 s (with added resources) and destroy the enemy's structures at <see cref="KillAt"/> s.</summary>
        internal static string Plan = "";
        internal static float ProbeEvery = 15f, KillAt = -1f;
        /// <summary>[Test] Hero: the Guard hero slot 1 picks in the lobby; "" = the lobby default (Commander), except plan m24,
        /// which picks the Lord Commissar when he loaded (<see cref="WantedHero"/>).</summary>
        internal static string Hero = "";
        private static bool _heroPicked;

        private enum Phase { WaitMenu, WaitSetup, Picked, WaitBattle, InBattle, Done }
        private static Phase _phase = Phase.WaitMenu;
        private static float _menuSince = -1, _loadedAt = -1, _nextPoll, _nextWaitShot = 15f, _pickedAt, _nextProbe, _lastShotAt = -1;
        private static int _shot, _zoomed = -1, _waitShots;
        private static bool _focused, _ticked, _leftTitle, _killed, _threadLogged, _funded, _produced;
        private const float ProduceAt = 15f;

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        private static string _lastStatus;
        private static IntPtr _battle;  // the test's own battle; the plan stops when another one (or none) is running
        private static Phase _phaseSeen;
        private static float _phaseSince;
        /// <summary>A phase before the battle takes longer than this only when something hangs (seconds; a map loads in up to 140 s).</summary>
        private const float PhaseLimit = 600f;
        private static bool _afterMatch;  // the menu the driver waits for is the one behind a match (NextMatch)
        private static Action _uiAction;
        private static string _uiActionName;
        private static float _uiQueuedAt;

        /// <summary>Plans that run the m1 lobby flow and battle checks ("m21" adds the M2.1 construction test, "m22" the
        /// M2.2 tier test, "m23" the M2.3 stratagem and wargear test, "m24" the M2.4 roster test, "m25" the M2.5 defences test,
        /// "m26" the M2.6 regiment test, "m27" the M2.7 colours, texts and match type test, on any map the Guard can play, "m28" the looks from
        /// the older games and the vehicles that came with them).</summary>
        private static bool M1 => Plan == "m1" || Plan == "m21" || Plan == "m22" || Plan == "m23" || Plan == "m24" || Plan == "m25" || Plan == "m26" || Plan == "m27" || Plan == "m28";

        /// <summary>Plan m27v: reads only, in both modes, no Guard slot. A skirmish map starts from the lobby as it opens (slot 1 is the
        /// player's, with the Space Marines): a direct start would leave every slot to a computer player. A campaign mission starts
        /// directly. Plan m27 becomes this one for the match after its Guard match (NextMatch).</summary>
        private static bool Observer27 => Plan == "m27v";
        private static bool CampaignMission => System.Text.RegularExpressions.Regex.IsMatch(Scenario ?? "", "_c[0-9]{2}m[0-9]{2}_");

        /// <summary>The plan is through with its checks and its summary; true for plans without any (m1, m21, none).</summary>
        private static bool PlanDone()
        {
            switch (Plan)
            {
                case "m22": return Testing.M22Test.Done;
                case "m23": return Testing.M23Test.Done;
                case "m24": return Testing.M24Test.Done;
                case "m25": return Testing.M25Test.Done;
                case "m26": return Testing.M26Test.Done;
                case "m27": case "m27v": case "m28": return Testing.M27Test.Done;
                default: return true;
            }
        }

        /// <summary>The hero to pick, decided at pick time (the content is injected by then, at plugin load it is not): the
        /// [Test] Hero setting (the Commissar only when he loaded), else for plan m24 the Commissar when he loaded, else ""
        /// (the lobby default). Internal: the m24 plan checks it in battle.</summary>
        internal static string WantedHero() =>
            Hero != "" && (Hero != Guard.IgContent.Commissar || Guard.IgContent.CommissarReady) ? Hero
            : Plan == "m24" && Guard.IgContent.CommissarReady ? Guard.IgContent.Commissar : "";

        /// <summary>Screenshots a plan asks for (from m23 on): the camera goes to sim (X, Y) (nan = it stays) with the zoom (nan = keep), the
        /// shot follows 1.5 s later, one at a time.</summary>
        private static readonly Queue<(float X, float Y, float Zoom, string What, float Settle)> PlanShots = new Queue<(float, float, float, string, float)>();
        private static float _planShotAt = -1, _aimedAt = -1;  // _aimedAt: when the configured schedule last moved the camera
        private static int _planShot;
        /// <summary>No plan screenshot waits: the next one is taken at once.</summary>
        internal static bool CameraFree => PlanShots.Count == 0;

        /// <param name="settle">Seconds between aiming the camera and the picture.</param>
        internal static void ShotAt(float x, float y, float zoom, string what, float settle = 1.5f) => PlanShots.Enqueue((x, y, zoom, what, settle));

        /// <summary>Comma list of numbers; bad entries are logged. "nan" is kept only where it means "leave as is"
        /// (<paramref name="allowNan"/>: zooms and camera targets). Those lists are read by position, so a bad or empty entry
        /// counts as nan there and the later ones stay with their screenshots. A delay must be a number; a bad one is skipped.</summary>
        internal static float[] ParseList(string s, string setting, bool allowNan = true)
        {
            var r = new List<float>();
            s = (s ?? "").TrimEnd(' ', ',');
            if (s == "") return r.ToArray();
            foreach (string raw in s.Split(','))
            {
                string part = raw.Trim();
                if (part.Equals("nan", StringComparison.OrdinalIgnoreCase))
                {
                    if (allowNan) r.Add(float.NaN);
                    else Plugin.Logger.LogWarning($"[Test] {setting}: 'nan' is not allowed here, ignored");
                }
                else if (float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && float.IsFinite(v)) r.Add(v);
                else
                {
                    Plugin.Logger.LogWarning($"[Test] {setting}: '{part}' is not a number, {(allowNan ? "read as nan" : "ignored")}");
                    if (allowNan) r.Add(float.NaN);
                }
            }
            return r.ToArray();
        }

        internal static void Install(Harmony harmony)
        {
            if (string.IsNullOrEmpty(Scenario)) _phase = Phase.WaitBattle;  // screenshots in a battle started by hand
            harmony.Patch(AccessTools.Method(typeof(UnitySynchronizationContext), nameof(UnitySynchronizationContext.ExecuteTasks)),
                postfix: new HarmonyMethod(typeof(TestDriver), nameof(Tick)));
            // UnityEngine.EventSystems.EventSystem::Update: 1 alias in builds 6984 (058CC2B0) and 7037 (058CCB10)
            harmony.Patch(AccessTools.Method(typeof(UnityEngine.EventSystems.EventSystem), nameof(UnityEngine.EventSystems.EventSystem.Update)),
                postfix: new HarmonyMethod(typeof(TestDriver), nameof(UiTick)));
            Testing.M27Test.Log = Plugin.Logger;
            if (Observer27) Testing.SetupScreen.InstallCapture(harmony);   // for the Start button; no other hook
            if (Testing.M3Runner.On) Testing.M3Runner.Install(harmony);
            if (M1)
            {
                Testing.StartTrace.Log = Plugin.Logger;
                Testing.StartTrace.Install(harmony);
                Testing.M21Test.Log = Plugin.Logger;
                Testing.M22Test.Log = Plugin.Logger;
                Testing.M23Test.Log = Plugin.Logger;
                Testing.M24Test.Log = Plugin.Logger;
                Testing.M25Test.Log = Plugin.Logger;
                Testing.M26Test.Log = Plugin.Logger;
                Testing.DropdownProbe.Log = Plugin.Logger;
                Testing.OutcomeProbe.Log = Plugin.Logger;
                Testing.DropdownProbe.Install(harmony);
                Testing.OutcomeProbe.Install(harmony);
                Testing.SetupScreen.InstallCapture(harmony);
            }
        }

        private static T Service<T>() where T : Il2CppObjectBase
        {
            var sm = KingArt.GameCore.ServiceLocator.Instance?.TryCast<KingArt.GameCore.ServiceManager>();
            if (sm == null) return null;
            var type = Il2CppType.Of<T>();
            if (!sm.HasService(type)) return null;  // GetInstance throws for a service that is not registered
            return sm.GetInstance(type)?.TryCast<T>();
        }

        private static void Tick()
        {
            try
            {
                if (!_ticked) { _ticked = true; Plugin.Logger.LogInfo("Test driver: ticking"); }
                if (!_threadLogged)
                {
                    _threadLogged = true;
                    // for an external stack sampler when the game hangs (research tool, separate process)
                    Plugin.Logger.LogInfo($"Test driver: main thread id {GetCurrentThreadId()}");
                }
                float now = Time.realtimeSinceStartup;
                if (_uiAction != null && now - _uiQueuedAt > 5f)
                {
                    Plugin.Logger.LogWarning($"Test driver: EventSystem.Update did not run for 5 s; running '{_uiActionName}' from ExecuteTasks");
                    RunUiAction();
                }
                if (Plan == "m3")
                {
                    if (Testing.M3Runner.On && now >= StartupGrace) Testing.M3Runner.Frame(now);   // its own poll; every frame because of ExtraTicks
                    return;
                }
                if (_phase == Phase.Done || now < _nextPoll) return;
                _nextPoll = now + 0.2f;
                if (_phase != _phaseSeen || now < StartupGrace) { _phaseSeen = _phase; _phaseSince = now; }
                if ((M1 || Observer27) && _phase < Phase.InBattle && now - _phaseSince > PhaseLimit)
                {
                    GiveUp($"nothing moves for {PhaseLimit:F0} s in phase {_phase}");
                    return;
                }
                if (WaitShotEvery > 0 && _phase != Phase.InBattle && now >= _nextWaitShot && _waitShots < 20)
                {
                    _nextWaitShot = now + WaitShotEvery;
                    Shot(100 + _waitShots++);
                }
                Step(now);
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Test driver ({_phase}) stopped: {e}");
                GiveUp(e.Message);
            }
        }

        /// <summary>The driver cannot go on: a FAILED line (the run script looks for its "plan stopped"), the plan's own FAILED line and
        /// summary, and the game closed as after a finished run. Else the game would sit there until the run script's time is up, and the log
        /// would end without a result. The game stays open while a battle runs that is not the test's.</summary>
        private static void GiveUp(string why)
        {
            _phase = Phase.Done;
            Plugin.Logger.LogError($"Test driver: FAILED: {why}; plan stopped");
            AbortPlan("the test driver runs until the plan ends: " + why);
            var battle = KingArt.BattleLib.Battle.Instance;
            if (!(M1 || Observer27) || !QuitAfterShots || (battle != null && battle.Pointer != _battle)) return;
            Plugin.Logger.LogInfo("Test driver: quitting after the stop");
            Quit();
        }

        /// <summary>Queues an action that stands in for a click; it runs in the next EventSystem.Update. A throwing action
        /// ends the whole plan, so plan actions catch their own exceptions.</summary>
        internal static void RunInUi(string name, Action action)
        {
            _uiAction = action;
            _uiActionName = name;
            _uiQueuedAt = Time.realtimeSinceStartup;
        }

        private static void UiTick()
        {
            if (_uiAction != null) RunUiAction();
        }

        private static void RunUiAction()
        {
            var action = _uiAction;
            string name = _uiActionName;
            _uiAction = null;
            Plugin.Logger.LogInfo($"Test driver: {name} (t={Time.realtimeSinceStartup:F0}s)");
            try { action(); Plugin.Logger.LogInfo($"Test driver: {name} returned"); }
            catch (Exception e)
            {
                Plugin.Logger.LogError($"Test driver: {name} failed: {e}");
                GiveUp($"{name}: {e.Message}");
            }
        }

        /// <summary>Logs the driver's view of the game whenever it changes, so a stalled test explains itself.</summary>
        private static void Status(string s)
        {
            if (s == _lastStatus) return;
            _lastStatus = s;
            Plugin.Logger.LogInfo($"Test driver: {s} (t={Time.realtimeSinceStartup:F0}s)");
        }

        /// <summary>Ends the plan's checks early with a FAILED line and the summary, so a run that was cut off cannot pass for a
        /// clean one. Reads nothing of the battle.</summary>
        private static void AbortPlan(string why)
        {
            if (Plan == "m22") Testing.M22Test.Abort(why);
            if (Plan == "m23") Testing.M23Test.Abort(why);
            if (Plan == "m24") Testing.M24Test.Abort(why);
            if (Plan == "m25") Testing.M25Test.Abort(why);
            if (Plan == "m26") Testing.M26Test.Abort(why);
            if (Plan == "m27" || Plan == "m28" || Observer27) Testing.M27Test.Abort(why);
        }

        /// <summary>Unity keeps the last window for the next start: the player's own goes back first.</summary>
        private static void Quit()
        {
            if (_ownSize is { } own) Screen.SetResolution(own.Width, own.Height, own.Mode);
            Application.Quit();
        }

        private static void Step(float now)
        {
            // resolving a service builds it on demand; doing that before the game has built its own can hang startup
            if (now < StartupGrace) { Status($"startup grace until t={StartupGrace:F0}s"); return; }
            if (MaxFps > 0 && now >= _nextFpsCheck)   // the game sets its own again when it applies the player's settings
            {
                _nextFpsCheck = now + 2f;
                if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;
                if (Application.targetFrameRate != MaxFps) Application.targetFrameRate = MaxFps;
            }
            if (Windowed && (Screen.width != 1600 || Screen.fullScreenMode != FullScreenMode.Windowed) && now >= _nextSizeCheck)
            {
                _nextSizeCheck = now + 2f;
                _ownSize ??= (Screen.width, Screen.height, Screen.fullScreenMode);
                Screen.SetResolution(1600, 900, FullScreenMode.Windowed);
            }
            var lm = Service<KingArt.Application.ILoadingManager>();
            if (lm == null) { Status("no ILoadingManager yet"); return; }
            switch (_phase)
            {
                case Phase.WaitMenu:
                {
                    var ui = Service<KingArt.Ui.Public.Services.IUiStateMachine>();
                    string state = ui?.CurrentStateId;
                    Status($"UI state '{state ?? "(no IUiStateMachine)"}', in transition {ui?.InTransition}");
                    if (state != "IIS" && state != "MainMenu") { _menuSince = -1; return; }
                    // behind a match: the loading manager forgets the old scenario last of all (BackToMainMenu 00F5F710 -> ResetConfigs 00F5ED40),
                    // and a start before that would lose its own
                    if (_afterMatch && (KingArt.BattleLib.Battle.Instance != null || !string.IsNullOrEmpty(lm.CurrentScenarioIdentifier))) { _menuSince = -1; return; }
                    if (_menuSince < 0) _menuSince = now;
                    if (now - _menuSince < StartDelay || ui.InTransition) return;
                    if (M1 || (Observer27 && !CampaignMission))
                    {
                        if (state == "IIS")
                        {
                            if (!_leftTitle) { _leftTitle = true; Plugin.Logger.LogInfo("Test driver: leaving the title screen"); lm.StartGameMainMenu(); }
                            return;
                        }
                        Plugin.Logger.LogInfo("Test driver: opening the skirmish setup of " + Scenario);
                        _phase = Phase.WaitSetup;
                        if (!Testing.SetupScreen.Open(Scenario, Plugin.Logger)) GiveUp("the skirmish setup of " + Scenario + " does not open");
                        return;
                    }
                    Plugin.Logger.LogInfo("Test driver: starting scenario " + Scenario);
                    _phase = Phase.WaitBattle;  // set first: a failing start must not be retried every frame
                    lm.StartSingleplayerScenario(Scenario, null, (KingArt.BattleLib.Config.GameDifficulty)Difficulty,
                        new Il2CppSystem.Nullable<KingArt.Lights.Public.SceneLighting>(), 0, false, true, -1);
                    return;
                }
                case Phase.WaitSetup:
                {
                    var ui = Service<KingArt.Ui.Public.Services.IUiStateMachine>();
                    var gss = Service<Assets.Code.GameSetupService>();
                    Status($"waiting for the setup screen: UI '{ui?.CurrentStateId}', setup state {(gss == null ? -1 : (int)gss.CurrentState)}");
                    if (ui?.CurrentStateId != "ScenarioSetup" || ui.InTransition || gss == null) return;
                    if ((int)gss.CurrentState != 2 || gss.LocalSetupSlot == null) return;  // GameSetupState.Created
                    Testing.SetupScreen.LogSlots(Plugin.Logger);
                    if (Observer27) { _pickedAt = now; _phase = Phase.Picked; return; }   // no pick
                    RunInUi("choosing the Imperial Guard in slot 1's dropdown", () =>
                    {
                        if (Testing.DropdownProbe.PickFaction("Icon_Campaign_ImperialGuard")) return;
                        // the dropdown is what is being tested: no fallback that would hide its failure
                        GiveUp("the dropdown offers no Imperial Guard entry on " + Scenario);
                    });
                    _pickedAt = now;
                    _phase = Phase.Picked;
                    return;
                }
                case Phase.Picked:
                {
                    if (now - _pickedAt < 4f) return;
                    if (Observer27) { PressStart(); return; }
                    if (_pickedAt > 0)
                    {
                        var picked = Service<Assets.Code.GameSetupService>()?.LocalSetupSlot?.BattleSetup?.ChosenFaction;
                        if (picked != KingArt.BattleLib.Config.Faction.ImperialGuard)
                        {
                            GiveUp($"after the dropdown pick the local slot plays {picked}, not the Imperial Guard");
                            return;
                        }
                        // the hero (M2.4): a lobby check, never a stop; a failed pick plays the lobby default
                        string wanted = WantedHero();
                        // the picker is rebuilding (0x5F1360 ignores picks then, and its entries are in flux): wait, 10 s at most
                        if (!_heroPicked && (wanted != "" || Plan == "m24") && Testing.DropdownProbe.Slot1Vm?._isInitializing == true && now - _pickedAt < 14f) return;
                        if (Plan == "m24") Testing.M24Test.LobbyList();  // once; checks only
                        if (wanted != "" && !_heroPicked)
                        {
                            _heroPicked = true;
                            RunInUi("choosing hero " + wanted, () =>
                            {
                                if (!Testing.DropdownProbe.PickHero(wanted))
                                    Plugin.Logger.LogError("Test driver: FAILED: hero pick " + wanted + " (the plan goes on)");
                            });
                            _pickedAt = now;  // back in 4 s
                            return;
                        }
                        if (Plan == "m24") Testing.M24Test.LobbyChosen(wanted == "" ? Guard.IgContent.Commander : wanted);
                        Testing.SetupScreen.LogSlots(Plugin.Logger);
                        Testing.DropdownProbe.LogSelection();
                        if (wanted != "") Testing.DropdownProbe.OpenLocalHeroDropdown();  // one dropdown per shot
                        else Testing.DropdownProbe.OpenLocalFactionDropdown();
                        Shot(90);
                        _pickedAt = -now;  // second visit: start
                        return;
                    }
                    if (now + _pickedAt < 2f) return;
                    Shot(91);
                    if (Plan == "m27")   // neither throws
                    {
                        Testing.M27Test.LobbyImages();
                        Testing.M27Test.LobbyGate();   // PressStart goes past the gate the player's button asks
                    }
                    PressStart();
                    return;
                }
                case Phase.WaitBattle:
                {
                    Status($"waiting for battle: loading {lm.IsLoading}, battle {KingArt.BattleLib.Battle.Instance != null}");
                    if (lm.IsLoading || KingArt.BattleLib.Battle.Instance == null) return;
                    var ui = Service<KingArt.Ui.Public.Services.IUiStateMachine>();
                    if (ui == null || !ui.IsIngameState(ui.CurrentStateId)) return;
                    _loadedAt = now;
                    _battle = KingArt.BattleLib.Battle.Instance.Pointer;
                    Testing.StartTrace.Armed = false;
                    Plugin.Logger.LogInfo($"Test driver: battle loaded ({lm.CurrentScenarioIdentifier}), UI state {ui.CurrentStateId}");
                    if ((M1 || Observer27) && lm.CurrentScenarioIdentifier != Scenario)
                    {
                        // started by hand while the plan waited for its own battle: no cheats, orders or screenshots in it
                        Plugin.Logger.LogError($"Test driver: FAILED: not the battle the plan started ({Scenario}); plan stopped");
                        _phase = Phase.Done;
                        AbortPlan("the battle that loads is the plan's own");
                        return;
                    }
                    _phase = Phase.InBattle;
                    return;
                }
                case Phase.InBattle:
                {
                    float t = now - _loadedAt;
                    var battle = KingArt.BattleLib.Battle.Instance;
                    if (battle == null || battle.Pointer != _battle)
                    {
                        // left to the menu or into another battle, or dropped by a simulation crash (the game stays open then):
                        // no cheats, orders or screenshots outside the test battle
                        Plugin.Logger.LogInfo($"Test driver: the test battle ended at {t:F0}s; plan stopped");
                        _phase = Phase.Done;
                        AbortPlan($"the test battle runs until the plan ends (it was gone at t={t:F0}s)");
                        if ((M1 || Observer27) && QuitAfterShots && battle == null)   // never in another battle
                        {
                            Plugin.Logger.LogInfo("Test driver: quitting after the stop");
                            Quit();
                        }
                        return;
                    }
                    var cam = Service<KingArt.RTSCamera.Public.ICameraManager>();
                    if (Observer27) Testing.M27Test.Observe(t);
                    if (M1 && KingArt.BattleLib.Battle.Instance != null)
                    {
                        if (now >= _nextProbe)
                        {
                            _nextProbe = now + ProbeEvery;
                            // it reads lists the simulation changes at the same time: a read that throws costs this line, not the plan
                            try { Testing.BattleProbe.Log(Plugin.Logger); }
                            catch (Exception e) { Plugin.Logger.LogWarning("Test driver: the battle state could not be read this time: " + e.Message); }
                        }
                        if (Plan == "m21") Testing.M21Test.Step(t);
                        if (Plan == "m22") Testing.M22Test.Step(t);
                        if (Plan == "m23") Testing.M23Test.Step(t);
                        if (Plan == "m24") Testing.M24Test.Step(t);
                        if (Plan == "m25") Testing.M25Test.Step(t);
                        if (Plan == "m26") Testing.M26Test.Step(t);
                        if (Plan == "m27") Testing.M27Test.Step(t);
                        if (Plan == "m28") Testing.M27Test.StepModels(t);
                        if (Plan == "m1" && !_funded && t >= ProduceAt)
                        {
                            _funded = true;
                            // enough for both: the commander costs 380 requisition and 30 power (Guard/IgContent.cs)
                            Plugin.Logger.LogInfo("Test driver: adding resources");
                            Testing.Cheats.AddResource(KingArt.BattleLib.Resources.ResourceType.Requisition, 1500f);
                            Testing.Cheats.AddResource(KingArt.BattleLib.Resources.ResourceType.Power, 200f);
                        }
                        // later: each tick runs StartProductionAction before AddResourceAction, so orders issued in the
                        // same frame as the resources would be checked against the old balance
                        if (Plan == "m1" && _funded && !_produced && t >= ProduceAt + 2f)
                        {
                            _produced = true;
                            Plugin.Logger.LogInfo("Test driver: queuing Cadians and the Guard commander at the HQ");
                            Testing.ProductionProbe.LogAndQueue(Plugin.Logger, 1, Guard.IgContent.Cadians, Guard.IgContent.Commander);
                        }
                        if (!_killed && KillAt >= 0 && t >= KillAt)
                        {
                            _killed = true;
                            Plugin.Logger.LogInfo("Test driver: destroying every structure of slot 2 (enemy HQ included)");
                            Testing.Cheats.KillAllStructures(2);
                        }
                    }
                    // screenshots a plan asked for: aim, then shoot 1.5 s later (sim (X, Y) = Unity (x, -z), as below). There is one
                    // camera: whoever aims it keeps it until its picture is taken (at the end of that frame), the other kind waits
                    if (_planShotAt >= 0)
                    {
                        if (now < _planShotAt) return;
                        var s = PlanShots.Dequeue();
                        _planShotAt = -1;
                        Plugin.Logger.LogInfo($"Test driver: plan screenshot {_planShot} '{s.What}'");
                        Shot(200 + _planShot++);
                        _lastShotAt = now;
                        return;
                    }
                    // the configured schedule aims shot 0 with the one-time focus below, every shot with its own zoom and target
                    bool held = _shot < ShotDelays.Length && (_zoomed == _shot || (_focused && _shot == 0));
                    if (PlanShots.Count > 0 && !held)
                    {
                        var s = PlanShots.Peek();
                        bool aims = !float.IsNaN(s.X), zooms = !float.IsNaN(s.Zoom);
                        if (cam != null || (!aims && !zooms))   // a shot of the screen as it is needs no camera (the result screen, m27)
                        {
                            if (aims) cam.FocusOnPosition(new Vector3(s.X, 0f, -s.Y), true);
                            if (zooms) cam.LerpToZoom(s.Zoom, 0f, null, true);
                            _planShotAt = now + s.Settle;
                            return;
                        }
                    }
                    // focus shortly before the first screenshot: scenario intro timelines own the camera until then
                    float focusAt = Math.Max(1f, (ShotDelays.Length > 0 ? ShotDelays[0] : 4f) - 3f);
                    if (!_focused && t > focusAt && !float.IsNaN(FocusX) && !float.IsNaN(FocusY) && cam != null)
                    {
                        _focused = true;
                        _aimedAt = now;
                        // simulation (X, Y) is Unity (x = X, z = -Y), as the game's own Vector2DUtil.ToVector3 converts it
                        var before = cam.GetPosition();
                        cam.FocusOnPosition(new Vector3(FocusX, 0f, -FocusY), true);
                        Plugin.Logger.LogInfo($"Test driver: camera {before} -> sim ({FocusX}, {FocusY}) = {cam.GetPosition()}, zoom {cam.ZoomValue:F2}");
                    }
                    if (_shot < ShotDelays.Length)
                    {
                        if (_zoomed < _shot && t >= ShotDelays[_shot] - 1.5f)
                        {
                            bool wanted = _shot < ShotZooms.Length && !float.IsNaN(ShotZooms[_shot]);
                            bool aim = ShotFocus.Length >= 2 * (_shot + 1) && !float.IsNaN(ShotFocus[2 * _shot]) && !float.IsNaN(ShotFocus[2 * _shot + 1]);
                            if (!wanted && !aim) _zoomed = _shot;  // nothing to do for this screenshot
                            else if (cam != null)
                            {
                                if (aim)
                                {
                                    float x = ShotFocus[2 * _shot], y = ShotFocus[2 * _shot + 1];
                                    cam.FocusOnPosition(new Vector3(x, 0f, -y), true);
                                    Plugin.Logger.LogInfo($"Test driver: camera -> sim ({x}, {y}) for screenshot {_shot}");
                                }
                                if (wanted)
                                {
                                    cam.LerpToZoom(ShotZooms[_shot], 0f, null, true);
                                    Plugin.Logger.LogInfo($"Test driver: zoom {ShotZooms[_shot]} -> {cam.ZoomValue:F2}");
                                }
                                _zoomed = _shot;
                                _aimedAt = now;
                            }
                            // no camera yet: try again next poll
                        }
                        if (t >= ShotDelays[_shot] && now - _aimedAt >= 1.2f)  // an aim that waited for a plan's screenshot settles too
                        {
                            if (cam != null) Plugin.Logger.LogInfo($"Test driver: camera at {cam.GetPosition()} zoom {cam.ZoomValue:F2}");
                            if (_zoomed < _shot) Plugin.Logger.LogWarning("Test driver: no camera to zoom before this screenshot");
                            Shot(_shot++);
                            _lastShotAt = now;
                        }
                    }
                    // 3 s after the last screenshot was requested (it is written at the end of that frame), or after loading;
                    // plans from m22 on also wait until they are done and their own screenshots are taken
                    else if (now - (_lastShotAt >= 0 ? _lastShotAt : _loadedAt) > 3f && PlanShots.Count == 0 && _planShotAt < 0)
                    {
                        if (Plan == "m27" && Testing.M27Test.MatchOver) NextMatch();
                        else if (QuitAfterShots && PlanDone())
                        {
                            Plugin.Logger.LogInfo("Test driver: quitting after the screenshots");
                            _phase = Phase.Done;
                            Quit();
                        }
                    }
                    return;
                }
            }
        }

        /// <summary>Plan m27, when its Guard match is won: back to the main menu the way the result screen's button goes
        /// (MatchResultViewModel.DisbandCampaignAndReturn 00A6CD40 -> ILoadingManager.BackToMainMenu("MainMenu")), and from there a campaign
        /// mission in the same session, watched as plan m27v. The only start in all plans that has something of a Guard match to take away.</summary>
        private static void NextMatch()
        {
            Scenario = Testing.M27Test.AfterGuard;
            Plan = "m27v";
            Testing.M27Test.NextMatch();
            _phase = Phase.WaitMenu;
            _menuSince = -1;
            _afterMatch = true;
            RunInUi("going back to the main menu; next in this session: " + Scenario, Testing.Cheats.BackToMainMenu);
        }

        private static void PressStart()
        {
            _phase = Phase.WaitBattle;
            RunInUi("pressing Start (ScenarioSetupViewModel.StartGame)", () =>
            {
                if (!Testing.SetupScreen.StartFromSetup()) GiveUp("no setup view model to start");
            });
        }

        /// <summary>A screenshot that cannot be taken is logged and left out: an exception here would end the plan (Tick).</summary>
        private static void Shot(int i)
        {
            try
            {
                string dir = Path.Combine(Paths.BepInExRootPath, "screenshots");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, $"shot_{DateTime.Now:yyyyMMdd_HHmmss}_{i:D3}.png");
                ScreenCapture.CaptureScreenshot(file);  // written at the end of the frame
                Plugin.Logger.LogInfo("Test driver: screenshot " + file);
            }
            catch (Exception e) { Plugin.Logger.LogError($"Test driver: FAILED: screenshot {i:D3}: {e.Message}"); }
        }
    }
}
