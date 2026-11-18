using System;
using System.Collections.Generic;
using System.Linq;

namespace SaltCoop.Core.Protocol
{
    /// <summary>One sanctuary as the world records it: claiming creed, visit count and the four recruited NPC slots.</summary>
    public sealed class SanctuaryState : IMessage, IEquatable<SanctuaryState>
    {
        public const int PilgrimCount = 4;

        public readonly byte Index;
        public readonly int Creed;
        public readonly int VisitCount;
        public readonly int[] Pilgrim;

        public SanctuaryState(byte index, int creed, int visitCount, int[] pilgrim)
        {
            Index = index;
            Creed = creed;
            VisitCount = visitCount;
            Pilgrim = pilgrim;
        }

        public bool Equals(SanctuaryState o) => o != null && Index == o.Index && Creed == o.Creed && VisitCount == o.VisitCount
            && WorldSnapshot.Seq(Pilgrim, o.Pilgrim);
        public override bool Equals(object o) => Equals(o as SanctuaryState);
        public override int GetHashCode() => (Index << 20) ^ (Creed << 10) ^ VisitCount;
    }

    /// <summary>
    /// The host's world as a joining guest needs it: world flags, sanctuaries, the respawn point the guest starts from, the
    /// playthrough and NPC standing. Mode bits let the guest refuse a save whose map would not match.
    /// </summary>
    public sealed class WorldSnapshot : IMessage, IEquatable<WorldSnapshot>
    {
        public const int SanctuaryCount = 40, NpcCount = 32, MaxFlags = 8000;

        public readonly bool Enhanced;
        public readonly bool Randomized;
        public readonly int Playthrough;
        public readonly string[] Flags;
        public readonly SanctuaryState[] Sanctuaries;
        public readonly float RespawnX, RespawnY, SanctuaryRespawnX, SanctuaryRespawnY;
        public readonly int LastSanctuaryIdx;
        public readonly int[] NpcStanding;

        public WorldSnapshot(bool enhanced, bool randomized, int playthrough, string[] flags, SanctuaryState[] sanctuaries,
            float respawnX, float respawnY, float sanctuaryRespawnX, float sanctuaryRespawnY, int lastSanctuaryIdx, int[] npcStanding)
        {
            Enhanced = enhanced;
            Randomized = randomized;
            Playthrough = playthrough;
            Flags = flags;
            Sanctuaries = sanctuaries;
            RespawnX = respawnX;
            RespawnY = respawnY;
            SanctuaryRespawnX = sanctuaryRespawnX;
            SanctuaryRespawnY = sanctuaryRespawnY;
            LastSanctuaryIdx = lastSanctuaryIdx;
            NpcStanding = npcStanding;
        }

        public bool HasValidShape => Flags != null && Flags.Length <= MaxFlags && Sanctuaries?.Length == SanctuaryCount
            && Sanctuaries.All(s => s?.Pilgrim?.Length == SanctuaryState.PilgrimCount) && NpcStanding?.Length == NpcCount;

        /// <summary>The same world with other flags or sanctuaries.</summary>
        public WorldSnapshot With(string[] flags = null, SanctuaryState[] sanctuaries = null) =>
            new WorldSnapshot(Enhanced, Randomized, Playthrough, flags ?? Flags, sanctuaries ?? Sanctuaries, RespawnX, RespawnY,
                SanctuaryRespawnX, SanctuaryRespawnY, LastSanctuaryIdx, NpcStanding);

        internal static bool Seq<T>(IEnumerable<T> a, IEnumerable<T> b) => a == null ? b == null : b != null && a.SequenceEqual(b);

        public bool Equals(WorldSnapshot o) => o != null && Enhanced == o.Enhanced && Randomized == o.Randomized
            && Playthrough == o.Playthrough && Seq(Flags, o.Flags) && Seq(Sanctuaries, o.Sanctuaries)
            && RespawnX == o.RespawnX && RespawnY == o.RespawnY && SanctuaryRespawnX == o.SanctuaryRespawnX
            && SanctuaryRespawnY == o.SanctuaryRespawnY && LastSanctuaryIdx == o.LastSanctuaryIdx && Seq(NpcStanding, o.NpcStanding);
        public override bool Equals(object o) => Equals(o as WorldSnapshot);
        public override int GetHashCode() => Playthrough ^ (Flags?.Length ?? 0) << 8;
    }

    /// <summary>World flags someone added. A guest sends its own; the host relays them and sends its own as player 0.</summary>
    public sealed class WorldFlags : IMessage, IEquatable<WorldFlags>
    {
        public readonly byte FromPlayer;
        public readonly string[] Flags;

        public WorldFlags(byte fromPlayer, string[] flags)
        {
            FromPlayer = fromPlayer;
            Flags = flags;
        }

        public bool Equals(WorldFlags o) => o != null && FromPlayer == o.FromPlayer && WorldSnapshot.Seq(Flags, o.Flags);
        public override bool Equals(object o) => Equals(o as WorldFlags);
        public override int GetHashCode() => FromPlayer ^ (Flags?.Length ?? 0) << 8;
    }

    /// <summary>
    /// Test builds: world flags someone took back, so that a door, switch or chest can be tried again. Every side drops
    /// them and puts what they opened back as it was.
    /// </summary>
    public sealed class WorldFlagsReset : IMessage, IEquatable<WorldFlagsReset>
    {
        public readonly byte FromPlayer;
        public readonly string[] Flags;

        public WorldFlagsReset(byte fromPlayer, string[] flags)
        {
            FromPlayer = fromPlayer;
            Flags = flags;
        }

        public bool Equals(WorldFlagsReset o) => o != null && FromPlayer == o.FromPlayer && WorldSnapshot.Seq(Flags, o.Flags);
        public override bool Equals(object o) => Equals(o as WorldFlagsReset);
        public override int GetHashCode() => FromPlayer ^ (Flags?.Length ?? 0) << 8;
    }

    /// <summary>A map sequence (door, platform, gate) someone set moving, so that others can play the same animation.</summary>
    public sealed class SequenceFired : IMessage, IEquatable<SequenceFired>
    {
        public readonly byte FromPlayer;
        public readonly string Name;

        public SequenceFired(byte fromPlayer, string name)
        {
            FromPlayer = fromPlayer;
            Name = name;
        }

        public bool Equals(SequenceFired o) => o != null && FromPlayer == o.FromPlayer && Name == o.Name;
        public override bool Equals(object o) => Equals(o as SequenceFired);
        public override int GetHashCode() => FromPlayer ^ (Name ?? "").GetHashCode();
    }

    /// <summary>The host's movement runes (bit i = runes[i]) and key item names, lent to guests while they are online.</summary>
    public sealed class HostAbilities : IMessage, IEquatable<HostAbilities>
    {
        public const int MaxKeys = 256;

        public readonly byte RunesMask;
        public readonly string[] Keys;

        public HostAbilities(byte runesMask, string[] keys)
        {
            RunesMask = runesMask;
            Keys = keys;
        }

        public bool Equals(HostAbilities o) => o != null && RunesMask == o.RunesMask && WorldSnapshot.Seq(Keys, o.Keys);
        public override bool Equals(object o) => Equals(o as HostAbilities);
        public override int GetHashCode() => RunesMask ^ (Keys?.Length ?? 0) << 8;
    }

    /// <summary>A guest rested or respawned at a sanctuary; the host refreshes monsters except near the other players.</summary>
    public sealed class RefreshRequest : IMessage, IEquatable<RefreshRequest>
    {
        public readonly byte PlayerId;

        public RefreshRequest(byte playerId)
        {
            PlayerId = playerId;
        }

        public bool Equals(RefreshRequest o) => o != null && PlayerId == o.PlayerId;
        public override bool Equals(object o) => Equals(o as RefreshRequest);
        public override int GetHashCode() => PlayerId;
    }

    /// <summary>
    /// Host -> guest: one sanctuary NPC (a recruited guard such as a sellsword) while it fights on the host. Sanctuary
    /// characters are each machine's own, not mirrors; a guest's copy of this one (same sanctuary and slot) plays these
    /// poses, or the guest would see the host's guard stand still while the monsters it kills fall down.
    /// </summary>
    public sealed class GuardState : IEquatable<GuardState>
    {
        public readonly short Sanctuary;
        public readonly byte Slot;
        public readonly short MonsterIdx;
        public readonly float X, Y;
        public readonly sbyte Face;
        public readonly byte State;
        /// <summary>The guard's AI job and attack type: the game picks some poses by them (a guard back on duty, job 4 and
        /// attack type 44, idles and runs with its weapon away), so the guest's copy needs the host's to play the same pose.</summary>
        public readonly byte Job, AttackType;
        public readonly short AnimIdx;
        public readonly byte AnimKey;
        public readonly float AnimFrame;

        public GuardState(short sanctuary, byte slot, short monsterIdx, float x, float y, sbyte face, byte state, byte job, byte attackType, short animIdx,
            byte animKey, float animFrame)
        {
            Sanctuary = sanctuary;
            Slot = slot;
            MonsterIdx = monsterIdx;
            X = x;
            Y = y;
            Face = face;
            State = state;
            Job = job;
            AttackType = attackType;
            AnimIdx = animIdx;
            AnimKey = animKey;
            AnimFrame = animFrame;
        }

        public bool Equals(GuardState o) => o != null && Sanctuary == o.Sanctuary && Slot == o.Slot && MonsterIdx == o.MonsterIdx
            && X.Equals(o.X) && Y.Equals(o.Y) && Face == o.Face && State == o.State && Job == o.Job && AttackType == o.AttackType && AnimIdx == o.AnimIdx && AnimKey == o.AnimKey
            && AnimFrame.Equals(o.AnimFrame);
        public override bool Equals(object o) => Equals(o as GuardState);
        public override int GetHashCode() => Sanctuary * 16 + Slot;
    }

    /// <summary>Host -> guest, unreliable, with the monster snapshots: the sanctuary NPCs fighting right now.</summary>
    public sealed class GuardStates : IMessage, IEquatable<GuardStates>
    {
        public const int MaxPerPacket = 8;
        public readonly uint Sequence;
        public readonly GuardState[] Guards;

        public GuardStates(uint sequence, GuardState[] guards)
        {
            Sequence = sequence;
            Guards = guards;
        }

        public bool Equals(GuardStates o) => o != null && Sequence == o.Sequence && Guards.SequenceEqual(o.Guards);
        public override bool Equals(object o) => Equals(o as GuardStates);
        public override int GetHashCode() => (int)Sequence;
    }
}
