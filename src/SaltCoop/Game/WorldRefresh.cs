using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.map;
using SaltCoop.Core.World;
using SaltCoop.Patches;

namespace SaltCoop.Game
{
    /// <summary>
    /// Resting or respawning refreshes the world's monsters except near the other online players (design 5.5). The host
    /// owns the monsters, so it runs the refresh, for itself or for a guest who asked; a guest only refreshes what it
    /// handles locally (traps) and asks the host for the rest.
    /// </summary>
    internal static class WorldRefresh
    {
        private static readonly MethodInfo SanctuaryRefresh = AccessTools.Method(typeof(MapMgr), "SanctuaryRefresh");

        private static byte? _refreshFor;
        private static readonly HashSet<byte> Deferred = new HashSet<byte>();
        private static bool _filtering;
        private static List<(float x, float y)> _protected;
        private static readonly Dictionary<int, int> KeptChars = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> KeptReserve = new Dictionary<int, int>();

        /// <summary>Replaces MapMgr.SanctuaryRefresh in a session; returns true to let the game run its own.</summary>
        public static bool OnRefresh()
        {
            if (CoopRuntime.IsHost) return !HostRefresh();
            if (HomeWorld.Active && CoopRuntime.HostWorld != null)
            {
                GuestRefresh();
                return false;
            }
            return true;
        }

        /// <summary>
        /// Host: a guest rested or respawned; refresh for it, sparing the host and the other guests. Rebuilding monsters
        /// also rebuilds every boss arena, so while anyone stands in an active arena the refresh waits until the fight ends.
        /// </summary>
        public static void RefreshFor(byte playerId)
        {
            if (!WorldEntry.IsWorldReady)
            {
                CoopRuntime.Log.Event("refresh_dropped", new { by = playerId });
                return;
            }
            if (AnyoneInArena())
            {
                if (Deferred.Add(playerId)) CoopRuntime.Log.Event("refresh_deferred", new { by = playerId });
                return;
            }
            RunFor(playerId);
        }

        /// <summary>Host, every frame: runs refreshes that waited for a boss fight to end.</summary>
        public static void Update()
        {
            if (Deferred.Count == 0 || !WorldEntry.IsWorldReady || AnyoneInArena()) return;
            foreach (var id in Deferred.ToList())
            {
                Deferred.Remove(id);
                RunFor(id);
            }
        }

        private static bool AnyoneInArena()
        {
            var triggers = MapMgr.map?.triggerMgr;
            if (triggers == null) return false;
            var me = GameStateManager.GetMainCharacter();
            if (me != null && triggers.GetActiveArenaIdx(me.loc) > -1) return true;
            return CoopRuntime.Puppets.LiveCharactersById.Any(t => triggers.GetActiveArenaIdx(t.c.loc) > -1);
        }

        private static void RunFor(byte playerId)
        {
            _refreshFor = playerId;
            try
            {
                SanctuaryRefresh.Invoke(null, null);
            }
            finally
            {
                _refreshFor = null;
            }
        }

        /// <summary>
        /// Called for every map entity while the filtered refresh rebuilds: a kept one keeps its monster, and one whose
        /// spawn point is near a protected player stays as it is, so a monster that player already killed stays dead.
        /// </summary>
        public static bool BeforeCreateMonster(int i)
        {
            if (!_filtering) return true;
            if (KeptChars.TryGetValue(i, out var k) && CharMgr.character[k].exists)
            {
                MapMgr.entityScript[i].charIdx = k;
                return false;
            }
            if (KeptReserve.TryGetValue(i, out var r) && MapMgr.reserveEntities.reserveChar[r].exists)
            {
                MapMgr.entityScript[i].reserveCharIdx = r;
                return false;
            }
            var segs = MapMgr.map?.layer?[19]?.seg;
            if (_protected != null && segs != null && i < segs.Length && segs[i] != null
                && RefreshFilter.ShouldKeep(segs[i].loc.X, segs[i].loc.Y, _protected)) return false;
            return true;
        }

        private static List<(float x, float y)> ProtectedPlayers()
        {
            var list = new List<(float x, float y)>();
            var me = GameStateManager.GetMainCharacter();
            Vector2? fire = _refreshFor == null ? me?.loc :
                CoopRuntime.Puppets.TryRealPlace(_refreshFor.Value, out var rest) ? rest.loc : (Vector2?)null;
            void Protect(Vector2 pos)
            {
                if (!fire.HasValue || Vector2.DistanceSquared(pos, fire.Value) > 600f * 600f)
                    list.Add((pos.X, pos.Y));
            }
            if (_refreshFor != null && me != null && me.hp > 0f) Protect(me.loc);
            foreach (var (id, c) in CoopRuntime.Puppets.LiveCharactersById)
            {
                if (id != _refreshFor && c.hp > 0f) Protect(CoopRuntime.Puppets.TryRealPlace(id, out var pos) ? pos.loc : c.loc);
            }
            return list;
        }

        private static bool IsRefreshedType(int type) => type <= 1 || (type >= 4 && type <= 9);

        /// <summary>The game's refresh with one change: what stands near a protected player stays as it is.</summary>
        private static bool HostRefresh()
        {
            var keep = ProtectedPlayers();
            var by = _refreshFor?.ToString() ?? "host";
            if (keep.Count == 0)
            {
                CoopRuntime.Log.Event("refresh_filtered", new { by, kept = 0, removed = -1, plain = true });
                return false;
            }
            bool Near(Vector2 v) => RefreshFilter.ShouldKeep(v.X, v.Y, keep);

            ClearDesecration();
            KeptChars.Clear();
            KeptReserve.Clear();
            int kept = 0, removed = 0;
            for (var k = 0; k < CharMgr.maxChars; k++)
            {
                var c = CharMgr.character[k];
                if (c.monsterIdx < 0 || c.monsterIdx >= MonsterCatalog.catalog.Length) continue;
                var def = MonsterCatalog.catalog[c.monsterIdx];
                var refreshed = c.mapIdx > -1 ? IsRefreshedType(def.type) : c.sanctuaryIdx <= -1 && c.playerIdx <= -1;
                if (!refreshed) continue;
                // The salt bat is made again from its owner's position, so keeping one would double it. A monster is near
                // where it stands or where it was placed, so one that wandered off a protected player is kept too.
                if (c.exists && (Near(c.loc) || (c.mapIdx > -1 && Near(c.origVec))) && def.name != "saltbat")
                {
                    kept++;
                    if (c.mapIdx > -1) KeptChars[c.mapIdx] = k;
                    continue;
                }
                if (c.exists) removed++;
                c.exists = false;
            }
            var reserve = MapMgr.reserveEntities.reserveChar;
            for (var l = 0; l < reserve.Length; l++)
            {
                if (!reserve[l].exists) continue;
                var type = MonsterCatalog.catalog[reserve[l].monsterIdx].type;
                var refreshed = type == 1 || (type >= 4 && type <= 9) || (type == 0 && reserve[l].npcIdx > -1);
                if (!refreshed) continue;
                if (Near(reserve[l].loc))
                {
                    kept++;
                    if (reserve[l].mapIdx > -1) KeptReserve[reserve[l].mapIdx] = l;
                    continue;
                }
                reserve[l].exists = false;
                removed++;
            }

            _filtering = true;
            _protected = keep;
            try
            {
                MapMgr.CreateMonsters(true, false);
            }
            finally
            {
                _filtering = false;
                _protected = null;
                KeptChars.Clear();
                KeptReserve.Clear();
            }
            CoopRuntime.Log.Event("refresh_filtered", new { by, kept, removed, plain = false });
            return true;
        }

        /// <summary>Guest: refresh only what this machine handles (traps); mirrors follow the host, which refreshes them.</summary>
        private static void GuestRefresh()
        {
            ClearDesecration();
            var removed = 0;
            for (var k = 0; k < CharMgr.maxChars; k++)
            {
                var c = CharMgr.character[k];
                if (c.monsterIdx < 0 || c.monsterIdx >= MonsterCatalog.catalog.Length) continue;
                if (CoopRuntime.Mirrors != null && CoopRuntime.Mirrors.IsMirror(c)) continue;
                var def = MonsterCatalog.catalog[c.monsterIdx];
                if (def.name != "saltbat" && MirrorPatches.IsReplicatedType(def)) continue;
                var refreshed = c.mapIdx > -1 ? IsRefreshedType(def.type) : c.sanctuaryIdx <= -1 && c.playerIdx <= -1;
                if (!refreshed) continue;
                if (c.exists) removed++;
                c.exists = false;
            }
            var reserve = MapMgr.reserveEntities.reserveChar;
            for (var l = 0; l < reserve.Length; l++)
            {
                if (!reserve[l].exists) continue;
                var def = MonsterCatalog.catalog[reserve[l].monsterIdx];
                if (MirrorPatches.IsReplicatedType(def) || !IsRefreshedType(def.type) || def.type == 0) continue;
                reserve[l].exists = false;
            }
            MapMgr.CreateMonsters(true, false);
            CoopRuntime.SendRefreshRequest();
            CoopRuntime.Log.Event("refresh_local", new { removed });
        }

        private static void ClearDesecration()
        {
            var sanctuaries = MapMgr.sanctuaryMgr.sanctuaries;
            for (var i = 0; i < sanctuaries.Length; i++)
            {
                if (sanctuaries[i] == null || !(sanctuaries[i].desecrationFrame > 0f)) continue;
                for (var j = 0; j < CharMgr.maxChars; j++)
                {
                    if (CharMgr.character[j].sanctuaryIdx == i) CharMgr.character[j].exists = false;
                }
                sanctuaries[i].desecrationFrame = 0f;
                sanctuaries[i].desecrationAlpha = 0f;
            }
        }
    }
}
