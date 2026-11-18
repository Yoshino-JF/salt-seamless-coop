using System.Collections.Generic;
using System.Linq;

namespace SaltCoop.Core.World
{
    /// <summary>
    /// A guest takes home everything it found in the host's world except key items: keys, and the rune items that unlock
    /// movement (design 5.6). Key items it owned before the session stay. Items are told apart by inventory category and
    /// name; a rune is a category 3 item whose catalog entry has type 2, as the game's own UpdateRunes reads it.
    /// </summary>
    public static class KeyItemRules
    {
        public const int KeyCategory = 6;
        public const int RuneCategory = 3;
        public const int RuneType = 2;

        public static bool IsKeyItem(int category, int lootType) =>
            category == KeyCategory || (category == RuneCategory && lootType == RuneType);

        /// <summary>The key items among a save's inventory, as (category, catalog type, name).</summary>
        public static HashSet<string> Owned(IEnumerable<(int category, int lootType, string name)> items) =>
            new HashSet<string>(items.Where(i => IsKeyItem(i.category, i.lootType)).Select(i => Id(i.category, i.name)));

        public static bool ShouldDrop(int category, int lootType, string name, ISet<string> owned) =>
            IsKeyItem(category, lootType) && !owned.Contains(Id(category, name));

        private static string Id(int category, string name) => category + ":" + (name ?? "");
    }
}
