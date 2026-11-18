using System.Collections.Generic;
using System.Linq;

namespace SaltCoop.Core.World
{
    /// <summary>
    /// A rest or a respawn refreshes the world's monsters except those near other online players (design 5.5): "near" is
    /// the same 3x3 block of cells the game keeps active around a player.
    /// </summary>
    public static class RefreshFilter
    {
        public static bool ShouldKeep(float x, float y, IEnumerable<(float x, float y)> protectedPlayers) =>
            ActiveArea.IsNear(ActiveArea.CellOf(x, y), protectedPlayers.Select(p => ActiveArea.CellOf(p.x, p.y)));
    }
}
