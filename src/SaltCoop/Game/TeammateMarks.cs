using System.Collections.Generic;
using System.Text;
using MapEdit;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ProjectTower;
using ProjectTower.character;
using ProjectTower.config;
using ProjectTower.gamestate;
using ProjectTower.hud;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// Who is who and where (recon M1; the game has no map): a teammate in the picture carries its name over its head; one
    /// out of sight is shown at the edge of the picture as its own head in a small frame (owner, 2026-11-16: the
    /// character's head, as other co-op games show a distant teammate), an arrow in its direction, its name and how far
    /// it is. Drawn after the game's own picture, like the status lines.
    /// </summary>
    internal static class TeammateMarks
    {
        private const int SimplifiedChinese = 7;
        // From a character's feet (its place) up to just over its head, and to the middle of its head, in world units.
        private const float HeadHeight = 135f, HeadMiddle = 97f;
        private const float Margin = 90f, FrameHalf = 34f, HeadScale = 1f;

        private static readonly Color[] Colors =
        {
            new Color(1f, 0.85f, 0.4f, 1f), new Color(0.5f, 0.9f, 1f, 1f), new Color(0.6f, 1f, 0.6f, 1f), new Color(1f, 0.65f, 0.85f, 1f),
        };

        // What was last written down for each teammate: in the picture or at its edge.
        private static readonly Dictionary<byte, bool> Logged = new Dictionary<byte, bool>();

        public static void Draw()
        {
            var puppets = CoopRuntime.Puppets;
            if (puppets == null || puppets.Count == 0 || !WorldEntry.IsWorldReady) return;
            if (SpriteTools.sprite == null || !Loader.loaded || Game1.nullTex == null) return;
            var me = GameStateManager.GetMainCharacter();
            if (me == null) return;
            // The game's words on black (the opening's, "washed ashore"): nothing of the world shows, nor do the marks.
            if (GameStateManager.wordsFrame > 0f) return;

            var language = ConfigMgr.language;
            var hd = ScrollManager.GetHdFactor();
            var size = ScrollManager.screenSize;
            ConfigMgr.language = SimplifiedChinese;
            SpriteTools.BeginAlpha();
            try
            {
                foreach (var (id, name, x, y, c) in puppets.Teammates)
                {
                    var at = ScrollManager.GetScreenLoc(new Vector2(x, y - HeadHeight), 0);
                    var place = TeammateMarkers.Place(at.X, at.Y, size.X, size.Y, Margin * hd);
                    var color = Colors[id % Colors.Length];
                    var meters = TeammateMarkers.Meters(x - me.loc.X, y - me.loc.Y);
                    if (place.OnScreen)
                    {
                        Text.DrawText(new StringBuilder(name ?? ""), new Vector2(place.X, place.Y), color, 0.4f * hd, 1);
                    }
                    else
                    {
                        var middle = new Vector2(place.X, place.Y);
                        var half = FrameHalf * hd;
                        var along = new Vector2((float)System.Math.Cos(place.Angle), (float)System.Math.Sin(place.Angle));
                        DrawFrame(middle, half, color, hd);
                        if (c != null) DrawHead(c, middle, half, hd);
                        DrawArrow(middle + along * (half + 30f * hd), place.Angle, color, hd);
                        // The words go under the frame, or over it where the arrow points down, and never run off the sides.
                        var words = new Vector2(MathHelper.Clamp(middle.X, 130f * hd, size.X - 130f * hd), middle.Y + half + 16f * hd);
                        if (along.Y > 0.3f || words.Y > size.Y - 24f * hd) words.Y = middle.Y - half - 22f * hd;
                        Text.DrawText(new StringBuilder((name ?? "") + "  " + meters + "\u7c73"), words, color, 0.4f * hd, 1);
                    }
                    if (!Logged.TryGetValue(id, out var was) || was != place.OnScreen)
                    {
                        Logged[id] = place.OnScreen;
                        CoopRuntime.Log.Event("teammate_mark", new { id, name, onScreen = place.OnScreen, x = place.X, y = place.Y, angle = place.Angle, meters, head = c != null });
                    }
                }
            }
            finally
            {
                SpriteTools.End();
                ConfigMgr.language = language;
                Text.ResetGlyphsLangSelect(language);
            }
        }

        /// <summary>Forgotten when the session ends, so the next one writes its marks down again.</summary>
        public static void Reset() => Logged.Clear();

        private static void Fill(Vector2 topLeft, Vector2 size, Color color) =>
            SpriteTools.sprite.Draw(Game1.nullTex, topLeft, new Rectangle(0, 0, 1, 1), color, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);

        // A dark plate with a rim in the teammate's colour.
        private static void DrawFrame(Vector2 middle, float half, Color color, float hd)
        {
            var rim = 3f * hd;
            Fill(middle - new Vector2(half + rim), new Vector2((half + rim) * 2f), color);
            Fill(middle - new Vector2(half), new Vector2(half * 2f), new Color(0.07f, 0.07f, 0.09f, 0.92f));
        }

        /// <summary>
        /// The teammate's own character, as it looks and moves right now, drawn small through a window the size of the
        /// frame so only its head and shoulders show. The game's character drawing ends and begins sprite batches of its
        /// own, which drops any clipping set on a batch; the viewport clips whatever is drawn.
        /// </summary>
        private static void DrawHead(Character c, Vector2 middle, float half, float hd)
        {
            var device = SpriteTools.sprite.GraphicsDevice;
            var whole = device.Viewport;
            var window = new Rectangle((int)(middle.X - half), (int)(middle.Y - half), (int)(half * 2f), (int)(half * 2f));
            window = Rectangle.Intersect(window, whole.Bounds);
            if (window.Width <= 0 || window.Height <= 0) return;
            SpriteTools.End();
            try
            {
                device.Viewport = new Viewport(window);
                SpriteTools.BeginAlpha();
                var scale = HeadScale * hd;
                // Its feet go below the window, so that the middle of its head is the middle of the window.
                var feet = new Vector2(middle.X - window.X, middle.Y - window.Y + HeadMiddle * scale);
                c.draw.Draw(feet, scale, false);
                SpriteTools.End();
            }
            finally
            {
                device.Viewport = whole;
                SpriteTools.BeginAlpha();
            }
        }

        // An arrowhead: two strokes back from the tip, dark under light so it shows on any background.
        private static void DrawArrow(Vector2 tip, float angle, Color color, float hd)
        {
            foreach (var (thick, shade) in new[] { (9f, new Color(0f, 0f, 0f, 0.8f)), (5f, color) })
                foreach (var side in new[] { -1f, 1f })
                    SpriteTools.sprite.Draw(Game1.nullTex, tip, new Rectangle(0, 0, 1, 1), shade, angle + MathHelper.Pi + side * 0.6f,
                        new Vector2(0f, 0.5f), new Vector2(22f * hd, thick * hd), SpriteEffects.None, 1f);
        }
    }
}
