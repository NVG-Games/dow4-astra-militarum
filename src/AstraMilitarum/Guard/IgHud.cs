using System;
using System.Collections.Generic;
using HarmonyLib;
using KingArt.BattleLib.Entities;
using KingArt.BattleLib.Entities.Control;
using KingArt.UI.DataBindingItems.InGameHud;
using KingArt.UI.DataBindingItems.InGameHud.Construction;
using KingArt.UI.ViewModels;
using F = KingArt.BattleLib.Config.Faction;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// HUD fixes for the Guard (M2.2, research notes m22/4-hud.md, build 7087). The HUD hard-codes the construction
    /// behaviour per faction: construction hotkeys only work for factions 2 and 4 (builder units) and 1 and 3 (global
    /// bar), and the build button / OpenBuildMenu key (B) does nothing for faction 5. Every patch returns at once unless a
    /// Guard skirmish runs and the local slot plays the Guard, and it only does what vanilla does for AdMech (faction 4).
    /// All targets are void() instance methods with one alias. Patch methods never use Harmony's special names
    /// (Prepare, Cleanup, TargetMethod, Prefix, Postfix, Finalizer).
    /// </summary>
    internal static class IgHud
    {
        private static readonly HashSet<string> Logged = new HashSet<string>();

        /// <summary>Logs one error per key and session: these run per UI update.</summary>
        private static void LogOnce(string key, Exception e)
        {
            if (Logged.Add(key)) Plugin.Logger.LogError($"[IgHud] {key}: {e}");
        }

        /// <summary>One info line per key and session, so a test log shows the fix acted.</summary>
        private static void NoteOnce(string key, string message)
        {
            if (Logged.Add(key)) Plugin.Logger.LogInfo("[IgHud] " + message);
        }

        private static bool LocalIsGuard(Assets.Code.Entities.BattleParticipantService bps) =>
            bps?.GetLocalPlayerBattleSlotActor()?.SelectedFaction == F.ImperialGuard;

        /// <summary>The context menu of the running Guard match, for test plans m23, m24 and m25 only (the stratagem bar, the
        /// production cards, the build panel); stored by R1 only for those plans (else it would keep the last match's HUD
        /// alive until the next start), reset at every match start (Skirmish), read by nothing else.</summary>
        internal static SelectedEntityContextMenuViewModel ContextMenu;

        /// <summary>
        /// R1, construction hotkeys (Building_Slot_0..9). UpdateInputLayerActiveState (0xB08CF0) enables the construction
        /// input layer only for factions 2 and 4 when something is selected, and only for 1 and 3 when nothing is; both
        /// construction panels register their hotkeys on that layer. For the Guard: on in the same branch as for 2 and 4
        /// (a selection, no reserve panel, no wargear overview). Toggling the layer only sets a flag (0x6B4580).
        /// </summary>
        [HarmonyPatch(typeof(SelectedEntityContextMenuViewModel), nameof(SelectedEntityContextMenuViewModel.UpdateInputLayerActiveState))]
        [HarmonyPostfix]
        private static void ConstructionLayerAfter(SelectedEntityContextMenuViewModel __instance)
        {
            if (!Skirmish.IgMatchRunning) return;  // vanilla matches: no reads at all
            try
            {
                if (TestDriver.Plan == "m23" || TestDriver.Plan == "m24" || TestDriver.Plan == "m25") ContextMenu = __instance;  // test plans only: no HUD kept alive otherwise
                if (!LocalIsGuard(__instance.BattleParticipantService)) return;
                var grid = __instance.UnitActionGridModule;  // vanilla returns early without it
                if (grid == null || __instance._isReserveProductionModuleVisible) return;
                var selection = __instance._selectionManager;
                if (selection == null || selection.MainSelection < 0) return;  // no selection: global bar factions only
                var upgrades = grid.UpgradeModule;
                if (upgrades == null || upgrades._displayUpgradeOptionOverView) return;  // the wargear keys own the slots
                var layer = __instance._inputConstructionLayer;
                if (layer == null) return;
                layer.Enabled = true;  // what vanilla writes for factions 2 and 4 in this branch
                NoteOnce("hotkeys", "construction hotkeys on for the Guard");
            }
            catch (Exception e) { LogOnce("ConstructionLayer", e); }
        }

        /// <summary>
        /// R2, the build button and the OpenBuildMenu key, which calls the same Execute (0xA18270). For faction 5 vanilla
        /// only plays the click and logs "Nothing done ..."; this does what it does for AdMech: with a builder selected,
        /// toggle its build panel; otherwise select an own builder (an idle one first, then the nearest to the camera)
        /// and open its panel. Unlike AdMech, the selection is kept when there is no Enginseer.
        /// </summary>
        [HarmonyPatch(typeof(BuildingButtonViewModel), nameof(BuildingButtonViewModel.Execute))]
        [HarmonyPostfix]
        private static void BuildButtonAfter(BuildingButtonViewModel __instance)
        {
            if (!Skirmish.IgMatchRunning) return;
            try
            {
                if (__instance.IsUnavailable) return;  // vanilla returned before its faction switch
                var slot = __instance.BattleParticipantService?.GetLocalPlayerBattleSlotActor();
                if (slot == null || slot.SelectedFaction != F.ImperialGuard || slot.IsConstructionDisabled) return;
                var menu = __instance._contextMenuViewModel;
                var selection = __instance.SelectionManager;
                if (menu == null || selection == null) return;
                if (selection.IsAnyConstructorSelected())
                {
                    menu.ToggleBuildMenu();  // = SelectedEntityContextMenuViewModel.ToggleBuildMenu 0xB087F0, as vanilla 2/4
                    NoteOnce("button-toggle", "build button: toggled the Enginseer's build panel");
                    return;
                }
                int pick = PickEnginseer(__instance);
                if (pick < 0) return;
                selection.ClearSelection(true);
                selection.SelectEntity(pick, true);
                menu.ActivateBuildMenu();  // = the tail of vanilla 2/4
                NoteOnce("button-select", $"build button: selected Enginseer #{pick} and opened its build panel");
            }
            catch (Exception e) { LogOnce("BuildButton", e); }
        }

        /// <summary>An own builder not attached to another unit: idle ones first, each group by the vanilla distance to
        /// the camera (2D x/y against camera x/z); -1 if there is none.</summary>
        private static int PickEnginseer(BuildingButtonViewModel b)
        {
            var view = b.Game?.BattleView;
            if (view == null || !view.SystemActorsReady) return -1;  // ConstructorSystemActor throws before
            var builders = view.ConstructorSystemActor;
            var entities = b.EntityService;
            var units = b.UnitService;
            var spatial = b.SpatialService;
            var camera = b.CameraManager;
            if (builders == null || entities == null || units == null || spatial == null || camera == null) return -1;
            var ids = entities.GetOwnEntities(new Il2CppSystem.Nullable<EntityType>());  // no value = every type, as vanilla
            if (ids == null) return -1;
            var p = camera.GetPosition();
            int bestIdle = -1, bestAny = -1;
            float idleDistance = float.MaxValue, anyDistance = float.MaxValue;
            for (int i = 0; i < ids.Count; i++)
            {
                int id = ids[i];
                if (!builders.IsConstructor(id)) continue;
                var actor = units.GetUnitActorByEntityId(id);
                if (actor != null && actor.IsAttachedToAnotherUnit) continue;
                KingArt.Spatial.SpatialService.SpatialInfo info = null;
                if (!spatial.TryGetSpatialInfo(id, out info) || info == null) continue;  // vanilla skips these too
                var q = info.Position2D;
                float d = (q.x - p.x) * (q.x - p.x) + (q.y - p.z) * (q.y - p.z);
                if (d < anyDistance) { anyDistance = d; bestAny = id; }
                // a building Enginseer is expected to report the Construct order [I]; otherwise this is the vanilla pick
                bool idle = actor != null && actor.ActiveState == UnitStateType.Idle && actor.ActiveOrder != UnitOrderType.Construct;
                if (idle && d < idleDistance) { idleDistance = d; bestIdle = id; }
            }
            return bestIdle >= 0 ? bestIdle : bestAny;
        }

        /// <summary>
        /// R2 v2 (config General.HudBuildButton): shows the HUD build button. It is visible for factions 2 and 4, or when
        /// the faction has global (Provider 0) construction options (InGameHudViewModel.OnUpdate 0xA40C40, not hookable);
        /// the Guard has none. Assumes the Guard never gets global options: with real ones, drop this pair (the second
        /// patch would hide them). Patched on its own: PatchAll(typeof(IgHud)) does not walk nested classes.
        /// </summary>
        internal static class BuildButtonVisibility
        {
            private static bool LocalIsGuard(FactionConstructionViewModel f) => IgHud.LocalIsGuard(f?._contextMenu?.BattleParticipantService);

            /// <summary>HasConstructionItems is set only here (0xB73880); the HUD then shows the button.</summary>
            [HarmonyPatch(typeof(FactionConstructionViewModel), nameof(FactionConstructionViewModel.RefreshConstructionOptions))]
            [HarmonyPostfix]
            private static void GlobalOptionsAfter(FactionConstructionViewModel __instance)
            {
                if (!Skirmish.IgMatchRunning) return;
                try
                {
                    if (!LocalIsGuard(__instance)) return;
                    __instance.HasConstructionItems = true;
                    NoteOnce("button-shown", "build button shown for the Guard");
                }
                catch (Exception e) { LogOnce("GlobalOptions", e); }
            }

            /// <summary>Without this, the forced HasConstructionItems would show an empty global build bar whenever
            /// nothing is selected (0xB74080 only computes IsConstructionVisible, so skipping it is safe).</summary>
            [HarmonyPatch(typeof(FactionConstructionViewModel), nameof(FactionConstructionViewModel.UpdateVisibility))]
            [HarmonyPrefix]
            private static bool GlobalBarVisibility(FactionConstructionViewModel __instance)
            {
                if (!Skirmish.IgMatchRunning) return true;
                try
                {
                    if (!LocalIsGuard(__instance)) return true;
                    __instance.IsConstructionVisible = false;
                    return false;
                }
                catch (Exception e)
                {
                    LogOnce("GlobalBar", e);
                    return true;
                }
            }
        }
    }
}
