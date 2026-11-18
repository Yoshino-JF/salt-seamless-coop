using SaltCoop.Core.Sync;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class SendPacerTests
    {
        private static int CountSends(SendPacer pacer, double seconds, double frame, int burst = 1)
        {
            var sends = 0;
            for (var t = 0.0; t < seconds; t += frame)
            {
                for (var i = 0; i < burst; i++)
                {
                    if (pacer.IsDue(t)) sends++;
                }
            }
            return sends;
        }

        [Fact]
        public void SteadyFrames_HitTheTargetRate_WithoutDrift()
        {
            Assert.InRange(CountSends(new SendPacer(30), 10, 1.0 / 60), 298, 302);
        }

        [Fact]
        public void SlightlySlowFrames_StillHitTheTargetRate()
        {
            Assert.InRange(CountSends(new SendPacer(30), 10, 0.0172), 280, 302);
        }

        [Fact]
        public void BunchedFrames_StillHitTheTargetRate()
        {
            // Three game updates arrive together every 50 ms when the game catches up after a slow present.
            Assert.InRange(CountSends(new SendPacer(30), 10, 0.05, 3), 298, 302);
        }

        [Fact]
        public void LongStall_DoesNotReleaseABurst()
        {
            var pacer = new SendPacer(30);
            Assert.True(pacer.IsDue(0));
            var sends = 0;
            for (var i = 0; i < 10; i++)
            {
                if (pacer.IsDue(5)) sends++;
            }
            Assert.Equal(1, sends);
        }

        [Fact]
        public void NotDueBetweenTicks()
        {
            var pacer = new SendPacer(30);
            Assert.True(pacer.IsDue(1));
            Assert.False(pacer.IsDue(1.01));
            Assert.True(pacer.IsDue(1.04));
        }
    }
}
