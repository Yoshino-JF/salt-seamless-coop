using System;

namespace SaltCoop.Core.World
{
    /// <summary>
    /// Where a teammate's marker goes in the picture (recon M1: the game has no map, so a teammate out of sight is shown
    /// at the edge of the picture, in its direction, with its name and how far it is).
    /// </summary>
    public static class TeammateMarkers
    {
        public struct Placement
        {
            /// <summary>In the picture: the marker stays at the teammate. Otherwise it sits at the edge.</summary>
            public bool OnScreen;
            public float X, Y;
            /// <summary>The direction from the middle of the picture to the teammate, in radians (0 is right, down is positive).</summary>
            public float Angle;
        }

        public const float UnitsPerMeter = 100f;

        /// <summary>
        /// A teammate at (x, y) in the picture's own coordinates stays there while it is more than the margin inside the
        /// picture; otherwise its marker goes where the line from the middle of the picture to it crosses that margin.
        /// </summary>
        public static Placement Place(float x, float y, float width, float height, float margin)
        {
            float cx = width / 2f, cy = height / 2f, dx = x - cx, dy = y - cy;
            var angle = (float)Math.Atan2(dy, dx);
            if (x >= margin && x <= width - margin && y >= margin && y <= height - margin)
                return new Placement { OnScreen = true, X = x, Y = y, Angle = angle };
            var t = float.MaxValue;
            if (dx != 0f) t = Math.Min(t, (cx - margin) / Math.Abs(dx));
            if (dy != 0f) t = Math.Min(t, (cy - margin) / Math.Abs(dy));
            return new Placement { OnScreen = false, X = cx + dx * t, Y = cy + dy * t, Angle = angle };
        }

        /// <summary>How far a teammate is, as shown beside its marker.</summary>
        public static int Meters(float dx, float dy) => (int)Math.Round(Math.Sqrt((double)dx * dx + (double)dy * dy) / UnitsPerMeter);
    }

    public enum TravelRefusal { None, BossFight, NoTeammate, TeammateDown }

    /// <summary>
    /// Going to a teammate, from a sanctuary's altar (design 5.2, recon M2) or the game's system menu: not into or out
    /// of a boss fight, where everyone is kept in the arena, and not to a teammate who is gone or down. Within a fight
    /// both are in it is allowed.
    /// </summary>
    public static class TeammateTravelRules
    {
        public static TravelRefusal Check(bool bossFight, bool teammateKnown, bool teammateDown, bool bothInTheFight = false) =>
            bossFight && !bothInTheFight ? TravelRefusal.BossFight : !teammateKnown ? TravelRefusal.NoTeammate : teammateDown ? TravelRefusal.TeammateDown : TravelRefusal.None;

        /// <summary>
        /// The altar menu with one item per teammate put in before its last item: which teammate a selection means (-1:
        /// none), and where that selection is in the game's own menu.
        /// </summary>
        public static (int teammate, int own) Select(int selected, int firstAdded, int added) =>
            selected < firstAdded ? (-1, selected) : selected < firstAdded + added ? (selected - firstAdded, selected) : (-1, selected - added);
    }
}
