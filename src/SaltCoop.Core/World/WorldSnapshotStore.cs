using System.Collections.Generic;
using System.Linq;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Core.World
{
    /// <summary>
    /// The host's world as a guest last heard it: the snapshot from joining, updated with every later flag and sanctuary
    /// change, so that loading a save again after returning to the title uses the current world.
    /// </summary>
    public sealed class WorldSnapshotStore
    {
        public WorldSnapshot Current { get; private set; }

        public void Set(WorldSnapshot snapshot) => Current = snapshot;

        public void Clear() => Current = null;

        public void AddFlags(IEnumerable<string> flags)
        {
            if (Current == null || flags == null) return;
            var known = new HashSet<string>(Current.Flags);
            var added = flags.Where(f => f != null && known.Add(f)).ToArray();
            if (added.Length == 0) return;
            Current = Current.With(flags: Current.Flags.Concat(added).ToArray());
        }

        public void RemoveFlags(IEnumerable<string> flags)
        {
            if (Current == null || flags == null) return;
            var gone = new HashSet<string>(flags.Where(f => f != null));
            if (!Current.Flags.Any(gone.Contains)) return;
            Current = Current.With(flags: Current.Flags.Where(f => !gone.Contains(f)).ToArray());
        }

        public void SetSanctuary(SanctuaryState state)
        {
            if (Current == null || state == null || state.Index >= Current.Sanctuaries.Length) return;
            var sanctuaries = (SanctuaryState[])Current.Sanctuaries.Clone();
            sanctuaries[state.Index] = state;
            Current = Current.With(sanctuaries: sanctuaries);
        }
    }
}
