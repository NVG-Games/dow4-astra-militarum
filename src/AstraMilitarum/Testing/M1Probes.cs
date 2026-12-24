// M1 test helpers for the Astra Militarum plugin: start an IG 1v1 skirmish from code, open the skirmish setup screen,
// log what the faction dropdown lists, log battle state, force a match end.
// Developer test helpers (off unless the [Test] config asks for them). Game calls checked against build 6984.
using System;
using System.Text;
using BepInEx.Logging;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib;
using KingArt.BattleLib.BattlePlan;
using KingArt.BattleLib.Combat;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Config.OperatorConfigs;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Messages.Public;
using KingArt.BattleLib.Resources;
using KingArt.BattleLib.Systems;
using IlList = Il2CppSystem.Collections.Generic.List<int>;

namespace AstraMilitarum.Testing
{
    /// <summary>Service lookup the way the existing TestDriver does it (HasService first: GetInstance throws for unknown types).</summary>
    internal static class Svc
    {
        internal static T Get<T>() where T : Il2CppObjectBase
        {
            var sm = KingArt.GameCore.ServiceLocator.Instance?.TryCast<KingArt.GameCore.ServiceManager>();
            if (sm == null) return null;
            var type = Il2CppType.Of<T>();
            if (!sm.HasService(type)) return null;
            return sm.GetInstance(type)?.TryCast<T>();
        }
    }

    /// <summary>
    /// Starts a 1v1 skirmish without any UI: the same objects ScenarioSetupViewModel.StartGame builds
    /// (GameSetupConfig.GetBattleSetup + StartSingleplayerScenario), minus the lobby.
    /// Call from the main thread while the UI state is "IIS" or "MainMenu" and ILoadingManager.IsLoading is false.
    /// </summary>
    internal static class SkirmishStart
    {
        /// <summary>Menu-visible 2-player skirmish maps (ShowInMenu 2, ScenarioType 27, Default game mode, 2 playable slots).</summary>
        internal static readonly string[] Maps =
        {
            "HiveCity_Manufactorum_HiveCity_Skirmish_2P_02_reduced10",
            "DesertWasteland_NecronRuins_NecronRuins_2p_01",
            "Iceland_FrozenTombs_mp_2p_01",
        };

        /// <summary>Army painter scheme the lobby assigns when the player has no custom one (GameSetupConfig.AssignSchemeToSlot).</summary>
        internal static string DefaultScheme(Faction f)
        {
            switch (f)
            {
                case Faction.Ork: return "badmoons";
                case Faction.Necron: return "szarekandynasty";
                case Faction.AdeptusMechanicus: return "mars";
                case Faction.ImperialGuard: return "cadian";
                default: return "bloodravens";
            }
        }

        /// <summary>First entry of ScenarioConfig.FactionsAvailableHeroes[f], which is what the lobby picks when no hero was chosen.</summary>
        internal static string FirstHero(ScenarioConfig sc, Faction f)
        {
            var heroes = sc?.FactionsAvailableHeroes;
            Il2CppSystem.Collections.Generic.List<string> list = null;
            if (heroes != null && heroes.TryGetValue(f, out list) && list != null && list.Count > 0) return list[0];
            return null;
        }

        internal static BattleSetup Build1v1(ScenarioConfig sc, Faction humanFaction, string humanHero,
                                             Faction aiFaction, string aiHero, AIDifficulty aiDifficulty)
        {
            // GameSetupTypeExtensions.ToScenarioModes(Skirmish) == 9 == Singleplayer | Skirmish; the lobby passes GameDifficulty.Normal
            var bs = new BattleSetup(ScenarioModes.Singleplayer | ScenarioModes.Skirmish, GameDifficulty.Normal);
            // one BattleSetup.Slot per BattleSlotConfig (incl. -1 destructibles and 0 neutral), each copied from the
            // config after BattleSlotConfig.ApplyTemplate(): BattleSlotId, ChosenFaction, ChosenTeam, heroes, AiConfig.AIType/AIDifficulty
            bs.InitFromBattleSlotsConfig(sc.BattleSlotsConfig);
            // skirmish maps ship AiConfig.AIType = Skirmish on BOTH slots, so the human slot must be reset to AIType.None:
            // ServiceGame.CreateOperatorsConfig makes a HumanOperatorConfig only for BattleSlotId 1 with AIType None or LastStand
            Configure(bs, (BattleSlotId)1, humanFaction, humanHero ?? FirstHero(sc, humanFaction), AIType.None, AIDifficulty.Medium);
            Configure(bs, (BattleSlotId)2, aiFaction, aiHero ?? FirstHero(sc, aiFaction), AIType.Skirmish, aiDifficulty);
            // bs.OperatorsConfig stays null: ServiceGame.SetupClient fills it with ServiceGame.CreateOperatorsConfig(bs)
            return bs;
        }

        private static void Configure(BattleSetup bs, BattleSlotId id, Faction faction, string hero, AIType aiType, AIDifficulty difficulty)
        {
            BattleSetup.Slot slot = null;
            if (!bs.TryGetBattleSlotByID(id, out slot) || slot == null)
                throw new InvalidOperationException("scenario has no battle slot " + (int)id);
            slot.ChosenFaction = faction;
            slot.AIType = aiType;
            slot.AIDifficulty = difficulty;
            var heroes = new Il2CppSystem.Collections.Generic.List<string>();
            if (!string.IsNullOrEmpty(hero)) heroes.Add(hero);
            slot.ChosenHeroIdentifiers = heroes;
            slot.SetSchemeIdentifier = DefaultScheme(faction);
            if (!string.IsNullOrEmpty(hero))
                global::Code.GameSetup.Multiplayer.MultiplayerGameSetupUtil.ApplyHeroSchemeToSlot(slot, hero);
            global::Code.GameSetup.Multiplayer.MultiplayerGameSetupUtil.AssignModelVariantSchemeToSlot(slot);
        }

        /// <summary>Returns false (and logs why) when the start could not be issued.</summary>
        internal static bool Start(string scenarioId, Faction humanFaction, string humanHero, Faction aiFaction,
                                   AIDifficulty aiDifficulty, ManualLogSource log)
        {
            var cfg = Svc.Get<KingArt.Serialization.IConfigService>();
            var lm = Svc.Get<KingArt.Application.ILoadingManager>();
            if (cfg == null || lm == null) { log.LogError("[M1Test] IConfigService/ILoadingManager not available"); return false; }
            if (lm.IsLoading) { log.LogError("[M1Test] already loading"); return false; }
            ScenarioConfig sc = null;
            if (!cfg.TryGetScenarioConfig(scenarioId, out sc, true) || sc == null) { log.LogError("[M1Test] unknown scenario " + scenarioId); return false; }
            var bs = Build1v1(sc, humanFaction, humanHero, aiFaction, null, aiDifficulty);
            var sb = new StringBuilder($"[M1Test] start {scenarioId} modes={(int)bs.ScenarioModes} diff={bs.GameDifficulty}:");
            var slots = bs.Slots;
            for (int i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                string h = s.ChosenHeroIdentifiers != null && s.ChosenHeroIdentifiers.Count > 0 ? s.ChosenHeroIdentifiers[0] : "-";
                sb.Append($" [{(int)s.BattleSlotId} {s.ChosenFaction} team {(int)s.ChosenTeam} {s.AIType}/{s.AIDifficulty} hero {h} scheme {s.SetSchemeIdentifier}]");
            }
            log.LogInfo(sb.ToString());
            // the battleSetup overload ignores the gameDifficulty argument (only the null-setup path uses it); keep both Normal
            lm.StartSingleplayerScenario(scenarioId, bs, GameDifficulty.Normal,
                new Il2CppSystem.Nullable<KingArt.Lights.Public.SceneLighting>(), 0, false, true, -1);
            return true;
        }
    }

    /// <summary>Opens the skirmish setup screen and logs the faction list the dropdown is built from.</summary>
    internal static class SetupScreen
    {
        /// <summary>From "IIS": what "press any key" does (IISViewModel.Start -> ILoadingManager.StartGameMainMenu).</summary>
        internal static void LeaveTitleScreen() => Svc.Get<KingArt.Application.ILoadingManager>()?.StartGameMainMenu();

        /// <summary>Logs every menu-visible skirmish scenario with its playable slot count (what the map list offers).</summary>
        internal static void LogSkirmishMaps(ManualLogSource log)
        {
            var cfg = Svc.Get<KingArt.Serialization.IConfigService>();
            if (cfg == null) return;
            var scs = new Il2CppSystem.Collections.Generic.List<ScenarioConfig>();
            var names = new Il2CppSystem.Collections.Generic.List<string>();
            var bfs = new Il2CppSystem.Collections.Generic.List<BattlefieldConfig>();
            cfg.GetFilteredScenarioConfigs(scs, names, bfs, ScenarioModes.Skirmish);
            for (int i = 0; i < scs.Count; i++)
                log.LogInfo($"[M1Test] skirmish map {scs[i].Identifier} playable slots {scs[i].BattleSlotsConfig.GetPlayableBattleSlotConfigs().Count} modes {(int)scs[i].AvailableGameModes}");
        }

        /// <summary>Call in state "MainMenu" (not in transition). Same navigation as ScenarioSelectionViewModel.OnStartSelectedScenario.</summary>
        internal static bool Open(string scenarioId, ManualLogSource log)
        {
            var cfg = Svc.Get<KingArt.Serialization.IConfigService>();
            var ui = Svc.Get<KingArt.Ui.Public.Services.IUiStateMachine>();
            if (cfg == null || ui == null) return false;
            var scs = new Il2CppSystem.Collections.Generic.List<ScenarioConfig>();
            var names = new Il2CppSystem.Collections.Generic.List<string>();
            var bfs = new Il2CppSystem.Collections.Generic.List<BattlefieldConfig>();
            cfg.GetFilteredScenarioConfigs(scs, names, bfs, ScenarioModes.Skirmish);
            for (int i = 0; i < scs.Count; i++)
            {
                if (scs[i].Identifier != scenarioId) continue;
                var payload = new KingArt.UI.ViewModels.ScenarioSetupViewModelPayload(scs[i], bfs[i]);
                var arr = new Il2CppReferenceArray<KingArt.Ui.Public.States.IStatePayload>(1);
                arr[0] = payload.Cast<KingArt.Ui.Public.States.IStatePayload>();
                // ScenarioSetupViewModel.OnPayloadReceived -> SetSelectScenario -> GameSetupService.SetupGame(Skirmish, scenario, ...)
                ui.NavigateToState("ScenarioSetup", true, false, false, false, arr);
                return true;
            }
            log.LogError("[M1Test] " + scenarioId + " is not a menu-visible skirmish scenario");
            return false;
        }

        /// <summary>The list PlayerSlotViewModel.AssignGameSetupSlot turns into dropdown entries (one per faction, in this order).</summary>
        internal static void LogSlots(ManualLogSource log)
        {
            var gss = Svc.Get<Assets.Code.GameSetupService>();
            if (gss == null || !gss.HasSetup) { log.LogInfo("[M1Test] no game setup yet"); return; }
            var slots = gss.CurrentSetupSlots;
            for (int i = 0; i < slots.Count; i++)
            {
                var gs = slots[i];
                var factions = gs.DefaultConfig.GetAvailableFactionsAsList();
                var sb = new StringBuilder();
                for (int k = 0; k < factions.Count; k++) sb.Append(factions[k]).Append(k + 1 < factions.Count ? "," : "");
                log.LogInfo($"[M1Test] setup slot {(int)gs.DefaultConfig.BattleSlotId} mask {(int)gs.DefaultConfig.AvailableFactions} list [{sb}] " +
                            $"chosen {gs.BattleSetup?.ChosenFaction} local {gs.IsOccupiedByLocalPlayer} ai {gs.IsOccupiedByAI}");
            }
        }

        /// <summary>Picks a faction through the same call the dropdown makes (PlayerSlotViewModel.OnFactionChanged -> SwitchFaction).</summary>
        internal static void SwitchLocalFaction(Faction f) => Svc.Get<Assets.Code.GameSetupService>()?.LocalSetupSlot?.SwitchFaction(f);

        /// <summary>The open setup screen's view model (captured when it receives its scenario), for the Start button.</summary>
        internal static KingArt.UI.ViewModels.ScenarioSetupViewModel SetupVm;

        internal static void InstallCapture(Harmony h) => h.Patch(
            AccessTools.Method(typeof(KingArt.UI.ViewModels.ScenarioSetupViewModel), "OnPayloadReceived"),
            postfix: new HarmonyMethod(typeof(SetupScreen), nameof(CapturePostfix)));

        private static void CapturePostfix(KingArt.UI.ViewModels.ScenarioSetupViewModel __instance) => SetupVm = __instance;

        /// <summary>What the Start button does (ScenarioSetupViewModel.StartGame): human operator for the local slot.</summary>
        internal static bool StartFromSetup()
        {
            if (SetupVm == null) return false;
            SetupVm.StartGame();
            return true;
        }
    }

    /// <summary>
    /// Postfix on PlayerSlotViewModel.AssignGameSetupSlot (RVA 005F1AB0, 1 alias): logs the entries the faction dropdown shows
    /// and keeps the view model so a test can open the dropdown (FactionSetting.OpenState = true) before a screenshot.
    /// </summary>
    internal static class DropdownProbe
    {
        internal static ManualLogSource Log;
        /// <summary>The slot 1 view model (the local player's slot in every single-player setup). IsLocalPlayerSlot is
        /// still false when AssignGameSetupSlot runs, so the slot id is what identifies it.</summary>
        internal static Assets.Code.UI.com.kingart.dow.ui.Party.PlayerSlotViewModel Slot1Vm;

        internal static void Install(Harmony h) => h.Patch(
            AccessTools.Method(typeof(Assets.Code.UI.com.kingart.dow.ui.Party.PlayerSlotViewModel), "AssignGameSetupSlot"),
            postfix: new HarmonyMethod(typeof(DropdownProbe), nameof(Postfix)));

        private static void Postfix(Assets.Code.UI.com.kingart.dow.ui.Party.PlayerSlotViewModel __instance)
        {
            try
            {
                var entries = __instance.FactionSetting?.AvailableEntries;
                var sb = new StringBuilder();
                if (entries != null)
                    for (int i = 0; i < entries.Count; i++) sb.Append($"'{entries[i].Text}' ({entries[i].Icon}); ");
                Log?.LogInfo($"[M1Test] dropdown slot {(int)__instance.AssignedBattleSlotId} local {__instance.IsLocalPlayerSlot}: {sb}");
                if ((int)__instance.AssignedBattleSlotId == 1) Slot1Vm = __instance;
            }
            catch (Exception e) { Log?.LogError("[M1Test] dropdown probe: " + e); }
        }

        /// <summary>
        /// What clicking a faction in slot 1's dropdown does: the dropdown's SelectedEntry is set, then OnEntryChanged
        /// (7037 shared body 0281EBC0) invokes the slot's callback unless a refresh is in progress; the callback,
        /// PlayerSlotViewModel.OnFactionChanged(entry), maps the entry's index to GetAvailableFactionsAsList()[index],
        /// calls SwitchFaction and refreshes the slot view.
        /// </summary>
        internal static bool PickFaction(string iconSuffix)
        {
            var vm = Slot1Vm;
            var entries = vm?.FactionSetting?.AvailableEntries;
            if (entries == null) { Log?.LogError("[M1Test] no slot 1 dropdown captured"); return false; }
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e?.Icon == null || !e.Icon.EndsWith(iconSuffix)) continue;
                Log?.LogInfo($"[M1Test] slot 1 (local {vm.IsLocalPlayerSlot}) picks dropdown entry {i} '{e.Text}'");
                vm.FactionSetting.SelectedEntry = e;
                vm.FactionSetting.OnEntryChanged();
                return true;
            }
            Log?.LogError($"[M1Test] slot 1 dropdown has no entry with icon *{iconSuffix}");
            return false;
        }

        /// <summary>What slot 1's faction and commander dropdowns show (the commander list comes from FactionsAvailableHeroes).</summary>
        internal static void LogSelection()
        {
            var vm = Slot1Vm;
            var sel = vm?.FactionSetting?.SelectedEntry;
            var hero = vm?.FactionHeroSetting;
            var heroes = new StringBuilder();
            var entries = hero?.AvailableEntries;
            if (entries != null)
                for (int i = 0; i < entries.Count; i++)
                    heroes.Append($"'{entries[i]?.Text}' tooltip '{entries[i]?.TooltipTitle}' ({entries[i]?.Icon}); ");
            Log?.LogInfo($"[M1Test] slot 1 faction dropdown shows '{sel?.Text}' ({sel?.Icon}); commander '{hero?.SelectedEntry?.Text}' " +
                         $"has heroes {vm?.HasAvailableHeroes}: {heroes}");
        }

        internal static void OpenLocalFactionDropdown()
        {
            if (Slot1Vm?.FactionSetting != null) Slot1Vm.FactionSetting.OpenState = true;
        }

        internal static void OpenLocalHeroDropdown()
        {
            if (Slot1Vm?.FactionHeroSetting != null) Slot1Vm.FactionHeroSetting.OpenState = true;
        }

        /// <summary>Slot 1's hero entries in order: (Text = the hero id, Icon = the square card, TooltipTitle = the localized
        /// name); null when no dropdown was captured.</summary>
        internal static System.Collections.Generic.List<(string Text, string Icon, string TooltipTitle)> HeroEntries()
        {
            var entries = Slot1Vm?.FactionHeroSetting?.AvailableEntries;
            if (entries == null) return null;
            var r = new System.Collections.Generic.List<(string, string, string)>();
            for (int i = 0; i < entries.Count; i++) r.Add((entries[i]?.Text, entries[i]?.Icon, entries[i]?.TooltipTitle));
            return r;
        }

        /// <summary>Whether the last PickHero took effect through the dropdown itself. null: no pick was sent, or the hero was
        /// chosen already (the lobby default), when a dropdown that does nothing would look the same.</summary>
        internal static bool? HeroByDropdown;

        /// <summary>The hero slot 1 has chosen (ChosenHeroIdentifiers[0] of the local setup slot), "" if none.</summary>
        internal static string ChosenHero()
        {
            var heroes = Svc.Get<Assets.Code.GameSetupService>()?.LocalSetupSlot?.BattleSetup?.ChosenHeroIdentifiers;
            return heroes != null && heroes.Count > 0 ? heroes[0] ?? "" : "";
        }

        /// <summary>
        /// What clicking a hero in slot 1's commander dropdown does: SelectedEntry and OnEntryChanged (the PickFaction pattern);
        /// if the chosen id is not the wanted one right after, PlayerSlotViewModel.OnFactionHeroChanged(entry) (0x5F1360, maps
        /// the entry index into the scenario's hero list), then GameSetupSlot.ChangeFactionHero(id) (0x6E48F0). The property
        /// change may be asynchronous, so the caller checks the chosen hero a few seconds later; false only when no pick could
        /// be sent (no dropdown, no such entry, an exception). Catches its own exceptions (a throwing UI action would end the
        /// test plan). HeroByDropdown keeps whether the dropdown alone did it, which is all a player has; the calls after it
        /// only let the battle checks go on.
        /// </summary>
        internal static bool PickHero(string id)
        {
            try
            {
                var vm = Slot1Vm;
                var entries = vm?.FactionHeroSetting?.AvailableEntries;
                if (entries == null) { Log?.LogError("[M1Test] no slot 1 hero dropdown captured"); return false; }
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    if (e?.Text != id) continue;
                    Log?.LogInfo($"[M1Test] slot 1 picks hero entry {i} '{e.Text}' (tooltip '{e.TooltipTitle}', initializing {vm._isInitializing}); chosen before '{ChosenHero()}'");
                    bool already = ChosenHero() == id;
                    HeroByDropdown = false;   // also when the dropdown throws
                    vm.FactionHeroSetting.SelectedEntry = e;
                    vm.FactionHeroSetting.OnEntryChanged();
                    if (ChosenHero() == id)
                    {
                        HeroByDropdown = already ? null : true;
                        if (already) Log?.LogInfo("[M1Test] hero chosen already: this pick does not show whether the dropdown works");
                        return true;
                    }
                    Log?.LogInfo($"[M1Test] hero after OnEntryChanged: '{ChosenHero()}'; calling OnFactionHeroChanged");
                    vm.OnFactionHeroChanged(e);
                    if (ChosenHero() == id) return true;
                    Log?.LogInfo($"[M1Test] hero after OnFactionHeroChanged: '{ChosenHero()}'; calling ChangeFactionHero");
                    Svc.Get<Assets.Code.GameSetupService>()?.LocalSetupSlot?.ChangeFactionHero(id);
                    Log?.LogInfo($"[M1Test] hero after ChangeFactionHero: '{ChosenHero()}' (the change may still be pending)");
                    return true;
                }
                Log?.LogError($"[M1Test] slot 1 hero dropdown has no entry '{id}'");
                return false;
            }
            catch (Exception e)
            {
                Log?.LogError("[M1Test] hero pick threw: " + e);
                return false;
            }
        }
    }

    /// <summary>
    /// Logs entry and exit of each step of the skirmish start (Start button to battle setup), so a hang or exception
    /// names the step. Armed by the Start button and disarmed by the test driver once the battle runs.
    /// All targets have a unique RVA in the 6984 and 7037 method maps (7037 RVAs in the comments). LoadingManager.StartSingleplayerScenario and both
    /// SetupCurrentScenario overloads are deliberately NOT traced: they take a by-value Nullable&lt;SceneLighting&gt;
    /// (8 bytes, passed in a register), which Il2CppInterop's hook trampoline reads as a pointer, crashing the game.
    /// </summary>
    internal static class StartTrace
    {
        internal static ManualLogSource Log;
        internal static bool Armed;

        internal static void Install(Harmony h)
        {
            Trace(h, typeof(KingArt.UI.ViewModels.ScenarioSetupViewModel), "StartGame");                   // 00AB4770
            Trace(h, typeof(Assets.Code.GameSetup.GameSetupConfig), "GetBattleSetup",                       // 006DF5B0
                "AssignSchemeToSlot", "CreateOperatorsConfig");                                             // 006DFC30 006E0180
            Trace(h, typeof(global::Code.GameSetup.Multiplayer.MultiplayerGameSetupUtil),
                "AssignModelVariantSchemeToSlot", "ApplyHeroSchemeToSlot");                                 // 00BAB0B0 00BAB4F0
            Trace(h, typeof(KingArt.Application.LoadingManager), "StartSinglePlayerScenarioInternal");     // 00F53400
            Trace(h, typeof(Assets.Code.GameSetupService), "DiscardCurrentGameSetupAsync");                 // 00CF2260
            Trace(h, typeof(BattleSetup), "InitFromBattleSlotsConfig");                                     // 0332BF50
            Trace(h, typeof(BattleSlotConfig), "ApplyTemplate");                                            // 0332F960
        }

        private static void Trace(Harmony h, Type type, params string[] names)
        {
            foreach (string name in names)
            {
                int n = 0;
                foreach (var m in AccessTools.GetDeclaredMethods(type))
                {
                    if (m.Name != name) continue;
                    h.Patch(m, prefix: new HarmonyMethod(typeof(StartTrace), nameof(Enter)),
                        postfix: new HarmonyMethod(typeof(StartTrace), nameof(Leave)),
                        finalizer: new HarmonyMethod(typeof(StartTrace), nameof(Threw)));
                    n++;
                }
                if (n == 0) Log?.LogWarning($"[Trace] {type.Name}.{name} not found");
            }
        }

        private static string Name(System.Reflection.MethodBase m) => m.DeclaringType?.Name + "." + m.Name;

        private static void Enter(System.Reflection.MethodBase __originalMethod)
        {
            if (__originalMethod.Name == "StartGame") Armed = true;
            if (Armed) Log?.LogInfo("[Trace] > " + Name(__originalMethod));
        }

        private static void Leave(System.Reflection.MethodBase __originalMethod)
        {
            if (Armed) Log?.LogInfo("[Trace] < " + Name(__originalMethod));
        }

        private static Exception Threw(System.Reflection.MethodBase __originalMethod, Exception __exception)
        {
            if (__exception != null) Log?.LogError($"[Trace] ! {Name(__originalMethod)} threw {__exception}");
            return __exception;
        }
    }

    /// <summary>Read-only battle checks; call from the main thread while Battle.Instance != null.</summary>
    internal static class BattleProbe
    {
        private static readonly ResourceType[] Res =
            { ResourceType.Requisition, ResourceType.Power, ResourceType.Population, ResourceType.CommandPoints };

        internal static void Log(ManualLogSource log, int maxSlot = 2)
        {
            var battle = Battle.Instance;
            if (battle == null) return;
            var bps = Battle.BattleParticipantSystem;
            var local = bps.LocalBattleSlotId;
            log.LogInfo($"[M1Test] tick {battle.CurrentTick} local slot {(int)local} faction {bps.GetFaction(local)} modes {(int)battle.ScenarioModes} difficulty {battle.GameDifficulty}");
            var rs = Battle.ResourceSystem;
            var ss = Battle.StructureSystem;
            var us = Battle.UnitSystem;
            var ids = new IlList();
            for (int n = 1; n <= maxSlot; n++)
            {
                var sid = (BattleSlotId)n;
                if (!bps.IsBattleSlotIdValid(sid)) continue;
                var slot = bps.GetBattleSlotById(sid);
                var sb = new StringBuilder($"[M1Test] slot {n} {slot.Faction} team {(int)slot.TeamId} human {slot.IsOperatedByHuman()} ai {slot.IsOperatedByAI()} removed {bps.IsBattleSlotRemoved(sid)} |");
                foreach (var t in Res) sb.Append($" {t} {rs.GetResource(sid, t):F0} (+{rs.GetLastNetIncomePerSecond(sid, t):F2}/s)");
                ids.Clear();
                ss.GetHqEntitiesOfBattleSlot(sid, ids);
                sb.Append($" | HQs {ids.Count} | structures:");
                ids.Clear();
                ss.GetBattleSlotStructuresEntityIds(sid, ids);
                for (int i = 0; i < ids.Count; i++)
                {
                    StructureId st = StructureId.Invalid;
                    if (ss.IsStructure(ids[i], out st))
                        sb.Append($" {ss.GetIdentifier(st)}#{ids[i]}({ss.GetCurrentPhase(st)}{(ss.IsHeadquarters(ids[i]) ? ",HQ" : "")})");
                }
                sb.Append(" | units:");
                KingArt.Utils.Collections.Readonly.ReadonlyList<UnitId> units = null;
                if (us.TryGetUnitsForBattleSlot(sid, out units) && units != null)
                    for (int i = 0; i < units.Count; i++)
                    {
                        var u = us.GetUnit(units[i]);
                        if (u != null) sb.Append($" {u.Identifier}#{u.EntityId}");
                    }
                log.LogInfo(sb.ToString());
            }
            var os = Battle.OutcomeSystem;
            if (os != null)
                log.LogInfo($"[M1Test] outcome state {os.CurrentState} ending {os.GameIsEnding} winners {Teams(os._winningTeams)} losers {Teams(os._losingTeams)}");
        }

        private static string Teams(Il2CppSystem.Collections.Generic.List<TeamId> l)
        {
            if (l == null) return "-";
            var sb = new StringBuilder();
            for (int i = 0; i < l.Count; i++) sb.Append((int)l[i]).Append(' ');
            return sb.ToString().Trim();
        }

        internal static int CountUnits(int slot, string identifier) =>
            Battle.UnitSystem?.GetUnitCountForBattleSlotWithIdentifier((BattleSlotId)slot, identifier) ?? -1;
    }

    /// <summary>Observe-only hooks for the match result (both RVAs unique in _method_map_6984.tsv).</summary>
    internal static class OutcomeProbe
    {
        internal static ManualLogSource Log;

        internal static void Install(Harmony h)
        {
            // Assets.Code.Gameplay.GameResultService::IsGameFinished(ref GameFinishedMessage) 00773580, 1 alias. Its only
            // caller is OnUpdate, which passes the same message to HandleGameFinished; that one is inlined there (no
            // direct callers), so a hook on HandleGameFinished never fires.
            h.Patch(AccessTools.Method(typeof(Assets.Code.Gameplay.GameResultService), "IsGameFinished"),
                postfix: new HarmonyMethod(typeof(OutcomeProbe), nameof(IsGameFinishedPostfix)));
            // KingArt.BattleLib.BattlePlan.OutcomeSystem::FinishGame() 03409A80, 1 alias. Skirmish (annihilation) path:
            // CheckOutcomes -> FinishGame (builds the GameFinishedMessage). TriggerVictory is only called by the
            // Domination/Dropzone mode systems, and it takes an Option<Vector2D> struct, so it is not hooked here.
            h.Patch(AccessTools.Method(typeof(OutcomeSystem), "FinishGame"),
                postfix: new HarmonyMethod(typeof(OutcomeProbe), nameof(FinishGamePostfix)));
        }

        private static void FinishGamePostfix(OutcomeSystem __instance)
        {
            try
            {
                Log?.LogInfo($"[M1Test] FinishGame state {__instance.CurrentState} result {__instance._finishedResult} " +
                             $"winners {Teams(__instance._winningTeams)} losers {Teams(__instance._losingTeams)}");
            }
            catch (Exception e) { Log?.LogError("[M1Test] outcome probe: " + e); }
        }

        private static string Teams(Il2CppSystem.Collections.Generic.List<TeamId> l)
        {
            if (l == null) return "-";
            var sb = new StringBuilder();
            for (int i = 0; i < l.Count; i++) sb.Append((int)l[i]).Append(' ');
            return sb.ToString().Trim();
        }

        private static void IsGameFinishedPostfix(bool __result, ref GameFinishedMessage __0)
        {
            if (!__result) return;  // runs every frame
            try
            {
                var message = __0;
                var sb = new StringBuilder();
                var teams = message?.AffectedTeamIds;
                if (teams != null) for (int i = 0; i < teams.Length; i++) sb.Append((int)teams[i]).Append(' ');
                Log?.LogInfo($"[M1Test] GameFinished result {message?.GameFinishedResult} type {message?.GameFinishedType} teams [{sb.ToString().Trim()}] grant progress {message?.ShouldGrantAchievementProgress}");
            }
            catch (Exception e) { Log?.LogError("[M1Test] outcome probe: " + e); }
        }
    }

    /// <summary>
    /// Production at the slot's HQ: logs every option the HQ offers (status, build time, cost) and queues the given
    /// unit ids through Battle.RequestStartProduction, the request the HUD's build buttons send.
    /// </summary>
    internal static class ProductionProbe
    {
        internal static void LogAndQueue(ManualLogSource log, int slot, params string[] queue)
        {
            var hqs = new IlList();
            Battle.StructureSystem.GetHqEntitiesOfBattleSlot((BattleSlotId)slot, hqs);
            if (hqs.Count == 0) { log.LogError($"[M1Test] slot {slot} has no HQ to produce at"); return; }
            LogAndQueueAt(log, slot, hqs[0], queue);
        }

        /// <summary>Same at any production building of the slot.</summary>
        internal static void LogAndQueueAt(ManualLogSource log, int slot, int hq, params string[] queue)
        {
            var battle = Battle.Instance;
            var ps = Battle.ProductionSystem;
            if (battle == null || ps == null) { log.LogError("[M1Test] no battle or production system"); return; }
            KingArt.BattleLib.Production.ProductionProviderId provider = KingArt.BattleLib.Production.ProductionProviderId.Invalid;
            if (!ps.IsProductionProvider(hq, out provider)) { log.LogError($"[M1Test] HQ #{hq} is not a production provider"); return; }
            var options = new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.Production.ProductionOptionId>();
            ps.GetAvailableProductionOptionsFill(provider, options);
            var sb = new StringBuilder($"[M1Test] HQ #{hq} production options ({options.Count}):");
            for (int i = 0; i < options.Count; i++)
            {
                var m = ps.GetProductionOption(options[i]);
                if (m == null) continue;
                sb.Append($" {m.Identifier}({m.Status}, {m.BuildTime:F0}s,");
                var costs = m.BuildCosts;
                if (costs != null)
                    for (int k = 0; k < costs.Count; k++) sb.Append($" {costs[k].TypeOfResource} {costs[k].Amount:F0}");
                sb.Append(')');
            }
            log.LogInfo(sb.ToString());
            foreach (string id in queue)
            {
                KingArt.BattleLib.Production.ProductionOptionId option = KingArt.BattleLib.Production.ProductionOptionId.Invalid;
                if (!ps.TryGetProductionOptionModelId(provider, id, out option))
                {
                    log.LogError($"[M1Test] HQ #{hq} offers no {id}");
                    continue;
                }
                // since build 7153 the simulation refuses a request whose option conditions fail, without a log line of its own
                // (StartProductionAction, 7153 0320C200)
                var m = ps.GetProductionOption(option);
                bool open = m == null || (int)m.ConditionsModelId == -1 || Battle.ConditionSystem.IsConditionValid(m.ConditionsModelId);
                battle.RequestStartProduction(hq, (BattleSlotId)slot, option);
                if (open) log.LogInfo($"[M1Test] queued {id} at HQ #{hq}");
                else log.LogWarning($"[M1Test] requested {id} at HQ #{hq} although its conditions fail: refused since build 7153");
            }
        }
    }

    /// <summary>Release-build debug commands (DebugCommand through the lockstep command handler; executed next tick).</summary>
    internal static class Cheats
    {
        /// <summary>Destroys every structure of the slot (HQ included) -> normal "HQ lost" outcome. Same as the F11 menu entry.</summary>
        internal static void KillAllStructures(int slot) =>
            KingArt.Debugging.GameDebuggingUtils.KillAllStructuresOnABattleSlot((BattleSlotId)slot);

        /// <summary>Same through Battle directly; entityType must be Unit or Structure (anything else throws).</summary>
        internal static void KillAll(EntityType type, int slot) => Battle.Instance?.RequestKillEntitiesForBattleSlot(type, (BattleSlotId)slot);

        /// <summary>DebugCommandType.SimulatePlayerLost -> RemovePlayerFromBattleAction (skips the HQ condition).</summary>
        internal static void PlayerLost(int slot) => Battle.Instance?.RequestPlayerLost((BattleSlotId)slot);

        /// <summary>Adds to the local player's resource (AddResourceAction for the command's operator).</summary>
        internal static void AddResource(ResourceType type, float amount) => Battle.Instance?.RequestAddResource(type, amount);

        /// <summary>After the result screen: back to the main menu so the next test match can start in the same session.</summary>
        internal static void BackToMainMenu() =>
            Svc.Get<KingArt.Application.ILoadingManager>()?.BackToMainMenu("MainMenu", new Il2CppReferenceArray<KingArt.Ui.Public.States.IStatePayload>(0));
    }
}
