using System;
using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class TeammateMarkersTests
    {
        [Fact]
        public void Place_InsideThePicture_StaysWhereItIs()
        {
            var p = TeammateMarkers.Place(300f, 200f, 1280f, 720f, 40f);
            Assert.True(p.OnScreen);
            Assert.Equal(300f, p.X);
            Assert.Equal(200f, p.Y);
        }

        [Fact]
        public void Place_FarToTheRight_SitsOnTheRightEdgePointingRight()
        {
            var p = TeammateMarkers.Place(5000f, 360f, 1280f, 720f, 40f);
            Assert.False(p.OnScreen);
            Assert.Equal(1240f, p.X, 3);
            Assert.Equal(360f, p.Y, 3);
            Assert.Equal(0f, p.Angle, 3);
        }

        [Fact]
        public void Place_UpAndLeft_SitsOnTheEdgeTheLineFromTheMiddleCrossesFirst()
        {
            var p = TeammateMarkers.Place(-1000f, -1000f, 1280f, 720f, 40f);
            Assert.False(p.OnScreen);
            Assert.Equal(40f, p.Y, 3);
            Assert.InRange(p.X, 250f, 260f);
            Assert.Equal((float)Math.Atan2(-1360, -1640), p.Angle, 3);
        }

        [Fact]
        public void Place_JustInsideTheMargin_IsOffThePicture()
        {
            Assert.False(TeammateMarkers.Place(1270f, 360f, 1280f, 720f, 40f).OnScreen);
        }

        [Theory]
        [InlineData(0f, 0f, 0)]
        [InlineData(149f, 0f, 1)]
        [InlineData(3000f, 4000f, 50)]
        public void Meters_AHundredUnitsToTheMeter(float dx, float dy, int meters)
        {
            Assert.Equal(meters, TeammateMarkers.Meters(dx, dy));
        }
    }
}

namespace SaltCoop.Core.Tests
{
    public class TeammateTravelTests
    {
        [Fact]
        public void Check_NothingInTheWay_Allowed() =>
            Assert.Equal(TravelRefusal.None, TeammateTravelRules.Check(bossFight: false, teammateKnown: true, teammateDown: false));

        [Fact]
        public void Check_DuringABossFight_Refused() =>
            Assert.Equal(TravelRefusal.BossFight, TeammateTravelRules.Check(bossFight: true, teammateKnown: true, teammateDown: false));

        /// <summary>
        /// Both in the same fight: going to the teammate keeps the player in the arena, and is the way out for one who is
        /// stuck there (players' reports on 0.8.2).
        /// </summary>
        [Fact]
        public void Check_ToATeammateInTheSameFight_Allowed() =>
            Assert.Equal(TravelRefusal.None, TeammateTravelRules.Check(bossFight: true, teammateKnown: true, teammateDown: false, bothInTheFight: true));

        [Fact]
        public void Check_ToADownedTeammateInTheSameFight_Refused() =>
            Assert.Equal(TravelRefusal.TeammateDown, TeammateTravelRules.Check(bossFight: true, teammateKnown: true, teammateDown: true, bothInTheFight: true));

        [Fact]
        public void Check_TeammateGone_Refused() =>
            Assert.Equal(TravelRefusal.NoTeammate, TeammateTravelRules.Check(bossFight: false, teammateKnown: false, teammateDown: false));

        [Fact]
        public void Check_TeammateDown_Refused() =>
            Assert.Equal(TravelRefusal.TeammateDown, TeammateTravelRules.Check(bossFight: false, teammateKnown: true, teammateDown: true));

        [Fact]
        public void Select_BeforeTheAddedItems_IsTheGamesOwn() =>
            Assert.Equal((-1, 1), TeammateTravelRules.Select(selected: 1, firstAdded: 3, added: 2));

        [Fact]
        public void Select_AnAddedItem_IsThatTeammate() =>
            Assert.Equal((1, 4), TeammateTravelRules.Select(selected: 4, firstAdded: 3, added: 2));

        [Fact]
        public void Select_AfterTheAddedItems_IsTheGamesOwnItemAtItsOldPlace() =>
            Assert.Equal((-1, 3), TeammateTravelRules.Select(selected: 5, firstAdded: 3, added: 2));
    }
}
