using System.IO;
using SaltCoop.Core.Session;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class PasswordStoreTests
    {
        private static string NewDir()
        {
            var dir = Path.Combine(Path.GetTempPath(), "saltcoop-pw-" + Path.GetRandomFileName());
            Directory.CreateDirectory(dir);
            return dir;
        }

        [Fact]
        public void Saved_IsLoadedAgain()
        {
            var dir = NewDir();
            PasswordStore.Save(dir, "room 42");
            Assert.Equal("room 42", PasswordStore.Load(dir));
            PasswordStore.Save(dir, "other");
            Assert.Equal("other", PasswordStore.Load(dir));
        }

        [Fact]
        public void NothingSaved_IsNull()
        {
            var dir = NewDir();
            Assert.Null(PasswordStore.Load(dir));
            Assert.Null(PasswordStore.Load(Path.Combine(dir, "missing")));
        }

        [Fact]
        public void BlankFile_IsNull_AndBlankIsNotSaved()
        {
            var dir = NewDir();
            File.WriteAllText(Path.Combine(dir, PasswordStore.FileName), "  \r\n");
            Assert.Null(PasswordStore.Load(dir));
            PasswordStore.Save(dir, "kept");
            PasswordStore.Save(dir, "");
            Assert.Equal("kept", PasswordStore.Load(dir));
        }

        [Fact]
        public void TheRoomJoinedLast_IsKeptApartFromTheOwnNumber()
        {
            var dir = NewDir();
            PasswordStore.Save(dir, "111111");
            PasswordStore.Save(dir, "222222", PasswordStore.LastJoinedFileName);
            Assert.Equal("111111", PasswordStore.Load(dir));
            Assert.Equal("222222", PasswordStore.Load(dir, PasswordStore.LastJoinedFileName));
        }
    }
}
