namespace SaltCoop.Core.World
{
    /// <summary>
    /// Which save the mod opens by itself from the title screen. Two things were one up to 0.7.2: the save asked for
    /// (by the launcher, by a new character on its way into the host's world, after the session sent the player back
    /// to the title) and the save the player opened last. So a player who had opened a save by hand, found it the wrong
    /// one and went back to the title to pick another was put into the same save again, for ever. A save opened by
    /// hand is only remembered: it is opened again when the session itself sent the player to the title, not when the
    /// player left.
    /// </summary>
    public sealed class SaveToOpen
    {
        private int? _asked, _opened;

        /// <summary>Open this save from the title.</summary>
        public void Ask(int slot) => _asked = slot;

        /// <summary>The asked save is open: nothing is asked for any more.</summary>
        public void Done()
        {
            if (_asked != null) _opened = _opened ?? _asked;
            _asked = null;
        }

        /// <summary>The player picked another way to play: the save asked for is asked for no more. True when one was.</summary>
        public bool Forget()
        {
            var had = _asked != null;
            _asked = null;
            _opened = null;
            return had;
        }

        /// <summary>A save was opened, by hand or by the mod.</summary>
        public void NoteOpened(int slot) => _opened = slot;

        /// <summary>The save to open by itself now: the one asked for, else the launcher's.</summary>
        public int? Now(int? launcher) => _asked ?? launcher;

        /// <summary>The save to open again once the session has sent the player to the title: the one opened last.</summary>
        public int? Again(int? launcher) => _opened ?? _asked ?? launcher;
    }
}
