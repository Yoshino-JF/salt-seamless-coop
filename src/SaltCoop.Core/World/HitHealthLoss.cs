using System;

namespace SaltCoop.Core.World
{
    /// <summary>
    /// The health a hit takes at once, worked out the way the game's HitDamage.Damage does from a hit's attack values:
    /// each damage type after the target's own defense against it; fire and lightning take a quarter at once (the rest
    /// burns later), poison only builds up. The attack values alone are more than the target loses whenever it has any
    /// defense, so a guest that showed them as lost would show kills the host never sees.
    /// </summary>
    public static class HitHealthLoss
    {
        private const int Fire = 2, Lightning = 3, Poison = 5;

        /// <param name="attack">The hit's attack value per damage type (HitManager.hVal).</param>
        /// <param name="adjusted">The target's damage after its defense, for a value and a damage type.</param>
        public static float Immediate(float[] attack, Func<float, int, float> adjusted)
        {
            var total = 0f;
            for (var k = 0; k < attack.Length; k++)
            {
                if (!(attack[k] > 0f) || k == Poison) continue;
                var damage = adjusted(attack[k], k);
                if (!(damage > 0f)) continue;
                total += k == Fire || k == Lightning ? damage * 0.25f : damage;
            }
            return total;
        }
    }
}
