using System.Collections.Generic;
using System.Text;
using MapEdit;
using Microsoft.Xna.Framework;
using ProjectTower;
using ProjectTower.config;
using ProjectTower.gamestate;
using ProjectTower.hud;

namespace SaltCoop.Game
{
    /// <summary>
    /// What the mod has to tell the player, drawn at the top of the game's picture: the window title cannot be seen in
    /// full screen. A line, never a dialog to confirm: a dialog takes the player's keys while the world goes on. It is
    /// drawn on every screen (title, menus, the world) after the game has drawn its own, with the game's Simplified
    /// Chinese glyphs whatever the game's language is.
    /// </summary>
    internal static class StatusOverlay
    {
        private const int SimplifiedChinese = 7, MaxNotices = 2;
        private static readonly List<(string key, string text)> Held = new List<(string, string)>();
        private static readonly List<(string text, double until)> Notices = new List<(string, double)>();
        private static readonly HashSet<string> Drawn = new HashSet<string>();

        /// <summary>A passing note: shown for some seconds.</summary>
        public static void Notice(string text, double seconds = 4)
        {
            Notices.RemoveAll(n => n.text == text);
            Notices.Add((text, CoopRuntime.Now + seconds));
            while (Notices.Count > MaxNotices) Notices.RemoveAt(0);
        }

        /// <summary>A standing state under a name: shown until released or replaced.</summary>
        public static void Hold(string key, string text)
        {
            var i = Held.FindIndex(h => h.key == key);
            if (i >= 0 && Held[i].text == text) return;
            if (i >= 0) Held[i] = (key, text);
            else Held.Add((key, text));
        }

        public static void Release(string key)
        {
            var i = Held.FindIndex(h => h.key == key);
            if (i < 0) return;
            if (Drawn.Remove(Held[i].text)) CoopRuntime.Log.Event("status_cleared", new { text = Held[i].text, key });
            Held.RemoveAt(i);
        }

        /// <summary>Game1.Draw postfix: the picture is finished; the lines go on top.</summary>
        public static void Draw()
        {
            var now = CoopRuntime.Now;
            for (var i = Notices.Count - 1; i >= 0; i--)
            {
                if (now < Notices[i].until) continue;
                CoopRuntime.Log.Event("status_cleared", new { text = Notices[i].text });
                Drawn.Remove(Notices[i].text);
                Notices.RemoveAt(i);
            }
            if (Held.Count == 0 && Notices.Count == 0) return;
            if (SpriteTools.sprite == null || !Loader.loaded) return;

            var language = ConfigMgr.language;
            var hd = ScrollManager.GetHdFactor();
            // Below the test console's own lines, where there are any.
            var top = DevConsole.Enabled && !string.IsNullOrEmpty(CoopRuntime.DevHint) && WorldEntry.IsWorldReady ? 100f : 30f;
            ConfigMgr.language = SimplifiedChinese;
            SpriteTools.BeginAlpha();
            try
            {
                var line = 0;
                foreach (var (_, text) in Held) DrawLine(text, "state", top, line++, hd);
                foreach (var (text, _) in Notices) DrawLine(text, "notice", top, line++, hd);
            }
            finally
            {
                SpriteTools.End();
                ConfigMgr.language = language;
                Text.ResetGlyphsLangSelect(language);
            }
        }

        private static void DrawLine(string text, string kind, float top, int line, float hd)
        {
            var loc = new Vector2(ScrollManager.totalScreenSize.X / 2f, (top + line * 30f) * hd);
            Text.DrawText(new StringBuilder(text), loc, new Color(1f, 0.95f, 0.7f, 1f), 0.5f * hd, 1);
            if (Drawn.Add(text)) CoopRuntime.Log.Event("status_drawn", new { text, kind });
        }
    }
}
