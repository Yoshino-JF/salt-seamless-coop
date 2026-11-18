using System.Linq;
using SaltCoop.Core.Session;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class JoinListTests
    {
        private static readonly FriendRoom Ann = new FriendRoom(11, "Ann", "0.7.0");
        private static readonly FriendRoom Old = new FriendRoom(12, "Bob", "0.6.11");

        [Fact]
        public void AFriendsRoomOfThisVersion_CanBePicked()
        {
            var e = JoinList.Build(new[] { Ann }, "0.7.0", null, null).First();
            Assert.Equal(JoinKind.FriendRoom, e.Kind);
            Assert.True(e.Enabled);
            Assert.Equal(11ul, e.Lobby);
            Assert.Contains("Ann", e.Text);
        }

        [Fact]
        public void AFriendsRoomOfAnotherVersion_IsListedButCannotBePicked()
        {
            var e = JoinList.Build(new[] { Old }, "0.7.0", null, null).First();
            Assert.False(e.Enabled);
            Assert.Contains("0.6.11", e.Text);
        }

        [Fact]
        public void RoomsThatCanBePicked_ComeFirst()
        {
            var list = JoinList.Build(new[] { Old, Ann }, "0.7.0", "482913", null);
            Assert.Equal(new[] { 11ul, 12ul }, list.Where(e => e.Kind == JoinKind.FriendRoom).Select(e => e.Lobby).ToArray());
        }

        [Fact]
        public void TheRememberedCode_IsOfferedBeforeTyping()
        {
            var kinds = JoinList.Build(new FriendRoom[0], "0.7.0", "482913", null).Select(e => e.Kind).ToArray();
            Assert.Equal(new[] { JoinKind.Remembered, JoinKind.TypeCode }, kinds);
        }

        [Fact]
        public void WithNothingRemembered_TypingIsTheOnlyWay()
        {
            var kinds = JoinList.Build(null, "0.7.0", null, null).Select(e => e.Kind).ToArray();
            Assert.Equal(new[] { JoinKind.TypeCode }, kinds);
        }

        [Fact]
        public void InEnglish_TheLinesAreEnglish()
        {
            var list = JoinList.Build(new[] { Ann, Old }, "0.7.0", "482913", null, english: true);
            Assert.Equal(new[] { "Ann's room", "Bob's room (version 0.6.11)", "Last room (482913)", "Enter room number" }, list.Select(e => e.Text).ToArray());
        }

        [Fact]
        public void InEnglish_TheLocalRoomIsNamedInEnglish()
        {
            Assert.Equal("Local room 127.0.0.1:27500", JoinList.Build(null, "0.7.0", null, "127.0.0.1:27500", english: true)[0].Text);
        }

        [Fact]
        public void OnTheLoopbackLink_OnlyTheLocalRoomIsOffered()
        {
            var list = JoinList.Build(new[] { Ann }, "0.7.0", "482913", "127.0.0.1:27500");
            Assert.Equal(new[] { JoinKind.Loopback }, list.Select(e => e.Kind).ToArray());
            Assert.Contains("127.0.0.1:27500", list[0].Text);
        }
    }
}
