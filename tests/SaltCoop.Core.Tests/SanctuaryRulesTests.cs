using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    /// <summary>The host's ruling on a sanctuary state a guest sends (design 5.7): claims of unclaimed ones, more pilgrims
    /// and more visits are taken; a sanctuary the team holds is never rewritten.</summary>
    public class SanctuaryRulesTests
    {
        private static SanctuaryState S(int creed, int visits, int p0 = 0, int p1 = 0, int p2 = 0, int p3 = 0) =>
            new SanctuaryState(7, creed, visits, new[] { p0, p1, p2, p3 });

        [Fact]
        public void Unclaimed_TakesTheFirstClaim()
        {
            var merged = SanctuaryRules.Merge(S(0, 0), S(3, 1), out var accepted);
            Assert.Equal(S(3, 1), merged);
            Assert.True(accepted);
        }

        [Fact]
        public void Claimed_RefusesAnotherCreed()
        {
            var merged = SanctuaryRules.Merge(S(2, 5, 7), S(3, 1), out var accepted);
            Assert.Equal(S(2, 5, 7), merged);
            Assert.False(accepted);
        }

        [Fact]
        public void Claimed_RefusesBeingCleared()
        {
            var merged = SanctuaryRules.Merge(S(2, 5, 7), S(0, 0), out var accepted);
            Assert.Equal(S(2, 5, 7), merged);
            Assert.False(accepted);
        }

        [Fact]
        public void Pilgrims_OnlyFillEmptySlots()
        {
            var merged = SanctuaryRules.Merge(S(2, 5, 7), S(2, 5, 7, 9), out var accepted);
            Assert.Equal(S(2, 5, 7, 9), merged);
            Assert.True(accepted);
        }

        [Fact]
        public void StalePilgrims_DoNotEraseTheHosts()
        {
            // A guest that only rested (one more visit) still carries the pilgrims it knew a moment ago.
            var merged = SanctuaryRules.Merge(S(2, 5, 7, 9), S(2, 6, 7), out var accepted);
            Assert.Equal(S(2, 6, 7, 9), merged);
            Assert.False(accepted);
        }

        [Fact]
        public void APilgrimAlreadyThere_IsNotReplaced()
        {
            var merged = SanctuaryRules.Merge(S(2, 5, 7), S(2, 5, 8), out var accepted);
            Assert.Equal(S(2, 5, 7), merged);
            Assert.False(accepted);
        }

        [Fact]
        public void Visits_TakeTheLarger()
        {
            Assert.Equal(S(2, 5, 7), SanctuaryRules.Merge(S(2, 5, 7), S(2, 4, 7), out var fewer));
            Assert.False(fewer);
            Assert.Equal(S(2, 6, 7), SanctuaryRules.Merge(S(2, 5, 7), S(2, 6, 7), out var more));
            Assert.True(more);
        }

        [Fact]
        public void NeedsRebuild_OnlyForCreedOrPilgrims()
        {
            Assert.False(SanctuaryRules.NeedsRebuild(S(2, 5, 7), S(2, 6, 7)));
            Assert.True(SanctuaryRules.NeedsRebuild(S(0, 0), S(2, 1)));
            Assert.True(SanctuaryRules.NeedsRebuild(S(2, 5, 7), S(2, 5, 7, 9)));
            Assert.False(SanctuaryRules.NeedsRebuild(S(2, 5, 7), S(2, 5, 7)));
        }
    }
}
