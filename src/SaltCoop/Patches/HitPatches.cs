using HarmonyLib;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.hit;
using ProjectTower.particles;
using SaltCoop.Core.World;
using SaltCoop.Game;

namespace SaltCoop.Patches
{
    /// <summary>
    /// Who may hit whom, and where a hit is applied.
    /// - A puppet stands for a player whose own machine judges every hit on them and every hit they make, so on any
    ///   machine a puppet is never a victim and never an attacker. No friendly fire either way.
    /// - On a guest, a mirrored monster can only be hit by the local player. That hit is reported to the host and the
    ///   mirror loses no health locally; the host's next snapshot carries the result.
    /// - On the host, a reported hit is replayed against the reported monster only (see HitBridge).
    /// </summary>
    internal static class HitPatches
    {
        // Never patch the game's float-returning hit helpers (GetAttackVal, GetAttackPoiseDamage, GetBladeFac): on this x86
        // runtime the patched method gets its arguments shifted and reads a garbage particle. The replay works without them.

        public static void Apply(Harmony harmony)
        {
            DuelPlay.Install(harmony);
            Prefix(harmony, AccessTools.Method(typeof(HitPoint), "CheckHitPoint"), nameof(CheckHitPointPrefix));
            Prefix(harmony, AccessTools.Method(typeof(HitDamage), "Damage"), nameof(DamagePrefix));
            harmony.Patch(AccessTools.Method(typeof(HitDamage), "Damage"), finalizer: new HarmonyMethod(typeof(HitPatches), nameof(DamageFinalizer)));
            Prefix(harmony, AccessTools.Method(typeof(HitSmash), "CheckSmashableHit"), nameof(SmashPrefix));
            harmony.Patch(AccessTools.Method(typeof(HitManager), "CheckHit"), transpiler: new HarmonyMethod(typeof(HitPatches), nameof(CheckHitTranspiler)));
            harmony.Patch(AccessTools.Method(typeof(HitParry), "CheckParrying"), postfix: new HarmonyMethod(typeof(HitPatches), nameof(ParryPostfix)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.character.trigs.activators.CharTrigGore), "TryTrigs"),
                new HarmonyMethod(typeof(HitPatches), nameof(StompKillPrefix)));
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.character.update.CharUpdate), "ReduceHealth"),
                new HarmonyMethod(typeof(HitPatches), nameof(ReduceHealthPrefix)),
                CoopRuntime.Options.SmokeSturdy ? new HarmonyMethod(typeof(HitPatches), nameof(SturdyPostfix)) : null);
            if (CoopRuntime.Options.BossBlows > 0)
            {
                harmony.Patch(AccessTools.Method(typeof(ProjectTower.character.update.CharUpdate), "ReduceHealth"),
                    new HarmonyMethod(typeof(HitPatches), nameof(BossBlowPrefix)));
            }
            if (CoopRuntime.Options.SmokeInput)
            {
                harmony.Patch(AccessTools.Method(typeof(ProjectTower.character.update.CharUpdate), "Update", new[] { typeof(float) }),
                    postfix: new HarmonyMethod(typeof(SaltCoop.Game.SmokeWorld), nameof(SaltCoop.Game.SmokeWorld.OverkillPostfix)));
                harmony.Patch(AccessTools.Method(typeof(ProjectTower.character.CharStats), "GetRingFlag", new[] { typeof(int) }),
                    postfix: new HarmonyMethod(typeof(SaltCoop.Game.SmokeWorld), nameof(SaltCoop.Game.SmokeWorld.RingFlagPostfix)));
            }
            harmony.Patch(AccessTools.Method(typeof(ProjectTower.character.update.CharUpdate), "Damage",
                    new[] { typeof(Microsoft.Xna.Framework.Vector2), typeof(float), typeof(int) }),
                new HarmonyMethod(typeof(HitPatches), nameof(DirectDamagePrefix)));
        }

        private static void Prefix(Harmony harmony, System.Reflection.MethodBase target, string name) =>
            harmony.Patch(target, new HarmonyMethod(typeof(HitPatches), name));

        /// <summary>
        /// Points CheckHit's three attack-value calls at HitBridge, which answers with the reported values during a replay
        /// and calls the game's own methods otherwise. CheckHit returns bool, so rewriting it is safe on this runtime,
        /// unlike patching the float-returning methods themselves.
        /// </summary>
        private static System.Collections.Generic.IEnumerable<CodeInstruction> CheckHitTranspiler(System.Collections.Generic.IEnumerable<CodeInstruction> instructions)
        {
            var swaps = new System.Collections.Generic.Dictionary<System.Reflection.MethodInfo, System.Reflection.MethodInfo>
            {
                [AccessTools.Method(typeof(CharStatsAttackVals), "GetAttackVal")] = AccessTools.Method(typeof(HitBridge), nameof(HitBridge.ReplayAttackVal)),
                [AccessTools.Method(typeof(CharStatsAttackVals), "GetAttackPoiseDamage")] = AccessTools.Method(typeof(HitBridge), nameof(HitBridge.ReplayPoise)),
                [AccessTools.Method(typeof(HitFunctions), "GetBladeFac")] = AccessTools.Method(typeof(HitBridge), nameof(HitBridge.ReplayBladeFac)),
            };
            var replaced = new System.Collections.Generic.Dictionary<string, int>();
            foreach (var instruction in instructions)
            {
                if ((instruction.opcode == System.Reflection.Emit.OpCodes.Call || instruction.opcode == System.Reflection.Emit.OpCodes.Callvirt)
                    && instruction.operand is System.Reflection.MethodInfo called && swaps.TryGetValue(called, out var replacement))
                {
                    instruction.opcode = System.Reflection.Emit.OpCodes.Call;
                    instruction.operand = replacement;
                    replaced.TryGetValue(called.Name, out var n);
                    replaced[called.Name] = n + 1;
                }
                yield return instruction;
            }
            CoopRuntime.Log.Event("checkhit_rewritten", new
            {
                attackVal = replaced.TryGetValue("GetAttackVal", out var a) ? a : 0,
                poise = replaced.TryGetValue("GetAttackPoiseDamage", out var b) ? b : 0,
                bladeFac = replaced.TryGetValue("GetBladeFac", out var c) ? c : 0,
            });
        }

        private static bool CheckHitPointPrefix(Particle p, Character c, ref bool __result)
        {
            if (DuelPlay.Checking) return true;
            if (HitBridge.Replaying != null)
            {
                __result = ReferenceEquals(c, HitBridge.ReplayTarget);
                return false;
            }
            var puppets = CoopRuntime.Puppets;
            if (puppets == null || !CoopRuntime.InSession) return true;
            if (puppets.IsPuppet(c) || IsPuppetOwner(p, puppets))
            {
                __result = false;
                return false;
            }
            var mirrors = CoopRuntime.Mirrors;
            if (mirrors != null && IsMirrorOwner(p, mirrors) && !IsLocalPlayer(c))
            {
                // A mirror's attack only matters to the local player; everyone else is judged on their own machine.
                __result = false;
                return false;
            }
            if (mirrors != null && mirrors.IsMirror(c) && !IsLocalPlayerOwner(p))
            {
                // A guest's own NPCs and traps must not fight the host's monsters; the host's copies do that.
                __result = false;
                return false;
            }
            return true;
        }

        // Test builds (--smoke-boss-blows): the boss or part a player's blow is being dealt to, until its first health loss.
        private static Character _blowTarget;

        /// <summary>
        /// Test builds (--smoke-boss-blows N), host: a player's blow (the host's own or a guest's replayed one) on a boss or
        /// one of its parts takes at least 1/N of its health. Once a blow, though the game takes it per damage kind; nothing
        /// else (its own helpers, poison, falls) is made stronger.
        /// </summary>
        private static void BossBlowPrefix(Character ___c, ref float p)
        {
            if (p <= 0f || ___c == null || !ReferenceEquals(___c, _blowTarget)) return;
            _blowTarget = null;
            p = System.Math.Max(p, ___c.stats.GetMaxHP() / CoopRuntime.Options.BossBlows);
        }

        private static void NoteBlow(Character c, Particle p)
        {
            _blowTarget = null;
            if (CoopRuntime.Options.BossBlows <= 0 || c == null || c.playerIdx > -1 || !(c.boss || c.bossParentIdx > -1)) return;
            if (p.owner < 0 || p.owner >= CharMgr.character.Length || CharMgr.character[p.owner].playerIdx < 0) return;
            if (CoopRuntime.Puppets != null && CoopRuntime.Puppets.IsPuppet(c)) return;
            _blowTarget = c;
        }

        private static bool DamagePrefix(Character c, Particle p, bool block)
        {
            NoteBlow(c, p);
            // Test builds: the host's own player taking a monster's blow, as the guest logs local_player_damaged.
            if (CoopRuntime.IsHost && CoopRuntime.Options.SmokeInput && IsLocalPlayer(c) && p.owner >= 0 && p.owner < CharMgr.character.Length
                && CharMgr.character[p.owner].playerIdx < 0 && !(CoopRuntime.Puppets != null && CoopRuntime.Puppets.IsPuppet(CharMgr.character[p.owner])))
            {
                var attacker = CharMgr.character[p.owner];
                CoopRuntime.Log.Event("host_player_damaged", new { name = MonsterEdit.monsters.MonsterCatalog.catalog[attacker.monsterIdx].name, anim = attacker.anim.animName, block, damage = Sum(HitManager.hVal) });
            }
            var puppets = CoopRuntime.Puppets;
            if (puppets != null && CoopRuntime.InSession && puppets.IsPuppet(c))
            {
                CoopRuntime.Log.Event("puppet_damaged", new { owner = p.owner, particleType = p.type });
                return false;
            }
            var mirrors = CoopRuntime.Mirrors;
            if (mirrors != null && IsMirrorOwner(p, mirrors))
            {
                var attacker = CharMgr.character[p.owner];
                mirrors.TryGetNetId(attacker, out var from);
                if (!IsLocalPlayer(c))
                {
                    CoopRuntime.Log.Event("mirror_damaged_other", new { netId = from, victim = c.ID });
                    return false;
                }
                _struckBy = attacker;
                CoopRuntime.Log.Event("local_player_damaged", new
                {
                    netId = from, anim = attacker.anim.animName, key = attacker.anim.key, swing = MirrorManager.SwingOf(attacker),
                    block, damage = Sum(HitManager.hVal),
                });
                return true;
            }
            if (mirrors == null || !mirrors.TryGetNetId(c, out var netId)) return true;
            if (IsLocalPlayerOwner(p))
            {
                var report = HitBridge.ToReport(CoopRuntime.LocalPlayerId, netId, p, block);
                CoopRuntime.SendHit(report);
                mirrors.NoteLocalHit(c);
                // Shown at once as the game would take it, after the monster's defense, unless the host's monster takes
                // it otherwise (warded, parrying, a softened body part); a blocked hit's damage is the host's to work out.
                var loss = block ? 0f : mirrors.PredictableLoss(c, HitHealthLoss.Immediate(report.Damage, (v, k) => c.stats.GetAdjustedDamage(v, k)));
                CoopRuntime.Log.Event("hit_sent", new { netId, damage = Sum(report.Damage), loss });
                if (!block) mirrors.PredictHit(c, loss, p.owner);
            }
            return false;
        }

        /// <summary>A replayed hit is about one monster; it must not also break barrels at the reported spot.</summary>
        private static bool SmashPrefix() => HitBridge.Replaying == null;

        /// <summary>
        /// Damage applied straight to a character, outside the hit pipeline (an execution's release blow, script damage).
        /// A mirror never loses health locally; the host applies the real thing.
        /// </summary>
        private static bool DirectDamagePrefix(Character ___c, Microsoft.Xna.Framework.Vector2 loc, float p, int attackType)
        {
            // A teammate's puppet loses no health here; its own machine decides (a monster holding it, for one, bites).
            if (CoopRuntime.InSession && CoopRuntime.Puppets != null && CoopRuntime.Puppets.IsPuppet(___c)) return false;
            var mirrors = CoopRuntime.Mirrors;
            if (mirrors == null || !mirrors.IsMirror(___c)) return true;
            // The local player's thorns, inside the game's handling of a mirror's blow on it (recon C2): the host takes
            // the health from its monster.
            if (___c == _struckBy && p > 0f && mirrors.TryGetNetId(___c, out var netId))
            {
                CoopRuntime.SendHit(SaltCoop.Core.Protocol.HitReport.Thorns(CoopRuntime.LocalPlayerId, netId, attackType, p, ___c.loc.X, loc.Y));
                CoopRuntime.Log.Event("thorns_sent", new { netId, amount = p, kind = attackType });
            }
            return false;
        }

        // The mirror whose blow on the local player the game is handling right now.
        private static Character _struckBy;

        private static void DamageFinalizer() => _struckBy = null;

        private static double _lastReduceLog = -100;

        /// <summary>
        /// The last stop for any health loss on a mirror (thorn rings, script damage, anything outside the hit pipeline).
        /// Refused, and the first caller in every few seconds is logged so new paths can be found and forwarded properly.
        /// </summary>
        /// <summary>Test builds (--smoke-sturdy): no single blow kills the local player, however hard; dying needs F10.</summary>
        private static void SturdyPostfix(Character ___c)
        {
            if (IsLocalPlayer(___c) && ___c.hp < 1f) ___c.hp = 1f;
        }

        private static bool ReduceHealthPrefix(Character ___c, float p)
        {
            var mirrors = CoopRuntime.Mirrors;
            if (mirrors == null || !mirrors.IsMirror(___c)) return true;
            var now = CoopRuntime.Now;
            if (now - _lastReduceLog > 5)
            {
                _lastReduceLog = now;
                string caller;
                try
                {
                    var frames = new System.Diagnostics.StackTrace(1, false).GetFrames() ?? new System.Diagnostics.StackFrame[0];
                    var names = new System.Collections.Generic.List<string>();
                    foreach (var f in frames)
                    {
                        var m = f.GetMethod();
                        if (m == null) continue;
                        names.Add((m.DeclaringType?.Name ?? "?") + "." + m.Name);
                        if (names.Count == 6) break;
                    }
                    caller = string.Join(" < ", names);
                }
                catch (System.Exception e) { caller = "(" + e.GetType().Name + ")"; }
                CoopRuntime.Log.Event("mirror_health_loss_blocked", new { charIdx = ___c.ID, amount = p, caller });
            }
            return false;
        }

        private const int StompKillTrigger = 161;

        /// <summary>
        /// A stomp kills in a key frame trigger of the stomping player's animation, which sets the victim's health to zero
        /// directly instead of hitting it. When the local player stomps a mirror, tell the host before it happens here.
        /// </summary>
        private static void StompKillPrefix(int trig, Character c)
        {
            if (trig != StompKillTrigger || !IsLocalPlayer(c) || c.grabbingExe < 0 || c.grabbingExe >= CharMgr.character.Length) return;
            var mirrors = CoopRuntime.Mirrors;
            if (mirrors == null || !mirrors.TryGetNetId(CharMgr.character[c.grabbingExe], out var netId)) return;
            CoopRuntime.SendExecution(new SaltCoop.Core.Protocol.ExecutionReport(CoopRuntime.LocalPlayerId, netId, false, true));
            CoopRuntime.Log.Event("execution_kill_sent", new { netId });
        }

        /// <summary>Guest: a successful parry of a mirror's swing staggers the host's monster too.</summary>
        private static void ParryPostfix(Character c, Particle p, bool __result)
        {
            if (!__result || p.type != 5 || !IsLocalPlayer(c)) return;
            var mirrors = CoopRuntime.Mirrors;
            if (mirrors == null || !IsMirrorOwner(p, mirrors) || !mirrors.TryGetNetId(CharMgr.character[p.owner], out var netId)) return;
            CoopRuntime.SendParry(new SaltCoop.Core.Protocol.ParryReport(CoopRuntime.LocalPlayerId, netId));
            CoopRuntime.Log.Event("parry_sent", new { netId });
        }

        private static bool IsLocalPlayer(Character c) => c != null && ReferenceEquals(c, GameStateManager.GetMainCharacter());

        private static bool IsMirrorOwner(Particle p, MirrorManager mirrors) =>
            p.owner >= 0 && p.owner < CharMgr.character.Length && mirrors.IsMirror(CharMgr.character[p.owner]);

        private static bool IsLocalPlayerOwner(Particle p)
        {
            var main = GameStateManager.GetMainCharacter();
            return main != null && p.owner == main.ID;
        }

        private static bool IsPuppetOwner(Particle p, PuppetManager puppets) =>
            p.owner >= 0 && p.owner < CharMgr.character.Length && puppets.IsPuppet(CharMgr.character[p.owner]);

        private static float Sum(float[] values)
        {
            var total = 0f;
            foreach (var v in values) total += v;
            return total;
        }
    }
}
