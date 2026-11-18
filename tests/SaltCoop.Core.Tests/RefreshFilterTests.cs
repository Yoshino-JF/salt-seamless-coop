using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class RefreshFilterTests
    {
        [Fact]
        public void EntityInsideAProtectedPlayersArea_IsKept()
        {
            // One cell to the right and one down from the player is still inside the 3x3 block.
            Assert.True(RefreshFilter.ShouldKeep(100f + ActiveArea.CellWidth, 100f + ActiveArea.CellHeight,
                new[] { (100f, 100f) }));
        }

        [Fact]
        public void EntityFarFromEveryProtectedPlayer_IsNotKept()
        {
            Assert.False(RefreshFilter.ShouldKeep(100f + 3 * ActiveArea.CellWidth, 100f, new[] { (100f, 100f), (100f, 5000f) }));
        }

        [Fact]
        public void NoProtectedPlayers_KeepsNothing()
        {
            Assert.False(RefreshFilter.ShouldKeep(0f, 0f, new (float, float)[0]));
        }
    }
}
