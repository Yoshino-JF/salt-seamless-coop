using SaltCoop.Core.Session;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class RoomSearchTests
    {
        [Fact]
        public void MigratedLobbyOrDifferentFriend_IsNotTheOriginalHost()
        {
            Assert.False(RoomSearch.SameHost(0, "0"));
            Assert.False(RoomSearch.SameHost(15, null));
            Assert.False(RoomSearch.SameHost(15, "16"));
            Assert.False(RoomSearch.SameHost(15, "15", 16));
            Assert.True(RoomSearch.SameHost(15, "15", 15));
            Assert.True(RoomSearch.SameHost(15, "15"));
        }

        [Fact]
        public void SameModDifferentProtocol_ShowsBothBuilds()
        {
            var old = SessionConfig.CurrentVersion + " / P17";
            var message = new RoomSearch().Found(old, SessionConfig.RoomVersion, out var enter);
            Assert.False(enter);
            Assert.Contains(old, message);
            Assert.Contains(SessionConfig.RoomVersion, message);
        }

        [Fact]
        public void TheFirstSearch_AsksForThisVersion() => Assert.False(new RoomSearch().AnyVersion);

        [Fact]
        public void AfterNothingWasFound_TheNextSearchLooksForARoomOfAnyVersion()
        {
            var s = new RoomSearch();
            s.NothingFound("0.8.0");
            Assert.True(s.AnyVersion);
        }

        [Fact]
        public void AfterThatFoundNothingEither_TheSearchAsksForThisVersionAgain()
        {
            var s = new RoomSearch();
            s.NothingFound("0.8.0");
            s.NothingFound("0.8.0");
            Assert.False(s.AnyVersion);
        }

        [Fact]
        public void ARoomOfAnotherVersion_IsNamedWithBothVersions()
        {
            var s = new RoomSearch();
            s.NothingFound("0.8.0");
            var text = s.Found("0.7.6", "0.8.0", out var enter);
            Assert.False(enter);
            Assert.Contains("0.7.6", text);
            Assert.Contains("0.8.0", text);
            Assert.False(s.AnyVersion);
        }

        [Fact]
        public void ARoomOfThisVersion_IsEntered()
        {
            var s = new RoomSearch();
            s.NothingFound("0.8.0");
            Assert.Null(s.Found("0.8.0", "0.8.0", out var enter));
            Assert.True(enter);
        }

        [Fact]
        public void ARoomThatNamesNoVersion_IsNotTheMods()
        {
            var s = new RoomSearch();
            s.NothingFound("0.8.0");
            Assert.NotNull(s.Found("", "0.8.0", out var enter));
            Assert.False(enter);
        }
    }
}
