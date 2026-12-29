using SaltCoop.Core.Protocol;
using SaltCoop.Core.Sync;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class DuelTimingTests
    {
        [Fact]
        public void AttackMayUseRecentPositionsButNotPreviousTeleportsOrStaleSamples()
        {
            var h = new DuelHistory();
            Assert.False(h.Accept(0, 0, 0, 0, 0));
            h.Sent(8, 2, 100, 0);
            Assert.True(h.Accept(8, 110, 2.55, 370, 0));
            Assert.False(h.Accept(8, 110, 2.55, 530, 0));
            Assert.False(h.Accept(8, 100, 2.86, 100, 0));
            Assert.False(h.Accept(8, 100, 1.9, 100, 0));
            Assert.False(h.Accept(8, 251, 2.5, 100, 0));
            h.Sent(72, 2.7, 110, 0);
            Assert.False(h.Accept(8, 80, 2.8, 100, 0));
            Assert.True(h.Accept(72, 80, 2.8, 100, 0));
        }

        [Theory]
        [InlineData(0.31, 100, 0.09, false)]
        [InlineData(0.31, 100, 0.12, true)]
        [InlineData(0.31, 200, 0.09, true)]
        [InlineData(0.74, 50, 0.17, false)]
        [InlineData(0.74, 50, 0.19, true)]
        [InlineData(0.05, 50, 0.01, true)]
        public void DodgeGraceIsBoundedAndExcludesRenderQueue(double age, int held, double since, bool expected)
        {
            var h = new DuelHistory();
            h.Sent(12, 0, 0, 0);
            h.Invulnerable(age - since);
            Assert.Equal(expected, h.Accept(12, held, age, 0, 0, out var dodged));
            Assert.Equal(!expected, dodged);
            Assert.False(h.Accept(13, held, age, 0, 0, out var missing));
            Assert.False(missing);
        }

        [Fact]
        public void DuelDelayEasesInAndOutWithoutRewinding()
        {
            var b = new SnapshotBuffer(adaptive: true);
            float last = 0;
            for (uint i = 1; i <= 180; i++)
            {
                double now = i / 60.0;
                if (i % 2 == 1) b.Add(new PlayerState(1, i, i, 0, 60, 0, 1, 0, "idle", 0, 0, 100), now);
                Assert.True(b.TrySample(now, out var state, i >= 30 && i < 120));
                Assert.InRange(state.X, last, (float)i);
                Assert.InRange(b.HeldSeconds(state.Sequence, now), 0, 0.101);
                if (i == 28 || i == 179) Assert.Equal(0.1, b.DelaySeconds, 4);
                if (i == 90) Assert.Equal(0.05, b.DelaySeconds, 4);
                last = state.X;
            }
            Assert.True(double.IsPositiveInfinity(b.HeldSeconds(1, 4)));
        }

        [Fact]
        public void OverstatedRenderQueueIsRejectedByCodec()
        {
            var hit = new HitReport(1, 2, new float[10], 3, 1, 0, 0, 5, 0, 100, 220);
            Assert.False(PacketCodec.TryDecode(PacketCodec.Encode(new Duel(1, true, hit, 42, 251)), out _));
        }
    }
}
