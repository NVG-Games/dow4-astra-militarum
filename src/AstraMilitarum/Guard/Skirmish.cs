using System;
using Assets.Code.GameSetup;
using HarmonyLib;
using Il2CppInterop.Runtime;
using KingArt.BattleLib;
using KingArt.BattleLib.BattlePlan;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Data;
using KingArt.BattleLib.Factions;
using KingArt.BattleLib.Production;
using KingArt.BattleLib.Upgrades;
using Rotorz.Games.Reflection;
using F = KingArt.BattleLib.Config.Faction;
using StratagemActor = KingArt.BattleLib.Actors.Stratagem.StratagemActor;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Single-player skirmish as the Imperial Guard (milestone M1). Installed only in IG mode. The lobby and match
    /// hooks act only on skirmish scenarios, so single-player campaign and Crusade keep their vanilla behaviour.
    /// Online play is refused in IG mode, with a message to the player: multiplayer lobbies, quick match, parties,
    /// Last Stand (an online lobby even when played alone) and co-op campaign. The one exception is M5's experiment, off by
    /// default: private lobbies (PrivateLobbies), with the same lobby and match hooks.
    /// Findings behind each hook (builds 6984 and 7037, checked in the game binary) are in the research notes
    /// m1-slots/start/blockers and m1-results; RVAs in comments are build 7037.
    /// Never hook a method that takes or returns a struct of 1, 2, 4 or 8 bytes by value (Nullable&lt;enum&gt;, small
    /// structs): Il2CppInterop's hook trampoline reads such a value as a pointer and the game crashes.
    /// </summary>
    internal static class Skirmish
    {
        private const int ScenarioSkirmish = 8, ScenarioMultiplayer = 2, ScenarioCampaign = 4, ScenarioLastStand = 32;
        private const string SkirmishTemplate = "SkirmishBattleslot";

        /// <summary>A skirmish match with an IG slot is starting or running: no results, no progression.</summary>
        internal static bool IgMatchRunning;

        private static Assets.Code.GameSetupService _gss;
        /// <summary>The game's setup service, once a lobby or a skirmish setup has been shown.</summary>
        internal static Assets.Code.GameSetupService Setups => _gss;

        /// <summary>The setups whose player slots may take the Guard: skirmish (0), and a private lobby (1) while PrivateLobbies allows it.</summary>
        private static bool GuardSetup(GameSetupConfig s) => (int)s.SetupType == 0 || ((int)s.SetupType == 1 && PrivateLobbies.Allowed);

        /// <summary>Online guards first: if they cannot be installed, nothing else is (the caller then skips the content).</summary>
        internal static void Install(Harmony h)
        {
            h.PatchAll(typeof(Online));
            Plugin.Logger.LogInfo("Online play refused in Imperial Guard mode (lobbies, quick match, parties, invites)");
            h.PatchAll(typeof(Skirmish));
            h.PatchAll(typeof(SpawnHq));
            Plugin.Logger.LogInfo("Imperial Guard skirmish hooks installed");
        }

        // ---- helpers -----------------------------------------------------------------------------------------

        private const int MissionDropzone = 2, MissionProtect = 4;  // "Maelstrom", "Defence"

        /// <summary>The skirmish maps the Guard can play: not campaign or Last Stand. M2.7: Maelstrom maps once the Guard's drop config
        /// registered, and two Defence maps, each kind with its own switch. Depends on the scenario and on flags that are final when Inject
        /// ends, never on the slot or who plays it: the dropdown and the pick each read the list, and an entry must have the same index in
        /// both.</summary>
        internal static bool Eligible(ScenarioConfig sc)
        {
            if (sc == null) return false;
            int type = (int)sc.ScenarioType;
            if ((type & (ScenarioCampaign | ScenarioLastStand)) != 0) return false;
            // only maps players can pick: not hidden (No) and not Development test maps. Every player slot of these maps
            // has a Space Marine HQ start and placement in its base template, which the Guard HQ is placed on.
            if (sc.ShowInMenu == ScenarioShowMenu.No || sc.ShowInMenu == ScenarioShowMenu.Development) return false;
            int mission = (int)sc.MissionType;
            // Defence maps are single player only (type 9); every other menu map has the multiplayer bit, too
            if (mission == MissionProtect)
                return (type & ScenarioSkirmish) != 0 && IgContent.DefenceMapsOn && IgContent.DefenceMaps.Contains(sc.Identifier ?? "");
            if ((type & (ScenarioSkirmish | ScenarioMultiplayer)) != (ScenarioSkirmish | ScenarioMultiplayer)) return false;
            return mission != MissionDropzone || (IgContent.MaelstromOn && IgContent.DropzoneReady);
        }

        private static bool PlayerSlot(BattleSlotConfig c) =>
            c != null && c.TemplateIdentifier == SkirmishTemplate && c.TryCast<MultiplayerBattleSlotConfig>() != null;

        private static GameSetupConfig CurrentSkirmishSetup()
        {
            var setup = _gss?.CurrentSetup;
            return setup != null && GuardSetup(setup) && Eligible(setup.Scenario) ? setup : null;
        }

        private static bool IsSkirmishPlayerSlot(BattleSlotConfig c)
        {
            if (!PlayerSlot(c)) return false;
            var setup = CurrentSkirmishSetup();
            if (setup == null) return false;
            var slots = setup.SetupSlots;
            for (int i = 0; i < slots.Count; i++)
                if (slots[i]?.DefaultConfig != null && slots[i].DefaultConfig.Pointer == c.Pointer) return true;
            return false;
        }

        /// <summary>Why a computer player in this slot cannot take the Guard; null: it can, or a human sits here (M3). Never online (M5).</summary>
        private static Notice.Text AiRefusal(GameSetupSlot s) => !s.IsOccupiedByAI ? null : (int)s.SetupType == 0 ? IgContent.AiRefusal : Notice.NoGuardAiOnline;

        /// <summary>Why the slots that chose the Guard keep this setup from starting; null: they do not.</summary>
        internal static Notice.Text GuardSlotRefusal(GameSetupConfig setup)
        {
            var slots = setup.SetupSlots;
            for (int i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                if (s?.BattleSetup == null || s.BattleSetup.ChosenFaction != F.ImperialGuard) continue;
                var no = Refusal(s, setup.Scenario);
                if (no != null) return no;
            }
            return null;
        }

        /// <summary>Why a slot that chose the Guard cannot start on this map; null: it can.</summary>
        private static Notice.Text Refusal(GameSetupSlot s, ScenarioConfig sc)
        {
            var no = AiRefusal(s);
            if (no != null) return no;
            // before Eligible, which turns such a map down for the same reason but could not name it. Not with the switch off: nothing failed then
            if (sc != null && sc.SelectedGameMode == GameMode.Dropzone && IgContent.MaelstromOn && !IgContent.DropzoneReady) return Notice.NoGuardMaelstrom;
            return Eligible(sc) ? null : Notice.NoGuardOnThisMap;
        }

        // ---- lobby -------------------------------------------------------------------------------------------

        /// <summary>Heroes for the Guard on skirmish maps (no map lists an ImperialGuard key): IgContent.LobbyHeroes (M2.4:
        /// with the Lord Commissar last when he loaded). Added once per cached ScenarioConfig. The Guard texts go in first
        /// (EnsureApplied): the picker localizes the hero names when it builds its entries.</summary>
        [HarmonyPatch(typeof(GameSetupConfig), nameof(GameSetupConfig.RefreshSetupSlots))]
        [HarmonyPostfix]
        private static void RefreshSetupSlotsPostfix(GameSetupConfig __instance)
        {
            try
            {
                _gss ??= __instance.GameSetupService;
                if (!IgContent.Injected || !GuardSetup(__instance) || !Eligible(__instance.Scenario)) return;
                IgText.EnsureApplied();  // never throws; quiet when every key is there
                var heroes = __instance.Scenario.FactionsAvailableHeroes;
                if (heroes == null || heroes.ContainsKey(F.ImperialGuard)) return;
                var list = new Il2CppSystem.Collections.Generic.List<string>();
                foreach (var id in IgContent.LobbyHeroes) list.Add(id);
                heroes.Add(F.ImperialGuard, list);
            }
            catch (Exception e) { Plugin.Logger.LogError("RefreshSetupSlots: " + e); }
        }

        /// <summary>The faction dropdown of a skirmish player slot lists the Guard (last, as mask bit 32 would).</summary>
        [HarmonyPatch(typeof(BattleSlotConfig), nameof(BattleSlotConfig.GetAvailableFactionsAsList))]
        [HarmonyPostfix]
        private static void AvailableFactionsPostfix(BattleSlotConfig __instance, Il2CppSystem.Collections.Generic.List<F> __result)
        {
            try
            {
                if (!IgContent.Injected || __result == null || __result.Contains(F.ImperialGuard)) return;
                if (IsSkirmishPlayerSlot(__instance)) __result.Add(F.ImperialGuard);
            }
            catch (Exception e) { Plugin.Logger.LogError("GetAvailableFactionsAsList: " + e); }
        }

        /// <summary>Refuses the Guard to a computer player when it cannot play it (AiRefusal), and says why.</summary>
        [HarmonyPatch(typeof(GameSetupSlot), nameof(GameSetupSlot.SwitchFaction))]
        [HarmonyPrefix]
        private static bool SwitchFactionPrefix(GameSetupSlot __instance, F __0)
        {
            try
            {
                if (__0 != F.ImperialGuard || CurrentSkirmishSetup() == null) return true;
                var no = AiRefusal(__instance);
                if (no != null)
                {
                    Plugin.Logger.LogInfo("Faction refused: " + no.BodyEn);
                    Notice.Show(no);
                    return false;
                }
                if (!IsSkirmishPlayerSlot(__instance.DefaultConfig))
                {
                    Plugin.Logger.LogInfo("The Imperial Guard is not offered for this slot");
                    return false;
                }
                // the Guard's hero list is built after this prefix: its names must be in the text table (M2.4)
                IgText.EnsureApplied();  // never throws
            }
            catch (Exception e) { Plugin.Logger.LogError("SwitchFaction: " + e); }
            return true;
        }

        private static Notice.Text _gateShown;

        /// <summary>
        /// Start gate: a computer player needs its data (M3), Dropzone ("Maelstrom") needs the Guard drop configuration, and only
        /// eligible skirmish maps are prepared (Refusal). The footer's start (MenuFooterViewModel.FullSizeStart 00A89C90) runs only
        /// when this returns true. The reason is display text: the game localizes its own before returning it, and the
        /// session bar shows it as given (SessionStateModuleViewModel.RefreshSessionState 00AB9A10), so it is written in
        /// the game's language. The player also gets a popup once, when the refusal begins.
        /// </summary>
        [HarmonyPatch(typeof(Assets.Code.GameSetupService), nameof(Assets.Code.GameSetupService.IsReadyToStartGame))]
        [HarmonyPostfix]
        private static void IsReadyPostfix(Assets.Code.GameSetupService __instance, ref bool __result, ref string __0)
        {
            try
            {
                Notice.Text refusal = null;
                var setup = __instance.CurrentSetup;
                if (setup != null && (int)setup.SetupType == 0) refusal = GuardSlotRefusal(setup);
                else if (setup != null && (int)setup.SetupType == 1 && PrivateLobbies.Allowed) refusal = PrivateLobbies.Refusal(__instance, setup);   // M5
                if (refusal != null)
                {
                    __result = false;
                    __0 = Notice.Russian ? refusal.BodyRu : refusal.BodyEn;
                }
                if (refusal != _gateShown)
                {
                    _gateShown = refusal;
                    if (refusal != null)
                    {
                        Plugin.Logger.LogInfo("Start refused: " + refusal.BodyEn);
                        Notice.Show(refusal);
                    }
                }
            }
            catch (Exception e) { Plugin.Logger.LogError("IsReadyToStartGame: " + e); }
        }

        /// <summary>
        /// Lets the Guard player build its units: the SkirmishBattleslot template lists the vanilla IG units as Hidden.
        /// Edits the ProductionWhitelist of the IG slot's config in the match's ScenarioConfig. Called from the
        /// Game.StartLocal prefix (7037 039596B0), which every single-player start reaches (lobby, restart, save load)
        /// after LoadingManager.SetupCurrentScenario has applied the slot templates, and before the Battle constructor
        /// builds the production whitelists from these configs (AbstractProductionSystem ctor reads
        /// BattleSlotConfigs[slot.Id].ProductionWhitelist). StartLocal receives LoadingManager._currentScenarioConfig,
        /// the object the battle reads. ApplyTemplate deserializes the template file anew for every slot, so the list
        /// edited here belongs to this config only; the next lobby or save load re-templates it.
        /// (LoadingManager.SetupCurrentScenario itself cannot be hooked: it takes a by-value Nullable&lt;SceneLighting&gt;.)
        /// stratagemsListed is false when an M2.3 stratagem whitelist edit failed; that slot's other edits still run.
        /// </summary>
        private static int EnableGuardUnits(ScenarioConfig scenario, BattleSetup setup, out bool stratagemsListed)
        {
            stratagemsListed = true;
            var configs = scenario.BattleSlotsConfig?.BattleSlotConfigs?.Cast<Il2CppSystem.Collections.Generic.List<BattleSlotConfig>>();
            if (configs == null) return 0;
            int edited = 0;
            var slots = setup.Slots;
            for (int i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                if (s == null || s.ChosenFaction != F.ImperialGuard) continue;
                for (int k = 0; k < configs.Count; k++)
                {
                    var c = configs[k];
                    if (c == null || c.BattleSlotId != s.BattleSlotId || c.TemplateIdentifier != SkirmishTemplate) continue;
                    if (c.ProductionWhitelist == null) continue;
                    MakeVisible(c.ProductionWhitelist);
                    MakeConstructionsVisible(c.ConstructionWhitelist);
                    MakeResearchVisible(c.ResearchWhitelist, (int)s.BattleSlotId);
                    // both false in the 6968 template; true would drop the tier gates (no conditions model is built)
                    Plugin.Logger.LogInfo($"Slot {(int)s.BattleSlotId}: IgnoreConditionsForResearch {c.IgnoreConditionsForResearch}, " +
                                          $"IgnoreResearchConditionsForConstruction {c.IgnoreResearchConditionsForConstruction}");
                    EnsureUpgrades(c.UpgradesWhitelist, (int)s.BattleSlotId);
                    // M2.3 on its own: a failure here must not skip the slot count, the arming decision or the M2.1 switch
                    try { MakeStratagemsVisible(c, (int)s.BattleSlotId); }
                    catch (Exception e)
                    {
                        stratagemsListed = false;
                        Plugin.Logger.LogError($"Guard stratagem whitelist (slot {(int)s.BattleSlotId}) could not be edited; no Guard stratagems this match: " + e);
                    }
                    edited++;
                    // M2.6 (D17), on its own like the stratagems: a throw costs only the Tank Commander as a second hero
                    try { SecondHero(s); }
                    catch (Exception e) { Plugin.Logger.LogError($"Tank Commander (M2.6, slot {(int)s.BattleSlotId}): hero list not edited: " + e); }
                }
            }
            return edited;
        }

        /// <summary>
        /// M2.6 H2: the Tank Commander becomes the slot's second registered hero (HeroSystem.RegisterFactionHeroes registers every id
        /// of this list, limit 1 each [V 008465A0, 00846B10], with no unit lookup), in the StartLocal prefix, before the Battle
        /// constructor. Never replaces or nulls the list (a null list throws in RegisterFactionHeroes); "Heroes: None" keeps the
        /// lobby hero in it, so the id is appended and the hidden IsHeroUnspawned card stays hidden. Restarts reach here too:
        /// Contains dedupes. Under H3 an id left over from an H2 session is removed [I].
        /// </summary>
        private static void SecondHero(BattleSetup.Slot s)
        {
            var chosen = s.ChosenHeroIdentifiers;
            if (chosen == null) return;
            bool listed = chosen.Contains(IgContent.TankCommander);
            if (IgContent.TankCommanderReady && IgContent.TankCommanderIsHero) { if (chosen.Count > 0 && !listed) chosen.Add(IgContent.TankCommander); }
            else if (listed) chosen.Remove(IgContent.TankCommander);
            var ids = new System.Collections.Generic.List<string>();
            for (int i = 0; i < chosen.Count; i++) ids.Add(chosen[i]);
            Plugin.Logger.LogInfo($"Slot {(int)s.BattleSlotId}: heroes [{string.Join(", ", ids)}]");
        }

        /// <summary>
        /// Construction options missing from the whitelist would still be Visible, but each logs a warning
        /// (ConstructionSystem.InitializeConstructionOptions, 7087 0323A7C0); list them explicitly.
        /// </summary>
        private static void MakeConstructionsVisible(Il2CppSystem.Collections.Generic.List<ConstructionWhitelistEntry> list)
        {
            if (list == null) return;
            foreach (var id in IgContent.Constructions)
            {
                bool found = false;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i]?.Identifier != id) continue;
                    list[i].Status = ConstructionOptionModel.ConstructionOptionStatus.Visible;
                    found = true;
                }
                if (!found) list.Add(new ConstructionWhitelistEntry(id, ConstructionOptionModel.ConstructionOptionStatus.Visible));
            }
        }

        /// <summary>
        /// A non-empty upgrades whitelist is the exact set of upgrades the slot gets, whatever their faction
        /// (UpgradeSystem.InitializeUpgradeOptions, 7087 0335FCF0). The Enginseer's pre-installed repair must be in it.
        /// An empty list means "every upgrade of the slot's faction" and must stay empty.
        /// </summary>
        private static void EnsureUpgrades(Il2CppSystem.Collections.Generic.List<UpgradesWhitelistEntry> list, int slot)
        {
            if (list == null || list.Count == 0) return;
            foreach (var id in IgContent.Upgrades)
            {
                bool found = false;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i]?.Identifier != id) continue;
                    found = true;
                    if (list[i].Status != UpgradeOptionModel.UpgradeOptionStatus.Visible)
                    {
                        list[i].Status = UpgradeOptionModel.UpgradeOptionStatus.Visible;
                        Plugin.Logger.LogInfo($"Upgrade {id} made available for slot {slot}");
                    }
                }
                if (found) continue;
                list.Add(new UpgradesWhitelistEntry(id, UpgradeOptionModel.UpgradeOptionStatus.Visible));
                Plugin.Logger.LogInfo($"Upgrade {id} added to the whitelist of slot {slot}");
            }
        }

        /// <summary>
        /// Research missing from the whitelist is Hidden (ResearchSystem.InitializeResearchOptions, 7087 0369AEC0): the HUD
        /// skips it and CanBeResearched refuses it. The list is read once, in the Battle constructor, like the production
        /// list. Other slots get Hidden models for the Guard research, as for vanilla's ~100 unlisted items.
        /// </summary>
        private static void MakeResearchVisible(Il2CppSystem.Collections.Generic.List<ResearchWhitelistEntry> list, int slot)
        {
            if (list == null) { Plugin.Logger.LogError($"Slot {slot} has no research whitelist; Guard research stays hidden"); return; }
            int before = list.Count, added = 0;
            foreach (var id in IgContent.Research)
            {
                bool found = false;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i]?.Identifier != id) continue;
                    list[i].Status = KingArt.BattleLib.Research.ResearchOptionModel.ResearchOptionStatus.Visible;
                    found = true;
                }
                if (found) continue;
                list.Add(new ResearchWhitelistEntry(id, KingArt.BattleLib.Research.ResearchOptionModel.ResearchOptionStatus.Visible));  // a class: generic Add is safe
                added++;
            }
            Plugin.Logger.LogInfo($"Research whitelist of slot {slot}: {before} entries (6968 template: 87), {added} Guard entries added");
        }

        /// <summary>
        /// A slot registers a member of its faction's collection Hidden unless its stratagem whitelist lists it
        /// (RegisterStratagemToBattleSlot 0346D7A7, with a "No Whitelist entry found" warning); the HUD shows Visible ones
        /// only. BattleSlot..ctor (03169980) keeps this list object, so the edit is in time. The other hero's entry is
        /// harmless: the hero filter skips that member before the whitelist is read (0346D6FA).
        /// </summary>
        private static void MakeStratagemsVisible(BattleSlotConfig c, int slot)
        {
            if (IgContent.Stratagems.Count == 0) return;
            var list = c.StratagemWhitelist;
            if (list == null)
            {
                list = new Il2CppSystem.Collections.Generic.List<StratagemWhitelistEntry>();
                c.StratagemWhitelist = list;
            }
            int before = list.Count, added = 0;
            foreach (var id in IgContent.Stratagems)
            {
                bool found = false;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i]?.Identifier != id) continue;
                    list[i].Status = StratagemActor.StratagemLockStatus.Visible;
                    found = true;
                }
                if (found) continue;
                list.Add(new StratagemWhitelistEntry(id, StratagemActor.StratagemLockStatus.Visible));  // a class: generic Add is safe
                added++;
            }
            if (!c.EnableStratagems)
            {
                c.EnableStratagems = true;
                Plugin.Logger.LogInfo($"Slot {slot}: stratagems were disabled; enabled for the Guard");
            }
            Plugin.Logger.LogInfo($"Stratagem whitelist of slot {slot}: {before} entries (6968 template: 21), {added} Guard entries added");
        }

        private static void MakeVisible(Il2CppSystem.Collections.Generic.List<ProductionWhitelistEntry> list)
        {
            if (list == null) return;
            foreach (var id in IgContent.Buildable)
            {
                bool found = false;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i]?.Identifier != id) continue;
                    list[i].Status = ProductionOptionModel.ProductionOptionStatus.Visible;
                    found = true;
                }
                if (!found) list.Add(new ProductionWhitelistEntry(id, ProductionOptionModel.ProductionOptionStatus.Visible));
            }
        }

        // ---- match start -------------------------------------------------------------------------------------

        /// <summary>
        /// Every single-player battle start (lobby, restart, save load; campaign and Crusade too) passes here before the
        /// battle systems are built. For a skirmish scenario with an IG slot: mark the match and enable the Guard units.
        /// Decided from the call's own arguments, so restarts and save loads are covered. Matches of a private lobby (StartClient, M5) and
        /// replays (Replays below, M3) do the same. M2.3: the Guard stratagem collection is armed only for a Guard
        /// skirmish whose slot was edited, and disarmed at every other start.
        /// M2.5: the Guard reserve (rsv_imp_main, handed out by faction at tick 0) the same way: IgContent.ArmReserve.
        /// M3: the Guard rows in the plot lists, only when a computer player has the Guard: IgContent.ArmAi.
        /// M2.7: the Guard's paint scheme the same way: IgContent.GuardScheme.
        /// </summary>
        [HarmonyPatch(typeof(KingArt.GameLib.Game), nameof(KingArt.GameLib.Game.StartLocal))]
        [HarmonyPrefix]
        private static void StartLocalPrefix(ScenarioConfig __0, BattlePlanConfig __2, BattleSetup __3) => ArmMatch(__0, __2, __3, "StartLocal");

        /// <summary>
        /// M3: a replay is a new run of the simulation from the recorded setup, commands and seed, so it needs the same arming as the
        /// match: without it the Guard slot has no units, stratagems or command points, and GetUnitRatingPrefix is off, so any computer
        /// player ends the replay with the error popup. It also disarms what a Guard match left on before the replay of another match.
        /// Reached only through LoadServerReplay (test plan m3; the game has no menu entry for local replays). Patched on its own
        /// (Plugin.Load): without it only Guard replays do not work.
        /// </summary>
        internal static class Replays
        {
            /// <summary>Game.StartReplay 03964790 (7153), 1 alias: classes, an array, int, bool; the first four arguments are StartLocal's.</summary>
            [HarmonyPatch(typeof(KingArt.GameLib.Game), nameof(KingArt.GameLib.Game.StartReplay))]
            [HarmonyPrefix]
            private static void StartReplayPrefix(ScenarioConfig __0, BattlePlanConfig __2, BattleSetup __3) => ArmMatch(__0, __2, __3, "StartReplay");
        }

        /// <summary>A computer player? The slot's AIType alone does not say so: the lobby leaves AIType.Skirmish on the human's own slot
        /// (GetBattleSetup 006E0D30 hands the slots out as the map has them) and names the players in OperatorsConfig (StartGame 00AB82C0),
        /// which saves and replays keep. A direct start has no operators yet; the game then makes them from the AIType
        /// (ServiceGame.CreateOperatorsConfig 00F67CD0).</summary>
        private static bool IsComputer(BattleSetup setup, BattleSetup.Slot slot)
        {
            const KingArt.BattleLib.Config.OperatorConfigs.AIType skirmish = KingArt.BattleLib.Config.OperatorConfigs.AIType.Skirmish;
            var operators = setup.OperatorsConfig?.Operators;
            if (operators == null || operators.Count == 0) return slot.AIType == skirmish;
            for (int i = 0; i < operators.Count; i++)
                if (operators[i] != null && operators[i].BattleSlotId == slot.BattleSlotId)
                    return operators[i].TryCast<KingArt.BattleLib.Config.OperatorConfigs.AIOperatorConfig>()?.AIType == skirmish;
            return false;
        }

        /// <summary>The body of both start prefixes. how names the caller for the log.</summary>
        private static void ArmMatch(ScenarioConfig scenario, BattlePlanConfig plan, BattleSetup setup, string how)
        {
            try
            {
                IgMatchRunning = false;
                IgContent.ArmAi(false);          // M3: the plot rows; never throws
                IgContent.Shared.Apply(false);
                IgContent.ArmStratagems(false);  // before any return: campaign, Crusade and other starts get no Guard stratagem
                IgContent.ArmReserve(false, scenario?.Identifier ?? "?");   // the same for the reserve; logged per start (never throws)
                IgContent.GuardScheme.Apply(false, how);   // M2.7: the same for the paint scheme (never throws)
                IgHud.ContextMenu = null;        // test reference: never read the previous battle's HUD
                if (!IgContent.Injected || scenario == null || setup == null) return;
                int type = (int)scenario.ScenarioType;
                if ((type & ScenarioSkirmish) == 0 || (type & (ScenarioCampaign | ScenarioLastStand)) != 0) return;
                var slots = setup.Slots;
                string players = "";
                bool anyAi = false;
                for (int i = 0; i < slots.Count; i++)
                {
                    if (slots[i]?.ChosenFaction != F.ImperialGuard) continue;
                    IgMatchRunning = true;
                    bool ai = IsComputer(setup, slots[i]);
                    anyAi |= ai;
                    // HeroSystem.RegisterFactionHeroes throws on a null list; the lobby never leaves one, a direct start could
                    if (slots[i].ChosenHeroIdentifiers == null) slots[i].ChosenHeroIdentifiers = new Il2CppSystem.Collections.Generic.List<string>();
                    // HeroSystem.RegisterFactionHeroes registers exactly these as the slot's buildable heroes
                    var chosen = slots[i].ChosenHeroIdentifiers;
                    players += $" slot {(int)slots[i].BattleSlotId} {(ai ? "AI " + slots[i].AIDifficulty : "human")}, team {(int)slots[i].ChosenTeam}, hero {(chosen != null && chosen.Count > 0 ? chosen[0] : "none")};";
                }
                if (!IgMatchRunning) return;
                // the mod's names, in the language of this match; first, so a failing whitelist edit cannot skip it
                IgText.Apply();  // never throws
                IgContent.CheckUiTextsOnce();   // M2.7: the texts of our objects, once per session (never throws)
                // M2.7: before the whitelist edits, which can fail as a whole: neither depends on them (both never throw)
                IgContent.GuardScheme.Apply(true, how);
                IgContent.WireDropzone(scenario, plan);
                int edited = EnableGuardUnits(scenario, setup, out bool listed);
                IgContent.ArmReserve(edited > 0, scenario.Identifier);   // M2.5: the landing pad's reserve, for an edited Guard slot only
                // only when a Guard slot's whitelists were edited, its stratagem list included (else the members would
                // register Hidden, with the game's "No Whitelist entry found" warnings)
                IgContent.ArmStratagems(edited > 0 && listed);
                IgContent.Shared.Apply(true);
                if (anyAi && !IgContent.AiReady) Plugin.Logger.LogError("Imperial Guard: a computer player has the Guard, but its data is not there (an old save?); it will not build an army");
                IgContent.ArmAi(anyAi && edited > 0);   // M3, last: Guard rows in the plot lists, only while a computer player has the Guard
                Plugin.Logger.LogInfo($"Imperial Guard {(how == "StartClient" ? "private match starting" : how == "StartReplay" ? "skirmish replay" : "skirmish starting")}: {scenario.Identifier}, Guard units enabled for {edited} slot(s);{players}");
            }
            catch (Exception e) { Plugin.Logger.LogError($"Game.{how}: " + e); }
        }

        [HarmonyPatch(typeof(KingArt.Application.ServiceGame), nameof(KingArt.Application.ServiceGame.StartClient))]
        [HarmonyPrefix]
        private static void StartClientPrefix(ScenarioConfig __0, BattlePlanConfig __2, BattleSetup __3)
        {
            // multiplayer, Last Stand and co-op never call StartLocal. In a private lobby every player has the mod and gets the same edits, whoever
            // plays the Guard
            if (PrivateLobbies.Allowed) { ArmMatch(__0, __2, __3, "StartClient"); return; }
            IgMatchRunning = false;
            IgContent.ArmAi(false);          // M3, never throws
            IgContent.Shared.Apply(false);
            IgContent.ArmStratagems(false);  // never throws
            IgContent.ArmReserve(false);     // never throws
            IgContent.GuardScheme.Apply(false, "StartClient");   // M2.7, never throws
            IgHud.ContextMenu = null;
        }

        /// <summary>
        /// The HQ: skirmish spawns it only from the base template, which lists one HQ per vanilla faction. For a Guard
        /// slot the IG HQ is appended for the duration of the call, placed like the Space Marine HQ of the same plot.
        /// </summary>
        [HarmonyPatch(typeof(BaseTemplate), nameof(BaseTemplate.SpawnStartingStructure))]
        internal static class SpawnHq
        {
            /// <summary>
            /// For a Guard slot, appends the Guard counterpart of the plot's Space Marine starting structure for that slot
            /// (IgContent.StartingStructures: the HQ, the starting Tarantulas), placed on the Space Marine placement row.
            /// The vanilla call then spawns the first start entry of the slot that matches the slot's faction, i.e. ours,
            /// in its last phase. A plot holds at most one Space Marine entry per slot (checked in all base templates).
            /// </summary>
            private static void Prefix(BaseTemplatePlot __0, BattleSlotId __1, F __2, out (int starts, int rows, string id) __state)
            {
                __state = (-1, -1, null);
                try
                {
                    if (__2 != F.ImperialGuard || !IgContent.Injected || __0 == null) return;
                    var starts = __0.StartingStructures;
                    var rows = __0.StructureLegalResults;
                    if (starts == null || rows == null) return;
                    foreach (var (spm, guard, rotation) in IgContent.StartingStructures)
                    {
                        bool has = false;
                        for (int i = 0; i < starts.Count && !has; i++)
                            has = starts[i] != null && starts[i].BattleSlotId == __1 && starts[i].StructureIdentifier == spm;
                        if (!has) continue;
                        PlotStructureLegalResult spmRow = null;
                        for (int i = 0; i < rows.Count && spmRow == null; i++)
                            if (rows[i]?.StructureIdentifier == spm) spmRow = rows[i];
                        if (spmRow == null)
                        {
                            // vanilla spawns nothing from such a plot either (another plot of the slot has the placement);
                            // never invent a position
                            Plugin.Logger.LogInfo($"Imperial Guard {guard} for slot {(int)__1}: plot {__0.Identifier} has no {spm} placement, skipped");
                            continue;
                        }
                        __state = (starts.Count, rows.Count, guard);
                        // Both element types are non-blittable structs. The interop's generic List<T>.Add passes such a
                        // value as its boxed object pointer without unboxing, so the native list would store the object
                        // header instead of the value. The non-generic IList.Add takes the box and unboxes it natively
                        // (with a type check; 7037 024BD6E0 / 024CFB10).
                        starts.System_Collections_IList_Add(new BaseTemplateStartingStructure(__1, guard));
                        rows.System_Collections_IList_Add(new PlotStructureLegalResult(guard, true, spmRow.IsInsidePlot, spmRow.Position, spmRow.Rotation + rotation));
                        var start = starts[starts.Count - 1];
                        var row = rows[rows.Count - 1];
                        if (start.BattleSlotId != __1 || start.StructureIdentifier != guard || row.StructureIdentifier != guard)
                        {
                            Plugin.Logger.LogError($"Imperial Guard {guard} for slot {(int)__1}: the plot entries did not read back correctly; not spawned");
                            RemoveAdded(__0, __state);
                            __state = (-1, -1, null);
                        }
                        return;  // one structure per plot and slot
                    }
                }
                catch (Exception e)
                {
                    // never let the game see half an edit: undo whatever was appended before the failure
                    if (__state.starts >= 0)
                    {
                        RemoveAdded(__0, __state);
                        __state = (-1, -1, null);
                    }
                    Plugin.Logger.LogError("SpawnStartingStructure (prefix): " + e);
                }
            }

            private static void Postfix(BaseTemplatePlot __0, BattleSlotId __1, F __2, bool __result, int __3, (int starts, int rows, string id) __state)
            {
                if (__state.starts < 0) return;
                Plugin.Logger.LogInfo($"Imperial Guard {__state.id} for slot {(int)__1}: spawned {__result}, entity {__3}");
                RemoveAdded(__0, __state);
            }

            private static Exception Finalizer(Exception __exception, BaseTemplatePlot __0, (int starts, int rows, string id) __state)
            {
                if (__exception != null && __state.starts >= 0) RemoveAdded(__0, __state);
                return __exception;
            }

            // not "Cleanup": Harmony calls a patch class method of that name after patching, with null arguments
            private static void RemoveAdded(BaseTemplatePlot plot, (int starts, int rows, string id) state)
            {
                try
                {
                    var starts = plot.StartingStructures;
                    var rows = plot.StructureLegalResults;
                    if (starts.Count > state.starts) starts.RemoveRange(state.starts, starts.Count - state.starts);
                    if (rows.Count > state.rows) rows.RemoveRange(state.rows, rows.Count - state.rows);
                }
                catch (Exception e) { Plugin.Logger.LogError("SpawnStartingStructure (cleanup): " + e); }
            }
        }

        /// <summary>Starting squads: Cadians plus Shock Troops, deterministic (vanilla tags would give one of them at random).
        /// With the M2.3 wargear these are the squad clones, which have no spawnlord tags: the tag search cannot return
        /// them, so they are added when the filtered result is empty.</summary>
        [HarmonyPatch(typeof(KingArt.BattleLib.Util.SpawnLordUtil), nameof(KingArt.BattleLib.Util.SpawnLordUtil.FindAvailableUnits),
            typeof(int), typeof(Il2CppSystem.Collections.Generic.List<TypeReference>), typeof(F))]
        [HarmonyPostfix]
        private static void FindAvailableUnitsPostfix(Il2CppSystem.Collections.Generic.List<TypeReference> __1, F __2,
            Il2CppSystem.Collections.Generic.List<UnitSimulationData> __result)
        {
            try
            {
                if (!IgMatchRunning || __2 != F.ImperialGuard || __1 == null || __1.Count != 1 || __result == null) return;
                string tag = __1[0]?.classRef ?? "";
                int comma = tag.IndexOf(',');
                if (comma >= 0) tag = tag.Substring(0, comma);
                if (tag.EndsWith("+Set_StarterUnits"))
                {
                    for (int i = __result.Count - 1; i >= 0; i--)
                        if (__result[i]?.Identifier != IgContent.Cadians) __result.RemoveAt(i);
                    UnitSimulationData cadians = null;
                    if (__result.Count == 0 && AbstractSimulationData<UnitSimulationData>.TryGetEntry(IgContent.Cadians, out cadians) && cadians != null)
                        __result.Add(cadians);
                }
                else if (tag.EndsWith("+Set_AdditionalStarterUnit"))
                {
                    for (int i = __result.Count - 1; i >= 0; i--)
                        if (__result[i]?.Identifier != IgContent.ShockTroops) __result.RemoveAt(i);
                    UnitSimulationData shock = null;
                    if (__result.Count == 0 && AbstractSimulationData<UnitSimulationData>.TryGetEntry(IgContent.ShockTroops, out shock) && shock != null)
                        __result.Add(shock);
                }
                else if (tag.EndsWith("+Set_StarterBuilderUnit") && __result.Count == 0)
                {
                    // every skirmish battle plan asks each slot for a starting builder; the Enginseer has no spawnlord tags
                    UnitSimulationData builder = null;
                    if (AbstractSimulationData<UnitSimulationData>.TryGetEntry(IgContent.Enginseer, out builder) && builder != null)
                        __result.Add(builder);
                }
            }
            catch (Exception e) { Plugin.Logger.LogError("FindAvailableUnits: " + e); }
        }

        // ---- simulation gaps for faction 5 -------------------------------------------------------------------

        /// <summary>Faction 5 gets an empty default broker (no command point income); use the Space Marine one.</summary>
        [HarmonyPatch(typeof(KingArt.BattleLib.Resources.ResourceSystem), nameof(KingArt.BattleLib.Resources.ResourceSystem.CreateFactionBroker))]
        [HarmonyPrefix]
        private static bool CreateFactionBrokerPrefix(F __0, BattleSlotId __1, ref KingArt.BattleLib.Public.Resources.FactionResourceBrokers.AbstractFactionResourceBroker __result)
        {
            if (__0 != F.ImperialGuard || !IgMatchRunning) return true;
            try
            {
                __result = new KingArt.BattleLib.Public.Resources.FactionResourceBrokers.SpaceMarineResourceBroker(__1);
                Plugin.Logger.LogInfo($"Command point broker for Imperial Guard slot {(int)__1}");
                return false;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("CreateFactionBroker: " + e);
                return true;
            }
        }

        /// <summary>
        /// The skirmish AI rates every unit on the map each tick; for faction 5 the veterancy multiplier lookup throws
        /// ("Faction 5 is not supported for skirmish AI") and stops the simulation. For Guard units: the same formula
        /// with the AdMech/Ork/Necron multiplier (1.4). The vanilla upgrade term is left out: every upg_imp_* has
        /// RatingForSkirmishAddition 0 and multiplier 1.0 (checked on 7037 data), so it would not change the result.
        /// </summary>
        [HarmonyPatch(typeof(KingArt.BattleLib.AI.Skirmish.SkirmishUnitStatus), nameof(KingArt.BattleLib.AI.Skirmish.SkirmishUnitStatus.GetUnitRating))]
        [HarmonyPrefix]
        private static bool GetUnitRatingPrefix(KingArt.BattleLib.AI.Skirmish.SkirmishUnitStatus __instance, int __0, int __1, ref int __result)
        {
            if (!IgMatchRunning) return true;
            try
            {
                var bps = Battle.BattleParticipantSystem;
                if (bps == null || bps.GetFaction(bps.GetBattleSlotId(__0)) != F.ImperialGuard) return true;
                string id = null;
                UnitSimulationData data = null;
                if (!Battle.ConfigDataProviderSystem.TryGetDataIdentifier(__0, out id)
                    || !AbstractSimulationData<UnitSimulationData>.TryGetEntry(id, out data) || data == null)
                {
                    __result = __1;
                    return false;
                }
                float mult = 1f;
                int level = 0, maxLevel = 0;
                if (__instance.TryGetVeterancyLevel(__0, out level, out maxLevel) && maxLevel > 0)
                {
                    const float max = 1.4f;
                    mult = Math.Clamp((max - 1f) / maxLevel * level + 1f, 1f, max);
                }
                // without the wargear (M2.3) the Guard fields the campaign's squads, which have no rating of their own
                int rating = id == IgContent.CadiansSource ? IgContent.CadianRating : id == IgContent.ShockSource ? IgContent.ShockRating : data.GetRatingForSkirmish();
                __result = (int)MathF.Round(rating * mult);
                return false;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("GetUnitRating: " + e);
                __result = __1;
                return false;
            }
        }

        // ---- results and online ------------------------------------------------------------------------------

        /// <summary>A Guard skirmish grants no XP, statistics or achievements: the game's own no-progress path.</summary>
        [HarmonyPatch(typeof(Assets.Code.Gameplay.GameResultService), nameof(Assets.Code.Gameplay.GameResultService.IsGameFinished))]
        [HarmonyPostfix]
        private static void IsGameFinishedPostfix(bool __result, ref KingArt.BattleLib.Messages.Public.GameFinishedMessage __0)
        {
            try
            {
                if (__result && IgMatchRunning && __0 != null) __0.ShouldGrantAchievementProgress = false;
            }
            catch (Exception e) { Plugin.Logger.LogError("IsGameFinished: " + e); }
        }

        [HarmonyPatch(typeof(Assets.Code.Gameplay.GameResultService), nameof(Assets.Code.Gameplay.GameResultService.UpdateStatistics))]
        [HarmonyPrefix]
        private static bool UpdateStatisticsPrefix() => !IgMatchRunning;

        [HarmonyPatch(typeof(Assets.Code.Gameplay.GameResultService), nameof(Assets.Code.Gameplay.GameResultService.UpdateAchievements))]
        [HarmonyPrefix]
        private static bool UpdateAchievementsPrefix() => !IgMatchRunning;

        /// <summary>
        /// IG mode is offline: the client never opens an online lobby, never searches a match and never creates, joins or
        /// follows a party, so it can never sit in another player's lobby or matchmaking ticket. Each refusal tells the
        /// player why (one shared text). Installed before every other IG hook; if it cannot be installed, the plugin
        /// adds no Guard content. All targets take and return only classes, strings, bools and enums (safe to hook) and
        /// have a unique RVA in builds 6984 and 7037 (7037 RVAs below).
        /// M5: with PrivateLobbies on, what a private lobby needs goes through (the lobby browser, custom lobbies, parties and the way from a party into
        /// its host's lobby); everything else stays refused.
        /// </summary>
        internal static class Online
        {
            internal static bool Refuse(string what)
            {
                Plugin.Logger.LogWarning($"Astra Militarum mode is on: {what} is disabled. Set Mode = Vanilla (or use the clean game switch in DoW4 Mod Manager) to play online.");
                Notice.Show(PrivateLobbies.Allowed ? Notice.PrivateOnly : PrivateLobbies.SwitchedOff ? Notice.LoginFailed : Notice.OnlineOff);
                return false;
            }

            /// <summary>Sets the refused call's result (built inside the try) and refuses; on failure lets the call run.</summary>
            private static bool RefuseWith<T>(ref T result, Func<T> value, string what)
            {
                try
                {
                    result = value();
                    return Refuse(what);
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogError($"Could not refuse {what}: {e}");
                    return true;
                }
            }

            private static Il2CppSystem.Threading.Tasks.Task<bool> False() => Il2CppSystem.Threading.Tasks.Task.FromResult<bool>(false);

            // ---- lobbies and matchmaking ----

            /// <summary>Main menu Multiplayer button (00A5D6D0).</summary>
            [HarmonyPatch(typeof(KingArt.UI.ViewModels.MainMenuViewModel), nameof(KingArt.UI.ViewModels.MainMenuViewModel.OpenMultiplayerLobbyBrowser))]
            [HarmonyPrefix]
            private static bool OpenLobbyBrowserPrefix() => PrivateLobbies.Allowed || Refuse("the multiplayer lobby browser");

            /// <summary>Quick match from a lobby browser, Last Stand's included (00A25530).</summary>
            [HarmonyPatch(typeof(KingArt.UI.ViewModels.BaseLobbyBrowserViewModel), nameof(KingArt.UI.ViewModels.BaseLobbyBrowserViewModel.FindQuickMatch))]
            [HarmonyPrefix]
            private static bool FindQuickMatchPrefix() => Refuse("quick match");

            /// <summary>Quick match from the leaderboard (00A4EEE0).</summary>
            [HarmonyPatch(typeof(KingArt.UI.ViewModels.LeaderboardViewModel), nameof(KingArt.UI.ViewModels.LeaderboardViewModel.StartSearch))]
            [HarmonyPrefix]
            private static bool LeaderboardSearchPrefix() => Refuse("quick match from the leaderboard");

            /// <summary>Every online lobby is set up here: custom multiplayer, Last Stand (also when played alone) and
            /// co-op campaign hosting (SetupGame sends every setup type except Skirmish 0 and Campaign 4 here) (00CF2390).</summary>
            [HarmonyPatch(typeof(Assets.Code.GameSetupService), nameof(Assets.Code.GameSetupService.SetupMultiplayer))]
            [HarmonyPrefix]
            private static bool SetupMultiplayerPrefix(Assets.Code.GameSetupService __instance, ref Il2CppSystem.Threading.Tasks.Task<bool> __result) =>
                Custom(__instance?.CurrentSetup) || RefuseWith(ref __result, False, "online lobbies (multiplayer, Last Stand, co-op campaign)");

            /// <summary>M5: a custom multiplayer lobby, the only kind a private lobby can be (setup type 1; Last Stand 2, co-op 3 and 4, matchmaking 5).</summary>
            private static bool Custom(GameSetupConfig setup)
            {
                try { return PrivateLobbies.Allowed && setup != null && (int)setup.SetupType == 1 && !setup.IsRankedGame; }
                catch (Exception e)
                {
                    Plugin.Logger.LogError("The kind of lobby is unknown: " + e);
                    return false;
                }
            }

            /// <summary>Joining a found match or restoring the last lobby (00CF5460).</summary>
            [HarmonyPatch(typeof(Assets.Code.GameSetupService), nameof(Assets.Code.GameSetupService.RestoreMultiplayerLobby))]
            [HarmonyPrefix]
            private static bool RestoreLobbyPrefix(GameSetupConfig __0, KingArt.KaosClient.Public.Clients.AdditionalLobbyParams __1, ref Il2CppSystem.Threading.Tasks.Task<bool> __result) =>
                (Custom(__0) && (__1 == null || !__1.IsMatchmaking)) || RefuseWith(ref __result, False, "online lobbies (restore, matchmaking)");

            // ---- parties ----

            private static KingArt.KaosClient.Public.ClientResult<KingArt.KaosClient.Public.Clients.PartyClient.PartyErrors> PartyFailure() =>
                KingArt.KaosClient.Public.ClientResult<KingArt.KaosClient.Public.Clients.PartyClient.PartyErrors>.BuildFailure(
                    KingArt.KaosClient.Public.Clients.PartyClient.PartyErrors.InvalidVersion, "Astra Militarum mode: parties are disabled");

            /// <summary>
            /// Accepting a party invite, from every source (Steam overlay or friends list, "+connect_lobby", in-game).
            /// Refused before the game's EnsureNeutralGameState step, which would otherwise leave the running match or
            /// setup first (00DE28B0).
            /// </summary>
            [HarmonyPatch(typeof(KingArt.Multiplayer.Invite.PartyInvite), nameof(KingArt.Multiplayer.Invite.PartyInvite.Execute))]
            [HarmonyPrefix]
            private static bool PartyInvitePrefix(ref Il2CppSystem.Threading.Tasks.Task<bool> __result) =>
                PrivateLobbies.Allowed || RefuseWith(ref __result, False, "joining a party");

            /// <summary>Inviting a friend, which creates the party (CreatePartyAsync is inlined here) (00DDCE00).</summary>
            [HarmonyPatch(typeof(KingArt.Multiplayer.MultiplayerInviteService), nameof(KingArt.Multiplayer.MultiplayerInviteService.CreatePartyInviteAsync))]
            [HarmonyPrefix]
            private static bool CreatePartyInvitePrefix(ref Il2CppSystem.Threading.Tasks.Task __result) =>
                PrivateLobbies.Allowed || RefuseWith(ref __result, () => Il2CppSystem.Threading.Tasks.Task.CompletedTask, "inviting friends to a party");

            /// <summary>
            /// Backstop: the only opener of the party connection (callers: party creation and PartyInvite.Execute, both
            /// refused above). Returns the game's own failure result, which its callers turn into their error popup (039C8B10).
            /// </summary>
            [HarmonyPatch(typeof(KingArt.KaosClient.Public.Clients.PartyClient), nameof(KingArt.KaosClient.Public.Clients.PartyClient.CreateOrJoinParty))]
            [HarmonyPrefix]
            private static bool CreateOrJoinPartyPrefix(
                ref Il2CppSystem.Threading.Tasks.Task<KingArt.KaosClient.Public.ClientResult<KingArt.KaosClient.Public.Clients.PartyClient.PartyErrors>> __result)
            {
                if (PrivateLobbies.Allowed) return true;   // M5: the servers compare version and checksum of everybody who joins
                try { __result = Il2CppSystem.Threading.Tasks.Task.FromResult(PartyFailure()); }
                catch (Exception e)
                {
                    // fail closed: the awaiting caller faults on the null task inside its own try/catch; no connection opens
                    Plugin.Logger.LogError("Could not build the party failure result: " + e);
                    __result = null;
                }
                return Refuse("the party connection");
            }

            /// <summary>
            /// Pending Steam party invites are not executed, so the client does not even join the inviter's Steam lobby.
            /// The game calls this on reaching the main menu, on application state changes and when an invite arrives
            /// (not every frame); each accepted invite therefore gets the message, and Notice merges bursts (00DDCCF0).
            /// </summary>
            [HarmonyPatch(typeof(KingArt.Multiplayer.MultiplayerInviteService), nameof(KingArt.Multiplayer.MultiplayerInviteService.ExecutePendingInvite))]
            [HarmonyPrefix]
            private static bool PendingInvitePrefix(KingArt.Multiplayer.MultiplayerInviteService __instance, ref Il2CppSystem.Threading.Tasks.Task __result)
            {
                if (PrivateLobbies.Allowed) return true;
                try
                {
                    bool pending = false;
                    try { pending = __instance._session != null && __instance._session.HasPendingInvite; }
                    catch (Exception e) { Plugin.Logger.LogWarning("Pending invite state unknown: " + e.Message); }
                    __result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
                    if (pending) Refuse("accepting a Steam party invite");
                    return false;
                }
                catch (Exception e)
                {
                    Plugin.Logger.LogError("ExecutePendingInvite: " + e);
                    return true;
                }
            }

            // Following the party host. When Execute yields false, AbstractInvite.OnExecuteInvite makes the client leave the party by
            // itself. Without M5 there is no party (refused above). With it, a party member still follows into a custom lobby only
            // (SetupMultiplayer decides by the kind of lobby).

            /// <summary>Into the host's matchmaking lobby (006CD9B0).</summary>
            [HarmonyPatch(typeof(Assets.Code.Multiplayer.Invite.MatchmakingLobbyInvite), nameof(Assets.Code.Multiplayer.Invite.MatchmakingLobbyInvite.Execute))]
            [HarmonyPrefix]
            private static bool FollowMatchmakingPrefix(ref Il2CppSystem.Threading.Tasks.Task<bool> __result) =>
                RefuseWith(ref __result, False, "following the party host into matchmaking");

            /// <summary>Into the host's co-op campaign (00DE0640).</summary>
            [HarmonyPatch(typeof(KingArt.Multiplayer.Invite.CampaignInvite), nameof(KingArt.Multiplayer.Invite.CampaignInvite.Execute))]
            [HarmonyPrefix]
            private static bool FollowCampaignPrefix(ref Il2CppSystem.Threading.Tasks.Task<bool> __result) =>
                RefuseWith(ref __result, False, "following the party host into a co-op campaign");

            /// <summary>Into the host's lobby (00DE1060).</summary>
            [HarmonyPatch(typeof(KingArt.Multiplayer.Invite.LobbyInvite), nameof(KingArt.Multiplayer.Invite.LobbyInvite.Execute))]
            [HarmonyPrefix]
            private static bool FollowLobbyPrefix(ref Il2CppSystem.Threading.Tasks.Task<bool> __result) =>
                PrivateLobbies.Allowed || RefuseWith(ref __result, False, "following the party host into a lobby");
        }
    }
}
