using System;
using System.Linq;

namespace SaltCoop.Core.Protocol
{
    public enum RejectReason : byte
    {
        ProtocolMismatch,
        ModVersionMismatch,
        GameVersionMismatch,
        WrongPassword,
        RoomFull,
        WorldNotReady,
        TestModeMismatch,
        /// <summary>The host is in a boss fight: whoever joins waits until it is over (design 5.1).</summary>
        BossFightInProgress,
    }

    public interface IMessage { }

    public sealed class Hello : IMessage, IEquatable<Hello>
    {
        public readonly ushort ProtocolVersion;
        public readonly string ModVersion;
        public readonly string GameFingerprint;
        public readonly string PasswordHash;
        public readonly string Name;

        /// <summary>Distinguishes a retried Hello from a restarted game behind the same stable Steam ID.</summary>
        public readonly uint Nonce;

        /// <summary>The guest runs a test profile (dev-*, smoke-*): it may only join a host that runs one too.</summary>
        public readonly bool TestMode;

        public Hello(ushort protocolVersion, string modVersion, string gameFingerprint, string passwordHash, string name, uint nonce,
            bool testMode = false)
        {
            TestMode = testMode;
            ProtocolVersion = protocolVersion;
            ModVersion = modVersion;
            GameFingerprint = gameFingerprint;
            PasswordHash = passwordHash;
            Name = name;
            Nonce = nonce;
        }

        public bool Equals(Hello o) => o != null && ProtocolVersion == o.ProtocolVersion && ModVersion == o.ModVersion
            && GameFingerprint == o.GameFingerprint && PasswordHash == o.PasswordHash && Name == o.Name && Nonce == o.Nonce
            && TestMode == o.TestMode;
        public override bool Equals(object o) => Equals(o as Hello);
        public override int GetHashCode() => ProtocolVersion ^ (Name ?? "").GetHashCode();
    }

    public sealed class Welcome : IMessage, IEquatable<Welcome>
    {
        public readonly byte PlayerId;
        public readonly byte MaxPlayers;
        /// <summary>How long, in seconds, a guest waits for a silent host before giving the session up: the host's
        /// setting, which decides for everyone (design 5.10).</summary>
        public readonly byte HostWaitSeconds;

        public Welcome(byte playerId, byte maxPlayers, byte hostWaitSeconds)
        {
            PlayerId = playerId;
            MaxPlayers = maxPlayers;
            HostWaitSeconds = hostWaitSeconds;
        }

        public bool Equals(Welcome o) => o != null && PlayerId == o.PlayerId && MaxPlayers == o.MaxPlayers && HostWaitSeconds == o.HostWaitSeconds;
        public override bool Equals(object o) => Equals(o as Welcome);
        public override int GetHashCode() => (PlayerId << 8) | MaxPlayers;
    }

    public sealed class Reject : IMessage, IEquatable<Reject>
    {
        public readonly RejectReason Reason;

        public Reject(RejectReason reason) { Reason = reason; }

        public bool Equals(Reject o) => o != null && Reason == o.Reason;
        public override bool Equals(object o) => Equals(o as Reject);
        public override int GetHashCode() => (int)Reason;
    }

    public sealed class Heartbeat : IMessage, IEquatable<Heartbeat>
    {
        public readonly uint Sequence;

        public Heartbeat(uint sequence) { Sequence = sequence; }

        public bool Equals(Heartbeat o) => o != null && Sequence == o.Sequence;
        public override bool Equals(object o) => Equals(o as Heartbeat);
        public override int GetHashCode() => (int)Sequence;
    }

    public sealed class PlayerState : IMessage, IEquatable<PlayerState>
    {
        public readonly byte PlayerId;
        public readonly uint Sequence;
        public readonly float X, Y, VelX, VelY;
        public readonly sbyte Face;
        public readonly int State;
        public readonly string AnimName;
        public readonly float AnimFrame;
        public readonly int AnimKey;
        public readonly float Hp;
        public readonly bool UpsideDown;

        /// <summary>
        /// The moving platform (lift, boat) the player stands on, or -1, and where on it: platforms run on each machine
        /// on their own, so a puppet is placed on the local platform rather than at the owner's world position.
        /// </summary>
        public readonly short Platform;
        public readonly float RelX, RelY;

        public PlayerState(byte playerId, uint sequence, float x, float y, float velX, float velY, sbyte face, int state,
            string animName, float animFrame, int animKey, float hp, short platform = -1, float relX = 0f, float relY = 0f, bool upsideDown = false)
        {
            UpsideDown = upsideDown;
            Platform = platform;
            RelX = relX;
            RelY = relY;
            PlayerId = playerId;
            Sequence = sequence;
            X = x;
            Y = y;
            VelX = velX;
            VelY = velY;
            Face = face;
            State = state;
            AnimName = animName;
            AnimFrame = animFrame;
            AnimKey = animKey;
            Hp = hp;
        }

        public bool Equals(PlayerState o) => o != null && PlayerId == o.PlayerId && Sequence == o.Sequence
            && X.Equals(o.X) && Y.Equals(o.Y) && VelX.Equals(o.VelX) && VelY.Equals(o.VelY) && Face == o.Face && State == o.State
            && AnimName == o.AnimName && AnimFrame.Equals(o.AnimFrame) && AnimKey == o.AnimKey && Hp.Equals(o.Hp)
            && Platform == o.Platform && RelX.Equals(o.RelX) && RelY.Equals(o.RelY) && UpsideDown == o.UpsideDown;
        public override bool Equals(object o) => Equals(o as PlayerState);
        public override int GetHashCode() => (PlayerId << 24) ^ (int)Sequence;
    }

    public sealed class PlayerJoined : IMessage, IEquatable<PlayerJoined>
    {
        public readonly byte PlayerId;
        public readonly string Name;

        public PlayerJoined(byte playerId, string name)
        {
            PlayerId = playerId;
            Name = name;
        }

        public bool Equals(PlayerJoined o) => o != null && PlayerId == o.PlayerId && Name == o.Name;
        public override bool Equals(object o) => Equals(o as PlayerJoined);
        public override int GetHashCode() => PlayerId;
    }

    public sealed class PlayerLeft : IMessage, IEquatable<PlayerLeft>
    {
        public readonly byte PlayerId;

        public PlayerLeft(byte playerId) { PlayerId = playerId; }

        public bool Equals(PlayerLeft o) => o != null && PlayerId == o.PlayerId;
        public override bool Equals(object o) => Equals(o as PlayerLeft);
        public override int GetHashCode() => PlayerId;
    }

    /// <summary>
    /// Host -> a guest it has let go for silence (frozen, or cut off for longer than the host waits) that sends again:
    /// "you are no longer in the session". The guest saves, goes back to the title and joins anew.
    /// </summary>
    public sealed class Dropped : IMessage, IEquatable<Dropped>
    {
        public bool Equals(Dropped o) => o != null;
        public override bool Equals(object o) => o is Dropped;
        public override int GetHashCode() => 11;
    }

    /// <summary>
    /// A player is talking with a story NPC (the index of its dialog), or with none (-1). Guest -> host: its own; host
    /// -> guests: everyone's. Host -> a guest about itself with -1 while it talks: the NPC was another's, the dialog is
    /// to be closed.
    /// </summary>
    public sealed class NpcTalk : IMessage, IEquatable<NpcTalk>
    {
        public readonly byte PlayerId;
        public readonly short Dialog;

        public NpcTalk(byte playerId, short dialog)
        {
            PlayerId = playerId;
            Dialog = dialog;
        }

        public bool Equals(NpcTalk o) => o != null && PlayerId == o.PlayerId && Dialog == o.Dialog;
        public override bool Equals(object o) => Equals(o as NpcTalk);
        public override int GetHashCode() => PlayerId * 65537 + Dialog;
        public override string ToString() => "NpcTalk(" + PlayerId + ", " + Dialog + ")";
    }

    public sealed class Bye : IMessage, IEquatable<Bye>
    {
        public bool Equals(Bye o) => o != null;
        public override bool Equals(object o) => o is Bye;
        public override int GetHashCode() => 7;
    }

    /// <summary>How a player looks: appearance and equipped catalog indices. Sent when it changes and every few seconds.</summary>
    public sealed class PlayerLook : IMessage, IEquatable<PlayerLook>
    {
        public const int AppearanceCount = 7, ArmorCount = 4, LoadoutCount = 6, TwoHandedCount = 2;

        public readonly byte PlayerId;
        public readonly uint Version;

        /// <summary>skinIdx, skinClass, hair, hairColor, beard, beardColor, eyeColor.</summary>
        public readonly short[] Appearance;

        /// <summary>Catalog indices of helm, armor, gloves and boots; -1 for nothing.</summary>
        public readonly short[] Armor;

        /// <summary>loadout[l, s] catalog index at [l * 3 + s], keeping the off-hand +128 encoding.</summary>
        public readonly short[] LoadoutIdx;
        public readonly sbyte[] LoadoutCategory;
        public readonly byte ActiveLoadout;
        public readonly bool[] TwoHanded;
        public readonly byte SelectedUseRow;

        /// <summary>Catalog index of the consumable drawn in hand, or -1.</summary>
        public readonly short HeldConsumable;

        public PlayerLook(byte playerId, uint version, short[] appearance, short[] armor, short[] loadoutIdx, sbyte[] loadoutCategory,
            byte activeLoadout, bool[] twoHanded, byte selectedUseRow, short heldConsumable)
        {
            PlayerId = playerId;
            Version = version;
            Appearance = appearance;
            Armor = armor;
            LoadoutIdx = loadoutIdx;
            LoadoutCategory = loadoutCategory;
            ActiveLoadout = activeLoadout;
            TwoHanded = twoHanded;
            SelectedUseRow = selectedUseRow;
            HeldConsumable = heldConsumable;
        }

        public bool HasValidShape => Appearance?.Length == AppearanceCount && Armor?.Length == ArmorCount
            && LoadoutIdx?.Length == LoadoutCount && LoadoutCategory?.Length == LoadoutCount && TwoHanded?.Length == TwoHandedCount;

        /// <summary>Same look regardless of player and version; used to decide whether to send.</summary>
        public bool SameLookAs(PlayerLook o) => o != null && Seq(Appearance, o.Appearance) && Seq(Armor, o.Armor)
            && Seq(LoadoutIdx, o.LoadoutIdx) && Seq(LoadoutCategory, o.LoadoutCategory) && ActiveLoadout == o.ActiveLoadout
            && Seq(TwoHanded, o.TwoHanded) && SelectedUseRow == o.SelectedUseRow && HeldConsumable == o.HeldConsumable;

        private static bool Seq<T>(T[] a, T[] b) => a == null ? b == null : b != null && a.SequenceEqual(b);

        public bool Equals(PlayerLook o) => o != null && PlayerId == o.PlayerId && Version == o.Version && SameLookAs(o);
        public override bool Equals(object o) => Equals(o as PlayerLook);
        public override int GetHashCode() => (PlayerId << 24) ^ (int)Version;
    }

    /// <summary>One host-owned monster as the host sees it this tick.</summary>
    public sealed class MonsterState : IEquatable<MonsterState>
    {
        /// <summary>FlagHolding: the monster holds a player in a grab; TargetPlayer then names that player.</summary>
        public const byte FlagBlock = 1, FlagAggro = 2, FlagDying = 4, FlagHolding = 8;

        /// <summary>
        /// What decides on the host how much a guest's blow takes, that a mirror cannot know by itself (2026-11-13: a guest
        /// showed kills the host never saw). FlagInvincible: another monster's ward, no blow takes anything. FlagBloodied:
        /// the monster's defense is gone. FlagParrying: it parries the next blow. FlagSoftened: the host divides blows on it
        /// by the fight's toughness (a boss's body part).
        /// </summary>
        public const byte FlagInvincible = 16, FlagBloodied = 32, FlagParrying = 64, FlagSoftened = 128;
        public const byte NoPlayer = 255;

        public readonly ushort NetId;
        public readonly short MonsterIdx;
        public readonly float X, Y, VelX, VelY;
        public readonly sbyte Face;
        public readonly byte State;
        public readonly short AnimIdx;
        public readonly byte AnimKey;
        public readonly float AnimFrame;
        public readonly float Hp, MaxHp;
        public readonly byte Flags;
        public readonly byte TargetPlayer;

        /// <summary>Seconds left before a creature has risen out of the ground, in steps of 1/SpawninScale; 0 once it is out.</summary>
        public readonly byte Spawnin;
        public const float SpawninScale = 50f;

        public MonsterState(ushort netId, short monsterIdx, float x, float y, float velX, float velY, sbyte face, byte state,
            short animIdx, byte animKey, float animFrame, float hp, float maxHp, byte flags, byte targetPlayer, byte spawnin = 0)
        {
            Spawnin = spawnin;
            NetId = netId;
            MonsterIdx = monsterIdx;
            X = x;
            Y = y;
            VelX = velX;
            VelY = velY;
            Face = face;
            State = state;
            AnimIdx = animIdx;
            AnimKey = animKey;
            AnimFrame = animFrame;
            Hp = hp;
            MaxHp = maxHp;
            Flags = flags;
            TargetPlayer = targetPlayer;
        }

        public bool Equals(MonsterState o) => o != null && NetId == o.NetId && MonsterIdx == o.MonsterIdx && X.Equals(o.X)
            && Y.Equals(o.Y) && VelX.Equals(o.VelX) && VelY.Equals(o.VelY) && Face == o.Face && State == o.State
            && AnimIdx == o.AnimIdx && AnimKey == o.AnimKey && AnimFrame.Equals(o.AnimFrame) && Hp.Equals(o.Hp)
            && MaxHp.Equals(o.MaxHp) && Flags == o.Flags && TargetPlayer == o.TargetPlayer && Spawnin == o.Spawnin;
        public override bool Equals(object o) => Equals(o as MonsterState);
        public override int GetHashCode() => NetId;
    }

    public sealed class MonsterStates : IMessage, IEquatable<MonsterStates>
    {
        /// <summary>Keeps one packet under 1100 bytes, below the 1200-byte limit of Steam unreliable sends.</summary>
        public const int MaxPerPacket = 24;

        public readonly uint Sequence;
        public readonly MonsterState[] Monsters;

        public MonsterStates(uint sequence, MonsterState[] monsters)
        {
            Sequence = sequence;
            Monsters = monsters;
        }

        public bool Equals(MonsterStates o) => o != null && Sequence == o.Sequence
            && (Monsters == null ? o.Monsters == null : o.Monsters != null && Monsters.SequenceEqual(o.Monsters));
        public override bool Equals(object o) => Equals(o as MonsterStates);
        public override int GetHashCode() => (int)Sequence;
    }

    public enum GoneReason : byte { OutOfRange, Removed, Died }

    public sealed class MonsterGone : IMessage, IEquatable<MonsterGone>
    {
        public readonly ushort NetId;
        public readonly GoneReason Reason;

        /// <summary>
        /// The sequence of the last MonsterStates packet sent to this guest before the monster was gone. States travel
        /// unreliably and may be read after this message; any with this sequence or an older one are out of date.
        /// </summary>
        public readonly uint LastSequence;

        public MonsterGone(ushort netId, GoneReason reason, uint lastSequence = 0)
        {
            NetId = netId;
            Reason = reason;
            LastSequence = lastSequence;
        }

        public bool Equals(MonsterGone o) => o != null && NetId == o.NetId && Reason == o.Reason && LastSequence == o.LastSequence;
        public override bool Equals(object o) => Equals(o as MonsterGone);
        public override int GetHashCode() => (NetId << 8) | (int)Reason;
    }

    /// <summary>A guest attack hit a monster on the guest screen; the host applies it.</summary>
    public sealed class HitReport : IMessage, IEquatable<HitReport>
    {
        public const int DamageCount = 10;

        public readonly byte AttackerId;
        public readonly ushort NetId;
        public readonly float[] Damage;
        public readonly float Poise;
        public readonly sbyte Face;
        public readonly float BigHit;
        public readonly byte Block;
        public readonly short ParticleType;
        public readonly int ParticleFlags;
        public readonly float X, Y;

        /// <summary>
        /// The sign of the particle's vertical direction. A melee swing's particle carries its attacker's facing there,
        /// and the game reads it to tell which side the blow came from (a shield only stops a blow from the front).
        /// </summary>
        public readonly sbyte FaceY;

        public HitReport(byte attackerId, ushort netId, float[] damage, float poise, sbyte face, float bigHit, byte block,
            short particleType, int particleFlags, float x, float y, sbyte faceY = 0)
        {
            FaceY = faceY;
            AttackerId = attackerId;
            NetId = netId;
            Damage = damage;
            Poise = poise;
            Face = face;
            BigHit = bigHit;
            Block = block;
            ParticleType = particleType;
            ParticleFlags = particleFlags;
            X = x;
            Y = y;
        }

        /// <summary>
        /// Not a blow: what a guest's thorns do to the monster that struck it (recon C2). It travels as a report with no
        /// particle, which a game that does not know thorns refuses as a bad value.
        /// </summary>
        public const short ThornsParticle = -1;

        public bool IsThorns => ParticleType == ThornsParticle;

        /// <summary>Thorns of one kind of damage (the kind of the blow that was struck); a kind the game has not carries nothing.</summary>
        public static HitReport Thorns(byte attackerId, ushort netId, int kind, float amount, float x, float y)
        {
            float[] damage = null;
            if (kind >= 0 && kind < DamageCount)
            {
                damage = new float[DamageCount];
                damage[kind] = amount;
            }
            return new HitReport(attackerId, netId, damage, 0f, 0, 0f, 0, ThornsParticle, 0, x, y);
        }

        public bool Equals(HitReport o) => o != null && AttackerId == o.AttackerId && NetId == o.NetId
            && (Damage == null ? o.Damage == null : o.Damage != null && Damage.SequenceEqual(o.Damage)) && Poise.Equals(o.Poise)
            && Face == o.Face && BigHit.Equals(o.BigHit) && Block == o.Block && ParticleType == o.ParticleType
            && ParticleFlags == o.ParticleFlags && X.Equals(o.X) && Y.Equals(o.Y) && FaceY == o.FaceY;
        public override bool Equals(object o) => Equals(o as HitReport);
        public override int GetHashCode() => (AttackerId << 16) ^ NetId;
    }

    /// <summary>Test builds: a player asks the host to spawn a monster next to that player (number-pad keys).</summary>
    public sealed class SpawnRequest : IMessage, IEquatable<SpawnRequest>
    {
        public readonly byte PlayerId;
        public readonly string Monster;

        public SpawnRequest(byte playerId, string monster)
        {
            PlayerId = playerId;
            Monster = monster;
        }

        public bool Equals(SpawnRequest o) => o != null && PlayerId == o.PlayerId && Monster == o.Monster;
        public override bool Equals(object o) => Equals(o as SpawnRequest);
        public override int GetHashCode() => PlayerId ^ (Monster ?? "").GetHashCode();
    }

    /// <summary>A guest started (or finished) an execution of a host monster: riposte or stomp.</summary>
    public sealed class ExecutionReport : IMessage, IEquatable<ExecutionReport>
    {
        public readonly byte PlayerId;
        public readonly ushort NetId;
        public readonly bool Start;

        /// <summary>An ending execution that kills outright (a stomp on a downed monster), not with the usual release blow.</summary>
        public readonly bool Kill;

        public ExecutionReport(byte playerId, ushort netId, bool start, bool kill = false)
        {
            PlayerId = playerId;
            NetId = netId;
            Start = start;
            Kill = kill;
        }

        public bool Equals(ExecutionReport o) => o != null && PlayerId == o.PlayerId && NetId == o.NetId && Start == o.Start && Kill == o.Kill;
        public override bool Equals(object o) => Equals(o as ExecutionReport);
        public override int GetHashCode() => (PlayerId << 17) ^ (NetId << 1) ^ (Start ? 1 : 0);
    }

    /// <summary>A guest parried a monster attack; the host staggers the monster.</summary>
    public sealed class ParryReport : IMessage, IEquatable<ParryReport>
    {
        public readonly byte PlayerId;
        public readonly ushort NetId;

        public ParryReport(byte playerId, ushort netId)
        {
            PlayerId = playerId;
            NetId = netId;
        }

        public bool Equals(ParryReport o) => o != null && PlayerId == o.PlayerId && NetId == o.NetId;
        public override bool Equals(object o) => Equals(o as ParryReport);
        public override int GetHashCode() => (PlayerId << 16) ^ NetId;
    }
}
