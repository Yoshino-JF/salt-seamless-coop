using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ProjectTower.character;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;

namespace SaltCoop.Game
{
    /// <summary>
    /// What eats at a monster, shown on the guests (recon C3; see DebuffSignal). The host reads which of the game's
    /// harms is taking a monster's health and tells the guests when that changes, and again every couple of seconds while
    /// it lasts (a guest whose mirror appeared later hears of it then). A guest shows it on its mirror as the game shows
    /// it: the glow or smoke on the body and the numbers, eight times a second. No health is taken there; the mirror's
    /// health follows the host's as ever.
    /// </summary>
    internal static class MonsterDebuffs
    {
        private const double RepeatSeconds = 2, StaleSeconds = 5;
        private const int Poison = 4;

        private static readonly FieldInfo Buffs = AccessTools.Field(typeof(CharBuffs), "charbuffs");
        private static readonly Type BuffType = AccessTools.Inner(typeof(CharBuffs), "CharBuff");
        private static readonly FieldInfo TotalVal = AccessTools.Field(BuffType, "totalVal"), Dps = AccessTools.Field(BuffType, "dps"), Buildup = AccessTools.Field(BuffType, "buildup");
        private static readonly MethodInfo PoisonDefense = AccessTools.Method(typeof(CharStats), "GetPoisonBuildupDefense");
        private static readonly MethodInfo HitNumber = AccessTools.Method(typeof(CharBuffs), "MakeHitNumber");

        /// <summary>What each harm takes from this character at a time, as the game's own count works it out; null when none does.</summary>
        public static float[] Read(Character c)
        {
            if (!(Buffs.GetValue(c.buffs) is Array all) || all.Length <= Poison) return null;
            float[] ticks = null;
            for (var i = 0; i < DebuffSignal.Kinds; i++)
            {
                var buff = all.GetValue(i);
                var left = (float)TotalVal.GetValue(buff);
                if (left <= 0f) continue;
                // Poison only bites once enough of it has built up.
                if (i == Poison && (float)Buildup.GetValue(buff) <= (float)PoisonDefense.Invoke(c.stats, null)) continue;
                if (ticks == null) ticks = new float[DebuffSignal.Kinds];
                ticks[i] = Math.Max(0.1f, Math.Min((float)Dps.GetValue(buff) * DebuffSignal.TickSeconds, left));
            }
            return ticks;
        }

        /// <summary>
        /// Host, for every monster it reports: the name of what eats at it now. Sent when it is not what the guests last
        /// heard, and again now and then while anything does. Returns what the guests have heard.
        /// </summary>
        public static string Tell(ushort netId, Character c, string told, ref double toldAt, double now)
        {
            var ticks = c.hp > 0f ? Read(c) : null;
            // Nothing eats at it and the guests heard of nothing: the common case, twenty times a second for every monster.
            if (ticks == null && told == null) return null;
            var name = DebuffSignal.NameOf(netId, ticks ?? new float[DebuffSignal.Kinds]);
            var changed = name != (told ?? DebuffSignal.NameOf(netId, new float[DebuffSignal.Kinds]));
            if (!changed && (ticks == null || now - toldAt < RepeatSeconds)) return told;
            CoopRuntime.SendSequence(name);
            toldAt = now;
            if (changed) CoopRuntime.Log.Event("monster_debuffs", new { netId, ticks = ticks ?? new float[0] });
            return name;
        }

        private sealed class Shown
        {
            public float[] Ticks;
            public double HeardAt;
        }

        private static readonly Dictionary<ushort, Shown> OnMirrors = new Dictionary<ushort, Shown>();
        private static float _sinceTick;

        /// <summary>A guest hears a sequence from the host: true when it was about what eats at a monster.</summary>
        public static bool OnSequence(SequenceFired q)
        {
            if (!DebuffSignal.TryRead(q.Name, out var netId, out var ticks)) return false;
            if (q.FromPlayer != 0 || !CoopRuntime.InHostWorld) return true;
            var any = ticks.Any(t => t > 0f);
            var known = OnMirrors.TryGetValue(netId, out var shown);
            if (!known || !shown.Ticks.SequenceEqual(ticks)) CoopRuntime.Log.Event("mirror_debuffs", new { netId, ticks = any ? ticks : new float[0] });
            if (any) OnMirrors[netId] = new Shown { Ticks = ticks, HeardAt = CoopRuntime.Now };
            else OnMirrors.Remove(netId);
            return true;
        }

        /// <summary>A guest, every frame in the world: the game's own beat of eight a second, in the game's time.</summary>
        public static void Update(double now)
        {
            if (OnMirrors.Count == 0) return;
            _sinceTick += ProjectTower.Game1.frameTime;
            if (_sinceTick < DebuffSignal.TickSeconds) return;
            _sinceTick = 0f;
            var mirrors = CoopRuntime.Mirrors;
            foreach (var netId in OnMirrors.Keys.ToList())
            {
                var shown = OnMirrors[netId];
                // The host repeats what lasts; one it stopped speaking of is over (or its word was lost).
                if (now - shown.HeardAt > StaleSeconds)
                {
                    OnMirrors.Remove(netId);
                    continue;
                }
                if (mirrors == null || !mirrors.TryGetMirror(netId, out var c) || c.hp <= 0f) continue;
                for (var i = 0; i < shown.Ticks.Length; i++)
                {
                    if (shown.Ticks[i] <= 0f) continue;
                    HitNumber.Invoke(c.buffs, new object[] { i, shown.Ticks[i] });
                    c.update.showHP = 1f;
                    c.rects.MakeElemental(i);
                }
            }
        }

        public static void Reset()
        {
            OnMirrors.Clear();
            _sinceTick = 0f;
        }
    }
}
