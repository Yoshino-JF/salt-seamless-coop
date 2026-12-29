using System.Reflection;
using HarmonyLib;
using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.player;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// Guest: the local player's share of a host monster's death (design 5.6), settled when the host announces the kill.
    /// With a mirror of the monster here, the game's own code runs on it: the salt at once, as AddBeastKill gives it; gold
    /// and drops when the body goes, as TryDropOnDeath drops them, rolled with the local player's luck. Without one the
    /// monster died far away, and the player is given salt and gold alone. A kill the host never had pays nothing.
    /// </summary>
    internal static class MirrorLoot
    {
        private static readonly MethodInfo AddBeastKill = AccessTools.Method(typeof(PlayerMgr), "AddBeastKill");

        /// <summary>True while this class runs the game's outcomes on a mirror; KillPatches lets them through only then.</summary>
        public static bool Giving { get; private set; }

        public static void OnKillShare(SaltCoop.Core.Protocol.KillShare kill)
        {
            if (!WorldEntry.IsWorldReady || CoopRuntime.Mirrors == null) return;
            if (MirrorManager.TryOrigin(kill.NetId, out var origin)) MirrorManager.RecoverDebt(origin);
            if (CoopRuntime.Mirrors.ConfirmDeath(kill.NetId, kill.Boss)) return;
            var known = kill.MonsterIdx >= 0 && kill.MonsterIdx < MonsterCatalog.catalog.Length;
            CoopRuntime.Log.Event("loot_salt", new { side = "guest", netId = (int)kill.NetId, monster = known ? MonsterCatalog.catalog[kill.MonsterIdx].name : "?", near = false });
            FarShare.Give("guest", kill.NetId, kill.MonsterIdx, kill.Boss);
        }

        public static void OnDeathConfirmed(Character mirror, ushort netId, DeathOutcomes outcomes, bool boss)
        {
            if (!outcomes.TakeSalt() || !KnownMonster(mirror)) return;
            var def = MonsterCatalog.catalog[mirror.monsterIdx];
            var keepBoss = mirror.boss;
            Giving = true;
            try
            {
                // The game pays a boss differently; the mirror is one only while the game's own code settles it.
                mirror.boss = boss;
                AddBeastKill.Invoke(null, new object[] { def, mirror });
            }
            finally
            {
                mirror.boss = keepBoss;
                Giving = false;
            }
            CoopRuntime.Log.Event("loot_salt", new { side = "guest", netId = (int)netId, monster = def.name, near = true });
        }

        public static void OnRemoved(Character mirror, ushort netId, DeathOutcomes outcomes, bool boss)
        {
            var me = GameStateManager.GetMainCharacter();
            if (me == null || !KnownMonster(mirror) || !outcomes.TakeDrops()) return;
            var keep = mirror.lastHitBy;
            var keepBoss = mirror.boss;
            Giving = true;
            try
            {
                // The gold bonus reads the killer from the body, the drop roll from the argument: both are this player.
                mirror.lastHitBy = me.ID;
                mirror.boss = boss;
                mirror.update.death.TryDropOnDeath(me.ID);
            }
            finally
            {
                mirror.lastHitBy = keep;
                mirror.boss = keepBoss;
                Giving = false;
            }
            CoopRuntime.Log.Event("loot_drops", new { side = "guest", netId = (int)netId, monster = MonsterCatalog.catalog[mirror.monsterIdx].name, near = true });
        }

        private static bool KnownMonster(Character c) => c != null && c.monsterIdx >= 0 && c.monsterIdx < MonsterCatalog.catalog.Length;
    }
}
