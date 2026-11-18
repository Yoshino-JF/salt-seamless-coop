namespace SaltCoop.Core.World
{
    /// <summary>
    /// A guest held by a monster (recon C1): the grab is judged on the guest's machine, on its mirror, so the guest tells
    /// the host when one starts and ends, and the host's monster holds the guest's puppet meanwhile. It goes out as a
    /// sequence under a name no map sequence has, so games without this rule ignore it.
    /// </summary>
    public static class GrabSignal
    {
        private const string Prefix = "coop:grab:";

        /// <summary>
        /// The monster, the animation it holds with and the key frame it is at (the game lets go of a held player in a
        /// frame that does not show one, so the host's monster must be in a frame that does), and whether the hold starts
        /// or ends.
        /// </summary>
        public static string NameOf(ushort netId, string anim, int key, bool start) => Prefix + netId + ":" + (anim ?? "") + ":" + key + ":" + (start ? "1" : "0");

        /// <summary>
        /// The host's check on a guest's word that a monster holds it, as on a guest's blows (HitValidator): the guest
        /// must be near the monster, and one guest cannot start holds in quick succession (each start puts the host's
        /// monster into the hold again).
        /// </summary>
        public const double MaxDistance = 1500, MinSecondsBetweenStarts = 1;

        public static bool MayStart(double distance, double secondsSinceLastStart) =>
            distance <= MaxDistance && secondsSinceLastStart >= MinSecondsBetweenStarts;

        public static bool TryRead(string name, out ushort netId, out string anim, out int key, out bool start)
        {
            netId = 0;
            anim = null;
            key = 0;
            start = false;
            if (name == null || !name.StartsWith(Prefix)) return false;
            var parts = name.Substring(Prefix.Length).Split(':');
            if (parts.Length != 4 || !ushort.TryParse(parts[0], out netId) || !int.TryParse(parts[2], out key) || key < 0 || (parts[3] != "1" && parts[3] != "0")) return false;
            anim = parts[1];
            start = parts[3] == "1";
            return true;
        }
    }
}
