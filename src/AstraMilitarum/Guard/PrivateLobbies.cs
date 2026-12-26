using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Assets.Code;
using Assets.Code.GameSetup;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.KaosClient.Public.Clients;
using KingArt.KaosClient.Public.Rest;
using KingArt.OnlineServices.ClientApi.SignalR.Data;
using UnityEngine;

namespace AstraMilitarum.Guard
{
    /// <summary>
    /// Private lobbies (M5, experimental, off by default): friends who all run this mod with the same content play together, the Guard included.
    /// The game knows no LAN and no player-hosted match; lobbies and matches always run over KING Art's servers. So this part keeps to the rules
    /// of those servers and keeps the mod apart from everybody else:
    ///
    /// - The game sends a checksum of its data when it logs in, and the servers let only players with the same one into a party or a lobby. The mod's
    ///   content goes into that checksum (Fold): a modded client never passes for an unmodified one, and two versions of the mod do not meet
    ///   either. Nothing else about the login, the game version or the servers' answers is touched.
    /// - Lobbies are created private and stay private; public ones cannot be joined. Quick match, ranked, Last Stand and co-op campaign stay
    ///   refused (Skirmish.Online).
    /// - Only humans take the Guard, and a match starts only while all of this holds (Refusal).
    /// - The game's own check for matches that drift apart stays as it is; the mod only adds a hint what to compare.
    ///
    /// If the servers refuse a modded client, that is the end of it: nothing is tried again with other values. A start whose login did not succeed
    /// switches the setting off (Pending), because the game may close itself after a refused login.
    /// All methods hooked here take classes, strings and enums only and have one alias in build 7153 (Fold: two, the same method of two
    /// checksum services).
    /// </summary>
    internal static class PrivateLobbies
    {
        private const int Multiplayer = 1;   // GameSetupType
        private static bool _hooked;
        private static volatile bool _folded;
        private static AuthClient _auth;
        private static bool _loggedIn, _markerGone, _markerHeld, _rulesShown;
        private static int _frame;
        private static float _nextPrivate;

        /// <summary>The setting is on, every hook is in, the checksum tells of the mod, and no test plan runs.</summary>
        internal static bool Allowed => _hooked && _folded && string.IsNullOrEmpty(TestDriver.Plan);
        /// <summary>This session began with the setting on and switched it off: the login of the start before was not confirmed.</summary>
        internal static bool SwitchedOff { get; private set; }
        /// <summary>What friends compare: the same code, the same content.</summary>
        internal static string Code { get; private set; } = "";

        /// <summary>Exists from the moment the changed checksum is set until a login with it succeeds.</summary>
        private static string Pending => Path.Combine(Paths.ConfigPath, "nvg.dow4.astramilitarum.login-pending");

        /// <summary>Throws if a hook is missing; everything online stays refused then.</summary>
        internal static void Install(Harmony h, ConfigEntry<bool> setting)
        {
            if (File.Exists(Pending))
            {
                File.Delete(Pending);
                if (setting.Value)
                {
                    setting.Value = false;   // saved at once
                    SwitchedOff = true;
                    Plugin.Logger.LogWarning("Private lobbies: the login of the last start with PrivateLobbies = true was not confirmed (perhaps no connection, or KING Art's " +
                                             "servers do not accept the mod). The setting is off again.");
                }
            }
            if (!setting.Value) return;
            foreach (var hook in new[] { typeof(Fold), typeof(Login), typeof(Create), typeof(Continue), typeof(Visibility), typeof(Browser), typeof(Matchmaking), typeof(Start), typeof(Rules), typeof(Desync) })
                h.CreateClassProcessor(hook).Patch();
            h.Patch(AccessTools.Method(typeof(UnitySynchronizationContext), nameof(UnitySynchronizationContext.ExecuteTasks)),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(PrivateLobbies), nameof(Tick))));
            _hooked = true;
            Plugin.Logger.LogWarning("Private lobbies are on (experimental): a changed game on KING Art's servers is at your own risk. Quick match, ranked, public lobbies, Last Stand and co-op campaign stay off");
        }

        // ---- who may meet whom -------------------------------------------------------------------------------------------

        /// <summary>A hash over everything the simulation takes from the mod: this very plugin file, the switches that change the content, and what was
        /// registered. Looks (colours, old models) are left out: they may differ.</summary>
        private static byte[] Fingerprint()
        {
            string file = typeof(Plugin).Assembly.Location;
            if (string.IsNullOrEmpty(file)) throw new InvalidOperationException("the plugin's own file is unknown");
            string text = "AstraMilitarum " + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))) + "\n" + IgContent.SimulationState();
            return SHA256.HashData(Encoding.UTF8.GetBytes(text));
        }

        /// <summary>
        /// The game hashes its scenarios, battle plans and rules at the start (ComputeChecksumTask, after the content is injected) and logs in
        /// with the result; it knows nothing of data added at runtime. The mod's fingerprint is mixed into the bytes before they are hashed, so the
        /// checksum covers the mod, too: the same for the same content, another one otherwise. Runs on a worker thread.
        /// </summary>
        [HarmonyPatch(typeof(ChecksumService), nameof(ChecksumService.ComputeAndSetChecksum))]
        internal static class Fold
        {
            private static void Prefix(Il2CppStructArray<byte> __0)
            {
                if (!_hooked) return;
                try
                {
                    if (!IgContent.Injected) { Plugin.Logger.LogError("Private lobbies: the Guard's content is not loaded; online play stays off"); return; }
                    byte[] mine = Fingerprint();
                    if (__0 == null || __0.Length < mine.Length) throw new InvalidOperationException("the game hashes nothing");
                    File.WriteAllText(Pending, "The mod wrote this when the game was about to log in with PrivateLobbies = true. A login that succeeds deletes it.\n");
                    for (int i = 0; i < mine.Length; i++) __0[i] = (byte)(__0[i] ^ mine[i]);
                    string hex = Convert.ToHexString(mine);
                    Code = hex.Substring(0, 4) + "-" + hex.Substring(4, 4);
                    _folded = true;
                    Plugin.Logger.LogInfo($"Private lobbies: the game's checksum now covers the mod; your code is {Code} (friends need the same)");
                }
                catch (Exception e) { Plugin.Logger.LogError("Private lobbies: the checksum could not take in the mod; online play stays off: " + e); }
            }
        }

        [HarmonyPatch(typeof(AuthClient), nameof(AuthClient.GetAuthParams))]
        internal static class Login
        {
            private static void Prefix(AuthClient __instance) => _auth ??= __instance;
        }

        /// <summary>After a login that succeeded. A file that somebody holds at the moment is tried again; the watch below goes on meanwhile.</summary>
        private static void DropMarker()
        {
            try
            {
                File.Delete(Pending);
                _markerGone = true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                if (!_markerHeld) Plugin.Logger.LogWarning($"Private lobbies: {Pending} cannot be deleted yet; if it stays, the next start switches PrivateLobbies off: {e.Message}");
                _markerHeld = true;
            }
        }

        /// <summary>Every frame on the main thread, looking twice a second: has the login succeeded, and is the lobby still private?</summary>
        internal static void Tick()
        {
            if (++_frame % 30 != 0 || !_folded) return;
            try
            {
                if (!_loggedIn)
                {
                    if (_auth == null || _auth._status != AuthStatus.Success) return;
                    _loggedIn = true;
                    Plugin.Logger.LogInfo("Private lobbies: logged in");
                }
                if (!_markerGone) DropMarker();
                var gss = Skirmish.Setups;
                if (!Allowed || gss == null || Time.realtimeSinceStartup < _nextPrivate) return;
                var setup = gss.CurrentSetup;
                if (setup == null || (int)setup.SetupType != Multiplayer || !gss.LocalUserIsHost || gss.CurrentVisibility == LobbyVisibility.Private) return;
                _nextPrivate = Time.realtimeSinceStartup + 5f;
                Plugin.Logger.LogInfo("Private lobbies: this lobby is public; making it private");
                gss.ChangeLobbyVisibility(LobbyVisibility.Private);
            }
            catch (Exception e)
            {
                _nextPrivate = Time.realtimeSinceStartup + 30f;
                Plugin.Logger.LogError("Private lobbies, watch: " + e);
            }
        }

        // ---- private, and nothing else ---------------------------------------------------------------------------------------

        /// <summary>The request that creates a lobby. The game leaves its visibility at the default, public.</summary>
        [HarmonyPatch(typeof(LobbyClient.__c__DisplayClass28_0), nameof(LobbyClient.__c__DisplayClass28_0._CreateLobby_b__0))]
        internal static class Create
        {
            private static void Prefix(LobbyClient.__c__DisplayClass28_0 __instance)
            {
                try { __instance.request.Visibility = LobbyVisibility.Private; }
                catch (Exception e) { Plugin.Logger.LogError("Private lobbies: a new lobby may be public for a moment: " + e); }   // Tick and Refusal still see to it
            }
        }

        /// <summary>The same for the lobby after a match.</summary>
        [HarmonyPatch(typeof(LobbyClient.__c__DisplayClass30_0), nameof(LobbyClient.__c__DisplayClass30_0._CreateOrJoinLobbyForContinuation_b__0))]
        internal static class Continue
        {
            private static void Prefix(LobbyClient.__c__DisplayClass30_0 __instance)
            {
                try { if (__instance.request?.Create is { } create) create.Visibility = LobbyVisibility.Private; }
                catch (Exception e) { Plugin.Logger.LogError("Private lobbies: a new lobby may be public for a moment: " + e); }
            }
        }

        /// <summary>The Public button of a lobby.</summary>
        [HarmonyPatch(typeof(GameSetupService), nameof(GameSetupService.ChangeLobbyVisibility))]
        internal static class Visibility
        {
            private static bool Prefix(LobbyVisibility __0) => __0 == LobbyVisibility.Private || Skirmish.Online.Refuse("a public lobby");
        }

        /// <summary>The lobby browser lists public lobbies: it can create one here, not join one. Friends come in by an invitation.</summary>
        [HarmonyPatch(typeof(KingArt.UI.ViewModels.BaseLobbyBrowserViewModel), nameof(KingArt.UI.ViewModels.BaseLobbyBrowserViewModel.ConnectToLobby))]
        internal static class Browser
        {
            private static bool Prefix(string __0, ref Il2CppSystem.Threading.Tasks.Task __result)
            {
                if (string.IsNullOrEmpty(__0)) return true;
                __result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
                return Skirmish.Online.Refuse("joining a lobby from the browser");
            }
        }

        /// <summary>The one call that asks the servers for opponents. Its two callers are refused already (Skirmish.Online); this is the backstop, as the
        /// lobby browser with its quick match buttons can be opened now.</summary>
        [HarmonyPatch(typeof(MatchmakingClient), nameof(MatchmakingClient.StartMatchmaking))]
        internal static class Matchmaking
        {
            private static bool Prefix(ref Il2CppSystem.Threading.Tasks.Task<KingArt.KaosClient.Public.ClientResult<MatchmakingClient.MatchmakingErrors>> __result)
            {
                try
                {
                    __result = Il2CppSystem.Threading.Tasks.Task.FromResult(
                        KingArt.KaosClient.Public.ClientResult<MatchmakingClient.MatchmakingErrors>.BuildFailure(default, "Astra Militarum mode: matchmaking is off"));
                }
                catch (Exception e)
                {
                    // fail closed, as for the party connection: the caller faults on the null task, nothing is sent
                    Plugin.Logger.LogError("Could not build the matchmaking failure result: " + e);
                    __result = null;
                }
                return Skirmish.Online.Refuse("matchmaking");
            }
        }

        /// <summary>Why this lobby cannot start a match; null: it can.</summary>
        internal static Notice.Text Refusal(GameSetupService gss, GameSetupConfig setup) =>
            !Allowed ? Notice.OnlineOff
            : gss.CurrentVisibility != LobbyVisibility.Private ? Notice.LobbyNotPrivate
            : Skirmish.GuardSlotRefusal(setup);

        /// <summary>The start button asks IsReadyToStartGame first, which carries the same refusal (Skirmish); this one stands behind every start.</summary>
        [HarmonyPatch(typeof(GameSetupService), nameof(GameSetupService.RequestGameStartAsync))]
        internal static class Start
        {
            private static bool Prefix(GameSetupService __instance, ref Il2CppSystem.Threading.Tasks.Task<bool> __result)
            {
                try
                {
                    var setup = __instance.CurrentSetup;
                    if (setup == null || (int)setup.SetupType != Multiplayer) return true;
                    var no = Refusal(__instance, setup);
                    if (no == null) return true;
                    Plugin.Logger.LogWarning("Lobby start refused: " + no.BodyEn);
                    Notice.Show(no);
                }
                catch (Exception e) { Plugin.Logger.LogError("Start refused, the lobby could not be checked: " + e); }
                __result = Il2CppSystem.Threading.Tasks.Task.FromResult<bool>(false);
                return false;
            }
        }

        // ---- what the player is told ---------------------------------------------------------------------------------------------

        /// <summary>Once per session, over the multiplayer screen.</summary>
        [HarmonyPatch(typeof(KingArt.UI.ViewModels.MultiplayerLobbyBrowserViewModel), nameof(KingArt.UI.ViewModels.MultiplayerLobbyBrowserViewModel.Prepare))]
        internal static class Rules
        {
            private static void Postfix()
            {
                if (_rulesShown || !Allowed) return;
                _rulesShown = true;
                Notice.Show(Notice.LobbyRules(Code));
            }
        }

        /// <summary>After the game's own message that the match has drifted apart.</summary>
        [HarmonyPatch(typeof(KingArt.Application.ServiceGame), nameof(KingArt.Application.ServiceGame.ShowAsyncDetectedPopUp))]
        internal static class Desync
        {
            private static void Postfix()
            {
                if (!Allowed) return;
                Plugin.Logger.LogError($"The match went out of sync (code {Code})");
                Notice.Show(Notice.OutOfSync(Code));
            }
        }
    }
}
