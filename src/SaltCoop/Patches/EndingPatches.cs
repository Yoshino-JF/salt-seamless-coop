using HarmonyLib;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.player;
using SaltCoop.Game;

namespace SaltCoop.Patches
{
    /// <summary>The ending in a session: see Endings.</summary>
    internal static class EndingPatches
    {
        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Player), "InitEndGame", new[] { typeof(bool) }),
                new HarmonyMethod(typeof(Endings), nameof(Endings.InitPrefix)), new HarmonyMethod(typeof(Endings), nameof(Endings.InitPostfix)));
            harmony.Patch(AccessTools.Method(typeof(Player), "InitNamelessEndGame"),
                new HarmonyMethod(typeof(Endings), nameof(Endings.NamelessPrefix)));
            harmony.Patch(AccessTools.Method(typeof(Player), "IsEndGameCharacter", new[] { typeof(Character) }),
                new HarmonyMethod(typeof(Endings), nameof(Endings.EndCharacterPrefix)));
            harmony.Patch(AccessTools.Method(typeof(Credits), "Init"),
                new HarmonyMethod(typeof(Endings), nameof(Endings.CreditsPrefix)));
        }
    }
}
