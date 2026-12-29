using HarmonyLib;
using Microsoft.Xna.Framework;
using ProjectTower;
using ProjectTower.gamestate;
using SaltCoop.Core;

namespace SaltCoop.Patches
{
    /// <summary>Per-frame hook on the game's main thread.</summary>
    internal static class FramePatches
    {
        private static bool _started;
        private static bool _contentLoaded;
        private static readonly FrameGuard FrameGuard = new FrameGuard(CoopRuntime.OnFrameFailed);

        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Game1), "Update", new[] { typeof(GameTime) }),
                postfix: new HarmonyMethod(typeof(FramePatches), nameof(UpdatePostfix)));
            // A guest waiting for a silent host: the world's own updates stand still (Disconnects).
            var frozen = new HarmonyMethod(typeof(SaltCoop.Game.Disconnects), nameof(SaltCoop.Game.Disconnects.FrozenPrefix));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.character.CharMgr), "Update", new[] { typeof(float) }), frozen);
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.map.MapMgr), "Update", System.Type.EmptyTypes), frozen);
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.gamestate.GameStateManager), "Update", System.Type.EmptyTypes), frozen);
            harmony.Patch(AccessTools.Method(typeof(Game1), "Draw", new[] { typeof(GameTime) }),
                postfix: new HarmonyMethod(typeof(FramePatches), nameof(DrawPostfix)));
        }

        private static double _marksFailedAt = -100;

        /// <summary>
        /// Test builds: the game reads the real mouse wherever it is on the screen, also with its window hidden, so a
        /// click of whoever sits at the machine picked lines of the title menu in the middle of a test (2026-11-17).
        /// </summary>
        private static bool MousePrefix()
        {
            if (!CoopRuntime.Options.SmokeInput) return true;
            ProjectTower.hud.MouseMgr.isClick = false;
            ProjectTower.hud.MouseMgr.isRightClick = false;
            ProjectTower.hud.MouseMgr.isActive = false;
            return false;
        }

        /// <summary>The game's way out (Game1.OnExiting) shuts Steam down first: the session says goodbye before that.</summary>
        public static void ApplyExit(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.hud.MouseMgr), "Update"),
                new HarmonyMethod(typeof(FramePatches), nameof(MousePrefix)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.steam.SteamServiceMgr), "Close"),
                new HarmonyMethod(typeof(CoopRuntime), nameof(CoopRuntime.BeforeSteamCloses)));
        }

        private static void DrawPostfix()
        {
            // The mod's own lines first, so a test picture shows them too.
            // Each on its own: a teammate's mark that cannot be drawn must not take the status lines with it.
            try
            {
                SaltCoop.Game.TeammateMarks.Draw();
            }
            catch (System.Exception e)
            {
                if (CoopRuntime.Now - _marksFailedAt > 10)
                {
                    _marksFailedAt = CoopRuntime.Now;
                    CoopRuntime.Log.Event("teammate_marks_failed", new { message = e.Message });
                }
            }
            try
            {
                SaltCoop.Game.NewCharacterJoin.DrawCover();
                SaltCoop.Game.StatusOverlay.Draw();
            }
            catch (System.Exception e)
            {
                CoopRuntime.Log.Event("status_draw_failed", new { message = e.Message });
            }
            if (CoopRuntime.Options.SmokeInput)
            {
                SaltCoop.Game.SmokeDuel.Drawn();
                SaltCoop.Game.SmokeShot.OnDraw(CoopRuntime.Now);
            }
        }

        private static void UpdatePostfix(GameTime gameTime)
        {
            if (!_started)
            {
                _started = true;
                CoopRuntime.Log.Event("game_started");
            }
            if (!_contentLoaded && Loader.loaded)
            {
                _contentLoaded = true;
                CoopRuntime.Log.Event("content_loaded");
            }
            FrameGuard.Run(CoopRuntime.OnFrame);
        }
    }
}
