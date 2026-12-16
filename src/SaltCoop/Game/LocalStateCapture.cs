using ProjectTower.gamestate;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Game
{
    internal static class LocalStateCapture
    {
        /// <summary>Returns null while there is no local character, for example during loading.</summary>
        public static PlayerState Capture(byte playerId, uint sequence)
        {
            var c = GameStateManager.GetMainCharacter();
            if (c == null) return null;
            // On a moving platform the place on it is sent too: each machine runs its platforms on its own.
            short platform = -1;
            var rel = Microsoft.Xna.Framework.Vector2.Zero;
            var platforms = ProjectTower.map.MapMgr.entityMgr;
            if (c.platform > -1 && platforms != null && c.platform < platforms.platformCount && c.platform <= short.MaxValue)
            {
                platform = (short)c.platform;
                rel = c.loc - platforms.platform[c.platform].segLoc;
            }
            return new PlayerState(playerId, sequence, c.loc.X, c.loc.Y, c.traj.X, c.traj.Y, (sbyte)c.face, c.state,
                c.anim.animName ?? "idle", c.anim.frame, c.anim.key, c.hp, platform, rel.X, rel.Y, c.buffs.GetUpsideDown());
        }
    }
}
