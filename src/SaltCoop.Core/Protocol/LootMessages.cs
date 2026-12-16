using System;

namespace SaltCoop.Core.Protocol
{
    /// <summary>
    /// Someone took a fixed item (a chest's, a sack's, a named enemy's): everyone else online gets the same items (design
    /// 5.6). A guest sends its own; the host relays them and sends its own as player 0.
    /// </summary>
    public sealed class ItemsTaken : IMessage, IEquatable<ItemsTaken>
    {
        public const int MaxItems = 16;

        public readonly byte FromPlayer;
        public readonly string Flag;
        public readonly string[] Items;

        public ItemsTaken(byte fromPlayer, string flag, string[] items)
        {
            FromPlayer = fromPlayer;
            Flag = flag;
            Items = items;
        }

        public bool Equals(ItemsTaken o) => o != null && FromPlayer == o.FromPlayer && Flag == o.Flag && WorldSnapshot.Seq(Items, o.Items);
        public override bool Equals(object o) => Equals(o as ItemsTaken);
        public override int GetHashCode() => FromPlayer ^ (Flag?.GetHashCode() ?? 0);
    }

    /// <summary>
    /// Host: a monster died. Every guest settles its own player's share of the death (design 5.6): in full on its mirror
    /// when the monster died near that player, salt and gold alone when it died far away.
    /// </summary>
    public sealed class KillShare : IMessage, IEquatable<KillShare>
    {
        public readonly ushort NetId;
        public readonly short MonsterIdx;
        public readonly bool Boss;

        public KillShare(ushort netId, short monsterIdx, bool boss)
        {
            NetId = netId;
            MonsterIdx = monsterIdx;
            Boss = boss;
        }

        public bool Equals(KillShare o) => o != null && NetId == o.NetId && MonsterIdx == o.MonsterIdx && Boss == o.Boss;
        public override bool Equals(object o) => Equals(o as KillShare);
        public override int GetHashCode() => NetId ^ MonsterIdx << 16;
    }

    public enum BossFightKind : byte { Start, Won, Wiped }

    /// <summary>
    /// Host: a boss fight started (someone entered the arena: everyone is pulled to where they stand, X and Y), was won,
    /// or was lost with everyone dead (design 5.4). Arena is the game's arena index, the same on every machine.
    /// </summary>
    public sealed class BossFight : IMessage, IEquatable<BossFight>
    {
        public readonly BossFightKind Kind;
        public readonly byte Arena;
        public readonly ushort BossNetId;
        public readonly float X, Y;
        public readonly bool UpsideDown, Airborne;

        public BossFight(BossFightKind kind, byte arena, ushort bossNetId, float x, float y, bool upsideDown = false, bool airborne = false)
        {
            UpsideDown = upsideDown;
            Airborne = airborne;
            Kind = kind;
            Arena = arena;
            BossNetId = bossNetId;
            X = x;
            Y = y;
        }

        public bool Equals(BossFight o) => o != null && Kind == o.Kind && Arena == o.Arena && BossNetId == o.BossNetId
            && X.Equals(o.X) && Y.Equals(o.Y) && UpsideDown == o.UpsideDown && Airborne == o.Airborne;
        public override bool Equals(object o) => Equals(o as BossFight);
        public override int GetHashCode() => (int)Kind ^ Arena << 8 ^ BossNetId << 16;
    }

    /// <summary>
    /// Guest: its player opened a monster hiding as a chest (a mimic). The guest's copy is only a mirror, so the host wakes
    /// its own, as opening it there would.
    /// </summary>
    public sealed class MimicOpened : IMessage, IEquatable<MimicOpened>
    {
        public readonly byte PlayerId;
        public readonly ushort NetId;

        public MimicOpened(byte playerId, ushort netId)
        {
            PlayerId = playerId;
            NetId = netId;
        }

        public bool Equals(MimicOpened o) => o != null && PlayerId == o.PlayerId && NetId == o.NetId;
        public override bool Equals(object o) => Equals(o as MimicOpened);
        public override int GetHashCode() => PlayerId * 65536 + NetId;
    }

    /// <summary>Guest: its player died in the boss fight; the host counts who is left (design 5.4).</summary>
    public sealed class BossDeath : IMessage, IEquatable<BossDeath>
    {
        public readonly byte PlayerId;

        public BossDeath(byte playerId) => PlayerId = playerId;

        public bool Equals(BossDeath o) => o != null && PlayerId == o.PlayerId;
        public override bool Equals(object o) => Equals(o as BossDeath);
        public override int GetHashCode() => PlayerId;
    }

    /// <summary>
    /// Host: a named enemy dropped what it carries. Guests drop the same pickup where it fell, so whoever is there can take
    /// it; the first to take it shares it as any fixed item.
    /// </summary>
    public sealed class FixedDrop : IMessage, IEquatable<FixedDrop>
    {
        public readonly string Flag;
        public readonly string[] Items;
        public readonly float X, Y;

        public FixedDrop(string flag, string[] items, float x, float y)
        {
            Flag = flag;
            Items = items;
            X = x;
            Y = y;
        }

        public bool Equals(FixedDrop o) => o != null && Flag == o.Flag && WorldSnapshot.Seq(Items, o.Items) && X.Equals(o.X) && Y.Equals(o.Y);
        public override bool Equals(object o) => Equals(o as FixedDrop);
        public override int GetHashCode() => (Flag?.GetHashCode() ?? 0) ^ X.GetHashCode();
    }
}
