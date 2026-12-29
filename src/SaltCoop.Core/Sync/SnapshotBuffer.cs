using System;
using System.Collections.Generic;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Core.Sync
{
    /// <summary>
    /// Renders a remote character slightly in the past so it can interpolate between received states. Position and
    /// velocity are blended; discrete fields come from the newer snapshot so animation names are never mixed.
    /// With no newer state it stays at the last one: it never runs ahead of what its owner reported, so it is never
    /// shown (or stood beside) where its owner was not, such as under a floor the owner landed on.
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
        private readonly bool _adaptive;
        private double _extra, _lastSample = double.NaN, _targetExtra;
        public double DelaySeconds => _delay + _extra - _combatAdvance;
        private readonly float _teleportDistance;
        private readonly List<Entry> _entries = new List<Entry>();

        public SnapshotBuffer(double delaySeconds = 0.1, float teleportDistance = 400f, bool adaptive = false)
        {
            _adaptive = adaptive;
            _delay = delaySeconds;
            _teleportDistance = teleportDistance;
        }

        public int Count => _entries.Count;

        /// <summary>The newest state as its owner sent it: where the owner really was, not where it is shown.</summary>
        public PlayerState Latest => _entries.Count == 0 ? null : _entries[_entries.Count - 1].State;

        public void Add(PlayerState state, double arrivalTime)
        {
            if (_entries.Count > 0)
            {
                var last = _entries.Count - 1;
                var previous = _entries[last];
                if (state.Sequence <= previous.State.Sequence) return;
                // One network tick may drain a burst. Interpolating towards its first pose and then
                // immediately switching to its last gives the puppet a spurious vertical kick.
                if (arrivalTime <= previous.Arrival)
                {
                    _entries[last] = new Entry(state, previous.Arrival);
                    return;
                }
                // Aim for one more 30 Hz update beyond the recent peak gap. Ignore loading pauses.
                var gap = arrivalTime - previous.Arrival;
                if (_adaptive && gap < 1)
                    _targetExtra = Math.Max(Math.Max(0, _targetExtra - gap * 0.035),
                        Math.Min(0.10, gap + 1.0 / 30 - _delay));
            }
            _entries.Add(new Entry(state, arrivalTime));
            if (_entries.Count > MaxSnapshots) _entries.RemoveRange(0, _entries.Count - MaxSnapshots);
        }

        public double HeldSeconds(uint sequence, double now)
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
                if (_entries[i].State.Sequence == sequence) return Math.Max(0, now - _entries[i].Arrival);
            return double.PositiveInfinity;
        }

        private double _combatAdvance;
        public bool TrySample(double now, out PlayerState sampled, bool combat = false)
        {
            sampled = null;
            if (_entries.Count == 0) return false;

            if (_adaptive)
            {
                // Never rewind the playhead when adding delay. Ease back toward the normal delay more slowly.
                var dt = double.IsNaN(_lastSample) ? 0 : Math.Max(0, Math.Min(0.1, now - _lastSample));
                _lastSample = now;
                _extra += Math.Max(-dt * 0.05, Math.Min(dt * 0.25, _targetExtra - _extra));
                // Keep a larger safety margin under jitter. Ease out without replaying older positions.
                var goal = combat ? Math.Max(0, Math.Min(_delay - 0.05, 0.05 - _extra)) : 0;
                _combatAdvance += Math.Max(-dt * 0.25, Math.Min(dt * 0.25, goal - _combatAdvance));
            }
            var target = now - DelaySeconds;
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

            sampled = _entries[_entries.Count - 1].State;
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

        private static PlayerState WithMotion(PlayerState s, float x, float y, float velX, float velY) =>
            new PlayerState(s.PlayerId, s.Sequence, x, y, velX, velY, s.Face, s.State, s.AnimName, s.AnimFrame, s.AnimKey, s.Hp,
                s.Platform, s.RelX, s.RelY, s.UpsideDown);

        private static PlayerState WithPlatform(PlayerState s, short platform, float relX, float relY) =>
            new PlayerState(s.PlayerId, s.Sequence, s.X, s.Y, s.VelX, s.VelY, s.Face, s.State, s.AnimName, s.AnimFrame, s.AnimKey, s.Hp,
                platform, relX, relY, s.UpsideDown);
    }
}
