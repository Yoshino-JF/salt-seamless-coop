using HarmonyLib;
using ProjectTower.map.triggers;
using SaltCoop.Game;

namespace SaltCoop.Patches
{
    /// <summary>Boss arenas across machines: see BossFights.</summary>
    internal static class BossPatches
    {
        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Arena), "Update"),
                new HarmonyMethod(typeof(BossFights), nameof(BossFights.ArenaUpdatePrefix)),
                new HarmonyMethod(typeof(BossFights), nameof(BossFights.ArenaUpdatePostfix)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.director.CamMgr), "Update"),
                new HarmonyMethod(typeof(BossFights), nameof(BossFights.CamUpdatePrefix)),
                finalizer: new HarmonyMethod(typeof(BossFights), nameof(BossFights.CamUpdateFinalizer)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.map.triggers.TriggerMgr), "VanquishBoss"),
                postfix: new HarmonyMethod(typeof(BossPatches), nameof(VanquishPostfix)));
            // Two separate pairs, one after the other: HUD.DrawPostHUD, which calls both, is too small to patch (it is
            // inlined); each pair puts back what it changed before the next one runs.
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.gamestate.GameStateManager), "Draw"),
                new HarmonyMethod(typeof(BossFights), nameof(BossFights.DrawPrefix)),
                new HarmonyMethod(typeof(BossFights), nameof(BossFights.DrawPostfix)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.hud.HUD), "DrawBossHUD"),
                new HarmonyMethod(typeof(BossFights), nameof(BossFights.DrawPrefix)),
                new HarmonyMethod(typeof(BossFights), nameof(BossFights.DrawPostfix)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.sanctuary.Sanctuary), "RefreshChar"),
                new HarmonyMethod(typeof(BossPatches), nameof(RestPrefix)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.menu.MenuMgr), "DoSpecialTrans"), new HarmonyMethod(typeof(BossFights), nameof(BossFights.LoadPrefix)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.gamestate.BossToast), "Set"), new HarmonyMethod(typeof(BossFights), nameof(BossFights.BossToastSetPrefix)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.character.update.CharUpdateDeath), "SetSaltTaker",
                new[] { typeof(ProjectTower.player.Player), typeof(Microsoft.Xna.Framework.Vector2) }),
                new HarmonyMethod(typeof(BossFights), nameof(BossFights.BossDebtPrefix)));
            foreach (var by in new[] { typeof(int), typeof(Microsoft.Xna.Framework.Vector2) })
                harmony.Patch(AccessTools.Method(typeof(ProjectTower.character.update.CharUpdateDeath), "SetSaltTaker", new[] { typeof(ProjectTower.player.Player), by }),
                    new HarmonyMethod(typeof(BossFights), nameof(BossFights.SaltTakerPrefix)));
        }

        /// <summary>
        /// Host: a boss was beaten and the game gave its drops (runes among them) to the host's own player. Everyone else
        /// online gets the same, as with any fixed item (design 5.4, 5.6).
        /// </summary>
        private static void VanquishPostfix(ProjectTower.map.triggers.TriggerMgr __instance, int cID)
        {
            var p = ProjectTower.gamestate.GameStateManager.GetMainPlayer();
            if (!CoopRuntime.IsHost || !CoopRuntime.InSession || p == null || __instance.arena == null) return;
            foreach (var arena in __instance.arena)
            {
                if (arena == null) continue;
                // The game gives the drops of every boss of the arena whose last boss fell, whichever that was (three kings).
                var won = false;
                for (var j = 0; j < arena.bossCount && j < arena.bossMapIdx.Length; j++) won |= arena.bossMapIdx[j] == cID;
                if (!won) continue;
                for (var k = 0; k < arena.bossCount && k < arena.bossMapIdx.Length; k++)
                {
                    if (arena.bossDrops[k] == null) continue;
                    var key = SaltCoop.Core.World.SharedLoot.BossDropKey(arena.bossFlag[k] ?? ("map" + arena.bossMapIdx[k] + ":" + k));
                    var counts = SharedPickups.Counts(p, arena.bossDrops[k]);
                    SharedPickups.OnLocalTake(key, arena.bossDrops[k], false, counts, counts);
                    CoopRuntime.Log.Event("boss_drops_shared", new { cID, boss = arena.bossMapIdx[k], flag = arena.bossFlag[k], key });
                }
            }
        }

        /// <summary>No resting from the moment anyone enters a boss arena until the fight ends (design 5.4).</summary>
        private static bool RestPrefix(ProjectTower.player.Player p)
        {
            if (!BossFights.InFight || p == null || p.ID != ProjectTower.gamestate.GameStateManager.mainPlayerIdx) return true;
            CoopRuntime.SetStatus("Boss 战进行中，不能休息");
            CoopRuntime.Log.Event("rest_refused", new { reason = "boss_fight" });
            return false;
        }
    }
}
