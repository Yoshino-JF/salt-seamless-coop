using System.Linq;
using HarmonyLib;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.map;
using ProjectTower.player;
using SaltCoop.Game;

namespace SaltCoop.Patches
{
    internal static class PuppetPatches
    {
        private const double SmokePatrolSeconds = 2;

        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Character), "Update", new[] { typeof(float) }),
                new HarmonyMethod(typeof(PuppetPatches), nameof(CharacterUpdatePrefix)));
            harmony.Patch(AccessTools.Method(typeof(Character), "Draw", new[] { typeof(bool) }),
                new HarmonyMethod(typeof(PuppetPatches), nameof(DrawPrefix)),
                finalizer: new HarmonyMethod(typeof(PuppetPatches), nameof(DrawFinalizer)));
            harmony.Patch(AccessTools.Method(typeof(PlayerMgr), "MoveCoopCharToMainChar"),
                new HarmonyMethod(typeof(PuppetPatches), nameof(TetherPrefix)));

            if (CoopRuntime.Options.SmokeInput)
            {
                harmony.Patch(AccessTools.Method(typeof(CharKeys), "Update"),
                    postfix: new HarmonyMethod(typeof(PuppetPatches), nameof(SmokeInputPostfix)));
                harmony.Patch(AccessTools.Method(typeof(Loader), "Update"), new HarmonyMethod(typeof(PuppetPatches), nameof(SkipLogosPrefix)));
                if (CoopRuntime.Options.SmokeGuard)
                    harmony.Patch(AccessTools.Method(typeof(CharAI), "Update"), postfix: new HarmonyMethod(typeof(SmokeDriver), nameof(SmokeDriver.GuardPostfix)));
            }
        }

        // GameStateManager scans every character's gravity to decide whether local obelisks
        // are active. Give an inverted puppet its owner's gravity only while it is drawn.
        private static void DrawPrefix(Character __instance, out bool __state)
        {
            __state = __instance.playerIdx >= 0 && CoopRuntime.Puppets?.DrawUpsideDown(__instance) == true
                && !__instance.buffs.GetUpsideDown();
            if (__state) TeammateTravel.SetGravity(__instance, true);
        }

        private static void DrawFinalizer(Character __instance, bool __state)
        {
            if (__state) TeammateTravel.SetGravity(__instance, false);
        }

        private static bool CharacterUpdatePrefix(Character __instance, float frameTime)
        {
            var puppets = CoopRuntime.Puppets;
            if (puppets == null || !puppets.IsPuppet(__instance)) return true;
            PuppetManager.UpdateVisuals(__instance, frameTime);
            return false;
        }

        /// <summary>The local player is never in a coop slot, so this should not fire. It guards the "no tether" rule.</summary>
        private static bool TetherPrefix()
        {
            if (!CoopRuntime.InSession) return true;
            CoopRuntime.Log.Event("tether_blocked");
            return false;
        }

        /// <summary>
        /// --smoke-input only: the three studio logo screens take about 15 seconds per game start. Once content is loaded,
        /// go straight to the menu, which is what pressing a button through all three would do.
        /// </summary>
        private static bool SkipLogosPrefix()
        {
            if (!Loader.loaded) return true;
            Traverse.Create(typeof(Loader)).Field("loadScreen").SetValue(3);
            GameStateManager.gameState = 2;
            return false;
        }

        private static int _attackFrame;

        /// <summary>--smoke-attack: run to the nearest mirrored monster, then alternate turning to it and attacking.</summary>
        private static void AttackNearestMirror(CharKeys keys, Character c)
        {
            // The host goes for the nearest boss or boss part, its own; a guest for the nearest mirror, inside the boss's
            // arena while in a fight (not a monster beyond its wall).
            var candidates = CoopRuntime.IsHost
                ? CharMgr.character.Where(m => m.exists && m.playerIdx < 0 && (m.boss || m.bossParentIdx > -1)
                    && !(CoopRuntime.Puppets != null && CoopRuntime.Puppets.IsPuppet(m)))
                : CoopRuntime.Mirrors?.LiveCharacters.Where(m => BossFights.GuestArena < 0 || MapMgr.map.triggerMgr.arena[BossFights.GuestArena].GetIntersect(m.loc));
            if (candidates == null) return;
            Character target = null;
            var best = float.MaxValue;
            foreach (var m in candidates)
            {
                if (m.hp <= 0f) continue;
                var d = System.Math.Abs(m.loc.X - c.loc.X) + System.Math.Abs(m.loc.Y - c.loc.Y);
                if (d < best)
                {
                    best = d;
                    target = m;
                }
            }
            if (target == null) return;
            var dx = target.loc.X - c.loc.X;
            if (System.Math.Abs(dx) > 140f)
            {
                keys.keyRightRun = dx > 0;
                keys.keyLeftRun = dx < 0;
                return;
            }
            _attackFrame++;
            if (_attackFrame % 2 == 0)
            {
                keys.keyRightWalk = dx > 0;
                keys.keyLeftWalk = dx < 0;
            }
            else
            {
                keys.keyAttack = true;
            }
        }

        private static int _useFrame;

        /// <summary>--smoke-stagger on a guest: stand by the nearest mirror and press use while it is staggered.</summary>
        private static void ExecuteNearestMirror(CharKeys keys, Character c)
        {
            var target = NearestMirror(c);
            if (target == null || c.grabbingExe > -1) return;
            var dx = target.loc.X - c.loc.X;
            if (System.Math.Abs(dx) > 90f)
            {
                keys.keyRightRun = dx > 0;
                keys.keyLeftRun = dx < 0;
                return;
            }
            // A staggered target can be riposted; a downed one whose own key frames allow it can be stomped.
            if (target.anim.animName != "stagger" && !(target.anim.animName == "downed" && target.update.canStomp)) return;
            _useFrame++;
            if (_useFrame % 2 == 0)
            {
                keys.keyRightWalk = dx > 0;
                keys.keyLeftWalk = dx < 0;
            }
            else
            {
                keys.keyUse = true;
            }
        }

        private static Character NearestMirror(Character c)
        {
            var mirrors = CoopRuntime.Mirrors;
            if (mirrors == null) return null;
            Character target = null;
            var best = float.MaxValue;
            foreach (var m in mirrors.LiveCharacters)
            {
                if (m.hp <= 0f) continue;
                var d = System.Math.Abs(m.loc.X - c.loc.X) + System.Math.Abs(m.loc.Y - c.loc.Y);
                if (d >= best) continue;
                best = d;
                target = m;
            }
            return target;
        }

        internal static void ClearKeys(CharKeys k) => ClearRealInput(k);

        private static void ClearRealInput(CharKeys k)
        {
            k.keyLeftRun = k.keyRightRun = k.keyLeftWalk = k.keyRightWalk = k.keyUp = k.keyDown = false;
            k.keyHoldX = k.keyHoldY = k.keyHoldB = k.keyTapLeft = k.keyTapRight = k.keyTapUp = k.keyTapDown = false;
            k.keyUse = k.keyKick = k.keyAttack = k.keyStrong = k.keyJump = k.keyJumpHold = k.keyBlock = k.keyRoll = false;
            k.keyToggleWeapon = k.keySpecial = k.keyItem = k.keyHoldTorch = k.keyInv = k.keyStart = false;
            k.keyDpadUp = k.keyDpadDown = k.keyDpadLeft = k.keyDpadRight = false;
        }

        /// <summary>Scripted movement for unattended runs, enabled only by --smoke-input.</summary>
        private static void SmokeInputPostfix(CharKeys __instance, Character ___c)
        {
            if (!ReferenceEquals(___c, GameStateManager.GetMainCharacter())) return;
            // Only the script plays: the hidden test windows still read a real mouse or pad (a click while someone uses the
            // computer swung both test players' weapons at once).
            ClearRealInput(__instance);
            if (SmokeDuel.Input(__instance)) return;
            var o = CoopRuntime.Options;
            if (SmokeWorld.Walking(out var walkRight))
            {
                __instance.keyRightRun = walkRight;
                __instance.keyLeftRun = !walkRight;
                return;
            }
            if (SmokeWorld.Jumping)
            {
                __instance.keyJump = ___c.state == 0;
                __instance.keyJumpHold = true;
                return;
            }
            if (o.SmokeAttack || SmokeWorld.AttackOn)
            {
                AttackNearestMirror(__instance, ___c);
                return;
            }
            if (o.SmokeStagger && !CoopRuntime.IsHost)
            {
                ExecuteNearestMirror(__instance, ___c);
                return;
            }
            // Scenario switches stage their own situation; the patrol would only get in the way.
            if (o.SmokeSpawn != null || o.SmokeLethalReplay || o.SmokeDieAfter != null || o.SmokeDown || o.SmokeTeleportToHost || o.SmokeTeleport != null || o.SmokeAttack || o.SmokeStagger || SmokeWorld.Staged) return;
            var right = (int)(CoopRuntime.Now / SmokePatrolSeconds) % 2 == 0;
            __instance.keyRightRun = right;
            __instance.keyLeftRun = !right;
        }
    }
}
