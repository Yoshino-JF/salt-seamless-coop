using HarmonyLib;
using ProjectTower.menu;
using ProjectTower.menu.levels;
using SaltCoop.Game;

namespace SaltCoop.Patches
{
    /// <summary>The title menu's pages for the way to play (phase 7A, CoopMenu).</summary>
    internal static class MenuPatches
    {
        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(MenuMgr), "Init"),
                postfix: new HarmonyMethod(typeof(CoopMenu), nameof(CoopMenu.InitPostfix)));
            harmony.Patch(AccessTools.Method(typeof(PressStart), "Select"),
                postfix: new HarmonyMethod(typeof(CoopMenu), nameof(CoopMenu.PressStartPostfix)));
            harmony.Patch(AccessTools.Method(typeof(Main), "Cancel"),
                new HarmonyMethod(typeof(CoopMenu), nameof(CoopMenu.MainCancelPrefix)));
            harmony.Patch(AccessTools.Method(typeof(Main), "Select"),
                new HarmonyMethod(typeof(CoopMenu), nameof(CoopMenu.MainSelectPrefix)));
            // Names typed with an input method (every way of starting the mod, not only menu mode).
            harmony.Patch(AccessTools.Method(typeof(NameCharacter), "UpdateName"),
                new HarmonyMethod(typeof(NameTyping), nameof(NameTyping.UpdatePrefix)),
                new HarmonyMethod(typeof(NameTyping), nameof(NameTyping.UpdatePostfix)));
            // Going to a teammate from the system menu, anywhere: see TeammateTravel.
            harmony.Patch(AccessTools.Method(typeof(MenuLevel), "Update"),
                new HarmonyMethod(typeof(TeammateTravel), nameof(TeammateTravel.PauseUpdatePrefix)));
            harmony.Patch(AccessTools.Method(typeof(Pause), "Select"),
                new HarmonyMethod(typeof(TeammateTravel), nameof(TeammateTravel.PauseSelectPrefix)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.gamestate.LogoRender), "Update"),
                postfix: new HarmonyMethod(typeof(CoopMenu), nameof(CoopMenu.LogoPostfix)));
        }
    }
}
