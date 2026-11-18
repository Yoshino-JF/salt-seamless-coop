using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.gamestate;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Game
{
    /// <summary>
    /// Monsters hiding as chests (mimics, kind 8). Opening one wakes it: the game plays its "open" animation and the monster
    /// comes out. A guest's mimic is only a mirror of the host's, which a local "open" would not wake; the mirror was held
    /// open on the guest until the grab release let it go, and then it was a chest again. So a guest that opens a mimic's
    /// mirror tells the host, and the host wakes its own as opening it there does. What follows (the monster's attacks, any
    /// grab of the guest) reaches the guest the usual way.
    /// </summary>
    internal static class Mimics
    {
        private const int TypeMimic = 8, PromptOpenChest = 1;

        /// <summary>CharCols.CheckInteraction prefix: a guest opening a mimic's mirror asks the host instead.</summary>
        public static bool InteractionPrefix(Character c, ref bool __result)
        {
            if (CoopRuntime.IsHost || !CoopRuntime.InSession || CoopRuntime.Mirrors == null || !ReferenceEquals(c, GameStateManager.GetMainCharacter())) return true;
            var p = c.GetPlayer();
            if (p == null) return true;
            var at = p.prompts.GetCharacterInteraction();
            if (at.X != PromptOpenChest || at.Y < 0 || at.Y >= CharMgr.character.Length) return true;
            var target = CharMgr.character[at.Y];
            if (!IsSleepingMimic(target) || !CoopRuntime.Mirrors.TryGetNetId(target, out var netId)) return true;
            CoopRuntime.SendMimicOpened(netId);
            CoopRuntime.Log.Event("mimic_open_sent", new { netId });
            // Handled: the press is used up, as opening it is.
            __result = true;
            return false;
        }

        /// <summary>Host: a guest opened this mimic.</summary>
        public static void OnOpened(MimicOpened m)
        {
            var capture = CoopRuntime.Capture;
            if (capture == null || !capture.TryGetCharacter(m.NetId, out var mimic) || !IsSleepingMimic(mimic))
            {
                CoopRuntime.Log.Event("mimic_open_ignored", new { netId = m.NetId, player = m.PlayerId });
                return;
            }
            mimic.anim.SetAnimation("open");
            CoopRuntime.Log.Event("mimic_opened", new { netId = m.NetId, player = m.PlayerId });
        }

        private static bool IsSleepingMimic(Character c) =>
            c != null && c.exists && c.monsterIdx >= 0 && c.monsterIdx < MonsterCatalog.catalog.Length
            && MonsterCatalog.catalog[c.monsterIdx].type == TypeMimic && c.anim.animName == "chest";
    }
}
