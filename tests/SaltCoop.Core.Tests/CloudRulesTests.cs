using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class CloudRulesTests
    {
        [Theory]
        [InlineData(1, true)]   // a death's replay, to write
        [InlineData(5, true)]   // a bottle message, to write
        [InlineData(9, true)]   // a boss's fall, to write
        [InlineData(13, true)]  // a sanctuary, to write
        [InlineData(3, false)]  // replays, to read
        [InlineData(7, false)]  // messages, to read
        [InlineData(11, false)] // bosses, to read
        [InlineData(15, false)] // sanctuaries, to read
        [InlineData(0, false)]
        public void OnlyTheLeaderboardsToWrite_AreUploads(int state, bool upload) => Assert.Equal(upload, CloudRules.IsUpload(state));

        [Theory]
        [InlineData(false, false, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, true, false)]
        public void AGameAloneOnAPlayersOwnSave_IsTheOnlyOneThatUploads(bool inSession, bool testTools, bool uploads) =>
            Assert.Equal(uploads, CloudRules.MayUpload(inSession, testTools));
    }
}
