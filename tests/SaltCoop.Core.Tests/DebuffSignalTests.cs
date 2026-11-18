using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class DebuffSignalTests
    {
        [Fact]
        public void BurningAndPoisoned_IsReadBackAsItWasNamed()
        {
            var name = DebuffSignal.NameOf(32770, new[] { 0f, 3.5f, 0f, 0f, 1.25f });
            Assert.True(DebuffSignal.TryRead(name, out var netId, out var ticks));
            Assert.Equal(32770, netId);
            Assert.Equal(new[] { 0f, 3.5f, 0f, 0f, 1.2f }, ticks);
        }

        [Fact]
        public void NothingEatingAtIt_IsNamedToo()
        {
            Assert.True(DebuffSignal.TryRead(DebuffSignal.NameOf(7, new float[5]), out var netId, out var ticks));
            Assert.Equal(7, netId);
            Assert.Equal(new float[5], ticks);
        }

        [Fact]
        public void TheSameState_HasTheSameName() =>
            Assert.Equal(DebuffSignal.NameOf(7, new[] { 0f, 3.52f, 0f, 0f, 0f }), DebuffSignal.NameOf(7, new[] { 0f, 3.49f, 0f, 0f, 0f }));

        [Theory]
        [InlineData(null)]
        [InlineData("gate_3")]
        [InlineData("coop:grab:7:eat:2:1")]
        [InlineData("coop:debuff:x:0,0,0,0,0")]
        [InlineData("coop:debuff:7:0,0,0")]
        [InlineData("coop:debuff:7:0,a,0,0,0")]
        [InlineData("coop:debuff:7:0,-1,0,0,0")]
        public void AnythingElse_IsNotOne(string name) => Assert.False(DebuffSignal.TryRead(name, out _, out _));
    }
}
