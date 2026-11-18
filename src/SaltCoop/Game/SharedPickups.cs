using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using LootEdit.loot;
using Microsoft.Xna.Framework;
using ProjectTower.gamestate;
using ProjectTower.map;
using ProjectTower.map.pickups;
using ProjectTower.player;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// Fixed items reach everyone online (design 5.6). The first player to take a chest's, a sack's or a named enemy's item
    /// tells the others, who get the same items straight into their inventory with the game's own pickup notice, and lose
    /// their own copy of the pickup. Nobody is left without it, nobody gets it twice. Players who join later get nothing
    /// that was taken before.
    /// </summary>
    internal static class SharedPickups
    {
        private static readonly MethodInfo DropAndPickup = AccessTools.Method(typeof(PickupMgr), "DropAndPickup");
        private static PickupLedger _ledger = new PickupLedger();

        /// <summary>A new session: nothing taken yet.</summary>
        public static void Begin() => _ledger = new PickupLedger();

        /// <summary>Test builds: these flags were taken back, so their items can be taken and shared again.</summary>
        public static void Forget(IEnumerable<string> flags) => _ledger.Forget(flags);

        /// <summary>The local player took a flagged item; before and after are their counts of each item.</summary>
        public static void OnLocalTake(string flag, string[] items, bool alreadyPickedUp, int[] before, int[] after)
        {
            if (!CoopRuntime.InSession || !_ledger.OnLocalTake(flag, alreadyPickedUp)) return;
            var shared = items.Take(ItemsTaken.MaxItems).ToArray();
            CoopRuntime.SendItemsTaken(flag, shared);
            CoopRuntime.Log.Event("items_taken_sent", new { flag, items = shared, before, after });
        }

        public static void OnRemoteTake(ItemsTaken m)
        {
            var p = GameStateManager.GetMainPlayer();
            // Nobody in a world to give it to: nothing is kept for later either (design 5.6).
            if (p == null || !WorldEntry.IsWorldReady || MapMgr.pickupMgr == null) return;
            if (!_ledger.OnRemoteTake(m.Flag))
            {
                CoopRuntime.Log.Event("items_grant_ignored", new { from = m.FromPlayer, flag = m.Flag });
                return;
            }
            // The taker's world flags follow a moment later; applied now, this machine's own sack or chest is open at once
            // and cannot be opened for a second copy in between.
            if (SharedLoot.IsMapItem(m.Flag)) WorldSync.ApplyFlags(m.FromPlayer, new[] { m.Flag, m.Flag + "_pkp" });
            var known = Known(m.Flag, m.Items);
            var removed = RemoveLocalCopies(m.Flag);
            var before = Counts(p, known);
            if (known.Length > 0) DropAndPickup.Invoke(MapMgr.pickupMgr, new object[] { known, null });
            CoopRuntime.Log.Event("items_granted", new { from = m.FromPlayer, flag = m.Flag, items = known, before, after = Counts(p, known), removed });
        }

        /// <summary>Guest: a named enemy of the host's dropped its item; the same pickup falls here, for whoever is here.</summary>
        public static void OnFixedDrop(FixedDrop m)
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null || !WorldEntry.IsWorldReady || MapMgr.pickupMgr == null) return;
            if (_ledger.Knows(m.Flag) || p.flags.Contains(m.Flag + "_pkp")) return;
            var known = Known(m.Flag, m.Items);
            if (known.Length == 0) return;
            MapMgr.pickupMgr.Drop(known, new Vector2(m.X, m.Y), m.Flag);
            CoopRuntime.Log.Event("fixed_drop_spawned", new { flag = m.Flag, items = known });
        }

        /// <summary>A loot item's name as a drop line ("name" or "name/count").</summary>
        public static string DropName(InvLoot l)
        {
            if (l == null || l.category < 0 || l.category >= LootCatalog.category.Length) return null;
            var loot = LootCatalog.category[l.category].loot;
            if (l.catalogIdx < 0 || l.catalogIdx >= loot.Length) return null;
            return loot[l.catalogIdx].name + (l.count > 1 ? "/" + l.count : "");
        }

        /// <summary>How many of each item (drop lines) the player carries.</summary>
        public static int[] Counts(Player p, string[] items)
        {
            var inventory = p.playerInv?.inventory;
            return items.Select(item =>
            {
                var name = item.Split('/')[0];
                return inventory == null ? 0 : inventory.Where(l => l != null && l.catalogIdx > -1 && DropName(l)?.Split('/')[0] == name).Sum(l => l.count);
            }).ToArray();
        }

        /// <summary>The game throws on a name it does not know, so only known items are given or dropped.</summary>
        private static string[] Known(string flag, string[] items)
        {
            var known = items.Where(item =>
            {
                var check = new InvLoot();
                check.InitFromName(item.Split('/')[0]);
                if (check.catalogIdx > -1) return true;
                CoopRuntime.Log.Event("items_grant_skipped", new { flag, name = item });
                return false;
            }).ToArray();
            return known;
        }

        private static int RemoveLocalCopies(string flag)
        {
            var removed = 0;
            foreach (var pickup in MapMgr.pickupMgr.pickup)
            {
                if (pickup == null || !pickup.exists || pickup.flag != flag) continue;
                pickup.exists = false;
                removed++;
            }
            return removed;
        }
    }
}
