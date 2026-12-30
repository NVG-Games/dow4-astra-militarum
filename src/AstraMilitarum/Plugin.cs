using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace AstraMilitarum
{
    /// <summary>Which content the plugin injects. Vanilla leaves the game exactly as shipped.</summary>
    public enum Mode
    {
        Vanilla,
        AstraMilitarum,
    }

    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BasePlugin
    {
        public const string Guid = "nvg.dow4.astramilitarum";
        public const string Name = "Astra Militarum";
        public const string Version = "0.1.0";
        /// <summary>The scenario test plans m21 to m26's build and target positions are for (m27 finds its own places on any map).</summary>
        internal const string M21Scenario = "HiveCity_Manufactorum_HiveCity_Skirmish_2P_02_reduced10";

        /// <summary>
        /// Game builds this plugin was made for (first two parts of version.txt). For each new build the hook targets are
        /// compared with the previous one (unique RVAs, same code sizes), the game data the mod uses is checked for
        /// changes, and the M1 skirmish test is run in game:
        /// 7037.119288 (2026-12-08), 7087.119646 (2026-12-11; only LeaderboardViewModel.StartSearch changed size,
        /// whose body the refusal skips; bdg_spm_hq_s1 only had its skirmish health raised) and 7153.120364 (2026-12-17; no
        /// hook target changed size; More Dakka, Iron Discipline's source, was rebuilt; the simulation now checks the
        /// conditions of unit options).
        /// </summary>
        public static readonly string[] SupportedBuilds = { "6968.118629", "6984.118777", "7037.119288", "7087.119646", "7153.120364" };

        internal static ManualLogSource Logger;
        internal static ConfigEntry<Mode> ModeSetting;
        internal static ConfigEntry<bool> DumpIds;
        internal static bool Active;

        public override void Load()
        {
            Logger = Log;
            ModeSetting = Config.Bind("General", "Mode", Mode.AstraMilitarum,
                "AstraMilitarum: adds the Imperial Guard as a playable faction (single-player skirmish only for now). " +
                "Multiplayer, parties, Last Stand and co-op campaign are disabled while this mode is on. " +
                "Vanilla: the plugin does nothing and the game is unchanged. " +
                "Restart the game after changing it.");
            DumpIds = Config.Bind("Diagnostics", "DumpRegisteredIds", false,
                "Write the identifiers of every registered game data object to BepInEx/AstraMilitarum-ids.txt after loading.");

            string build = BuildGate.ReadGameBuild();
            bool supported = BuildGate.IsSupported(build);
            Log.LogInfo($"{Name} {Version}: game build {build ?? "unknown"}, supported={supported}, mode={ModeSetting.Value}");
            if (!supported)
            {
                Log.LogWarning($"This game build is not one {Name} was made for ({string.Join(", ", SupportedBuilds)}). " +
                               "The plugin stays inactive so the game runs unmodified. Look for an update of the mod.");
                return;
            }

            Active = true;
            var harmony = new Harmony(Guid);
            Patching.ApplyDiagnostics(harmony);

            if (ModeSetting.Value == Mode.AstraMilitarum)
            {
                Guard.IgContent.NodeConversion = Config.Bind("General", "CapturePoints", true,
                    "Power nodes the Guard captures become Guard power nodes that can build the Plasma Generator, and captured " +
                    "requisition points offer the Vox Relay. Off: the Guard still captures and owns these points, but they keep " +
                    "their neutral model and offer no Guard upgrades; no vanilla capture-point data is touched. " +
                    "Restart the game after changing it.").Value;
                var hudButton = Config.Bind("General", "HudBuildButton", true,
                    "Show the build button in the unit bar while playing the Guard (the B key works either way). " +
                    "Restart the game after changing it.");
                // M2.5 switches: read here, before the content is injected (InitializeSystemsTask.Run)
                Guard.IgContent.ForwardCommandIsHq = Config.Bind("General", "ForwardCommandIsHq", true,
                    "The Forward Command counts as a headquarters: the Guard is not defeated while one stands. " +
                    "Restart the game after changing it.").Value;
                // BepInEx parses enums with Enum.Parse, which also takes an undefined number ("2"): the parts branch on the
                // named values only, so such a value would publish a bunker no squad can enter. Back to the default, logged.
                var bunkerLook = Config.Bind("General", "BunkerLook", Guard.IgContent.BunkerLooks.Tower,
                    "Bunker model: Imperial garrison tower (new) or AdMech field-generator dome (proven). " +
                    "Restart the game after changing it.").Value;
                if (!Enum.IsDefined(typeof(Guard.IgContent.BunkerLooks), bunkerLook))
                {
                    Log.LogWarning($"General.BunkerLook = {(int)bunkerLook} is not one of Tower, Dome; Tower is used");
                    bunkerLook = Guard.IgContent.BunkerLooks.Tower;
                }
                Guard.IgContent.BunkerLook = bunkerLook;
                var aegisLook = Config.Bind("General", "AegisLook", Guard.IgContent.AegisLooks.Rock,
                    "Aegis Defence Line model: neutral rock wall, Ork barricade, or no Aegis. " +
                    "Restart the game after changing it.").Value;
                if (!Enum.IsDefined(typeof(Guard.IgContent.AegisLooks), aegisLook))
                {
                    Log.LogWarning($"General.AegisLook = {(int)aegisLook} is not one of Rock, Cuvva, Off; Rock is used");
                    aegisLook = Guard.IgContent.AegisLooks.Rock;
                }
                Guard.IgContent.AegisLook = aegisLook;
                Guard.IgContent.EmplacementOn = Config.Bind("General", "Emplacement", false,
                    "Heavy Weapons Emplacement in the Aegis's panel cell (needs AegisLook = Off). " +
                    "Restart the game after changing it.").Value;
                // M2.6: read here, before the content is injected
                Guard.IgContent.TankCommanderHero = Config.Bind("General", "TankCommanderHero", true,
                    "The Tank Commander is a second Guard hero (revivable, hidden while he lives). Off: a limit-1 elite tank. " +
                    "Changing it invalidates saves that hold a Tank Commander. Restart the game after changing it.").Value;
                // M2.7: the same
                Guard.IgContent.GuardColours = Config.Bind("General", "GuardColours", true,
                    "Guard buildings in Cadian colours. Off: the borrowed buildings keep their donor faction's colours. " +
                    "Restart the game after changing it.").Value;
                foreach (var (slot, key, standard, what) in new[]
                         {
                             (0, "GuardColourPrimary", "4A5532", "Main"), (1, "GuardColourSecondary", "9A8E74", "Second"), (2, "GuardColourTertiary", "231F20", "Trim"),
                         })
                {
                    string value = Config.Bind("General", key, standard, what + " colour of the Guard's borrowed buildings, RRGGBB in hex. Restart the game after changing it.").Value;
                    if (!Guard.IgContent.SetGuardColour(slot, value)) Log.LogWarning($"General.{key} = {value} is not a colour (RRGGBB); {standard} is used");
                }
                Guard.IgContent.MaelstromOn = Config.Bind("General", "Maelstrom", true,
                    "The Guard can play the Maelstrom skirmish maps, with objective drops of its own. Off: the lobby does not offer it there; a saved " +
                    "Maelstrom match of the Guard still loads. Restart the game after changing it.").Value;
                Guard.IgContent.DefenceMapsOn = Config.Bind("General", "DefenceMaps", true,
                    "The Guard can play two of the four Defence skirmish maps (Avenues of Steel and Chill Grave). Restart the game after changing it.").Value;
                // M3: read here, before the content is injected
                Guard.IgContent.AiOn = Config.Bind("General", "GuardAi", true,
                    "Computer players may take the Imperial Guard in the skirmish lobby. Off: only a human can play it, and the lobby says so. " +
                    "Saved matches with a Guard computer player need it on. Restart the game after changing it.").Value;
                Guard.IgContent.AiFailForTest = Config.Bind("Test", "M3FailAi", false,
                    "Developer test: the Guard's computer player fails to load in this session, to see the lobby's refusal.").Value;
                // online guards and match hooks first; the content is added only when all of them are in place
                bool hooked = false;
                try
                {
                    Guard.Skirmish.Install(harmony);
                    hooked = true;
                }
                catch (Exception e)
                {
                    Log.LogError("Imperial Guard hooks failed; the faction stays unavailable: " + e);
                }
                if (hooked)
                {
                    // M5: off by default; without all of its hooks everything online stays refused
                    var privateLobbies = Config.Bind("General", "PrivateLobbies", false,
                        "EXPERIMENT, at your own risk: private online lobbies with friends who have the same mod version and settings. The game has no other network play than " +
                        "KING Art's servers, and a changed game there can cost you your account. The mod does not hide: its content goes into the checksum the game logs in " +
                        "with, so unmodified players cannot join you. Quick match, ranked, public lobbies, Last Stand and co-op campaign stay off. If the login fails, the next " +
                        "start switches this off again. Restart the game after changing it.");
                    try { Guard.PrivateLobbies.Install(harmony, privateLobbies); }
                    catch (Exception e) { Log.LogError("Private lobbies could not be set up; online play stays off: " + e); }
                    try { harmony.CreateClassProcessor(typeof(Guard.IgContent.InjectPatch)).Patch(); }
                    catch (Exception e) { Log.LogError("Imperial Guard content hook failed; the faction stays unavailable: " + e); }
                    // M3: without it the content refuses the Guard to computer players (IgContent.AddAi). Both run after Load: the content is
                    // injected later, at InitializeSystemsTask.Run
                    try
                    {
                        harmony.PatchAll(typeof(Guard.IgAiHook));
                        Guard.IgContent.AiHooked = true;
                        Log.LogInfo("Imperial Guard computer player hook installed");
                    }
                    catch (Exception e) { Log.LogError("Imperial Guard computer player hook failed; only a human can play the Guard: " + e); }
                    // the same: without it the Guard's computer player waits for power with its pockets full, as the stock ones do
                    try { harmony.PatchAll(typeof(Guard.IgAiPurchase)); }
                    catch (Exception e) { Log.LogError("Imperial Guard purchase hooks failed; its computer player waits for power as the others do: " + e); }
                    // the same: without it only a replay of a Guard match does not start
                    try { harmony.PatchAll(typeof(Guard.Skirmish.Replays)); }
                    catch (Exception e) { Log.LogError("Imperial Guard replay hook failed; replays of Guard matches do not work: " + e); }
                    // nothing depends on these: a failure only leaves the HUD as in vanilla
                    try
                    {
                        harmony.PatchAll(typeof(Guard.IgHud));
                        if (hudButton.Value) harmony.PatchAll(typeof(Guard.IgHud.BuildButtonVisibility));
                        Log.LogInfo($"Imperial Guard HUD hooks installed: construction hotkeys, B key{(hudButton.Value ? ", build button" : "")}");
                    }
                    catch (Exception e) { Log.LogError("Imperial Guard HUD hooks failed; construction hotkeys and the build button stay as in vanilla: " + e); }
                    // the same: without it a click with the queue key held places past a build limit
                    try
                    {
                        harmony.PatchAll(typeof(Guard.IgHud.PlacementLimit));
                        Log.LogInfo("Imperial Guard placement hook installed: build limits hold with the queue key (Shift) held, too");
                    }
                    catch (Exception e) { Log.LogError("Imperial Guard placement hook failed; with the queue key (Shift) held a build limit can be passed, as in vanilla: " + e); }
                    // the same: without it a squad ordered into the landing pad from afar stops in front of it
                    try
                    {
                        harmony.CreateClassProcessor(typeof(Guard.IgContent.PadDoor)).Patch();
                        Log.LogInfo("Imperial Guard landing pad hook installed: squads enter when their front rank arrives");
                    }
                    catch (Exception e) { Log.LogError("Imperial Guard landing pad hook failed; a squad ordered in from afar may stop in front of the pad: " + e); }
                    // the same: without it a language change during a Guard match shows raw keys until the next match
                    try
                    {
                        harmony.CreateClassProcessor(typeof(Guard.IgText.LanguageHook)).Patch();
                        Log.LogInfo("Imperial Guard text hook installed: the Guard names come back after a language change");
                    }
                    catch (Exception e) { Log.LogError("Imperial Guard text hook failed; after a language change in a Guard match its names show as raw keys until the next match: " + e); }
                }

                if (Config.Bind("General", "OldGameModels", true,
                        "Give the Guard models from the older games: buildings, tanks, Kasrkin and the Lord Commissar. The mod converts them once, on this PC, from your own " +
                        "Steam copies of Dawn of War Gold and Dawn of War II: Retribution; without those games the units keep their stand-ins. " +
                        "Looks only. Restart the game after changing it.").Value)
                {
                    try
                    {
                        string imported = Path.Combine(Paths.PluginPath, "AstraMilitarum", "imported");
                        Models.ModelSwap.Install(harmony);
                        Models.ModelSwap.Start(imported, Paths.GameRootPath, SteamFolder());
                        Log.LogInfo("Old model hooks installed");
                        // the looks above do not depend on it: without it the cards stay the game's
                        try { Models.Cards.Install(harmony, imported); }
                        catch (Exception e) { Log.LogError("Card hook failed; the Guard keeps the game's cards: " + e); }
                    }
                    catch (Exception e) { Log.LogError("Old model hooks failed; the Guard keeps its stand-in models: " + e); }
                }
            }

            // developer test driver last, so a bad [Test] value can never keep the model hooks out
            try { SetUpTestDriver(harmony); }
            catch (Exception e) { Log.LogError("Test driver not started: " + e); }
        }

        /// <summary>Where Steam is installed, from the registry; null if it cannot be read. Only used to find the older games.</summary>
        private static string SteamFolder()
        {
            if (!OperatingSystem.IsWindows()) return null;
            try { return Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string; }
            catch (Exception) { return null; }
        }

        private void SetUpTestDriver(Harmony harmony)
        {
            var scenario = Config.Bind("Test", "AutoStartScenario", "",
                "Developer test: scenario id to start from the title screen without clicking, e.g. " +
                "DesertWasteland_NoMansLand_c00m01_OrkHunt. Empty = no auto-start (screenshots still work in a battle started by hand).");
            var difficulty = Config.Bind("Test", "Difficulty", -2, "GameDifficulty for the test start: Story=-2 Easy=-1 Normal=0 Hard=1 Insane=2.");
            var focus = Config.Bind("Test", "CameraFocus", "",
                "Simulation X,Y to move the camera to after loading (empty = leave it). Ork Hunt guardsmen: 131.7,-116.1. " +
                "Or one X,Y pair per screenshot (nan,nan = keep), each set 1.5 s before its screenshot.");
            var shots = Config.Bind("Test", "ScreenshotDelays", "", "Seconds after loading for screenshots into BepInEx/screenshots, e.g. 8,14,20.");
            var zooms = Config.Bind("Test", "ScreenshotZooms", "", "Camera zoom before each screenshot (nan = keep), e.g. nan,0,0.5.");
            var quit = Config.Bind("Test", "QuitAfterScreenshots", false,
                "Close the game 3 seconds after the last screenshot (or after loading, when there are none). The plans from m22 on " +
                "finish their checks first; a plan whose battle is gone closes the game at once.");
            var waitShots = Config.Bind("Test", "WaitScreenshotEverySeconds", 0f,
                "While waiting for the menu or the battle, take a screenshot every N seconds (0 = off), to see where a test stalls.");
            var grace = Config.Bind("Test", "StartupGraceSeconds", 60f,
                "Seconds after launch before the test driver touches game services (earlier access can hang the game).");
            var plan = Config.Bind("Test", "Plan", "",
                "Empty: start AutoStartScenario directly. m1: open the skirmish setup of AutoStartScenario, choose the Imperial Guard, " +
                "press Start, log the battle and destroy the enemy's structures at KillEnemyAtSeconds. m21: the same start, then the " +
                "M2.1 checks (Enginseer construction, capture points). m22: the same start, then the M2.2 checks (tiers, research, " +
                "vehicles). m23: the same start, then the M2.3 checks (stratagems, wargear, Sentinel swap); it takes its own " +
                "screenshots. m24: the same start with the Lord Commissar picked (see Hero), then the M2.4 checks (new squads, " +
                "the Commissar, the buildable Field Ordnance Battery); it takes its own screenshots. m25: the same start with the lobby " +
                "default hero, then the M2.5 checks (the Enginseer's panel and names, Bunker, Aegis Defence Line, mines, Forward Command, " +
                "Valkyrie Landing Pad and its reserve; KillEnemyAtSeconds is ignored); it takes its own screenshots. m26: the same start with the lobby " +
                "default hero, then the M2.6 checks (research, Sharpshooters, Tank Commander, Castigator, orders, Krak, Auspex skull; " +
                "KillEnemyAtSeconds is ignored; with [General] TankCommanderHero = false only the tank rows); it takes its own screenshots. m27: the same start " +
                "with the lobby default hero on any map the Guard can play, then the M2.7 checks (the buildings' colours, texts, icons, and what the map's match " +
                "type adds: Maelstrom drops, Domination flags, Defence waves, allies); it takes its own screenshots and, on the map m21 to m26 use, wins the match at " +
                "its end and goes on to the prologue in the same session, watched as by m27v. m28: the same start as m21 to m26, then the models from the older games, the four vehicles (firing range, speed, panels), construction and destruction, with screenshots. m27v: only reads, in both modes, without a Guard slot: a skirmish " +
                "map as the lobby opens it, a campaign mission directly. m21 to m26 and m28 use " +
                "positions for AutoStartScenario = " + M21Scenario + ". A plan stops when its battle ends. " +
                "m3: plays the match list M3List between computer players; tools/m3/run_m3.sh sets everything for it, and without that script it does nothing.");
            var hero = Config.Bind("Test", "Hero", "",
                "Guard hero picked in the lobby (unit_imp_commander_skm, unit_imp_veteran_skm or unit_imp_commissar_skm); empty = the " +
                "lobby default (Commander), except plan m24, which picks unit_imp_commissar_skm when he loaded.");
            var maxFps = Config.Bind("Test", "MaxFps", 0, "All plans but m3: frames a second at most (0 = your own setting; at least 20).");
            var windowed = Config.Bind("Test", "Windowed", false, "All plans but m3: a window of 1600 x 900 for the session.");
            var probeEvery = Config.Bind("Test", "ProbeEverySeconds", 15f, "Plans m1 and m21 to m28: log the battle state this often.");
            var killAt = Config.Bind("Test", "KillEnemyAtSeconds", -1f, "Plans m1 and m21 to m24: destroy slot 2's structures this many seconds after loading (-1 = never). " +
                "Ignored by m25 to m28 (it would end the match).");
            var mineCap = Config.Bind("Test", "M25MineCap", 0,
                "Plan m25 only: the mine cap for this session (0 = the mod's 8). 2 runs the m25 cap row (a third plant is refused).");
            var researchSeconds = Config.Bind("Test", "M26ResearchSeconds", 0,
                "Plan m26 only: every M2.6 research item takes this many seconds in this session (0 = their own durations). 10 for the m26 run.");
            var failScheme = Config.Bind("Test", "M27FailScheme", false,
                "Plan m27 only: building the Guard's paint scheme fails in this session, to test that the buildings go back to their donors' colours.");
            var modelRows = Config.Bind("Test", "M28Rows", "",
                "Plan m28 only: the rows to play, by the first word of their names, e.g. V4,V7b,V7c for the landing pad and the Air Strike (empty = all).");
            // plan m3: a list of matches between computer players (Testing/M3Runner.cs), in both modes; started by tools/m3/run_m3.sh only
            var m3List = Config.Bind("Test", "M3List", "matches.tsv", "Plan m3: the match list, a path or a file in BepInEx/m3.");
            var m3Speed = Config.Bind("Test", "M3Speed", 5f, "Plan m3: game speed (1 to 5 as the game's own table; more raises its last entry). At most one tick per frame.");
            var m3Extra = Config.Bind("Test", "M3ExtraTicks", 0, "Plan m3: further simulation ticks per frame.");
            var m3Sample = Config.Bind("Test", "M3SampleTicks", 160, "Plan m3: one row per slot in samples.csv every N ticks (16 per second; 0 = none).");
            var m3Low = Config.Bind("Test", "M3LowGraphics", true, "Plan m3: a 960x540 window and the lowest Unity quality for this session.");
            var m3Fps = Config.Bind("Test", "M3MaxFps", 0, "Plan m3 with M3LowGraphics: frames a second at most (0 = no limit). 40 keeps the graphics card cool; a speed above 2 gets the 17 a second it needs for each step.");
            var m3Session = Config.Bind("Test", "M3SessionMatches", 10, "Plan m3: quit after this many matches; the run script starts the game again.");
            var m3NoTelemetry = Config.Bind("Test", "M3NoTelemetry", false, "Plan m3: do not send the game's match_result report for these test matches (only computer players take part).");
            if (plan.Value.Trim().ToLowerInvariant() == "m3")
            {
                TestDriver.Plan = "m3";
                TestDriver.QuitAfterShots = quit.Value;
                TestDriver.StartupGrace = grace.Value;
                Testing.M3Runner.ListFile = m3List.Value.Trim();
                Testing.M3Runner.Speed = m3Speed.Value;
                Testing.M3Runner.ExtraTicks = m3Extra.Value;
                Testing.M3Runner.SampleTicks = m3Sample.Value;
                Testing.M3Runner.LowGraphics = m3Low.Value;
                Testing.M3Runner.MaxFps = m3Fps.Value;
                Testing.M3Runner.SessionMatches = Math.Max(1, m3Session.Value);
                Testing.M3Runner.NoTelemetry = m3NoTelemetry.Value;
                if (m3Low.Value) Testing.SmallWindow.Want(960, 540, m3Fps.Value);   // the match's own limit: M3Runner.SetSpeed
                TestDriver.Install(harmony);
                Log.LogInfo("Test driver on: plan m3");
                return;
            }
            if (string.IsNullOrWhiteSpace(scenario.Value) && string.IsNullOrWhiteSpace(shots.Value) && waitShots.Value <= 0) return;
            TestDriver.Plan = plan.Value.Trim().ToLowerInvariant();
            TestDriver.Hero = hero.Value.Trim();
            bool builds = TestDriver.Plan == "m21" || TestDriver.Plan == "m22" || TestDriver.Plan == "m23" || TestDriver.Plan == "m24" || TestDriver.Plan == "m25"
                          || TestDriver.Plan == "m26" || TestDriver.Plan == "m28";
            if ((TestDriver.Plan == "m1" || TestDriver.Plan == "m27" || builds) && (string.IsNullOrWhiteSpace(scenario.Value) || ModeSetting.Value != Mode.AstraMilitarum))
            {
                // the plan grants resources and queues units: never in a battle it did not start itself, or in Vanilla mode
                Log.LogError($"[Test] Plan = {TestDriver.Plan} needs AutoStartScenario and Mode = AstraMilitarum; the plan is off for this session");
                TestDriver.Plan = "";
            }
            else if (TestDriver.Plan == "m27v" && string.IsNullOrWhiteSpace(scenario.Value))
            {
                Log.LogError("[Test] Plan = m27v needs AutoStartScenario; the plan is off for this session");
                TestDriver.Plan = "";
            }
            else if (builds && scenario.Value.Trim() != M21Scenario)
            {
                Log.LogWarning($"[Test] Plan {TestDriver.Plan} places its buildings for {M21Scenario}; on {scenario.Value.Trim()} " +
                               (TestDriver.Plan == "m21" ? "construction is not checked"
                                : TestDriver.Plan == "m22" ? "the tier checks will fail"
                                : TestDriver.Plan == "m24" ? "the m24 build positions are for " + M21Scenario
                                : TestDriver.Plan == "m25" ? "the m25 build positions are for " + M21Scenario
                                : TestDriver.Plan == "m26" || TestDriver.Plan == "m28" ? $"the {TestDriver.Plan} positions are for {M21Scenario}"
                                : "the drop, fortification and Knight positions may be blocked"));
            }
            if (TestDriver.Plan == "m23" && TestDriver.Hero == Guard.IgContent.Commissar)
            {
                // m23's hero chain knows only the Commander and the Veteran: its hero checks would fail
                Log.LogWarning("[Test] Hero = " + Guard.IgContent.Commissar + " ignored for m23 (the lobby default plays; plan m24 tests him)");
                TestDriver.Hero = "";
            }
            if (TestDriver.Plan == "m21" && quit.Value && string.IsNullOrWhiteSpace(shots.Value))
                Log.LogWarning("[Test] Plan = m21 has no end of its own: without ScreenshotDelays the game closes before its checks have run");
            TestDriver.ProbeEvery = probeEvery.Value;
            TestDriver.KillAt = killAt.Value;
            if ((TestDriver.Plan == "m25" || TestDriver.Plan == "m26" || TestDriver.Plan == "m28" || TestDriver.Plan.StartsWith("m27")) && killAt.Value >= 0)
            {
                // KillAllStructures(2) destroys the Ork HQ and ends the match
                Log.LogWarning($"[Test] KillEnemyAtSeconds ignored for {TestDriver.Plan} (it would end the match)");
                TestDriver.KillAt = -1f;
            }
            // Load runs before the content injection, so the content line already logs this cap
            if (TestDriver.Plan == "m25" && mineCap.Value > 0)
            {
                Guard.IgContent.MineCap = mineCap.Value;
                Log.LogInfo($"[Test] M25MineCap: mine cap {mineCap.Value} for this session");
            }
            // the same for the M2.6 research durations (only the 8 M2.6 clones)
            if (TestDriver.Plan == "m26" && researchSeconds.Value > 0)
            {
                Guard.IgContent.M26ResearchSeconds = researchSeconds.Value;
                Log.LogInfo($"[Test] M26ResearchSeconds: every M2.6 research item takes {researchSeconds.Value} s in this session");
            }
            Testing.M27Test.Only28 = modelRows.Value.Trim();
            if (TestDriver.Plan == "m27" && failScheme.Value)
            {
                Guard.IgContent.GuardScheme.FailForTest = true;
                Log.LogInfo("[Test] M27FailScheme: the Guard scheme build will throw in this session");
            }

            TestDriver.Scenario = scenario.Value.Trim();
            TestDriver.Difficulty = difficulty.Value;
            var f = TestDriver.ParseList(focus.Value, "CameraFocus");
            if (f.Length == 2) { TestDriver.FocusX = f[0]; TestDriver.FocusY = f[1]; }
            else if (f.Length >= 4 && f.Length % 2 == 0) TestDriver.ShotFocus = f;
            else if (!string.IsNullOrWhiteSpace(focus.Value)) Log.LogWarning("[Test] CameraFocus needs X,Y or one X,Y pair per screenshot; ignored");
            TestDriver.ShotDelays = TestDriver.ParseList(shots.Value, "ScreenshotDelays", allowNan: false);
            TestDriver.ShotZooms = TestDriver.ParseList(zooms.Value, "ScreenshotZooms");
            Testing.SmallWindow.Want(windowed.Value ? 1600 : 0, 900, maxFps.Value > 0 ? Math.Max(20, maxFps.Value) : 0);
            TestDriver.QuitAfterShots = quit.Value;
            TestDriver.WaitShotEvery = waitShots.Value;
            TestDriver.StartupGrace = grace.Value;
            TestDriver.Install(harmony);
            Log.LogInfo($"Test driver on: scenario '{TestDriver.Scenario}', {TestDriver.ShotDelays.Length} screenshots");
        }
    }

    internal static class BuildGate
    {
        /// <summary>"6968.118629" from the game's version.txt (one folder above the exe).</summary>
        public static string ReadGameBuild()
        {
            try
            {
                string exeDir = Paths.GameRootPath;
                string file = Path.Combine(Directory.GetParent(exeDir)?.FullName ?? exeDir, "version.txt");
                if (!File.Exists(file)) return null;
                string first = File.ReadAllLines(file)[0].Trim();
                string[] parts = first.Split('.');
                return parts.Length >= 2 ? parts[0] + "." + parts[1] : first;
            }
            catch (Exception e)
            {
                Plugin.Logger?.LogWarning("Could not read version.txt: " + e.Message);
                return null;
            }
        }

        public static bool IsSupported(string build) => build != null && Array.IndexOf(Plugin.SupportedBuilds, build) >= 0;
    }
}
