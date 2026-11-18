using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class HitValidatorTests
    {
        private static HitReport Hit(byte attacker = 1, ushort netId = 7) =>
            new HitReport(attacker, netId, new float[10], 0, 1, 0, 0, 5, 0, 0, 0);

        [Fact]
        public void ThornsOnAMonster_AreAccepted()
        {
            var thorns = HitReport.Thorns(1, 7, 0, 12.5f, 100f, 50f);
            Assert.True(thorns.IsThorns);
            Assert.Equal(12.5f, thorns.Damage[0]);
            Assert.Equal(HitVerdict.Accept, new HitValidator(particleTypes: 300).Check(thorns, true, true, (0, 0), (100, 0), 1.0));
        }

        [Fact]
        public void AnOrdinaryHit_IsNotThorns() => Assert.False(Hit().IsThorns);

        [Fact]
        public void ThornsOfAKindTheGameHasNot_AreRejected() =>
            Assert.Equal(HitVerdict.BadValues, new HitValidator().Check(HitReport.Thorns(1, 7, 12, 5f, 0f, 0f), true, true, (0, 0), (100, 0), 1.0));

        [Fact]
        public void PlausibleHit_IsAccepted()
        {
            Assert.Equal(HitVerdict.Accept, new HitValidator().Check(Hit(), true, true, (0, 0), (100, 0), 1.0));
        }

        [Fact]
        public void UnknownMonster_IsRejected()
        {
            Assert.Equal(HitVerdict.UnknownMonster, new HitValidator().Check(Hit(), false, false, (0, 0), (100, 0), 1.0));
        }

        [Fact]
        public void DeadMonster_IsRejected()
        {
            Assert.Equal(HitVerdict.AlreadyDead, new HitValidator().Check(Hit(), true, false, (0, 0), (100, 0), 1.0));
        }

        [Fact]
        public void FarAttacker_IsRejected_ButExactlyMaxDistanceIsAccepted()
        {
            var v = new HitValidator(maxDistance: 1500);
            Assert.Equal(HitVerdict.TooFar, v.Check(Hit(), true, true, (0, 0), (1500.5f, 0), 1.0));
            Assert.Equal(HitVerdict.Accept, v.Check(Hit(), true, true, (0, 0), (900, 1200), 1.0));
        }

        [Fact]
        public void MoreThanMaxPerSecond_IsTooFrequent_WithinOneSecondWindow()
        {
            var v = new HitValidator(maxPerSecond: 3);
            for (var i = 0; i < 3; i++) Assert.Equal(HitVerdict.Accept, v.Check(Hit(), true, true, (0, 0), (10, 0), 1.0 + i * 0.1));
            Assert.Equal(HitVerdict.TooFrequent, v.Check(Hit(), true, true, (0, 0), (10, 0), 1.35));
            Assert.Equal(HitVerdict.Accept, v.Check(Hit(), true, true, (0, 0), (10, 0), 2.05));
        }

        [Fact]
        public void Frequency_IsCountedPerAttacker()
        {
            var v = new HitValidator(maxPerSecond: 1);
            Assert.Equal(HitVerdict.Accept, v.Check(Hit(attacker: 1), true, true, (0, 0), (10, 0), 1.0));
            Assert.Equal(HitVerdict.Accept, v.Check(Hit(attacker: 2), true, true, (0, 0), (10, 0), 1.0));
            Assert.Equal(HitVerdict.TooFrequent, v.Check(Hit(attacker: 1), true, true, (0, 0), (10, 0), 1.5));
        }

        [Fact]
        public void RejectedHits_DoNotCountTowardsTheRate()
        {
            var v = new HitValidator(maxPerSecond: 1);
            Assert.Equal(HitVerdict.TooFar, v.Check(Hit(), true, true, (0, 0), (5000, 0), 1.0));
            Assert.Equal(HitVerdict.Accept, v.Check(Hit(), true, true, (0, 0), (10, 0), 1.1));
        }
    }
}
