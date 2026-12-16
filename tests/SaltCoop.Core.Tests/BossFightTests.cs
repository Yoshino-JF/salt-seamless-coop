using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class BossFightTests
    {
        private static BossFightState Fight(params byte[] players)
        {
            var s = new BossFightState();
            s.Start(17, 36, players);
            return s;
        }

        [Fact]
        public void Rescue_OnlyLivingCasterCanConsumeOneTicket_RevivedPlayerCanSaveTheFight()
        {
            var s = Fight(0, 1, 2);
            var ready = new BossRescue(1, MonsterState.NoPlayer, 0);
            Assert.False(s.TryRescue(ready, out _));
            s.PlayerDied(1);
            s.PlayerDied(2);
            Assert.True(s.TryRescue(ready, out var notice));
            Assert.False(s.TryRescue(ready, out _));
            Assert.False(s.TryRescue(new BossRescue(1, 2, notice.Ticket), out _));
            var cast = new BossRescue(1, 0, notice.Ticket);
            Assert.True(s.TryRescue(cast, out var announced));
            Assert.Equal(cast, announced);
            Assert.False(s.TryRescue(cast, out _));
            s.PlayerDied(0);
            Assert.True(s.IsFighting);
            Assert.Equal(new byte[] { 1 }, s.AliveIds);
            Assert.True(s.TryRescue(new BossRescue(0, MonsterState.NoPlayer, 0), out var second));
            Assert.True(s.TryRescue(new BossRescue(0, 1, second.Ticket), out _));
            s.PlayerDied(1);
            Assert.True(s.TryRescue(ready, out var next));
            Assert.NotEqual(notice.Ticket, next.Ticket);
            Assert.False(s.TryRescue(cast, out _));
            s.PlayerLeft(1);
            Assert.False(s.TryRescue(new BossRescue(1, 0, next.Ticket), out _));
        }

        [Fact]
        public void Rescue_CannotReverseWipeOrCrossFights()
        {
            var s = Fight(0, 1);
            var ready = new BossRescue(0, MonsterState.NoPlayer, 0);
            s.PlayerDied(0);
            Assert.True(s.TryRescue(ready, out var old));
            s.PlayerDied(1);
            var late = new BossRescue(0, 1, old.Ticket);
            Assert.False(s.TryRescue(late, out _));
            s.Start(17, 36, new byte[] { 0, 1 });
            s.PlayerDied(0);
            Assert.True(s.TryRescue(ready, out var current));
            Assert.False(s.TryRescue(late, out _));
            s.BossDied();
            Assert.False(s.TryRescue(new BossRescue(0, 1, current.Ticket), out _));
        }

        [Fact]
        public void Start_EveryoneOnlineIsInTheFight()
        {
            var s = Fight(0, 1);
            Assert.True(s.IsFighting);
            Assert.Equal(17, s.Arena);
            Assert.Equal(new byte[] { 0, 1 }, s.AliveIds);
            Assert.Equal(BossFightOutcome.Fighting, s.Outcome);
        }

        [Fact]
        public void NotStarted_IsNotFighting()
        {
            var s = new BossFightState();
            Assert.False(s.IsFighting);
            Assert.Equal(BossFightOutcome.None, s.Outcome);
        }

        [Fact]
        public void OneDies_TheFightGoesOn()
        {
            var s = Fight(0, 1);
            s.PlayerDied(1);
            Assert.Equal(BossFightOutcome.Fighting, s.Outcome);
            Assert.Equal(new byte[] { 0 }, s.AliveIds);
            Assert.Equal(new byte[] { 1 }, s.DeadIds);
        }

        [Fact]
        public void EveryoneDies_IsAWipe()
        {
            var s = Fight(0, 1);
            s.PlayerDied(1);
            s.PlayerDied(0);
            Assert.Equal(BossFightOutcome.Wiped, s.Outcome);
            Assert.False(s.IsFighting);
        }

        [Fact]
        public void TheLastLivingPlayerLeaving_IsAWipe()
        {
            // A guest who drops out of a boss fight has left it (design 5.9); nobody is left alive to fight.
            var s = Fight(0, 1);
            s.PlayerDied(0);
            s.PlayerLeft(1);
            Assert.Equal(BossFightOutcome.Wiped, s.Outcome);
        }

        [Fact]
        public void BossDies_IsAWin_AndTheDeadComeBack()
        {
            var s = Fight(0, 1);
            s.PlayerDied(1);
            s.BossDied();
            Assert.Equal(BossFightOutcome.Won, s.Outcome);
            Assert.False(s.IsFighting);
            Assert.Equal(new byte[] { 1 }, s.DeadIds);
        }

        [Fact]
        public void AfterTheEnd_NothingChangesTheOutcome()
        {
            var s = Fight(0, 1);
            s.BossDied();
            s.PlayerDied(0);
            s.PlayerDied(1);
            Assert.Equal(BossFightOutcome.Won, s.Outcome);
        }

        [Fact]
        public void Clear_EndsEverything()
        {
            var s = Fight(0, 1);
            s.Clear();
            Assert.False(s.IsFighting);
            Assert.Equal(BossFightOutcome.None, s.Outcome);
            Assert.Empty(s.AliveIds);
        }

        [Fact]
        public void BossFight_RoundTrips()
        {
            var m = new BossFight(BossFightKind.Start, 17, 36, 2459.5f, 17920f);
            Assert.True(PacketCodec.TryDecode(PacketCodec.Encode(m), out var decoded));
            Assert.Equal(m, decoded);
        }

        [Fact]
        public void Toughness_OnePlayer_IsTheGamesOwn()
        {
            Assert.Equal(1f, BossToughness.Multiplier(1, 70), 3);
        }

        [Fact]
        public void Toughness_EachExtraPlayer_Adds70Percent()
        {
            Assert.Equal(1.7f, BossToughness.Multiplier(2, 70), 3);
            Assert.Equal(3.1f, BossToughness.Multiplier(4, 70), 3);
        }

        [Fact]
        public void Soften_ADamagingBlow_TakesLessHealth()
        {
            // Twice the players: a 170-point blow takes 100 from a boss that is 1.7 times as tough.
            Assert.Equal(900f, BossToughness.Soften(1000f, 830f, 1.7f), 2);
        }

        [Fact]
        public void Soften_LeavesHealingAndKillsAlone()
        {
            Assert.Equal(1200f, BossToughness.Soften(1000f, 1200f, 1.7f), 2);
            // A blow that already killed is not undone: the game has started the death.
            Assert.Equal(-5f, BossToughness.Soften(100f, -5f, 1.7f), 2);
            Assert.Equal(830f, BossToughness.Soften(1000f, 830f, 1f), 2);
        }

        [Fact]
        public void BossDeath_RoundTrips()
        {
            var m = new BossDeath(1);
            Assert.True(PacketCodec.TryDecode(PacketCodec.Encode(m), out var decoded));
            Assert.Equal(m, decoded);
        }

        [Fact]
        public void Spectate_StartsWithTheFirstLivingTeammate()
        {
            Assert.Equal((byte)0, SpectateOrder.Next(new byte[] { 0, 2 }, null, 0));
            Assert.Null(SpectateOrder.Next(new byte[0], null, 0));
        }

        [Fact]
        public void Spectate_KeepsWatchingWhileAlive()
        {
            Assert.Equal((byte)2, SpectateOrder.Next(new byte[] { 0, 2, 3 }, 2, 0));
        }

        [Fact]
        public void Spectate_WatchedOneDies_GoesToTheNextOne()
        {
            // Watching 0, who died: the next after 0 is 2; watching 3, who died: round to the first, 0.
            Assert.Equal((byte)2, SpectateOrder.Next(new byte[] { 2, 3 }, 0, 0));
            Assert.Equal((byte)0, SpectateOrder.Next(new byte[] { 0, 2 }, 3, 0));
            Assert.Null(SpectateOrder.Next(new byte[0], 3, 0));
        }

        [Fact]
        public void Spectate_StepsRoundTheLiving()
        {
            var living = new byte[] { 0, 2, 3 };
            Assert.Equal((byte)3, SpectateOrder.Next(living, 2, 1));
            Assert.Equal((byte)0, SpectateOrder.Next(living, 3, 1));
            Assert.Equal((byte)3, SpectateOrder.Next(living, 0, -1));
            // A step while the watched one just died lands on the next one, not one further.
            Assert.Equal((byte)2, SpectateOrder.Next(new byte[] { 2, 3 }, 0, 1));
        }

        [Fact]
        public void MimicOpened_RoundTrips()
        {
            var m = new MimicOpened(2, 40001);
            Assert.True(PacketCodec.TryDecode(PacketCodec.Encode(m), out var decoded));
            Assert.Equal(m, decoded);
        }

        [Fact]
        public void BossFight_UnknownKind_NotDecoded()
        {
            var bytes = PacketCodec.Encode(new BossFight(BossFightKind.Won, 17, 36, 0f, 0f));
            bytes[3] = 99;
            Assert.False(PacketCodec.TryDecode(bytes, out _));
        }
    }
}
