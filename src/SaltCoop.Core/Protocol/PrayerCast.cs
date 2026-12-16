namespace SaltCoop.Core.Protocol
{
    /// <summary>One completed cast. Only the caster supplies scaling, never a target, buff index or HP delta.</summary>
    public readonly struct PrayerCast : IMessage
    {
        public readonly byte FromPlayer;
        public readonly byte Prayer;
        public readonly float X, Y, Scale;

        public PrayerCast(byte fromPlayer, byte prayer, float x, float y, float scale)
        {
            FromPlayer = fromPlayer;
            Prayer = prayer;
            X = x;
            Y = y;
            Scale = scale;
        }

        public static bool Shared(int id) => id == 4 || id == 5 || id == 6 || id == 21 || (id >= 33 && id <= 37);

        public bool Valid => FromPlayer < 4 && Shared(Prayer) && Scale > 0f && Scale <= 10f
            && !float.IsNaN(X) && !float.IsInfinity(X) && !float.IsNaN(Y) && !float.IsInfinity(Y);

        public bool InRange(float x, float y) => (X - x) * (X - x) + (Y - y) * (Y - y) < 300f * 300f;

        // HealAura.CastPrayer uses the partner's sanctuary HP in Enhanced and smaller fixed heals in Classic.
        public (float heal, float wound) Recovery(bool enhanced, float maxHp)
        {
            switch (Prayer)
            {
                case 4: return ((enhanced ? maxHp * 0.25f + 50f : 50f) * Scale, 5f * Scale);
                case 5: return ((enhanced ? maxHp * 0.30f + 75f : 100f) * Scale, 10f * Scale);
                case 6: return ((enhanced ? maxHp * 0.40f + 100f : 150f) * Scale, (enhanced ? 15f : 50f) * Scale);
                case 33: return (0f, 50f * Scale);
                default: return (0f, 0f);
            }
        }
    }
}
