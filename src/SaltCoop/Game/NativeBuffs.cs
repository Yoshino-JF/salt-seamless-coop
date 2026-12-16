using System;
using HarmonyLib;
using ProjectTower.character;

namespace SaltCoop.Game
{
    internal static class NativeBuffs
    {
        public static readonly Action<CharBuffs, int, float> Set =
            AccessTools.MethodDelegate<Action<CharBuffs, int, float>>(AccessTools.Method(typeof(CharBuffs), "SetBuff", new[] { typeof(int), typeof(float) }));
        public static readonly Action<CharBuffs, bool> Cleanse =
            AccessTools.MethodDelegate<Action<CharBuffs, bool>>(AccessTools.Method(typeof(CharBuffs), "Cleanse", new[] { typeof(bool) }));
    }
}
