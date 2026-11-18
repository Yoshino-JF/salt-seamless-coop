namespace SaltCoop.Core.World
{
    /// <summary>
    /// The captain on the opening's ship is stabbed by a marauder at the end of his talk (0.7.1). The game makes that
    /// marauder on the machine of whoever talked; a guest's machine makes no monsters, so there nothing happened and the
    /// talk began again for ever, and a talk on the host left the guests' captains standing. The talker's word goes to
    /// the host, whose game makes the marauder, and the host's word lets every guest's own captain fall. It goes out
    /// as a sequence under a name no map sequence has, so games without this rule ignore it.
    /// </summary>
    public static class StabSignal
    {
        private const string Prefix = "coop:stab:";

        /// <summary>The story NPC is named by the index of its dialog, the same on every machine.</summary>
        public static string NameOf(short dialog) => Prefix + dialog;

        public static bool TryRead(string name, out short dialog)
        {
            dialog = -1;
            if (name == null || !name.StartsWith(Prefix)) return false;
            return short.TryParse(name.Substring(Prefix.Length), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out dialog);
        }

        /// <summary>The host takes a guest's word only while that guest holds the talk with this NPC.</summary>
        public static bool HostTakes(byte? holder, byte fromPlayer) => holder != null && holder.Value == fromPlayer;
    }
}
