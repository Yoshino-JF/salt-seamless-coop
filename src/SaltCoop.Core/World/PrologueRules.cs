namespace SaltCoop.Core.World
{
    /// <summary>
    /// The opening's ship (phase 7A). It is two layers of the one map, and the game's only way off it is the words
    /// "washed ashore": for a player who dies there, and for everyone once the ship's boss falls. Each game runs that by
    /// itself, so a guest standing beside the host when the boss falls would stay on the ship: the host tells the guests,
    /// and a guest still on the ship goes the game's own way ashore.
    /// </summary>
    public static class PrologueRules
    {
        /// <summary>Goes out under a name no map sequence has, so games without this rule ignore it.</summary>
        public const string AshoreName = "coop:ashore";

        public static bool IsShipLayer(int layer) => layer == 6 || layer == 7;

        /// <summary>Whether a sequence name is the host's way ashore. One named by a guest is not taken.</summary>
        public static bool IsAshore(string name, byte fromPlayer) => fromPlayer == 0 && name == AshoreName;

        /// <summary>
        /// "Washed ashore" is not played through: the game holds its owner at the first key for as long as the owner's
        /// own words show, which no other machine knows. A puppet playing it by itself got up before its owner, and
        /// was then pulled back to lie again (owner's test, 0.8.0): its pose is taken from the owner's each time.
        /// </summary>
        public static bool PoseIsTheOwners(string anim) => anim == "ashore";

        /// <summary>A guest follows the host ashore only from the ship, and not while its own words already show.</summary>
        public static bool GuestGoesAshore(bool onShip, bool wordsShowing) => onShip && !wordsShowing;
    }
}
