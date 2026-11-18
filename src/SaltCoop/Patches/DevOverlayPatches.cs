using System.Text;
using HarmonyLib;
using MapEdit;
using Microsoft.Xna.Framework;
using ProjectTower;
using ProjectTower.config;
using ProjectTower.gamestate;
using ProjectTower.hud;
using ProjectTower.player;
using SaltCoop.Game;

namespace SaltCoop.Patches
{
    /// <summary>
    /// Test builds, dev-* and smoke profiles only: the test console's hint is drawn at the top of the screen, since the
    /// window title cannot be seen in full screen. The game's Simplified Chinese glyphs are used whatever the game's
    /// language is, then the language is put back.
    /// </summary>
    internal static class DevOverlayPatches
    {
        private const int SimplifiedChinese = 7;

        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(HUD), "Draw", new[] { typeof(Player) }),
                postfix: new HarmonyMethod(typeof(DevOverlayPatches), nameof(DrawPostfix)));
        }

        private static void DrawPostfix(Player p)
        {
            var hint = CoopRuntime.DevHint;
            if (!DevConsole.Enabled || string.IsNullOrEmpty(hint) || p == null || p.ID != GameStateManager.mainPlayerIdx) return;
            var language = ConfigMgr.language;
            var hd = ScrollManager.GetHdFactor();
            ConfigMgr.language = SimplifiedChinese;
            // HUD.Draw already runs inside the game's sprite batch (GameDraw.DrawFinalOverlay), so it is drawn straight in.
            try
            {
                var lines = hint.Split(new[] { " | " }, System.StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i < lines.Length; i++)
                {
                    var loc = new Vector2(ScrollManager.totalScreenSize.X / 2f, (30f + i * 30f) * hd);
                    Text.DrawText(new StringBuilder(lines[i]), loc, new Color(1f, 0.95f, 0.7f, 1f), 0.5f * hd, 1);
                }
            }
            finally
            {
                ConfigMgr.language = language;
                Text.ResetGlyphsLangSelect(language);
            }
        }
    }
}
