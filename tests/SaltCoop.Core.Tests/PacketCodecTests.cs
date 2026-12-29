using System;
using System.Linq;
using SaltCoop.Core.Protocol;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class PacketCodecTests
    {
        // A property, because it must read New after New is initialised.
        private static IMessage[] All => new IMessage[]
        {
            new Hello(1, "0.1.0", "ff5247", "pw-hash", "主人", 123456u, true),
            new Welcome(3, 4, 30),
            new BossRescue(1, MonsterState.NoPlayer, 0),
            new BossRescue(0, MonsterState.NoPlayer, 20),
            new BossRescue(2, 0, 20),
            new Dropped(),
            new ShotVisual(2, 24, 100, 200, -300, 500, -1, 75, 882, 5, 1.2f, -1.1f, 0.8f, 4, true, true),
            new SaltBat(2, 350, 460, false),
            new SaltBat(2, 350, 460, true),
            new PrayerCast(2, 6, -325.5f, 900f, 1.75f),
            new Reject(RejectReason.RoomFull),
            new Reject(RejectReason.BossFightInProgress),
            new Heartbeat(4000000000u),
            new PlayerState(2, 77, 66308.5f, -47168f, 1.5f, -2f, -1, 3, "ladderup", 0.25f, 4, 91f),
            new PlayerState(2, 78, 5000f, 27840f, 0f, 0f, 1, 0, "idle", 0f, 0, 91f, 3, -120.5f, -64f),
            new PlayerState(1, 79, 200f, 300f, 0, 0, 1, 1, "fly", 0, 0, 80, upsideDown: true),
            new BossFight(BossFightKind.Start, 17, 36, 100f, 200f, upsideDown: true),
            new BossFight(BossFightKind.Start, 17, 36, 100f, 200f, airborne: true),
            new PlayerJoined(1, "大肥鱼"),
            new PlayerLeft(1),
            new Bye(),
        }.Concat(New).Concat(World).ToArray();

        internal static SanctuaryState[] Sanctuaries(int changed = -1) =>
            Enumerable.Range(0, WorldSnapshot.SanctuaryCount)
                .Select(i => new SanctuaryState((byte)i, i == changed ? 3 : -1, i % 4, new[] { -1, i, -1, 2 })).ToArray();

        internal static WorldSnapshot Snapshot(params string[] flags) =>
            new WorldSnapshot(true, false, 1, flags, Sanctuaries(), 700f, -700f, 650f, -720f, 4,
                Enumerable.Range(0, WorldSnapshot.NpcCount).Select(i => i - 3).ToArray());

        private static readonly IMessage[] World =
        {
            Snapshot("dragon", "chest_12", "4_desp_talk_3"),
            new SanctuaryState(39, 2, 7, new[] { 1, -1, -1, 5 }),
            new WorldFlags(2, new[] { "lever_3", "chest_12_pkp" }),
            new WorldFlagsReset(1, new[] { "castledoor", "chest_12", "chest_12_pkp" }),
            new SequenceFired(1, "gate_fortress"),
            new HostAbilities(0b0010_0110, new[] { "key_fortress", "key_bell" }),
            new RefreshRequest(3),
        };

        [Fact]
        public void EveryWorldMessage_RoundTrips()
        {
            foreach (var m in World)
            {
                Assert.True(PacketCodec.TryDecode(PacketCodec.Encode(m), out var decoded), m.GetType().Name);
                Assert.Equal(m, decoded);
            }
        }

        [Fact]
        public void WorldSnapshot_WithWrongSanctuaryCount_IsRejected()
        {
            var bad = new WorldSnapshot(true, false, 1, new string[0], Sanctuaries().Take(39).ToArray(), 0, 0, 0, 0, 0,
                new int[WorldSnapshot.NpcCount]);
            Assert.Throws<ArgumentException>(() => PacketCodec.Encode(bad));

            var b = PacketCodec.Encode(Snapshot());
            // Layout after the 3-byte header: two bools, int playthrough, ushort flag count (no flags), then the sanctuary count.
            Assert.Equal(WorldSnapshot.SanctuaryCount, b[11]);
            b[11] = 39;
            Assert.False(PacketCodec.TryDecode(b, out _));
        }

        [Fact]
        public void WorldSnapshot_With3000Flags_RoundTrips()
        {
            var flags = Enumerable.Range(0, 3000).Select(i => "flag_" + i.ToString("D6") + new string('x', 29)).ToArray();
            Assert.All(flags, f => Assert.Equal(40, f.Length));
            var snapshot = Snapshot(flags);
            var bytes = PacketCodec.Encode(snapshot);
            Assert.True(bytes.Length < 512 * 1024, bytes.Length + " bytes");
            Assert.True(PacketCodec.TryDecode(bytes, out var decoded));
            Assert.Equal(snapshot, decoded);
        }

        private static MonsterState Monster(ushort id, float x = 3377f) =>
            new MonsterState(id, 41, x, -5056.5f, 1.25f, -3f, -1, 2, 17, 4, 0.5f, 88f, 120f, 0b101, 255, 150);

        private static readonly IMessage[] New =
        {
            new PlayerLook(2, 9, new short[] { 2, 1, 3, 0, 1, 0, 2 }, new short[] { 10, 11, -1, 13 },
                new short[] { 5, 129, -1, 7, -1, 3 }, new sbyte[] { 0, 0, -1, 0, -1, 3 }, 1, new[] { true, false }, 0, 6),
            new MonsterStates(70000, new[] { Monster(12), Monster(0x8001, 9000f) }),
            new MonsterStates(70001, new[] { new MonsterState(13, 41, 1f, 2f, 0f, 0f, 1, 1, 3, 0, 0f, 50f, 60f,
                MonsterState.FlagInvincible | MonsterState.FlagBloodied | MonsterState.FlagParrying | MonsterState.FlagSoftened, 255) }),
            new MonsterGone(0x8001, GoneReason.Died, 70000),
            new HitReport(1, 12, new[] { 10f, 0f, 2.5f, 0f, 0f, 0f, 0f, 0f, 0f, 1f }, 30f, -1, 2f, 0, 5, 77, 3400f, -5000f),
            // A melee swing carries its attacker's facing in the particle's vertical direction (2026-11-13).
            new HitReport(1, 12, new float[10], 30f, -1, 2f, 0, 5, 77, 3400f, -5000f, faceY: 1),
            new ParryReport(3, 12),
            new ExecutionReport(2, 12, true),
            new ExecutionReport(1, 0x8001, false),
            new ExecutionReport(1, 0x8001, false, true),
            new SpawnRequest(2, "dog"),
            // A sanctuary's own guard fighting on the host, which a guest's copy of it plays (2026-11-13).
            new GuardStates(9, new[] { new GuardState(3, 2, 41, 9288.4f, 13472f, 1, 0, 3, 0, 17, 4, 0.25f), new GuardState(0, 0, 7, -1f, 2f, -1, 1, 4, 44, 0, 0, 0f) }),
            new GuardStates(10, new GuardState[0]),
        };

        [Fact]
        public void EveryNewMessage_RoundTrips()
        {
            foreach (var m in New)
            {
                Assert.True(PacketCodec.TryDecode(PacketCodec.Encode(m), out var decoded), m.GetType().Name);
                Assert.Equal(m, decoded);
            }
        }

        [Fact]
        public void ProtocolVersion_Is20()
        {
            Assert.Equal(20, PacketCodec.ProtocolVersion);
        }

        [Fact]
        public void Rescue_RejectsInvalidPlayersAndMissingTickets()
        {
            foreach (var m in new[] { new BossRescue(1, 1, 4), new BossRescue(1, 2, 0),
                new BossRescue(1, 4, 2), new BossRescue(4, 1, 4) })
                Assert.False(PacketCodec.TryDecode(PacketCodec.Encode(m), out _));
        }

        [Fact]
        public void DuelRejectsInvalidTargetsAndNonFiniteDamage()
        {
            Duel Strike(byte from, ushort to, float value)
            {
                var damage = new float[10];
                damage[2] = value;
                return new Duel(2, true, new HitReport(from, to, damage, 3, 1, 0, 0, 5, 0, 500, 400));
            }
            foreach (var invalid in new[] { Strike(1, 0, 10), Strike(2, 2, 10), Strike(2, 4, 10),
                Strike(2, 1, float.NaN), Strike(2, 1, -2) })
                Assert.False(PacketCodec.TryDecode(PacketCodec.Encode(invalid), out _));
        }

        [Fact]
        public void EverySpellFamilyPreservesItsNativeDrawState()
        {
            foreach (byte kind in new byte[] { 0, 1, 17, 32, 46, 54, 63, 72, 146, 11, 21, 22, 23, 24, 25, 27, 28, 29, 35, 36, 42, 43, 44, 51,
                70, 71, 73, 74, 78, 80, 81, 82, 83, 104, 105, 109, 110, 117, 118, 126, 128, 162, 178 })
            {
                var sample = new ShotVisual(2, kind, 100, 200, 300, -500, 31, 499, 77, 4, 1.5f, -1.3f, 2, 7, false, true);
                Assert.True(PacketCodec.TryDecode(PacketCodec.Encode(sample), out var decoded));
                Assert.Equal(sample, Assert.IsType<ShotVisual>(decoded));
            }
        }

        [Fact]
        public void CombatEvents_RejectUnknownParticlesAndInvalidCoordinates()
        {
            foreach (var message in new IMessage[] {
                new ShotVisual(2, 255, 0, 0, 0, 0), new ShotVisual(4, 24, 0, 0, 0, 0),
                new ShotVisual(2, 11, 0, float.NaN, 0, 0), new ShotVisual(2, 11, 0, 0, float.PositiveInfinity, 0),
                new SaltBat(0, 100, 200, false), new SaltBat(2, 0, 0, true), new SaltBat(1, 100, float.NaN, false) })
                Assert.False(PacketCodec.TryDecode(PacketCodec.Encode(message), out _));
        }

        [Fact]
        public void Prayers_RejectUnknownIdsBadCoordinatesAndScaling()
        {
            foreach (var cast in new[] {
                new PrayerCast(4, 4, 0, 0, 1), new PrayerCast(0, 42, 0, 0, 1),
                new PrayerCast(0, 4, float.NaN, 0, 1), new PrayerCast(0, 4, 0, float.PositiveInfinity, 1),
                new PrayerCast(0, 4, 0, 0, 0), new PrayerCast(0, 6, 0, 0, float.NaN), new PrayerCast(0, 6, 0, 0, 1000) })
                Assert.False(PacketCodec.TryDecode(PacketCodec.Encode(cast), out _));
        }

        [Theory]
        [InlineData(4, 50, 5, 100, 5)]
        [InlineData(5, 100, 10, 135, 10)]
        [InlineData(6, 150, 50, 180, 15)]
        [InlineData(33, 0, 50, 0, 50)]
        public void Prayer_UsesPartnerValuesAndCasterScale(byte id, float hp, float wounds, float enhancedHp, float enhancedWounds)
        {
            var cast = new PrayerCast(0, id, 100, -90, 1.5f);
            Assert.True(cast.InRange(279, 150));
            Assert.False(cast.InRange(280, 150));
            Assert.False(cast.InRange(100, -391));
            Assert.Equal((hp * 1.5f, wounds * 1.5f), cast.Recovery(false, 200f));
            Assert.Equal((enhancedHp * 1.5f, enhancedWounds * 1.5f), cast.Recovery(true, 200f));
        }

        [Fact]
        public void KillShare_RoundTrips()
        {
            var m = new KillShare(388, 17, true);
            Assert.True(PacketCodec.TryDecode(PacketCodec.Encode(m), out var decoded));
            Assert.Equal(m, decoded);
        }

        [Fact]
        public void ItemsTaken_RoundTrips()
        {
            var m = new ItemsTaken(1, "chest_12", new[] { "sword_x", "salt1/2" });
            Assert.True(PacketCodec.TryDecode(PacketCodec.Encode(m), out var decoded));
            Assert.Equal(m, decoded);
        }

        [Fact]
        public void FixedDrop_RoundTrips()
        {
            var m = new FixedDrop("bandit_7", new[] { "key_x" }, 100.5f, -20f);
            Assert.True(PacketCodec.TryDecode(PacketCodec.Encode(m), out var decoded));
            Assert.Equal(m, decoded);
        }

        [Fact]
        public void ItemsTaken_EmptyFlag_Rejected()
        {
            Assert.False(PacketCodec.TryDecode(PacketCodec.Encode(new ItemsTaken(1, "", new[] { "salt1" })), out _));
        }

        [Fact]
        public void FixedDrop_EmptyFlag_Rejected()
        {
            Assert.False(PacketCodec.TryDecode(PacketCodec.Encode(new FixedDrop("", new[] { "salt1" }, 0f, 0f)), out _));
        }

        [Fact]
        public void ItemsTaken_TooManyItems_Rejected()
        {
            var items = Enumerable.Range(0, ItemsTaken.MaxItems + 1).Select(i => "salt1").ToArray();
            Assert.Throws<ArgumentException>(() => PacketCodec.Encode(new ItemsTaken(1, "chest_12", items)));
        }

        [Fact]
        public void ItemsTaken_TooManyItemsFromAPeer_NotDecoded()
        {
            // A peer's packet is not trusted to come from this encoder: raise the item count by hand and add one more item.
            var items = Enumerable.Range(0, ItemsTaken.MaxItems).Select(i => "a").ToArray();
            var bytes = PacketCodec.Encode(new ItemsTaken(1, "f", items)).ToList();
            // Header (3 bytes), sender (1), flag "f" (2-byte length + 1), then the 2-byte item count.
            const int count = 3 + 1 + 2 + 1;
            Assert.Equal(ItemsTaken.MaxItems, bytes[count] | bytes[count + 1] << 8);
            bytes[count] = (byte)(ItemsTaken.MaxItems + 1);
            bytes.AddRange(new byte[] { 1, 0, (byte)'a' });
            Assert.False(PacketCodec.TryDecode(bytes.ToArray(), out _));
        }

        [Fact]
        public void FixedDrop_TooLongName_NotDecoded()
        {
            var bytes = PacketCodec.Encode(new FixedDrop("f", new[] { "a" }, 0f, 0f)).ToList();
            // Header (3), flag "f" (2 + 1), item count (2), then the item's 2-byte length: claim 300 bytes.
            const int length = 3 + 2 + 1 + 2;
            bytes[length] = 300 & 0xff;
            bytes[length + 1] = 300 >> 8;
            Assert.False(PacketCodec.TryDecode(bytes.ToArray(), out _));
        }

        [Fact]
        public void MonsterStates_WithMaxPerPacket_FitsIn1100Bytes()
        {
            var monsters = Enumerable.Range(0, MonsterStates.MaxPerPacket)
                .Select(i => new MonsterState(ushort.MaxValue, short.MaxValue, float.MaxValue, float.MinValue, float.MaxValue,
                    float.MaxValue, sbyte.MinValue, byte.MaxValue, short.MaxValue, byte.MaxValue, float.MaxValue, float.MaxValue,
                    float.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue))
                .ToArray();
            Assert.Equal(24, MonsterStates.MaxPerPacket);
            Assert.True(PacketCodec.Encode(new MonsterStates(uint.MaxValue, monsters)).Length <= 1100);
        }

        [Fact]
        public void GuardStates_OverMaxPerPacket_IsRejectedWhenEncoding()
        {
            var guards = Enumerable.Range(0, GuardStates.MaxPerPacket + 1).Select(i => new GuardState(0, (byte)i, 1, 0f, 0f, 1, 0, 3, 0, 0, 0, 0f)).ToArray();
            Assert.Throws<System.ArgumentException>(() => PacketCodec.Encode(new GuardStates(1, guards)));
        }

        [Fact]
        public void MonsterStates_OverMaxPerPacket_IsRejectedWhenEncoding()
        {
            var monsters = Enumerable.Range(0, MonsterStates.MaxPerPacket + 1).Select(i => Monster((ushort)i)).ToArray();
            Assert.Throws<System.ArgumentException>(() => PacketCodec.Encode(new MonsterStates(1, monsters)));
        }

        [Theory]
        [InlineData("appearance")]
        [InlineData("armor")]
        [InlineData("loadout")]
        [InlineData("category")]
        [InlineData("twoHanded")]
        public void PlayerLook_WithWrongArrayLength_IsRejected(string field)
        {
            short[] Shorts(int n) => new short[n];
            var look = new PlayerLook(1, 1,
                Shorts(field == "appearance" ? 6 : 7),
                Shorts(field == "armor" ? 5 : 4),
                Shorts(field == "loadout" ? 3 : 6),
                new sbyte[field == "category" ? 7 : 6],
                0,
                new bool[field == "twoHanded" ? 1 : 2],
                0, -1);
            Assert.Throws<System.ArgumentException>(() => PacketCodec.Encode(look));
        }

        [Fact]
        public void HitReport_WithWrongDamageLength_IsRejected()
        {
            var hit = new HitReport(1, 1, new float[9], 0, 1, 0, 0, 0, 0, 0, 0);
            Assert.Throws<System.ArgumentException>(() => PacketCodec.Encode(hit));
        }

        [Fact]
        public void MonsterStates_WithCountOverMaxOnTheWire_ReturnsFalse()
        {
            var b = PacketCodec.Encode(new MonsterStates(1, new[] { Monster(1) }));
            // Layout after the 3-byte header: uint sequence, then a byte count.
            b[7] = 200;
            Assert.False(PacketCodec.TryDecode(b, out _));
        }

        [Fact]
        public void UnknownGoneReason_ReturnsFalse()
        {
            var b = PacketCodec.Encode(new MonsterGone(1, GoneReason.Removed));
            b[5] = 200;
            Assert.False(PacketCodec.TryDecode(b, out _));
        }

        [Fact]
        public void EveryMessage_RoundTrips()
        {
            foreach (var m in All)
            {
                Assert.True(PacketCodec.TryDecode(PacketCodec.Encode(m), out var decoded), m.GetType().Name);
                Assert.Equal(m, decoded);
            }
        }

        [Fact]
        public void DifferentField_IsNotEqual()
        {
            Assert.NotEqual(
                new PlayerState(2, 77, 1f, 2f, 0f, 0f, 1, 0, "idle", 0f, 0, 10f),
                new PlayerState(2, 77, 1f, 2f, 0f, 0f, 1, 0, "run", 0f, 0, 10f));
        }

        [Fact]
        public void Truncated_EveryLength_ReturnsFalse()
        {
            foreach (var m in All)
            {
                var b = PacketCodec.Encode(m);
                for (var n = 0; n < b.Length; n++)
                    Assert.False(PacketCodec.TryDecode(b.Take(n).ToArray(), out _), $"{m.GetType().Name} at {n}");
            }
        }

        [Fact]
        public void TrailingBytes_ReturnFalse()
        {
            var b = PacketCodec.Encode(new Bye()).Concat(new byte[] { 0 }).ToArray();
            Assert.False(PacketCodec.TryDecode(b, out _));
        }

        [Fact]
        public void WrongMagic_ReturnsFalse()
        {
            var b = PacketCodec.Encode(new Bye());
            b[0] ^= 0xFF;
            Assert.False(PacketCodec.TryDecode(b, out _));
        }

        [Fact]
        public void UnknownType_ReturnsFalse()
        {
            var b = PacketCodec.Encode(new Bye());
            b[2] = 250;
            Assert.False(PacketCodec.TryDecode(b, out _));
        }

        [Fact]
        public void UnknownRejectReason_ReturnsFalse()
        {
            var b = PacketCodec.Encode(new Reject(RejectReason.RoomFull));
            b[3] = 200;
            Assert.False(PacketCodec.TryDecode(b, out _));
        }

        [Fact]
        public void OversizedStringLength_ReturnsFalse_NoThrow()
        {
            var b = PacketCodec.Encode(new PlayerJoined(1, "x"));
            b[4] = 0xFF;
            b[5] = 0xFF;
            Assert.False(PacketCodec.TryDecode(b, out _));
        }

        [Fact]
        public void NullOrEmptyInput_ReturnsFalse()
        {
            Assert.False(PacketCodec.TryDecode(null, out _));
            Assert.False(PacketCodec.TryDecode(new byte[0], out _));
        }

        [Fact]
        public void TooLongString_IsRejectedWhenEncoding()
        {
            Assert.Throws<System.ArgumentException>(() => PacketCodec.Encode(new PlayerJoined(1, new string('a', 300))));
        }

        [Fact]
        public void InvalidUtf8_ReturnsFalse()
        {
            var b = PacketCodec.Encode(new PlayerJoined(1, "ab"));
            b[6] = 0xFF;
            Assert.False(PacketCodec.TryDecode(b, out _));
        }
    }
}
