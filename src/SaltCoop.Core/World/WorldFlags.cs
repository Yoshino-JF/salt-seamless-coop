using System;
using System.Collections.Generic;
using System.Linq;

namespace SaltCoop.Core.World
{
    /// <summary>
    /// The game keeps world progress and a few character records in one list of flags. Character flags are recognised by
    /// prefix: challenge progress, the hardcore death mark and worker items. Everything else belongs to the world.
    /// </summary>
    public static class WorldFlagRules
    {
        private static readonly string[] CharacterPrefixes = { "ch@n_", "_#_DED4EVAR_#_", "#wi#_" };

        // Choices that are each player's own, not the world's: having chosen a creed with the old man on the shore, and
        // the answer given to the dark gatekeeper (shared, one player's "no" shut the creed to everyone for good).
        private static readonly HashSet<string> PersonalChoices = new HashSet<string> { "chose_creed", "dark_talk_good", "dark_talk_bad" };

        public static bool IsCharacterFlag(string flag) =>
            flag != null && (PersonalChoices.Contains(flag) || CharacterPrefixes.Any(p => flag.StartsWith(p, StringComparison.Ordinal)));

        public static string[] WorldPart(IEnumerable<string> flags) => flags.Where(f => f != null && !IsCharacterFlag(f)).ToArray();

        public static string[] CharacterPart(IEnumerable<string> flags) => flags.Where(IsCharacterFlag).ToArray();

        /// <summary>
        /// The flags a guest's save gets: the world flags of its own world as they were before the session, then the
        /// character flags it has now. Each keeps its order; nothing appears twice.
        /// </summary>
        public static List<string> MergeForSave(IEnumerable<string> homeFlags, IEnumerable<string> runtimeFlags)
        {
            var seen = new HashSet<string>();
            var result = new List<string>();
            foreach (var f in WorldPart(homeFlags).Concat(CharacterPart(runtimeFlags)))
            {
                if (seen.Add(f)) result.Add(f);
            }
            return result;
        }

        /// <summary>Salt a guest dropped in the host's world goes back to the guest when it saves (design 5.3).</summary>
        public static int SaltToSave(int runtimeSalt, int runtimeTiedUp) => runtimeSalt + Math.Max(0, runtimeTiedUp);
    }

    /// <summary>
    /// Finds world flags that appeared in a flag list since the last look, however they were added. Each flag is reported
    /// once; flags written from the network are marked known first so they are not sent back.
    /// </summary>
    public sealed class WorldFlagTracker
    {
        private readonly HashSet<string> _known;

        public WorldFlagTracker(IEnumerable<string> initial)
        {
            _known = new HashSet<string>(initial ?? Enumerable.Empty<string>());
        }

        public string[] TakeNew(IReadOnlyList<string> current)
        {
            List<string> added = null;
            for (var i = 0; i < current.Count; i++)
            {
                var f = current[i];
                if (f == null || WorldFlagRules.IsCharacterFlag(f) || !_known.Add(f)) continue;
                (added ?? (added = new List<string>())).Add(f);
            }
            return added?.ToArray() ?? new string[0];
        }

        public void MarkKnown(IEnumerable<string> flags)
        {
            foreach (var f in flags) _known.Add(f);
        }

        /// <summary>Flags taken back: when they are set again, they are new again.</summary>
        public void Forget(IEnumerable<string> flags)
        {
            foreach (var f in flags) _known.Remove(f);
        }
    }
}
