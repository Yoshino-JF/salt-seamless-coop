using System;

namespace SaltCoop.Core.Protocol
{
    // Only a Duel envelope interprets HitReport.NetId as a player seat.
    public readonly struct Duel : IMessage
    {
        public readonly byte From;
        public readonly bool Active;
        public readonly HitReport Strike;
        public readonly uint SeenSequence;
        public readonly ushort HeldMs;

        public Duel(byte from, bool active, HitReport strike = null, uint seenSequence = 0, ushort heldMs = 0)
        {
            From = from;
            Active = active;
            Strike = strike;
            SeenSequence = seenSequence;
            HeldMs = heldMs;
        }

        public bool Valid
        {
            get
            {
                if (From >= 4) return false;
                var h = Strike;
                if (h == null) return true;
                if (!Active || HeldMs > 250 || h.AttackerId != From || h.NetId == From || h.NetId >= 4 || h.ParticleType < 0 ||
                    h.ParticleType >= 180 || h.Damage == null || h.Damage.Length != HitReport.DamageCount ||
                    !(Math.Abs(h.X) < 1000000 && Math.Abs(h.Y) < 1000000 && Math.Abs(h.Poise) < 10000 &&
                      Math.Abs(h.BigHit) < 10000) || h.ParticleFlags < -1 || h.ParticleFlags > 4096) return false;
                foreach (var v in h.Damage)
                    if (!(v >= 0 && v <= 10000)) return false;
                return true;
            }
        }
    }
}
