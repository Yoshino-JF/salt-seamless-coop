using System.Collections.Generic;
using System.Linq;
using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.map;
using ProjectTower.player;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>Host-side numbers that show whether monsters stay active around every player.</summary>
    internal static class ActiveAreaDiagnostics
    {
        private const double LogIntervalSeconds = 5;
        private static double _lastLog;
        private static bool _farMonsterLogged;

        /// <summary>The monster types the host owns and sends to guests: humanoids, regular monsters and mimics.</summary>
        public static bool IsCombatMonster(Character c)
        {
            if (c.monsterIdx < 0 || c.monsterIdx >= MonsterCatalog.catalog.Length) return false;
            var def = MonsterCatalog.catalog[c.monsterIdx];
            // Sanctuary merchants and guards use humanoid definitions too; they belong to their sanctuary, not to combat.
            return (def.type == 0 || def.type == 1 || def.type == 8) && c.npcIdx == -1 && c.sanctuaryIdx < 0 && def.flags != 2;
        }

        public static void Update(double now)
        {
            if (CoopRuntime.Options.SmokeInput && !_farMonsterLogged)
            {
                LogFarMonster();
                // Which monsters use giant hit rectangles; smoke scenes pick from these to test them.
                var giants = new List<string>();
                foreach (var def in MonsterCatalog.catalog)
                {
                    if (def != null && def.giant) giants.Add(def.name + (def.type == 1 ? "" : "/t" + def.type));
                }
                CoopRuntime.Log.Event("smoke_giants", new { names = string.Join(",", giants) });
                LogFlatGround();
            }
            if (now - _lastLog < LogIntervalSeconds) return;
            _lastLog = now;

            var players = new List<(byte id, Character c)>();
            var main = GameStateManager.GetMainCharacter();
            if (main != null) players.Add((0, main));
            if (CoopRuntime.Puppets != null) players.AddRange(CoopRuntime.Puppets.LiveCharactersById);

            var monsters = new List<Character>();
            var existing = 0;
            for (var i = 0; i < CharMgr.maxChars; i++)
            {
                var c = CharMgr.character[i];
                if (!c.exists) continue;
                existing++;
                if (c.playerIdx == -1 && IsCombatMonster(c)) monsters.Add(c);
            }

            foreach (var (id, c) in players)
            {
                var cell = new[] { ActiveArea.CellOf(c.loc.X, c.loc.Y) };
                var near = monsters.Count(m => ActiveArea.IsNear(ActiveArea.CellOf(m.loc.X, m.loc.Y), cell));
                CoopRuntime.Log.Event("active_near_player", new { id, near, x = c.loc.X, y = c.loc.Y });
            }
            CoopRuntime.Log.Event("char_slots", new { existing, maxChars = CharMgr.maxChars, capacity = CharMgr.character.Length });
        }

        /// <summary>For choosing a test field: the longest stretches of solid ground with open air above them.</summary>
        private static void LogFlatGround()
        {
            var map = MapMgr.map;
            if (map?.col == null) return;
            const int headroom = 12; // cells of 32 px
            var runs = new List<(int x0, int x1, int y)>();
            for (var y = headroom + 1; y < map.yUnits; y++)
            {
                var start = -1;
                for (var x = 0; x <= map.xUnits; x++)
                {
                    var ok = x < map.xUnits && map.col[x, y].col == 1;
                    for (var h = 1; ok && h <= headroom; h++) ok = map.col[x, y - h].col == 0;
                    if (ok && start < 0) start = x;
                    if (!ok && start >= 0)
                    {
                        runs.Add((start, x - 1, y));
                        start = -1;
                    }
                }
            }
            var segs = map.layer[19]?.seg;
            var logged = 0;
            foreach (var r in runs.Where(r => r.x1 - r.x0 >= 40).OrderByDescending(r => r.x1 - r.x0))
            {
                // Boss arenas are the widest flat places; teleporting into one starts the fight, so leave them out.
                var inArena = false;
                for (var x = r.x0; x <= r.x1 && !inArena; x += 8)
                    inArena = map.triggerMgr.GetActiveArenaIdx(new Microsoft.Xna.Framework.Vector2(x * 64, r.y * 32 - 100), false) > -1;
                if (inArena) continue;
                var monsters = 0;
                if (segs != null)
                {
                    foreach (var seg in segs)
                    {
                        var idx = MonsterCatalog.GetIdxFromString(seg.texture);
                        if (idx < 0 || MonsterCatalog.catalog[idx].type > 1) continue;
                        if (seg.loc.X >= r.x0 * 64 - 1600 && seg.loc.X <= (r.x1 + 1) * 64 + 1600 && System.Math.Abs(seg.loc.Y - r.y * 32) < 800) monsters++;
                    }
                }
                CoopRuntime.Log.Event("smoke_flat_ground", new { widthPx = (r.x1 - r.x0 + 1) * 64, x0 = r.x0 * 64, x1 = (r.x1 + 1) * 64, groundY = r.y * 32, monsters });
                if (++logged == 10) break;
            }
        }

        /// <summary>For the smoke tests: up to three reserved regular monsters in different cells, at least three cells from the host.</summary>
        private static void LogFarMonster()
        {
            var main = GameStateManager.GetMainCharacter();
            var segs = MapMgr.map?.layer[19]?.seg;
            if (main == null || segs == null || MapMgr.entityScript == null) return;
            _farMonsterLogged = true;
            var hostCell = ActiveArea.CellOf(main.loc.X, main.loc.Y);
            var candidates = new List<(int mapIdx, (int, int) cell, int distance)>();
            for (var i = 0; i < segs.Length && i < MapMgr.entityScript.Length; i++)
            {
                var idx = MonsterCatalog.GetIdxFromString(segs[i].texture);
                if (idx < 0) continue;
                var def = MonsterCatalog.catalog[idx];
                if (def.type != 1 || def.flags == 2 || MapMgr.entityScript[i].reserveCharIdx < 0) continue;
                // Not in a boss arena: a guest sent there would start a boss fight and pull the host over.
                var arenas = MapMgr.map.triggerMgr?.arena;
                if (arenas != null && arenas.Any(a => a != null && a.GetIntersect(segs[i].loc))) continue;
                var cell = ActiveArea.CellOf(segs[i].loc.X, segs[i].loc.Y);
                var distance = System.Math.Max(System.Math.Abs(cell.cx - hostCell.cx), System.Math.Abs(cell.cy - hostCell.cy));
                if (distance >= 3) candidates.Add((i, cell, distance));
            }

            var picked = new List<(int mapIdx, (int, int) cell, int distance)>();
            foreach (var c in candidates.OrderBy(c => c.distance))
            {
                // Different cells that are also at least three cells from each other, so each fake has its own area.
                if (picked.Any(p => System.Math.Max(System.Math.Abs(p.cell.Item1 - c.cell.Item1), System.Math.Abs(p.cell.Item2 - c.cell.Item2)) < 3)) continue;
                picked.Add(c);
                if (picked.Count == 3) break;
            }
            if (picked.Count == 0) CoopRuntime.Log.Event("smoke_far_monster", new { rank = 0, mapIdx = -1 });
            for (var r = 0; r < picked.Count; r++)
            {
                var seg = segs[picked[r].mapIdx];
                CoopRuntime.Log.Event("smoke_far_monster", new { rank = r, mapIdx = picked[r].mapIdx, name = seg.texture, x = seg.loc.X, y = seg.loc.Y, cells = picked[r].distance });
            }
        }
    }
}
