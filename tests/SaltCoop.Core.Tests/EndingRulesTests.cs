using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class EndingRulesTests
    {
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheHostsEnding_IsReadBackAsItWasNamed(bool good)
        {
            Assert.True(EndingRules.TryRead(EndingRules.NameOf(good), 0, out var read));
            Assert.Equal(good, read);
        }

        [Fact]
        public void AMapSequence_IsNotAnEnding() => Assert.False(EndingRules.TryRead("gate_3", 0, out _));

        [Fact]
        public void NoName_IsNotAnEnding() => Assert.False(EndingRules.TryRead(null, 0, out _));

        [Fact]
        public void AnEndingNamedByAGuest_IsNotTaken() => Assert.False(EndingRules.TryRead(EndingRules.NameOf(true), 2, out _));

        [Theory]
        [InlineData(47400f, false)]
        [InlineData(47501f, true)]
        public void PastTheEdge_IsWhereTheGoodEndingBegins(float y, bool past) => Assert.Equal(past, EndingRules.PastTheEdge(y));
    }
}
