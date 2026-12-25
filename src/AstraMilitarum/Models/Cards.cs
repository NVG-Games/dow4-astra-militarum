using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using UnityEngine.U2D;

namespace AstraMilitarum.Models
{
    /// <summary>
    /// Cards and icons drawn from the converted models. The interface names a picture by a key "atlas$$sprite" and takes the sprite out of the
    /// atlas by its name. Ours use the game's card atlas and a sprite name it does not have; each remembers the game's sprite it stands for, which
    /// is shown while there is none of ours (no older game installed, still converting).
    /// </summary>
    internal static class Cards
    {
        private const string Atlas = "UnitCardSpriteAtlas$$", Mark = "Astra_";

        private sealed class Card { public string File, Vanilla; public Sprite Sprite; public DateTime Bad; }

        /// <summary>By sprite name, without the atlas.</summary>
        private static readonly Dictionary<string, Card> Known = new Dictionary<string, Card>(StringComparer.Ordinal);
        private static string _folder;
        /// <summary>The hook is in. Without it the content keeps the game's keys.</summary>
        internal static bool On { get; private set; }
        /// <summary>Cards that showed our own picture, for the test plans.</summary>
        internal static readonly HashSet<string> Shown = new HashSet<string>(StringComparer.Ordinal);

        public static void Install(Harmony harmony, string folder)
        {
            _folder = folder;
            harmony.CreateClassProcessor(typeof(Take)).Patch();
            On = true;
        }

        /// <summary>The key for a card of this model: "tall", "square" or "icon".</summary>
        /// <param name="vanilla">The game's key, shown while there is no picture of ours.</param>
        public static string Key(string model, string kind, string vanilla)
        {
            if (!On || vanilla == null || !vanilla.StartsWith(Atlas, StringComparison.Ordinal) || IsOurs(vanilla)) return vanilla;
            // two objects may share a model but not the game's card (a building and its construction option)
            string name = $"{Mark}{model}_{kind}", sprite = vanilla.Substring(Atlas.Length);
            for (int i = 2; Known.TryGetValue(name, out var c) && c.Vanilla != sprite; i++) name = $"{Mark}{model}_{kind}_{i}";
            if (!Known.ContainsKey(name)) Known[name] = new Card { File = $"card_{model}_{kind}.atex", Vanilla = sprite };
            return Atlas + name;
        }

        internal static bool IsOurs(string key) => key != null && key.StartsWith(Atlas + Mark, StringComparison.Ordinal);

        /// <summary>The game's key behind one of ours; any other key as it is.</summary>
        internal static string Vanilla(string key) => IsOurs(key) && Known.TryGetValue(key.Substring(Atlas.Length), out var c) ? Atlas + c.Vanilla : key;

        private static Sprite SpriteOf(Card c)
        {
            if (c.Sprite != null) return c.Sprite;
            string path = Path.Combine(_folder, c.File);
            if (!File.Exists(path)) return null;
            DateTime written = default;
            try
            {
                if ((written = File.GetLastWriteTimeUtc(path)) == c.Bad) return null;   // until the converter writes it again
                var f = TextureFile.Read(path);
                var t = MeshBuilder.Texture(f, c.File);
                t.wrapMode = TextureWrapMode.Clamp;
                c.Sprite = Sprite.Create(t, new Rect(0, 0, f.Width, f.Height), new Vector2(0.5f, 0.5f), 100f);
                c.Sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
                return c.Sprite;
            }
            catch (IOException) { return null; }   // still being written
            catch (Exception e)
            {
                c.Bad = written;
                Plugin.Logger.LogError($"Card {c.File} cannot be used; the game's picture stays: {e}");
                return null;
            }
        }

        /// <summary>The one call every image of the interface goes through once its atlas is loaded.</summary>
        [HarmonyPatch(typeof(SpriteAtlas), nameof(SpriteAtlas.GetSprite), typeof(string))]
        internal static class Take
        {
            private static bool Prefix(ref string name, ref Sprite __result)
            {
                if (name == null || !name.StartsWith(Mark, StringComparison.Ordinal) || !Known.TryGetValue(name, out var c)) return true;
                var s = SpriteOf(c);
                if (s == null)
                {
                    name = c.Vanilla;
                    return true;
                }
                Shown.Add(name);
                __result = s;
                return false;
            }
        }
    }
}
