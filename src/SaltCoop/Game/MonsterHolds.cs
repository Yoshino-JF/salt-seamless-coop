using System.Collections.Generic;
using System.Linq;
using ProjectTower.character;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// Monsters that hold monsters (HoldSignal). Host: the pairs among the monsters it reports go out when they change
    /// and now and then while there are any. Guest: its mirrors are linked the same way, so the game draws the holder
    /// from the held one's animation as it does on the host; a pair no longer named is unlinked.
    /// </summary>
    internal static class MonsterHolds
    {
        private const double CheckSeconds = 0.25, RepeatSeconds = 2, StaleSeconds = 6;

        /// <summary>The game's mark of a monster that the map makes together with a marauder holding it: the ship's sailors.</summary>
        private const int SailorFlags = 5;

        private static string _told;
        private static double _toldAt, _checkedAt = -1;

        /// <summary>Host, every frame in the world.</summary>
        public static void UpdateHost(double now)
        {
            var capture = CoopRuntime.Capture;
            if (capture == null || now - _checkedAt < CheckSeconds) return;
            _checkedAt = now;
            var pairs = new List<KeyValuePair<ushort, ushort>>();
            foreach (var c in CharMgr.character)
            {
                if (c == null || !c.exists || c.playerIdx > -1 || c.grabbing < 0 || c.grabbing >= CharMgr.character.Length) continue;
                var held = CharMgr.character[c.grabbing];
                if (held == null || !held.exists || held.playerIdx > -1 || held.grabbedBy != c.ID) continue;
                if (MonsterEdit.monsters.MonsterCatalog.catalog[held.monsterIdx].flags == SailorFlags)
                {
                    // In a session the ship has the marauders without the sailors they fence with and kill (owner,
                    // 2026-11-17): that scene is drawn through the link of each pair, which a guest's mirrors could
                    // not be made to show rightly (0.7.3, 0.7.4). The marauder stands free, an ordinary enemy.
                    c.grabbing = -1;
                    held.grabbedBy = -1;
                    held.exists = false;
                    CoopRuntime.Log.Event("sailor_sent_away", new { sailor = held.ID, marauder = c.ID, x = c.loc.X, y = c.loc.Y });
                    continue;
                }
                if (capture.TryGetNetId(c, out var holderId) && capture.TryGetNetId(held, out var heldId)) pairs.Add(new KeyValuePair<ushort, ushort>(holderId, heldId));
            }
            var name = HoldSignal.NameOf(pairs);
            var changed = name != (_told ?? HoldSignal.NameOf(new KeyValuePair<ushort, ushort>[0]));
            if (!changed && (pairs.Count == 0 || now - _toldAt < RepeatSeconds)) return;
            CoopRuntime.SendSequence(name);
            _told = name;
            _toldAt = now;
            if (changed) CoopRuntime.Log.Event("monster_holds", new { pairs = pairs.Select(p => p.Key + "-" + p.Value).ToArray() });
        }

        private static KeyValuePair<ushort, ushort>[] _heard = new KeyValuePair<ushort, ushort>[0];
        private static double _heardAt;
        private static readonly HashSet<KeyValuePair<ushort, ushort>> Linked = new HashSet<KeyValuePair<ushort, ushort>>();

        /// <summary>True when the sequence was the word about holds (it is no map sequence). Only the host's counts.</summary>
        public static bool OnSequence(SequenceFired q)
        {
            if (!HoldSignal.TryRead(q.Name, out var pairs)) return false;
            if (q.FromPlayer != 0 || !CoopRuntime.InHostWorld) return true;
            _heard = pairs;
            _heardAt = CoopRuntime.Now;
            return true;
        }

        /// <summary>Guest, every frame in the world, after the mirrors moved.</summary>
        public static void UpdateGuest(double now)
        {
            var mirrors = CoopRuntime.Mirrors;
            if (mirrors == null) return;
            // The host repeats the pairs while there are any: silence for long means there are none (or no host).
            var pairs = _heard.Length > 0 && now - _heardAt > StaleSeconds ? new KeyValuePair<ushort, ushort>[0] : _heard;

            foreach (var gone in Linked.Where(l => !pairs.Contains(l) || !Fencing(mirrors, l)).ToArray())
            {
                Linked.Remove(gone);
                var had = mirrors.TryGetMirror(gone.Key, out var holder);
                var hadHeld = mirrors.TryGetMirror(gone.Value, out var held);
                if (had && hadHeld && holder.grabbing == held.ID) holder.grabbing = -1;
                if (had && hadHeld && held.grabbedBy == holder.ID) held.grabbedBy = -1;
                CoopRuntime.Log.Event("mirror_hold_ended", new { holder = gone.Key, held = gone.Value, anim = hadHeld ? held.anim.animName : null });
            }
            foreach (var pair in pairs)
            {
                if (!Fencing(mirrors, pair)) continue;
                mirrors.TryGetMirror(pair.Key, out var holder);
                mirrors.TryGetMirror(pair.Value, out var held);
                holder.grabbing = held.ID;
                held.grabbedBy = holder.ID;
                if (Linked.Add(pair)) CoopRuntime.Log.Event("mirror_hold", new { holder = pair.Key, held = pair.Value });
            }
        }

        private const string FencingAnim = "banim";

        /// <summary>
        /// The pair is linked only while the held one fences (the animation the game starts such a pair in). Linked
        /// through the killing that follows, neither of the two was drawn on the guest (0.7.3, owner's test and the
        /// pictures of 2026-11-17; why is not known): there the mirrors stand by themselves, as they did before 0.7.3.
        /// </summary>
        private static bool Fencing(MirrorManager mirrors, KeyValuePair<ushort, ushort> pair) =>
            mirrors.TryGetMirror(pair.Key, out _) && mirrors.TryGetMirror(pair.Value, out var held) && held.anim.animName == FencingAnim;

        public static void Reset()
        {
            _told = null;
            _heard = new KeyValuePair<ushort, ushort>[0];
            Linked.Clear();
        }
    }
}
