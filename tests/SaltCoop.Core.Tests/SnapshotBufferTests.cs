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
        public void AdaptiveDelay_SmoothsBurstsWithoutRewinding_ThenRecovers()
        {
            var b = new SnapshotBuffer(adaptive: true);
            float lastX = 0;
            double peak = 0;
            for (int frame = 0; frame <= 360; frame++)
            {
                var now = frame / 60.0;
                if (frame % (frame < 90 ? 10 : 2) == 0)
                    b.Add(Moving((uint)frame + 1, frame, 1000, 60, 0), now);
                Assert.True(b.TrySample(now, out var s));
                Assert.InRange(s.X, lastX, b.Latest.X);
                lastX = s.X;
                peak = System.Math.Max(b.DelaySeconds, peak);
            }
            Assert.InRange(peak, 0.18, 0.20);
            Assert.Equal(0.1, b.DelaySeconds, 5);
        }

        [Fact]
        public void Sample_Empty_ReturnsFalse()
        {
            Assert.False(new SnapshotBuffer().TrySample(1, out _));
        }

        private static PlayerState OnPlatform(uint seq, short platform, float relX, float relY) =>
            new PlayerState(1, seq, 1000f + seq * 50f, 500f - seq * 30f, 0, 0, 1, 0, "idle", 0, 0, 100, platform, relX, relY);

        [Fact]
        public void Sample_GravityFollowsTheNewerPoseOnAndOffAPlatform()
        {
            var b = new SnapshotBuffer();
            b.Add(OnPlatform(1, 2, 0, 0), 0);
            b.Add(new PlayerState(1, 2, 1100, 440, 0, 0, 1, 0, "idle", 0, 0, 100, 2, 10, 0, true), 0.1);
            b.Add(new PlayerState(1, 3, 1110, 430, 0, 0, 1, 1, "fly", 0, 0, 100, upsideDown: true), 0.2);
            b.Add(new PlayerState(1, 4, 1120, 420, 0, 0, 1, 1, "fly", 0, 0, 100), 0.3);
            Assert.True(b.TrySample(0.15, out var on));
            Assert.True(on.UpsideDown);
            Assert.True(b.TrySample(0.25, out var off));
            Assert.True(off.UpsideDown);
            Assert.True(b.TrySample(0.35, out var normal));
            Assert.False(normal.UpsideDown);
        }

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

        private static PlayerState Moving(uint seq, float x, float y, float velX, float velY, int state = 1) =>
            new PlayerState(1, seq, x, y, velX, velY, 1, state, "jump", 0, 0, 100);

        /// <summary>
        /// With no newer report the figure stays where its owner last said it was. It used to run on by its speed for
        /// 0.2 s and was pulled back by the next report: a teammate coming down from a jump was drawn under the floor
        /// and back up ("teammates flicker up and down", a player's report on 0.8.2), and a guest put beside such a
        /// figure was put into the ground.
        /// </summary>
        [Fact]
        public void Sample_PastTheLastReport_StaysAtIt()
        {
            var b = new SnapshotBuffer();
            b.Add(Moving(1, 50f, 100f, 300f, 1200f), 0);
            Assert.True(b.TrySample(0.2, out var late));
            Assert.Equal(50f, late.X, 3);
            Assert.Equal(100f, late.Y, 3);
            Assert.True(b.TrySample(5, out var later));
            Assert.Equal(50f, later.X, 3);
            Assert.Equal(100f, later.Y, 3);
        }

        [Fact]
        public void AJumpWithLateReports_IsNeverShownBelowTheFloor()
        {
            // A jump from a floor at 1000 (smaller is higher), reported 30 times a second; the reports of the last
            // stretch of the fall are lost, the next one says it stands on the floor again.
            const float floor = 1000f;
            float Y(double t) => t >= 0.75 ? floor : (float)(floor - 900 * t + 1200 * t * t);
            float VelY(double t) => t >= 0.75 ? 0f : (float)(-900 + 2400 * t);
            var b = new SnapshotBuffer();
            uint sent = 0;
            var lowest = float.MinValue;
            for (var frame = 0; frame <= 90; frame++)
            {
                var now = frame / 60.0;
                for (; sent / 30.0 <= now; sent++)
                {
                    var t = sent / 30.0;
                    if (t > 0.67 && t < 0.9) continue;
                    b.Add(Moving(sent + 1, 0f, Y(t), 0f, VelY(t), t >= 0.75 ? 0 : 1), t);
                }
                Assert.True(b.TrySample(now, out var s));
                if (s.Y > lowest) lowest = s.Y;
            }
            Assert.True(lowest <= floor + 0.5f, "shown " + (lowest - floor) + " below the floor");
        }

        [Fact]
        public void Sample_BurstInOneFrame_InterpolatesToTheLastPoseOnly()
        {
            var b = new SnapshotBuffer(0.125);
            b.Add(Moving(1, 0, 1000, 0, 0), 0);
            b.Add(Moving(2, 0, 920, 0, 800), 0.125);
            b.Add(Moving(3, 0, 1000, 0, 0), 0.125);
            b.Add(Moving(2, 0, 920, 0, 800), 0.125);
            b.Add(Moving(4, 0, 1000, 0, 0), 0.25);
            Assert.Equal(3, b.Count);
            foreach (var t in new[] { 0.125, 0.1875, 0.25, 0.26667 })
            {
                Assert.True(b.TrySample(t, out var s));
                Assert.Equal(1000f, s.Y);
                Assert.Equal(0f, s.VelY);
            }
        }

        [Fact]
        public void Latest_IsTheNewestReportAsItCame()
        {
            var b = new SnapshotBuffer();
            Assert.Null(b.Latest);
            b.Add(Moving(1, 0f, 100f, 0f, 1200f), 0);
            b.Add(Moving(2, 0f, 140f, 0f, 1280f), 0.033);
            // Shown a tenth of a second behind and between two reports; the report itself is where its owner really was.
            Assert.Equal(2u, b.Latest.Sequence);
            Assert.Equal(140f, b.Latest.Y, 3);
            b.Add(Moving(2, 0f, 999f, 0f, 0f), 0.05);
            Assert.Equal(140f, b.Latest.Y, 3);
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
