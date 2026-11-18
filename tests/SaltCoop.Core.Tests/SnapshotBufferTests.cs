using SaltCoop.Core.Protocol;
using SaltCoop.Core.Sync;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class SnapshotBufferTests
    {
        private static PlayerState S(uint seq, float x, float velX = 0, string anim = "idle", float y = 0, float frame = 0) =>
            new PlayerState(1, seq, x, y, velX, 0, 1, 0, anim, frame, 0, 100);

        [Fact]
        public void Sample_Empty_ReturnsFalse()
        {
            Assert.False(new SnapshotBuffer().TrySample(1, out _));
        }

        private static PlayerState OnPlatform(uint seq, short platform, float relX, float relY) =>
            new PlayerState(1, seq, 1000f + seq * 50f, 500f - seq * 30f, 0, 0, 1, 0, "idle", 0, 0, 100, platform, relX, relY);

        [Fact]
        public void Sample_OnTheSamePlatform_InterpolatesThePositionOnIt()
        {
            var b = new SnapshotBuffer();
            b.Add(OnPlatform(1, 2, 0f, -64f), 0);
            b.Add(OnPlatform(2, 2, 20f, -64f), 0.1);
            Assert.True(b.TrySample(0.15, out var s));
            Assert.Equal(2, s.Platform);
            Assert.Equal(10f, s.RelX, 3);
            Assert.Equal(-64f, s.RelY, 3);
        }

        [Fact]
        public void Sample_SteppingOntoAPlatform_TakesTheNewerPlatformPosition()
        {
            var b = new SnapshotBuffer();
            b.Add(S(1, 0), 0);
            b.Add(OnPlatform(2, 2, 20f, -64f), 0.1);
            Assert.True(b.TrySample(0.15, out var s));
            Assert.Equal(2, s.Platform);
            Assert.Equal(20f, s.RelX, 3);
        }

        [Fact]
        public void NoPlatform_IsMinusOne()
        {
            Assert.Equal(-1, S(1, 0).Platform);
        }

        [Fact]
        public void Sample_InterpolatesBetweenSnapshots()
        {
            var b = new SnapshotBuffer();
            b.Add(S(1, 0), 0);
            b.Add(S(2, 10), 0.1);
            Assert.True(b.TrySample(0.15, out var s));
            Assert.Equal(5f, s.X, 3);
        }

        [Fact]
        public void Sample_BeforeFirst_HoldsFirst()
        {
            var b = new SnapshotBuffer();
            b.Add(S(1, 7), 1);
            Assert.True(b.TrySample(1.01, out var s));
            Assert.Equal(7f, s.X, 3);
        }

        [Fact]
        public void Sample_ExtrapolatesThenHolds()
        {
            var b = new SnapshotBuffer();
            b.Add(S(1, 0, velX: 100), 0);
            Assert.True(b.TrySample(0.2, out var within));
            Assert.Equal(10f, within.X, 3);
            Assert.True(b.TrySample(5, out var capped));
            Assert.Equal(20f, capped.X, 3);
        }

        [Fact]
        public void Sample_BigJump_Snaps()
        {
            var b = new SnapshotBuffer();
            b.Add(S(1, 0), 0);
            b.Add(S(2, 500), 0.1);
            Assert.True(b.TrySample(0.15, out var s));
            Assert.Equal(500f, s.X, 3);
        }

        [Fact]
        public void Sample_DiagonalJump_UsesDistanceNotSingleAxis()
        {
            var b = new SnapshotBuffer();
            b.Add(S(1, 0), 0);
            b.Add(S(2, 300, y: 300), 0.1);
            Assert.True(b.TrySample(0.15, out var s));
            Assert.Equal(300f, s.X, 3);
        }

        [Fact]
        public void Sample_OutOfOrder_UsesSequence()
        {
            var b = new SnapshotBuffer();
            b.Add(S(2, 10), 0.1);
            b.Add(S(1, 0), 0.11);
            Assert.True(b.TrySample(0.3, out var s));
            Assert.Equal(10f, s.X, 3);
        }

        [Fact]
        public void Sample_NonPositionFields_ComeFromNewerFrameBoundary()
        {
            var b = new SnapshotBuffer();
            b.Add(S(1, 0, anim: "idle", frame: 1), 0);
            b.Add(S(2, 10, anim: "run", frame: 9), 0.1);
            Assert.True(b.TrySample(0.15, out var s));
            Assert.Equal("run", s.AnimName);
            Assert.Equal(9f, s.AnimFrame);
            Assert.Equal(2u, s.Sequence);
        }

        [Fact]
        public void Add_ManySnapshots_KeepsMemoryBounded()
        {
            var b = new SnapshotBuffer();
            for (uint i = 1; i <= 100000; i++) b.Add(S(i, i), i / 30.0);
            Assert.InRange(b.Count, 1, 64);
            Assert.True(b.TrySample(100000 / 30.0 + 0.1, out var s));
            Assert.InRange(s.X, 99990f, 100010f);
        }
    }
}
