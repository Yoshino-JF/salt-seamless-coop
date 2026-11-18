using System.Linq;
using System.Reflection;
using HarmonyLib;
using LootEdit;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.map;
using ProjectTower.player;
using ProjectTower.sanctuary;

namespace SaltCoop.Game
{
    /// <summary>
    /// The rules of a sanctuary the team holds (design 5.7), on each machine: open to everyone whatever their creed, and
    /// nobody can spoil it. A player's creed, standing and corruption stay their own (they go home with the character);
    /// they are only set aside while the game asks about a team sanctuary. Everything here only applies in a session.
    /// </summary>
    internal static class TeamSanctuaries
    {
        private const int HireMenuLevel = 19, ConvertSanctuaryItem = 93, Claimed = 1000, FullCorruption = 100;
        private static readonly MethodInfo SanctuaryIn = AccessTools.Method(typeof(SanctuaryMgr), "GetSanctuaryIn", new[] { typeof(Character) });

        /// <summary>With teammates: a guest in the host's world, or a host with a guest online. Alone the game is as it was.</summary>
        public static bool Active => CoopRuntime.InHostWorld
            || (CoopRuntime.IsHost && CoopRuntime.Puppets != null && CoopRuntime.Puppets.LiveCharactersById.Any());

        /// <summary>A sanctuary someone claimed, in the world the team shares.</summary>
        public static bool IsTeamSanctuary(int index)
        {
            var all = MapMgr.sanctuaryMgr?.sanctuaries;
            return Active && all != null && index >= 0 && index < all.Length && all[index] != null && all[index].creed > 0 && !all[index].shrine;
        }

        private static bool IsLocal(Player p) => p != null && p.ID == GameStateManager.mainPlayerIdx;

        private static int SanctuaryOf(Character c) => c == null || MapMgr.sanctuaryMgr == null ? -1 : (int)SanctuaryIn.Invoke(MapMgr.sanctuaryMgr, new object[] { c });

        /// <summary>
        /// DialogMenuMgr.DoLevelTrans prefix: no local second player (the game's couch co-op, hired from a sellsword) in a
        /// session. With one, the game's "co-op player" stops being this machine's own player, and every rule made for it
        /// (who may claim, who is spared a desecration, whose supplies a rest gives) would turn on the wrong one.
        /// </summary>
        public static bool LevelTransPrefix(int level)
        {
            if (level != HireMenuLevel || !CoopRuntime.InSession) return true;
            CoopRuntime.SetStatus("联机中不能加入本地第二名玩家");
            CoopRuntime.Log.Event("local_coop_refused");
            return false;
        }

        /// <summary>What the local player's standing and corruption were while they are set aside.</summary>
        public sealed class Forgiven
        {
            public int[] Standing;
            public int Corruption;
        }

        /// <summary>
        /// Prefix for the game's questions about a player at a sanctuary (may it rest and shop here, travel here, respawn
        /// here): with teammates, an old desecration of a creed is not held against the local player.
        /// </summary>
        public static void ForgivePrefix(Player p, out Forgiven __state)
        {
            __state = null;
            if (!Active || !IsLocal(p)) return;
            __state = SetAside(p, false);
        }

        public static void ForgivePostfix(Player p, Forgiven __state) => Restore(p, __state);

        /// <summary>
        /// CharUpdate.UpdatePlayerChar prefix: the game starts a desecration when a player who once desecrated this creed,
        /// or a fully corrupted one of another creed, stands in a sanctuary. In a team sanctuary it would run on this
        /// machine alone (locked in with local guards, the host's sanctuary untouched) and end by taking the sanctuary
        /// from the team, so there it never starts.
        /// </summary>
        public static void PlayerCharPrefix(Player p, Character ___c, out Forgiven __state)
        {
            __state = null;
            if (!Active || !IsLocal(p) || !IsTeamSanctuary(SanctuaryOf(___c))) return;
            __state = SetAside(p, true);
        }

        public static void PlayerCharPostfix(Player p, Forgiven __state) => Restore(p, __state);

        private static Forgiven SetAside(Player p, bool corruption)
        {
            var hostile = false;
            foreach (var s in p.creedStanding) hostile |= s < 0;
            if (!hostile && !(corruption && p.corruption >= FullCorruption)) return null;
            var state = new Forgiven { Standing = (int[])p.creedStanding.Clone(), Corruption = p.corruption };
            for (var i = 0; i < p.creedStanding.Length; i++)
            {
                if (p.creedStanding[i] < 0) p.creedStanding[i] = 0;
            }
            if (corruption && p.corruption >= FullCorruption) p.corruption = FullCorruption - 1;
            return state;
        }

        private static void Restore(Player p, Forgiven state)
        {
            if (state == null) return;
            // Only what was set aside goes back: a standing the game changed meanwhile (forgiven for salt) is kept.
            for (var i = 0; i < state.Standing.Length; i++)
            {
                if (state.Standing[i] < 0 && p.creedStanding[i] == 0) p.creedStanding[i] = state.Standing[i];
            }
            if (state.Corruption >= FullCorruption && p.corruption == FullCorruption - 1) p.corruption = state.Corruption;
        }

        private static int OwnCreed(Player p)
        {
            for (var i = 1; i < p.creedLevel.Length; i++)
            {
                if (p.creedLevel[i] > 0) return i;
            }
            return 0;
        }

        /// <summary>
        /// Sanctuary.AddCreedItem prefix: a rest in a team sanctuary gives each player the supplies of their own creed,
        /// with their own creed's upgrades, as the game's couch co-op does for its second player. The game gives the
        /// sanctuary's creed's supplies and takes the player's own away. A player with no creed gets the sanctuary's.
        /// </summary>
        public static void CreedItemPrefix(Sanctuary __instance, Player p, out int __state)
        {
            __state = -1;
            if (!IsLocal(p) || !IsTeamSanctuary(__instance.ID)) return;
            var own = OwnCreed(p);
            if (own <= 0 || own == __instance.creed) return;
            __state = __instance.creed;
            __instance.creed = own;
        }

        public static void CreedItemPostfix(Sanctuary __instance, int __state)
        {
            if (__state >= 0) __instance.creed = __state;
        }

        /// <summary>
        /// IconMain.Init prefix: the altar of a team sanctuary of another creed does not offer "join this creed" to a
        /// player who already follows one. It is the menu's first item there, and taking it makes the player an apostate
        /// of their own creed, which goes home with the character. The game's menu for an apostate of the sanctuary's
        /// creed has exactly the other items (level up, skills, leave), so the player is shown that one. A player with
        /// no creed keeps the offer: it is how a new character gets one.
        /// </summary>
        public static void AltarMenuPrefix(Player p, out int __state)
        {
            __state = -1;
            if (!IsLocal(p)) return;
            var index = SanctuaryOf(GameStateManager.GetMainCharacter());
            if (!IsTeamSanctuary(index)) return;
            var creed = MapMgr.sanctuaryMgr.sanctuaries[index].creed;
            if (p.creedLevel[creed] != 0 || OwnCreed(p) <= 0) return;
            __state = creed;
            p.creedLevel[creed] = -1;
        }

        public static void AltarMenuPostfix(Player p, int __state)
        {
            if (__state >= 0) p.creedLevel[__state] = 0;
        }

        /// <summary>
        /// SanctuaryMgr.GetSanctuaryClaim postfix: a team sanctuary is not there to be desecrated. The game reads 1000 and
        /// up as "claimed, may be desecrated with the right item" (its prompt and both item paths ask here).
        /// </summary>
        public static void ClaimPostfix(int sanctIn, ref int __result)
        {
            if (__result >= Claimed && IsTeamSanctuary(sanctIn)) __result = -1;
        }

        /// <summary>PlayerInv.FireUseItem prefix: the item that turns a sanctuary to its user's creed does nothing in a team sanctuary.</summary>
        public static bool UseItemPrefix(Character c, LootDef lDef, ref bool __result)
        {
            if (lDef == null || lDef.flags != ConvertSanctuaryItem || !IsTeamSanctuary(SanctuaryOf(c))) return true;
            CoopRuntime.SetStatus("队伍的避难所不能被改写");
            CoopRuntime.Log.Event("sanctuary_convert_refused", new { sanctuary = SanctuaryOf(c) });
            __result = false;
            return false;
        }

        /// <summary>
        /// HitTeam.GetSameTeam postfix: a team sanctuary's keepers and a player are on one side unless it is being
        /// desecrated (the game sets them against a player who once desecrated their creed).
        /// </summary>
        public static void SameTeamPostfix(Character c, Character owner, ref bool __result)
        {
            if (__result || c == null || owner == null) return;
            var keeper = c.sanctuaryIdx > -1 ? c : owner.sanctuaryIdx > -1 ? owner : null;
            var other = ReferenceEquals(keeper, c) ? owner : c;
            if (keeper == null || other.playerIdx < 0 || other.sanctuaryIdx > -1 || !IsTeamSanctuary(keeper.sanctuaryIdx)) return;
            if (MapMgr.sanctuaryMgr.sanctuaries[keeper.sanctuaryIdx].desecrationFrame > 0f) return;
            __result = true;
        }
    }
}
