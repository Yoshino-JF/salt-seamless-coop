namespace SaltCoop.Core.World
{
    /// <summary>
    /// The ending is the host's (design 5.1, recon M4/M5): only the host's game starts one, and it tells the guests, who
    /// see its words and hear its music, then save and go back to their titles while the host watches the credits and
    /// starts the world anew. A guest's own game never starts an ending: the game's credits strip the character of its
    /// keys and world flags and write that to its save.
    /// </summary>
    public static class EndingRules
    {
        private const string Good = "coop:ending:good", Bad = "coop:ending:bad";

        /// <summary>The game starts the good ending for a player who has fallen below this height.</summary>
        public const float EdgeY = 47500f;

        /// <summary>
        /// The game's ending runs sixty seconds to the host's credits, where the guests are let go. A guest still in the
        /// ending this long after it began stops waiting for that.
        /// </summary>
        public const float GuestGivesUpAtSeconds = 120f;

        /// <summary>The host's ending goes out under a name no map sequence has, so games without this rule ignore it.</summary>
        public static string NameOf(bool good) => good ? Good : Bad;

        /// <summary>Whether a sequence name is the host's ending. One named by a guest is not taken.</summary>
        public static bool TryRead(string name, byte fromPlayer, out bool good)
        {
            good = name == Good;
            return fromPlayer == 0 && (name == Good || name == Bad);
        }

        public static bool PastTheEdge(float y) => y > EdgeY;
    }
}
