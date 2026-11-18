using System;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Core.World
{
    /// <summary>
    /// The host's ruling on a sanctuary as a guest reports it (design 5.7). Anyone may claim an unclaimed sanctuary and
    /// call pilgrims to one the team holds; a held sanctuary cannot be given another creed or emptied by a teammate, and a
    /// report made from an older view (a guest that only rested) cannot take back what the host has since gained.
    /// </summary>
    public static class SanctuaryRules
    {
        /// <param name="current">The sanctuary in the host's world now.</param>
        /// <param name="incoming">The sanctuary as the guest has it.</param>
        /// <param name="accepted">False when the result differs from the guest's: the guest is sent the result to put it right.</param>
        public static SanctuaryState Merge(SanctuaryState current, SanctuaryState incoming, out bool accepted)
        {
            SanctuaryState merged;
            if (current.Creed == 0 && incoming.Creed != 0)
            {
                // The first claim of an unclaimed sanctuary stands as it is.
                merged = new SanctuaryState(current.Index, incoming.Creed, Math.Max(current.VisitCount, incoming.VisitCount), (int[])incoming.Pilgrim.Clone());
            }
            else
            {
                var pilgrims = (int[])current.Pilgrim.Clone();
                var visits = current.VisitCount;
                if (incoming.Creed == current.Creed)
                {
                    for (var k = 0; k < pilgrims.Length && k < incoming.Pilgrim.Length; k++)
                    {
                        if (pilgrims[k] == 0) pilgrims[k] = incoming.Pilgrim[k];
                    }
                    visits = Math.Max(visits, incoming.VisitCount);
                }
                merged = new SanctuaryState(current.Index, current.Creed, visits, pilgrims);
            }
            accepted = merged.Equals(incoming);
            return merged;
        }

        /// <summary>Whether the sanctuary's characters must be made again: its creed or its pilgrims changed, not only its visits.</summary>
        public static bool NeedsRebuild(SanctuaryState before, SanctuaryState after)
        {
            if (before.Creed != after.Creed) return true;
            for (var k = 0; k < before.Pilgrim.Length && k < after.Pilgrim.Length; k++)
            {
                if (before.Pilgrim[k] != after.Pilgrim[k]) return true;
            }
            return false;
        }
    }
}
