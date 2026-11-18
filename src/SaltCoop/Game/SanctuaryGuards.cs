using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using ProjectTower.character;
using ProjectTower.map;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Game
{
    /// <summary>
    /// A sanctuary's own NPCs (a recruited sellsword, guards) are each machine's own characters, never mirrors. When one
    /// fights the host's monsters, only the host's copy does anything: a guest's copy may not touch mirrors (its blows never
    /// land and it would stand in the player's way while it tried, MirrorPatches.FindNewTargPostfix). Without this the guest
    /// saw its guard stand still while the monsters around it fell (owner, 2026-11-13). The host sends each guard's pose
    /// while it fights and for a moment after; a guest's copy of it (same sanctuary, same slot, same kind) plays them in
    /// place of its own update, and goes back to its own ways once they stop. Its swings stay harmless there.
    /// </summary>
    internal static class SanctuaryGuards
    {
        private const double TailSeconds = 1.5, FreshSeconds = 0.4;
        private const float Follow = 0.35f;
        private const int AlertFighting = 2;

        // Host: until when each fighting sanctuary character keeps being sent.
        private static readonly Dictionary<int, double> SendUntil = new Dictionary<int, double>();
        private static uint _sequence;

        // Guest: the newest pose of each guard, by sanctuary and slot, with when it came.
        private static readonly Dictionary<int, (GuardState State, double At)> Latest = new Dictionary<int, (GuardState, double)>();
        private static readonly HashSet<int> Following = new HashSet<int>();
        // Test builds: the last animation each followed guard played, so every new one is logged once.
        private static readonly Dictionary<int, int> TracedAnim = new Dictionary<int, int>();
        // Each guard and host animation the guest could not play as sent, logged once.
        private static readonly HashSet<int> Mismatched = new HashSet<int>();

        private static int Key(int sanctuary, int slot) => sanctuary * 16 + slot;

        /// <summary>Host, with each monster snapshot: the sanctuary characters fighting a monster the guests see.</summary>
        public static GuardStates Capture(double now, MonsterCapture capture)
        {
            List<GuardState> guards = null;
            for (var i = 0; i < CharMgr.maxChars; i++)
            {
                var c = CharMgr.character[i];
                if (!c.exists || c.sanctuaryIdx < 0 || c.playerIdx > -1 || c.hp <= 0f) continue;
                // Fighting: alert (the game keeps the old target after it calms down and walks back) at a monster the guests see.
                var t = c.charAI.targetIdx;
                if (c.charAI.alertMode == AlertFighting && t >= 0 && t < CharMgr.character.Length && CharMgr.character[t].exists
                    && capture.TryGetNetId(CharMgr.character[t], out _))
                    SendUntil[c.ID] = now + TailSeconds;
                else if (!SendUntil.TryGetValue(c.ID, out var until) || now > until) continue;
                var slot = SlotOf(c);
                if (slot < 0) continue;
                guards = guards ?? new List<GuardState>();
                guards.Add(new GuardState((short)c.sanctuaryIdx, (byte)slot, (short)c.monsterIdx, c.loc.X, c.loc.Y, (sbyte)c.face, (byte)c.state,
                    (byte)Math.Min(Math.Max(c.charAI.job, 0), 255), (byte)Math.Min(Math.Max(c.charAI.attackType, 0), 255), (short)c.anim.anim, (byte)Math.Min(Math.Max(c.anim.key, 0), 255), c.anim.frame));
                if (guards.Count == GuardStates.MaxPerPacket) break;
            }
            return guards == null ? null : new GuardStates(++_sequence, guards.ToArray());
        }

        /// <summary>Guest: a guard pose from the host.</summary>
        public static void OnStates(GuardStates states, double now)
        {
            foreach (var s in states.Guards) Latest[Key(s.Sanctuary, s.Slot)] = (s, now);
        }

        /// <summary>
        /// Guest, in place of Character.Update: drives the local copy of a guard the host has fighting; false (the game's own
        /// update runs) for everyone else, and for the guard once the host's poses stop.
        /// </summary>
        public static bool TryDrive(Character c, float frameTime)
        {
            if (Latest.Count == 0 || c.sanctuaryIdx < 0 || c.playerIdx > -1) return false;
            var slot = SlotOf(c);
            if (slot < 0) return false;
            var key = Key(c.sanctuaryIdx, slot);
            // A guard dying here, or turned on the players by this machine's own desecration, stays this machine's.
            if (!Latest.TryGetValue(key, out var latest) || CoopRuntime.Now - latest.At > FreshSeconds || latest.State.MonsterIdx != c.monsterIdx
                || c.hp <= 0f || c.dyingFrame > 0f || MapMgr.sanctuaryMgr.sanctuaries[c.sanctuaryIdx].desecrationFrame > 0f)
            {
                if (Following.Remove(key))
                {
                    // Back to its own ways: whatever its AI held before is stale.
                    c.charAI.targetIdx = -1;
                    CoopRuntime.Log.Event("guard_follow_ended", new { sanctuary = c.sanctuaryIdx, slot, charIdx = c.ID, x = c.loc.X, y = c.loc.Y });
                }
                return false;
            }
            var s = latest.State;
            if (Following.Add(key))
            {
                c.loc = new Vector2(s.X, s.Y);
                CoopRuntime.Log.Event("guard_follow_started", new { sanctuary = s.Sanctuary, slot, charIdx = c.ID, x = s.X, y = s.Y });
            }
            else
            {
                // Poses come 20 times a second; easing toward each keeps the walk smooth between them.
                c.loc += (new Vector2(s.X, s.Y) - c.loc) * Follow;
            }
            c.traj = Vector2.Zero;
            c.face = s.Face;
            c.state = s.State;
            c.charAI.job = s.Job;
            c.charAI.attackType = s.AttackType;
            MirrorManager.FollowAnimation(c, s.AnimIdx, s.AnimKey, s.AnimFrame);
            if (c.anim.anim != s.AnimIdx && Mismatched.Add(key * 1024 + s.AnimIdx))
            {
                // The game turned the host's animation into another one here (it picks a pose by the character's job).
                CoopRuntime.Log.Event("guard_anim_mismatch", new { sanctuary = s.Sanctuary, slot, host = s.AnimIdx, local = c.anim.animName });
            }
            MirrorManager.UpdateMirror(c, frameTime);
            if (CoopRuntime.Options.SmokeInput && (!TracedAnim.TryGetValue(key, out var traced) || traced != c.anim.anim))
            {
                TracedAnim[key] = c.anim.anim;
                CoopRuntime.Log.Event("guard_anim", new { sanctuary = s.Sanctuary, slot, anim = c.anim.animName });
            }
            return true;
        }

        private static int SlotOf(Character c)
        {
            var sanctuaries = MapMgr.sanctuaryMgr?.sanctuaries;
            if (sanctuaries == null || c.sanctuaryIdx >= sanctuaries.Length || sanctuaries[c.sanctuaryIdx] == null) return -1;
            var chars = sanctuaries[c.sanctuaryIdx].sanctuaryChar;
            for (var n = 0; n < chars.Length; n++)
            {
                if (chars[n].charIdx == c.ID) return n;
            }
            return -1;
        }
    }
}
