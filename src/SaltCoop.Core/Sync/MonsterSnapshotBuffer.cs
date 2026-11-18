using System;
using System.Collections.Generic;
using System.Linq;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Core.Sync
{
    /// <summary>
    /// The monster counterpart of SnapshotBuffer: shows each monster slightly in the past and interpolates its position.
    /// Animation, health and flags come from the newer snapshot. Sequences are the MonsterStates packet sequences.
    /// </summary>
    public sealed class MonsterSnapshotBuffer
    {
        private const int MaxSnapshots = 32;

        private readonly struct Entry
        {
            public readonly MonsterState State;
            public readonly uint Sequence;
            public readonly double Arrival;

            public Entry(MonsterState state, uint sequence, double arrival)
            {
                State = state;
                Sequence = sequence;
                Arrival = arrival;
            }
        }

        private readonly double _delay;
        private readonly double _maxExtrapolate;
        private readonly float _teleportDistance;
        private readonly Dictionary<ushort, List<Entry>> _entries = new Dictionary<ushort, List<Entry>>();
        private readonly Dictionary<ushort, uint> _goneUpTo = new Dictionary<ushort, uint>();

        public MonsterSnapshotBuffer(double delaySeconds = 0.1, double maxExtrapolateSeconds = 0.2, float teleportDistance = 400f)
        {
            _delay = delaySeconds;
            _maxExtrapolate = maxExtrapolateSeconds;
            _teleportDistance = teleportDistance;
        }

        public IEnumerable<ushort> Ids => _entries.Keys;

        public void Add(MonsterState state, uint sequence, double arrival)
        {
            if (_goneUpTo.TryGetValue(state.NetId, out var gone))
            {
                if (sequence <= gone) return;
                _goneUpTo.Remove(state.NetId);
            }
            if (!_entries.TryGetValue(state.NetId, out var list)) _entries[state.NetId] = list = new List<Entry>();
            if (list.Count > 0 && sequence <= list[list.Count - 1].Sequence) return;
            list.Add(new Entry(state, sequence, arrival));
            if (list.Count > MaxSnapshots) list.RemoveRange(0, list.Count - MaxSnapshots);
        }

        public bool TrySample(ushort netId, double now, out MonsterState sampled)
        {
            sampled = null;
            if (!_entries.TryGetValue(netId, out var list) || list.Count == 0) return false;

            var target = now - _delay;
            if (target <= list[0].Arrival)
            {
                sampled = list[0].State;
                return true;
            }
            for (var i = 1; i < list.Count; i++)
            {
                if (target > list[i].Arrival) continue;
                sampled = Blend(list[i - 1], list[i], target);
                return true;
            }
            sampled = Extrapolate(list[list.Count - 1], target);
            return true;
        }

        public void Forget(ushort netId) => _entries.Remove(netId);

        /// <summary>Forgets a monster that is gone, and ignores its snapshots up to this sequence that are read late.</summary>
        public void Forget(ushort netId, uint upToSequence)
        {
            _entries.Remove(netId);
            _goneUpTo[netId] = upToSequence;
        }

        public IEnumerable<ushort> StaleIds(double now, double timeoutSeconds) =>
            _entries.Where(e => e.Value.Count > 0 && now - e.Value[e.Value.Count - 1].Arrival > timeoutSeconds).Select(e => e.Key).ToList();

        private MonsterState Blend(Entry older, Entry newer, double target)
        {
            var a = older.State;
            var b = newer.State;
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var span = newer.Arrival - older.Arrival;
            if (span <= 0 || Math.Sqrt(dx * dx + dy * dy) > _teleportDistance) return b;
            var t = (float)((target - older.Arrival) / span);
            return WithMotion(b, a.X + dx * t, a.Y + dy * t, a.VelX + (b.VelX - a.VelX) * t, a.VelY + (b.VelY - a.VelY) * t);
        }

        private MonsterState Extrapolate(Entry last, double target)
        {
            var s = last.State;
            var dt = (float)Math.Min(target - last.Arrival, _maxExtrapolate);
            return WithMotion(s, s.X + s.VelX * dt, s.Y + s.VelY * dt, s.VelX, s.VelY);
        }

        private static MonsterState WithMotion(MonsterState s, float x, float y, float velX, float velY) =>
            new MonsterState(s.NetId, s.MonsterIdx, x, y, velX, velY, s.Face, s.State, s.AnimIdx, s.AnimKey, s.AnimFrame, s.Hp,
                s.MaxHp, s.Flags, s.TargetPlayer, s.Spawnin);
    }
}
