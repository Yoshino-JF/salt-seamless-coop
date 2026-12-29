using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using ProjectTower.character;
using ProjectTower.gamestate;
using ProjectTower.map;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Game
{
    internal static class SharedBats
    {
        private sealed class Debt
        {
            public Vector2 Origin;
            public Character Bat;
        }

        private static readonly MethodInfo Add = AccessTools.Method(typeof(CharMgr), "AddCharacter",
            new[] { typeof(string), typeof(Vector2), typeof(int), typeof(int), typeof(int) });
        private static readonly Dictionary<byte, Debt> Debts = new Dictionary<byte, Debt>();
        private static Vector2? _reported;
        private static double _next;

        public static void Reset()
        {
            foreach (var debt in Debts.Values)
                if (debt.Bat != null) debt.Bat.exists = false;
            Debts.Clear();
            _reported = null;
            _next = 0;
        }

        public static void Remove(byte id)
        {
            if (Debts.TryGetValue(id, out var debt) && debt.Bat != null) debt.Bat.exists = false;
            Debts.Remove(id);
        }

        // Character objects are reused. A new Init invalidates the old ownership.
        public static void ForgetSlot(Character c)
        {
            foreach (var d in Debts.Values)
                if (d.Bat == c) d.Bat = null;
        }

        public static void Request(SaltBat msg)
        {
            var origin = new Vector2(msg.X, msg.Y);
            if (Debts.TryGetValue(msg.Player, out var old) && old.Origin == origin) return;
            Remove(msg.Player);
            if (origin != Vector2.Zero) Debts[msg.Player] = new Debt { Origin = origin };
        }

        public static void Killed(Character c)
        {
            if (!CoopRuntime.IsHost) return;
            byte owner = 0;
            foreach (var pair in Debts)
                if (pair.Value.Bat == c) { owner = pair.Key; break; }
            if (owner == 0) return;
            var origin = Debts[owner].Origin;
            Debts.Remove(owner);
            CoopRuntime.Broadcast(new SaltBat(owner, origin.X, origin.Y, true));
        }

        public static void Recover(SaltBat msg)
        {
            if (CoopRuntime.GuestOnline && WorldEntry.IsWorldReady)
                MirrorManager.RecoverDebt(new Vector2(msg.X, msg.Y));
        }

        public static void Update(double now)
        {
            if (now < _next) return;
            _next = now + 0.25;
            if (CoopRuntime.IsHost)
            {
                foreach (var debt in Debts.Values)
                {
                    if (debt.Bat != null && debt.Bat.exists) continue;
                    var idx = (int)Add.Invoke(null, new object[] { "saltbat", debt.Origin, 0, -1, 1 });
                    if (idx < 0) continue;
                    debt.Bat = CharMgr.character[idx];
                    debt.Bat.origVec = debt.Origin;
                    if (CoopRuntime.Options.SmokeInput) CoopRuntime.Log.Event("shared_bat_spawn", new { idx });
                }
                return;
            }
            if (!CoopRuntime.GuestOnline || MapMgr.map?.layer == null) return;
            var p = GameStateManager.GetMainPlayer();
            var me = GameStateManager.GetMainCharacter();
            if (p == null || me == null || me.hp <= 0 || me.dyingFrame > 0) return;
            var origin = p.saltTiedUp > 0 ? p.saltOwnerVec : Vector2.Zero;
            if (_reported == origin) return;
            _reported = origin;
            // Same rule as MapMgr.CreateMonsters. Map enemies hold salt themselves.
            if (origin != Vector2.Zero)
                foreach (var seg in MapMgr.map.layer[19].seg)
                    if (seg.loc == origin) { origin = Vector2.Zero; break; }
            CoopRuntime.SendBat(new SaltBat(CoopRuntime.LocalPlayerId, origin.X, origin.Y, false));
        }
    }
}
