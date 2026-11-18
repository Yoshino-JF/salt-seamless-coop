using SaltCoop.Core.Protocol;
using SaltCoop.Core.World;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class NpcTalkBookTests
    {
        [Fact]
        public void TryTake_FreeOrOwn_True()
        {
            var book = new NpcTalkBook();
            Assert.True(book.TryTake(1, 17));
            Assert.True(book.TryTake(1, 17));
            Assert.Equal((byte?)1, book.HolderOf(17));
            Assert.Equal((short?)17, book.HeldBy(1));
            Assert.Null(book.HolderOf(18));
            Assert.Null(book.HeldBy(2));
        }

        [Fact]
        public void TryTake_HeldByAnother_False()
        {
            var book = new NpcTalkBook();
            Assert.True(book.TryTake(1, 17));
            Assert.False(book.TryTake(2, 17));
            Assert.Equal((byte?)1, book.HolderOf(17));
            Assert.Null(book.HeldBy(2));
        }

        [Fact]
        public void TakingAnother_ReleasesTheFirst()
        {
            var book = new NpcTalkBook();
            book.TryTake(1, 17);
            Assert.True(book.TryTake(1, 20));
            Assert.Null(book.HolderOf(17));
            Assert.True(book.TryTake(2, 17));
        }

        [Fact]
        public void Release_FreesIt_AndClearEmptiesTheBook()
        {
            var book = new NpcTalkBook();
            book.TryTake(1, 17);
            book.Release(1);
            Assert.Null(book.HolderOf(17));
            Assert.True(book.TryTake(2, 17));
            book.Clear();
            Assert.Null(book.HolderOf(17));
        }

        [Fact]
        public void NpcTalk_RoundTrips()
        {
            foreach (var m in new[] { new NpcTalk(2, 17), new NpcTalk(1, -1) })
                { Assert.True(PacketCodec.TryDecode(PacketCodec.Encode(m), out var decoded)); Assert.Equal(m, decoded); }
        }
    }
}
