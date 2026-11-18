using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class SharedLootTests
    {
        [Fact]
        public void InShareRange_SameCell_True()
        {
            Assert.True(SharedLoot.InShareRange(100f, 100f, 3000f, 1500f));
        }

        [Fact]
        public void InShareRange_NeighbourCell_True()
        {
            Assert.True(SharedLoot.InShareRange(100f, 100f, 3300f, 1700f));
        }

        [Fact]
        public void InShareRange_TwoCellsAway_False()
        {
            Assert.False(SharedLoot.InShareRange(100f, 100f, 6500f, 100f));
        }

        [Fact]
        public void HostIsNear_NoGuestsOnline_AlwaysTrue()
        {
            // Alone, the host settles every death in full, exactly as the game does.
            Assert.True(SharedLoot.HostIsNear(false, 0f, 0f, 99999f, 99999f));
        }

        [Fact]
        public void HostIsNear_WithGuests_FollowsRange()
        {
            Assert.False(SharedLoot.HostIsNear(true, 0f, 0f, 99999f, 99999f));
            Assert.True(SharedLoot.HostIsNear(true, 0f, 0f, 10f, 10f));
        }

        [Fact]
        public void Ledger_LocalTake_SharedOnce()
        {
            var ledger = new PickupLedger();
            Assert.True(ledger.OnLocalTake("chest_12", false));
            Assert.False(ledger.OnLocalTake("chest_12", false));
        }

        [Fact]
        public void Ledger_LocalTake_SpecialOrEmptyFlags_NotShared()
        {
            var ledger = new PickupLedger();
            Assert.False(ledger.OnLocalTake(null, false));
            Assert.False(ledger.OnLocalTake("#mhp#", false));
            Assert.False(ledger.OnLocalTake("#chp#", false));
        }

        [Fact]
        public void Ledger_LocalTake_AlreadyPickedUp_NotShared()
        {
            Assert.False(new PickupLedger().OnLocalTake("chest_12", true));
        }

        [Fact]
        public void Ledger_RemoteTake_GrantedOnce()
        {
            var ledger = new PickupLedger();
            Assert.True(ledger.OnRemoteTake("chest_12"));
            // The same take relayed twice is granted once.
            Assert.False(ledger.OnRemoteTake("chest_12"));
        }

        [Fact]
        public void Ledger_BothTookAtOnce_NoExtraCopy()
        {
            var ledger = new PickupLedger();
            Assert.True(ledger.OnLocalTake("sack_3", false));
            Assert.False(ledger.OnRemoteTake("sack_3"));
        }

        [Fact]
        public void Ledger_Knows_TakenHereOrGranted()
        {
            var ledger = new PickupLedger();
            Assert.False(ledger.Knows("bandit_7"));
            ledger.OnLocalTake("bandit_7", false);
            ledger.OnRemoteTake("chest_12");
            Assert.True(ledger.Knows("bandit_7"));
            Assert.True(ledger.Knows("chest_12"));
            Assert.False(ledger.Knows(null));
        }

        [Fact]
        public void Ledger_Forget_LetsAResetItemBeSharedAndGivenAgain()
        {
            var ledger = new PickupLedger();
            ledger.OnLocalTake("chest_12", false);
            ledger.OnRemoteTake("sack_3");
            // The test console takes back a flag together with its "_pkp" twin.
            ledger.Forget(new[] { "chest_12", "chest_12_pkp", "sack_3_pkp" });
            Assert.True(ledger.OnLocalTake("chest_12", false));
            Assert.True(ledger.OnRemoteTake("sack_3"));
        }

        [Fact]
        public void DeathDecision_SecondAskOfTheSameDeath_GetsTheFirstAnswer()
        {
            // The game settles one death in two calls up to half a second apart; the host may cross a cell edge between.
            var decisions = new DeathDecisions();
            var body = new object();
            Assert.False(decisions.Decide(body, 10.0, () => false));
            Assert.False(decisions.Decide(body, 10.5, () => true));
        }

        [Fact]
        public void DeathDecision_NextDeathOfTheSameBody_DecidesAfresh()
        {
            // The game reuses character slots: after both calls of one death, the next death in that slot is new.
            var decisions = new DeathDecisions();
            var body = new object();
            decisions.Decide(body, 10.0, () => false);
            decisions.Decide(body, 10.5, () => true);
            Assert.True(decisions.Decide(body, 20.0, () => true));
        }

        [Fact]
        public void DeathDecision_AnOldUnfinishedOne_IsNotReused()
        {
            // A body taken away before its second call leaves an answer behind; a later death there must not take it.
            var decisions = new DeathDecisions();
            var body = new object();
            decisions.Decide(body, 10.0, () => false);
            Assert.True(decisions.Decide(body, 10.0 + DeathDecisions.KeepSeconds + 1, () => true));
        }

        [Fact]
        public void NpcGift_IsSharedUnderItsDialogLine()
        {
            Assert.Equal("npc:12:3:key_crypt", SharedLoot.NpcGiftKey(12, 3, "key_crypt"));
        }

        [Fact]
        public void NpcGift_CreedIcon_IsNotShared()
        {
            // Taking an icon is joining a creed; each player chooses their own.
            Assert.Null(SharedLoot.NpcGiftKey(12, 3, "icon_fool"));
            Assert.Null(SharedLoot.NpcGiftKey(12, 3, null));
        }

        [Fact]
        public void Outcomes_NothingBeforeConfirm()
        {
            var outcomes = new DeathOutcomes();
            Assert.False(outcomes.TakeSalt());
            Assert.False(outcomes.TakeDrops());
        }

        [Fact]
        public void Outcomes_EachOnceAfterConfirm()
        {
            var outcomes = new DeathOutcomes();
            outcomes.Confirm();
            outcomes.Confirm();
            Assert.True(outcomes.TakeSalt());
            Assert.False(outcomes.TakeSalt());
            Assert.True(outcomes.TakeDrops());
            Assert.False(outcomes.TakeDrops());
        }
    }
}
