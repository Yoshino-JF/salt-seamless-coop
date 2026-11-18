using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class PrologueRulesTests
    {
        [Theory]
        [InlineData(5, false)]
        [InlineData(6, true)]
        [InlineData(7, true)]
        [InlineData(8, false)]
        public void TheShip_IsTheMapsSixthAndSeventhLayers(int layer, bool ship) => Assert.Equal(ship, PrologueRules.IsShipLayer(layer));

        [Fact]
        public void WashedAshore_ThePuppetsPoseIsItsOwners() => Assert.True(PrologueRules.PoseIsTheOwners("ashore"));

        [Theory]
        [InlineData("run")]
        [InlineData("idle")]
        [InlineData(null)]
        public void AnyOtherAnimation_RunsByItselfOnThePuppet(string anim) => Assert.False(PrologueRules.PoseIsTheOwners(anim));

        [Fact]
        public void TheHostsWayAshore_IsReadBack() => Assert.True(PrologueRules.IsAshore(PrologueRules.AshoreName, 0));

        [Fact]
        public void AWayAshoreNamedByAGuest_IsNotTaken() => Assert.False(PrologueRules.IsAshore(PrologueRules.AshoreName, 2));

        [Fact]
        public void AMapSequence_IsNotTheWayAshore() => Assert.False(PrologueRules.IsAshore("gate_3", 0));

        [Fact]
        public void AGuestOnTheShip_GoesAshoreWithTheHost() => Assert.True(PrologueRules.GuestGoesAshore(true, false));

        [Fact]
        public void AGuestAlreadyAshore_StaysWhereItIs() => Assert.False(PrologueRules.GuestGoesAshore(false, false));

        [Fact]
        public void AGuestWhoseOwnWordsAreShowing_IsNotStartedAgain() => Assert.False(PrologueRules.GuestGoesAshore(true, true));
    }
}
