using System;
using System.Globalization;
using System.Linq;

namespace SaltCoop.Core.World
{
    /// <summary>
    /// What eats at a monster (recon C3): fire, poison and the like take a monster's health on the host alone, and a
    /// guest's mirror runs none of it, so the guest saw the health go with nothing to show why. The host tells the guests
    /// which of the game's five harms is on a monster and how much each takes at a time; the guest shows that on its
    /// mirror (the glow or smoke, the numbers) without taking any health. It goes out as a sequence under a name no map
    /// sequence has, so games without this rule ignore it.
    /// </summary>
    public static class DebuffSignal
    {
        private const string Prefix = "coop:debuff:";

        /// <summary>The game's harms that take health over time, by its own numbers: sparks, fire, lightning, nature, poison.</summary>
        public const int Kinds = 5;

        /// <summary>The game counts these down eight times a second.</summary>
        public const float TickSeconds = 0.125f;

        /// <summary>What each harm takes at a time, to a tenth, so a state that barely moves keeps its name.</summary>
        public static string NameOf(ushort netId, float[] ticks) =>
            Prefix + netId + ":" + string.Join(",", ticks.Select(t => Math.Round(Math.Max(t, 0f), 1).ToString("0.#", CultureInfo.InvariantCulture)));

        public static bool TryRead(string name, out ushort netId, out float[] ticks)
        {
            netId = 0;
            ticks = null;
            if (name == null || !name.StartsWith(Prefix)) return false;
            var parts = name.Substring(Prefix.Length).Split(':');
            if (parts.Length != 2 || !ushort.TryParse(parts[0], out netId)) return false;
            var values = parts[1].Split(',');
            if (values.Length != Kinds) return false;
            var read = new float[Kinds];
            for (var i = 0; i < Kinds; i++)
                if (!float.TryParse(values[i], NumberStyles.Float, CultureInfo.InvariantCulture, out read[i]) || read[i] < 0f || float.IsNaN(read[i]) || float.IsInfinity(read[i])) return false;
            ticks = read;
            return true;
        }
    }
}
