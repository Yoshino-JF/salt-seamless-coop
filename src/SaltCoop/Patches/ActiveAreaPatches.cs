using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MapEdit;
using MapEdit.map;
using Microsoft.Xna.Framework;
using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.character.update;
using ProjectTower.gamestate;
using ProjectTower.gameservices.charSequence;
using ProjectTower.map;
using ProjectTower.map.triggers;
using ProjectTower.player;
using ProjectTower.smash;
using SaltCoop.Core.World;

namespace SaltCoop.Patches
{
    /// <summary>
    /// The game keeps monsters alive only around the host's camera. While hosting a session, the same rules apply around
    /// every player: the host's camera cell plus each puppet's cell. Everything else stays the game's own behaviour, and
    /// outside a hosted session the original methods run unchanged.
    /// </summary>
    internal static class ActiveAreaPatches
    {
        private static readonly MethodInfo MoveCharToReserve = AccessTools.Method(typeof(ReserveEntities), "MoveMapChartoReserve");
        private static readonly MethodInfo MoveSmashToReserve = AccessTools.Method(typeof(ReserveEntities), "MoveMapSmashabletoReserve");
        private static readonly MethodInfo GetActiveArenaIdx = AccessTools.Method(typeof(TriggerMgr), "GetActiveArenaIdx", new[] { typeof(Character) });

        private static readonly MethodInfo RandomFloat = AccessTools.Method(AccessTools.TypeByName("ProjectTower.Rand"), "GetRandomFloat");

        /// <summary>
        /// Four players in four places keep four 3x3 areas alive, which filled all 128 of the game's character slots in
        /// the spread smoke test. Nothing else is sized by that number, so the array is simply made larger.
        /// </summary>
        public const int CharacterSlots = 256;

        private static readonly List<(int, int)> Cells = new List<(int, int)>();
        private static readonly List<Character> PlayerChars = new List<Character>();

        public static IReadOnlyList<(int, int)> PlayerCells => Cells;

        private static bool Active => CoopRuntime.IsHost;

        public static void Apply(Harmony harmony)
        {
            Prefix(harmony, AccessTools.Method(typeof(ReserveEntities), "Update"), nameof(UpdatePrefix));
            Prefix(harmony, AccessTools.Method(typeof(ReserveEntities), "MoveMapEntitiesToReserve"), nameof(ToReservePrefix));
            Prefix(harmony, AccessTools.Method(typeof(ReserveEntities), "MoveReserveEntitiesToMap"), nameof(ToMapPrefix));
            Prefix(harmony, AccessTools.Method(typeof(ReserveEntities), "AddMapCharacter"), nameof(AddMapCharacterPrefix));
            Prefix(harmony, AccessTools.Method(typeof(ReserveEntities), "AddMapSmashable"), nameof(AddMapSmashablePrefix));
            Prefix(harmony, AccessTools.Method(typeof(CharUpdate), "UpdateSpawningCreature"), nameof(SpawningPrefix));
            harmony.Patch(AccessTools.Method(typeof(CharMgr), "Init"), postfix: new HarmonyMethod(typeof(ActiveAreaPatches), nameof(ExpandCharactersPostfix)));
        }

        private static void ExpandCharactersPostfix()
        {
            var old = CharMgr.character;
            if (old == null || old.Length >= CharacterSlots) return;
            var grown = new Character[CharacterSlots];
            System.Array.Copy(old, grown, old.Length);
            for (var i = old.Length; i < grown.Length; i++) grown[i] = new Character(i);
            CharMgr.character = grown;
        }

        private static void Prefix(Harmony harmony, MethodBase target, string name) =>
            harmony.Patch(target, new HarmonyMethod(typeof(ActiveAreaPatches), name));

        /// <summary>The host's camera cell and every live puppet's cell, plus the characters they belong to.</summary>
        private static void Refresh()
        {
            Cells.Clear();
            PlayerChars.Clear();
            var main = MainPlayer();
            if (main != null) Cells.Add(ActiveArea.CellOf(main.camMgr.scroll.X, main.camMgr.scroll.Y));
            var mainChar = GameStateManager.GetMainCharacter();
            if (mainChar != null) PlayerChars.Add(mainChar);
            if (CoopRuntime.Puppets == null) return;
            foreach (var c in CoopRuntime.Puppets.LiveCharacters)
            {
                Cells.Add(ActiveArea.CellOf(c.loc.X, c.loc.Y));
                PlayerChars.Add(c);
            }
        }

        private static Player MainPlayer()
        {
            var idx = GameStateManager.mainPlayerIdx;
            return idx >= 0 && idx < PlayerMgr.player.Length ? PlayerMgr.player[idx] : null;
        }

        private static bool IsNear(Vector2 loc) => ActiveArea.IsNear(ActiveArea.CellOf(loc.X, loc.Y), Cells);

        private static string _lastKey;

        private static bool UpdatePrefix(ReserveEntities __instance)
        {
            if (!Active)
            {
                _lastKey = null;
                return true;
            }
            Refresh();
            // Keep slot 0 as the game computes it, in case anything else reads it.
            var main = MainPlayer();
            if (main != null)
            {
                __instance.pSX[0] = (int)(main.camMgr.scroll.X / 3200f);
                __instance.pSY[0] = (int)(main.camMgr.scroll.Y / 1600f);
            }
            var key = string.Join(";", Cells.Distinct().OrderBy(c => c).Select(c => c.Item1 + "," + c.Item2));
            if (key == _lastKey) return false;
            _lastKey = key;
            ToReservePrefix(__instance);
            ToMapPrefix(__instance);
            return false;
        }

        private static bool ToReservePrefix(ReserveEntities __instance)
        {
            if (!Active) return true;
            if (Cells.Count == 0) Refresh();
            for (var i = 0; i < CharMgr.maxChars; i++)
            {
                var c = CharMgr.character[i];
                if (!c.exists || c.playerIdx != -1) continue;
                if (c.boss && IsInAnyPlayersArena(i)) continue;
                if (IsNear(c.loc)) continue;
                if (c.bossParentIdx > -1 || c.removeIfReserve)
                {
                    c.exists = false;
                }
                else if (c.grabbing <= -1)
                {
                    if (CoopRuntime.Options.SmokeInput) CoopRuntime.Log.Event("reserve_moved", new { mapIdx = c.mapIdx });
                    Game.MonsterCapture.MovedToReserve.Add(c);
                    MoveCharToReserve.Invoke(__instance, new object[] { c });
                }
            }

            for (var k = 0; k < SmashMgr.smashable.Length; k++)
            {
                var s = SmashMgr.smashable[k];
                if (!s.exists || IsNear(s.loc)) continue;
                if (s.seqIdx > -1)
                {
                    var sequence = CharSequenceMgr.charSequence[s.seqIdx];
                    if (sequence.smashIdx == k) sequence.phase = 0;
                    s.exists = false;
                }
                else
                {
                    MoveSmashToReserve.Invoke(__instance, new object[] { s });
                }
            }
            return false;
        }

        private static bool ToMapPrefix(ReserveEntities __instance)
        {
            if (!Active) return true;
            if (Cells.Count == 0) Refresh();
            for (var i = 0; i < __instance.reserveChar.Length; i++)
            {
                if (__instance.reserveChar[i].exists && IsNear(__instance.reserveChar[i].loc)) __instance.reserveChar[i].InitToCharacter();
            }
            for (var j = 0; j < __instance.reserveSmashable.Length; j++)
            {
                if (__instance.reserveSmashable[j].exists && IsNear(__instance.reserveSmashable[j].loc)) __instance.reserveSmashable[j].InitToSmashable();
            }
            return false;
        }

        /// <summary>Near any player the monster goes straight onto the map; otherwise the original puts it in reserve.</summary>
        private static bool AddMapCharacterPrefix(Seg seg, ref bool __result)
        {
            if (!Active) return true;
            if (Cells.Count == 0) Refresh();
            if (!IsNear(seg.loc)) return true;
            __result = false;
            return false;
        }

        private static bool AddMapSmashablePrefix(Vector2 loc, ref bool __result)
        {
            if (!Active) return true;
            if (Cells.Count == 0) Refresh();
            if (!IsNear(loc)) return true;
            __result = false;
            return false;
        }

        private static bool IsInAnyPlayersArena(int charIdx)
        {
            var triggers = MapMgr.map?.triggerMgr;
            if (triggers == null) return false;
            foreach (var pc in PlayerChars)
            {
                var arenaIdx = (int)GetActiveArenaIdx.Invoke(triggers, new object[] { pc });
                if (arenaIdx < 0) continue;
                var arena = triggers.arena[arenaIdx];
                for (var j = 0; j < arena.bossCount; j++)
                {
                    if (arena.bossCharIdx[j] == charIdx) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// A creature that rises out of the ground only progresses while on screen. The host checks its own camera and a
        /// one-screen virtual camera centred on each puppet, the way the game checks both screens in local co-op.
        /// </summary>
        private static bool SpawningPrefix(Character ___c, MonsterDef mDef, float frameTime, ref bool __result)
        {
            if (!Active) return true;
            var c = ___c;
            if (mDef.flags == 8) c.anim.SetAnimation("deadin", true, false);
            if (c.spawnin <= 1f)
            {
                c.spawnin -= frameTime;
                __result = false;
                return false;
            }

            var cameras = new List<(Vector2 scroll, float zoom)> { (ScrollManager.scroll, ScrollManager.zoom) };
            if (CoopRuntime.Puppets != null)
            {
                foreach (var p in CoopRuntime.Puppets.LiveCharacters) cameras.Add((p.loc, 1f));
            }

            var savedScroll = ScrollManager.scroll;
            var savedZoom = ScrollManager.zoom;
            try
            {
                foreach (var (scroll, zoom) in cameras)
                {
                    ScrollManager.scroll = scroll;
                    ScrollManager.zoom = zoom;
                    if (!OnScreen(c.loc, 200f, 100f)) continue;
                    c.spawnin -= frameTime;
                    if (c.spawnin > 1f) continue;
                    var risen = 0;
                    for (var j = 0; j < CharMgr.maxChars; j++)
                    {
                        var other = CharMgr.character[j];
                        if (other.exists && other.team == 1 && other.spawnin < 1f && other.hp > 0f && OnScreen(other.loc, 100f, 100f)) risen++;
                    }
                    if (risen < 4) c.anim.SetAnimation("deadin", true, true);
                    else c.spawnin = (float)RandomFloat.Invoke(null, new object[] { 1.5f, 3f });
                }
            }
            finally
            {
                ScrollManager.scroll = savedScroll;
                ScrollManager.zoom = savedZoom;
            }
            __result = true;
            return false;
        }

        private static bool OnScreen(Vector2 loc, float marginX, float marginY)
        {
            var screen = ScrollManager.GetScreenLoc(loc, 0);
            return screen.X > marginX && screen.Y > marginY
                && screen.X < ScrollManager.screenSize.X - marginX && screen.Y < ScrollManager.screenSize.Y - marginY;
        }
    }
}
