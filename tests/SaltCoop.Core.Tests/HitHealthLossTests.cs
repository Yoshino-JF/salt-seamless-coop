using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class HitHealthLossTests
    {
        // Damage types as the game numbers them: 0 physical, 2 fire, 3 lightning, 5 poison, 6 blade split.
        private static float[] Attack(params (int type, float value)[] values)
        {
            var a = new float[10];
            foreach (var (type, value) in values) a[type] = value;
            return a;
        }

        [Fact]
        public void PhysicalBlow_LosesWhatIsLeftAfterDefense()
        {
            // 2026-11-13: the guest took the raw attack value off a summoned monster with defense and showed a kill the host
            // never saw (155.9 predicted, 134.3 lost).
            Assert.Equal(120f, HitHealthLoss.Immediate(Attack((0, 150f)), (v, k) => v * 200f / (50f + 200f)), 3);
        }

        [Fact]
        public void FireAndLightning_LoseAQuarterAtOnce()
        {
            Assert.Equal(10f, HitHealthLoss.Immediate(Attack((2, 20f), (3, 20f)), (v, k) => v));
        }

        [Fact]
        public void FireAndLightning_TakeTheirQuarterAfterDefense()
        {
            Assert.Equal(20f * 0.5f * 0.25f + 40f * 0.25f * 0.25f, HitHealthLoss.Immediate(Attack((2, 20f), (3, 40f)), (v, k) => k == 2 ? v * 0.5f : v * 0.25f), 4);
        }

        [Fact]
        public void HolyAndDark_LoseInFull()
        {
            Assert.Equal(30f, HitHealthLoss.Immediate(Attack((8, 10f), (9, 20f)), (v, k) => v), 4);
        }

        [Fact]
        public void Poison_LosesNothingAtOnce()
        {
            Assert.Equal(0f, HitHealthLoss.Immediate(Attack((5, 80f)), (v, k) => v));
        }

        [Fact]
        public void MixedBlow_AddsEveryTypeAfterItsOwnDefense()
        {
            var loss = HitHealthLoss.Immediate(Attack((0, 100f), (6, 40f), (2, 40f), (5, 30f)), (v, k) => k == 0 ? v / 2f : v);
            Assert.Equal(50f + 40f + 10f, loss, 3);
        }

        [Fact]
        public void NothingLeftAfterDefense_LosesNothing()
        {
            Assert.Equal(0f, HitHealthLoss.Immediate(Attack((0, 50f), (1, -5f)), (v, k) => v - 60f));
        }
    }
}
