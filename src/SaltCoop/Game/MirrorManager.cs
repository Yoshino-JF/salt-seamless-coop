using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using MonsterEdit.monsters;
using ProjectTower.character;
using ProjectTower.character.def;
using ProjectTower.character.update;
using ProjectTower.gamestate;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.Sync;

namespace SaltCoop.Game
{
    /// <summary>
    /// Guest side: shows each host monster as a local "mirror" character. A mirror runs no AI and no physics; its position,
    /// animation, health and a few AI outputs come from the host's snapshots.
    /// </summary>
    internal sealed class MirrorManager
    {
        internal static bool TryOrigin(ushort id, out Vector2 origin)
        {
            origin = Vector2.Zero;
            var layers = ProjectTower.map.MapMgr.map?.layer;
            if (layers == null || layers.Length <= 19) return false;
            var segments = layers[19]?.seg;
            if (id >= 0x8000 || segments == null || id >= segments.Length || segments[id] == null) return false;
            origin = segments[id].loc;
            return origin != Vector2.Zero;
        }

        internal static void RecoverDebt(Vector2 origin)
        {
            var p = GameStateManager.GetMainPlayer();
            if (p == null || p.saltTiedUp <= 0 || origin == Vector2.Zero || p.saltOwnerVec != origin) return;
            p.salt += p.saltTiedUp;
            p.saltTiedUp = 0;
            p.saltOwnerVec = Vector2.Zero;
        }

        private const double StaleSeconds = 3;
        private const double LogIntervalSeconds = 5;
        // How far behind the host a mirror may run before it skips ahead, and how far into a new animation the host may be
        // before a switching mirror joins mid-way instead of starting it from the top. Both are wide on purpose: a skipped
        // key frame is an attack or a grab that never happens on this guest.
        private const int KeysAheadBeforeSkipping = 6;
        private const int KeysIntoAnimationToJoinMidway = 6;
        private const float DyingMark = 0.01f;
        // After the local player releases an executed mirror, the host still shows it held until the end report reaches
        // it; snapshots of that hold are ignored for at most this long, so the mirror is not pulled back into the pose.
        private const double ReleaseGraceSeconds = 1.0;
        // How long a hit shown ahead of the host holds its health, and a death shown ahead of it holds the body, before the
        // host's word wins. The host normally answers within a round trip plus the snapshot delay.
        private const double PredictedHitSeconds = 0.6, PredictedDeathSeconds = 1.5;
        private const int BloodiedBuff = 26;
        private static readonly HashSet<string> HoldAnims = new HashSet<string> { "riposted", "impaled", "crushedin" };

        private sealed class Mirror
        {
            public ushort NetId;
            public Character C;
            public short MonsterIdx;
            public float? AppliedHp;
            public bool RemoteHold;
            // Since when its place has been the local player's to decide (a grab, an execution), and whether that was
            // written down as lasting too long.
            public double LocalPlaceSince = -1;
            public bool LocalPlaceLogged;
            public bool Rising;
            public bool WrongKindLogged;
            public double ReleasedAt = double.MinValue;
            // The local player's hits are shown at once (health, death, burst) and held until the host catches up.
            public double PredictedUntil = double.MinValue;
            public float PredictedHp;
            // The host's health in its previous snapshot: when it rises, the monster healed on the host.
            public float? LastHostHp;
            public bool PredictedDeath, DeathConfirmed, DeathPlayed, GibPlayed;
            // When the local player last struck it (the game played that blow here), and when a teammate's blow was
            // last shown on it.
            public double LocalHitAt = double.MinValue, RemoteHitAt = double.MinValue;
            // The local player's share of this death (design 5.6), settled once the host has the monster dead.
            public readonly SaltCoop.Core.World.DeathOutcomes Outcomes = new SaltCoop.Core.World.DeathOutcomes();
            // Whether the host's monster counts as a boss, which a mirror does not know; the game pays a boss differently.
            public bool Boss;
            // The host's latest MonsterState flags.
            public byte HostFlags;
        }

        private static readonly MethodInfo AddCharacter = AccessTools.Method(typeof(CharMgr), "AddCharacter",
            new[] { typeof(string), typeof(Vector2), typeof(int), typeof(int), typeof(int) });
        private static readonly MethodInfo GibUpdate = AccessTools.Method(typeof(ProjectTower.character.physics.CharGib), "Update");
        private static readonly MethodInfo UpdateBars = AccessTools.Method(typeof(CharUpdate), "UpdateBars");

        private readonly MonsterSnapshotBuffer _buffer = new MonsterSnapshotBuffer();
        private readonly Dictionary<ushort, MonsterState> _newest = new Dictionary<ushort, MonsterState>();
        private readonly Dictionary<ushort, Mirror> _mirrors = new Dictionary<ushort, Mirror>();
        private readonly Dictionary<Character, Mirror> _byChar = new Dictionary<Character, Mirror>();
        private double _lastLog;
        private double _now;

        public int Count => _mirrors.Count;

        /// <summary>True while a mirror runs its own update, so anything its key frames create can be refused.</summary>
        public static bool InMirrorUpdate { get; private set; }

        /// <summary>True while a mirror is being created, the one time a guest may create a combat monster.</summary>
        public static bool Spawning { get; private set; }

        public IEnumerable<Character> LiveCharacters => _mirrors.Values.Where(IsAlive).Select(m => m.C);

        /// <summary>
        /// The game re-initialised a character (any Init). If it was a mirror's and this manager did not do it, the game has
        /// taken that slot for something of its own (on a guest's death, its refresh clears monsters and the dropped-salt
        /// bat moves in). Let go of it at once; the next snapshot spawns the mirror in a free slot.
        /// </summary>
        public void OnCharacterInit(Character c)
        {
            if (Spawning || !_byChar.TryGetValue(c, out var m)) return;
            _byChar.Remove(c);
            CoopRuntime.Log.Event("mirror_slot_taken", new { netId = m.NetId, charIdx = c.ID, monster = c.monsterIdx });
        }

        public bool IsMirror(Character c) => c != null && _byChar.TryGetValue(c, out var m) && IsAlive(m);

        public bool TryGetMirror(ushort netId, out Character c)
        {
            c = null;
            if (!_mirrors.TryGetValue(netId, out var m) || !IsAlive(m)) return false;
            c = m.C;
            return true;
        }

        public bool TryGetNetId(Character c, out ushort netId)
        {
            netId = 0;
            if (c == null || !_byChar.TryGetValue(c, out var m) || !IsAlive(m)) return false;
            netId = m.NetId;
            return true;
        }

        public void OnStates(MonsterStates states, double now)
        {
            foreach (var s in states.Monsters)
            {
                _buffer.Add(s, states.Sequence, now);
                _newest[s.NetId] = s;
            }
        }

        public void OnGone(MonsterGone gone)
        {
            Remove(gone.NetId, gone.Reason.ToString());
            // Steam reads the reliable channel first, so states sent before this news can still come after it.
            _buffer.Forget(gone.NetId, gone.LastSequence);
        }

        public void Clear()
        {
            _executing = null;
            _grabbedBy = null;
            _grabbedSince = 0;
            foreach (var id in _mirrors.Keys.ToList()) Remove(id, "session_ended");
            foreach (var id in _buffer.Ids.ToList()) _buffer.Forget(id);
            _newest.Clear();
        }

        private const double GrabTimeoutSeconds = 6;
        private ushort? _executing;
        private Character _grabbedBy;
        // Its id, kept apart: the mirror may be gone by the time the hold ends, and the host must still hear of the end.
        private ushort? _grabbedById;
        private double _grabbedSince;

        /// <summary>
        /// The local player's links with mirrors. An execution the local player starts is reported to the host, and a
        /// mirror that grabs the local player lets go after a few seconds at most, since the host's monster does not know.
        /// </summary>
        private void UpdateLinks(double now)
        {
            var main = ProjectTower.gamestate.GameStateManager.GetMainCharacter();
            if (main == null) return;

            ushort? executing = null;
            if (main.grabbingExe >= 0 && main.grabbingExe < CharMgr.character.Length
                && TryGetNetId(CharMgr.character[main.grabbingExe], out var exeId)) executing = exeId;
            if (executing != _executing)
            {
                if (_executing.HasValue && _mirrors.TryGetValue(_executing.Value, out var released)) released.ReleasedAt = now;
                if (_executing.HasValue) CoopRuntime.SendExecution(new ExecutionReport(CoopRuntime.LocalPlayerId, _executing.Value, false));
                if (executing.HasValue) CoopRuntime.SendExecution(new ExecutionReport(CoopRuntime.LocalPlayerId, executing.Value, true));
                CoopRuntime.Log.Event("execution_sent", new { started = executing, ended = _executing });
                _executing = executing;
            }

            // A grab by a character that no longer exists can never end on its own: release it at once.
            if (main.grabbing >= 0 && main.grabbing < CharMgr.character.Length && !CharMgr.character[main.grabbing].exists)
            {
                CoopRuntime.Log.Event("grab_force_released", new { charIdx = main.grabbing, reason = "holder_gone" });
                main.grabbing = -1;
            }
            Character holder = null;
            if (main.grabbing >= 0 && main.grabbing < CharMgr.character.Length && IsMirror(CharMgr.character[main.grabbing]))
                holder = CharMgr.character[main.grabbing];
            if (holder != _grabbedBy)
            {
                // The host hears of both, so its monster holds this player's puppet meanwhile (recon C1).
                TellHoldEnded();
                if (holder != null && TryGetNetId(holder, out var grabber))
                {
                    _grabbedById = grabber;
                    CoopRuntime.SendSequence(SaltCoop.Core.World.GrabSignal.NameOf(grabber, holder.anim.animName, Math.Max(holder.anim.key, 0), true));
                    CoopRuntime.Log.Event("local_player_grabbed", new { netId = grabber, anim = holder.anim.animName });
                }
                else if (holder == null && _grabbedBy != null) CoopRuntime.Log.Event("local_player_released", new { seconds = now - _grabbedSince });
                _grabbedBy = holder;
                _grabbedSince = now;
            }
            else if (holder != null && now - _grabbedSince > GrabTimeoutSeconds)
            {
                main.grabbing = -1;
                if (holder.grabbedBy == main.ID) holder.grabbedBy = -1;
                _grabbedBy = null;
                TellHoldEnded();
                CoopRuntime.Log.Event("grab_force_released", new { charIdx = holder.ID });
            }
        }

        private void TellHoldEnded()
        {
            if (!_grabbedById.HasValue) return;
            CoopRuntime.SendSequence(SaltCoop.Core.World.GrabSignal.NameOf(_grabbedById.Value, null, 0, false));
            _grabbedById = null;
        }

        /// <summary>While a mirror is locked with the local player, the local scripts move it, not the host's snapshots.</summary>
        private static bool IsLinkedToLocalPlayer(Character c)
        {
            var main = ProjectTower.gamestate.GameStateManager.GetMainCharacter();
            // Checked from both sides: the local player's own fields stay set even if something rewrites the mirror's.
            return main != null && (c.grabbedByExe == main.ID || c.grabbedBy == main.ID || c.grabbing == main.ID
                || main.grabbing == c.ID || main.grabbingExe == c.ID);
        }

        /// <summary>Creates, positions and removes mirrors. Call once per frame on the game thread while in the world.</summary>
        public void Update(double now)
        {
            _now = now;
            UpdateLinks(now);
            foreach (var id in _buffer.StaleIds(now, StaleSeconds).ToList()) Remove(id, "stale");

            foreach (var id in _buffer.Ids.ToList())
            {
                if (!_buffer.TrySample(id, now, out var s)) continue;
                if (!_mirrors.TryGetValue(id, out var m) || !IsAlive(m) || m.MonsterIdx != s.MonsterIdx)
                {
                    if (m != null) Remove(id, "replaced", forgetSnapshots: false);
                    m = Spawn(s);
                    if (m == null) continue;
                }
                Apply(m, s);
            }

            if (now - _lastLog >= LogIntervalSeconds)
            {
                _lastLog = now;
                var local = 0;
                for (var i = 0; i < CharMgr.maxChars; i++)
                {
                    var c = CharMgr.character[i];
                    if (MonsterCapture.IsReplicated(c) && !IsMirror(c)) local++;
                }
                CoopRuntime.Log.Event("local_combat_monsters", new { count = local });
                var errors = new List<double>();
                foreach (var m in _mirrors.Values)
                {
                    if (!IsAlive(m) || !_newest.TryGetValue(m.NetId, out var newest)) continue;
                    var dx = m.C.loc.X - newest.X;
                    var dy = m.C.loc.Y - newest.Y;
                    errors.Add(Math.Sqrt(dx * dx + dy * dy));
                }
                if (errors.Count > 0)
                {
                    errors.Sort();
                    CoopRuntime.Log.Event("mirror_error", new { median = Math.Round(errors[errors.Count / 2], 1), max = Math.Round(errors[errors.Count - 1], 1), mirrors = errors.Count });
                }
            }
        }

        private sealed class Swing
        {
            public int Anim = -1, Key = -1, Count;
        }

        private static readonly Dictionary<Character, Swing> Swings = new Dictionary<Character, Swing>();

        /// <summary>Counts each fresh start of an animation on a mirror, so two separate attacks can be told apart.</summary>
        public static int SwingOf(Character c) => Swings.TryGetValue(c, out var s) ? s.Count : 0;

        /// <summary>
        /// The per-frame update of a mirror, in place of Character.Update. The animation runs its key frame triggers, so the
        /// mirror's attacks can hit the local player; summons are blocked in MirrorPatches and HitPatches limits the victims.
        /// </summary>
        public static void UpdateMirror(Character c, float frameTime)
        {
            frameTime = HitStop(c, frameTime);
            InMirrorUpdate = true;
            try
            {
                c.anim.Update(frameTime, false);
            }
            finally
            {
                InMirrorUpdate = false;
            }
            if (!Swings.TryGetValue(c, out var swing)) Swings[c] = swing = new Swing();
            if (c.anim.anim != swing.Anim || c.anim.key < swing.Key) swing.Count++;
            swing.Anim = c.anim.anim;
            swing.Key = c.anim.key;
            // The two other parts of Character.Update that a mirror needs: voice (growls, breathing) and, for giant
            // monsters, the hit rectangles that follow the animation. Without these a giant cannot be hit on a guest.
            c.vox.Update();
            // A burst body's flying parts move in the character update the mirror skips.
            if (c.draw.charGib != null && c.draw.charGib.active) GibUpdate.Invoke(c.draw.charGib, null);
            if (MonsterCatalog.catalog[c.monsterIdx].giant) c.rects.Update();
            if (c.etherealFrame > 0f) c.etherealFrame = Math.Max(0f, c.etherealFrame - frameTime);
            UpdateBars.Invoke(c.update, null);
            var cloth = c.draw.charCloth;
            if (cloth == null) return;
            foreach (var strand in cloth)
            {
                strand.groundY = c.state == 0 ? c.loc.Y : 0f;
                strand.Update();
            }
        }

        /// <summary>
        /// The game's hit stop, as Character.Update does it: a hit sets update.slowTime on both sides; while it lasts the
        /// character runs at a quarter speed, and it wears off in real time (CharUpdate.Update). Mirrors and puppets skip
        /// those updates, so without this a hit slowed them, and everything they own, for good.
        /// </summary>
        public static float HitStop(Character c, float frameTime)
        {
            if (!(c.update.slowTime > 0f)) return frameTime;
            c.update.slowTime -= ProjectTower.Game1.realTime;
            return frameTime * 0.25f;
        }

        /// <summary>
        /// Alive and still this mirror's own character: a slot that something else freed and refilled can hold another
        /// mirror or a local character, which this mirror must then never touch.
        /// </summary>
        private bool IsAlive(Mirror m) =>
            m.C != null && m.C.exists && m.C.playerIdx == -1 && _byChar.TryGetValue(m.C, out var owner) && ReferenceEquals(owner, m);

        private Mirror Spawn(MonsterState s)
        {
            if (s.MonsterIdx < 0 || s.MonsterIdx >= MonsterCatalog.catalog.Length) return null;
            var name = MonsterCatalog.catalog[s.MonsterIdx].name;
            int idx;
            Spawning = true;
            try
            {
                idx = (int)AddCharacter.Invoke(null, new object[] { name, new Vector2(s.X, s.Y), (int)s.Face, -1, 1 });
            }
            finally
            {
                Spawning = false;
            }
            if (idx < 0)
            {
                CoopRuntime.Log.Event("mirror_spawn_failed", new { netId = s.NetId, reason = "no character slot" });
                return null;
            }

            var c = CharMgr.character[idx];
            // Character.Init leaves these as the slot's previous user had them.
            if (name == "saltbat" && CoopRuntime.Options.SmokeInput) CoopRuntime.Log.Event("bat_mirror", new { idx });
            c.mapIdx = -1;
            c.origVec = TryOrigin(s.NetId, out var origin) ? origin : Vector2.Zero;
            c.etherealFrame = 0f;
            c.grabbing = -1;
            c.grabbedBy = -1;
            c.grabbingExe = -1;
            c.grabbedByExe = -1;

            Swings.Remove(c);
            var m = new Mirror { NetId = s.NetId, C = c, MonsterIdx = s.MonsterIdx };
            _mirrors[s.NetId] = m;
            _byChar[c] = m;
            CoopRuntime.Log.Event("mirror_spawned", new
            {
                netId = s.NetId, charIdx = idx, name, c.etherealFrame, c.grabbing, c.grabbedBy, c.grabbingExe, c.grabbedByExe,
            });
            return m;
        }

        private void Apply(Mirror m, MonsterState s)
        {
            var c = m.C;
            if (c.monsterIdx != m.MonsterIdx && !m.WrongKindLogged)
            {
                // The game re-initialised this mirror's character as something else; it must never be driven as the mirror.
                m.WrongKindLogged = true;
                CoopRuntime.Log.Event("mirror_wrong_kind", new { netId = m.NetId, expected = m.MonsterIdx, actual = c.monsterIdx, charIdx = c.ID });
            }
            m.HostFlags = s.Flags;
            var healed = m.LastHostHp.HasValue && s.Hp > m.LastHostHp.Value;
            m.LastHostHp = s.Hp;
            // A mirror runs no buff or stamina update of its own: a bloodied state it got from a local blow would never
            // wear off, and stamina burnt by blocked local blows would never come back, so a later blow would break its
            // guard here but not on the host. Both follow the host; a guard the host breaks shows when its health does.
            NativeBuffs.Set(c.buffs, BloodiedBuff, (s.Flags & MonsterState.FlagBloodied) != 0 ? 1f : 0f);
            c.stamina = c.stats.GetMaxSP();
            if (IsLinkedToLocalPlayer(c) || HeldOnHostAfterRelease(m, s))
            {
                // Written down once when it lasts: a mirror that no longer follows the host stays wherever it was.
                if (m.LocalPlaceSince < 0) m.LocalPlaceSince = _now;
                if (!m.LocalPlaceLogged && _now - m.LocalPlaceSince > LocalPlaceSeconds)
                {
                    m.LocalPlaceLogged = true;
                    CoopRuntime.Log.Event("mirror_not_following", new
                    {
                        netId = m.NetId, anim = c.anim.animName, x = c.loc.X, y = c.loc.Y, hostX = s.X, hostY = s.Y, c.state, c.grabbedBy, c.grabbing, c.grabbedByExe, c.grabbingExe,
                        linked = IsLinkedToLocalPlayer(c),
                    });
                }
                // Health still follows the host; pose and position follow the local execution or grab.
                c.hp = s.Hp;
                m.AppliedHp = s.Hp;
                return;
            }
            m.LocalPlaceSince = -1;
            m.LocalPlaceLogged = false;
            if (m.PredictedDeath && HoldPredictedDeath(m, s)) return;
            if (m.AppliedHp.HasValue && !c.hp.Equals(m.AppliedHp.Value))
                CoopRuntime.Log.Event("local_monster_hp_changed", new { netId = m.NetId, from = m.AppliedHp.Value, to = c.hp });
            if (s.Hp < c.hp) c.update.showHP = 1f;
            c.loc = new Vector2(s.X, s.Y);
            c.traj = new Vector2(s.VelX, s.VelY);
            c.face = s.Face;
            c.state = s.State;
            // A hit shown ahead of the host keeps its lower health until the host's own arrives (or too long has passed).
            // Once the host's health went up, the blows shown ahead were taken off the lower health it had before: they are
            // dropped, or a player swinging without pause (each blow holds them longer) would keep the old health down to a
            // kill the host never sees (2026-11-13, a test knight healed under a guest's blows).
            if (healed) m.PredictedUntil = double.MinValue;
            if (m.AppliedHp.HasValue && c.hp > 0f && c.hp - s.Hp > Math.Max(RemoteBlowLeast, s.MaxHp * RemoteBlowShare)) ShowRemoteHit(m, s);
            c.hp = _now < m.PredictedUntil && s.Hp > m.PredictedHp ? m.PredictedHp : s.Hp;
            m.AppliedHp = c.hp;
            if (dyingNow(s) && !m.DeathPlayed)
            {
                // Another player's kill: the death is heard here too.
                m.DeathPlayed = true;
                c.vox.Die();
                CoopRuntime.Log.Event("kill_feedback", new { netId = m.NetId, predicted = false, gib = false });
            }
            // A mirror never runs the game's death code, so dyingFrame would stay 0 and the corpse would keep pushing the
            // local player until the host removes it. Any positive value makes body collision and targeting skip it.
            var dying = (s.Flags & MonsterState.FlagDying) != 0;
            if (dying && c.dyingFrame <= 0f) c.dyingFrame = DyingMark;
            else if (!dying && c.dyingFrame.Equals(DyingMark)) c.dyingFrame = 0f;
            // A creature still rising out of the ground is hidden, cannot be hit and does not block on the host; the
            // game reads all of that from spawnin, which the mirror takes from the host.
            c.spawnin = s.Spawnin / MonsterState.SpawninScale;
            if (s.Spawnin > 0 && !m.Rising)
            {
                m.Rising = true;
                CoopRuntime.Log.Event("mirror_rising", new { netId = m.NetId, spawnin = c.spawnin });
            }
            else if (s.Spawnin == 0 && m.Rising)
            {
                m.Rising = false;
                CoopRuntime.Log.Event("mirror_risen", new { netId = m.NetId });
            }
            c.keys.keyBlock = (s.Flags & MonsterState.FlagBlock) != 0;
            c.aggrod = (s.Flags & MonsterState.FlagAggro) != 0;
            c.charAI.targetIdx = LocalCharacterOf(s.TargetPlayer);
            ShowRemoteGrab(m, s);
            if (!m.GibPlayed && IsBurstPose(s, c)) PlayRemoteBurst(m);

            FollowAnimation(c, s.AnimIdx, s.AnimKey, s.AnimFrame);
        }

        /// <summary>
        /// Follow the host's animation without ever winding back, so a key frame is never played twice, and start a new
        /// animation from the top, so a fast attack's key frames are not skipped: snapshots arrive a little late, and
        /// jumping straight to the host's key would pass over the very frame that hits or grabs.
        /// </summary>
        public static void FollowAnimation(Character c, short animIdx, byte animKey, float animFrame)
        {
            var def = MonsterCatalog.catalog[c.monsterIdx];
            var animations = CharDefMgr.charDefList[def.defIdx].animation;
            if (animIdx < 0 || animIdx >= animations.Length || animations[animIdx] == null) return;
            if (c.anim.anim != animIdx)
            {
                c.anim.SetAnimation(animations[animIdx].name, true, false);
                if (animKey > KeysIntoAnimationToJoinMidway)
                {
                    c.anim.key = animKey;
                    c.anim.frame = animFrame;
                }
            }
            else if (animKey > c.anim.key + KeysAheadBeforeSkipping)
            {
                c.anim.key = animKey;
                c.anim.frame = animFrame;
            }
        }

        private const double LocalPlaceSeconds = 4;
        // A blow, not poison or fire eating at it: a real share of its health, with a teammate within reach.
        private const float RemoteBlowShare = 0.02f, RemoteBlowLeast = 3f, RemoteBlowReach = 700f;
        private const double LocalBlowSeconds = 0.6, RemoteBlowGapSeconds = 0.15;
        private const int ParticleTypeHit = 5;
        private static readonly ProjectTower.particles.Particle RemoteBlow = new ProjectTower.particles.Particle(0, 0);

        /// <summary>Guest: the local player's blow on this mirror was played here by the game and reported.</summary>
        public void NoteLocalHit(Character c)
        {
            if (c != null && _byChar.TryGetValue(c, out var m)) m.LocalHitAt = _now;
        }

        /// <summary>
        /// Guest: the host's monster lost health that no blow of the local player explains: a teammate struck it. A
        /// teammate's puppet only plays its animation here (no weapon hit points), so the monster lost health in
        /// silence; the blood and the sound of the blow are played as the game plays them for a hit, with the nearest
        /// teammate's weapon (owner, 2026-11-15: watching the host fight, monsters showed no hit effects).
        /// </summary>
        private void ShowRemoteHit(Mirror m, MonsterState s)
        {
            if (_now - m.LocalHitAt < LocalBlowSeconds || _now - m.RemoteHitAt < RemoteBlowGapSeconds) return;
            var c = m.C;
            Character attacker = null;
            var best = RemoteBlowReach;
            var puppets = CoopRuntime.Puppets;
            if (puppets != null)
            {
                foreach (var puppet in puppets.LiveCharacters)
                {
                    var d = Math.Abs(puppet.loc.X - s.X) + Math.Abs(puppet.loc.Y - s.Y);
                    if (d >= best) continue;
                    best = d;
                    attacker = puppet;
                }
            }
            if (attacker == null) return;
            var right = s.X >= attacker.loc.X;
            m.RemoteHitAt = _now;
            var p = RemoteBlow;
            p.exists = true;
            p.type = ParticleTypeHit;
            p.flags = 0;
            p.owner = attacker.ID;
            p.face = right ? 1 : 0;
            p.rotation = 0f;
            p.loc = new Vector2(s.X, s.Y - 90f);
            p.traj = new Vector2(right ? 600f : -600f, -100f);
            try
            {
                var blade = ProjectTower.hit.HitFunctions.GetBladeFac(p);
                ProjectTower.hit.HitGore.MakeBloodAndSound(p, false, false, MonsterCatalog.catalog[c.monsterIdx], c, blade);
                CoopRuntime.Log.Event("remote_hit_shown", new { netId = m.NetId, attacker = p.owner, loss = c.hp - s.Hp });
            }
            catch (Exception e)
            {
                // Never worth a session: the blow is the host's, only its picture is missing.
                CoopRuntime.Log.Event("remote_hit_failed", new { netId = m.NetId, description = e.Message });
            }
        }

        private static bool dyingNow(MonsterState s) => (s.Flags & MonsterState.FlagDying) != 0 || s.Hp <= 0f;

        /// <summary>
        /// Guest: how much of the local player's blow, worth <paramref name="loss"/> as the game takes it here, to show at
        /// once. Nothing on a boss, nor while the host's monster is warded or parrying (the host's blow takes nothing), and on a boss's
        /// body part only a killing blow: the host softens the others by the fight's toughness, never a kill.
        /// </summary>
        public float PredictableLoss(Character c, float loss)
        {
            // A boss's own health is the host's to show (its blows are softened by the fight's toughness).
            if (c.boss || !_byChar.TryGetValue(c, out var m)) return 0f;
            if ((m.HostFlags & (MonsterState.FlagInvincible | MonsterState.FlagParrying)) != 0) return 0f;
            if ((m.HostFlags & MonsterState.FlagSoftened) != 0 && loss < c.hp) return 0f;
            return loss;
        }

        /// <summary>
        /// Guest: the local player's hit on this mirror, already reported to the host, is shown at once: the health bar
        /// drops, and a killing blow lets the game's own death code run here (KillPatches keeps its outcomes to the host).
        /// A corpse hit only holds the body's pose, as the game's own corpse rules play out on it.
        /// </summary>
        public void PredictHit(Character c, float damage, int attacker)
        {
            if (c == null || !_byChar.TryGetValue(c, out var m) || !IsAlive(m) || c.boss) return;
            if (c.hp > 0f && damage > 0f)
            {
                c.hp -= damage;
                // As HitManager does: a monster being executed keeps at least 1 health until the release blow.
                if (c.grabbedByExe > -1 && c.hp < 1f) c.hp = 1f;
                c.lastHitBy = attacker;
                c.update.showHP = 1f;
                m.AppliedHp = c.hp;
                m.PredictedHp = c.hp;
                if (c.hp <= 0f)
                {
                    m.PredictedDeath = true;
                    m.PredictedUntil = _now + PredictedDeathSeconds;
                }
                else if (m.PredictedUntil < _now + PredictedHitSeconds) m.PredictedUntil = _now + PredictedHitSeconds;
            }
            else if (c.hp <= 0f)
            {
                m.PredictedDeath = true;
                if (m.PredictedUntil < _now + PredictedDeathSeconds) m.PredictedUntil = _now + PredictedDeathSeconds;
            }
        }

        /// <summary>
        /// Guest, after the game's own death check ran on a mirror in the local player's hit: report the kill or burst it
        /// showed, and start the dying pose the game would otherwise start in the death update a mirror skips.
        /// </summary>
        public void AfterLocalDeathCheck(Character c)
        {
            if (!_byChar.TryGetValue(c, out var m) || !IsAlive(m) || !m.PredictedDeath) return;
            if (c.hp > 0f)
            {
                // The game kept it alive after all (an execution's hold); nothing died.
                m.PredictedDeath = false;
                return;
            }
            var gib = c.draw.charGib != null && c.draw.charGib.active;
            if (gib && !m.GibPlayed)
            {
                m.GibPlayed = true;
                m.DeathPlayed = true;
                CoopRuntime.Log.Event("kill_feedback", new { netId = m.NetId, predicted = true, gib = true });
                return;
            }
            if (m.DeathPlayed) return;
            m.DeathPlayed = true;
            StartDying(c);
            CoopRuntime.Log.Event("kill_feedback", new { netId = m.NetId, predicted = true, gib = false });
        }

        /// <summary>The start of CharUpdateDeath.UpdateDeath's pose, without its outcomes (drops, salt, boss results).</summary>
        private static void StartDying(Character c)
        {
            if (c.state == 1)
            {
                if (c.anim.animName != "jhit" && c.anim.animName != "jmid" && c.anim.animName != "jfall") c.anim.SetAnimation("jhit");
            }
            else
            {
                c.rects.MakeSaltBomb();
                switch (c.anim.animName)
                {
                    case "hitland":
                        if (c.anim.CheckAnim("hitlanddie") > -1) c.anim.SetAnimation("hitlanddie");
                        break;
                    case "stomped":
                    case "gibbed":
                    case "slimed":
                    case "devouredend":
                    case "eatenend":
                    case "hitlanddie":
                        break;
                    default:
                        c.anim.SetAnimation("die");
                        break;
                }
            }
            c.dyingFrame = 1f;
        }

        /// <summary>
        /// While a death shown ahead of the host stands: the body only follows the host's position. Once the host has the
        /// monster dying too, that stays so; if it never does in time, the prediction was wrong and is undone.
        /// </summary>
        private bool HoldPredictedDeath(Mirror m, MonsterState s)
        {
            var c = m.C;
            if (dyingNow(s)) m.DeathConfirmed = true;
            if (!m.DeathConfirmed && _now > m.PredictedUntil)
            {
                m.PredictedDeath = false;
                m.DeathPlayed = false;
                m.GibPlayed = false;
                c.dyingFrame = 0f;
                c.ethereal = false;
                if (c.draw.charGib != null) c.draw.charGib.active = false;
                c.anim.SetAnimation("idle", true, false);
                CoopRuntime.Log.Event("kill_prediction_undone", new { netId = m.NetId, hp = s.Hp });
                return false;
            }
            c.loc = new Vector2(s.X, s.Y);
            c.traj = new Vector2(s.VelX, s.VelY);
            if (!m.GibPlayed && IsBurstPose(s, c)) PlayRemoteBurst(m);
            return true;
        }

        /// <summary>
        /// The host announced this monster's death. With a mirror of it here the local player settles the death in full: the
        /// salt now, gold and drops when the body goes. False when there is no mirror, and the death is a far one.
        /// </summary>
        public bool ConfirmDeath(ushort netId, bool boss)
        {
            if (!_mirrors.TryGetValue(netId, out var m) || !IsAlive(m)) return false;
            m.Boss = boss;
            m.Outcomes.Confirm();
            MirrorLoot.OnDeathConfirmed(m.C, m.NetId, m.Outcomes, m.Boss);
            return true;
        }

        private static bool IsBurstPose(MonsterState s, Character c)
        {
            var animations = CharDefMgr.charDefList[MonsterCatalog.catalog[c.monsterIdx].defIdx].animation;
            if (s.AnimIdx < 0 || s.AnimIdx >= animations.Length || animations[s.AnimIdx] == null) return false;
            var name = animations[s.AnimIdx].name;
            return name == "gibbed" || name == "gibcap";
        }

        /// <summary>
        /// The host burst this monster's body (someone else's blow, or a burst decided there): burst it here as HitDeath
        /// does, away from the nearest player, with the same camera shake.
        /// </summary>
        private void PlayRemoteBurst(Mirror m)
        {
            var c = m.C;
            if (c.draw.charGib != null && c.draw.charGib.active)
            {
                m.GibPlayed = true;
                return;
            }
            var animations = CharDefMgr.charDefList[MonsterCatalog.catalog[c.monsterIdx].defIdx].animation;
            var cap = c.anim.CheckAnim("gibcap") > -1 && _newest.TryGetValue(m.NetId, out var newest) && newest.AnimIdx >= 0
                && newest.AnimIdx < animations.Length && animations[newest.AnimIdx]?.name == "gibcap";
            var from = NearestPlayerX(c.loc);
            var dir = from == null ? (c.face == 1 ? -1f : 1f) : (c.loc.X >= from.Value ? 1f : -1f);
            if (!m.DeathPlayed) c.vox.Die();
            if (c.draw.charGib == null) c.draw.charGib = new ProjectTower.character.physics.CharGib();
            c.draw.charGib.Init(c, cap ? 3 : 1, new Vector2(dir, 0f), c.ID);
            ProjectTower.QuakeManager.SetQuake(0.5f, c.loc);
            m.GibPlayed = true;
            m.DeathPlayed = true;
            c.dyingFrame = 1f;
            CoopRuntime.Log.Event("kill_feedback", new { netId = m.NetId, predicted = false, gib = true });
        }

        private static float? NearestPlayerX(Vector2 at)
        {
            float? best = null;
            var bestD = float.MaxValue;
            var me = GameStateManager.GetMainCharacter();
            if (me != null)
            {
                bestD = Vector2.DistanceSquared(me.loc, at);
                best = me.loc.X;
            }
            if (CoopRuntime.Puppets != null)
            {
                foreach (var (_, p) in CoopRuntime.Puppets.LiveCharactersById)
                {
                    var d = Vector2.DistanceSquared(p.loc, at);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = p.loc.X;
                    }
                }
            }
            return best;
        }

        /// <summary>The host has not yet heard that the local player released this mirror and still shows it held.</summary>
        private bool HeldOnHostAfterRelease(Mirror m, MonsterState s)
        {
            if (_now - m.ReleasedAt > ReleaseGraceSeconds) return false;
            var animations = CharDefMgr.charDefList[MonsterCatalog.catalog[m.C.monsterIdx].defIdx].animation;
            var held = s.AnimIdx >= 0 && s.AnimIdx < animations.Length && animations[s.AnimIdx] != null && HoldAnims.Contains(animations[s.AnimIdx].name);
            // Once the host shows anything else, the release has reached it: follow it again from then on.
            if (!held) m.ReleasedAt = double.MinValue;
            return held;
        }

        /// <summary>
        /// When the host's monster holds another player in a grab, hold that player's puppet here too. Only for the picture:
        /// the game draws a held character at the holder's mouth or hands, so without the link the guest sees the monster
        /// chew on nothing. The local player is never linked this way; its own grabs are judged here.
        /// </summary>
        private static void ShowRemoteGrab(Mirror m, MonsterState s)
        {
            var mirror = m.C;
            Character puppet = null;
            if ((s.Flags & MonsterState.FlagHolding) != 0 && s.TargetPlayer != CoopRuntime.LocalPlayerId && CoopRuntime.Puppets != null)
            {
                foreach (var (id, c) in CoopRuntime.Puppets.LiveCharactersById)
                {
                    if (id == s.TargetPlayer) puppet = c;
                }
            }
            if (puppet != null)
            {
                // Link once when the hold starts. The mirror's own key frames may release it before the host does; forcing
                // it back every frame would make the held puppet flicker.
                if (m.RemoteHold) return;
                m.RemoteHold = true;
                mirror.grabbedBy = puppet.ID;
                puppet.grabbing = mirror.ID;
                CoopRuntime.Log.Event("remote_grab_shown", new { netId = s.NetId, player = s.TargetPlayer });
                return;
            }
            m.RemoteHold = false;
            // Not holding a remote player (any more): undo a link this code made, never one with the local player.
            if (mirror.grabbedBy < 0 || mirror.grabbedBy >= CharMgr.character.Length) return;
            var held = CharMgr.character[mirror.grabbedBy];
            if (CoopRuntime.Puppets == null || !CoopRuntime.Puppets.IsPuppet(held)) return;
            if (held.grabbing == mirror.ID) held.grabbing = -1;
            mirror.grabbedBy = -1;
        }

        private static int LocalCharacterOf(byte playerId)
        {
            if (playerId == MonsterState.NoPlayer) return -1;
            if (playerId == CoopRuntime.LocalPlayerId) return GameStateManager.GetMainCharacter()?.ID ?? -1;
            if (CoopRuntime.Puppets == null) return -1;
            foreach (var (id, c) in CoopRuntime.Puppets.LiveCharactersById)
            {
                if (id == playerId) return c.ID;
            }
            return -1;
        }

        /// <summary>
        /// A mirror can vanish while locked with the local player (it died on the host, left range or went stale). The
        /// game would keep the player frozen on a grab or execution that can never finish, so undo the links first.
        /// </summary>
        private static void ReleaseLocalPlayer(Character mirror)
        {
            var main = ProjectTower.gamestate.GameStateManager.GetMainCharacter();
            if (main == null) return;
            if (main.grabbing == mirror.ID) main.grabbing = -1;
            if (main.grabbedBy == mirror.ID) main.grabbedBy = -1;
            if (main.grabbingExe == mirror.ID) main.grabbingExe = -1;
            if (main.grabbedByExe == mirror.ID) main.grabbedByExe = -1;
            if (mirror.grabbing == main.ID) mirror.grabbing = -1;
            if (mirror.grabbedBy == main.ID) mirror.grabbedBy = -1;
            if (mirror.grabbingExe == main.ID) mirror.grabbingExe = -1;
            if (mirror.grabbedByExe == main.ID) mirror.grabbedByExe = -1;
        }

        private void Remove(ushort netId, string reason, bool forgetSnapshots = true)
        {
            if (forgetSnapshots)
            {
                _buffer.Forget(netId);
                _newest.Remove(netId);
            }
            if (!_mirrors.TryGetValue(netId, out var m)) return;
            var owned = IsAlive(m);
            _mirrors.Remove(netId);
            if (_byChar.TryGetValue(m.C, out var owner) && ReferenceEquals(owner, m)) _byChar.Remove(m.C);
            if (owned)
            {
                // A body that died goes with its gold and drops, whatever takes it away (design 5.6).
                MirrorLoot.OnRemoved(m.C, m.NetId, m.Outcomes, m.Boss);
                ReleaseLocalPlayer(m.C);
                m.C.exists = false;
            }
            CoopRuntime.Log.Event("mirror_removed", new { netId, reason });
        }
    }
}
