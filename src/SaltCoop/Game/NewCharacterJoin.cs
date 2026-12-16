using System.Linq;
using System.Reflection;
using HarmonyLib;
using ProjectTower;
using ProjectTower.gamestate;
using ProjectTower.menu;
using ProjectTower.menu.levels;
using ProjectTower.player;

namespace SaltCoop.Game
{
    /// <summary>
    /// A guest's new character joins the host at once (design 5.1). See the game half below; the first half is the test
    /// tool that makes a character without hands on the menus.
    /// </summary>
    internal static class NewCharacterJoin
    {
        private const int GameStateMenu = 2;
        private const double SaveListSeconds = 3;
        private static readonly MethodInfo FreeSlot = AccessTools.Method(typeof(CharSaveList), "GetFreeSlot");
        private static double _smokePressedAt = -1;
        private static bool _smokeDone;

        /// <summary>Test builds: a new character was asked for at the title (smoke request new-character).</summary>
        public static bool SmokeAsked;

        /// <summary>--smoke-new-character: press start, wait for the save list, then start a new game in the first free slot.</summary>
        public static void SmokeUpdate(double now, bool mayStart)
        {
            if (_smokeDone || !mayStart || !Loader.loaded || GameStateManager.gameState != GameStateMenu) return;
            var p = PlayerMgr.player[0];
            if (_smokePressedAt < 0)
            {
                p.menuMgr.menuLevel.OfType<PressStart>().First().Select(p, 0);
                _smokePressedAt = now;
                return;
            }
            if (now - _smokePressedAt < SaveListSeconds) return;
            var slot = (int)FreeSlot.Invoke(Game1.charSaveList, null);
            if (slot < 0)
            {
                _smokeDone = true;
                CoopRuntime.Log.Event("smoke_new_character_failed", new { reason = "no free slot" });
                return;
            }
            p.dataIdx = slot;
            if (CoopRuntime.HostWorld != null) p.isEnhanced = CoopRuntime.HostWorld.Enhanced;
            // Ignored while another menu transition runs, so repeated until the game starts (NewGameMade ends it).
            p.menuMgr.DoSpecialTrans(0);
        }

        // The game half. A new game does not pass the point where a save is opened, which is where a guest's own world is
        // set aside and the host's put in (WorldPatches.SaveLoadPostfix). Doing that swap inside a running new game
        // would be a second, untried way in; instead the new character is saved as the game saves it, the game goes
        // back to the title, and the save is opened the tried way. The player sees a few seconds of title screen.
        private const double SettleSeconds = 1.5, GiveUpSeconds = 20;
        private const string HoldKey = "newchar";
        private static int _slot = -1;
        private static double _madeAt;
        private static bool _quitting;

        /// <summary>A new character is on its way into the host's world: it is not put out of the session meanwhile.</summary>
        public static bool Pending => _slot >= 0;

        /// <summary>
        /// Game1.Draw postfix, under the mod's lines. The way leads through the title screen for a few seconds, which
        /// looked like being thrown out (owner, 2026-11-17): the picture is black until the character stands in the
        /// host's world, with the line that says what is going on.
        /// </summary>
        public static void DrawCover()
        {
            if (!Pending) return;
            if (ProjectTower.SpriteTools.sprite == null || !Loader.loaded || Game1.nullTex == null) return;
            var size = MapEdit.ScrollManager.totalScreenSize;
            ProjectTower.SpriteTools.BeginAlpha();
            try
            {
                ProjectTower.SpriteTools.sprite.Draw(Game1.nullTex, Microsoft.Xna.Framework.Vector2.Zero, new Microsoft.Xna.Framework.Rectangle(0, 0, 1, 1),
                    Microsoft.Xna.Framework.Color.Black, 0f, Microsoft.Xna.Framework.Vector2.Zero, size, Microsoft.Xna.Framework.Graphics.SpriteEffects.None, 1f);
            }
            finally
            {
                ProjectTower.SpriteTools.End();
            }
        }

        /// <summary>NewGameManager.NewGame postfix.</summary>
        public static void NewGamePostfix(Player p)
        {
            if (p == null || p.ID != GameStateManager.mainPlayerIdx) return;
            if ((CoopRuntime.Options.SmokeNewCharacter || SmokeAsked) && !_smokeDone)
            {
                _smokeDone = true;
                CoopRuntime.Log.Event("smoke_new_character", new { slot = p.dataIdx, enhanced = p.isEnhanced });
            }
            var world = CoopRuntime.HostWorld;
            if (CoopRuntime.Options.Role != SaltCoop.Core.SessionRole.Join || !CoopRuntime.Welcomed || world == null) return;
            // The same checks an existing save gets on opening; a refused one stays in its own new world, alone.
            if (p.isEnhanced != world.Enhanced || p.IsRandomized() || world.Randomized) return;
            _slot = p.dataIdx;
            _madeAt = CoopRuntime.Now;
            _quitting = false;
            StatusOverlay.Hold(HoldKey, "正在把新角色带进房主的世界");
            CoopRuntime.Log.Event("new_character_made", new { slot = _slot });
        }

        /// <summary>Every frame while one is pending.</summary>
        public static void Update(double now)
        {
            if (!Pending) return;
            if (WorldEntry.IsWorldReady)
            {
                if (HomeWorld.Active)
                {
                    // In the host's world: done.
                    Done("new_character_joined");
                    return;
                }
                if (_quitting) return;
                // Its first save is written by the game's own save queue; then back to the title as "quit" does.
                if (now - _madeAt < SettleSeconds || ProjectTower.storage.StorageJobMgr.busy) return;
                if (!WorldEntry.QuitToTitle())
                {
                    Done("new_character_stuck");
                    return;
                }
                _quitting = true;
                CoopRuntime.Log.Event("new_character_back_to_title", new { slot = _slot });
                return;
            }
            if (_quitting && GameStateManager.gameState == GameStateMenu)
            {
                _quitting = false;
                _madeAt = now;
                WorldEntry.RequestAutoload(_slot);
                return;
            }
            // Left at the title without getting in (the session ended meanwhile, the save could not be read).
            if (!_quitting && now - _madeAt > GiveUpSeconds) Done("new_character_gave_up");
        }

        private static void Done(string eventName)
        {
            CoopRuntime.Log.Event(eventName, new { slot = _slot });
            _slot = -1;
            StatusOverlay.Release(HoldKey);
        }
    }
}
