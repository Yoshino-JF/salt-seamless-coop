using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using LootEdit;
using Microsoft.Xna.Framework;
using ProjectTower.character;
using ProjectTower.character.update;
using ProjectTower.gamestate;
using ProjectTower.hit;
using ProjectTower.particles;
using ProjectTower.player;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    internal static class DuelPlay
    {
        private static bool _active, _ending;
        private static Core.Sync.DuelHistory _history = new Core.Sync.DuelHistory();
        internal static bool Active => _active && !_ending;
        internal static bool Urgent { get; private set; }
        internal static void Record(PlayerState state, double now)
        {
            _history.Sent(state.Sequence, now, state.X, state.Y);
            Urgent = false;
        }
        private static HitValidator _validator;
        private static readonly Dictionary<byte, double> Last = new Dictionary<byte, double>();
        internal static bool Checking { get; private set; }

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(CharUpdateItems), "StartUseConsumableItem"),
                new HarmonyMethod(typeof(DuelPlay), nameof(Start)));
            harmony.Patch(AccessTools.Method(typeof(PlayerInv), "FireUseItem", new[] { typeof(Character), typeof(LootDef) }),
                new HarmonyMethod(typeof(DuelPlay), nameof(Consume)));
            harmony.Patch(AccessTools.Method(typeof(HitManager), "CheckHit"),
                new HarmonyMethod(typeof(DuelPlay), nameof(Check)));
        }

        private static bool Online => CoopRuntime.IsHost || CoopRuntime.GuestOnline;
        private static bool Alive(Character c) => c != null && c.exists && c.hp > 0 && c.dyingFrame <= 0f;
        private static Character PlayerFor(byte id)
        {
            if (id == CoopRuntime.LocalPlayerId) return GameStateManager.GetMainCharacter();
            return CoopRuntime.Puppets?.LiveCharactersById.FirstOrDefault(t => t.id == id).c;
        }

        internal static bool Eligible(byte id) => Online && WorldEntry.IsWorldReady && !_active &&
            Alive(GameStateManager.GetMainCharacter()) && Alive(PlayerFor(id)) &&
            CoopRuntime.Puppets.LiveCharactersById.Any(t => Alive(t.c));

        private static bool Start(Character ___c, LootDef lDef, bool air, Player p, int sanctIn)
        {
            if (lDef.flags != 87 || !Online || p != GameStateManager.GetMainPlayer()) return true;
            if (!air && sanctIn == -1 && Eligible(CoopRuntime.LocalPlayerId))
            {
                ___c.anim.SetAnimation("crystal");
                ___c.draw.consumableIdx = (int)lDef.values[0];
            }
            return false;
        }

        private static bool Consume(Character c, LootDef lDef, ref bool __result)
        {
            if (lDef.flags != 87 || !Online || c != GameStateManager.GetMainCharacter()) return true;
            __result = Eligible(CoopRuntime.LocalPlayerId);
            if (__result) CoopRuntime.SendDuel(new Duel(CoopRuntime.LocalPlayerId, true));
            return false;
        }

        internal static void Reset()
        {
            _history = new Core.Sync.DuelHistory();
            Urgent = false;
            Stop();
        }

        private static void Stop()
        {
            if (_active) GameStateManager.pvpMode = false;
            _active = _ending = false;
            Last.Clear();
            _validator = null;
        }

        internal static void Update()
        {
            if (!_active || _ending) return;
            if (WorldEntry.IsWorldReady && Alive(GameStateManager.GetMainCharacter()))
            {
                if (GameStateManager.GetMainCharacter().ethereal) _history.Invulnerable(CoopRuntime.Now);
                return;
            }
            _ending = true;
            CoopRuntime.SendDuel(new Duel(CoopRuntime.LocalPlayerId, false));
        }

        internal static void Receive(Duel duel)
        {
            if (duel.Strike == null)
            {
                Stop();
                if (duel.Active)
                {
                    _active = GameStateManager.pvpMode = true;
                    _validator = new HitValidator(3200, 20, ParticleCatalog.particle.Length);
                }
                CoopRuntime.Log.Event("duel_state", new { active = _active, duel.From });
                StatusOverlay.Notice(_active ? "\u6124\u6012\u4e4b\u5375  PvP \u5df2\u5f00\u542f" : "PvP \u5df2\u7ed3\u675f");
                return;
            }
            if (!_active || _ending || !WorldEntry.IsWorldReady || duel.Strike.NetId != CoopRuntime.LocalPlayerId) return;
            var me = GameStateManager.GetMainCharacter();
            var attacker = PlayerFor(duel.From);
            var hit = duel.Strike;
            if (me != null && (me.ethereal || me.etherealFrame > 0) && CoopRuntime.Options.SmokeInput)
                SmokeDuel.Mark("protected", duel.From);
            if (!Alive(me) || !Alive(attacker) || me.ethereal || me.etherealFrame > 0 || me.spawnin > 0 ||
                Vector2.DistanceSquared(me.loc, new Vector2(hit.X, hit.Y)) > 1300f * 1300f) return;
            if (!_history.Accept(duel.SeenSequence, duel.HeldMs, CoopRuntime.Now, me.loc.X, me.loc.Y, out var dodged))
            {
                if (CoopRuntime.Options.SmokeInput) SmokeDuel.Mark(dodged ? "dodge_grace" : "expired", duel.From);
                return;
            }
            if (_validator.Check(hit, true, true, (attacker.loc.X, attacker.loc.Y), (me.loc.X, me.loc.Y),
                CoopRuntime.Now) != HitVerdict.Accept) return;
            var before = me.hp;
            HitBridge.ReplayDuel(hit, me, attacker);
            if (me.hp < before)
            {
                Urgent = true;
                if (CoopRuntime.Options.SmokeInput) SmokeDuel.Mark("damage", duel.From);
            }
        }

        // Puppets remain ethereal. Test the local attack against their native hit boxes,
        // then let only the victim run HitManager with its own armour and block state.
        private static void Check(Particle p)
        {
            if (!_active || _ending || HitBridge.Replaying != null || !WorldEntry.IsWorldReady || p.owner < 0) return;
            var me = GameStateManager.GetMainCharacter();
            if (!Alive(me) || me.ID != p.owner) return;
            var now = CoopRuntime.Now;
            foreach (var (id, target) in CoopRuntime.Puppets.LiveCharactersById)
            {
                if (CoopRuntime.Options.SmokeInput && SmokeDuel.Target.HasValue && SmokeDuel.Target != id) continue;
                if (!Alive(target) || (Last.TryGetValue(id, out var at) && now - at < 0.12)) continue;
                if (!CoopRuntime.Puppets.TryDuelSample(id, now, out var seq, out var held)) continue;
                Checking = true;
                try
                {
                    if (!HitPoint.CheckHitPoint(p, target))
                    {
                        if (CoopRuntime.Options.SmokeInput) CoopRuntime.Log.Event("duel_miss", new { id, p.type, p.flags });
                        continue;
                    }
                }
                finally { Checking = false; }
                var vals = me.stats.attackVals;
                var damage = new float[HitReport.DamageCount];
                for (int k = 0; k < damage.Length && k < HitManager.hVal.Length; k++)
                    damage[k] = vals.GetAttackVal(p, k);
                var blade = HitFunctions.GetBladeFac(p);
                if (blade > 0) { damage[6] = damage[0] * blade; damage[0] *= 1 - blade; }
                var hit = new HitReport(CoopRuntime.LocalPlayerId, id, damage, vals.GetAttackPoiseDamage(p),
                    (sbyte)(p.traj.X > 0 ? 1 : -1), HitFunctions.GetBigHit(p), 0, (short)p.type, p.flags,
                    p.loc.X, p.loc.Y, (sbyte)Math.Sign(p.traj.Y));
                var duel = new Duel(CoopRuntime.LocalPlayerId, true, hit, seq, held);
                if (!duel.Valid)
                {
                    if (CoopRuntime.Options.SmokeInput) CoopRuntime.Log.Event("duel_invalid", new { id, damage, hit.Poise, hit.BigHit });
                    continue;
                }
                Last[id] = now;
                if (p.type == 5 && me.update.hitSwipeCount < me.update.hitSwipeIdx.Length)
                    me.update.hitSwipeIdx[me.update.hitSwipeCount++] = target.ID;
                CoopRuntime.SendDuel(duel);
                if (CoopRuntime.Options.SmokeInput) SmokeDuel.Contact(id);
                // A brief local glint marks contact only. Damage and stagger require the victim's reply.
                var point = target.loc + new Vector2(0, target.buffs.GetUpsideDown() ? 40 : -40);
                var dir = hit.Face;
                var spark = ParticleManager.AddAdditiveParticle(59, point, new Vector2(dir * 210, -170), 0.5f, 0, 0, -1);
                ParticleManager.AddAdditiveParticle(59, point, new Vector2(dir * 160, 90), 0.4f, 0, 0, -1);
                if (spark >= 0 && CoopRuntime.Options.SmokeInput) SmokeDuel.Cue(id, spark);
                if (CoopRuntime.Options.SmokeInput) CoopRuntime.Log.Event("duel_strike", new { id, p.type });
            }
        }
    }
}
