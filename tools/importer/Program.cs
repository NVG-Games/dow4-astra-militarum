using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using AstraMilitarum.Import;

internal static class Program
{
    private const string Usage = @"Runs the plugin's model importer without the game.
  importer convert <folder> [recipe ...]                 convert all missing models, or the named ones again
  importer preview <folder> <out.png> <model[:yaw,...]>...   draw converted models (yaw 0 = front); SIDE and PITCH from the environment
  importer cards <folder> <out.png>                      all unit cards side by side
Folders of the games: DOW4_GAME_DIR (finds its Steam library) and STEAM_DIR.";

    private static int Main(string[] args)
    {
        Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
        var clock = Stopwatch.StartNew();
        if (args.Length >= 2 && args[0] == "convert")
        {
            var unknown = args.Skip(2).Where(a => Recipes.All.All(r => r.Name != a)).ToList();
            if (unknown.Count > 0)
            {
                Console.Error.WriteLine($"no such recipe: {string.Join(", ", unknown)}\nrecipes: {string.Join(", ", Recipes.All.Select(r => r.Name))}");
                return 2;
            }
            using var games = OldGames.Open(OldGames.Libraries(Environment.GetEnvironmentVariable("DOW4_GAME_DIR"), Environment.GetEnvironmentVariable("STEAM_DIR")), Console.WriteLine);
            var wanted = args.Length == 2 ? Importer.Missing(args[1]) : Recipes.All.Where(r => args.Skip(2).Contains(r.Name)).ToList();
            int made = Importer.Run(games, wanted, args[1], Console.WriteLine);
            Console.WriteLine($"{made} of {wanted.Count} models in {clock.Elapsed.TotalSeconds:0.0} s, folder {new DirectoryInfo(args[1]).GetFiles().Sum(f => f.Length) / 1e6:0.0} MB");
            return made == wanted.Count ? 0 : 1;
        }
        if (args.Length >= 4 && args[0] == "preview")
        {
            int Number(string name, int otherwise) => int.TryParse(Environment.GetEnvironmentVariable(name), out int v) ? v : otherwise;
            var rows = new List<(string, float[])>();
            foreach (string a in args.Skip(3))
            {
                string[] f = a.Split(':');
                rows.Add((f[0], f.Length > 1 ? f[1].Split(',').Select(y => float.Parse(y, CultureInfo.InvariantCulture)).ToArray() : new[] { 30f, 120f, 210f, 300f }));
            }
            Preview.Models(args[1], args[2], Number("SIDE", 420), Number("PITCH", 28), rows);
            Console.WriteLine($"{clock.Elapsed.TotalSeconds:0.0} s");
            return 0;
        }
        if (args.Length == 3 && args[0] == "cards") { Preview.Cards(args[1], args[2]); return 0; }
        Console.Error.WriteLine(Usage + "\nrecipes: " + string.Join(", ", Recipes.All.Select(r => r.Name)));
        return 2;
    }
}
