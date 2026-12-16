using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using LootEdit.loot;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.particles;
using ProjectTower.player;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Game
{
    internal static class SharedPrayers
    {
        public static void Install(Harmony harmony)
        {
            var aura = AccessTools.TypeByName("ProjectTower.particles.particles.magic.HealAura");
            harmony.Patch(AccessTools.Method(aura, "CastPrayer"), postfix: new HarmonyMethod(typeof(SharedPrayers), nameof(AfterCast)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.character.update.CharUpdateItems), "StartUseItem"),
                transpiler: new HarmonyMethod(typeof(SharedPrayers), nameof(RescueCheck)));
        }

        // Alter only the flags == 42 test immediately before the local co-op slot check.
        // The equipped spell, proficiency gate, stamina cost and actual cast all stay with the game.
        private static IEnumerable<CodeInstruction> RescueCheck(IEnumerable<CodeInstruction> instructions)
        {
            var il = new List<CodeInstruction>(instructions);
            var flags = AccessTools.Field(typeof(LootEdit.LootDef), "flags");
            var coop = AccessTools.Field(typeof(GameStateManager), "coopPlayerIdx");
            for (int i = 1; i + 2 < il.Count; i++)
            {
                if (il[i - 1].opcode != OpCodes.Ldfld || !Equals(il[i - 1].operand, flags)
                    || il[i].opcode != OpCodes.Ldc_I4_S || Convert.ToInt32(il[i].operand) != 42
                    || il[i + 1].opcode != OpCodes.Bne_Un_S || !Equals(il[i + 2].operand, coop)) continue;
                il.Insert(i, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(SharedPrayers), nameof(EligibilityFlag))));
                return il;
            }
            throw new InvalidOperationException("CharUpdateItems.StartUseItem: missing revive check");
        }

        private static int EligibilityFlag(int flags) =>
            flags == 42 && Active && BossFights.CanRescue ? -1 : flags;

        private static bool Active => (CoopRuntime.IsHost || CoopRuntime.GuestOnline) && WorldEntry.IsWorldReady
            && !Disconnects.Leaving && !Disconnects.Frozen && !BossFights.LocalDead;

        // The game already checked stamina and applied the caster's own effect. Never relay a secondary aura.
        private static void AfterCast(Particle p, Player player)
        {
            if (p.aux != 0 || !(p.flags == 42 || PrayerCast.Shared(p.flags)) || !Active || player == null || player != GameStateManager.GetMainPlayer()) return;
            var me = GameStateManager.GetMainCharacter();
            if (me == null || me.ID != p.owner || me.hp <= 0f || me.dyingFrame > 0f) return;
            if (p.flags == 42)
            {
                BossFights.CastRescue();
                return;
            }
            CoopRuntime.SendPrayer(new PrayerCast(CoopRuntime.LocalPlayerId, (byte)p.flags, p.loc.X, p.loc.Y,
                Magic.GetScaledValue(1f, player, 0)));
        }

        public static void Receive(PrayerCast cast)
        {
            if (!Active || cast.FromPlayer == CoopRuntime.LocalPlayerId) return;
            var player = GameStateManager.GetMainPlayer();
            if (player != null && Apply(GameStateManager.GetMainCharacter(), player.isEnhanced, cast) && CoopRuntime.Options.SmokeInput)
                CoopRuntime.Log.Event("prayer_received", new { from = cast.FromPlayer, prayer = cast.Prayer });
        }

        internal static bool Apply(Character c, bool enhanced, PrayerCast cast)
        {
            if (c == null || c.hp <= 0f || c.dyingFrame > 0f || !cast.Valid || !cast.InRange(c.loc.X, c.loc.Y)) return false;
            switch (cast.Prayer)
            {
                case 4:
                case 5:
                case 6:
                case 33:
                    var amount = cast.Recovery(enhanced, enhanced && cast.Prayer != 33 ? c.stats.GetSanctuaryMaxHP() : 0f);
                    if (amount.heal > 0f) NativeBuffs.Set(c.buffs, CharBuffs.CHAR_BUFF_FAST_HEAL, amount.heal);
                    c.hpCapDmg = Math.Max(0f, c.hpCapDmg - amount.wound);
                    break;
                case 21:
                    NativeBuffs.Set(c.buffs, CharBuffs.CHAR_BUFF_LIGHT, 120f);
                    break;
                case 34:
                    var hadWill = c.buffs.GetWillBuff() > 0f;
                    NativeBuffs.Set(c.buffs, CharBuffs.CHAR_BUFF_WILL, 60f + cast.Scale);
                    if (enhanced && !hadWill) c.poise += c.stats.GetMaxPoise() / 3f;
                    break;
                case 35:
                    NativeBuffs.Set(c.buffs, CharBuffs.CHAR_BUFF_PHYS_DEF, 60f);
                    break;
                case 36:
                    NativeBuffs.Set(c.buffs, CharBuffs.CHAR_BUFF_MAG_DEF, 60f);
                    break;
                case 37:
                    NativeBuffs.Cleanse(c.buffs, false);
                    break;
                default: return false;
            }
            return true;
        }
    }
}
