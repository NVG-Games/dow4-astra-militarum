using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AstraMilitarum.Import
{
    /// <summary>Finds the older games in the player's Steam libraries. Everything is only read.</summary>
    internal sealed class OldGames : IDisposable
    {
        public ArtSource Dow1, Dow2;

        /// <summary>Steam library folders ("...\steamapps\common"): the one this game is in, and all that Steam lists.</summary>
        public static List<string> Libraries(string gameFolder, string steamFolder)
        {
            var found = new List<string>();
            void Add(string steamapps)
            {
                string common = Path.Combine(steamapps, "common");
                if (Directory.Exists(common) && !found.Contains(common, StringComparer.OrdinalIgnoreCase)) found.Add(common);
            }
            void Listed(string steamapps)
            {
                Add(steamapps);
                string list = Path.Combine(steamapps, "libraryfolders.vdf");
                if (!File.Exists(list)) return;
                foreach (Match m in Regex.Matches(File.ReadAllText(list), "\"path\"\\s+\"([^\"]+)\""))
                    Add(Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps"));
            }
            for (var d = gameFolder == null ? null : new DirectoryInfo(gameFolder); d != null; d = d.Parent)
                if (string.Equals(d.Name, "steamapps", StringComparison.OrdinalIgnoreCase)) { Listed(d.FullName); break; }
            if (!string.IsNullOrEmpty(steamFolder)) Listed(Path.Combine(steamFolder, "steamapps"));
            return found;
        }

        /// <summary>Opens the archives with the Imperial Guard's models. A game that is not installed stays null.</summary>
        public static OldGames Open(IEnumerable<string> libraries, Action<string> log)
        {
            var games = new OldGames();
            foreach (string common in libraries)
            {
                string gold = Path.Combine(common, "Dawn of War Gold"), dow2 = Path.Combine(common, "Dawn of War II - Retribution", "GameAssets", "Archives");
                if (games.Dow1 == null && File.Exists(Path.Combine(gold, "WXP", "WXPData-Whm-High.sga")))
                {
                    games.Dow1 = new ArtSource();
                    foreach (string a in new[] { @"Engine\Engine.sga", @"W40k\W40kData-SharedTextures-Full.sga", @"WXP\WXPData.sga", @"WXP\WXPData-SharedTextures-Full.sga", @"WXP\WXPData-Whm-High.sga" })
                        games.Dow1.Add(Path.Combine(gold, a), log);
                    log($"found Dawn of War Gold in {gold}");
                }
                if (games.Dow2 == null && Directory.Exists(dow2))
                {
                    var source = new ArtSource();
                    foreach (string a in Directory.GetFiles(dow2, "*_data.sga").OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)) source.Add(a, log);
                    if (source.Archives == 0) source.Dispose();
                    else { games.Dow2 = source; log($"found Dawn of War II: Retribution in {dow2}"); }
                }
            }
            return games;
        }

        public void Dispose() { Dow1?.Dispose(); Dow2?.Dispose(); }
    }
}
