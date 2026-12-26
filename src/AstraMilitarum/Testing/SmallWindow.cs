// Test runs that spare the PC: a small window and few frames from the first second on. At the player's own size and without a limit the start and
// the main menu were the heaviest minute of a whole session (126 W and 61 degrees on the graphics card, against 40 to 70 W in the match).
// Unity keeps the last window for the next start, so the player's own goes back before the game quits. Developer test code.
using System;
using System.IO;
using BepInEx;
using UnityEngine;
using UnityEngine.Rendering;

namespace AstraMilitarum.Testing
{
    internal static class SmallWindow
    {
        private static int _width, _height, _fps, _turns;
        private static bool _asked;
        /// <summary>The player's window, once this code has put its own in the place of it.</summary>
        private static (int Width, int Height, FullScreenMode Mode)? _own;
        /// <summary>The size of the last test window: of this run, or of one that was killed.</summary>
        private static (int Width, int Height) _test;
        private static float _next, _quitAt = -1f;

        /// <summary>Frames of the game per picture on the screen. A match that nobody watches needs one picture a second: the simulation, the interface and
        /// the computer players go on in every frame, the graphics card rests. The setter is not in this build, the engine reads the field.</summary>
        internal static int FramesPerPicture = 1;

        /// <summary>The player's window and the size of ours on disk, for as long as ours is on the screen: a run that was killed leaves its small window
        /// behind, and the next run, whatever size it wants, still knows what to put back.</summary>
        private static string Kept => Path.Combine(Paths.CachePath, "nvg.dow4.astramilitarum.window");

        /// <summary>Width 0 leaves the window alone; 0 frames a second: no limit of ours. The simulation needs 16 frames a second at normal speed.</summary>
        internal static void Want(int width, int height, int fps) { _width = width; _height = height; _fps = fps; }

        /// <summary>Every frame. No service of the game is touched, so it may run while the game starts. The game applies the player's display settings and
        /// its own frame limit by itself, sometimes only in the match: what the window becomes then is the player's own size.</summary>
        internal static void Keep(float now)
        {
            if (_quitAt >= 0f)
            {
                if (now < _quitAt) return;
                _quitAt = float.MaxValue;
                Forget();
                Application.Quit();
                return;
            }
            if (now < _next) return;
            _next = now + 1f;
            if (_width <= 0) Forget();
            if (_width > 0 && !_asked) { _asked = true; Read(); }
            int w = Screen.width, h = Screen.height;
            var mode = Screen.fullScreenMode;
            if (_width > 0 && _turns < 20 && (w != _width || h != _height || mode != FullScreenMode.Windowed))   // 20: a screen too small for it
            {
                _turns++;
                bool windowed = mode == FullScreenMode.Windowed;
                bool cut = windowed && _turns > 1 && w <= _width && h <= _height;                  // our own, on a screen too small for it
                if (_own == null || !cut && !(windowed && (w, h) == _test)) _own = (w, h, mode);   // not that of a killed run either: the player's
                _test = cut ? (w, h) : (_width, _height);
                Write();
                Plugin.Logger.LogInfo($"Test window: from {w} x {h} ({mode}) to {_width} x {_height}");
                Screen.SetResolution(_width, _height, FullScreenMode.Windowed);
            }
            if (OnDemandRendering.m_RenderFrameInterval != FramesPerPicture) OnDemandRendering.m_RenderFrameInterval = FramesPerPicture;
            if (_fps <= 0) return;
            if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;
            if (Application.targetFrameRate != _fps) Application.targetFrameRate = _fps;
        }

        /// <summary>The player's own window again; one that had our size from the start stays as it is.</summary>
        internal static void Restore()
        {
            FramesPerPicture = 1;
            OnDemandRendering.m_RenderFrameInterval = 1;
            if (_width <= 0) return;
            _width = 0;
            if (_own is { } own) Screen.SetResolution(own.Width, own.Height, own.Mode);
        }

        /// <summary>The file goes once the player's window is on the screen again: a run that is killed before that leaves the next one what it needs.</summary>
        private static void Forget()
        {
            if (!(_own is { } own) || Screen.width != own.Width || Screen.height != own.Height || Screen.fullScreenMode != own.Mode) return;
            _own = null;
            Write();
        }

        private static void Read()
        {
            try
            {
                if (!File.Exists(Kept)) return;
                var v = Array.ConvertAll(File.ReadAllText(Kept).Trim().Split(' '), int.Parse);
                _test = (v[3], v[4]);
                _own = (v[0], v[1], (FullScreenMode)v[2]);
            }
            catch (Exception e) { Plugin.Logger.LogWarning("Test window: the player's window is not known: " + e.Message); }
        }

        private static void Write()
        {
            try
            {
                if (_own is { } o) { Directory.CreateDirectory(Paths.CachePath); File.WriteAllText(Kept, $"{o.Width} {o.Height} {(int)o.Mode} {_test.Width} {_test.Height}"); }
                else File.Delete(Kept);
            }
            catch (Exception e) { Plugin.Logger.LogWarning("Test window: the player's window is not on disk: " + e.Message); }
        }

        /// <summary>A new size counts from the next frame on, and only a size that counts is kept for the next start: the game closes two seconds later.</summary>
        internal static void Quit()
        {
            if (_quitAt >= 0f) return;
            Restore();
            _quitAt = Time.realtimeSinceStartup + 2f;
        }
    }
}
