using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AstraMilitarum.Models;

namespace AstraMilitarum.Import
{
    /// <summary>
    /// Converts the Guard's models from the player's own copies of Dawn of War Gold and Dawn of War II: Retribution into the folder "imported".
    /// It runs once; "imported/index.txt" remembers what was made by which version of the recipes. Nothing leaves the PC.
    /// </summary>
    internal static class Importer
    {
        /// <summary>Raise when a recipe or a file format changes: everything is converted again.</summary>
        public const int Version = 1;
        private const string Index = "index.txt";

        /// <summary>The recipes that still have to run for this folder.</summary>
        public static List<Recipe> Missing(string folder)
        {
            var done = new HashSet<string>(StringComparer.Ordinal);
            string index = Path.Combine(folder, Index);
            if (File.Exists(index))
            {
                string[] lines = File.ReadAllLines(index);
                if (lines.Length > 0 && lines[0] == "version " + Version) done.UnionWith(lines.Skip(1));
            }
            return Recipes.All.Where(r => !done.Contains(r.Name) || !File.Exists(Path.Combine(folder, r.Name + ".amsh"))).ToList();
        }

        /// <summary>Makes the given models, as far as their game is installed. One that fails is logged and left out; the unit keeps its
        /// stand-in. Returns how many were made.</summary>
        public static int Run(OldGames games, List<Recipe> recipes, string folder, Action<string> log, Func<bool> cancelled = null)
        {
            if (games.Dow1 == null && games.Dow2 == null) return 0;   // and nothing is deleted
            Directory.CreateDirectory(folder);
            string index = Path.Combine(folder, Index);
            if (!File.Exists(index) || File.ReadLines(index).FirstOrDefault() != "version " + Version)
            {
                // files of an older version cannot be read any more
                foreach (string f in Directory.GetFiles(folder).Where(f => Path.GetExtension(f) is ".amsh" or ".atex" or ".png")) File.Delete(f);
                File.WriteAllText(index, "version " + Version + "\n");
            }
            int made = 0;
            foreach (var r in recipes)
            {
                if (cancelled != null && cancelled()) break;
                if ((r.Game == 1 ? games.Dow1 : games.Dow2) == null) continue;
                try
                {
                    // made again: until it is finished it counts as missing
                    var before = File.ReadAllLines(index);
                    if (before.Contains(r.Name)) File.WriteAllLines(index, before.Where(l => l != r.Name));
                    r.Make(new Workshop(games, folder, log));
                    foreach (var (suffix, pose, w, h) in new[] { ("tall", r.Tall, 124, 206), ("square", r.Square, 124, 124), ("icon", r.Icon, 100, 100) })
                    {
                        if (pose == null) continue;
                        var card = new Portrait(folder, r.Name).Card(w, h, pose.Value, r.CardWithout).FlipRows();
                        new TextureFile { Format = (int)TextureKind.Rgba, Width = w, Height = h, Mips = 1, Data = card.P }.Write(Path.Combine(folder, $"card_{r.Name}_{suffix}.atex"));
                    }
                    File.AppendAllText(index, r.Name + "\n");
                    made++;
                }
                catch (Exception e)
                {
                    File.Delete(Path.Combine(folder, r.Name + ".amsh"));
                    foreach (string card in Directory.GetFiles(folder, $"card_{r.Name}_*.atex"))   // no card without its model; kasrkin is not kasrkin_meltagun
                        if (Path.GetFileNameWithoutExtension(card).Substring($"card_{r.Name}_".Length) is "tall" or "square" or "icon") File.Delete(card);
                    log($"{r.Name} could not be converted; it keeps its stand-in: {e}");
                }
            }
            return made;
        }
    }
}
