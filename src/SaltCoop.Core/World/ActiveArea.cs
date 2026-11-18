using System;
using System.Collections.Generic;

namespace SaltCoop.Core.World
{
    /// <summary>
    /// The game keeps characters alive within one 3200x1600 cell of the camera's cell (a 3x3 block). The same rule decides
    /// which monsters the host keeps active around each player and which ones each guest is told about.
    /// </summary>
    public static class ActiveArea
    {
        public const float CellWidth = 3200f;
        public const float CellHeight = 1600f;

        public static (int cx, int cy) CellOf(float x, float y) =>
            ((int)Math.Floor(x / CellWidth), (int)Math.Floor(y / CellHeight));

        public static bool IsNear((int cx, int cy) cell, IEnumerable<(int, int)> playerCells)
        {
            foreach (var (px, py) in playerCells)
            {
                if (Math.Abs(cell.cx - px) <= 1 && Math.Abs(cell.cy - py) <= 1) return true;
            }
            return false;
        }
    }
}
