using System;
using System.Collections.Generic;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Core.Sync
{
    /// <summary>
    /// Renders a remote character slightly in the past so it can interpolate between received states. Position and
    /// velocity are blended; discrete fields come from the newer snapshot so animation names are never mixed.
    /// </summary>
    public sealed class SnapshotBuffer
    {
        private const int MaxSnapshots = 64;

        private readonly struct Entry
        {
            public readonly PlayerState State;
            public readonly double Arrival;

            public Entry(PlayerState state, double arrival)
            {
                State = state;
                Arrival = arrival;
            }
        }

        private readonly double _delay;
        private readonly double _maxExtrapolate;
        private readonly float _teleportDistance;
        private readonly List<Entry> _entries = new List<Entry>();

        public SnapshotBuffer(double delaySeconds = 0.1, double maxExtrapolateSeconds = 0.2, float teleportDistance = 400f)
        {
            _delay = delaySeconds;
            _maxExtrapolate = maxExtrapolateSeconds;
            _teleportDistance = teleportDistance;
        }

        public int Count => _entries.Count;

        public void Add(PlayerState state, double arrivalTime)
        {
            if (_entries.Count > 0 && state.Sequence <= _entries[_entries.Count - 1].State.Sequence) return;
            _entries.Add(new Entry(state, arrivalTime));
            if (_entries.Count > MaxSnapshots) _entries.RemoveRange(0, _entries.Count - MaxSnapshots);
        }

        public bool TrySample(double now, out PlayerState sampled)
        {
            sampled = null;
            if (_entries.Count == 0) return false;

            var target = now - _delay;
            var first = _entries[0];
            if (target <= first.Arrival)
            {
                sampled = first.State;
                return true;
            }

            for (var i = 1; i < _entries.Count; i++)
            {
                var newer = _entries[i];
                if (target > newer.Arrival) continue;
                sampled = Blend(_entries[i - 1], newer, target);
                return true;
            }

            sampled = Extrapolate(_entries[_entries.Count - 1], target);
            return true;
        }

        private PlayerState Blend(Entry older, Entry newer, double target)
        {
            var a = older.State;
            var b = newer.State;
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var span = newer.Arrival - older.Arrival;
            if (span <= 0 || Math.Sqrt(dx * dx + dy * dy) > _teleportDistance) return b;

            var t = (float)((target - older.Arrival) / span);
            var blended = WithMotion(b, a.X + dx * t, a.Y + dy * t, a.VelX + (b.VelX - a.VelX) * t, a.VelY + (b.VelY - a.VelY) * t);
            // Walking along the same platform blends too; stepping on or off takes the newer place on it.
            if (b.Platform < 0 || a.Platform != b.Platform) return blended;
            return WithPlatform(blended, b.Platform, a.RelX + (b.RelX - a.RelX) * t, a.RelY + (b.RelY - a.RelY) * t);
        }

        private PlayerState Extrapolate(Entry last, double target)
        {
            var s = last.State;
            var dt = (float)Math.Min(target - last.Arrival, _maxExtrapolate);
            return WithMotion(s, s.X + s.VelX * dt, s.Y + s.VelY * dt, s.VelX, s.VelY);
        }

        private static PlayerState WithMotion(PlayerState s, float x, float y, float velX, float velY) =>
            new PlayerState(s.PlayerId, s.Sequence, x, y, velX, velY, s.Face, s.State, s.AnimName, s.AnimFrame, s.AnimKey, s.Hp,
                s.Platform, s.RelX, s.RelY);

        private static PlayerState WithPlatform(PlayerState s, short platform, float relX, float relY) =>
            new PlayerState(s.PlayerId, s.Sequence, s.X, s.Y, s.VelX, s.VelY, s.Face, s.State, s.AnimName, s.AnimFrame, s.AnimKey, s.Hp,
                platform, relX, relY);
    }
}
