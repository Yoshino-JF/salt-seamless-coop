using HarmonyLib;
using Microsoft.Xna.Framework;
using LootEdit;
using ProjectTower.character;
using ProjectTower.character.update;
using ProjectTower.hit;
using ProjectTower.map;
using ProjectTower.player;
using ProjectTower.player.dialog;
using ProjectTower.player.dialog.levels;
using ProjectTower.sanctuary;
using SaltCoop.Game;

namespace SaltCoop.Patches
{
    /// <summary>Sanctuaries the team holds: see TeamSanctuaries.</summary>
    internal static class SanctuaryPatches
    {
        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(DialogMenuMgr), "DoLevelTrans"),
                new HarmonyMethod(typeof(TeamSanctuaries), nameof(TeamSanctuaries.LevelTransPrefix)));

            // Going to a teammate from the altar: see TeammateTravel. (A second postfix on Init, after TeamSanctuaries'.)
            harmony.Patch(AccessTools.Method(typeof(IconMain), "Init", new[] { typeof(Player) }),
                postfix: new HarmonyMethod(typeof(TeammateTravel), nameof(TeammateTravel.AltarMenuPostfix)));
            harmony.Patch(AccessTools.Method(typeof(IconMain), "Select", new[] { typeof(Player) }),
                new HarmonyMethod(typeof(TeammateTravel), nameof(TeammateTravel.AltarSelectPrefix)));

            harmony.Patch(AccessTools.Method(typeof(CharUpdate), "UpdatePlayerChar", new[] { typeof(Player), typeof(Vector2) }),
                new HarmonyMethod(typeof(TeamSanctuaries), nameof(TeamSanctuaries.PlayerCharPrefix)),
                new HarmonyMethod(typeof(TeamSanctuaries), nameof(TeamSanctuaries.PlayerCharPostfix)));
            var forgive = new HarmonyMethod(typeof(TeamSanctuaries), nameof(TeamSanctuaries.ForgivePrefix));
            var restore = new HarmonyMethod(typeof(TeamSanctuaries), nameof(TeamSanctuaries.ForgivePostfix));
            harmony.Patch(AccessTools.Method(typeof(SanctuaryMgr), "GetSanctuaryBuy"), forgive, restore);
            harmony.Patch(AccessTools.Method(typeof(FastTravel), "Init", new[] { typeof(Player), typeof(bool) }), forgive, restore);
            harmony.Patch(AccessTools.Method(typeof(MapMgr), "CheckSafeSanctuary"), forgive, restore);

            harmony.Patch(AccessTools.Method(typeof(Sanctuary), "AddCreedItem"),
                new HarmonyMethod(typeof(TeamSanctuaries), nameof(TeamSanctuaries.CreedItemPrefix)),
                new HarmonyMethod(typeof(TeamSanctuaries), nameof(TeamSanctuaries.CreedItemPostfix)));
            harmony.Patch(AccessTools.Method(typeof(IconMain), "Init", new[] { typeof(Player) }),
                new HarmonyMethod(typeof(TeamSanctuaries), nameof(TeamSanctuaries.AltarMenuPrefix)),
                new HarmonyMethod(typeof(TeamSanctuaries), nameof(TeamSanctuaries.AltarMenuPostfix)));

            harmony.Patch(AccessTools.Method(typeof(SanctuaryMgr), "GetSanctuaryClaim"),
                postfix: new HarmonyMethod(typeof(TeamSanctuaries), nameof(TeamSanctuaries.ClaimPostfix)));
            harmony.Patch(AccessTools.Method(typeof(PlayerInv), "FireUseItem", new[] { typeof(Character), typeof(LootDef) }),
                new HarmonyMethod(typeof(TeamSanctuaries), nameof(TeamSanctuaries.UseItemPrefix)));
            harmony.Patch(AccessTools.Method(typeof(HitTeam), "GetSameTeam", new[] { typeof(Character), typeof(Character), typeof(bool) }),
                postfix: new HarmonyMethod(typeof(TeamSanctuaries), nameof(TeamSanctuaries.SameTeamPostfix)));
        }
    }
}
