using Microsoft.Xna.Framework;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.hit;
using ProjectTower.particles;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// Player hits on monsters are judged on the attacker's machine. The guest reports the hit it saw; the host checks it
    /// and replays it through the game's own hit code, so stagger, death, drops and kill credit all happen as usual.
    /// </summary>
    internal static class HitBridge
    {
        private const double ExecutionTimeoutSeconds = 8;
        private const float ReleaseDamage = 5f;
        // The flags of the blow a riposte's stab (script 113) and crush (script 115) key frames strike with.
        private const int StabFlags = 127;
        private const int CrushFlags = 129;
        private const int MeleeParticle = 5;

        private static HitValidator _validator;

        // Built on first use, once the particle catalog is loaded; its size bounds the particle types a report may name.
        private static HitValidator Validator =>
            _validator ?? (ParticleCatalog.particle == null ? new HitValidator() : _validator = new HitValidator(particleTypes: ParticleCatalog.particle.Length));
        private static readonly System.Reflection.MethodInfo DamageAt = HarmonyLib.AccessTools.Method(
            typeof(ProjectTower.character.update.CharUpdate), "Damage", new[] { typeof(Vector2), typeof(float), typeof(int) });

        private sealed class Execution
        {
            public Character Target;
            public Character Attacker;
            public string HoldAnim;
            public bool Stabbed;
            public double Since;
        }

        private static readonly System.Collections.Generic.Dictionary<ushort, Execution> Executions =
            new System.Collections.Generic.Dictionary<ushort, Execution>();

        /// <summary>
        /// Host: a guest started or finished executing one of the host's monsters. The monster goes through what a local
        /// execution's scripts do to it: riposted at the start (script 65), impaled or crushed when the guest's stab lands
        /// (113/115, see OnExecutionBlow), thrown off by the release (114). A stomped monster is held down instead.
        /// </summary>
        public static void OnExecution(ExecutionReport report)
        {
            var capture = CoopRuntime.Capture;
            if (report.Start)
            {
                Character attacker = null;
                if (CoopRuntime.Puppets != null)
                {
                    foreach (var (id, c) in CoopRuntime.Puppets.LiveCharactersById)
                    {
                        if (id == report.PlayerId) attacker = c;
                    }
                }
                if (capture == null || attacker == null || !capture.TryGetCharacter(report.NetId, out var target) || target.hp <= 0f
                    || target.grabbedByExe > -1)
                {
                    CoopRuntime.Log.Event("execution_rejected", new { netId = report.NetId, player = report.PlayerId });
                    return;
                }
                target.grabbedByExe = attacker.ID;
                attacker.grabbingExe = target.ID;
                // A downed monster stays down while stomped, as the game holds it; a staggered one is riposted.
                var downed = target.anim.animName == "downed";
                Executions[report.NetId] = new Execution { Target = target, Attacker = attacker, HoldAnim = downed ? "downed" : null, Since = CoopRuntime.Now };
                if (!downed)
                {
                    target.anim.SetAnimation("riposted");
                    target.traj.X += (target.face - 0.5f) * -800f;
                }
                CoopRuntime.Log.Event("execution_started", new { netId = report.NetId, player = report.PlayerId, hp = target.hp });
                return;
            }
            End(report.NetId, report.Kill ? "killed" : "finished", report.Kill);
        }

        /// <summary>Host, every frame: keeps stomped monsters down and ends executions whose guest went quiet.</summary>
        public static void UpdateExecutions(double now)
        {
            foreach (var pair in new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<ushort, Execution>>(Executions))
            {
                var e = pair.Value;
                if (!e.Target.exists || now - e.Since > ExecutionTimeoutSeconds)
                {
                    End(pair.Key, e.Target.exists ? "timeout" : "gone");
                    continue;
                }
                if (e.HoldAnim != null && e.Target.anim.animName != e.HoldAnim) e.Target.anim.SetAnimation(e.HoldAnim);
            }
        }

        /// <summary>Ends every execution, for example when the session stops and nothing will report their end.</summary>
        public static void EndAll(string why)
        {
            foreach (var netId in new System.Collections.Generic.List<ushort>(Executions.Keys)) End(netId, why);
        }

        /// <summary>Ends the executions a departing guest's puppet was performing.</summary>
        public static void EndFor(Character attacker, string why)
        {
            foreach (var pair in new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<ushort, Execution>>(Executions))
            {
                if (ReferenceEquals(pair.Value.Attacker, attacker)) End(pair.Key, why);
            }
        }

        private static void End(ushort netId, string why) => End(netId, why, false);

        /// <summary>
        /// Ends an execution. A stomp ends by killing outright, the way the game's stomp key frame does: the monster is
        /// stomped and its health set to zero, with no separate release blow.
        /// </summary>
        private static void End(ushort netId, string why, bool kill)
        {
            if (!Executions.TryGetValue(netId, out var e)) return;
            Executions.Remove(netId);
            if (e.Target.grabbedByExe == e.Attacker.ID) e.Target.grabbedByExe = -1;
            if (e.Attacker.grabbingExe == e.Target.ID) e.Attacker.grabbingExe = -1;
            if (kill && e.Target.exists)
            {
                e.Target.anim.SetAnimation("stomped");
                e.Target.hp = 0f;
                e.Target.lastHitBy = e.Attacker.ID;
            }
            else if (e.Target.exists && e.Target.hp > 0f && e.Stabbed)
            {
                Release(e.Target, e.Attacker);
            }
            else if (e.Target.exists && e.Target.hp > 0f && e.HoldAnim != null)
            {
                DamageAt.Invoke(e.Target.update, new object[] { e.Target.loc, ReleaseDamage, 0 });
            }
            CoopRuntime.Log.Event("execution_ended", new { netId, why, hp = e.Target.hp });
        }

        /// <summary>
        /// The release key frame (script 114) of a local execution: the monster is thrown off, airborne if it has an
        /// animation for that, and takes the release blow.
        /// </summary>
        private static void Release(Character target, Character attacker)
        {
            var dir = attacker.face == 1 ? 1f : -1f;
            var airborne = true;
            target.anim.SetAnimation("bighit");
            if (target.anim.animName == "bighit") airborne = false;
            else
            {
                target.anim.SetAnimation("jspin");
                if (target.anim.animName != "jspin")
                {
                    target.anim.SetAnimation("jlift");
                    if (target.anim.animName != "jlift")
                    {
                        target.anim.SetAnimation("jmid");
                        if (target.anim.animName != "jmid")
                        {
                            airborne = false;
                            target.anim.SetAnimation("hit");
                        }
                    }
                }
            }
            if (airborne)
            {
                target.state = 1;
                target.traj = new Vector2(dir * 1000f, -100f);
            }
            else target.traj.X = dir * 1200f;
            DamageAt.Invoke(target.update, new object[] { target.loc + new Vector2(0f, -50f), ReleaseDamage, 0 });
        }

        /// <summary>
        /// Host, before replaying a guest's blow: the stab or crush of an execution in progress impales or crushes the
        /// monster first, as the guest's key frame does, so the game's own rule keeps it at 1 health or more.
        /// </summary>
        private static void OnExecutionBlow(HitReport hit, Character target)
        {
            if (hit.ParticleType != 5 || (hit.ParticleFlags != StabFlags && hit.ParticleFlags != CrushFlags)) return;
            if (!Executions.TryGetValue(hit.NetId, out var e) || !ReferenceEquals(e.Target, target) || e.HoldAnim != null) return;
            target.anim.SetAnimation(hit.ParticleFlags == StabFlags ? "impaled" : "crushedin");
            e.Stabbed = true;
        }

        /// <summary>The report being replayed on the host, or null.</summary>
        public static HitReport Replaying { get; private set; }

        /// <summary>The monster the replayed report is about.</summary>
        public static Character ReplayTarget { get; private set; }

        /// <summary>The particle built for the replay; the rewritten CheckHit calls only answer for this one.</summary>
        private static Particle ReplayParticle;

        /// <summary>CheckHit's attack value for damage type k: the reported value during a replay, the game's own otherwise.</summary>
        public static float ReplayAttackVal(CharStatsAttackVals vals, Particle p, int k)
        {
            var hit = Replaying;
            if (hit == null || !ReferenceEquals(p, ReplayParticle)) return vals.GetAttackVal(p, k);
            var value = k >= 0 && k < hit.Damage.Length ? hit.Damage[k] : 0f;
            // The guest's values already carry the execution multiplier; CheckHit applies it again during an execution.
            return value / ExecutionMultiplier(p);
        }

        /// <summary>CheckHit's poise damage: the reported value during a replay, the game's own otherwise.</summary>
        public static float ReplayPoise(CharStatsAttackVals vals, Particle p)
        {
            var hit = Replaying;
            return hit != null && ReferenceEquals(p, ReplayParticle) ? hit.Poise : vals.GetAttackPoiseDamage(p);
        }

        /// <summary>The guest's values come after the blade split, so the replay splits nothing.</summary>
        public static float ReplayBladeFac(Particle p) =>
            Replaying != null && ReferenceEquals(p, ReplayParticle) ? 0f : HitFunctions.GetBladeFac(p);

        /// <summary>Mirrors the multiplier CheckHit applies when the attacker is executing the monster.</summary>
        private static float ExecutionMultiplier(Particle p)
        {
            var target = ReplayTarget;
            if (target == null || p.type != 5 || target.grabbedByExe < 0 || target.grabbedByExe != p.owner) return 1f;
            var attacker = CharMgr.character[p.owner];
            var mainIdx = ProjectTower.gamestate.GameStateManager.mainPlayerIdx;
            var enhanced = mainIdx >= 0 && mainIdx < ProjectTower.player.PlayerMgr.player.Length && ProjectTower.player.PlayerMgr.player[mainIdx].isEnhanced;
            if (attacker.GetPlayer() != null && enhanced)
            {
                var weapon = attacker.equipment.loadout[attacker.equipment.loadoutIdx, 0];
                if (weapon.category > -1 && weapon.catalogIdx > -1 && weapon.category < LootEdit.loot.LootCatalog.category.Length
                    && weapon.catalogIdx < LootEdit.loot.LootCatalog.category[weapon.category].loot.Length
                    && LootEdit.loot.LootCatalog.category[weapon.category].loot[weapon.catalogIdx].type == 0) return 4f;
            }
            return 2f;
        }

        /// <summary>Guest: turns a local hit on a mirror into a report for the host.</summary>
        public static HitReport ToReport(byte attackerId, ushort netId, Particle p, bool block)
        {
            var owner = CharMgr.character[p.owner];
            var damage = new float[HitReport.DamageCount];
            for (var k = 0; k < damage.Length && k < HitManager.hVal.Length; k++) damage[k] = HitManager.hVal[k];
            return new HitReport(attackerId, netId, damage, owner.stats.attackVals.GetAttackPoiseDamage(p),
                (sbyte)(p.traj.X > 0f ? 1 : -1), HitFunctions.GetBigHit(p), (byte)(block ? 1 : 0), (short)p.type, p.flags, p.loc.X, p.loc.Y,
                (sbyte)(p.traj.Y > 0f ? 1 : p.traj.Y < 0f ? -1 : 0));
        }

        /// <summary>Host: a guest parried this monster's swing; stagger it the way a local parry does.</summary>
        public static void ApplyParryOnHost(ParryReport parry)
        {
            var capture = CoopRuntime.Capture;
            if (capture == null || !capture.TryGetCharacter(parry.NetId, out var target) || target.hp <= 0f)
            {
                CoopRuntime.Log.Event("parry_rejected", new { netId = parry.NetId, player = parry.PlayerId });
                return;
            }
            target.anim.SetAnimation("stagger");
            CoopRuntime.Log.Event("parry_applied", new { netId = parry.NetId, player = parry.PlayerId });
        }

        /// <summary>Host: validates a guest's report and applies it to the monster.</summary>
        public static void ApplyOnHost(HitReport hit)
        {
            var capture = CoopRuntime.Capture;
            Character target = null;
            var exists = capture != null && capture.TryGetCharacter(hit.NetId, out target);
            Character attacker = null;
            if (CoopRuntime.Puppets != null)
            {
                foreach (var (id, c) in CoopRuntime.Puppets.LiveCharactersById)
                {
                    if (id == hit.AttackerId) attacker = c;
                }
            }
            if (attacker == null)
            {
                CoopRuntime.Log.Event("hit_rejected", new { netId = hit.NetId, attacker = hit.AttackerId, reason = "NoAttacker" });
                return;
            }

            // A dying body can still take one more blow, as in the game (it bursts or goes still), so it counts as hittable.
            var verdict = Validator.Check(hit, exists, exists && (target.hp > 0f || !target.ethereal), (attacker.loc.X, attacker.loc.Y),
                exists ? (target.loc.X, target.loc.Y) : (0f, 0f), CoopRuntime.Now);
            if (verdict != HitVerdict.Accept)
            {
                CoopRuntime.Log.Event("hit_rejected", new { netId = hit.NetId, attacker = hit.AttackerId, reason = verdict.ToString() });
                return;
            }

            if (hit.IsThorns)
            {
                ApplyThorns(hit, target, attacker);
                return;
            }

            // A monster just hit by someone else is out of reach for a tenth of a second (the game's hit window); a swing
            // in the game tries again on its next hitting frame and lands once that is over. The guest's swing already
            // landed on its own screen and sends one report, so the host keeps it until the window is over.
            if (target.etherealFrame > 0f && target.etherealFrame <= HitWindowSeconds)
            {
                Deferred.Add((hit, _gameClock, CoopRuntime.Now));
                CoopRuntime.Log.Event("hit_deferred", new { netId = hit.NetId, attacker = hit.AttackerId, window = target.etherealFrame });
                return;
            }
            Replay(hit, target, attacker, false);
        }

        private static readonly System.Reflection.MethodInfo CheckSalt75 = HarmonyLib.AccessTools.Method(typeof(HitFunctions), "CheckSalt75");

        /// <summary>
        /// A guest's thorns (recon C2): the monster that struck the guest loses health as the game takes it from one that
        /// strikes a player wearing them (HitDamage.Damage: straight off its health, credited to the player, no blow).
        /// A boss's loss is softened with every other loss of its health while a fight is on.
        /// </summary>
        private static void ApplyThorns(HitReport hit, Character target, Character attacker)
        {
            var hpBefore = target.hp;
            for (var kind = 0; kind < hit.Damage.Length; kind++)
            {
                if (hit.Damage[kind] <= 0f) continue;
                DamageAt.Invoke(target.update, new object[] { new Vector2(target.loc.X, hit.Y), hit.Damage[kind], kind });
            }
            target.lastHitBy = attacker.ID;
            CheckSalt75.Invoke(null, new object[] { target, hpBefore });
            CoopRuntime.Log.Event("thorns_applied", new { netId = hit.NetId, attacker = hit.AttackerId, hpBefore, hpAfter = target.hp });
        }

        // The game's hit window (HitManager sets a hit monster's etherealFrame to 0.1 s; slowed by hit stop, it can last a
        // little longer in real time). A longer etherealFrame is a monster's own untouchable move, and is not waited out.
        private const float HitWindowSeconds = 0.1f;
        // Counted in the game's own time, as the window is: while the screen flashes after a boss falls the game runs at
        // a tenth of its speed, and a blow kept for 0.4 real seconds was dropped before the window was over.
        private const double DeferLimitSeconds = 0.4;
        private static double _gameClock;
        // The game's clock stands still while the host is out of its world; a blow left over from before is not for
        // whatever has that number afterwards.
        private const double DeferRealLimitSeconds = 6;
        private static readonly System.Collections.Generic.List<(HitReport hit, double since, double sinceReal)> Deferred = new System.Collections.Generic.List<(HitReport, double, double)>();

        /// <summary>Host, every frame: guests' blows kept through a monster's hit window land once it is over, one a frame per monster.</summary>
        public static void UpdateDeferred(double now)
        {
            _gameClock += ProjectTower.Game1.frameTime;
            if (Deferred.Count == 0) return;
            var done = new System.Collections.Generic.HashSet<ushort>();
            for (var i = 0; i < Deferred.Count; i++)
            {
                var (hit, since, sinceReal) = Deferred[i];
                var capture = CoopRuntime.Capture;
                Character target = null;
                var exists = capture != null && capture.TryGetCharacter(hit.NetId, out target) && (target.hp > 0f || !target.ethereal);
                var attacker = exists ? FindAttacker(hit.AttackerId) : null;
                if (!exists || attacker == null || _gameClock - since > DeferLimitSeconds || now - sinceReal > DeferRealLimitSeconds)
                {
                    CoopRuntime.Log.Event("hit_dropped", new { netId = hit.NetId, attacker = hit.AttackerId, reason = !exists ? "gone" : attacker == null ? "NoAttacker" : "window" });
                    Deferred.RemoveAt(i--);
                    continue;
                }
                if (target.etherealFrame > 0f || done.Contains(hit.NetId)) continue;
                done.Add(hit.NetId);
                Deferred.RemoveAt(i--);
                Replay(hit, target, attacker, true);
            }
        }

        private static Character FindAttacker(byte id)
        {
            if (CoopRuntime.Puppets == null) return null;
            foreach (var (pid, c) in CoopRuntime.Puppets.LiveCharactersById)
            {
                if (pid == id) return c;
            }
            return null;
        }

        internal static void ReplayDuel(HitReport hit, Character target, Character attacker) =>
            Replay(hit, target, attacker, false, true);

        private static void Replay(HitReport hit, Character target, Character attacker, bool deferred, bool duel = false)
        {
            // Replay as a hit by the guest's puppet, so every part of the game's hit code that looks at the attacker finds a
            // real character (a death check, for one, reads the attacker's rings). The attack values come from the report:
            // HitPatches rewrites CheckHit's calls for them to ReplayAttackVal / ReplayPoise / ReplayBladeFac below.
            var hpBefore = target.hp;
            var faceBefore = target.face;
            var p = new Particle(-1, 0)
            {
                type = hit.ParticleType,
                flags = hit.ParticleFlags,
                loc = new Vector2(hit.X, hit.Y),
                // A melee swing's facing, which decides whether a shield in front stops it, is in the vertical direction
                // (2026-11-13: without it a guest facing left hit blocking monsters through the shield, or was blocked from
                // behind). Elsewhere the direction pushes the monster, sideways as before.
                traj = new Vector2(hit.Face, hit.ParticleType == MeleeParticle ? hit.FaceY : 0f),
                owner = attacker.ID,
                exists = true,
            };

            if (!duel) OnExecutionBlow(hit, target);
            Replaying = hit;
            ReplayTarget = target;
            ReplayParticle = p;
            try
            {
                HitManager.CheckHit(p);
            }
            finally
            {
                Replaying = null;
                ReplayTarget = null;
                ReplayParticle = null;
            }

            var total = 0f;
            foreach (var d in hit.Damage) total += d;
            if ((target.boss || target.bossParentIdx >= 0) && target.hp < hpBefore) target.lastHitBy = attacker.ID;
            CoopRuntime.Log.Event(duel ? "duel_hit" : "hit_applied", new { netId = hit.NetId, attacker = hit.AttackerId, damage = total, hpBefore, hpAfter = target.hp, landed = target.hp < hpBefore, deferred, anim = target.anim.animName, face = faceBefore, fromRight = attacker.loc.X > target.loc.X });
        }
    }
}
