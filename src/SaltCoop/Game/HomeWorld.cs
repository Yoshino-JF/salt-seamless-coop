using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using LootEdit.loot;
using Microsoft.Xna.Framework;
using ProjectTower.player;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// A guest's own world, kept aside while it plays in the host's: the world fields of its save as they were on disk.
    /// Every save the guest writes during the session gets these back, so its world never changes (design 5.8, 7.6).
    /// </summary>
    internal static class HomeWorld
    {
        /// <summary>The world fields of one Player, deep-copied.</summary>
        internal sealed class Fields
        {
            public string[] Flags;
            public int[] Creed, Visits, Npc;
            public int[,] Pilgrim;
            public Vector2 Respawn, SanctuaryRespawn, SaltOwner, StatueVec;
            public int LastSanctuary, Playthrough, SaltTiedUp, StatueAnim, StatueKey, StatueFace, StatueSalt;
            public bool Statue;

            public static Fields From(Player p) => new Fields
            {
                Flags = WorldFlagRules.WorldPart(p.flags),
                Creed = (int[])p.sanctuaryCreed.Clone(),
                Visits = (int[])p.sanctuaryVisitCount.Clone(),
                Pilgrim = (int[,])p.sanctuaryPilgrim.Clone(),
                Npc = (int[])p.npcStanding.Clone(),
                Respawn = p.respawnLoc,
                SanctuaryRespawn = p.sanctuaryRespawnLoc,
                LastSanctuary = p.lastSanctuaryIdx,
                Playthrough = p.playthroughNumber,
                SaltTiedUp = p.saltTiedUp,
                SaltOwner = p.saltOwnerVec,
                // A save read from disk marks its statue as still to be placed; a live one marks it as existing.
                Statue = p.statue.exists || p.needsSaltStatue,
                StatueVec = p.saltStatueVec,
                StatueAnim = p.saltStatueAnim,
                StatueKey = p.saltStatueKey,
                StatueFace = p.saltStatueFace,
                StatueSalt = p.statue.salt,
            };

            /// <summary>SHA-256 over what a save keeps of these fields, so a disk round trip gives the same value.</summary>
            public string Fingerprint()
            {
                var sb = new StringBuilder();
                foreach (var f in Flags) sb.Append(f).Append('\n');
                sb.Append('|').Append(string.Join(",", Creed)).Append('|').Append(string.Join(",", Visits));
                sb.Append('|').Append(string.Join(",", Pilgrim.Cast<int>())).Append('|').Append(string.Join(",", Npc));
                sb.Append('|').Append(V(Respawn)).Append('|').Append(V(SanctuaryRespawn));
                sb.Append('|').Append(LastSanctuary).Append('|').Append(Playthrough);
                // The game only writes the dropped salt while its owner position is set, and the statue only while it exists.
                if (SaltOwner != Vector2.Zero) sb.Append("|salt:").Append(SaltTiedUp).Append('@').Append(V(SaltOwner));
                if (Statue) sb.Append("|statue:").Append(V(StatueVec)).Append(',').Append(StatueAnim).Append(',').Append(StatueKey)
                    .Append(',').Append(StatueFace).Append(',').Append(StatueSalt);
                using (var sha = SHA256.Create())
                    return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()))).Replace("-", "").ToLowerInvariant();
            }

            private static string V(Vector2 v) => v.X.ToString("R", CultureInfo.InvariantCulture) + "," + v.Y.ToString("R", CultureInfo.InvariantCulture);
        }

        private static Fields _home;
        private static HashSet<string> _ownedKeyItems;

        /// <summary>The local player is in the host's world, and its saves must keep the home world.</summary>
        public static bool Active { get; private set; }

        public static int Slot { get; private set; } = -1;

        public static string HomeFingerprint => _home?.Fingerprint();

        /// <summary>Whether the guest's own save held this key item (a key or a rune) when it entered the host's world.</summary>
        public static bool OwnsKeyItem(string name) =>
            _ownedKeyItems != null && (_ownedKeyItems.Contains(KeyItemRules.KeyCategory + ":" + name) || _ownedKeyItems.Contains(KeyItemRules.RuneCategory + ":" + name));

        public static int HomeFlagCount => _home?.Flags.Length ?? 0;

        public static void Capture(Player diskCopy, int slot)
        {
            _home = Fields.From(diskCopy);
            _ownedKeyItems = KeyItemRules.Owned(Items(diskCopy).Select(i => (i.loot.category, i.type, i.loot.name)));
            Slot = slot;
            Active = true;
        }

        /// <summary>A save opened outside a session is the guest's own world again.</summary>
        public static void End()
        {
            Active = false;
            _home = null;
            _ownedKeyItems = null;
            Slot = -1;
        }

        public static string Fingerprint(Player p) => Fields.From(p).Fingerprint();

        /// <summary>
        /// Turns a copy of the running Player, about to be written to disk, back into the guest's own world: home world
        /// flags plus current character flags, and every other world field as it was. Salt the guest dropped in the
        /// host's world is counted back into its salt (design 5.3), and key items found there stay behind (design 5.6).
        /// Only the copy changes; the running Player does not. Returns the names of the key items left behind.
        /// </summary>
        public static string[] RestoreInto(Player copy)
        {
            if (_home == null) return new string[0];
            var leftBehind = DropKeyItems(copy);
            var dropped = copy.saltOwnerVec != Vector2.Zero ? copy.saltTiedUp : 0;
            var statue = copy.statue.exists || copy.needsSaltStatue ? copy.statue.salt : 0;
            copy.salt = WorldFlagRules.SaltToSave(copy.salt, dropped + statue);

            var merged = WorldFlagRules.MergeForSave(_home.Flags, copy.flags);
            copy.flags.Clear();
            copy.flags.AddRange(merged);
            copy.sanctuaryCreed = (int[])_home.Creed.Clone();
            copy.sanctuaryVisitCount = (int[])_home.Visits.Clone();
            copy.sanctuaryPilgrim = (int[,])_home.Pilgrim.Clone();
            copy.npcStanding = (int[])_home.Npc.Clone();
            copy.respawnLoc = _home.Respawn;
            copy.sanctuaryRespawnLoc = _home.SanctuaryRespawn;
            copy.lastSanctuaryIdx = _home.LastSanctuary;
            copy.playthroughNumber = _home.Playthrough;

            copy.saltTiedUp = _home.SaltTiedUp;
            copy.saltOwnerVec = _home.SaltOwner;
            copy.statue.exists = _home.Statue;
            copy.needsSaltStatue = _home.Statue;
            copy.statue.salt = _home.StatueSalt;
            copy.saltStatueVec = _home.StatueVec;
            copy.saltStatueAnim = _home.StatueAnim;
            copy.saltStatueKey = _home.StatueKey;
            copy.saltStatueFace = _home.StatueFace;
            return leftBehind;
        }

        /// <summary>
        /// Empties the copy's inventory slots holding key items it did not own on entering, as the game's own RemoveKeys
        /// does. Runes are recomputed from the inventory on load and never saved, so nothing else needs to change.
        /// </summary>
        private static string[] DropKeyItems(Player copy)
        {
            var inv = copy.playerInv?.inventory;
            if (inv == null || _ownedKeyItems == null) return new string[0];
            var left = new List<string>();
            foreach (var (loot, type, slot) in Items(copy))
            {
                if (!KeyItemRules.ShouldDrop(loot.category, type, loot.name, _ownedKeyItems)) continue;
                left.Add(loot.name);
                inv[slot] = null;
            }
            return left.ToArray();
        }

        /// <summary>Every inventory item with its catalog type (-1 when the catalog has no entry for it).</summary>
        private static IEnumerable<(InvLoot loot, int type, int slot)> Items(Player p)
        {
            var inv = p.playerInv?.inventory;
            if (inv == null) yield break;
            var catalog = LootCatalog.category;
            for (var i = 0; i < inv.Length; i++)
            {
                var l = inv[i];
                if (l == null) continue;
                var type = -1;
                if (catalog != null && l.category >= 0 && l.category < catalog.Length && catalog[l.category]?.loot != null
                    && l.catalogIdx >= 0 && l.catalogIdx < catalog[l.category].loot.Length)
                    type = catalog[l.category].loot[l.catalogIdx].type;
                yield return (l, type, i);
            }
        }
    }
}
