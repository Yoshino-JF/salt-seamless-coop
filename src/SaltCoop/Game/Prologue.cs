using Microsoft.Xna.Framework;
using ProjectTower.character;
using ProjectTower.gamestate;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// The opening's ship in a session (PrologueRules). When the ship's boss falls the host's game shows "washed ashore"
    /// and puts the host on the beach; the host says so, and a guest still on the ship goes the same way in its own
    /// game. A player who merely dies on the ship is washed ashore alone: nothing is said.
    /// </summary>
    internal static class Prologue
    {
        private const int WordsAshore = 1;

        private static bool OnShip(Character c) => c != null && PrologueRules.IsShipLayer(CharCols.GetLayer(c.loc + new Vector2(0f, -10f)));

        /// <summary>A boss of the ship is down: the words are for everyone, not for one player's death.</summary>
        private static bool ShipBossFell()
        {
            foreach (var c in CharMgr.character)
            {
                if (c != null && c.exists && c.boss && (c.hp <= 0f || c.dyingFrame > 0f) && PrologueRules.IsShipLayer(CharCols.GetLayer(c.loc))) return true;
            }
            return false;
        }

        /// <summary>GameStateManager.SetWordsMode postfix: the host's words "washed ashore" after the ship's boss.</summary>
        public static void WordsPostfix(int mode)
        {
            if (mode != WordsAshore || !CoopRuntime.IsHost || !WorldEntry.IsWorldReady) return;
            var boss = ShipBossFell();
            CoopRuntime.Log.Event(boss ? "ashore_told" : "ashore_alone");
            if (boss) CoopRuntime.SendSequence(PrologueRules.AshoreName);
        }

        /// <summary>Guest: the host's word. True when the sequence was that word (it is no map sequence).</summary>
        public static bool OnSequence(SequenceFired q)
        {
            if (!PrologueRules.IsAshore(q.Name, q.FromPlayer)) return false;
            if (!CoopRuntime.InHostWorld || !WorldEntry.IsWorldReady) return true;
            var me = GameStateManager.GetMainCharacter();
            if (!PrologueRules.GuestGoesAshore(OnShip(me), GameStateManager.wordsFrame > 0f))
            {
                CoopRuntime.Log.Event("ashore_ignored", new { onShip = OnShip(me), words = GameStateManager.wordsFrame > 0f });
                return true;
            }
            GameStateManager.SetWordsMode(WordsAshore);
            GameStateManager.vanquishedFrame = 0f;
            CoopRuntime.Log.Event("ashore_followed");
            return true;
        }
    }
}
