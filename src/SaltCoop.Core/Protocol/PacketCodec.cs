using System;
using System.IO;
using System.Text;

namespace SaltCoop.Core.Protocol
{
    /// <summary>Wire format: magic bytes, type byte, then little-endian fields. Strings are UTF-8 with a ushort length.</summary>
    public static class PacketCodec
    {
        public const ushort ProtocolVersion = 21;

        private const byte Magic0 = 0x53;
        private const byte Magic1 = 0x43;
        private const int MaxStringBytes = 256;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        private enum PacketType : byte
        {
            Hello = 1, Welcome = 2, Reject = 3, Heartbeat = 4, PlayerState = 5, PlayerJoined = 6, PlayerLeft = 7, Bye = 8,
            PlayerLook = 9, MonsterStates = 10, MonsterGone = 11, HitReport = 12, ParryReport = 13, ExecutionReport = 14, SpawnRequest = 15,
            WorldSnapshot = 16, SanctuaryState = 17, WorldFlags = 18, SequenceFired = 19, HostAbilities = 20, RefreshRequest = 21, WorldFlagsReset = 22,
            ItemsTaken = 23, FixedDrop = 24, KillShare = 25, BossFight = 26, BossDeath = 27, MimicOpened = 28, GuardStates = 29, Dropped = 30, NpcTalk = 31,
            PrayerCast = 32, BossRescue = 33, ShotVisual = 34, SaltBat = 35, Duel = 36,
        }

        public static byte[] Encode(IMessage m)
        {
            using (var ms = new MemoryStream(64))
            using (var w = new BinaryWriter(ms))
            {
                w.Write(Magic0);
                w.Write(Magic1);
                switch (m)
                {
                    case Hello x:
                        w.Write((byte)PacketType.Hello);
                        w.Write(x.ProtocolVersion);
                        WriteString(w, x.ModVersion);
                        WriteString(w, x.GameFingerprint);
                        WriteString(w, x.PasswordHash);
                        WriteString(w, x.Name);
                        w.Write(x.Nonce);
                        w.Write(x.TestMode);
                        break;
                    case Welcome x:
                        w.Write((byte)PacketType.Welcome);
                        w.Write(x.PlayerId);
                        w.Write(x.MaxPlayers);
                        w.Write(x.HostWaitSeconds);
                        break;
                    case Reject x:
                        w.Write((byte)PacketType.Reject);
                        w.Write((byte)x.Reason);
                        break;
                    case Heartbeat x:
                        w.Write((byte)PacketType.Heartbeat);
                        w.Write(x.Sequence);
                        break;
                    case PlayerState x:
                        w.Write((byte)PacketType.PlayerState);
                        w.Write(x.PlayerId);
                        w.Write(x.Sequence);
                        w.Write(x.X);
                        w.Write(x.Y);
                        w.Write(x.VelX);
                        w.Write(x.VelY);
                        w.Write(x.Face);
                        w.Write(x.State);
                        WriteString(w, x.AnimName);
                        w.Write(x.AnimFrame);
                        w.Write(x.AnimKey);
                        w.Write(x.Hp);
                        w.Write(x.Platform);
                        w.Write(x.RelX);
                        w.Write(x.RelY);
                        w.Write(x.UpsideDown);
                        break;
                    case PlayerJoined x:
                        w.Write((byte)PacketType.PlayerJoined);
                        w.Write(x.PlayerId);
                        WriteString(w, x.Name);
                        break;
                    case PlayerLeft x:
                        w.Write((byte)PacketType.PlayerLeft);
                        w.Write(x.PlayerId);
                        break;
                    case Dropped _:
                        w.Write((byte)PacketType.Dropped);
                        break;
                    case Bye _:
                        w.Write((byte)PacketType.Bye);
                        break;
                    case PlayerLook x:
                        if (!x.HasValidShape) throw new ArgumentException("PlayerLook arrays have the wrong length");
                        w.Write((byte)PacketType.PlayerLook);
                        w.Write(x.PlayerId);
                        w.Write(x.Version);
                        foreach (var v in x.Appearance) w.Write(v);
                        foreach (var v in x.Armor) w.Write(v);
                        foreach (var v in x.LoadoutIdx) w.Write(v);
                        foreach (var v in x.LoadoutCategory) w.Write(v);
                        w.Write(x.ActiveLoadout);
                        foreach (var v in x.TwoHanded) w.Write(v);
                        w.Write(x.SelectedUseRow);
                        w.Write(x.HeldConsumable);
                        break;
                    case MonsterStates x:
                        if (x.Monsters == null || x.Monsters.Length > MonsterStates.MaxPerPacket)
                            throw new ArgumentException("MonsterStates must hold at most " + MonsterStates.MaxPerPacket + " monsters");
                        w.Write((byte)PacketType.MonsterStates);
                        w.Write(x.Sequence);
                        w.Write((byte)x.Monsters.Length);
                        foreach (var s in x.Monsters) WriteMonster(w, s);
                        break;
                    case GuardStates x:
                        if (x.Guards == null || x.Guards.Length > GuardStates.MaxPerPacket)
                            throw new ArgumentException("GuardStates must hold at most " + GuardStates.MaxPerPacket + " guards");
                        w.Write((byte)PacketType.GuardStates);
                        w.Write(x.Sequence);
                        w.Write((byte)x.Guards.Length);
                        foreach (var g in x.Guards)
                        {
                            w.Write(g.Sanctuary);
                            w.Write(g.Slot);
                            w.Write(g.MonsterIdx);
                            w.Write(g.X);
                            w.Write(g.Y);
                            w.Write(g.Face);
                            w.Write(g.State);
                            w.Write(g.Job);
                            w.Write(g.AttackType);
                            w.Write(g.AnimIdx);
                            w.Write(g.AnimKey);
                            w.Write(g.AnimFrame);
                        }
                        break;
                    case MonsterGone x:
                        w.Write((byte)PacketType.MonsterGone);
                        w.Write(x.NetId);
                        w.Write((byte)x.Reason);
                        w.Write(x.LastSequence);
                        break;
                    case HitReport x:
                        if (x.Damage?.Length != HitReport.DamageCount) throw new ArgumentException("HitReport needs 10 damage values");
                        w.Write((byte)PacketType.HitReport);
                        w.Write(x.AttackerId);
                        w.Write(x.NetId);
                        foreach (var v in x.Damage) w.Write(v);
                        w.Write(x.Poise);
                        w.Write(x.Face);
                        w.Write(x.BigHit);
                        w.Write(x.Block);
                        w.Write(x.ParticleType);
                        w.Write(x.ParticleFlags);
                        w.Write(x.X);
                        w.Write(x.Y);
                        w.Write(x.FaceY);
                        break;
                    case ParryReport x:
                        w.Write((byte)PacketType.ParryReport);
                        w.Write(x.PlayerId);
                        w.Write(x.NetId);
                        break;
                    case SpawnRequest x:
                        w.Write((byte)PacketType.SpawnRequest);
                        w.Write(x.PlayerId);
                        WriteString(w, x.Monster);
                        break;
                    case ExecutionReport x:
                        w.Write((byte)PacketType.ExecutionReport);
                        w.Write(x.PlayerId);
                        w.Write(x.NetId);
                        w.Write(x.Start);
                        w.Write(x.Kill);
                        break;
                    case WorldSnapshot x:
                        if (!x.HasValidShape) throw new ArgumentException("WorldSnapshot has the wrong shape");
                        w.Write((byte)PacketType.WorldSnapshot);
                        w.Write(x.Enhanced);
                        w.Write(x.Randomized);
                        w.Write(x.Playthrough);
                        WriteStrings(w, x.Flags, WorldSnapshot.MaxFlags);
                        w.Write((byte)x.Sanctuaries.Length);
                        foreach (var s in x.Sanctuaries) WriteSanctuary(w, s);
                        w.Write(x.RespawnX);
                        w.Write(x.RespawnY);
                        w.Write(x.SanctuaryRespawnX);
                        w.Write(x.SanctuaryRespawnY);
                        w.Write(x.LastSanctuaryIdx);
                        w.Write((byte)x.NpcStanding.Length);
                        foreach (var v in x.NpcStanding) w.Write(v);
                        break;
                    case SanctuaryState x:
                        if (x.Pilgrim?.Length != SanctuaryState.PilgrimCount) throw new ArgumentException("SanctuaryState needs 4 pilgrims");
                        w.Write((byte)PacketType.SanctuaryState);
                        WriteSanctuary(w, x);
                        break;
                    case WorldFlags x:
                        w.Write((byte)PacketType.WorldFlags);
                        w.Write(x.FromPlayer);
                        WriteStrings(w, x.Flags, WorldSnapshot.MaxFlags);
                        break;
                    case WorldFlagsReset x:
                        w.Write((byte)PacketType.WorldFlagsReset);
                        w.Write(x.FromPlayer);
                        WriteStrings(w, x.Flags, WorldSnapshot.MaxFlags);
                        break;
                    case SequenceFired x:
                        w.Write((byte)PacketType.SequenceFired);
                        w.Write(x.FromPlayer);
                        WriteString(w, x.Name);
                        break;
                    case HostAbilities x:
                        w.Write((byte)PacketType.HostAbilities);
                        w.Write(x.RunesMask);
                        WriteStrings(w, x.Keys, HostAbilities.MaxKeys);
                        break;
                    case RefreshRequest x:
                        w.Write((byte)PacketType.RefreshRequest);
                        w.Write(x.PlayerId);
                        break;
                    case ItemsTaken x:
                        w.Write((byte)PacketType.ItemsTaken);
                        w.Write(x.FromPlayer);
                        WriteString(w, x.Flag);
                        WriteStrings(w, x.Items, ItemsTaken.MaxItems);
                        break;
                    case NpcTalk x:
                        w.Write((byte)PacketType.NpcTalk);
                        w.Write(x.PlayerId);
                        w.Write(x.Dialog);
                        break;
                    case Duel x:
                        w.Write((byte)PacketType.Duel);
                        w.Write(x.From);
                        w.Write(x.Active);
                        w.Write(x.Strike != null);
                        if (x.Strike != null)
                        {
                            var hit = Encode(x.Strike);
                            w.Write(hit, 3, hit.Length - 3);
                            w.Write(x.SeenSequence);
                            w.Write(x.HeldMs);
                        }
                        break;
                    case ShotVisual x:
                        w.Write((byte)PacketType.ShotVisual);
                        w.Write(x.FromPlayer);
                        w.Write(x.Kind);
                        w.Write(x.X);
                        w.Write(x.Y);
                        w.Write(x.VX);
                        w.Write(x.VY);
                        w.Write(x.Flags);
                        w.Write(x.Token);
                        w.Write(x.Sequence);
                        w.Write(x.Layer);
                        w.Write(x.Size);
                        w.Write(x.Rotation);
                        w.Write(x.Frame);
                        w.Write(x.Aux);
                        w.Write(x.Grounded);
                        w.Write(x.FacingRight);
                        break;
                    case SaltBat x:
                        w.Write((byte)PacketType.SaltBat);
                        w.Write(x.Player);
                        w.Write(x.X);
                        w.Write(x.Y);
                        w.Write(x.Recovered);
                        break;
                    case PrayerCast x:
                        w.Write((byte)PacketType.PrayerCast);
                        w.Write(x.FromPlayer);
                        w.Write(x.Prayer);
                        w.Write(x.X);
                        w.Write(x.Y);
                        w.Write(x.Scale);
                        break;
                    case MimicOpened x:
                        w.Write((byte)PacketType.MimicOpened);
                        w.Write(x.PlayerId);
                        w.Write(x.NetId);
                        break;
                    case BossRescue x:
                        w.Write((byte)PacketType.BossRescue);
                        w.Write(x.Target);
                        w.Write(x.Caster);
                        w.Write(x.Ticket);
                        break;
                    case BossDeath x:
                        w.Write((byte)PacketType.BossDeath);
                        w.Write(x.PlayerId);
                        break;
                    case BossFight x:
                        w.Write((byte)PacketType.BossFight);
                        w.Write((byte)x.Kind);
                        w.Write(x.Arena);
                        w.Write(x.BossNetId);
                        w.Write(x.X);
                        w.Write(x.Y);
                        w.Write(x.UpsideDown);
                        w.Write(x.Airborne);
                        break;
                    case KillShare x:
                        w.Write((byte)PacketType.KillShare);
                        w.Write(x.NetId);
                        w.Write(x.MonsterIdx);
                        w.Write(x.Boss);
                        break;
                    case FixedDrop x:
                        w.Write((byte)PacketType.FixedDrop);
                        WriteString(w, x.Flag);
                        WriteStrings(w, x.Items, ItemsTaken.MaxItems);
                        w.Write(x.X);
                        w.Write(x.Y);
                        break;
                    default:
                        throw new ArgumentException("Unknown message: " + m);
                }
                w.Flush();
                return ms.ToArray();
            }
        }

        public static bool TryDecode(byte[] data, out IMessage message)
        {
            message = null;
            if (data == null || data.Length < 3 || data[0] != Magic0 || data[1] != Magic1) return false;
            try
            {
                using (var ms = new MemoryStream(data, 3, data.Length - 3))
                using (var r = new BinaryReader(ms))
                {
                    var decoded = Read((PacketType)data[2], r);
                    if (decoded == null || ms.Position != ms.Length) return false;
                    message = decoded;
                    return true;
                }
            }
            catch (Exception e) when (e is EndOfStreamException || e is DecoderFallbackException || e is InvalidDataException)
            {
                return false;
            }
        }

        private static IMessage Read(PacketType type, BinaryReader r)
        {
            switch (type)
            {
                case PacketType.Hello:
                    return new Hello(r.ReadUInt16(), ReadString(r), ReadString(r), ReadString(r), ReadString(r), r.ReadUInt32(), r.ReadBoolean());
                case PacketType.Welcome:
                    return new Welcome(r.ReadByte(), r.ReadByte(), r.ReadByte());
                case PacketType.Reject:
                    var reason = r.ReadByte();
                    return Enum.IsDefined(typeof(RejectReason), reason) ? new Reject((RejectReason)reason) : null;
                case PacketType.Heartbeat:
                    return new Heartbeat(r.ReadUInt32());
                case PacketType.PlayerState:
                    return new PlayerState(r.ReadByte(), r.ReadUInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(),
                        r.ReadSByte(), r.ReadInt32(), ReadString(r), r.ReadSingle(), r.ReadInt32(), r.ReadSingle(), r.ReadInt16(), r.ReadSingle(), r.ReadSingle(), r.ReadBoolean());
                case PacketType.PlayerJoined:
                    return new PlayerJoined(r.ReadByte(), ReadString(r));
                case PacketType.PlayerLeft:
                    return new PlayerLeft(r.ReadByte());
                case PacketType.Dropped:
                    return new Dropped();
                case PacketType.Bye:
                    return new Bye();
                case PacketType.PlayerLook:
                    return new PlayerLook(r.ReadByte(), r.ReadUInt32(), Shorts(r, PlayerLook.AppearanceCount), Shorts(r, PlayerLook.ArmorCount),
                        Shorts(r, PlayerLook.LoadoutCount), SBytes(r, PlayerLook.LoadoutCount), r.ReadByte(),
                        new[] { r.ReadBoolean(), r.ReadBoolean() }, r.ReadByte(), r.ReadInt16());
                case PacketType.MonsterStates:
                    var sequence = r.ReadUInt32();
                    int count = r.ReadByte();
                    if (count > MonsterStates.MaxPerPacket) return null;
                    var monsters = new MonsterState[count];
                    for (var i = 0; i < count; i++) monsters[i] = ReadMonster(r);
                    return new MonsterStates(sequence, monsters);
                case PacketType.GuardStates:
                    var guardSequence = r.ReadUInt32();
                    int guardCount = r.ReadByte();
                    if (guardCount > GuardStates.MaxPerPacket) return null;
                    var guards = new GuardState[guardCount];
                    for (var i = 0; i < guardCount; i++)
                        guards[i] = new GuardState(r.ReadInt16(), r.ReadByte(), r.ReadInt16(), r.ReadSingle(), r.ReadSingle(), r.ReadSByte(), r.ReadByte(),
                            r.ReadByte(), r.ReadByte(), r.ReadInt16(), r.ReadByte(), r.ReadSingle());
                    return new GuardStates(guardSequence, guards);
                case PacketType.MonsterGone:
                    var netId = r.ReadUInt16();
                    var gone = r.ReadByte();
                    var lastSequence = r.ReadUInt32();
                    return Enum.IsDefined(typeof(GoneReason), gone) ? new MonsterGone(netId, (GoneReason)gone, lastSequence) : null;
                case PacketType.HitReport:
                    var attacker = r.ReadByte();
                    var target = r.ReadUInt16();
                    var damage = new float[HitReport.DamageCount];
                    for (var i = 0; i < damage.Length; i++) damage[i] = r.ReadSingle();
                    return new HitReport(attacker, target, damage, r.ReadSingle(), r.ReadSByte(), r.ReadSingle(), r.ReadByte(),
                        r.ReadInt16(), r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSByte());
                case PacketType.ParryReport:
                    return new ParryReport(r.ReadByte(), r.ReadUInt16());
                case PacketType.SpawnRequest:
                    return new SpawnRequest(r.ReadByte(), ReadString(r));
                case PacketType.ExecutionReport:
                    return new ExecutionReport(r.ReadByte(), r.ReadUInt16(), r.ReadBoolean(), r.ReadBoolean());
                case PacketType.WorldSnapshot:
                    var enhanced = r.ReadBoolean();
                    var randomized = r.ReadBoolean();
                    var playthrough = r.ReadInt32();
                    var flags = ReadStrings(r, WorldSnapshot.MaxFlags);
                    if (flags == null || r.ReadByte() != WorldSnapshot.SanctuaryCount) return null;
                    var sanctuaries = new SanctuaryState[WorldSnapshot.SanctuaryCount];
                    for (var i = 0; i < sanctuaries.Length; i++) sanctuaries[i] = ReadSanctuary(r);
                    float rx = r.ReadSingle(), ry = r.ReadSingle(), sx = r.ReadSingle(), sy = r.ReadSingle();
                    var lastSanctuary = r.ReadInt32();
                    if (r.ReadByte() != WorldSnapshot.NpcCount) return null;
                    var npc = new int[WorldSnapshot.NpcCount];
                    for (var i = 0; i < npc.Length; i++) npc[i] = r.ReadInt32();
                    return new WorldSnapshot(enhanced, randomized, playthrough, flags, sanctuaries, rx, ry, sx, sy, lastSanctuary, npc);
                case PacketType.SanctuaryState:
                    return ReadSanctuary(r);
                case PacketType.WorldFlags:
                    var from = r.ReadByte();
                    var added = ReadStrings(r, WorldSnapshot.MaxFlags);
                    return added == null ? null : new WorldFlags(from, added);
                case PacketType.WorldFlagsReset:
                    var resetBy = r.ReadByte();
                    var reset = ReadStrings(r, WorldSnapshot.MaxFlags);
                    return reset == null ? null : new WorldFlagsReset(resetBy, reset);
                case PacketType.SequenceFired:
                    return new SequenceFired(r.ReadByte(), ReadString(r));
                case PacketType.HostAbilities:
                    var mask = r.ReadByte();
                    var keys = ReadStrings(r, HostAbilities.MaxKeys);
                    return keys == null ? null : new HostAbilities(mask, keys);
                case PacketType.RefreshRequest:
                    return new RefreshRequest(r.ReadByte());
                case PacketType.ItemsTaken:
                    var takenBy = r.ReadByte();
                    var takenFlag = ReadString(r);
                    var taken = ReadStrings(r, ItemsTaken.MaxItems);
                    // A fixed item always has a flag; without one there is nothing to share or to grant once.
                    return taken == null || takenFlag.Length == 0 ? null : new ItemsTaken(takenBy, takenFlag, taken);
                case PacketType.BossRescue:
                    var rescue = new BossRescue(r.ReadByte(), r.ReadByte(), r.ReadUInt32());
                    if (!rescue.Valid) return null;
                    return rescue;
                case PacketType.BossDeath:
                    return new BossDeath(r.ReadByte());
                case PacketType.NpcTalk:
                    return new NpcTalk(r.ReadByte(), r.ReadInt16());
                case PacketType.Duel:
                    var duelFrom = r.ReadByte();
                    var active = r.ReadBoolean();
                    var duel = r.ReadBoolean()
                        ? new Duel(duelFrom, active, (HitReport)Read(PacketType.HitReport, r), r.ReadUInt32(), r.ReadUInt16())
                        : new Duel(duelFrom, active);
                    if (!duel.Valid) return null;
                    return duel;
                case PacketType.ShotVisual:
                    var shot = new ShotVisual(r.ReadByte(), r.ReadByte(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(),
                        r.ReadInt16(), r.ReadUInt16(), r.ReadUInt32(), r.ReadByte(), r.ReadSingle(), r.ReadSingle(),
                        r.ReadSingle(), r.ReadInt16(), r.ReadBoolean(), r.ReadBoolean());
                    if (!shot.Valid) return null;
                    return shot;
                case PacketType.SaltBat:
                    var bat = new SaltBat(r.ReadByte(), r.ReadSingle(), r.ReadSingle(), r.ReadBoolean());
                    if (!bat.Valid) return null;
                    return bat;
                case PacketType.PrayerCast:
                    var prayer = new PrayerCast(r.ReadByte(), r.ReadByte(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    if (!prayer.Valid) return null;
                    return prayer;
                case PacketType.MimicOpened:
                    return new MimicOpened(r.ReadByte(), r.ReadUInt16());
                case PacketType.BossFight:
                    var kind = r.ReadByte();
                    var fight = new BossFight((BossFightKind)kind, r.ReadByte(), r.ReadUInt16(), r.ReadSingle(), r.ReadSingle(), r.ReadBoolean(), r.ReadBoolean());
                    return Enum.IsDefined(typeof(BossFightKind), kind) ? fight : null;
                case PacketType.KillShare:
                    return new KillShare(r.ReadUInt16(), r.ReadInt16(), r.ReadBoolean());
                case PacketType.FixedDrop:
                    var dropFlag = ReadString(r);
                    var dropped = ReadStrings(r, ItemsTaken.MaxItems);
                    float dx = r.ReadSingle(), dy = r.ReadSingle();
                    return dropped == null || dropFlag.Length == 0 ? null : new FixedDrop(dropFlag, dropped, dx, dy);
                default:
                    return null;
            }
        }

        private static void WriteMonster(BinaryWriter w, MonsterState s)
        {
            w.Write(s.NetId);
            w.Write(s.MonsterIdx);
            w.Write(s.X);
            w.Write(s.Y);
            w.Write(s.VelX);
            w.Write(s.VelY);
            w.Write(s.Face);
            w.Write(s.State);
            w.Write(s.AnimIdx);
            w.Write(s.AnimKey);
            w.Write(s.AnimFrame);
            w.Write(s.Hp);
            w.Write(s.MaxHp);
            w.Write(s.Flags);
            w.Write(s.TargetPlayer);
            w.Write(s.Spawnin);
        }

        private static MonsterState ReadMonster(BinaryReader r) =>
            new MonsterState(r.ReadUInt16(), r.ReadInt16(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(),
                r.ReadSByte(), r.ReadByte(), r.ReadInt16(), r.ReadByte(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(),
                r.ReadByte(), r.ReadByte(), r.ReadByte());

        private static short[] Shorts(BinaryReader r, int n)
        {
            var a = new short[n];
            for (var i = 0; i < n; i++) a[i] = r.ReadInt16();
            return a;
        }

        private static sbyte[] SBytes(BinaryReader r, int n)
        {
            var a = new sbyte[n];
            for (var i = 0; i < n; i++) a[i] = r.ReadSByte();
            return a;
        }

        private static void WriteSanctuary(BinaryWriter w, SanctuaryState s)
        {
            w.Write(s.Index);
            w.Write(s.Creed);
            w.Write(s.VisitCount);
            foreach (var v in s.Pilgrim) w.Write(v);
        }

        private static SanctuaryState ReadSanctuary(BinaryReader r)
        {
            var index = r.ReadByte();
            var creed = r.ReadInt32();
            var visits = r.ReadInt32();
            var pilgrim = new int[SanctuaryState.PilgrimCount];
            for (var i = 0; i < pilgrim.Length; i++) pilgrim[i] = r.ReadInt32();
            return new SanctuaryState(index, creed, visits, pilgrim);
        }

        private static void WriteStrings(BinaryWriter w, string[] values, int max)
        {
            if (values == null || values.Length > max) throw new ArgumentException("Too many strings: " + values?.Length);
            w.Write((ushort)values.Length);
            foreach (var v in values) WriteString(w, v);
        }

        /// <summary>Null when the count is over the limit.</summary>
        private static string[] ReadStrings(BinaryReader r, int max)
        {
            int count = r.ReadUInt16();
            if (count > max) return null;
            var values = new string[count];
            for (var i = 0; i < count; i++) values[i] = ReadString(r);
            return values;
        }

        private static void WriteString(BinaryWriter w, string s)
        {
            var bytes = Utf8.GetBytes(s ?? "");
            if (bytes.Length > MaxStringBytes) throw new ArgumentException("String too long: " + bytes.Length);
            w.Write((ushort)bytes.Length);
            w.Write(bytes);
        }

        private static string ReadString(BinaryReader r)
        {
            int length = r.ReadUInt16();
            if (length > MaxStringBytes) throw new InvalidDataException();
            var bytes = r.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();
            return Utf8.GetString(bytes);
        }
    }
}
