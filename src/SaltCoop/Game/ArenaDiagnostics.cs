using System.Collections.Generic;
using HarmonyLib;
using Microsoft.Xna.Framework;
using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.map;
using ProjectTower.map.triggers;

namespace SaltCoop.Game
{
    /// <summary>
    /// Test builds (--smoke-input): once a second, what this machine thinks of the boss arenas near its player — whether
    /// each is active, which character it counts as its boss, the player's current arena, the intro — so a smoke run shows
    /// how a boss fight looks on host and guest. Logs nothing when no arena is near.
    /// </summary>
    internal static class ArenaDiagnostics
    {
        private const double IntervalSeconds = 1;
        private const float NearPx = 6400f;
        private static readonly AccessTools.FieldRef<Arena, Vector2> ArenaLoc = AccessTools.FieldRefAccess<Arena, Vector2>("loc");
        private static readonly AccessTools.FieldRef<Arena, Vector2> ArenaScale = AccessTools.FieldRefAccess<Arena, Vector2>("scale");
        private static readonly AccessTools.FieldRef<Arena, Vector2> ArenaSrcScale = AccessTools.FieldRefAccess<Arena, Vector2>("srcScale");
        private static double _last;

        public static void Update(double now)
        {
            if (!CoopRuntime.Options.SmokeInput || !WorldEntry.IsWorldReady || now - _last < IntervalSeconds) return;
            _last = now;
            var me = GameStateManager.GetMainCharacter();
            var p = GameStateManager.GetMainPlayer();
            var arenas = MapMgr.map?.triggerMgr?.arena;
            if (me == null || p == null || arenas == null) return;
            var near = new List<object>();
            for (var i = 0; i < arenas.Length; i++)
            {
                var a = arenas[i];
                if (a == null || (ArenaLoc(a) - me.loc).Length() > NearPx) continue;
                var bossIdx = a.bossCharIdx[0];
                var boss = bossIdx >= 0 && bossIdx < CharMgr.character.Length ? CharMgr.character[bossIdx] : null;
                var live = boss != null && boss.exists && boss.monsterIdx >= 0 && boss.monsterIdx < MonsterCatalog.catalog.Length;
                near.Add(new
                {
                    idx = i,
                    active = a.active,
                    bossCount = a.bossCount,
                    bossMap = a.bossMapIdx[0],
                    bossChar = bossIdx,
                    boss = live ? MonsterCatalog.catalog[boss.monsterIdx].name : null,
                    bossFlag = live && boss.boss,
                    bossMirror = live && CoopRuntime.Mirrors != null && CoopRuntime.Mirrors.IsMirror(boss),
                    bossHp = live ? boss.hp : 0f,
                    bossMaxHp = live ? boss.stats.GetMaxHP() : 0f,
                    // The health the boss bar shows (it moves toward the real health at 200 a second).
                    bossShown = live ? boss.update.gHP : 0f,
                    bossAnim = live ? boss.anim.animName : null,
                    // The arena's own rectangle (Arena.GetIntersect): left, right, top, bottom.
                    rect = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0},{1:0},{2:0},{3:0}",
                        ArenaLoc(a).X - ArenaSrcScale(a).X * ArenaScale(a).X, ArenaLoc(a).X + ArenaSrcScale(a).X * ArenaScale(a).X,
                        ArenaLoc(a).Y - ArenaSrcScale(a).Y * ArenaScale(a).Y, ArenaLoc(a).Y + ArenaSrcScale(a).Y * ArenaScale(a).Y),
                });
            }
            if (near.Count == 0) return;
            // Inside an arena: everyone in it, as this machine sees them.
            var here = p.camMgr.latestArenaIdx;
            if (here >= 0 && here < arenas.Length && arenas[here] != null)
            {
                var chars = new List<string>();
                for (var j = 0; j < CharMgr.character.Length; j++)
                {
                    var c = CharMgr.character[j];
                    if (!c.exists || c.playerIdx > -1 || !arenas[here].GetIntersect(c.loc) || c.monsterIdx < 0 || c.monsterIdx >= MonsterCatalog.catalog.Length) continue;
                    var d = MonsterCatalog.catalog[c.monsterIdx];
                    var mirror = CoopRuntime.Mirrors != null && CoopRuntime.Mirrors.IsMirror(c);
                    var puppet = CoopRuntime.Puppets != null && CoopRuntime.Puppets.IsPuppet(c);
                    if (puppet) continue;
                    chars.Add($"{j}:{d.name} type{d.type} fl{d.flags} ai{d.ai} team{c.team} boss{(c.boss ? 1 : 0)} map{c.mapIdx} hp{(int)c.hp} {c.anim.animName}{(mirror ? " M" : "")}{(c.ethereal ? " E" : "")}");
                }
                CoopRuntime.Log.Event("arena_chars", new { arena = here, chars });
            }
            var screen = MapEdit.ScrollManager.GetScreenLoc(me.loc - new Vector2(0, 40), 0);
            CoopRuntime.Log.Event("arena_state", new
            {
                x = me.loc.X,
                y = me.loc.Y,
                visible = screen.X >= 0 && screen.Y >= 0 && screen.X < MapEdit.ScrollManager.screenSize.X && screen.Y < MapEdit.ScrollManager.screenSize.Y,
                latest = p.camMgr.latestArenaIdx,
                activeHere = MapMgr.map.triggerMgr.GetActiveArenaIdx(me.loc),
                toast = BossToast.active,
                toastOk = BossToast.confirmedOkay,
                toastFrame = BossToast.frame,
                deadFrame = GameStateManager.uberDeadFrame,
                camX = p.camMgr.scroll.X,
                camY = p.camMgr.scroll.Y,
                watchX = BossFights.Watched?.loc.X,
                watchChar = BossFights.Watched?.ID ?? -1,
                camChar = BossFights.CameraCharIdx,
                arenas = near,
            });
        }
    }
}
