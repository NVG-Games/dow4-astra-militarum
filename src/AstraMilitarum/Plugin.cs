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
        public const string Version = "0.0.1";

        /// <summary>Game builds this plugin was made and tested for (first two parts of version.txt).</summary>
        public static readonly string[] SupportedBuilds = { "6968.118629" };

        internal static ManualLogSource Logger;
        internal static ConfigEntry<Mode> ModeSetting;
        internal static ConfigEntry<bool> DumpIds;
        internal static bool Active;

        public override void Load()
        {
            Logger = Log;
            ModeSetting = Config.Bind("General", "Mode", Mode.Vanilla,
                "Vanilla: the plugin does nothing and the game is unchanged. " +
                "AstraMilitarum: adds the Imperial Guard as a playable faction (single-player skirmish only for now). " +
                "Restart the game after changing it.");
            DumpIds = Config.Bind("Diagnostics", "DumpRegisteredIds", true,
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
