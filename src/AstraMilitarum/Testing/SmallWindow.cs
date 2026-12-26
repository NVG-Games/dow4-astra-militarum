// Test runs that spare the PC: a small window and few frames from the first second on. At the player's own size and without a limit the start and
// the main menu were the heaviest minute of a whole session (126 W and 61 degrees on the graphics card, against 40 to 70 W in the match).
// Unity keeps the last window for the next start, so the player's own goes back before the game quits. Developer test code.
using UnityEngine;
using UnityEngine.Rendering;

namespace AstraMilitarum.Testing
{
    internal static class SmallWindow
    {
        private static int _width, _height, _fps, _turns;
        private static (int Width, int Height, FullScreenMode Mode)? _own;
        private static float _next, _quitAt = -1f;

        /// <summary>Frames of the game per picture on the screen. A match that nobody watches needs one picture a second: the simulation, the interface and
        /// the computer players go on in every frame, the graphics card rests. The setter is not in this build, the engine reads the field.</summary>
        internal static int FramesPerPicture = 1;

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
                Application.Quit();
                return;
            }
            if (now < _next) return;
            _next = now + 1f;
            if (_width > 0 && _turns < 20 && (Screen.width != _width || Screen.height != _height || Screen.fullScreenMode != FullScreenMode.Windowed))   // 20: a screen too small for it
            {
                _turns++;
                if (Screen.fullScreenMode != FullScreenMode.Windowed || Screen.width > _width || Screen.height > _height)   // not our own, cut to a small screen
                    _own = (Screen.width, Screen.height, Screen.fullScreenMode);
                Plugin.Logger.LogInfo($"Test window: from {Screen.width} x {Screen.height} ({Screen.fullScreenMode}) to {_width} x {_height}");
                Screen.SetResolution(_width, _height, FullScreenMode.Windowed);
            }
            if (OnDemandRendering.m_RenderFrameInterval != FramesPerPicture) OnDemandRendering.m_RenderFrameInterval = FramesPerPicture;
            if (_fps <= 0) return;
            if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;
            if (Application.targetFrameRate != _fps) Application.targetFrameRate = _fps;
        }

        /// <summary>The player's own window again. A game that started small and never got another size gets the whole screen, the game's default.</summary>
        internal static void Restore()
        {
            FramesPerPicture = 1;
            OnDemandRendering.m_RenderFrameInterval = 1;
            if (_width <= 0) return;
            var own = _own ?? (Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
            _width = 0;
            Screen.SetResolution(own.Width, own.Height, own.Mode);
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
