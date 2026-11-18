using System;
using System.Collections.Generic;

namespace SaltCoop.Core.World
{
    /// <summary>
    /// Network ids for host monsters. Map monsters use their map entity index, which matches on every machine running the
    /// same map. Everything else (summons, riders, hatchlings) gets an id from 0x8000 up, remembered per character slot
    /// and generation so that a slot reused by a new monster never inherits the old id.
    /// </summary>
    public sealed class NetIdTable
    {
        public const ushort FirstSpawnedId = 0x8000;

        private readonly Dictionary<(int slot, int generation), ushort> _assigned = new Dictionary<(int, int), ushort>();
        private readonly HashSet<ushort> _inUse = new HashSet<ushort>();
        private ushort _next = FirstSpawnedId;

        public ushort GetOrAssign(int mapIdx, int slot, int generation)
        {
            if (mapIdx >= 0)
            {
                if (mapIdx >= FirstSpawnedId) throw new ArgumentOutOfRangeException(nameof(mapIdx), mapIdx, "Map index collides with spawned ids");
                return (ushort)mapIdx;
            }

            if (_assigned.TryGetValue((slot, generation), out var known)) return known;
            if (_inUse.Count >= ushort.MaxValue - FirstSpawnedId + 1) throw new InvalidOperationException("No free spawned monster id");

            // Ids are handed out in a ring so a released one is not reused until all others have been.
            while (_inUse.Contains(_next)) Advance();
            var id = _next;
            Advance();
            _assigned[(slot, generation)] = id;
            _inUse.Add(id);
            return id;
        }

        public void Release(int slot, int generation)
        {
            if (!_assigned.TryGetValue((slot, generation), out var id)) return;
            _assigned.Remove((slot, generation));
            _inUse.Remove(id);
        }

        private void Advance() => _next = _next == ushort.MaxValue ? FirstSpawnedId : (ushort)(_next + 1);
    }
}
