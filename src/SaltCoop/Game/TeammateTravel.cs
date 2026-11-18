using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using ProjectTower.character;
using ProjectTower.config;
using ProjectTower.gamestate;
using ProjectTower.player;
using ProjectTower.player.dialog;
using ProjectTower.player.dialog.levels;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// Going to a teammate (design 5.2, recon M2): a sanctuary's altar menu gets one item per teammate, before its last
    /// one. Taking it puts the player where that teammate stands, as joining puts a guest beside the host. It is not the
    /// game's own fast travel, which makes the destination the player's place to come back to after dying and refreshes
    /// the world.
    /// </summary>
    internal static class TeammateTravel
    {
        private const int SimplifiedChinese = 7, TraditionalChinese = 8;

        // The items put into the menu the last time it was built, and the teammates they stand for.
        private static readonly List<DialogMenuItem> Added = new List<DialogMenuItem>();
        private static readonly List<byte> Ids = new List<byte>();
        private static int _first;

        private static bool IsLocal(Player p) => p != null && p.ID == GameStateManager.mainPlayerIdx;

        private static bool Chinese => ConfigMgr.language == SimplifiedChinese || ConfigMgr.language == TraditionalChinese;

        /// <summary>IconMain.Init postfix: the menu was built; the teammates go in before its last item.</summary>
        public static void AltarMenuPostfix(IconMain __instance, Player p)
        {
            var items = (__instance.item ?? new DialogMenuItem[0]).Where(i => !Added.Contains(i)).ToList();
            Added.Clear();
            Ids.Clear();
            var puppets = CoopRuntime.Puppets;
            if (IsLocal(p) && puppets != null && items.Count > 0)
            {
                _first = items.Count - 1;
                foreach (var (id, name, _, _, _) in puppets.Teammates)
                {
                    Added.Add(new DialogMenuItem(0, (Chinese ? "\u4f20\u9001\u5230 " : "Travel to ") + name, null));
                    Ids.Add(id);
                }
                items.InsertRange(_first, Added);
            }
            __instance.item = items.ToArray();
            if (__instance.selected >= items.Count) __instance.selected = 0;
        }

        /// <summary>IconMain.Select prefix: a teammate's item is the mod's; the game's own are taken at their old places.</summary>
        public static bool AltarSelectPrefix(IconMain __instance, Player p)
        {
            if (Added.Count == 0 || !IsLocal(p)) return true;
            var (teammate, own) = TeammateTravelRules.Select(__instance.selected, _first, Added.Count);
            if (teammate < 0)
            {
                __instance.selected = own;
                return true;
            }
            Go(Ids[teammate]);
            p.dialog.menuMgr.DoSpecialTrans(0);
            return false;
        }

        /// <summary>Puts the local player where a teammate stands, or says why not.</summary>
        public static void Go(byte id)
        {
            var me = GameStateManager.GetMainCharacter();
            var puppets = CoopRuntime.Puppets;
            if (me == null || puppets == null) return;
            var found = puppets.Teammates.Where(t => t.id == id).ToList();
            var known = found.Count > 0;
            var mate = known ? found[0] : default;
            var down = known && mate.c != null && (mate.c.hp <= 0f || mate.c.dyingFrame > 0f);
            var refusal = TeammateTravelRules.Check(BossFights.InFight, known, down);
            if (refusal != TravelRefusal.None)
            {
                StatusOverlay.Notice(refusal == TravelRefusal.BossFight ? "Boss \u6218\u671f\u95f4\u4e0d\u80fd\u4f20\u9001\u5230\u961f\u53cb\u8eab\u8fb9"
                    : refusal == TravelRefusal.TeammateDown ? "\u961f\u53cb\u5012\u4e0b\u4e86\uff0c\u6682\u65f6\u4e0d\u80fd\u4f20\u9001\u8fc7\u53bb" : "\u627e\u4e0d\u5230\u8fd9\u4f4d\u961f\u53cb");
                CoopRuntime.Log.Event("teammate_travel", new { id, refused = refusal.ToString() });
                return;
            }
            var from = me.loc;
            me.loc = new Vector2(mate.x, mate.y);
            me.traj = Vector2.Zero;
            CoopRuntime.Log.Event("teammate_travel", new { id, refused = (string)null, fromX = from.X, fromY = from.Y, x = me.loc.X, y = me.loc.Y });
        }
    }
}
