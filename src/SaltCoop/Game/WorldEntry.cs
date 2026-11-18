using System;
using System.Linq;
using System.Threading;
using ProjectTower;
using ProjectTower.gamestate;
using ProjectTower.menu.levels;
using ProjectTower.player;

namespace SaltCoop.Game
{
    /// <summary>
    /// World readiness, plus an optional automatic path from the title screen into a save for scripted runs. It walks the
    /// same steps as the menu: press start, wait for the save list, then the special transition that loads the slot.
    /// </summary>
    internal static class WorldEntry
    {
        private const int GameStatePlaying = 1;
        private const int GameStateMenu = 2;
        private const double MenuSettleSeconds = 2;
        private const double SaveListTimeoutSeconds = 30;

        private enum Stage { WaitingForMenu, WaitingForSaves, Loading, Done, Failed }

        private static Stage _stage;
        private static readonly SaltCoop.Core.World.SaveToOpen Saves = new SaltCoop.Core.World.SaveToOpen();

        /// <summary>The slot to open by itself: one asked for while running (a new character, a way back in after the
        /// title), else the launcher's. Not a save the player merely opened by hand (SaveToOpen).</summary>
        public static int? Slot(int? fromOptions) => Saves.Now(fromOptions);

        /// <summary>The save to open again once the session itself has sent the player back to the title.</summary>
        public static int? SlotAgain(int? fromOptions) => Saves.Again(fromOptions);

        /// <summary>The way to play was picked anew: nothing is opened by itself any more.</summary>
        public static void ForgetAsked()
        {
            if (Saves.Forget()) CoopRuntime.Log.Event("autoload_forgotten");
            if (_stage != Stage.Done && _stage != Stage.Failed) _stage = Stage.WaitingForMenu;
            _menuSeenAt = -1;
        }

        /// <summary>The player's save was opened (by hand or by itself).</summary>
        public static void NoteOpened(int slot) => Saves.NoteOpened(slot);

        /// <summary>From the title screen, open this save as picking it in the game's menu does.</summary>
        public static void RequestAutoload(int slot)
        {
            Saves.Ask(slot);
            _stage = Stage.WaitingForMenu;
            _menuSeenAt = -1;
            CoopRuntime.Log.Event("autoload_requested", new { slot });
        }

        /// <summary>Save and go back to the title screen, as choosing "quit" in the game's pause menu and confirming does.</summary>
        public static bool QuitToTitle()
        {
            var p = GameStateManager.GetMainPlayer();
            var menu = p?.menuMgr.menuLevel.OfType<ProjectTower.menu.levels.EndGameYouSure>().FirstOrDefault();
            if (menu == null) return false;
            HarmonyLib.Traverse.Create(menu).Field("selected").SetValue(0);
            menu.Select(p, 0);
            return true;
        }

        private static double _menuSeenAt = -1;
        private static double _pressedAt;

        public static bool IsWorldReady => GameStateManager.gameState == GameStatePlaying && GameStateManager.GetMainCharacter() != null;

        public static void UpdateAutoload(int? slot, double now)
        {
            if (slot == null || _stage == Stage.Done || _stage == Stage.Failed) return;

            if (IsWorldReady)
            {
                _stage = Stage.Done;
                Saves.Done();
                return;
            }

            switch (_stage)
            {
                case Stage.WaitingForMenu:
                    if (!Loader.loaded || GameStateManager.gameState != GameStateMenu) return;
                    if (_menuSeenAt < 0) _menuSeenAt = now;
                    if (now - _menuSeenAt < MenuSettleSeconds) return;
                    var main = PlayerMgr.player[0];
                    main.menuMgr.menuLevel.OfType<PressStart>().First().Select(main, 0);
                    _pressedAt = now;
                    _stage = Stage.WaitingForSaves;
                    CoopRuntime.Log.Event("autoload_pressed_start");
                    break;

                case Stage.WaitingForSaves:
                    var ready = SlotState(slot.Value);
                    if (ready == true)
                    {
                        _stage = Stage.Loading;
                        CoopRuntime.Log.Event("autoload_slot_found", new { slot = slot.Value });
                    }
                    else if (now - _pressedAt > SaveListTimeoutSeconds)
                    {
                        _stage = Stage.Failed;
                        CoopRuntime.Log.Event("autoload_failed", new { slot = slot.Value, reason = "slot not available" });
                        Console.Error.WriteLine("存档槽 " + slot.Value + " 不存在或无法读取");
                    }
                    break;

                case Stage.Loading:
                    // DoSpecialTrans is ignored while another menu transition runs, so repeat until the world starts.
                    var player = GameStateManager.GetMainPlayer();
                    player.dataIdx = slot.Value;
                    player.menuMgr.DoSpecialTrans(1);
                    break;
            }
        }

        private static bool? SlotState(int slot)
        {
            var list = Game1.charSaveList;
            if (list?.charSaveChar == null || slot < 0 || slot >= list.charSaveChar.Length) return false;
            if (!Monitor.TryEnter(list.charSaveSemaphore, 0)) return null;
            try
            {
                var character = list.charSaveChar[slot];
                return character != null && character.exists && !character.deadForever;
            }
            finally
            {
                Monitor.Exit(list.charSaveSemaphore);
            }
        }
    }
}
