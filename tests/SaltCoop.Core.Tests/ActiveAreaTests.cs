using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class ActiveAreaTests
    {
        [Fact]
        public void CellOf_UsesTheGameGrid()
        {
            Assert.Equal((0, 0), ActiveArea.CellOf(0, 0));
            Assert.Equal((1, 2), ActiveArea.CellOf(3200, 3200));
            Assert.Equal((0, 0), ActiveArea.CellOf(3199.9f, 1599.9f));
        }

        [Fact]
        public void NegativeCoordinates_UseFloor()
        {
            Assert.Equal((-1, -1), ActiveArea.CellOf(-1, -1));
        }

        [Fact]
        public void SameCell_IsNear()
        {
            Assert.True(ActiveArea.IsNear((4, 7), new[] { (4, 7) }));
        }

        [Fact]
        public void OneCellDiagonal_IsNear()
        {
            Assert.True(ActiveArea.IsNear((5, 8), new[] { (4, 7) }));
            Assert.True(ActiveArea.IsNear((3, 6), new[] { (4, 7) }));
        }

        [Fact]
        public void TwoCellsAway_IsNotNear()
        {
            Assert.False(ActiveArea.IsNear((6, 7), new[] { (4, 7) }));
            Assert.False(ActiveArea.IsNear((4, 9), new[] { (4, 7) }));
        }

        [Fact]
        public void NearAnyOfFourPlayers_IsNear()
        {
            var players = new[] { (0, 0), (10, 0), (20, 0), (30, 5) };
            Assert.True(ActiveArea.IsNear((31, 4), players));
            Assert.False(ActiveArea.IsNear((15, 0), players));
        }

        [Fact]
        public void NoPlayers_IsNotNear()
        {
            Assert.False(ActiveArea.IsNear((0, 0), new (int, int)[0]));
        }
    }
}
