using System;
using System.Collections.Generic;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Core.World
{
    public enum HitVerdict { Accept, UnknownMonster, AlreadyDead, TooFar, TooFrequent, BadValues }

    /// <summary>
    /// The host's sanity check on a guest's hit report: the monster must exist and be alive, the attacker must be close to
    /// it, and one attacker cannot land more than a set number of hits per second. Friends are trusted beyond that.
    /// </summary>
    public sealed class HitValidator
    {
        private readonly double _maxDistance;
        private readonly int _maxPerSecond;
        private readonly int _particleTypes;
        private readonly Dictionary<byte, Queue<double>> _recent = new Dictionary<byte, Queue<double>>();

        public HitValidator(double maxDistance = 1500, int maxPerSecond = 20, int particleTypes = int.MaxValue)
        {
            _maxDistance = maxDistance;
            _maxPerSecond = maxPerSecond;
            _particleTypes = particleTypes;
        }

        public HitVerdict Check(HitReport hit, bool monsterExists, bool monsterAlive, (float x, float y) attacker,
            (float x, float y) monster, double now)
        {
            // Values from the wire go straight into the game's hit code, so anything it could not index or compute is refused.
            if ((hit.ParticleType < 0 && !hit.IsThorns) || hit.ParticleType >= _particleTypes || !IsFinite(hit.Poise) || !IsFinite(hit.BigHit)
                || hit.Damage == null || hit.Damage.Length != HitReport.DamageCount || !AllFinite(hit.Damage)) return HitVerdict.BadValues;
            if (!monsterExists) return HitVerdict.UnknownMonster;
            if (!monsterAlive) return HitVerdict.AlreadyDead;
            var dx = attacker.x - monster.x;
            var dy = attacker.y - monster.y;
            if (Math.Sqrt(dx * dx + dy * dy) > _maxDistance) return HitVerdict.TooFar;

            if (!_recent.TryGetValue(hit.AttackerId, out var times)) _recent[hit.AttackerId] = times = new Queue<double>();
            while (times.Count > 0 && now - times.Peek() >= 1.0) times.Dequeue();
            if (times.Count >= _maxPerSecond) return HitVerdict.TooFrequent;
            times.Enqueue(now);
            return HitVerdict.Accept;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool AllFinite(float[] values)
        {
            foreach (var v in values)
            {
                if (!IsFinite(v)) return false;
            }
            return true;
        }
    }
}
