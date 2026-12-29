using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using ProjectTower.gamestate;
using ProjectTower.particles;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Game
{
    // A visual is a short-lived sample from the caster's simulation. Only the caster
    // runs Update, spends focus, creates secondary projectiles or checks collisions.
    internal static class RemoteShots
    {
        private sealed class Source
        {
            public Particle P;
            public ushort Token;
            public double Next;
        }

        private sealed class Visual
        {
            public ShotVisual Sample;
            public double Received;
            public bool Drawn;
            public readonly Particle Sprite = new Particle(0, 0);
        }

        private static readonly Dictionary<Particle, Source> Sources = new Dictionary<Particle, Source>();
        private static readonly List<Source> Due = new List<Source>();
        private static readonly List<Particle> Expired = new List<Particle>();
        private static readonly List<Visual> Active = new List<Visual>();
        private static bool _child;
        private static ushort _token;
        private static uint _sequence;
        private static double _window;
        private static int _sent;

        public static void Reset()
        {
            Sources.Clear();
            Due.Clear();
            Expired.Clear();
            Active.Clear();
            _child = false;
            _sent = 0;
        }

        public static void BeforeUpdate(Particle __instance, out bool __state)
        {
            __state = _child;
            _child = Sources.Count != 0 && Sources.ContainsKey(__instance);
        }

        public static void AfterUpdate(bool __state) => _child = __state;

        public static void Created(Particle __instance, int owner)
        {
            var p = __instance;
            if (Sources.Count != 0) Sources.Remove(p); // pooled game particle
            if (!_child && (p.type == 0 || p.type == 1 || p.type == 17 || p.type == 32 || p.type == 46 ||
                p.type == 54 || p.type == 63 || p.type == 146)) return;
            if (!ShotVisual.Supported(p.type) || !CoopRuntime.InSession || !WorldEntry.IsWorldReady ||
                (!_child && (owner < 0 || GameStateManager.GetMainCharacter()?.ID != owner))) return;
            var src = new Source { P = p, Token = ++_token };
            if (Sources.Count < 256) Sources[p] = src;
            if (p.loc != Vector2.Zero) Sample(src, CoopRuntime.Now, !_child);
        }

        private static void Sample(Source s, double now, bool initial = false)
        {
            if (now >= _window) { _window = now + 0.1; _sent = 0; }
            if (_sent >= (initial || s.Next == 0 && (s.P.type == 35 || s.P.type == 36) ? 32 : 24)) return;
            var p = s.P;
            if (p.loc == Vector2.Zero) return;
            var sample = new ShotVisual(CoopRuntime.LocalPlayerId, (byte)p.type, p.loc.X, p.loc.Y, p.traj.X, p.traj.Y,
                (short)p.flags, s.Token, ++_sequence, (byte)p.particleType, p.size, p.rotation, p.frame,
                (short)p.aux, p.grounded, p.face == 1);
            if (!sample.Valid) return;
            CoopRuntime.SendShot(sample);
            s.Next = now + 0.095;
            _sent++;
        }

        public static void Update(double now)
        {
            if (Sources.Count != 0)
            {
                Expired.Clear();
                Due.Clear();
                foreach (var pair in Sources)
                {
                    if (!pair.Key.exists) Expired.Add(pair.Key);
                    else if (pair.Value.Next <= now) Due.Add(pair.Value);
                }
                foreach (var p in Expired) Sources.Remove(p);
                if (Due.Count > 1) Due.Sort((a, b) => a.Next.CompareTo(b.Next));
                foreach (var s in Due) Sample(s, now);
            }
            for (int i = Active.Count - 1; i >= 0; i--)
                if (now - Active[i].Received > 0.36) Active.RemoveAt(i);
        }

        public static void Receive(ShotVisual shot)
        {
            if (!WorldEntry.IsWorldReady || !shot.Valid) return;
            Visual v = null;
            foreach (var a in Active)
                if (a.Sample.FromPlayer == shot.FromPlayer && a.Sample.Token == shot.Token) { v = a; break; }
            if (v == null)
            {
                if (Active.Count >= 256) Active.RemoveAt(0);
                Active.Add(v = new Visual());
            }
            else if (shot.Sequence <= v.Sample.Sequence) return;
            v.Sample = shot;
            v.Received = CoopRuntime.Now;
        }

        // Use the original blend pass. A remote index never addresses our particle pool.
        public static void Draw(int type)
        {
            if (type == 5 && CoopRuntime.Options.SmokeInput) SmokeDuel.ParticlesDrawn();
            if (Active.Count == 0 || !WorldEntry.IsWorldReady || CoopRuntime.Puppets == null) return;
            var now = CoopRuntime.Now;
            foreach (var v in Active)
            {
                var s = v.Sample;
                if (s.Layer != type) continue;
                float age = (float)(now - v.Received);
                if (age > 0.36f) continue;
                var p = v.Sprite;
                p.type = s.Kind;
                p.particleType = type;
                p.owner = -1;
                if (s.Kind == 36 || s.Kind == 71)
                {
                    foreach (var (id, mate) in CoopRuntime.Puppets.LiveCharactersById)
                        if (id == s.FromPlayer) { p.owner = mate.ID; break; }
                    if (p.owner < 0) continue;
                }
                p.flags = s.Flags;
                p.face = s.FacingRight ? 1 : 0;
                p.frame = Math.Max(0.001f, s.Frame - age);
                p.aux = s.Kind == 78 ? -1 : s.Aux;
                p.size = s.Size;
                p.grounded = s.Grounded;
                p.traj = new Vector2(s.VX, s.VY);
                p.rotation = s.Rotation;
                p.loc = new Vector2(s.X, s.Y) + p.traj * Math.Min(age, 0.16f);
                p.Draw(MathHelper.Clamp((0.36f - age) * 8f, 0f, 1f));
                if (!v.Drawn && CoopRuntime.Options.SmokeInput)
                {
                    v.Drawn = true;
                    CoopRuntime.Log.Event("shot_draw", new { from = s.FromPlayer, kind = s.Kind, flags = s.Flags });
                }
            }
        }
    }
}
