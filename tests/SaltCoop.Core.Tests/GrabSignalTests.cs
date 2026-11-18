using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class GrabSignalTests
    {
        [Fact]
        public void AGrab_IsReadBackAsItWasNamed()
        {
            Assert.True(GrabSignal.TryRead(GrabSignal.NameOf(32770, "impaled", 4, true), out var netId, out var anim, out var key, out var start));
            Assert.Equal(32770, netId);
            Assert.Equal("impaled", anim);
            Assert.Equal(4, key);
            Assert.True(start);
        }

        [Fact]
        public void ARelease_IsReadBackAsItWasNamed()
        {
            Assert.True(GrabSignal.TryRead(GrabSignal.NameOf(7, null, 0, false), out var netId, out _, out _, out var start));
            Assert.Equal(7, netId);
            Assert.False(start);
        }

        [Theory]
        [InlineData(300.0, 5.0, true)]
        [InlineData(1500.0, 1.0, true)]
        [InlineData(1501.0, 5.0, false)]
        [InlineData(300.0, 0.5, false)]
        public void AHoldStarts_OnlyNearTheMonsterAndNotInQuickSuccession(double distance, double sinceLast, bool allowed) =>
            Assert.Equal(allowed, GrabSignal.MayStart(distance, sinceLast));

        [Theory]
        [InlineData(null)]
        [InlineData("gate_3")]
        [InlineData("coop:ending:good")]
        [InlineData("coop:grab:x:impaled:2:1")]
        [InlineData("coop:grab:70000:impaled:2:1")]
        [InlineData("coop:grab:7:impaled:-1:1")]
        [InlineData("coop:grab:7:impaled:1")]
        [InlineData("coop:grab:7")]
        public void AnythingElse_IsNotAGrab(string name) => Assert.False(GrabSignal.TryRead(name, out _, out _, out _, out _));
    }
}
