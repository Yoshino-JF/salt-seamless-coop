using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.map;

namespace SaltCoop.Game
{
    /// <summary>
    /// Stages test scenes for the smoke scripts, only under --smoke-input: the host spawns a monster beside itself, the
    /// guest moves next to the host. Nothing here runs in normal play.
    /// </summary>
    internal static class SmokeDriver
    {
        // Left of the host: the first test save stands next to a sanctuary whose guard kills anything spawned on its side.
        private const float SpawnOffset = -250f;
        private const double TraceSeconds = 1;
        private static double _lastTrace;
        private static ushort? _tracedNetId;

        private static readonly MethodInfo AddCharacter = AccessTools.Method(typeof(CharMgr), "AddCharacter",
            new[] { typeof(string), typeof(Vector2), typeof(int), typeof(int), typeof(int) });

        private static bool _spawnTried, _spawnLogged, _teleported;
        public static Character Spawned;

        /// <summary>Test builds, host (smoke request target-guest): the spawned monster goes for the first guest.</summary>
        public static bool TargetGuest;
        private static string _spawnedName;
        private static float _spawnUnderground;

        public static void Update(double now)
        {
            if (!WorldEntry.IsWorldReady) return;
            var o = CoopRuntime.Options;
            if (o.SmokeSpawn != null && CoopRuntime.IsHost) UpdateSpawn(o.SmokeSpawn);
            if ((o.SmokeStagger || o.SmokeDown) && CoopRuntime.IsHost) HoldStagger(now, o.SmokeDown ? "downed" : "stagger");
            if (o.SmokeLethalReplay && CoopRuntime.IsHost) LethalReplay(now);
            if (o.SmokeDieAfter != null) DieAfter(now, o.SmokeDieAfter.Value);
            if ((o.SmokeTeleportToHost || o.SmokeTeleport != null) && !_teleported) TryTeleport();
            if (o.SmokeSturdy) KeepHealthFull();
            if ((o.SmokeGuard || o.SmokeWard) && CoopRuntime.IsHost) HoldScene(now, o);
            if (TargetGuest && CoopRuntime.IsHost) AimAtGuest();
            TraceAnimations();
            if (now - _lastTrace >= TraceSeconds)
            {
                _lastTrace = now;
                Trace();
            }
        }

        private const double StaggerCycleSeconds = 10, StaggerHoldSeconds = 5;
        private static double _staggerFrom = -1;
        private static int _staggerWindow = -1;
        private static bool _executedOnce;

        /// <summary>Five seconds out of every ten the test monster stands staggered, which is when it can be executed.</summary>
        private static void HoldStagger(double now, string pose)
        {
            if (Spawned == null || !Spawned.exists || Spawned.hp <= 0f || !_spawnLogged || _executedOnce) return;
            if (Spawned.grabbedByExe > -1)
            {
                // One execution per test: re-staggering right after it ends would look like the execution played twice.
                _executedOnce = true;
                return;
            }
            if (_staggerFrom < 0) _staggerFrom = now;
            var phase = (now - _staggerFrom) % StaggerCycleSeconds;
            if (phase >= StaggerHoldSeconds) return;
            var window = (int)((now - _staggerFrom) / StaggerCycleSeconds);
            if (window != _staggerWindow)
            {
                _staggerWindow = window;
                CoopRuntime.Log.Event("smoke_stagger_window", new { window, pose, hasPose = Spawned.anim.CheckAnim(pose) >= 0 });
            }
            if (Spawned.anim.animName != pose) Spawned.anim.SetAnimation(pose);
        }

        private static void AimAtGuest()
        {
            var guest = GuestTarget();
            if (guest < 0) return;
            Spawned.charAI.targetIdx = guest;
            Spawned.aggrod = true;
        }

        /// <summary>
        /// The first guest's character while the test monster is to go for it, else -1. Setting the target once a frame is
        /// not enough: the monster's own target search runs after it and may pick the host (the cult threw its pots at
        /// the host and devoured it three times, 2026-11-14), so the search's result is replaced too (MirrorPatches).
        /// </summary>
        public static int GuestTarget()
        {
            if (!TargetGuest || !CoopRuntime.IsHost || Spawned == null || !Spawned.exists || Spawned.hp <= 0f || CoopRuntime.Puppets == null) return -1;
            var guest = CoopRuntime.Puppets.LiveCharactersById.OrderBy(t => t.id).Select(t => t.c).FirstOrDefault(c => c != null && c.hp > 0f);
            return guest == null ? -1 : guest.ID;
        }

        private const double GuardTurnSeconds = 6;
        private const float WardHeight = 220f;
        private static double _guardFrom = -1;
        private static int _guardFace = -1;
        private static bool _wardTried, _warded;

        /// <summary>
        /// --smoke-guard / --smoke-ward: the test monster is kept alive (back to full below 40%); under --smoke-guard it keeps
        /// its stamina and turns round every few seconds (its keys are held in GuardPostfix); under --smoke-ward an eyeball
        /// spawned above it wards it as the game's own AI does, and every change of its ward is logged.
        /// </summary>
        private static void HoldScene(double now, SaltCoop.Core.LaunchOptions o)
        {
            if (Spawned == null || !_spawnLogged || !Spawned.exists || Spawned.hp <= 0f) return;
            var max = Spawned.stats.GetMaxHP();
            if (Spawned.hp < max * 0.4f)
            {
                CoopRuntime.Log.Event("smoke_refilled", new { hp = Spawned.hp, max });
                Spawned.hp = max;
            }
            if (o.SmokeGuard)
            {
                Spawned.stamina = Spawned.stats.GetMaxSP();
                if (_guardFrom < 0) _guardFrom = now;
                var face = (int)((now - _guardFrom) / GuardTurnSeconds) % 2;
                if (face != _guardFace)
                {
                    _guardFace = face;
                    CoopRuntime.Log.Event("smoke_guard_turn", new { face, x = Spawned.loc.X, hasGuard = Spawned.anim.CheckAnim(MonsterCatalog.catalog[Spawned.monsterIdx].blockInAnim) >= 0 });
                }
            }
            if (o.SmokeWard)
            {
                if (!_wardTried)
                {
                    _wardTried = true;
                    var idx = (int)AddCharacter.Invoke(null, new object[] { "eyeball", Spawned.loc + new Vector2(0f, -WardHeight), -1, -1, 1 });
                    CoopRuntime.Log.Event("smoke_ward_spawned", new { charIdx = idx });
                }
                var warded = Spawned.buffs.GetInvincible() > 0.1f;
                if (warded != _warded)
                {
                    _warded = warded;
                    CoopRuntime.Log.Event("smoke_warded", new { on = warded });
                }
            }
        }

        /// <summary>CharAI.Update postfix under --smoke-guard: the test monster only holds its guard, facing the scheduled way.</summary>
        internal static void GuardPostfix(Character ___c)
        {
            if (!CoopRuntime.IsHost || !CoopRuntime.Options.SmokeGuard || _guardFace < 0 || !ReferenceEquals(___c, Spawned) || ___c.hp <= 0f) return;
            SaltCoop.Patches.PuppetPatches.ClearKeys(___c.keys);
            ___c.keys.keyBlock = true;
            ___c.face = _guardFace;
        }

        private static void KeepHealthFull()
        {
            var me = GameStateManager.GetMainCharacter();
            if (me != null && me.hp > 0f) me.hp = me.stats.GetMaxHP();
        }

        private static double _dieAt = -1;
        private static bool _died;

        /// <summary>Kill the local character once, some seconds after joining, through the game's normal death.</summary>
        private static void DieAfter(double now, double seconds)
        {
            if (_died || !CoopRuntime.InSession || CoopRuntime.LocalPlayerId == SaltCoop.Core.Protocol.MonsterState.NoPlayer) return;
            if (_dieAt < 0)
            {
                _dieAt = now + seconds;
                return;
            }
            if (now < _dieAt) return;
            var main = GameStateManager.GetMainCharacter();
            if (main == null) return;
            _died = true;
            main.hp = 0f;
            CoopRuntime.Log.Event("smoke_died", new { x = main.loc.X, y = main.loc.Y });
        }

        private static double _lethalAt = -1;
        private static bool _lethalDone;

        /// <summary>Three seconds after the test monster exists, replay one lethal sword hit from the first guest.</summary>
        private static void LethalReplay(double now)
        {
            if (_lethalDone || Spawned == null || !_spawnLogged || CoopRuntime.Puppets == null || CoopRuntime.Capture == null) return;
            if (_lethalAt < 0)
            {
                _lethalAt = now + 3;
                return;
            }
            if (now < _lethalAt || !CoopRuntime.Capture.TryGetNetId(Spawned, out var netId)) return;
            // The game never lands a hit on a monster that is grabbing someone, mid-hit or still rising; wait until it is free.
            if (Spawned.grabbing > -1 || Spawned.grabbedBy > -1 || Spawned.grabbedByExe > -1 || Spawned.etherealFrame > 0f || Spawned.spawnin > 0f) return;
            byte attacker = 0;
            foreach (var (id, c) in CoopRuntime.Puppets.LiveCharactersById)
            {
                attacker = id;
                break;
            }
            if (attacker == 0) return;
            _lethalDone = true;
            var damage = new float[SaltCoop.Core.Protocol.HitReport.DamageCount];
            // A blow that overkills by more than half the monster's health with a plain weapon: the game bursts the body
            // (HitDeath.CheckDeath), so the guest's burst of the host's kill can be checked too.
            damage[0] = Spawned.hp + 10f * Spawned.stats.GetMaxHP();
            var hit = new SaltCoop.Core.Protocol.HitReport(attacker, netId, damage, 0f, 1, 0f, 0, 5, 0, Spawned.loc.X, Spawned.loc.Y - 40f);
            CoopRuntime.Log.Event("smoke_lethal_replay", new { netId, attacker, hp = Spawned.hp });
            HitBridge.ApplyOnHost(hit);
        }

        private static string _traceMonster, _traceMe;
        private static int _traceKey;

        /// <summary>
        /// Every animation the test monster (on the host) or its mirror (on the guest) starts, including a restart of the
        /// same one, and every animation the local player starts: execution checks count these.
        /// </summary>
        private static void TraceAnimations()
        {
            Character mon = null;
            if (CoopRuntime.IsHost) mon = Spawned;
            else if (_tracedNetId != null && CoopRuntime.Mirrors != null && CoopRuntime.Mirrors.TryGetMirror(_tracedNetId.Value, out var mc)) mon = mc;
            if (mon != null)
            {
                var k = mon.anim.animName + "|" + mon.face + "|" + mon.grabbedByExe;
                if (k != _traceMonster || mon.anim.key < _traceKey)
                {
                    // restart: the same animation began again from an earlier key.
                    var restart = _traceMonster != null && _traceMonster.StartsWith(mon.anim.animName + "|") && mon.anim.key < _traceKey;
                    var started = _traceMonster == null || !_traceMonster.StartsWith(mon.anim.animName + "|") || restart;
                    CoopRuntime.Log.Event("smoke_anim", new { who = "monster", anim = mon.anim.animName, key = mon.anim.key, started, face = mon.face, exe = mon.grabbedByExe, hp = mon.hp });
                }
                _traceMonster = k;
                _traceKey = mon.anim.key;
            }
            var me = GameStateManager.GetMainCharacter();
            if (me != null && me.anim.animName != _traceMe)
            {
                _traceMe = me.anim.animName;
                CoopRuntime.Log.Event("smoke_anim", new { who = "me", anim = me.anim.animName, started = true, face = me.face, exe = me.grabbingExe });
            }
        }

        /// <summary>Once a second, where the test monster is on the host and where its mirror is on the guest.</summary>
        private static void Trace()
        {
            if (CoopRuntime.IsHost && Spawned != null && _spawnLogged)
            {
                CoopRuntime.Log.Event("smoke_monster", new { x = Spawned.loc.X, y = Spawned.loc.Y, anim = Spawned.anim.animName, key = Spawned.anim.key, hp = Spawned.hp, exists = Spawned.exists });
            }
            // The hit slow-down (update.slowTime) of every puppet: it must wear off as it does on any character.
            if (CoopRuntime.Puppets != null)
            {
                foreach (var (id, p) in CoopRuntime.Puppets.LiveCharactersById)
                {
                    // Where the puppet stands against this machine's copy of the platform its owner stands on.
                    var s = CoopRuntime.Puppets.LastApplied(id);
                    var plats = ProjectTower.map.MapMgr.entityMgr;
                    float? platY = s != null && s.Platform > -1 && plats != null && s.Platform < plats.platformCount ? plats.platform[s.Platform].segLoc.Y : (float?)null;
                    CoopRuntime.Log.Event("smoke_puppet", new { id, slow = p.update.slowTime, y = p.loc.Y, platform = s?.Platform ?? -1, worldY = s?.Y, velY = s?.VelY, state = s?.State, platY });
                }
            }
            var mirrors = CoopRuntime.Mirrors;
            if (CoopRuntime.IsHost || mirrors == null) return;
            if (_tracedNetId == null)
            {
                // The first mirror spawned with a spawned-monster id is the test monster.
                for (ushort id = SaltCoop.Core.World.NetIdTable.FirstSpawnedId; id < SaltCoop.Core.World.NetIdTable.FirstSpawnedId + 8; id++)
                {
                    if (mirrors.TryGetMirror(id, out _)) { _tracedNetId = id; break; }
                }
            }
            if (_tracedNetId != null && mirrors.TryGetMirror(_tracedNetId.Value, out var c))
            {
                CoopRuntime.Log.Event("smoke_mirror", new { netId = _tracedNetId.Value, x = c.loc.X, y = c.loc.Y, anim = c.anim.animName, key = c.anim.key, hp = c.hp, slow = c.update.slowTime });
            }
        }

        private static void UpdateSpawn(string requested)
        {
            if (!_spawnTried)
            {
                // Wait for a guest, so the monster is still alive when the guest arrives.
                if (CoopRuntime.Puppets == null || !CoopRuntime.Puppets.LiveCharacters.GetEnumerator().MoveNext()) return;
                _spawnTried = true;
                var main = GameStateManager.GetMainCharacter();
                if (main == null) return;
                var parts = requested.Split(':');
                _spawnedName = parts[0] == "auto" ? NearestRegularMonster(main.loc) : parts[0];
                float.TryParse(parts.Length > 1 ? parts[1] : "0", System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out _spawnUnderground);
                if (_spawnedName == null)
                {
                    CoopRuntime.Log.Event("smoke_spawn_failed", new { reason = "no regular monster on this map" });
                    return;
                }
                // name:underground:right puts it on the host's other side, so a guest standing at the host faces right.
                var side = parts.Length > 2 && parts[2] == "right" ? -1f : 1f;
                var loc = new Vector2(main.loc.X + side * SpawnOffset, main.loc.Y);
                // A monster hiding as a chest opens only from the side it faces: give it one (map monsters face 0 or 1).
                var kind = MonsterCatalog.GetIdxFromString(_spawnedName);
                var face = kind >= 0 && MonsterCatalog.catalog[kind].type == 8 ? 1 : -1;
                var idx = (int)AddCharacter.Invoke(null, new object[] { _spawnedName, loc, face, -1, 1 });
                if (idx < 0)
                {
                    CoopRuntime.Log.Event("smoke_spawn_failed", new { reason = "no character slot", name = _spawnedName });
                    return;
                }
                Spawned = CharMgr.character[idx];
                if (_spawnUnderground > 0f) Spawned.spawnin = _spawnUnderground;
            }

            if (_spawnLogged || Spawned == null || CoopRuntime.Capture == null) return;
            if (!CoopRuntime.Capture.TryGetNetId(Spawned, out var netId)) return;
            _spawnLogged = true;
            CoopRuntime.Log.Event("smoke_spawned", new { netId, name = _spawnedName, charIdx = Spawned.ID, x = Spawned.loc.X, y = Spawned.loc.Y });
        }

        /// <summary>The kind of the closest regular map monster, so the test fights something that belongs here.</summary>
        private static string NearestRegularMonster(Vector2 from)
        {
            var segs = MapMgr.map?.layer[19]?.seg;
            if (segs == null) return null;
            string best = null;
            var bestDistance = float.MaxValue;
            foreach (var seg in segs)
            {
                var idx = MonsterCatalog.GetIdxFromString(seg.texture);
                if (idx < 0) continue;
                var def = MonsterCatalog.catalog[idx];
                if (def.type != 1 || def.flags == 2 || def.hover) continue;
                var distance = Vector2.Distance(seg.loc, from);
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = def.name;
            }
            return best;
        }

        private static void TryTeleport()
        {
            var main = GameStateManager.GetMainCharacter();
            if (main == null || CoopRuntime.Puppets == null) return;
            var point = CoopRuntime.Options.SmokeTeleport;
            if (point != null)
            {
                // Wait until connected, so the host already treats this spot as a player's area.
                if (CoopRuntime.LocalPlayerId == SaltCoop.Core.Protocol.MonsterState.NoPlayer) return;
                main.loc = new Vector2(point.Value.x, point.Value.y);
                main.traj = Vector2.Zero;
                _teleported = true;
                CoopRuntime.Log.Event("smoke_teleported", new { x = point.Value.x, y = point.Value.y });
                return;
            }
            foreach (var (id, c) in CoopRuntime.Puppets.LiveCharactersById)
            {
                if (id != 0) continue;
                main.loc = c.loc;
                main.traj = Vector2.Zero;
                _teleported = true;
                CoopRuntime.Log.Event("smoke_teleported", new { x = c.loc.X, y = c.loc.Y });
                return;
            }
        }
    }
}
