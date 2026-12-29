using System.Collections.Generic;
using System.Linq;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Core.World
{
    /// <summary>
    /// Decides, per guest, which host monsters to send this tick. A guest hears about the monsters within its active area,
    /// is told once when one leaves that area or disappears, and gets them in packets small enough for one datagram.
    /// </summary>
    public sealed class MonsterReplicator
    {
        private sealed class View
        {
            public readonly HashSet<ushort> Known = new HashSet<ushort>();
        }

        private readonly Dictionary<byte, View> _views = new Dictionary<byte, View>();

        // Kept apart from the views: a guest drops packets with an older sequence, so a view rebuilt after the guest's
        // position went missing for a moment must carry on counting rather than start again at 1.
        private readonly Dictionary<byte, uint> _sequences = new Dictionary<byte, uint>();
        private readonly Dictionary<ushort, GoneReason> _removed = new Dictionary<ushort, GoneReason>();

        /// <summary>Marks a monster as gone; every guest that knew it hears so on the next update.</summary>
        public void Remove(ushort netId, GoneReason reason) => _removed[netId] = reason;

        public IReadOnlyList<(byte player, IMessage message)> Update(IReadOnlyList<MonsterState> all,
            IReadOnlyDictionary<byte, (float x, float y)> clients, ISet<ushort> priority = null)
        {
            var output = new List<(byte, IMessage)>();
            foreach (var gone in _views.Keys.Where(id => !clients.ContainsKey(id)).ToList()) _views.Remove(gone);

            var present = new HashSet<ushort>(all.Select(m => m.NetId));
            foreach (var client in clients)
            {
                if (!_views.TryGetValue(client.Key, out var view)) _views[client.Key] = view = new View();
                var cell = ActiveArea.CellOf(client.Value.x, client.Value.y);
                var cells = new[] { cell };
                var inRange = all.Where(m => !_removed.ContainsKey(m.NetId) &&
                    (priority?.Contains(m.NetId) == true || ActiveArea.IsNear(ActiveArea.CellOf(m.X, m.Y), cells))).ToList();
                if (priority != null) inRange = inRange.OrderByDescending(m => priority.Contains(m.NetId)).ToList();
                var inRangeIds = new HashSet<ushort>(inRange.Select(m => m.NetId));

                _sequences.TryGetValue(client.Key, out var lastSent);
                foreach (var id in view.Known.Where(id => !inRangeIds.Contains(id)).ToList())
                {
                    var reason = _removed.TryGetValue(id, out var r) ? r
                        : present.Contains(id) ? GoneReason.OutOfRange
                        : GoneReason.Removed;
                    output.Add((client.Key, new MonsterGone(id, reason, lastSent)));
                    view.Known.Remove(id);
                }

                for (var i = 0; i < inRange.Count; i += MonsterStates.MaxPerPacket)
                {
                    var batch = inRange.Skip(i).Take(MonsterStates.MaxPerPacket).ToArray();
                    _sequences.TryGetValue(client.Key, out var sequence);
                    _sequences[client.Key] = ++sequence;
                    output.Add((client.Key, new MonsterStates(sequence, batch)));
                }
                view.Known.UnionWith(inRangeIds);
            }

            _removed.Clear();
            return output;
        }
    }
}
