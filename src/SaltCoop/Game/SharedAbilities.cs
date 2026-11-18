using System.Linq;
using HarmonyLib;
using ProjectTower.gamestate;
using ProjectTower.player;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Game
{
    /// <summary>
    /// A guest in the host's world borrows the host's movement runes and keys (design 5.6). Runes are never saved, and
    /// keys are only answered when a door asks, so nothing borrowed reaches the guest's inventory or save.
    /// </summary>
    internal static class SharedAbilities
    {
        private const double HostCheckSeconds = 1;
        private const int KeyCategory = 6;

        private static readonly AccessTools.FieldRef<PlayerInv, Player> InvOwner = AccessTools.FieldRefAccess<PlayerInv, Player>("p");

        private static HostAbilities _sent, _borrowed;
        private static double _nextCheck;

        /// <summary>Host: sends its runes and keys when they change, and to everyone when a guest joins.</summary>
        public static void UpdateHost(double now, bool force)
        {
            if (!force && now < _nextCheck) return;
            _nextCheck = now + HostCheckSeconds;
            var p = GameStateManager.GetMainPlayer();
            if (p == null || !WorldEntry.IsWorldReady) return;
            var current = Capture(p);
            if (!force && current.Equals(_sent)) return;
            _sent = current;
            CoopRuntime.Broadcast(current);
            CoopRuntime.Log.Event("abilities_sent", new { runes = current.RunesMask, keys = current.Keys });
        }

        public static HostAbilities Capture(Player p)
        {
            byte mask = 0;
            for (var i = 0; i < p.runes.Length && i < 8; i++)
                if (p.runes[i]) mask |= (byte)(1 << i);
            var keys = p.playerInv.inventory.Where(l => l != null && l.category == KeyCategory).Select(l => l.name).Distinct()
                .OrderBy(n => n).Take(HostAbilities.MaxKeys).ToArray();
            return new HostAbilities(mask, keys);
        }

        /// <summary>Guest: the host's latest runes and keys.</summary>
        public static void OnReceived(HostAbilities a)
        {
            _borrowed = a;
            var p = GameStateManager.GetMainPlayer();
            if (p != null && HomeWorld.Active) MergeRunes(p);
        }

        public static void Clear() => _borrowed = null;

        private static bool _mergedThisLoad;

        /// <summary>A new map was loaded: merge again once the guest stands in it.</summary>
        public static void OnWorldReset() => _mergedThisLoad = false;

        /// <summary>Guest: the host's runes usually arrive at the title screen, before there is a world to merge them into.</summary>
        public static void UpdateGuest()
        {
            if (_mergedThisLoad || _borrowed == null || !WorldEntry.IsWorldReady) return;
            var p = GameStateManager.GetMainPlayer();
            if (!Borrowing(p)) return;
            _mergedThisLoad = true;
            MergeRunes(p);
        }

        private static bool Borrowing(Player p) => _borrowed != null && HomeWorld.Active && p != null && p.ID == GameStateManager.mainPlayerIdx;

        private static void MergeRunes(Player p)
        {
            if (!Borrowing(p)) return;
            for (var i = 0; i < p.runes.Length && i < 8; i++)
                if ((_borrowed.RunesMask & (1 << i)) != 0) p.runes[i] = true;
            CoopRuntime.Log.Event("runes_merged", new { hostMask = _borrowed.RunesMask, runes = Capture(p).RunesMask });
        }

        /// <summary>The game recomputes runes from the inventory; add the host's back on top.</summary>
        public static void AfterUpdateRunes(PlayerInv inv) => MergeRunes(InvOwner(inv));

        /// <summary>A door asked for a key the guest does not carry: the host's key opens it too.</summary>
        public static bool HostHasKey(PlayerInv inv, string key) => Borrowing(InvOwner(inv)) && _borrowed.Keys.Contains(key);
    }
}
