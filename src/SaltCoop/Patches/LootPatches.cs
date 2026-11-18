using System.Linq;
using HarmonyLib;
using ProjectTower.gamestate;
using ProjectTower.map.pickups;
using ProjectTower.player;
using SaltCoop.Game;

namespace SaltCoop.Patches
{
    /// <summary>
    /// Every fixed item a player takes goes through Pickup.AddToInv: a sack's at once, a chest's or a named enemy's once
    /// the pickup it drops is picked up. The local player's flagged takes are shared from here (design 5.6); items given by
    /// SharedPickups carry no flag and are never shared again.
    /// </summary>
    internal static class LootPatches
    {
        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Pickup), "AddToInv"),
                new HarmonyMethod(typeof(LootPatches), nameof(AddToInvPrefix)), new HarmonyMethod(typeof(LootPatches), nameof(AddToInvPostfix)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.player.dialog.NPCDialogCatalog), "GiveItem"),
                new HarmonyMethod(typeof(LootPatches), nameof(GiveItemPrefix)), new HarmonyMethod(typeof(LootPatches), nameof(GiveItemPostfix)));
        }

        private sealed class Take
        {
            public string Flag;
            public string[] Items;
            public bool AlreadyPickedUp;
            public int[] Before;
        }

        private static void AddToInvPrefix(Pickup __instance, Player p, out Take __state)
        {
            __state = null;
            if (!CoopRuntime.InSession || p == null || p.ID != GameStateManager.mainPlayerIdx || __instance.flag == null || __instance.loot == null) return;
            var items = __instance.loot.Select(SharedPickups.DropName).Where(n => n != null).ToArray();
            if (items.Length == 0) return;
            // Someone who picked it up before gets a salt pouch instead; that is not a take worth sharing.
            __state = new Take
            {
                Flag = __instance.flag,
                Items = items,
                AlreadyPickedUp = p.flags.Contains(__instance.flag + "_pkp"),
                Before = SharedPickups.Counts(p, items),
            };
        }

        /// <summary>
        /// An NPC hands the player an item in a dialog (straight into the inventory, not through a pickup). The dialog line
        /// is a world flag, so nobody else could ever get it from that NPC: it is shared as a fixed item (design 5.6).
        /// </summary>
        private static void GiveItemPrefix(Player p, string item, out Take __state)
        {
            __state = null;
            if (!CoopRuntime.InSession || p == null || p.ID != GameStateManager.mainPlayerIdx) return;
            var key = SaltCoop.Core.World.SharedLoot.NpcGiftKey(p.dialog?.dialogCatIdx ?? -1, p.dialog?.dialogCatNodeIdx ?? -1, item);
            if (key == null) return;
            var items = new[] { item };
            __state = new Take { Flag = key, Items = items, AlreadyPickedUp = false, Before = SharedPickups.Counts(p, items) };
        }

        private static void GiveItemPostfix(Player p, Take __state) => AddToInvPostfix(p, __state);

        private static void AddToInvPostfix(Player p, Take __state)
        {
            if (__state == null) return;
            SharedPickups.OnLocalTake(__state.Flag, __state.Items, __state.AlreadyPickedUp, __state.Before, SharedPickups.Counts(p, __state.Items));
        }
    }
}
