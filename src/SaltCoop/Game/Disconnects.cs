using ProjectTower.gamestate;

namespace SaltCoop.Game
{
    /// <summary>
    /// What a guest does when the host falls silent or the session ends under it (design 5.9). A short silence holds the
    /// guest's game still until the host is heard again. Every way out of a session (the host left or was lost, the host
    /// dropped this guest) goes the same road: save, back to the title, look for the room again; from there the save is
    /// opened the tried way, so there is no second way into a host's world.
    /// </summary>
    internal static class Disconnects
    {
        private const double DyingWaitSeconds = 12;
        private static bool _leaving, _quitAsked;
        private static double _leaveFrom;

        /// <summary>On the way out of a session: still in the world, saving and going back to the title.</summary>
        public static bool Leaving => _leaving;

        /// <summary>The world stands still: the host is silent and may yet come back.</summary>
        public static bool Frozen { get; private set; }

        /// <summary>Prefix for the game's world updates (characters, map, game state): skipped while frozen. Menus,
        /// drawing and the session itself go on.</summary>
        public static bool FrozenPrefix() => !Frozen;

        public static void Freeze()
        {
            if (Frozen || !WorldEntry.IsWorldReady) return;
            Frozen = true;
            StatusOverlay.Hold("wait", "房主网络中断，等待重连");
            CoopRuntime.Log.Event("world_frozen");
        }

        public static void Unfreeze()
        {
            if (!Frozen) return;
            Frozen = false;
            StatusOverlay.Release("wait");
            CoopRuntime.Log.Event("world_resumed");
        }

        /// <summary>The session is over for this guest: say why on the screen, save and go back to the title.</summary>
        public static void Leave(string notice)
        {
            Unfreeze();
            StatusOverlay.Hold("left", notice);
            if (!WorldEntry.IsWorldReady) return;
            _leaving = true;
            _quitAsked = false;
            _leaveFrom = CoopRuntime.Now;
        }

        public static void Update(double now)
        {
            // In a host's world again, or in its own with a save opened alone (nobody is looking for a room there): the
            // notice has done its work.
            if (WorldEntry.IsWorldReady && !_leaving && (CoopRuntime.Welcomed || !HomeWorld.Active)) StatusOverlay.Release("left");
            if (!_leaving) return;
            if (!WorldEntry.IsWorldReady)
            {
                if (GameStateManager.gameState != 2) return;
                _leaving = false;
                CoopRuntime.Log.Event("back_at_title");
                // The save the launcher (or a new character) opened is opened again once a host's world is there.
                var slot = WorldEntry.SlotAgain(CoopRuntime.Options.AutoloadSlot);
                if (slot != null) WorldEntry.RequestAutoload(slot.Value);
                return;
            }
            if (_quitAsked) return;
            var c = GameStateManager.GetMainCharacter();
            var alive = c != null && c.hp > 0f && c.dyingFrame <= 0f;
            if (alive)
            {
                // As "quit" in the pause menu: the game saves (the guest's own world, as every guest save) and goes back.
                _quitAsked = WorldEntry.QuitToTitle();
                if (_quitAsked) return;
            }
            // Dying: the game brings the character back and saves by itself; then the above. Never a save of a dying
            // character. If that takes too long, back to the title without a save: the last one stands, whole.
            if (now - _leaveFrom > DyingWaitSeconds)
            {
                GameStateManager.quitGameFrame = 1f;
                _quitAsked = true;
                CoopRuntime.Log.Event("left_without_save", new { alive });
            }
        }
    }
}
