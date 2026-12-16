using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using ProjectTower.character;
using ProjectTower.config;
using ProjectTower.gamestate;
using ProjectTower.player;
using ProjectTower.player.dialog;
using ProjectTower.player.dialog.levels;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// Going to a teammate (design 5.2, recon M2): a sanctuary's altar menu gets one item per teammate, before its last
    /// one, and so does the game's system menu (inventory, then the cog), after its own items: that one is at hand
    /// anywhere, for a player who is lost or stuck. Taking it puts the player where that teammate stands, as joining
    /// puts a guest beside the host. It is not the game's own fast travel, which makes the destination the player's
    /// place to come back to after dying and refreshes the world.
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

        // The same for the system menu: its own items come first and keep their places.
        private static readonly List<ProjectTower.menu.levels.MenuItem> PauseAdded = new List<ProjectTower.menu.levels.MenuItem>();
        private static readonly List<byte> PauseIds = new List<byte>();
        private static int _pauseOwn;

        /// <summary>MenuLevel.Update prefix: the system menu shows one item per teammate now in the session.</summary>
        public static void PauseUpdatePrefix(ProjectTower.menu.levels.MenuLevel __instance, Player p)
        {
            if (!(__instance is ProjectTower.menu.levels.Pause) || !IsLocal(p) || __instance.item == null) return;
            var mates = CoopRuntime.Puppets == null ? new List<(byte id, string name)>()
                : CoopRuntime.Puppets.Teammates.Select(t => (t.id, t.name)).ToList();
            var shown = __instance.item.Count(PauseAdded.Contains);
            if (shown == PauseAdded.Count && mates.Select(m => m.id).SequenceEqual(PauseIds)) return;
            var items = __instance.item.Where(i => !PauseAdded.Contains(i)).ToList();
            _pauseOwn = items.Count;
            PauseAdded.Clear();
            PauseIds.Clear();
            foreach (var (id, name) in mates)
            {
                PauseAdded.Add(new ProjectTower.menu.levels.MenuItem(_pauseOwn + PauseIds.Count, (Chinese ? "\u4f20\u9001\u5230 " : "Travel to ") + name));
                PauseIds.Add(id);
            }
            items.AddRange(PauseAdded);
            __instance.item = items.ToArray();
            if (__instance.selected >= items.Count) __instance.selected = 0;
        }

        /// <summary>Pause.Select prefix: a teammate's item is the mod's; the menu closes and the player goes.</summary>
        public static bool PauseSelectPrefix(ProjectTower.menu.levels.Pause __instance, Player p)
        {
            var i = __instance.selected - _pauseOwn;
            if (!IsLocal(p) || i < 0 || i >= PauseIds.Count || !PauseAdded.Contains(__instance.item[__instance.selected])) return true;
            Go(PauseIds[i]);
            p.playerInv.selCategory = 0;
            p.playerInv.invPicker.active = false;
            p.playerInv.active = false;
            return false;
        }

        /// <summary>Puts the local player where a teammate stands, or says why not.</summary>
        public static void Go(byte id)
        {
            var me = GameStateManager.GetMainCharacter();
            var puppets = CoopRuntime.Puppets;
            if (me == null || puppets == null) return;
            var known = puppets.TryRealPlace(id, out var place);
            var refusal = TeammateTravelRules.Check(BossFights.InFight, known, known && place.state.Hp <= 0f, known && BossFights.FightingWith(place.loc));
            if (refusal != TravelRefusal.None)
            {
                StatusOverlay.Notice(refusal == TravelRefusal.BossFight ? "Boss \u6218\u671f\u95f4\u4e0d\u80fd\u4f20\u9001\u5230\u961f\u53cb\u8eab\u8fb9"
                    : refusal == TravelRefusal.TeammateDown ? "\u961f\u53cb\u5012\u4e0b\u4e86\uff0c\u6682\u65f6\u4e0d\u80fd\u4f20\u9001\u8fc7\u53bb" : "\u627e\u4e0d\u5230\u8fd9\u4f4d\u961f\u53cb");
                CoopRuntime.Log.Event("teammate_travel", new { id, refused = refusal.ToString() });
                return;
            }
            var from = me.loc;
            MoveToTeammate(me, place);
            CoopRuntime.Log.Event("teammate_travel", new { id, refused = (string)null, fromX = from.X, fromY = from.Y, x = me.loc.X, y = me.loc.Y });
        }

        public static void SetGravity(Character c, bool upsideDown) =>
            NativeBuffs.Set(c.buffs, CharBuffs.CHAR_BUFF_UPSIDE_DOWN, upsideDown ? 30f : 0f);

        private static bool OnLadder(string anim) => anim == "ladder" || anim == "ladderup" || anim == "ladderdown"
            || anim == "ladderslide" || anim == "slided" || anim == "slidedstart";

        public static void MoveToTeammate(Character me, (Vector2 loc, int platform, PlayerState state) place)
        {
            var s = place.state;
            MoveTo(me, place.loc, s.UpsideDown, s.State == 1, place.platform, OnLadder(s.AnimName) ? (int?)s.Face : null);
        }

        // Follow PlayerMgr.MoveCoopCharToMainChar for gravity and ladder stance. Never replay
        // the other player's attack or use the old platform (even Character.Draw writes its height).
        public static void MoveTo(Character me, Vector2 at, bool upsideDown, bool airborne, int platform = -1, int? ladderFace = null)
        {
            if (me.buffs.GetUpsideDown() != upsideDown) SetGravity(me, upsideDown);
            me.platform = platform;
            me.loc = at;
            me.traj = Vector2.Zero;
            me.update.lastGroundedLoc = me.loc;
            me.update.dropFrame = 0f;
            var state = ladderFace.HasValue || (airborne && platform < 0) ? 1 : 0;
            if (ladderFace.HasValue || OnLadder(me.anim.animName) || me.state != state)
            {
                me.state = state;
                if (ladderFace.HasValue) me.face = ladderFace.Value;
                me.anim.SetAnimation(ladderFace.HasValue ? "ladder" : state == 1 ? "fly" : "idle", true, false);
            }
        }
    }
}
