using Microsoft.Xna.Framework;
using ProjectTower.character;
using ProjectTower.gamestate;

namespace SaltCoop.Game
{
    /// <summary>
    /// Says in the log when the local player's body has been inside solid ground for a while: stuck under a floor or in
    /// a wall, where it cannot walk (players' reports on 0.8.2). It moves nobody; a player's log then shows where and in
    /// what state it happened.
    /// </summary>
    internal static class GroundWatch
    {
        private const double AfterSeconds = 1, AgainAfterSeconds = 10;
        private const int Solid = 1, DeadlyGround = 4;
        private static readonly Vector2 Body = new Vector2(0f, -48f);

        private static double _since = -1, _saidAt = double.MinValue;

        public static void Update(double now)
        {
            var me = GameStateManager.GetMainCharacter();
            // Held by a monster, its place is the holder's; dead, it lies wherever it fell.
            if (me == null || me.hp <= 0f || me.dyingFrame > 0f || me.grabbedBy > -1)
            {
                _since = -1;
                return;
            }
            var body = CharCols.GetCol(me.loc + (me.buffs.GetUpsideDown() ? -Body : Body));
            if (body != Solid && body != DeadlyGround)
            {
                _since = -1;
                return;
            }
            if (_since < 0) _since = now;
            if (now - _since < AfterSeconds || now - _saidAt < AgainAfterSeconds) return;
            _saidAt = now;
            CoopRuntime.Log.Event("inside_ground", new
            {
                x = me.loc.X, y = me.loc.Y, body, feet = CharCols.GetCol(me.loc), state = me.state, anim = me.anim.animName,
                seconds = now - _since, bossFight = BossFights.InFight,
            });
        }
    }
}
