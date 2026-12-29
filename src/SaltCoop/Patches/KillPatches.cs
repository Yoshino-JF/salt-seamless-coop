using System.Linq;
using HarmonyLib;
using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.hit;
using ProjectTower.map;
using ProjectTower.player;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;
using SaltCoop.Game;

namespace SaltCoop.Patches
{
    /// <summary>
    /// A guest plays the game's own death code on a mirror its hit killed (or on a corpse it hit), so the kill looks and
    /// feels as it does in the game: the death sound, the body bursting when the game would burst it, the camera shake and
    /// the rumble that follows it. The host reports bursts it plays, so tests can compare.
    ///
    /// Every machine settles a death for its own player (design 5.6), and everyone online gets its salt and gold. The host
    /// tells the guests of every kill (KillShare). Near the kill, the host keeps the game's outcomes for its own player:
    /// salt and the beast count (AddBeastKill), gold and random drops rolled with the host's own luck (TryDropOnDeath).
    /// Far from it, while a guest is online, the host is given salt and gold alone (FarShare). On a mirror the outcomes
    /// only run inside MirrorLoot, once the host has announced the kill, never in the guest's own death check.
    ///
    /// A named enemy's own item (its map "drop" line, under its flag) is everyone's: while a guest is online the host drops
    /// it as a pickup of its own, apart from the host's random roll, and sends it to the guests so it falls there too.
    /// </summary>
    internal static class KillPatches
    {
        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(HitDeath), "CheckDeath"),
                postfix: new HarmonyMethod(typeof(KillPatches), nameof(CheckDeathPostfix)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.character.update.CharUpdateDeath), "TryDropOnDeath"),
                new HarmonyMethod(typeof(KillPatches), nameof(DropPrefix)), new HarmonyMethod(typeof(KillPatches), nameof(DropPostfix)));
            harmony.Patch(AccessTools.Method(typeof(PlayerMgr), "AddBeastKill"),
                new HarmonyMethod(typeof(KillPatches), nameof(BeastKillPrefix)));
            harmony.Patch(AccessTools.Method(typeof(PlayerMgr), "RecoverSalt"),
                new HarmonyMethod(typeof(KillPatches), nameof(RecoverSaltPrefix)));
            harmony.Patch(AccessTools.Method(typeof(CharRects), "MakeRealSaltBomb"),
                new HarmonyMethod(typeof(KillPatches), nameof(RealSaltBombPrefix)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.character.physics.CharGib), "Init"),
                postfix: new HarmonyMethod(typeof(KillPatches), nameof(GibPostfix)));
        }

        private static bool IsMirror(Character c) => c != null && CoopRuntime.Mirrors != null && CoopRuntime.Mirrors.IsMirror(c);

        private static void CheckDeathPostfix(Character c)
        {
            if (IsMirror(c)) CoopRuntime.Mirrors.AfterLocalDeathCheck(c);
        }

        private const int NothingSwapped = int.MinValue;

        private static bool GuestsOnline => CoopRuntime.IsHost && CoopRuntime.Puppets != null && CoopRuntime.Puppets.LiveCharactersById.Any();

        private static readonly DeathDecisions Decisions = new DeathDecisions();

        /// <summary>
        /// Host: whether its own player settles this death in full, as the game does. Always so while no guest is online.
        /// Decided once per death: the salt and the drops are settled up to half a second apart, and the answer must not
        /// change in between (the host crossing a cell edge, the last guest leaving).
        /// </summary>
        private static bool HostNear(Character c, out Character main)
        {
            var me = GameStateManager.GetMainCharacter();
            main = me;
            var guests = GuestsOnline;
            return Decisions.Decide(c, CoopRuntime.Now,
                () => me == null ? !guests : SharedLoot.HostIsNear(guests, c.loc.X, c.loc.Y, me.loc.X, me.loc.Y));
        }

        private static int NetIdOf(Character c) => CoopRuntime.Capture != null && CoopRuntime.Capture.TryGetNetId(c, out var id) ? id : -1;

        private static string NameOf(Character c) =>
            c.monsterIdx >= 0 && c.monsterIdx < MonsterCatalog.catalog.Length ? MonsterCatalog.catalog[c.monsterIdx].name : "?";

        private sealed class DropState
        {
            public int KeptLastHitBy = NothingSwapped;
            public string[] Carried;
            public string Flag;
        }

        private static bool DropPrefix(Character ___c, ref int lastHitBy, out DropState __state)
        {
            __state = null;
            if (IsMirror(___c)) return MirrorLoot.Giving;
            // Only monsters are settled per player; a player's own death stays the game's.
            if (___c.playerIdx > -1) return true;
            var near = HostNear(___c, out var main);
            var guests = GuestsOnline;
            // Alone, and near: exactly the game.
            if (!guests && near) return true;
            __state = new DropState();
            if (___c.flag != null && !___c.boss)
            {
                // Taken out for the game's own drop, which then only holds the host's roll, without a flag: a pickup with
                // a flag is a fixed item, shared with everyone when it is picked up.
                __state.Carried = ___c.drops;
                __state.Flag = ___c.flag;
                ___c.drops = null;
                ___c.flag = null;
            }
            CoopRuntime.Log.Event("loot_drops", new { side = "host", netId = NetIdOf(___c), monster = NameOf(___c), near });
            // Far away the host got its salt and gold when the monster died, and rolls no drops.
            if (!near) return false;
            if (!guests) return true;
            // A kill by anyone near the host: the host rolls with its own luck and bonuses, as each player does for themselves.
            // A death nobody caused (no killer) keeps rolling nothing, as in the game.
            if (lastHitBy > -1)
            {
                __state.KeptLastHitBy = ___c.lastHitBy;
                ___c.lastHitBy = main.ID;
                lastHitBy = main.ID;
            }
            return true;
        }

        private static void DropPostfix(Character ___c, DropState __state)
        {
            if (__state == null) return;
            if (__state.KeptLastHitBy != NothingSwapped) ___c.lastHitBy = __state.KeptLastHitBy;
            if (__state.Flag == null) return;
            ___c.drops = __state.Carried;
            ___c.flag = __state.Flag;
            if (__state.Carried == null) return;
            var at = ___c.loc + new Microsoft.Xna.Framework.Vector2(0f, -50f);
            MapMgr.pickupMgr.Drop(__state.Carried, at, __state.Flag);
            var items = __state.Carried.Take(ItemsTaken.MaxItems).ToArray();
            CoopRuntime.Broadcast(new FixedDrop(__state.Flag, items, at.X, at.Y));
            CoopRuntime.Log.Event("fixed_drop_sent", new { flag = __state.Flag, items });
        }

        private static bool BeastKillPrefix(MonsterDef monsterDef, Character c)
        {
            if (IsMirror(c)) return MirrorLoot.Giving;
            // The vanilla IsSaltCharacter gate only knows the host's local players.
            SharedBats.Killed(c);
            var near = HostNear(c, out _);
            var netId = NetIdOf(c);
            if (GuestsOnline)
            {
                // Every guest settles its own share: on its mirror if it has one, as a far share otherwise.
                if (netId >= 0) CoopRuntime.Broadcast(new KillShare((ushort)netId, (short)c.monsterIdx, c.boss));
                CoopRuntime.Log.Event("loot_salt", new { side = "host", netId, monster = monsterDef?.name, near });
            }
            if (near) return true;
            FarShare.Give("host", netId, c.monsterIdx, c.boss);
            return false;
        }

        private static bool RecoverSaltPrefix(Character c)
        {
            if (IsMirror(c)) return false;
            // Written down: who held the local player's salt and how it ended.
            SharedBats.Killed(c);
            var by = c.lastHitBy >= 0 && c.lastHitBy < CharMgr.character.Length ? CharMgr.character[c.lastHitBy] : null;
            CoopRuntime.Log.Event("salt_holder_died", new
            {
                name = NameOf(c), x = c.loc.X, y = c.loc.Y, c.hp, c.dyingFrame, c.lastHitBy, byName = by == null ? null : by.playerIdx > -1 ? "player" : NameOf(by),
                owed = GameStateManager.GetMainPlayer()?.saltTiedUp ?? 0,
            });
            return true;
        }

        private static bool RealSaltBombPrefix(Character ___c) => !IsMirror(___c);

        private static void GibPostfix(Character c, int type)
        {
            var capture = CoopRuntime.Capture;
            if (!CoopRuntime.IsHost || capture == null || !capture.TryGetNetId(c, out var netId)) return;
            CoopRuntime.Log.Event("monster_gibbed", new { netId, type });
        }
    }
}
