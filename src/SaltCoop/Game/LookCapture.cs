using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.player;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Game
{
    /// <summary>Reads how the local player looks: the appearance from the Player and the equipped catalog indices.</summary>
    internal static class LookCapture
    {
        /// <summary>Returns null while there is no local character, for example during loading.</summary>
        public static PlayerLook Capture(byte playerId, uint version)
        {
            var c = GameStateManager.GetMainCharacter();
            if (c == null || c.playerIdx < 0) return null;
            var p = PlayerMgr.player[c.playerIdx];
            var e = c.equipment;

            var appearance = new[] { p.skinIdx, p.skinClass, p.hair, p.hairColor, p.beard, p.beardColor, p.eyeColor };
            var armor = new[] { e.helm, e.armor, e.gloves, e.boots };
            var loadoutIdx = new short[PlayerLook.LoadoutCount];
            var loadoutCategory = new sbyte[PlayerLook.LoadoutCount];
            for (var l = 0; l < 2; l++)
            {
                for (var s = 0; s < 3; s++)
                {
                    loadoutIdx[l * 3 + s] = (short)e.loadout[l, s].catalogIdx;
                    loadoutCategory[l * 3 + s] = (sbyte)e.loadout[l, s].category;
                }
            }

            var held = e.selectedUseRow == 0 && e.selConsumable >= 0 && e.selConsumable < e.consumable.Length
                ? (short)e.consumable[e.selConsumable].catalogIdx
                : (short)-1;

            return new PlayerLook(playerId, version,
                ToShorts(appearance),
                new[] { (short)armor[0].catalogIdx, (short)armor[1].catalogIdx, (short)armor[2].catalogIdx, (short)armor[3].catalogIdx },
                loadoutIdx, loadoutCategory,
                (byte)e.loadoutIdx,
                new[] { e.twoHanded[0], e.twoHanded[1] },
                (byte)e.selectedUseRow,
                held);
        }

        private static short[] ToShorts(int[] values)
        {
            var result = new short[values.Length];
            for (var i = 0; i < values.Length; i++) result[i] = (short)values[i];
            return result;
        }
    }
}
