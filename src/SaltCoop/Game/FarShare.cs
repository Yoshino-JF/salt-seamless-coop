using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.character.update;
using ProjectTower.gamestate;
using ProjectTower.particles;
using ProjectTower.player;

namespace SaltCoop.Game
{
    /// <summary>
    /// A monster died too far from the local player to settle its death here as the game does (no monster or mirror to
    /// run it on, no gold to walk over): the player is given the salt and the gold all the same (design 5.6, owner
    /// 2026-11-11). Both come from the game's own code, run on a stand-in for the monster next to the player, so the
    /// player's rings, weapon and buffs count as they would at the kill. Random drops are not rolled far away.
    /// </summary>
    internal static class FarShare
    {
        private const int AdditiveList = 5, GoldParticle = 112;

        private static readonly MethodInfo AddSalt = AccessTools.Method(typeof(Player), "AddSalt", new[] { typeof(MonsterDef), typeof(Character) });
        private static readonly MethodInfo DropGold = AccessTools.Method(typeof(CharUpdateDeath), "DropGold");
        private static readonly MethodInfo GiveGold = AccessTools.Method(AccessTools.TypeByName("ProjectTower.particles.particles.pickup.Gold"), "DrawAndGiveGold");

        // Never part of the world: only the fields the game's salt and gold code reads are filled in.
        private static Character _standIn;

        public static void Give(string side, int netId, int monsterIdx, bool boss)
        {
            var me = GameStateManager.GetMainCharacter();
            var p = GameStateManager.GetMainPlayer();
            if (me == null || p == null || monsterIdx < 0 || monsterIdx >= MonsterCatalog.catalog.Length) return;
            var def = MonsterCatalog.catalog[monsterIdx];
            if (_standIn == null) _standIn = new Character(0);
            var c = _standIn;
            c.exists = false;
            c.playerIdx = -1;
            c.monsterIdx = monsterIdx;
            c.boss = boss;
            c.loc = me.loc;
            c.origVec = Vector2.Zero;
            c.lastHitBy = me.ID;

            AddSalt.Invoke(p, new object[] { def, c });

            // The game drops gold as particles to walk over. They are dropped at the player's feet and collected at once.
            var particles = ParticleManager.particleList[AdditiveList].particle;
            var before = new HashSet<int>();
            for (var i = 0; i < particles.Length; i++)
                if (particles[i].exists && particles[i].type == GoldParticle) before.Add(i);
            DropGold.Invoke(c.update.death, null);
            var gold = 0;
            for (var i = 0; i < particles.Length; i++)
            {
                if (!particles[i].exists || particles[i].type != GoldParticle || before.Contains(i)) continue;
                gold += particles[i].flags;
                GiveGold.Invoke(null, new object[] { p, particles[i] });
                particles[i].exists = false;
            }
            CoopRuntime.Log.Event("loot_far", new { side, netId, monster = def.name, gold });
        }
    }
}
