using System;

namespace SaltCoop.Core.Sync
{
    // Reference the victim's transmitted snapshots. Never compare clocks between peers.
    public sealed class DuelHistory
    {
        private readonly (bool valid, uint sequence, double sent, float x, float y)[] _sent =
            new (bool, uint, double, float, float)[64];
        private double _lastDodge = double.NegativeInfinity;

        public void Sent(uint sequence, double now, float x, float y) =>
            _sent[sequence % 64] = (true, sequence, now, x, y);

        public void Invulnerable(double now) => _lastDodge = now;

        public bool Accept(uint seen, int heldMs, double now, float x, float y) =>
            Accept(seen, heldMs, now, x, y, out _);

        public bool Accept(uint seen, int heldMs, double now, float x, float y, out bool dodged)
        {
            dodged = false;
            var s = _sent[seen % 64];
            var age = now - s.sent;
            if (!s.valid || s.sequence != seen || age < 0 || age > 0.85 || heldMs < 0 || heldMs > 250) return false;
            // Do not carry a hit across a teleport. The attacker already tested the actual weapon shape.
            var dx = x - s.x;
            var dy = y - s.y;
            if (dx * dx + dy * dy > 400f * 400f) return false;
            // Estimate the return leg after subtracting the attacker's render queue.
            // Give precedence to a dodge during that leg, bounded even on a stalled link.
            double grace = Math.Min(0.18, Math.Max(0, age - heldMs * 0.001) * 0.5);
            dodged = now - _lastDodge <= grace;
            return !dodged;
        }
    }
}
