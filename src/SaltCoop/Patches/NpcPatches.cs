using HarmonyLib;
using ProjectTower.player.dialog;
using SaltCoop.Game;

namespace SaltCoop.Patches
{
    /// <summary>Story NPCs in a session: see NpcTalks.</summary>
    internal static class NpcPatches
    {
        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(NPCDialogCatalog), "Activate"),
                new HarmonyMethod(typeof(NpcTalks), nameof(NpcTalks.ActivatePrefix)));
            harmony.Patch(AccessTools.Method(typeof(NPCStore), "DoStore"),
                new HarmonyMethod(typeof(NpcTalks), nameof(NpcTalks.StorePrefix)));
            harmony.Patch(AccessTools.Method(typeof(NPCStore), "DoCaptainStabbing"),
                new HarmonyMethod(typeof(NpcTalks), nameof(NpcTalks.StabPrefix)),
                new HarmonyMethod(typeof(NpcTalks), nameof(NpcTalks.StabPostfix)));
        }
    }
}
