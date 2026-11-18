using System.Collections.Generic;
using System.Linq;

namespace SaltCoop.Core.World
{
    /// <summary>
    /// A monster that holds another monster (0.7.3): the marauders and sailors on the opening's ship fence and die in
    /// pairs. The game draws the holder from the held one's animation, through the link between the two; a guest's
    /// mirrors had no such link, so the marauder stood idle while the sailor fenced the air. The host names the pairs
    /// (holder, held) it has, and a guest links its mirrors the same way. It goes out as a sequence under a name no map
    /// sequence has, so games without this rule ignore it.
    /// </summary>
    public static class HoldSignal
    {
        private const string Prefix = "coop:holds:";

        /// <summary>All the pairs there are now (none: the bare prefix), in one order whatever order they come in.</summary>
        public static string NameOf(IEnumerable<KeyValuePair<ushort, ushort>> pairs) =>
            Prefix + string.Join(",", pairs.OrderBy(p => p.Key).ThenBy(p => p.Value).Select(p => p.Key + "-" + p.Value));

        public static bool TryRead(string name, out KeyValuePair<ushort, ushort>[] pairs)
        {
            pairs = null;
            if (name == null || !name.StartsWith(Prefix)) return false;
            var text = name.Substring(Prefix.Length);
            var list = new List<KeyValuePair<ushort, ushort>>();
            if (text.Length > 0)
            {
                foreach (var part in text.Split(','))
                {
                    var ids = part.Split('-');
                    if (ids.Length != 2 || !ushort.TryParse(ids[0], out var holder) || !ushort.TryParse(ids[1], out var held) || holder == held) return false;
                    list.Add(new KeyValuePair<ushort, ushort>(holder, held));
                }
            }
            pairs = list.ToArray();
            return true;
        }
    }
}
