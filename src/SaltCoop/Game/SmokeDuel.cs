using System;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using ProjectTower.gamestate;
using ProjectTower.character;
using ProjectTower.hit;
using ProjectTower.particles;

namespace SaltCoop.Game
{
    // Same-machine only. Process-relative DiagLog timestamps cannot be subtracted across games.
    internal static class SmokeDuel
    {
        private static string _profile;
        private static int _remaining;
        private static double _due;
        private static byte _victim;
        private static byte? _frame, _cue;
        internal static byte? Target { get; private set; }

        internal static void Network(string text)
        {
            var args = text.Split(',');
            _profile = args[0];
            CoopRuntime.SmokeNetwork(int.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]));
            var me = GameStateManager.GetMainCharacter();
            me.hp = me.stats.GetMaxHP();
            Mark("network", CoopRuntime.LocalPlayerId);
        }

        private static string _button;
        private static double _down;
        private static bool _protected;

        internal static void Place(string text)
        {
            var me = GameStateManager.GetMainCharacter();
            var x = int.Parse(text);
            if (x == 900) SmokeWorld.EquipProbeSword(me);
            TeammateTravel.MoveTo(me, new Vector2(x, 14848), false, false);
            me.face = x > 900 ? 0 : 1;
            me.hp = me.stats.GetMaxHP();
            Mark("placed", CoopRuntime.LocalPlayerId);
        }

        internal static void Button(string text)
        {
            _button = text.Trim();
            _down = 0;
        }

        internal static bool Input(CharKeys keys)
        {
            if (_button == null) return false;
            if (_down == 0)
            {
                _down = CoopRuntime.Now;
                Mark(_button, CoopRuntime.LocalPlayerId);
            }
            if (CoopRuntime.Now - _down > 0.05) { _button = null; return false; }
            if (_button == "attack") keys.keyAttack = true;
            if (_button == "roll") keys.keyRoll = true;
            return true;
        }

        internal static void Begin(string text)
        {
            var args = text.Split(',');
            _victim = byte.Parse(args[0]);
            _remaining = int.Parse(args[1]);
            _due = CoopRuntime.Now + 0.65;
        }

        internal static void Tick(double now)
        {
            if (_profile != null && WorldEntry.IsWorldReady && GameStateManager.GetMainCharacter() is Character c &&
                _protected != c.ethereal)
            {
                _protected = c.ethereal;
                Mark(_protected ? "immune" : "vulnerable", CoopRuntime.LocalPlayerId);
            }
            if (_remaining <= 0 || now < _due || !WorldEntry.IsWorldReady) return;
            var target = CoopRuntime.Puppets.LiveCharactersById.FirstOrDefault(t => t.id == _victim).c;
            if (target == null) return;
            var me = GameStateManager.GetMainCharacter();
            me.update.hitSwipeCount = 0;
            Target = _victim;
            try
            {
                var point = target.loc - new Vector2(0, 40);
                var swing = new Particle(0, 0) { type = 5, flags = 90, loc = point, owner = me.ID,
                    traj = new Vector2(point.X < me.loc.X ? -1 : 1, 0), exists = true };
                Mark("swing", _victim);
                HitManager.CheckHit(swing);
            }
            finally { Target = null; }
            _due = now + 1.45;
            if (--_remaining == 0) Mark("complete", _victim);
        }

        internal static void Contact(byte id)
        {
            Mark("contact", id);
        }

        private static int _spark = -1;
        private static byte _sparkTarget;
        internal static void Cue(byte id, int index)
        {
            if (_profile == null) return;
            _spark = index;
            _sparkTarget = id;
        }

        internal static void ParticlesDrawn()
        {
            if (_spark < 0) return;
            var p = ParticleManager.particleList[5].particle[_spark];
            if (p.exists && p.type == 59) _cue = _sparkTarget;
            _spark = -1;
        }

        internal static void Applied(byte id)
        {
            if (_profile == null) return;
            _frame = id;
            Mark("applied", id);
        }

        internal static void Drawn()
        {
            if (_frame.HasValue) Mark("frame", _frame.Value);
            if (_cue.HasValue) Mark("cue", _cue.Value);
            _frame = _cue = null;
        }

        internal static void Mark(string step, byte peer)
        {
            if (_profile == null) return;
            var ms = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
            CoopRuntime.Log.Event("duel_probe", new { step, peer, ms, profile = _profile, local = CoopRuntime.LocalPlayerId });
        }
    }
}
