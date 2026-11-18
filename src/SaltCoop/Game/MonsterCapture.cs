using System;
using System.Collections.Generic;
using ProjectTower.character;
using ProjectTower.gamestate;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// Host side: reads the monsters the host owns into network states, gives each one a network id, and notices when one
    /// disappears so guests can be told why.
    /// </summary>
    internal sealed class MonsterCapture
    {
        private sealed class Slot
        {
            public int Generation;
            public bool Tracked;
            public int MonsterIdx = -1;
            public int MapIdx = -1;
            public ushort NetId;
            public float LastHp;
            public bool Boss;
            // What the guests last heard eats at it (MonsterDebuffs), and when.
            public string Debuffs;
            public double DebuffsAt;
            // Since when it has been in the air without moving, and whether that was written down.
            public double StillInAirSince = -1;
            public bool HangLogged;
        }

        private const double HangSeconds = 2;
        private const float HangSpeed = 60f;

        /// <summary>
        /// Written down once for a monster that stays in the air without moving (owner, 2026-11-16: after a guest's
        /// dagger launcher an enemy sometimes hangs in the air; not reproduced in tests): what holds it. Creatures that
        /// fly do this all the time; their kind tells them apart.
        /// </summary>
        private static void NoteHang(Slot slot, Character c)
        {
            var still = c.state == 1 && Math.Abs(c.traj.X) < HangSpeed && Math.Abs(c.traj.Y) < HangSpeed;
            if (!still)
            {
                slot.StillInAirSince = -1;
                return;
            }
            var now = CoopRuntime.Now;
            if (slot.StillInAirSince < 0) slot.StillInAirSince = now;
            if (slot.HangLogged || now - slot.StillInAirSince < HangSeconds) return;
            slot.HangLogged = true;
            CoopRuntime.Log.Event("monster_hangs", new
            {
                netId = slot.NetId, name = MonsterEdit.monsters.MonsterCatalog.catalog[c.monsterIdx].name, anim = c.anim.animName, key = c.anim.key, x = c.loc.X, y = c.loc.Y,
                c.hp, c.dyingFrame, juggle = c.update.airJuggleFrame, juggleY = c.update.airJuggleVec.Y, c.grabbedBy, c.grabbing, c.grabbedByExe, c.floating, c.ethereal, lastHitBy = c.lastHitBy,
            });
        }

        private readonly NetIdTable _ids = new NetIdTable();
        private Slot[] _slots = new Slot[0];

        /// <summary>Characters the reserve system just put away; their disappearance means out of range, not removed.</summary>
        public static readonly HashSet<Character> MovedToReserve = new HashSet<Character>();

        public bool TryGetCharacter(ushort netId, out Character c)
        {
            c = null;
            for (var i = 0; i < _slots.Length && i < CharMgr.character.Length; i++)
            {
                var slot = _slots[i];
                if (slot == null || !slot.Tracked || slot.NetId != netId) continue;
                c = CharMgr.character[i];
                return c.exists;
            }
            return false;
        }

        public bool TryGetNetId(Character c, out ushort netId)
        {
            netId = 0;
            if (c == null || c.ID < 0 || c.ID >= _slots.Length || _slots[c.ID] == null || !_slots[c.ID].Tracked) return false;
            // The slots are read 20 times a second: a character that has just taken the slot of another (the reserve system
            // swaps monsters in and out) is not that one, and has no id until the next read.
            var slot = _slots[c.ID];
            if (!IsReplicated(c) || !MonsterSlot.IsSameMonster(slot.MonsterIdx, slot.MapIdx, c.monsterIdx, c.mapIdx, slot.Boss, c.boss)) return false;
            netId = slot.NetId;
            return true;
        }

        /// <summary>
        /// Combat monsters, and every boss whatever its kind: a boss can take a form that is not a combat monster's (the
        /// ruined knight's flying axe is a trap's kind), and the guests must still see it and be hit by it.
        /// </summary>
        public static bool IsReplicated(Character c) =>
            c.exists && c.playerIdx == -1 && c.team != 0 && (ActiveAreaDiagnostics.IsCombatMonster(c) || (c.boss && c.npcIdx == -1 && c.sanctuaryIdx < 0));

        /// <summary>Reads every replicated monster; monsters that vanished since the last call go to the replicator.</summary>
        public IReadOnlyList<MonsterState> Capture(MonsterReplicator replicator)
        {
            var chars = CharMgr.character;
            if (_slots.Length != chars.Length) Array.Resize(ref _slots, chars.Length);
            var states = new List<MonsterState>();
            for (var i = 0; i < chars.Length; i++)
            {
                var c = chars[i];
                var slot = _slots[i] ?? (_slots[i] = new Slot());
                var replicated = IsReplicated(c);

                if (slot.Tracked && (!replicated || !MonsterSlot.IsSameMonster(slot.MonsterIdx, slot.MapIdx, c.monsterIdx, c.mapIdx, slot.Boss, c.boss)))
                {
                    var reason = slot.LastHp <= 0f ? GoneReason.Died
                        : MovedToReserve.Contains(c) ? GoneReason.OutOfRange
                        : GoneReason.Removed;
                    replicator.Remove(slot.NetId, reason);
                    _ids.Release(i, slot.Generation);
                    slot.Tracked = false;
                    slot.Generation++;
                }
                if (!replicated) continue;

                if (!slot.Tracked)
                {
                    slot.Tracked = true;
                    slot.StillInAirSince = -1;
                    slot.HangLogged = false;
                    slot.Debuffs = null;
                    slot.MonsterIdx = c.monsterIdx;
                    slot.MapIdx = c.mapIdx;
                    slot.NetId = _ids.GetOrAssign(c.mapIdx, i, slot.Generation);
                    slot.Boss = c.boss;
                }
                slot.LastHp = c.hp;
                NoteHang(slot, c);
                slot.Debuffs = MonsterDebuffs.Tell(slot.NetId, c, slot.Debuffs, ref slot.DebuffsAt, CoopRuntime.Now);
                states.Add(ToState(slot.NetId, c));
            }
            MovedToReserve.Clear();
            return states;
        }

        private static MonsterState ToState(ushort netId, Character c)
        {
            byte flags = 0;
            if (c.keys.keyBlock) flags |= MonsterState.FlagBlock;
            if (c.aggrod) flags |= MonsterState.FlagAggro;
            if (c.hp <= 0f || c.dyingFrame > 0f) flags |= MonsterState.FlagDying;
            if (c.buffs.GetInvincible() > 0.1f) flags |= MonsterState.FlagInvincible;
            if (c.buffs.GetBloodied()) flags |= MonsterState.FlagBloodied;
            if (c.parryFrame > 0f) flags |= MonsterState.FlagParrying;
            if (BossFights.IsSoftenedPart(c)) flags |= MonsterState.FlagSoftened;
            var target = TargetPlayer(c.charAI.targetIdx);
            if (c.grabbedBy > -1)
            {
                var held = TargetPlayer(c.grabbedBy);
                if (held != MonsterState.NoPlayer)
                {
                    flags |= MonsterState.FlagHolding;
                    target = held;
                }
            }
            return new MonsterState(netId, (short)c.monsterIdx, c.loc.X, c.loc.Y, c.traj.X, c.traj.Y, (sbyte)c.face, (byte)c.state,
                (short)c.anim.anim, (byte)Math.Min(Math.Max(c.anim.key, 0), 255), c.anim.frame, c.hp, c.stats.GetMaxHP(), flags,
                target, c.spawnin > 0f ? (byte)Math.Min(255, Math.Ceiling(c.spawnin * MonsterState.SpawninScale)) : (byte)0);
        }

        /// <summary>0 for the host's character, a guest's id for that guest's puppet, otherwise NoPlayer.</summary>
        private static byte TargetPlayer(int targetIdx)
        {
            if (targetIdx < 0 || targetIdx >= CharMgr.character.Length) return MonsterState.NoPlayer;
            var target = CharMgr.character[targetIdx];
            if (ReferenceEquals(target, GameStateManager.GetMainCharacter())) return 0;
            if (CoopRuntime.Puppets != null)
            {
                foreach (var (id, c) in CoopRuntime.Puppets.LiveCharactersById)
                {
                    if (ReferenceEquals(c, target)) return id;
                }
            }
            return MonsterState.NoPlayer;
        }
    }
}
